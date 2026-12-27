using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ClearDrive {
    internal sealed partial class Page {
        // Keep the exact scan and file identities from the user's selection.
        // The worker will authorize each volume again using those identities.
        sealed class VolumePlan {
            public readonly DrivePage Page;
            public readonly ScanResult Preview;
            public readonly List<Section> Categories;
            public readonly List<Batch> Files;
            public readonly int FileCount;
            public readonly long Bytes;
            public string Report;
            public bool Warning;
            public long RemovedBytes;
            public int Removed;
            public VolumePlan(DrivePage page){
                Page=page;Preview=page.Snapshot;
                Categories=page.Chosen().ToList();
                Files=Categories.SelectMany(x=>x.Items).ToList();
                FileCount=Files.Sum(b=>b.Files.Count);
                Bytes=Files.Sum(x=>x.Bytes);
            }
            public bool Matches(){
                return Preview!=null&&Preview==Page.Snapshot&&Preview.Disk==Page.Disk&&
                    Categories.All(s=>s.Mode==ActionType.Basic)&&Categories.SequenceEqual(Page.Chosen())&&
                    FileCount>0&&Files.SequenceEqual(Categories.SelectMany(x=>x.Items));
            }
        }
        List<VolumePlan> batchPending;
        void ShowBatch(List<VolumePlan> plans,bool report){
            if(exiting||plans==null||plans.Count==0||busy||BlockingPanel)return;
            intentVersion++;
            batchPending=report?null:plans;
            var panel=E<StackPanel>("BatchRows");panel.Children.Clear();
            foreach(var plan in plans){
                var block=new StackPanel();
                var head=new DockPanel();
                var total=Label(Format.Size(report?plan.RemovedBytes:plan.Bytes),15,"#006F67",true);
                DockPanel.SetDock(total,Dock.Right);head.Children.Add(total);
                head.Children.Add(Label(plan.Page.Letter+" 盘",16,"#17394B",true));
                block.Children.Add(head);
                if(report){
                    var status=Label(plan.Report,13,plan.Warning?"#93510B":"#446272");
                    status.Margin=new Thickness(0,5,0,0);status.TextWrapping=TextWrapping.Wrap;block.Children.Add(status);
                }else{
                    foreach(var category in plan.Categories){
                        var line=new DockPanel{Margin=new Thickness(0,6,0,0)};
                        var amount=Label(Format.Count(category.Count)+" 个文件  ·  "+Format.Size(category.Bytes),13,"#435D6D");
                        DockPanel.SetDock(amount,Dock.Right);line.Children.Add(amount);
                        line.Children.Add(Label(category.Title,13,"#294757"));block.Children.Add(line);
                    }
                }
                var box=new Border{Background=Ink("#F1F6F8"),Padding=new Thickness(13,10,13,11),
                    CornerRadius=new CornerRadius(10),Margin=new Thickness(0,0,3,7),Child=block};
                panel.Children.Add(box);
            }
            T("BatchTitle").Text=report?(plans.Any(p=>p.Warning)?"查看清理结果":"清理完成"):"核对所选项目";
            T("BatchSummary").Text=report?
                "共清理 "+Format.Count(plans.Sum(p=>p.Removed))+" 个文件，文件大小合计 "+Format.Size(plans.Sum(p=>p.RemovedBytes))+"。":
                plans.Count+" 个盘  ·  "+plans.Sum(p=>p.Categories.Count)+" 类常规项目  ·  "+Format.Count(plans.Sum(p=>p.FileCount))+" 个文件  ·  "+Format.Size(plans.Sum(p=>p.Bytes));
            T("BatchInfo").Text=report?
                (result==null?"刷新未完成，请重新扫描后查看磁盘空间。":"以上为已删除文件的大小，实际可用空间以重新扫描的结果为准。"):
                "确认后将直接删除上面列出的常规文件，不经过回收站。「需确认」中的文件和回收站不受影响。";
            E<Border>("BatchWarning").Background=Ink(report?"#EAF4F5":"#FFF1DF");
            T("BatchInfo").Foreground=Ink(report?"#325D66":"#894407");
            B("BatchNo").Content=report?"知道了":"返回修改";
            V("BatchYes",!report);
            E<Grid>("Main").IsEnabled=false;
            V("BatchSheet",true);E<ScrollViewer>("BatchScroll").ScrollToTop();B("BatchNo").Focus();
        }
        void HideBatch(){
            if(!Visible("BatchSheet"))return;
            intentVersion++;
            batchPending=null;V("BatchSheet",false);
            E<StackPanel>("BatchRows").Children.Clear();
            E<Grid>("Main").IsEnabled=true;
            if(B("Go").IsEnabled&&B("Go").IsVisible)B("Go").Focus();else B("ScanAll").Focus();
        }
        internal void AskBatch(){
            if(!IsAll||busy||BlockingPanel||result==null)return;
            var plans=drivePages.Where(p=>p.Available&&p.Chosen().Any()).Select(p=>new VolumePlan(p)).ToList();
            if(plans.Count==0||plans.Any(p=>!p.Matches()))return;
            ShowBatch(plans,false);
        }
        async Task ConfirmBatch(){
            if(!IsAll||busy||batchPending==null||!Visible("BatchSheet")||exiting)return;
            var plans=batchPending;
            bool valid=plans.Count>0&&plans.Select(p=>p.Page).SequenceEqual(drivePages.Where(p=>p.Chosen().Any()))&&
                plans.All(p=>p.Matches())&&
                plans.Select(p=>p.Preview.Disk.Root).Distinct(StringComparer.OrdinalIgnoreCase).Count()==plans.Count;
            HideBatch();
            if(!valid){Notice("已选内容发生变化，请重新核对。",true);return;}
            foreach(var p in drivePages)p.Checked.Clear();
            var source=stop=new CancellationTokenSource();
            State(true,true);
            T("Note").Text="可随时停止。已经完成的清理无法撤销。";
            var bar=E<ProgressBar>("Progress");bar.IsIndeterminate=false;bar.Value=0;
            int total=plans.Sum(p=>p.FileCount);int done=0;
            try{
                foreach(var plan in plans){
                    if(source.IsCancellationRequested){plan.Report="已停止，未处理此盘。";plan.Warning=true;continue;}
                    T("ScanStatus").Text="正在复核并清理 "+plan.Page.Letter+" 盘";
                    T("ScanNote").Text="只清理已勾选的常规项目，跳过变化和占用中的文件";
                    int offset=done;int last=-1;
                    var update=new Progress<int>(value=>{
                        if(source==stop&&busy&&!exiting)bar.Value=Math.Max(bar.Value,value);
                    });
                    try{
                        if(!plan.Preview.Disk.IsCurrent()){
                            plan.Warning=true;plan.Report="磁盘已断开或发生变化，未处理。";continue;
                        }
                        var outcome=await Task.Run(()=>Actions.Clear(plan.Preview,plan.Files,ActionType.Basic,source.Token,(processed,n)=>{
                            int percent=(int)((offset+processed)*100L/Math.Max(1,total));
                            if(percent!=last){last=percent;((IProgress<int>)update).Report(percent);}
                        }));
                        plan.Removed=outcome.Removed;plan.RemovedBytes=outcome.Bytes;
                        plan.Warning=outcome.Skipped>0||outcome.Cancelled;
                        plan.Report=(outcome.Cancelled?"已停止，":"")+"清理 "+Format.Count(outcome.Removed)+" 个文件"+
                            (outcome.Skipped==0?"。":"，跳过 "+Format.Count(outcome.Skipped)+" 个。");
                    }catch{plan.Warning=true;plan.Report="本盘处理未完成，部分文件可能已清理。请重新扫描核对。";}
                    finally{done+=plan.FileCount;}
                }
            }finally{
                if(stop==source)stop=null;source.Dispose();
                State(false,false);
            }
            if(closing){Window.Close();return;}
            await ScanAll(true);
            if(!exiting)ShowBatch(plans,true);
        }
    }
}
