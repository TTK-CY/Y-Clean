using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Path=System.IO.Path;

[assembly:AssemblyTitle("逸清理")]
[assembly:AssemblyDescription("本地磁盘缓存扫描与清理工具")]
[assembly:AssemblyProduct("逸清理")]
[assembly:AssemblyVersion("1.4.0.0")]
[assembly:AssemblyFileVersion("1.4.0.0")]
[assembly:ComVisible(false)]
namespace ClearDrive {
    static class AppEntry {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        static void Activate(){
            using(var current=Process.GetCurrentProcess()) {
                foreach(var p in Process.GetProcessesByName(current.ProcessName))using(p)try{
                    if(p.Id==current.Id || p.SessionId!=current.SessionId || p.MainWindowHandle==IntPtr.Zero ||
                        !SafePath.Same(p.MainModule.FileName,current.MainModule.FileName))continue;
                    if(IsIconic(p.MainWindowHandle))ShowWindow(p.MainWindowHandle,9);
                    SetForegroundWindow(p.MainWindowHandle);return;
                }catch{}
            }
            MessageBox.Show("清理工具已在运行，请查看任务栏。","逸清理");
        }
        [STAThread] public static int Main() {
            bool first;
            using(var gate=new Mutex(true,@"Local\ClearDrive.UserCleanup.Portable.v1",out first)){
                if(!first){Activate();return 0;}
                try {
                    var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
                    app.DispatcherUnhandledException+=(o,e)=>{
                        e.Handled=true;
                        MessageBox.Show("出现意外错误，已停止后续操作。请关闭工具后重新扫描。","逸清理",MessageBoxButton.OK,MessageBoxImage.Warning);
                        app.Shutdown(1);
                    };
                    var page=new Page(new DiskLayout());
                    return app.Run(page.Window);
                }catch(Exception){
                    MessageBox.Show("无法启动。请确认使用 Windows 10 或 11，且系统已启用 .NET Framework 4.8。","逸清理",MessageBoxButton.OK,MessageBoxImage.Warning);
                    return 1;
                }finally{gate.ReleaseMutex();}
            }
        }
    }

    internal sealed class FileRow : INotifyPropertyChanged {
        internal Batch Batch;
        internal BinEntry Entry;
        internal Action Change;
        bool check;
        public event PropertyChangedEventHandler PropertyChanged;
        static readonly PropertyChangedEventArgs CheckChanged=new PropertyChangedEventArgs("Checked");
        public string Title{get;set;}
        public string Note{get;set;}
        public string Tip{get;set;}
        public string Amount{get;set;}
        internal long Bytes;
        public string Location{get;set;}
        public Visibility Checkbox{get;set;}
        public Visibility Link{get{return String.IsNullOrEmpty(Location)?Visibility.Collapsed:Visibility.Visible;}}
        public bool Checked{get{return check;}set{SetChecked(value,true);}}
        internal void SetChecked(bool value,bool updateSummary){
            if(check==value)return;
            check=value;
            var notify=PropertyChanged;
            if(notify!=null)notify(this,CheckChanged);
            if(updateSummary&&Change!=null)Change();
        }
    }

