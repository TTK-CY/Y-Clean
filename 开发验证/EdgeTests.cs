using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ClearDrive {
  internal static class EdgeTests {
    static int good,bad;
    static string root,stage;
    static DiskLayout disk;
    static Page page;
    static string Here(params string[] paths){return Path.Combine(paths);}
    static string Sample(string dir,string name,int days=62,long length=512) {
      if(!SafePath.Inside(dir,root)||Path.GetFileName(name)!=name)throw new InvalidOperationException("invalid test path");
      Directory.CreateDirectory(dir);
      if(!SafePath.Ordinary(dir))throw new InvalidOperationException("nonlocal test path");
      string full=Path.Combine(dir,name);
      using(var h=new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None))h.SetLength(length);
      var t=DateTime.UtcNow.AddDays(-days);
      File.SetCreationTimeUtc(full,t);File.SetLastWriteTimeUtc(full,t);File.SetLastAccessTimeUtc(full,t);
      return full;
    }
    static void Clean(string path){
      if((!SafePath.Same(path,root)&&!SafePath.Inside(path,root))||!SafePath.Ordinary(path))throw new InvalidOperationException("outside fixture");
      var dir=new DirectoryInfo(path);
      foreach(var f in dir.GetFiles()){
         if((f.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("linked fixture");
         f.Delete();
      }
      foreach(var sub in dir.GetDirectories())Clean(sub.FullName);
      dir.Delete(false);
    }
    static void Check(bool passed,string label) {
      if(passed)good++;else bad++;
      Console.WriteLine((passed?"PASS  ":"FAIL  ")+label);
    }
    static void NewDisk(string key){
      string folder=Path.Combine(root,key);
      Directory.CreateDirectory(folder);
      disk=new DiskLayout(folder);
    }
    static ScanResult Read(int days=7,bool recent=false){
      return new Scanner(disk,days,CancellationToken.None,null,recent).Run();
    }
    static bool Found(ScanResult s,string path) {return s.Data.Values.SelectMany(c=>c.Items).SelectMany(x=>x.Files).Any(v=>v.PathName==path);}
    static List<Batch> Plan(ScanResult s) {return s.Basic.SelectMany(c=>c.Items).ToList();}
    static Outcome Remove(ScanResult s,List<Batch> plan) {
      if(!SafePath.Inside(s.Disk.Profile,root))throw new InvalidOperationException("wrong test disk");
      return Actions.Clear(s,plan,ActionType.Basic,CancellationToken.None,null);
    }

    static void BulkTest(){
       NewDisk("高负载 · 测试(只使用样本)");
       var sw=Stopwatch.StartNew();
       string simple=Here(disk.Roam,@"obs-studio\plugin_config\obs-browser\Code Cache\js");
       string nv=Here(disk.Local,@"NVIDIA\DXCache");
       string idx=Sample(simple,"index");
       string sig=Sample(Here(simple,"index-dir"),"the-real-index");
       int n=3000;
       for(int k=0;k<n;k++){
           Sample(simple,k.ToString("x16")+"_0",38,512);
           Sample(nv,k.ToString("x16")+".nvph",67,1024);
       }
       string protect=Sample(Here(disk.Roam,@"obs-studio\plugin_config\obs-browser"),"Login Data");
       string unrecognized=Sample(nv,"2026家人照片.jpg");
       string fresh=Sample(nv,"fedcba9876543210.nvph",1);
       int initial=Process.GetCurrentProcess().HandleCount;
       Console.WriteLine("METRIC setup "+sw.ElapsedMilliseconds+" ms");
       sw.Restart();var bulk=Read();
       long ms=sw.ElapsedMilliseconds;
       Console.WriteLine("METRIC scan "+ms+" ms count="+bulk.Basic.Sum(x=>x.Count));
       Check(bulk.Basic.Sum(x=>x.Count)==n*2+2&&bulk.Basic.Sum(x=>x.Bytes)==n*1536L+1024,"6002 eligible files counted exactly once");
       var lastAccess=File.GetLastAccessTimeUtc(idx);
       Check(lastAccess<DateTime.UtcNow.AddDays(-35),"cache preview does not update sample last-access timestamp");
       var again=Read();
       Check(Plan(again).Sum(x=>x.Bytes)==Plan(bulk).Sum(x=>x.Bytes),"identical totals on subsequent scan");
       var pending=Plan(bulk);
       int last=-1;bool monotonic=true;
       sw.Restart();
       var clean=Actions.Clear(bulk,pending,ActionType.Basic,CancellationToken.None,(done,count)=>{
           if(done<last||done>count)monotonic=false;last=done;
       });
       var after=Process.GetCurrentProcess().HandleCount;
       Console.WriteLine("METRIC cleanup "+sw.ElapsedMilliseconds+" ms logical bytes="+clean.Bytes+" handles delta="+(after-initial));
       Check(clean.Removed==n*2+2&&clean.Skipped==0&&clean.Bytes==n*1536L+1024,"bulk count and logical size match disk contents");
       Check(monotonic&&last==n*2+2,"progress is monotonic and reaches full count");
       Check(!File.Exists(idx)&&!File.Exists(sig)&&Directory.GetFiles(simple).Length==0&&Directory.GetFiles(nv).Length==2,"bulk cleanup touches only expected paths");
       Check(File.Exists(protect)&&File.Exists(unrecognized)&&File.Exists(fresh),"login state, unexpected media and recent cache preserved");
       Check(after-initial<80,"batch closes all bulk file handles");
       var rerun=Remove(bulk,pending);
       Check(rerun.Removed==0&&rerun.Skipped==n*2+2,"repeating stale batch cannot delete new content");
    }
    static void IOTests(){
      NewDisk("A");
      string nv=Here(disk.Local,@"NVIDIA\DXCache");
      string cache=Sample(nv,"1abcdefa01230123.nvph",65,3*1024*1024);
      string large=Sample(disk.Downloads,"锁定中的大文件.7z",60,51L*1024*1024);
      using(var handle=new FileStream(cache,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
      using(var h2=new FileStream(large,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
        var s=Read();
        Check(!Found(s,cache),"locked cache is not counted as available");
        Check(!Found(s,large),"locked personal file is not presented as actionable");
        var r=Remove(s,Plan(s));Check(r.Removed==0&&File.Exists(cache),"locked cache cannot be removed");
      }
      var released=Read();
      Check(Found(released,cache)&&Found(released,large),"released handles allow fresh scan");
      string old=Sample(nv,"1122222222222222.nvph",15);
      string six=Sample(nv,"1199999999999999.nvph",6);
      Check(Found(Read(14),old)&&!Found(Read(30),old)&&!Found(Read(7),six),"7, 14 and 30 day filters");
      var snapshot=Read();
      File.SetLastAccessTimeUtc(old,DateTime.UtcNow);
      var removed=Remove(snapshot,Plan(snapshot));
      Check(File.Exists(old)&&File.Exists(six)&&!File.Exists(cache)&&removed.Skipped==1,"file accessed after preview is protected");
      var part=Sample(disk.Downloads,"仍在下载.iso",50,52428801);
      var marker=Sample(disk.Downloads,"仍在下载.iso.aria2",1);
      string ab=Sample(disk.Downloads,"下载器.partial",60,52428801);
      string xl=Sample(disk.Downloads,"下载中.xltd",60,52428801);
      string qb=Sample(disk.Downloads,"下载中.!qB",60,52428801);
      var s1=Read(7,true);
      Check(!Found(s1,part)&&!Found(s1,marker),"skip download with adjacent .aria2 state file");
      Check(!Found(s1,ab)&&!Found(s1,xl)&&!Found(s1,qb),"ignore common partial download formats even when recent is enabled");
      string changed=Sample(disk.Downloads,"unconfirmed.zip",80,52428801);
      var snap=Read();
      var chosen=snap.Data[Area.Downloads].Items.Where(x=>x.Key==changed).ToList();
      Sample(disk.Downloads,"unconfirmed.zip.aria2",0);
      Check(chosen.Count==1&&Actions.Authorize(snap,chosen,ActionType.Recycle,CancellationToken.None).Count==0,"download state introduced after preview blocks authorisation");
      string right=Sample(disk.Downloads,"边界值 演示 [001] #.zip",45,50*1024*1024);
      string small=Sample(disk.Downloads,"small.zip",45,50*1024*1024-1);
      string future=Sample(disk.Downloads,"future.zip",-1,50*1024*1024);
      var latest=Read(7,true);
      Check(Found(latest,right)&&!Found(latest,small)&&!Found(latest,future),"exact size threshold, punctuation, Unicode and future dates");
      Check(!SafePath.Inside(disk.Profile+"-other",disk.Profile)&&!SafePath.Ordinary(Here(disk.Local,"..","Local")),"sibling and non-normalized path rejected");
      NewDisk("B");
      string web=Here(disk.Roam,@"obs-studio\plugin_config\obs-browser\Cache\Cache_Data");
      string idx=Sample(web,"index");
      string ch=Sample(web,"e4290346b0e21645_0");
      string sub=Sample(Here(web,"index-dir"),"the-real-index");
      string rootCookie=Sample(Here(disk.Roam,@"obs-studio\plugin_config\obs-browser"),"Cookies");
      var webScan=Read();Check(Found(webScan,idx)&&Found(webScan,ch)&&Found(webScan,sub),"Chromium simple cache with index-dir is detected");
      Sample(Here(web,"other"),"KeepMe.txt");
      var w2=Read();Check(!Found(w2,idx)&&!Found(w2,ch)&&!Found(w2,rootCookie),"unknown tree inside a cache causes conservative skip");
      NewDisk("C");
      string d3=Here(disk.Local,@"D3DSCache\1122334455667788");
      string db=Sample(d3,"61A7DA5A-EF04-4CCC-BC3A-1C729D6AD968.dxcache");
      var pre=Read();Sample(d3,Path.GetFileName(db)+"-journal",0);
      Check(Found(pre,db)&&Remove(pre,Plan(pre)).Removed==0&&File.Exists(db),"new SQLite journal vetoes the whole group");
      string df=Sample(d3,"75A7DA5A-EF04-4CCC-BC3A-1C729D6AD968.dxcache");
      string shm=Sample(d3,Path.GetFileName(df)+"-shm");
      var mixed=Read();using(var h=new FileStream(shm,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
        Check(Remove(mixed,Plan(mixed)).Removed==0&&File.Exists(df)&&File.Exists(shm),"one busy file protects all cache partners");
      }
      NewDisk("D");
      string loc=Here(disk.Local,@"NVIDIA\DXCache");
      for(int i=0;i<36;i++)Sample(loc,i.ToString("x16")+".nvph",46,5000+i);
      var data=Read();
      var cancel=new CancellationTokenSource();
      var r2=Actions.Clear(data,Plan(data),ActionType.Basic,cancel.Token,(n,count)=>{if(n==4)cancel.Cancel();});
      Check(r2.Cancelled&&r2.Removed==4 && r2.Skipped==32&&Directory.GetFiles(loc).Length==32,"cancel in-flight deletion after four units");
      var remain=Read();var done=Remove(remain,Plan(remain));
      Check(done.Removed==32&&Read().Basic.Sum(x=>x.Count)==0,"remaining work can be resumed without stale counts");
    }

    static T UI<T>(string name) where T:class{return page.E<T>(name);}
    static Button B(string id){return UI<Button>(id);}
    static Button TaskButton(){return B("TaskAction")??B("Go");}
    static string TaskText(){return B("TaskAction")!=null?(string)B("TaskAction").Content:Text("ActionText");}
    static string Text(string id){return UI<TextBlock>(id).Text;}
    static void Click(Button b) {
        if(page.result!=null&&!SafePath.Inside(page.result.Disk.Profile,root))throw new Exception("unexpected disk");
        if(!b.IsEnabled||b.Visibility!=Visibility.Visible)throw new Exception("disabled "+b.Name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
    }
    static void Tap(string name){Click(B(name));}
    static void Select(Area id){
        Click(UI<StackPanel>("Rows").Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<Button>()).Single(b=>b.Tag is Area&&(Area)b.Tag==id));
    }
    static T Find<T>(DependencyObject scope)where T:DependencyObject{
       var match=scope as T;
       if(match!=null)return match;
       for(int n=0;n<VisualTreeHelper.GetChildrenCount(scope);n++){
           match=Find<T>(VisualTreeHelper.GetChild(scope,n));if(match!=null)return match;
       }
       return null;
    }
    static void KeyDown(Key key){
       var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(page.Window),Environment.TickCount,key);
       args.RoutedEvent=Keyboard.PreviewKeyDownEvent;page.Window.RaiseEvent(args);
    }
    static void KeyButton(Button b,bool down){
        var ev=down?Keyboard.KeyDownEvent:Keyboard.KeyUpEvent;
        var pre=down?Keyboard.PreviewKeyDownEvent:Keyboard.PreviewKeyUpEvent;
        var a=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(page.Window),Environment.TickCount,Key.Space);
        a.RoutedEvent=pre;b.RaiseEvent(a);
        if(!a.Handled){a.RoutedEvent=ev;b.RaiseEvent(a);}
    }
    static void Snap(string name){
        Grid main=UI<Grid>("Root");main.UpdateLayout();
        var pic=new RenderTargetBitmap((int)page.Window.ActualWidth,(int)page.Window.ActualHeight,96,96,PixelFormats.Pbgra32);
        pic.Render(main);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(pic));
        using(var h=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png")))encoder.Save(h);
    }
    static async Task Idle(){
        for(int k=0;k<500&&!page.Ready;k++)await Task.Delay(15);
        if(!page.Ready)throw new Exception("scan timeout");
        await Task.Delay(40);page.Window.UpdateLayout();
    }
    static async Task UITests(){
        var app=Application.Current;
        string cache=Sample(Here(disk.Local,@"NVIDIA\DXCache"),"100012340abcdeff.nvph",65,65536);
        string extra=Sample(disk.Temp,"dd_vcredist_amd64_20250808042813.log");
        string dvip=Sample(Here(disk.Roam,@"Blackmagic Design\DaVinci Resolve\Support\DVIP\Cache"),"c6f175ee2ad03fde.cache",150,2048);
        for(int i=0;i<88;i++)Sample(Here(disk.Local,@"CrashDumps"),"测试-"+i+"-process.exe."+i+".dmp",45,88888+i);
        string doc=Sample(disk.Downloads,"一号压缩包.7z",100,51*1024*1024);
        await page.Scan();await Idle();
        Check(page.Ready&&File.Exists(cache)&&File.Exists(doc),"initial screen never deletes");
        var task=page.Scan();KeyDown(Key.Escape);await task;await Task.Delay(20);
        Check(!page.Ready&&Text("ScanStatus").Contains("取消")&&File.Exists(cache),"Esc stops scan safely");
        Check((!B("Basic").IsEnabled&&!B("Review").IsEnabled)||page.Ready,"no inert navigation after cancelled scan");
        Check(!UI<CheckBox>("Recent").IsEnabled&&!B("Days").IsEnabled||page.Ready,"no disconnected options after cancelled scan");
        Tap("Rescan");await Idle();
        Tap("Review");Select(Area.Reports);await Task.Delay(50);
        var lb=UI<ListBox>("Files");
        Check(lb.Items.Count==88&&lb.Items.Cast<FileRow>().All(r=>!r.Checked),"88 sensitive rows start unchecked");
        var first=(FileRow)lb.Items[0];var last=(FileRow)lb.Items[87];
        var real=Find<CheckBox>(lb.ItemContainerGenerator.ContainerFromIndex(0));
        real.IsChecked=true;
        lb.ScrollIntoView(last);await Task.Delay(50);page.Window.UpdateLayout();
        var tail=Find<CheckBox>(lb.ItemContainerGenerator.ContainerFromIndex(87));
        Check(!tail.IsChecked.Value&&first.Checked&&!last.Checked,"virtualized row keeps its own selection");
        tail.IsChecked=true;await Task.Delay(25);
        Check(Text("DFoot").Contains("2")&&lb.Items.Cast<FileRow>().Count(r=>r.Checked)==2,"multi-select survives scroll");
        Tap("DSwitch");Check(!B("DAction").IsEnabled,"directory listing cannot trigger removal");
        Tap("DSwitch");await Task.Delay(30);
        Check(B("DAction").IsEnabled&&first.Checked&&last.Checked,"selection retained when toggling locations");
        Tap("DAction");KeyDown(Key.Escape);
        Check(UI<Grid>("Confirm").Visibility==Visibility.Collapsed&&UI<Grid>("Overlay").IsEnabled,"Escape dismisses only confirmation");
        KeyDown(Key.Escape);
        Check(UI<Grid>("Overlay").Visibility==Visibility.Collapsed&&File.Exists(first.Location)&&File.Exists(last.Location),"next Escape closes details harmlessly");
        Select(Area.Reports);
        Check(!B("DAction").IsEnabled,"sensitive selection is not persisted across dialogs");
        Tap("Dismiss");
        Select(Area.Resolve);
        ((FileRow)UI<ListBox>("Files").Items[0]).Checked=true;
        Tap("DAction");File.AppendAllText(dvip,"changed");Tap("Yes");await Idle();
        Check(File.Exists(dvip)&&Text("Message").Contains("跳过"),"changed review item is skipped with notice");
        KeyDown(Key.F1);await Task.Delay(20);
        Check(UI<ScrollViewer>("HelpView").IsVisible,"F1 opens help");
        KeyDown(Key.F5);await Task.Delay(20);
        Check(UI<Grid>("Overlay").IsVisible&&page.Ready,"F5 cannot change a modal selection");KeyDown(Key.Escape);
        Tap("Basic");KeyDown(Key.F5);await Idle();
        Check(page.Ready&&B("Go").IsEnabled,"F5 returns to a usable scan");
        var task2=page.Scan();
        if(TaskText()=="取消扫描")Click(TaskButton());else throw new Exception("No cancel button");
        await task2;
        Check(TaskText()=="重新扫描"&&TaskButton().IsEnabled&&File.Exists(cache),"cancel then rescan affordance");
        if(!page.Ready&&TaskText()=="重新扫描"){Click(TaskButton());await Idle();}
        Check(page.Ready&&File.Exists(cache),"retry does not silently clean");
        page.Window.Width=640;page.Window.Height=435;await Task.Delay(60);
        Check(page.Window.ActualHeight<=435&&page.Window.ActualWidth<=640,"compact window fits 640x435 work area");
        var dims=B("Go").TransformToAncestor(page.Window).Transform(new Point(B("Go").ActualWidth,B("Go").ActualHeight));
        Check(dims.Y<=435&&dims.X<=640,"primary action reachable on small high-DPI desktop");
        Snap("compact");
        Tap("Review");Select(Area.Reports);
        foreach(var row in UI<ListBox>("Files").Items.Cast<FileRow>().Take(5))row.Checked=true;
        Tap("DAction");await Task.Delay(30);
        Point confirm=B("Yes").TransformToAncestor(page.Window).Transform(new Point(B("Yes").ActualWidth,B("Yes").ActualHeight));
        Check(confirm.Y<=435&&confirm.X<=640,"multi-file confirmation fits compact screen");Snap("compact-confirm");
        Tap("No");Tap("Dismiss");Tap("Basic");
        page.Window.Width=808;page.Window.Height=696;await Task.Delay(50);
        var backup=page.result;
        using(var h=new FileStream(cache,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            Tap("Go");await Idle();
            Check(File.Exists(cache)&&!File.Exists(extra)&&Text("Message").Contains("跳过"),"file locked between preview and cleanup is skipped");
            Check(page.result.Basic.Sum(x=>x.Count)==0&&!B("Go").IsEnabled,"busy item no longer offered again after auto-rescan");
        }
        await page.Scan();await Idle();
        Check(page.Ready&&B("Go").IsEnabled,"unlock restores eligible content");
        Tap("Go");await Idle();Check(!File.Exists(cache)&&File.Exists(dvip)&&File.Exists(doc),"normal cleanup remains narrowly scoped");
        string late=Sample(Here(disk.Local,@"NVIDIA\DXCache"),"1111222233445566.nvph",49,131072);
        var scanning=page.Scan();
        Button pressed=page.E<Button>("TaskAction");
        if(pressed==null||!pressed.IsVisible)pressed=B("Go");
        KeyButton(pressed,true);bool held=pressed.IsPressed;
        await scanning;await Idle();
        Console.WriteLine("STATE space-down="+held+" release pressed="+pressed.IsPressed+" label="+AutomationProperties.GetName(pressed));
        Check(pressed!=B("Go")||!B("Go").IsEnabled||!B("Go").IsPressed,"pressed stop control cannot turn into armed cleanup");
        KeyButton(pressed,false);await Idle();
        Check(File.Exists(late),"releasing Cancel after scan completion never deletes cache");
        string wasShown=Sample(Here(disk.Local,@"NVIDIA\DXCache"),"0122334455667788.nvph",45,2048);
        await page.Scan();await Idle();
        var oldButton=B("Go");
        KeyButton(oldButton,true);
        string unseen=Sample(Here(disk.Local,@"NVIDIA\DXCache"),"0322334455667788.nvph",45,2048);
        await page.Scan();await Idle();
        KeyButton(oldButton,false);await Idle();
        Check(File.Exists(wasShown)&&File.Exists(unseen),"a press tied to a previous scan cannot clean a new preview");
        if(page.Ready&&B("Go").IsEnabled) {
            KeyButton(B("Go"),true);KeyButton(B("Go"),false);await Idle();
            Check(!File.Exists(wasShown)&&!File.Exists(unseen),"fresh Space press deliberately cleans only current preview");
        } else Check(false,"new preview remains available for explicit action");
        // A stale key-up must not confirm a different sensitive choice.
        Tap("Review");Select(Area.Reports);await Task.Delay(35);
        var a=(FileRow)UI<ListBox>("Files").Items[0];a.Checked=true;
        Tap("DAction");
        var yes=B("Yes");KeyButton(yes,true);
        KeyDown(Key.Escape);
        a.Checked=false;
        var b=(FileRow)UI<ListBox>("Files").Items[1];b.Checked=true;
        Tap("DAction");await Task.Delay(40);KeyButton(yes,false);await Idle();
        Check(File.Exists(a.Location)&&File.Exists(b.Location),"old confirmation cannot authorize a different file");
        if(UI<Grid>("Confirm").IsVisible)Tap("No");
        if(UI<Grid>("Overlay").IsVisible)Tap("Dismiss");
        Tap("Basic");
        string inView=Sample(Here(disk.Local,@"NVIDIA\DXCache"),"089978aabbaacc22.nvph",68,1024);
        string outOfView=Sample(disk.Temp,"dd_vcredist_amd64_20261111030102.log");
        await page.Scan();await Idle();
        var btn=B("Go");
        KeyButton(btn,true);
        var cb=UI<StackPanel>("Rows").Children.OfType<Grid>().First().Children.OfType<CheckBox>().First();
        cb.IsChecked=false;cb.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,cb));
        KeyButton(btn,false);await Idle();
        Check(File.Exists(inView)&&File.Exists(outOfView),"changed basic selection invalidates a held key");
        for(int k=0;k<5;k++) {
            var q=page.Scan();
            if(!page.Ready&&TaskText()=="取消扫描")Click(TaskButton());
            await q;
        }
        await page.Scan();await Idle();
        Check(page.Ready&&File.Exists(inView),"five cancellation cycles recover without touching protected files");
        page.Window.Height=345;page.Window.Width=510;await Task.Delay(50);
        var end=B("Go").TransformToAncestor(page.Window).Transform(new Point(B("Go").ActualWidth,B("Go").ActualHeight));
        Check(page.Window.ActualHeight<=345 && page.Window.ActualWidth<=510 && end.X<510&&end.Y<345,"extra-compact layout keeps primary button reachable");
    }
    static void RunUI(){
      NewDisk("E");var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
      page=new Page(disk,false);var w=page.Window;
      w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
      w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-9800;w.Top=-9800;
      bool ready=false;
      w.ContentRendered+=async(o,e)=>{
        if(ready)return;ready=true;
        try{await UITests();app.Shutdown(0);}
        catch(Exception err){Console.Error.WriteLine(err.ToString());app.Shutdown(2);}
      };
      if(app.Run(w)!=0)throw new Exception("UI exercise failed");
    }
    [STAThread] static int Main(string[] args){
       string baseDir=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
       if(!SafePath.Ordinary(baseDir)||Path.GetFileName(baseDir)!="开发验证")return 4;
       stage=Path.GetFileName(Directory.GetParent(baseDir).FullName);
       root=Path.Combine(baseDir,"Edge-"+Guid.NewGuid().ToString("N"));
       if(Directory.Exists(root))return 3;
       Directory.CreateDirectory(root);Scanner.testBase=root;
       try{
          if(args.Contains("bulk"))BulkTest();else {
          IOTests();
          RunUI();
          }
          Console.WriteLine("TOTAL "+(good+bad)+" PASS "+good+" FAIL "+bad);
          return bad==0?0:1;
       }catch(Exception e){Console.Error.WriteLine(e);return 2;}
       finally{Clean(root);}
    }
  }
}

