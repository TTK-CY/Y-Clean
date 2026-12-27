using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClearDrive {
    internal sealed partial class Page {
        // A category ID is only unique within one scan. Never use a shared
        // checkbox dictionary across volumes or keep it after a rescan.
        internal sealed class DrivePage {
            internal readonly LocalVolume Volume;
            internal DiskLayout Disk;
            internal ScanResult Snapshot;
            internal bool Review;
            internal readonly Dictionary<Area,bool> Checked=new Dictionary<Area,bool>();
            internal Button Card;
            internal TextBlock Title,Marker,Amount,Caption;
            internal string Error;
            internal DrivePage(LocalVolume volume){Volume=volume;}
            internal string Letter {get{return Disk==null?Volume.Root.Substring(0,1):Disk.Letter;}}
            internal bool Available {get{return Snapshot!=null;}}
            internal long Bytes {get{return Available?Snapshot.Basic.Sum(x=>x.Bytes):0;}}
            internal int Attention {get{return Available?Snapshot.Review.Count(x=>x.Count>0&&x.Mode!=ActionType.Inspect):0;}}
            internal bool Partial {get{return Available&&Snapshot.Data.Values.Any(s=>s.Partial);}}
            internal IEnumerable<Section> Chosen(){
                if(!Available)yield break;
                foreach(var section in Snapshot.Basic){
                    bool check;
                    if(section.Count>0&&section.Items.Count>0&&Checked.TryGetValue(section.Id,out check)&&check)yield return section;
                }
            }
            internal void Replace(ScanResult next){
                if(next!=null&&next.Disk!=Disk)throw new InvalidOperationException("磁盘与扫描清单不符。");
                Snapshot=next;Checked.Clear();
                if(Available)foreach(var category in next.Basic)Checked[category.Id]=false;
            }
        }
        internal List<DrivePage> drivePages;
        internal DrivePage activePage;
        internal bool IsAll {get{return drivePages!=null;}}
        int allGeneration;
        bool BlockingPanel {get{return Visible("BatchSheet")||Visible("DrivePicker")||Visible("Overlay");}}
        void SetupAllDrives(){
            B("ScanAll").Click+=async(o,e)=>await ScanAll();
            B("PickAllDrives").Click+=(o,e)=>SetAllBasic(true);
            B("ClearPicks").Click+=(o,e)=>SetAllBasic(false);
            B("SingleButton").Click+=async(o,e)=>{
                if(busy||!IsAll||BlockingPanel)return;
                if(disk.IsCurrent())await ChangeDisk(disk);
                else {LeaveAllMode();Fail("当前磁盘已断开","请选择其他磁盘或重新扫描所有盘。");}
            };
            B("MoreTools").Click+=async(o,e)=>{
                if(!IsAll||busy||!showReview||BlockingPanel)return;
                if(disk.IsData)await PickFolder();else TryOpen(NativeShell.Storage);
            };
            B("BatchNo").Click+=(o,e)=>HideBatch();
            BindAction(B("BatchYes"),ConfirmBatch);
            E<ScrollViewer>("CardScroll").SizeChanged+=(o,e)=>ResizeCards();
            E<ScrollViewer>("CardScroll").PreviewMouseWheel+=(o,e)=>{
                var scroll=E<ScrollViewer>("CardScroll");
                if(scroll.ScrollableWidth<=0)return;
                scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset+(e.Delta<0?170:-170));e.Handled=true;
            };
        }
        void SetAllBasic(bool check){
            if(exiting||!IsAll||!Ready||BlockingPanel||
               activePage==null||activePage.Snapshot!=result||!B(check?"PickAllDrives":"ClearPicks").IsEnabled)return;
            intentVersion++;
            int skipped=0;
            foreach(var p in drivePages.Where(x=>x.Available)){
                bool valid=!check||p.Disk.IsCurrent();
                if(!valid)skipped++;
                foreach(var s in p.Snapshot.Basic)
                    p.Checked[s.Id]=check&&valid&&s.Count>0&&s.Items.Count>0;
            }
            SyncBasicBoxes();Footer();
            if(skipped>0)Notice("已跳过 "+skipped+" 个断开或发生变化的盘。请重扫所有盘。",true);
        }
        void DisplayMode(){
            V("DriveButton",!IsAll);V("SingleButton",IsAll);
            V("ClearPicks",false);
            T("ScanAllText").Text=IsAll?"重扫所有盘":"扫描所有盘";
            AutomationProperties.SetName(B("ScanAll"),T("ScanAllText").Text);
            T("RescanText").Text=IsAll?"重扫本盘":"重新扫描";
            B("Rescan").ToolTip=IsAll?"只刷新当前盘，并清除本盘的勾选 (F5)":"重新扫描 (F5)";
            B("ScanAll").ToolTip=IsAll?"重新扫描所有可用的本地固定盘，清除现有勾选。":"扫描所有可用的本地固定磁盘，默认不勾选任何项目。";
            T("ActionText").Text=IsAll?"核对所选":"一键清理";
            AutomationProperties.SetName(B("Go"),T("ActionText").Text);
            V("MoreTools",false);
            SetDriveTitle();Fit();
        }
        void LeaveAllMode(){
            allGeneration++;intentVersion++;
            drivePages=null;activePage=null;batchPending=null;
            E<StackPanel>("AllCards").Children.Clear();
            selected=new Dictionary<Area,bool>();result=null;
            extraFolder=null;V("ForgetFolder",false);
            E<CheckBox>("Recent").IsChecked=false;
            DisplayMode();
        }
        void ResizeCards(){
            if(!IsAll||drivePages.Count==0)return;
            double width=E<ScrollViewer>("CardScroll").ActualWidth;
            if(width<50)return;
            int columns=Math.Min(4,drivePages.Count);
            double cell=Math.Floor((width-2)/columns);
            foreach(var p in drivePages){
                if(p.Card==null)continue;
                p.Card.Width=Math.Max(110,cell-8);
                ((Grid)p.Card.Content).Width=Math.Max(90,cell-30);
            }
        }
        void MakeCards(){
            var cards=E<StackPanel>("AllCards");
            cards.Children.Clear();
            int generation=++allGeneration;
            foreach(var p in drivePages){
                var cell=new Grid();
                cell.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                cell.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                cell.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                p.Title=Label(p.Letter+" 盘",16,"#FFFFFF",true);
                p.Marker=Label("",12,"#B4E2E0",true);
                p.Marker.HorizontalAlignment=HorizontalAlignment.Right;
                p.Amount=Label("",13,"#FFFFFF",true);p.Amount.Margin=new Thickness(0,4,0,0);
                p.Caption=Label("",12,"#D3E9EF");p.Caption.Margin=new Thickness(0,2,0,0);
                Grid.SetRow(p.Amount,1);Grid.SetRow(p.Caption,2);
                cell.Children.Add(p.Title);cell.Children.Add(p.Marker);cell.Children.Add(p.Amount);cell.Children.Add(p.Caption);
                var button=new Button{Content=cell,Style=Style("Button"),Tag=p,Padding=new Thickness(7,2,7,2),
                    Margin=new Thickness(4,1,4,1),IsEnabled=p.Available};
                p.Card=button;
                AutomationProperties.SetAutomationId(button,"AllDrive"+p.Letter);
                button.Click+=(o,e)=>{
                    if(generation==allGeneration&&p.Available&&!busy&&!BlockingPanel&&p!=activePage)ShowPage(p);
                };
                cards.Children.Add(button);
            }
            ResizeCards();
            E<ScrollViewer>("CardScroll").ScrollToLeftEnd();
        }
        void PaintCards(){
            if(!IsAll||activePage==null)return;
            int valid=drivePages.Count(x=>x.Available);
            T("AllCaption").Text=valid==drivePages.Count?"已扫描 "+valid+" 个盘":"已扫描 "+valid+" / "+drivePages.Count+" 个盘";
            T("AllSize").Text="常规可清理 "+Format.Size(drivePages.Sum(p=>p.Bytes));
            T("AllSpace").Text=disk.Letter+" 盘可用 "+Format.Size(result.Free)+"  /  共 "+Format.Size(result.Total);
            T("AllSpace").ToolTip=T("AllSpace").Text;
            foreach(var p in drivePages){
                int count=p.Chosen().Count();bool current=p==activePage;
                var b=p.Card;if(b==null)continue;
                b.IsEnabled=p.Available;
                b.BorderBrush=Ink(current?"#8DF6DF":count>0?"#64E6CB":"#517989");
                b.Background=Ink(current?"#EFFCF8":"#241A5167");
                p.Title.Foreground=Ink(current?"#0A4545":"#FFFFFF");
                p.Marker.Foreground=Ink(current?"#007366":"#80F3D7");
                p.Marker.Text=count>0?"已选 "+count:p.Volume.SystemDrive?"系统盘":"";
                p.Amount.Foreground=Ink(current?"#006F64":"#EAFBF8");
                p.Amount.Text=p.Available?(p.Bytes>0?"常规 "+Format.Size(p.Bytes):"暂无常规项"):"未能扫描";
                p.Caption.Foreground=Ink(current?"#45646B":"#C4DDE5");
                int locations=p.Available?p.Snapshot.Review.Count(s=>s.Mode==ActionType.Inspect&&s.Locations.Count>0):0;
                p.Caption.Text=!p.Available?"请重新扫描":p.Partial?"部分位置未读":p.Attention>0?"需确认 "+p.Attention+" 类":
                    locations>0?"仅供查看 "+locations+" 类":"需确认 0 类";
                string a=p.Title.Text+"，"+p.Amount.Text+"，"+p.Caption.Text+(count>0?"，已选 "+count+" 类":"");
                AutomationProperties.SetName(b,a+(current?"，当前盘":""));
                b.ToolTip=!p.Available?p.Error:a+"\n可用 "+Format.Size(p.Snapshot.Free)+"  /  共 "+Format.Size(p.Snapshot.Total);
            }
        }
        internal void ShowPage(DrivePage p){
            if(!IsAll||p==null||!p.Available||!drivePages.Contains(p)||busy||BlockingPanel)return;
            intentVersion++;overlayId++;current=null;pending=null;fileRows.Clear();
            V("Toast",false);
            activePage=p;disk=p.Disk;selected=p.Checked;
            showReview=p.Review;chooseDataTab=false;
            days=p.Snapshot.Days;T("DaysLabel").Text="保留最近 "+days+" 天";
            E<CheckBox>("Recent").IsChecked=p.Snapshot.IncludeRecent;
            extraFolder=p.Snapshot.ExtraFolder;
            SetDriveTitle();
            Present(p.Snapshot);
            if(p.Card!=null)p.Card.BringIntoView();
            if(p.Partial)Notice(disk.Letter+" 盘有部分位置未能读取，仅显示已核实的文件。",true);
        }
        bool FailActive(string title,string note){
            if(!IsAll||activePage==null)return false;
            string message=activePage.Letter+" 盘"+title+"。"+note;
            activePage.Replace(null);activePage.Error=message;
            var next=drivePages.FirstOrDefault(x=>x.Available);
            if(next==null){LeaveAllMode();return false;}
            State(false,false);ShowPage(next);Notice(message,true);return true;
        }
        void AllFooter(){
            PaintCards();
            var picks=drivePages.SelectMany(p=>p.Chosen()).ToList();
            int volumes=drivePages.Count(p=>p.Chosen().Any());
            long bytes=picks.Sum(s=>s.Bytes);
            int total=drivePages.Where(p=>p.Available).Sum(p=>p.Snapshot.Basic.Count(s=>s.Count>0&&s.Items.Count>0));
            bool all=total>0&&picks.Count==total;
            B("PickAllDrives").Content=all?"已全选常规项":"全选所有盘常规项";
            B("PickAllDrives").IsEnabled=total>0&&!all;
            AutomationProperties.SetName(B("PickAllDrives"),all?"已全选所有盘常规清理项目":"全选所有盘常规清理项目");
            T("Summary").Text=picks.Count==0?"尚未选择项目":"已选";
            V("ClearPicks",picks.Count>0);
            if(picks.Count>0){
                T("EstSize").Text=Format.Size(bytes);
                T("Selected").Text="·  "+volumes+" 个盘  "+picks.Count+" 类";
            }
            T("Note").Text=showReview?"本页项目须单独确认，不计入已选常规项目。":
                "点击上方磁盘卡片切换，勾选会保留。核对后再确认清理。";
            SetPrimary("核对所选",picks.Count>0,true);
        }
#if TESTS
        internal List<DiskLayout> TestDisks {get;set;}
#endif
        List<DrivePage> ScanTargets(){
#if TESTS
            if(!String.IsNullOrEmpty(Scanner.testBase)){
                if(TestDisks==null)return new List<DrivePage>();
                return TestDisks.Where(d=>SafePath.Inside(d.Root,Scanner.testBase)).Select(d=>new DrivePage(d.Volume){Disk=d}).ToList();
            }
#endif
            return LocalVolume.List().Select(v=>new DrivePage(v)).ToList();
        }
        internal async Task ScanAll(bool afterCleanup=false){
            if(busy||exiting||BlockingPanel)return;
            var previous=result;
            string focus=disk.Drive;
            int retention=days;
            var source=stop=new CancellationTokenSource();
            State(true,false);
            var progress=E<ProgressBar>("Progress");
            T("ScanStatus").Text="正在识别本地磁盘…";
            T("ScanNote").Text="只读取文件信息，不会自动清理";
            T("Summary").Text="正在扫描所有盘";
            T("Note").Text="扫描后可按盘查看，自行勾选要清理的项目。";
            try{
                var pages=await Task.Run(()=>ScanTargets());
                source.Token.ThrowIfCancellationRequested();
                if(pages.Count==0)throw new IOException();
                progress.IsIndeterminate=false;progress.Value=0;
                for(int n=0;n<pages.Count;n++){
                    source.Token.ThrowIfCancellationRequested();
                    var p=pages[n];
                    T("ScanStatus").Text="正在扫描 "+p.Letter+" 盘   ·   "+(n+1)+" / "+pages.Count;
                    try{
                        await Task.Run(()=>{
                            source.Token.ThrowIfCancellationRequested();
                            var target=p.Disk??new DiskLayout(p.Volume);
                            if(!target.Supported||!target.IsCurrent())throw new IOException();
                            var scan=new Scanner(target,retention,source.Token).Run();
                            if(!target.IsCurrent())throw new IOException();
                            p.Disk=target;p.Replace(scan);
                            p.Review=!scan.Basic.Any(s=>s.Count>0)&&scan.Review.Any(s=>s.Count>0||s.Locations.Count>0);
                        },source.Token);
                    }catch(OperationCanceledException){throw;}
                    catch{p.Error="磁盘已变化、未就绪或当前账户无法访问。";p.Replace(null);}
                    source.Token.ThrowIfCancellationRequested();
                    progress.Value=100.0*(n+1)/pages.Count;
                }
                var first=pages.FirstOrDefault(p=>p.Available&&SafePath.Same(p.Disk.Drive,focus))??pages.FirstOrDefault(p=>p.Available);
                if(first==null)throw new IOException();
                if(exiting)return;
                drivePages=pages;activePage=first;disk=first.Disk;
                State(false,false);MakeCards();DisplayMode();ShowPage(first);
                var failed=pages.Where(p=>!p.Available).Select(p=>p.Letter).ToArray();
                if(failed.Length>0)Notice(String.Join("、",failed)+" 盘未能扫描。其他磁盘的结果可以查看。",true);
            }catch(OperationCanceledException){
                RestoreAfterAllScan(previous,afterCleanup,"扫描所有盘已取消");
            }catch{
                RestoreAfterAllScan(previous,afterCleanup,"未能完成所有盘的扫描");
            }finally{if(stop==source)stop=null;source.Dispose();}
        }
        void RestoreAfterAllScan(ScanResult previous,bool afterCleanup,string message){
            if(exiting)return;
            if(!afterCleanup&&previous!=null&&previous.Disk==disk&&disk.IsCurrent()){
                State(false,false);Present(previous);Notice(message+"，已保留之前的结果。",true);
            }else{
                if(IsAll)LeaveAllMode();
                Fail(message,"请检查磁盘状态，点击左上角「扫描所有盘」重试。");
            }
        }
    }
}
