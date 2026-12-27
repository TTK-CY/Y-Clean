using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClearDrive {
    internal sealed partial class Page {
        Section current;
        List<FileRow> fileRows=new List<FileRow>();
        List<Batch> pending;
        bool locations;
        IInputElement previous;
        int overlayId;
        void WireDetails(){
            B("Dismiss").Click+=(o,e)=>HideDetails();
            B("DBack").Click+=(o,e)=>HideDetails();
            B("Help").Click+=(o,e)=>Help();
            B("DAction").Click+=(o,e)=>Ask();
            B("DRestore").Click+=(o,e)=>AskBin(true);
            B("BinRefresh").Click+=(o,e)=>{binFeedback=null;ReadBin();};
            B("DSwitch").Click+=(o,e)=>{
                if(current==null)return;
                if(current.Id==Area.Bin){TryOpen(NativeShell.ShowBin);return;}
                locations=!locations;ShowList();
            };
            B("No").Click+=(o,e)=>CancelConfirm();
            BindAction(B("Yes"),Commit);
            E<ListBox>("Files").AddHandler(Button.ClickEvent,new RoutedEventHandler((o,e)=>{
                var button=e.OriginalSource as Button;
                if(button==null || !(button.Tag is string))return;
                string path=(string)button.Tag;
                if(!disk.IsCurrent()||(!SafePath.Same(disk.Root,path)&&!disk.Contains(path)))return;
                TryOpen(()=>NativeShell.ShowPath(path));
                e.Handled=true;
            }));
        }
        void ShowOverlay(){
            intentVersion++;
            overlayId++;
            previous=Keyboard.FocusedElement;
            E<Grid>("Main").IsEnabled=false;
            E<Grid>("Overlay").IsEnabled=true;
            V("Overlay",true);V("Confirm",false);
            V("DRestore",false);V("BinRefresh",false);V("DAdvice",false);V("FileAll",false);V("FileClear",false);
            V("HelpView",false);V("DEmpty",false);V("Files",true);
            V("DSwitch",true);V("DBack",false);
            B("DAction").Background=Ink("#087D78");B("DAction").IsEnabled=true;
            B("Dismiss").Focus();
        }
        void HideDetails(){
            intentVersion++;
            overlayId++;
            V("Confirm",false);V("Overlay",false);E<Grid>("Main").IsEnabled=true;
            E<ListBox>("Files").ItemsSource=null;
            ResetBin();fileRows=new List<FileRow>();current=null;pending=null;
            if(previous!=null)Keyboard.Focus(previous);
        }
        void AddHelp(string title,string text) {
            var panel=E<StackPanel>("HelpList");
            var head=Label(title,14,"#183348",true);
            var body=Label(text,13,"#516778");body.TextWrapping=TextWrapping.Wrap;body.TextTrimming=TextTrimming.None;
            body.LineHeight=22;body.Margin=new Thickness(0,5,0,15);panel.Children.Add(head);panel.Children.Add(body);
        }
        void Help(){
            if(busy||Visible("DrivePicker")||Visible("BatchSheet"))return;
            ShowOverlay();current=null;
            T("DTitle").Text="使用说明";T("DHint").ToolTip=null;T("DHint").Text="打开只扫描。所有处理都在本机完成，无需登录、联网或管理员权限。";
            T("DSubtitle").Text="从扫描到清理";T("DFoot").Text="便携版 "+typeof(Page).Assembly.GetName().Version.ToString(3)+"   ·   F5 重新扫描   ·   Esc 返回";
            V("Files",false);V("HelpView",true);V("DSwitch",false);V("DBack",false);
            B("DAction").Content="知道了";
            E<StackPanel>("HelpList").Children.Clear();E<ScrollViewer>("HelpView").ScrollToTop();
            AddHelp("一次扫描所有盘","点「扫描所有盘」，扫描结束后点各盘卡片查看结果。常规项目默认不勾选。点上方「全选所有盘常规项」一次勾选全部可选的常规类别。也可按盘调整，「全选本盘」只影响当前盘。底部「取消所有盘勾选」可清除各盘的选择。点「核对所选」查看分盘明细，确认后才会直接删除。");
            AddHelp("刷新结果与单独确认","「重扫本盘」或更改筛选会清除当前盘的常规勾选，其他盘的选择保留。重扫所有盘或返回单盘会清除全盘选择。「需确认」里的文件和回收站仍要单独操作。");
            AddHelp("如何切换磁盘","点击左上角「切换磁盘」，选择可用的本地固定磁盘。系统盘检查当前账户的缓存等项目，数据盘检查常见的临时目录、Steam 缓存、安装包、下载文件和视频等。换盘后会重新扫描。");
            AddHelp("如何看每项下方的提示","绿色「推荐清理」标记可重建的缓存和旧临时文件。橙色「谨慎删除」提醒你逐个核对。红色「谨慎处理」提醒你从回收站永久删除后无法还原。蓝灰色「仅供查看」只能打开目录。");
            AddHelp("1   常规清理只处理已勾选的旧文件","点击项目可预览清单。选好后点「一键清理」直接删除，不经过回收站。默认保留 7 天内创建、修改或访问过的文件，可改为 14 天或 30 天。程序不会自动定时运行。");
            AddHelp("全选和取消全选","在常规清理页或可勾选的文件清单里，点「全选」或按 Ctrl+A 可选中当前列表内的全部可选项，包括滚动后才能看到的项目。可单独取消几项，也可点「取消全选」清除本列表的勾选。");
            AddHelp("2   需确认的项目默认不选","各类文件分开选择。关闭明细后不保留勾选。系统盘的崩溃报告、达芬奇加速缓存和旧更新包经单独确认后永久删除。下载、视频、桌面和自选目录大文件可切换「包含近期大文件」。");
            AddHelp("3   移到回收站不会立即释放空间","个人文件通过 Windows 请求移入回收站。若系统提示无法回收或需要永久删除，请取消。可在「需确认」里打开回收站，按原位置、时间、大小核对项目。");
            AddHelp("回收站里的文件怎么选","勾选后点「还原到原位置」或「永久删除所选」，再单独确认。未勾选的项目保留。可全选后取消部分勾选。「刷新」重新读取本盘清单并重置勾选。原目录不可用或存在同名文件时会跳过还原。选中同一位置的多个版本时，请只保留一个版本再还原。");
            AddHelp("4   如何另选数据盘上的文件夹","在数据盘「需确认」页点「选择文件夹」，可查看该目录及下两层中至少 100 MB 的常见视频、安装包和压缩包。默认保留 30 天内使用的文件。取消自选目录只会移除扫描范围。");
            AddHelp("5   为什么有的文件没出现","只扫描所选磁盘的指定位置，跳过链接、只读文件、云端占位文件和识别出的未完成下载。清理前会复核磁盘和文件。使用中的 Steam 缓存会跳过，可在退出 Steam 后重新扫描。");
            AddHelp("6   空间数字可能不同","预计值为匹配文件的逻辑大小，按 1024 进制显示。磁盘压缩、后台读写和缓存重建都会影响实际可用空间。清理着色器后，部分游戏首次启动可能稍慢。");
            AddHelp("7   更多位置由系统或应用管理","可在系统盘的「需确认」页打开系统存储设置。数据盘的游戏目录和剪辑缓存仅供定位，建议在相关软件内管理。网络盘、标为可移动的设备和只读卷不在扫描范围。");
        }
        string ShortFolder(string path) {
            if(SafePath.Inside(path,disk.Local))return "%LOCALAPPDATA%"+path.Substring(disk.Local.Length);
            if(SafePath.Inside(path,disk.Roam))return "%APPDATA%"+path.Substring(disk.Roam.Length);
            if(SafePath.Inside(path,disk.Profile))return "%USERPROFILE%"+path.Substring(disk.Profile.Length);
            return path;
        }
        static string DescribeFile(Batch b,string path) {
            string file=Path.GetFileName(path);
            if(b.Area==Area.Installers)return b.Origin+"  ·  "+file;
            return file;
        }
        static string ConfirmFile(Batch b) {
            string shortName=DescribeFile(b,b.Key);
            if(shortName.Length>31)shortName=shortName.Substring(0,18)+"…"+shortName.Substring(shortName.Length-12);
            string parent=Path.GetFileName(b.Root);
            if(parent.Length>43)parent=parent.Substring(0,19)+"…"+parent.Substring(parent.Length-18);
            return shortName+"  ·  "+Format.Size(b.Bytes)+"\n"+parent;
        }
        void Inspect(Section s){
            if(busy||result==null||Visible("DrivePicker")||Visible("BatchSheet"))return;
            current=s;locations=s.Mode==ActionType.Inspect;ShowOverlay();
            T("DTitle").Text=disk.Letter+" 盘  ·  "+s.Title;
            var badge=E<ContentControl>("DAdvice");
            badge.Content=AdviceBadge(s);badge.ToolTip=AdviceReason(s.Id);
            V("DAdvice",true);
            string extra=s.Mode==ActionType.Basic?" 保留最近 "+s.Days+" 天。":"";
            if(s.Mode==ActionType.Review)
                extra=" 仅列出至少 "+s.Days+" 天未使用的文件。\n全选（Ctrl+A）仅限当前清单。确认后将永久删除，不进回收站。";
            if(s.Mode==ActionType.Recycle)
                extra="\n全选（Ctrl+A）仅限当前清单。确认后才会移到回收站。";
            T("DHint").Text=s.Help+extra;
            T("DHint").ToolTip=null;
            if(s.Id==Area.Extra){
                string selectedPath=result.ExtraFolder;
                T("DHint").Text+="\n"+(selectedPath.Length<=54?selectedPath:selectedPath.Substring(0,20)+"…"+selectedPath.Substring(selectedPath.Length-30));
                T("DHint").ToolTip=selectedPath;
            }
            fileRows=new List<FileRow>();
            bool canPick=CanPickFiles(s);
            foreach(var batch in s.Items){
                foreach(var f in batch.Files){
                    string folder=Path.GetDirectoryName(f.PathName);
                    string date=Format.LocalDate(f.Written);
                    fileRows.Add(new FileRow{Batch=batch,Title=DescribeFile(batch,f.PathName),
                        Note=date+" 修改  ·  "+(s.Mode==ActionType.Basic?batch.Origin:ShortFolder(folder)),
                        Location=f.PathName,Amount=Format.Size(f.Size),Bytes=f.Size,Tip=f.PathName,Change=SelectionChanged,
                        Checkbox=canPick?Visibility.Visible:Visibility.Collapsed});
                }
            }
            fileRows.Sort((a,b)=>b.Bytes.CompareTo(a.Bytes));
            if(s.Mode==ActionType.Bin){
                V("DSwitch",true);B("DSwitch").Content="系统回收站  ↗";
                V("DRestore",true);V("BinRefresh",true);ReadBin();return;
            }else V("DSwitch",s.Mode!=ActionType.Inspect && s.Locations.Count>0);
            ShowList();
        }
        void ShowList() {
            var s=current;if(s==null)return;
            var data=fileRows;
            V("FileAll",!locations&&CanPickFiles(s));
            V("FileClear",false);
            string none=s.Mode==ActionType.Bin?BinEmptyText():"没有符合当前规则的文件。";
            if(s.Mode!=ActionType.Bin&&s.Partial)none="部分内容无法读取，已跳过。";
            if(s.Mode!=ActionType.Bin)B("DSwitch").Content=locations?"查看文件清单":"查看扫描位置";
            if(locations){
                  data=s.Locations.Select(p=>new FileRow{Title=SafePath.Same(p,disk.Drive)?disk.Letter+" 盘根目录":Path.GetFileName(p),Note=ShortFolder(p),Location=p,Tip=p,
                    Amount=s.LocationBytes.ContainsKey(p)?Format.Size(s.LocationBytes[p]):"",Checkbox=Visibility.Collapsed}).ToList();
                none="没有发现符合要求的本地目录。";
                T("DSubtitle").Text="扫描位置  ·  "+data.Count+" 个目录";
            }else if(s.Mode==ActionType.Bin){
                T("DSubtitle").Text=BinHeading();
            }else{
                string heading=s.Mode==ActionType.Basic?"可清理文件  ·  ":"共 ";
                T("DSubtitle").Text=heading+Format.Count(s.Count)+" 个  ·  "+Format.Size(s.Bytes);
            }
            if(s.Busy>0 && s.Count==0&&!locations)none="未发现符合条件的闲置文件，正在使用的项目已跳过。";
            E<ListBox>("Files").ItemsSource=data;
            if(data.Count>0)E<ListBox>("Files").ScrollIntoView(data[0]);
            V("DEmpty",data.Count==0);T("DEmpty").Text=none;
            ReviewFoot();
        }
        List<Batch> Picks(){return fileRows.Where(x=>x.Checked&&x.Batch!=null).Select(x=>x.Batch).Distinct().ToList();}
        void SelectionChanged(){
            intentVersion++;
            ReviewFoot();
        }
        void ReviewFoot(){
            if(current==null)return;
            var s=current;
            var action=B("DAction");action.IsEnabled=true;
            V("DBack",false);action.Background=Ink("#087D78");
            if(s.Mode==ActionType.Bin){BinFoot();return;}
            if(CanPickFiles(s)){
                var picks=Picks();V("DBack",true);
                if(!locations)UpdateSelection(true,picks.Count,fileRows.Count);
                action.Content=s.Mode==ActionType.Recycle?"移到回收站":"删除所选";
                if(s.Mode==ActionType.Review)action.Background=Ink("#AF493A");
                action.IsEnabled=picks.Count>0&&!locations;
                T("DFoot").Text=locations?"切回文件清单可继续选择。":"已选 "+Format.Count(picks.Count)+" 个  ·  "+Format.Size(picks.Sum(b=>b.Bytes));
            }else{
                action.Content="返回";
                T("DFoot").Text=s.Mode==ActionType.Inspect?"只提供定位，不删除这些目录中的文件。":"本页仅预览。返回后勾选整类清理。";
            }
        }

        void Ask(){
            if(busy||Visible("Confirm")||!B("DAction").IsEnabled)return;
            if(current!=null&&current.Mode==ActionType.Bin){AskBin(false);return;}
            if(current==null||current.Mode==ActionType.Basic||current.Mode==ActionType.Inspect){HideDetails();return;}
            pending=Picks();
            if(pending.Count==0)return;
            bool recycle=current.Mode==ActionType.Recycle;
            intentVersion++;
            T("CTitle").Text=recycle?
                "将 "+disk.Letter+" 盘所选"+current.Title+"移到回收站？":"永久删除 "+disk.Letter+" 盘所选"+current.Title+"？";
            T("CText").Text=
                (pending.Count==fileRows.Count?"已选中当前清单的全部 ":"已选择 ")+Format.Count(pending.Count)+" 个文件，共 "+Format.Size(pending.Sum(x=>x.Bytes))+"。"+
                (recycle?"文件会交给 Windows 移入回收站。若系统改为提示永久删除，请取消。从回收站永久删除后才会释放空间。":"这些文件将直接删除，不进入回收站，无法撤销。");
            T("CFiles").Text=
                String.Join("\n",pending.Take(3).Select(ConfirmFile))+(pending.Count>3?"\n另有 "+(pending.Count-3)+" 个文件":"");
            T("CFiles").ToolTip=String.Join("\n",pending.Take(10).Select(b=>b.Key));
            B("Yes").Content=recycle?"确认移入":"确认永久删除";
            B("Yes").Background=Ink(recycle?"#087D78":"#B64036");
            E<Grid>("Overlay").IsEnabled=false;
            V("Confirm",true);B("No").Focus();
        }
        void CancelConfirm(){
            intentVersion++;
            V("Confirm",false);pending=null;binPlan=null;
            E<Grid>("Overlay").IsEnabled=true;B("DBack").Focus();
        }
        async Task Commit(){
            if(busy||current==null||!Visible("Confirm"))return;
            if(current.Mode==ActionType.Bin){await CommitBin();return;}
            if(pending==null)return;
            var mode=current.Mode;var picks=pending.ToList();var snapshot=result;
            HideDetails();
            if(snapshot==null||snapshot.Disk!=disk||!disk.IsCurrent()){await Scan();return;}
            if(mode==ActionType.Review){await Clean(picks,mode);return;}
            if(mode!=ActionType.Recycle)return;
            State(true,true);SetPrimary("等待系统",false,false);
            T("Note").Text="个人文件由 Windows 处理，请核对系统对话框中的提示。";
            T("ScanStatus").Text="正在等待 Windows 处理";T("ScanNote").Text="请核对系统提示";
            string status="";bool warn=false;
            try{
                IntPtr owner=new WindowInteropHelper(Window).Handle;
                int moved=NativeShell.Recycle(owner,snapshot,picks);
                warn=moved!=picks.Count;
                status=moved>0 ? "已移入回收站 "+moved+" 个文件，仍占用磁盘空间。":"操作已取消、文件有变化或 Windows 无法回收，请核对最新结果。";
                if(warn&&moved>0)status+=" 其余文件请重新核对。";
            }catch{warn=true;status="Windows 未能完成全部操作，请重新核对文件和回收站。";}
            finally{State(false,false);}
            if(closing){Window.Close();return;}
            await Scan(status,warn);
        }
    }
}