    internal sealed partial class Page {
        internal readonly Window Window;
        DiskLayout disk;
        Dictionary<Area,bool> selected=new Dictionary<Area,bool>();
        CancellationTokenSource stop;
        int days=7;
        long intentVersion;
        bool showReview,busy,cleaning,closing,opened,exiting;
        internal ScanResult result;
        internal bool Ready {get{return !busy && result!=null;}}
        internal T E<T>(string name)where T:class {return (T)Window.FindName(name);}
        Button B(string name){return E<Button>(name);}
        TextBlock T(string name){return E<TextBlock>(name);}
        void V(string name,bool show){E<UIElement>(name).Visibility=show?Visibility.Visible:Visibility.Collapsed;}
        bool Visible(string name){return E<UIElement>(name).Visibility==Visibility.Visible;}
        Style Style(string key){return (Style)Window.FindResource(key);}
        static Brush Ink(string color) {
            var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));b.Freeze();return b;
        }
        static object Load(string res) {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(res)){
                if(stream==null)throw new FileNotFoundException(res);
                return XamlReader.Load(stream);
            }
        }
        internal Page(DiskLayout layout,bool auto=true) {
            disk=layout;
            Window=(Window)Load("Window.xaml");
            var area=SystemParameters.WorkArea;
            Window.MinHeight=Math.Min(Window.MinHeight,Math.Max(240,area.Height-12));
            Window.MinWidth=Math.Min(Window.MinWidth,Math.Max(340,area.Width-12));
            Window.Height=Math.Min(Window.Height,Math.Max(Window.MinHeight,area.Height-24));
            Window.Width=Math.Min(Window.Width,Math.Max(Window.MinWidth,area.Width-24));
            SetupDrivePicker();
            SetupAllDrives();
            chooseDataTab=disk.IsData;
            E<ContentControl>("Logo").Content=Load("Logo.xaml");
            WindowChrome.SetWindowChrome(Window,new WindowChrome{
                CaptionHeight=50,GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),
                ResizeBorderThickness=new Thickness(6),UseAeroCaptionButtons=false
            });
            Window.StateChanged+=(o,e)=>{
                bool max=Window.WindowState==WindowState.Maximized;
                E<Grid>("Root").Margin=new Thickness(max?7:0);
                Fit();
            };
            Window.SizeChanged+=(o,e)=>Fit();
            E<ScrollViewer>("Scroll").SizeChanged+=(o,e)=>Fit();
            B("Close").Click+=(o,e)=>Window.Close();
            B("Maximize").Click+=(o,e)=>Window.WindowState=Window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
            B("Minimize").Click+=(o,e)=>Window.WindowState=WindowState.Minimized;
            B("Rescan").Click+=async(o,e)=>{if(!busy)await Scan();};
            B("Basic").Click+=(o,e)=>Switch(false);
            B("Review").Click+=(o,e)=>Switch(true);
            B("Days").Click+=(o,e)=>ChooseDays();
            E<CheckBox>("Recent").Click+=async(o,e)=>{if(!busy)await Scan();};
            BindAction(B("Go"),Go);
            BindAction(B("TaskAction"),TaskAction);
            B("ToastClose").Click+=(o,e)=>V("Toast",false);
            Window.PreviewKeyDown+=Keys;
            Window.Closing+=(o,e)=>{
                if(cleaning){
                    e.Cancel=true;closing=true;
                    if(stop!=null)stop.Cancel();
                    T("ScanStatus").Text="正在安全停止";return;
                }
                exiting=true;if(stop!=null)stop.Cancel();
            };
            WireDetails();
            WireSelection();
            if(auto)Window.ContentRendered+=async(o,e)=>{if(!opened){opened=true;await Scan();}};
        }
        // WPF may keep a Button pressed across an async refresh. Accept the
        // release only if the view, selection and operation still match the press.
        void BindAction(Button button,Func<Task> action){
            long version=-1,sequence=0;
            Action begin=()=>{version=intentVersion;sequence++;};
            Action release=()=>{
                long token=sequence;
                Window.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                    if(sequence==token)version=-1;
                }));
            };
            button.PreviewMouseLeftButtonDown+=(o,e)=>begin();
            button.PreviewMouseLeftButtonUp+=(o,e)=>release();
            button.PreviewKeyDown+=(o,e)=>{
                if(e.Key!=Key.Space && e.Key!=Key.Return)return;
                if(e.IsRepeat){e.Handled=true;return;}
                begin();
            };
            button.PreviewKeyUp+=(o,e)=>{if(e.Key==Key.Space||e.Key==Key.Return)release();};
            button.Click+=async(o,e)=>{
                long original=version;
                version=-1;
                if(original>=0&&original!=intentVersion){
                    e.Handled=true;
                    if(!busy&&!Visible("Overlay")&&button==B("Go"))
                        Notice("清单已变化，本次未执行清理。请核对后重新点击。",true);
                    return;
                }
                if(button.IsVisible&&button.IsEnabled)await action();
            };
        }
        void Fit(){
            if(Window.ActualWidth<1||Window.ActualHeight<1)return;
            Grid root=E<Grid>("Root");
            double width=Window.ActualWidth-root.Margin.Left-root.Margin.Right;
            double height=Window.ActualHeight-root.Margin.Top-root.Margin.Bottom;
            double scale=Math.Max(.1,Math.Min(1,Math.Min(width/670.0,height/520.0)));
            var zoom=root.LayoutTransform as ScaleTransform;
            if(zoom==null||Math.Abs(zoom.ScaleX-scale)>.00001){
                root.LayoutTransform=new ScaleTransform(scale,scale);
                var chrome=WindowChrome.GetWindowChrome(Window);
                if(chrome!=null&&!chrome.IsFrozen)chrome.CaptionHeight=50*scale;
            }
            bool small=height/scale<635;
            V("Hero",!IsAll&&!small);V("MiniHero",!IsAll&&small);V("AllHero",IsAll);
            double allHeight=(small?117:height/scale<675?137:154)+(IsAll&&drivePages.Count>4?18:0);
            E<RowDefinition>("HeroHeight").Height=new GridLength(IsAll?allHeight:small?55:height/scale<675?135:154);
            if(IsAll){
                E<RowDefinition>("AllHeadingHeight").Height=new GridLength(small?27:36);
                ResizeCards();
            }
            double size=Math.Max(55,Math.Min(disk.IsData?104:89,(E<ScrollViewer>("Scroll").ActualHeight-1)/(disk.IsData?3.0:4.0)));
            if(!showReview)foreach(FrameworkElement row in E<StackPanel>("Rows").Children)row.Height=Math.Floor(size);
        }
        async void Keys(object sender,KeyEventArgs e) {
            if(e.Key==Key.A&&SelectionShortcut(Keyboard.Modifiers,e.IsRepeat)){e.Handled=true;return;}
            if(Visible("BatchSheet")){
                if(e.Key==Key.Escape){HideBatch();e.Handled=true;}
                else if(e.Key==Key.F1||e.Key==Key.F5)e.Handled=true;
                return;
            }
            if(Visible("DrivePicker")){
                if(e.Key==Key.Escape){CloseDrives();e.Handled=true;}
                else if(e.Key==Key.F1||e.Key==Key.F5)e.Handled=true;
                return;
            }
            if(e.Key==Key.Escape){
                if(Visible("Confirm"))CancelConfirm();
                else if(Visible("Overlay"))HideDetails();
                else if(busy&&stop!=null)stop.Cancel();
                else if(Visible("Toast"))V("Toast",false);
                e.Handled=true;
            }else if(e.Key==Key.F5&&!busy&&!Visible("Overlay")){e.Handled=true;await Scan();}
            else if(e.Key==Key.F1&&!busy&&!Visible("Overlay")){e.Handled=true;Help();}
        }
        void ChooseDays() {
            if(busy)return;
            var menu=new ContextMenu{PlacementTarget=B("Days"),Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,
                FontFamily=Window.FontFamily,FontSize=14,MinWidth=155};
            foreach(int d in new[]{7,14,30}){
                int choice=d;
                var item=new MenuItem{Header="保留最近 "+choice+" 天",IsChecked=days==d,Padding=new Thickness(8,5,15,5)};
                item.Click+=async(o,e)=>{if(days==choice||busy)return;days=choice;T("DaysLabel").Text="保留最近 "+days+" 天";await Scan();};
                menu.Items.Add(item);
            }
            menu.IsOpen=true;
        }
        void Switch(bool review) {
            if(busy||result==null||Visible("DrivePicker")||Visible("BatchSheet"))return;
            intentVersion++;
            showReview=review;
            B("Review").Foreground=Ink(review?"#007B73":"#526A7E");
            B("Basic").Foreground=Ink(review?"#526A7E":"#007B73");
            V("ReviewOn",review);V("BasicOn",!review);V("Days",!review);V("Recent",review);
            V("ForgetFolder",review&&disk.IsData&&extraFolder!=null);
            V("MoreTools",IsAll&&review);
            if(IsAll){
                activePage.Review=review;
                B("MoreTools").Content=disk.IsData?(extraFolder==null?"选择文件夹…":"更换文件夹…"):"存储设置  ↗";
            }
            Populate();
        }
        void SetSpace(long bytes,long total){
            var parts=Format.Size(bytes).Split(' ');
            T("FreeNumber").Text=parts[0];T("FreeUnit").Text=parts[1];
            double frac=total<=0?0:Math.Min(1,Math.Max(0,bytes/(double)total));
            T("Used").Text="已用 "+Format.Size(total-bytes)+"  ·  "+((1-frac)*100).ToString("0.0",CultureInfo.InvariantCulture)+"%";
            T("Total").Text="共 "+Format.Size(total);
            T("MiniFree").Text=disk.Letter+" 盘可用  "+Format.Size(bytes);
            T("MiniTotal").Text="已用 "+Format.Size(total-bytes)+"   /   共 "+Format.Size(total);
            E<ColumnDefinition>("BarUsed").Width=new GridLength(1-frac,GridUnitType.Star);
            E<ColumnDefinition>("BarFree").Width=new GridLength(frac,GridUnitType.Star);
            E<Border>("UsageBar").Background=Ink(frac<.10?"#FFC57F":"#61DECA");
        }
        void Notice(string message,bool warn=false) {
            if(exiting)return;
            E<Border>("Toast").Background=Ink(warn?"#FFF0D9":"#DEF3EA");
            T("Message").Foreground=Ink(warn?"#89510D":"#155C52");T("Message").Text=message;
            V("Toast",!String.IsNullOrEmpty(message));
        }
        void State(bool active,bool remove) {
            intentVersion++;
            busy=active;cleaning=active&&remove;
            foreach(string id in new[]{"Basic","Review","Days","Recent","Rescan","Help","DriveButton","ForgetFolder","ScanAll","SingleButton","MoreTools","AllCards"})E<UIElement>(id).IsEnabled=!active;
            V("Scroll",!active);V("Loading",active);
            if(!active)return;
            T("Summary").ToolTip=null;
            V("Toast",false);V("Broom",false);V("ClearPicks",false);V("BasicSelection",false);
            B("PickAllDrives").IsEnabled=false;
            T("ScanStatus").Text=remove?"正在复核文件":"正在扫描";
            T("ScanNote").Text=remove?"跳过已变化、占用中或不再符合条件的文件":"只读取文件信息，不会自动删除";
            V("Progress",true);E<ProgressBar>("Progress").IsIndeterminate=true;
            T("Summary").Text=remove?"正在处理":"正在扫描";
            T("Note").Text=remove?"可以随时停止，已完成的操作会保留。":"仅扫描 "+disk.Letter+" 盘的指定位置，不会自动删除。";
            T("Selected").Text="";T("EstSize").Text="";
            SetPrimary(remove?"停止清理":"取消扫描",true,false);
        }
        void SetPrimary(string text,bool enable,bool broom){
            // Never recycle the cancel/retry control for destructive actions. A
            // held mouse or Space press can be released after scanning completes.
            B("Go").IsEnabled=broom&&enable;
            B("TaskAction").IsEnabled=!broom&&enable;
            V("Go",broom);V("TaskAction",!broom);
            if(!broom){
                B("TaskAction").Content=text;
                B("TaskAction").ToolTip=disk.IsData&&showReview&&!busy&&result!=null?
                    "查看 "+disk.Letter+" 盘指定文件夹及下两层中至少 100 MB 的视频、压缩包和安装包。":null;
                AutomationProperties.SetName(B("TaskAction"),text);
            }
        }

        internal async Task Scan(string completion=null,bool warning=false) {
            if(exiting || busy||Visible("DrivePicker")||Visible("Overlay")||Visible("BatchSheet"))return;
            var source=stop=new CancellationTokenSource();
            bool recent=E<CheckBox>("Recent").IsChecked==true;
            State(true,false);result=null;
            try{
                if(!disk.IsCurrent()){Fail("磁盘已断开或发生变化","请点左上角「切换磁盘」重新选择。");return;}
                var volume=new DriveInfo(disk.Drive);
                SetSpace(volume.AvailableFreeSpace,volume.TotalSize);
                if(!disk.Supported){Fail("目录不在系统盘或已被重定向","为保护其他磁盘和云端文件，本次没有执行清理。");return;}
                var progress=new Progress<string>(s=>{if(busy&&source==stop&&!exiting)T("ScanStatus").Text="正在检查"+s;});
                var target=disk;
                string extra=extraFolder;
                var snapshot=await Task.Run(()=>new Scanner(target,days,source.Token,null,recent,extra).Run(((IProgress<string>)progress).Report));
                source.Token.ThrowIfCancellationRequested();
                if(exiting)return;
                if(target!=disk||!target.IsCurrent()){Fail("磁盘已发生变化","请重新选择磁盘。");return;}
                bool missing=extra!=null&&snapshot.ExtraFolder==null;
                extraFolder=snapshot.ExtraFolder;
                if(IsAll)activePage.Replace(snapshot);
                Present(snapshot);
                if(completion!=null)Notice(completion,warning);
                else if(missing)Notice("自选目录已不可用，已从扫描范围移除。",true);
                else if(snapshot.Data.Values.Any(s=>s.Partial))Notice("部分位置无法完整读取，已跳过。只显示已核实的文件。",true);
            }catch(OperationCanceledException){
                if(!exiting&&IsAll&&completion==null&&activePage.Available&&disk.IsCurrent()){
                    State(false,false);ShowPage(activePage);
                    Notice("本盘重扫已取消，保留原有结果和勾选。",true);
                }else Fail("扫描已取消","请重新扫描后核对当前盘的结果。");
            }
            catch(Exception){Fail("本次扫描未完成","请检查 "+disk.Letter+" 盘是否可用，或切换磁盘重试。");}
            finally{
                if(!exiting && result==null && !String.IsNullOrEmpty(completion))Notice(completion,warning);
                if(source==stop)stop=null;source.Dispose();
            }
        }
        void Fail(string title,string note){
            if(exiting)return;
            if(IsAll&&FailActive(title,note))return;
            State(false,false);V("Scroll",false);V("Loading",true);V("Progress",false);
            result=null;
            if(!disk.IsCurrent()){
                T("FreeNumber").Text="—";T("FreeUnit").Text="";
                T("Used").Text="磁盘不可用";T("Total").Text="";
                T("MiniFree").Text=disk.Letter+" 盘不可用";T("MiniTotal").Text="";
                E<ColumnDefinition>("BarUsed").Width=new GridLength(1,GridUnitType.Star);
                E<ColumnDefinition>("BarFree").Width=new GridLength(0,GridUnitType.Star);
            }
            foreach(string id in new[]{"Basic","Review","Days","Recent"})E<UIElement>(id).IsEnabled=false;
            E<StackPanel>("Rows").Children.Clear();
            B("Review").ToolTip="重新扫描后可查看结果";
            V("ReviewBadge",false);
            T("ScanStatus").Text=title;T("ScanNote").Text=note;
            T("Summary").Text="暂无扫描结果";T("Note").Text="请重新扫描后再清理。";
            SetPrimary("重新扫描",true,false);
        }
        void UpdateReviewBadge(){
            int alerts=result.Review.Count(x=>x.Count>0&&x.Mode!=ActionType.Inspect);
            V("ReviewBadge",alerts>0);
            T("ReviewCount").Text=alerts.ToString(CultureInfo.InvariantCulture);
            B("Review").ToolTip=alerts+" 类项目需单独核对，不会被自动清理";
        }
        internal void Present(ScanResult data){
            if(data.Disk!=disk)throw new InvalidOperationException("扫描结果与当前磁盘不符。");
            result=data;State(false,false);
            SetSpace(result.Free,result.Total);
            UpdateReviewBadge();
            foreach(var item in result.Basic)if(!selected.ContainsKey(item.Id))selected[item.Id]=!IsAll;
            if(chooseDataTab){
                showReview=!result.Basic.Any(x=>x.Count>0);
                chooseDataTab=false;
            }
            Switch(showReview);
            Window.Dispatcher.BeginInvoke(new Action(Fit),DispatcherPriority.Background);
        }
        async Task TaskAction(){
            if(!B("TaskAction").IsVisible||!B("TaskAction").IsEnabled||Visible("Overlay"))return;
            if(busy){
                if(stop!=null)stop.Cancel();SetPrimary("正在停止",false,false);return;
            }
            if(result==null){await Scan();return;}
            if(!showReview&&disk.IsData){Switch(true);return;}
            if(showReview&&disk.IsData){
                if(!disk.IsCurrent()){await Scan();return;}
                await PickFolder();return;
            }
            if(showReview)TryOpen(NativeShell.Storage);
        }
        async Task Go(){
            if(busy||result==null||Visible("Overlay")||Visible("BatchSheet")||!B("Go").IsVisible||!B("Go").IsEnabled)return;
            if(IsAll){AskBatch();return;}
            if(showReview)return;
            var plan=result.Basic.Where(s=>selected[s.Id]).SelectMany(s=>s.Items).ToList();
            if(plan.Count==0)return;
            await Clean(plan,ActionType.Basic);
        }
        async Task Clean(List<Batch> plan,ActionType type) {
            if(busy||result==null||plan.Count==0)return;
            var snapshot=result;
            var source=stop=new CancellationTokenSource();
            State(true,true);
            string info="";bool warn=false;
            try{
                int last=-1;
                var prog=new Progress<int>(v=>{
                    if(!busy||stop!=source||exiting)return;
                    E<ProgressBar>("Progress").IsIndeterminate=false;E<ProgressBar>("Progress").Value=v;
                    T("ScanStatus").Text="正在清理  "+v+"%";
                });
                var r=await Task.Run(()=>Actions.Clear(snapshot,plan,type,source.Token,(done,count)=>{
                    int percentage=count>0?(int)(done*100L/count):100;
                    if(last!=percentage){last=percentage;((IProgress<int>)prog).Report(percentage);}
                }));
                info=(r.Cancelled?"已停止":"处理完成")+"  ·  已清理 "+Format.Count(r.Removed)+" 个文件（"+Format.Size(r.Bytes)+"）";
                if(r.Skipped>0)info+="  ·  跳过 "+Format.Count(r.Skipped)+" 个";
                if(r.After>r.Before)info+="  ·  可用空间增加 "+Format.Size(r.After-r.Before);
                else info+="  ·  可用空间 "+Format.Size(r.After);
                warn=r.Cancelled||r.Skipped>0;
            }catch{warn=true;info="清理中断，部分操作可能已完成。请查看重新扫描的结果。";}
            finally {
                if(stop==source)stop=null;source.Dispose();
                State(false,false);
            }
            if(closing){Window.Close();return;}
            await Scan(info,warn);
        }
        void TryOpen(Action request){
            try{request();}catch{
                MessageBox.Show(Window,"无法打开该位置，请确认文件仍然存在或通过 Windows 设置查看。","无法打开",MessageBoxButton.OK,MessageBoxImage.Information);
            }
        }
        void Footer(){
            if(result==null||busy)return;
            UpdateBasicSelection();
            T("Summary").ToolTip=null;
            T("Summary").MaxWidth=Double.PositiveInfinity;
            T("Selected").Text="";T("EstSize").Text="";
            if(IsAll){AllFooter();return;}
            if(showReview){
                T("Summary").Text=disk.IsData&&!result.Basic.Any(s=>s.Count>0)?disk.Letter+" 盘暂无常规清理项":"仅供逐项确认";
                T("Note").Text="本页内容不参与一键清理。移入回收站后仍会占用磁盘空间。";
                if(extraFolder!=null){
                    T("Summary").Text="自选目录  ·  "+Path.GetFileName(extraFolder);
                    T("Summary").TextTrimming=TextTrimming.CharacterEllipsis;
                    T("Summary").MaxWidth=350;
                    T("Summary").ToolTip=extraFolder;
                }else if(disk.IsData)T("Note").Text="可另选本盘文件夹查找大文件。此页不参与一键清理。";
                SetPrimary(disk.IsData?(extraFolder==null?"选择文件夹…":"更换文件夹…"):"系统存储设置  ↗",true,false);return;
            }
            long n=result.Basic.Where(s=>selected[s.Id]).Sum(s=>s.Count);
            long bytes=result.Basic.Where(s=>selected[s.Id]).Sum(s=>s.Bytes);
            if(n>0){
                T("Summary").Text="预计清理";T("EstSize").Text=Format.Size(bytes);
                T("Selected").Text="·  "+Format.Count(n)+" 个文件";
                T("Note").Text="仅直接删除 "+disk.Letter+" 盘已勾选的旧缓存、日志和临时文件，不经过回收站。";
            }else if(result.Basic.Any(s=>s.Count>0)){
                T("Summary").Text="尚未选择项目";T("Note").Text="勾选要处理的项目，点击所在行可查看明细。";
            }else{
                int a=result.Review.Count(x=>x.Count>0&&x.Mode!=ActionType.Inspect);
                T("Summary").Text="暂无可清理的旧缓存";
                T("Note").Text=a>0?"另有 "+a+" 类项目可在「需确认」中查看，不会自动删除。":"已保留最近使用和正在占用的文件。";
                if(disk.IsData){SetPrimary("查看需确认项",true,false);return;}
            }
            SetPrimary("一键清理",n>0,true);
        }
    }
}

