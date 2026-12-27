using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ClearDrive {
    internal sealed partial class Page {
        sealed class BinPlan {
            internal bool Restore;
            internal List<BinEntry> Picks;
            internal ScanResult Scan;
            internal long Intent;
        }
        BinPlan binPlan;
        BinListing listing;
        CancellationTokenSource binReader;
        string binFeedback;
#if TESTS
        internal BinListing TestBin {get;set;}
#endif
        static Task<T> ShellWorker<T>(Func<T> work){
            var task=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var worker=new Thread(new ThreadStart(()=>{
                try{task.TrySetResult(work());}
                catch(OperationCanceledException){task.TrySetCanceled();}
                catch(Exception ex){task.TrySetException(ex);}
            })){IsBackground=true};
            worker.SetApartmentState(ApartmentState.STA);worker.Start();
            return task.Task;
        }
        void ResetBin(){
            if(binReader!=null)binReader.Cancel();
            binReader=null;listing=null;binPlan=null;binFeedback=null;
        }
        async void ReadBin(){
            if(!Ready||current==null||current.Mode!=ActionType.Bin||Visible("Confirm")||binReader!=null)return;
            intentVersion++;
            int id=overlayId;
            var target=disk;var section=current;
            var token=binReader=new CancellationTokenSource();
            fileRows=new List<FileRow>();listing=null;binPlan=null;
            T("DHint").Text=section.Help+(String.IsNullOrEmpty(binFeedback)?"":"\n"+binFeedback);
            B("BinRefresh").IsEnabled=false;
            ShowList();
            BinListing data=null;
            try{
#if TESTS
                if(!String.IsNullOrEmpty(Scanner.testBase))data=TestBin??new BinListing{Available=true};
                else
#endif
                data=await ShellWorker(()=>BinStore.Read(target,token.Token));
            }catch(OperationCanceledException){return;}
            catch{data=new BinListing();}
            finally{
                if(binReader==token)binReader=null;
                token.Dispose();
            }
            if(exiting||id!=overlayId||current!=section||target!=disk||!Visible("Overlay"))return;
            B("BinRefresh").IsEnabled=true;
            listing=data??new BinListing();
            // The loading view already owns its empty List. Replace the data source so
            // WPF rebuilds the virtualized containers for every newly returned item.
            fileRows=new List<FileRow>(listing.Items.Count);
            if(listing.Available){
                foreach(var entry in listing.Items.OrderByDescending(x=>x.DeletedUtc).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase)){
                    if(entry.Disk!=target)continue;
                    var local=entry.DeletedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture);
                    fileRows.Add(new FileRow{Entry=entry,Title=(entry.IsFolder?"[文件夹]  ":"")+entry.Name,
                        Note=local+" 删除  ·  "+entry.Folder,Tip="原位置  "+entry.Original+"\n删除时间  "+local,
                        Bytes=entry.Bytes,Amount=BinSizeLabel(entry),Change=SelectionChanged,Checkbox=Visibility.Visible});
                }
                if(section.Count!=listing.Count||section.Bytes!=listing.Size||section.Partial!=listing.Partial){
                    section.Count=listing.Count;section.Bytes=listing.Size;section.Partial=listing.Partial;
                    UpdateReviewBadge();Populate();
                }
            }
            if(listing.Partial&&fileRows.Count>0)
                T("DHint").Text+="\n部分项目未能核实，未列出的项目不会处理。";
            ShowList();
        }
        string BinHeading(){
            if(listing==null)return "正在读取回收站…";
            if(!listing.Available)return disk.Letter+" 盘回收站";
            return (listing.Partial?"已列出 ":"共 ")+Format.Count(fileRows.Count)+" 项  ·  "+BinAmount(fileRows.Select(r=>r.Entry));
        }
        static string BinSizeLabel(BinEntry item){
            return item.IsFolder&&item.Bytes==0?"大小未知":Format.Size(item.Bytes);
        }
        static string BinAmount(IEnumerable<BinEntry> picked){
            long size=0;bool unknown=false;
            foreach(var item in picked){
                if(item.IsFolder&&item.Bytes==0)unknown=true;
                size+=item.Bytes;
            }
            return unknown?(size==0?"文件夹大小未知":"至少 "+Format.Size(size)):Format.Size(size);
        }
        string BinEmptyText(){
            if(listing==null)return "正在读取 "+disk.Letter+" 盘的回收站…";
            if(!listing.Available||listing.Partial)return "暂时无法核实项目。请刷新或打开系统回收站查看。";
            return disk.Letter+" 盘回收站为空。";
        }
        List<BinEntry> BinPicks(){
            return fileRows.Where(f=>f.Checked&&f.Entry!=null).Select(f=>f.Entry).ToList();
        }
        void BinFoot(){
            var picks=BinPicks();
            bool enabled=listing!=null&&listing.Available&&picks.Count>0;
            bool duplicate=picks.GroupBy(e=>e.Original,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1);
            UpdateSelection(true,picks.Count,fileRows.Count);
            V("DBack",true);
            var restore=B("DRestore");restore.IsEnabled=enabled&&!duplicate;
            var remove=B("DAction");remove.IsEnabled=enabled;
            remove.Background=Ink("#B14336");remove.Content="永久删除所选";
            T("DFoot").Text="已选 "+Format.Count(picks.Count)+" 项  ·  "+BinAmount(picks)+
                (duplicate?"\n还原时同一位置只能选一个版本。":"");
        }
        static string BinSummary(BinEntry item){
            string name=item.Name;
            if(name.Length>30)name=name.Substring(0,17)+"…"+name.Substring(name.Length-11);
            string folder=item.Folder;
            if(folder.Length>41)folder=folder.Substring(0,18)+"…"+folder.Substring(folder.Length-20);
            return (item.IsFolder?"[文件夹] ":"")+name+"  ·  "+BinSizeLabel(item)+"\n"+folder;
        }
        void AskBin(bool restore){
            if(!Ready||current==null||current.Mode!=ActionType.Bin||!FileSelectionActive()||
               listing==null||!listing.Available||!B(restore?"DRestore":"DAction").IsEnabled)return;
            var picks=BinPicks();
            var known=new HashSet<BinEntry>(listing.Items);
            if(picks.Count==0||picks.Any(e=>e.Disk!=disk||!known.Contains(e)))return;
            intentVersion++;
            binPlan=new BinPlan{Scan=result,Picks=picks,Restore=restore,Intent=intentVersion};
            string count=Format.Count(picks.Count);
            T("CTitle").Text=restore?"将 "+disk.Letter+" 盘所选项目还原到原位置？":"永久删除 "+disk.Letter+" 盘回收站所选项目？";
            int folders=picks.Count(e=>e.IsFolder);
            T("CText").Text="已选 "+count+" 项"+(folders>0?"（含 "+Format.Count(folders)+" 个文件夹及其内容）":"")+"，"+BinAmount(picks)+"。"+
                (restore?"原文件夹不存在、不可用或已有同名项目时会跳过，不覆盖现有文件。":"永久删除后无法从回收站还原。未勾选的项目会保留。");
            T("CFiles").Text=String.Join("\n",picks.Take(3).Select(BinSummary))+(picks.Count>3?"\n另有 "+Format.Count(picks.Count-3)+" 项":"");
            T("CFiles").ToolTip=String.Join("\n",picks.Take(10).Select(e=>e.Original));
            B("Yes").Content=restore?"确认还原":"确认永久删除";
            B("Yes").Background=Ink(restore?"#087D78":"#B64036");
            E<Grid>("Overlay").IsEnabled=false;
            V("Confirm",true);B("No").Focus();
        }
        async Task CommitBin(){
            var plan=binPlan;
            if(plan==null||plan.Scan!=result||result==null||result.Disk!=disk||
               plan.Intent!=intentVersion||!plan.Picks.SequenceEqual(BinPicks())){
                CancelConfirm();T("DFoot").Text="选择已变化，请重新核对。";return;
            }
            var target=disk;
            var owner=new WindowInteropHelper(Window).Handle;
            HideDetails();
            if(!target.IsCurrent()){await Scan();return;}
            State(true,true);SetPrimary("等待系统",false,false);
            T("ScanStatus").Text=plan.Restore?"正在还原所选项目":"正在处理所选回收站项目";
            T("ScanNote").Text="请核对 Windows 的操作提示";
            T("Note").Text="仅处理 "+target.Letter+" 盘已确认的 "+Format.Count(plan.Picks.Count)+" 项。";
            BinResult report;
            try{report=await ShellWorker(()=>BinStore.Apply(owner,target,plan.Picks,plan.Restore));}
            catch{report=new BinResult{Uncertain=true,Requested=plan.Picks.Count};}
            finally{State(false,false);}
            if(closing){Window.Close();return;}
            string status=report.Message(plan.Restore);
            await Scan(status,report.Uncertain||report.Done!=plan.Picks.Count);
            if(!exiting&&Ready&&disk==target&&result.Disk==target&&!BlockingPanel&&result.Data[Area.Bin].Count>0){
                binFeedback=status;Inspect(result.Data[Area.Bin]);
            }
        }
    }
}
