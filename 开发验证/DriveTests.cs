using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClearDrive {
    // All files created by this test live in a new subfolder on the build drive.
    // The production drive selector is exercised read-only by PortableCheck.
    internal static class DriveTests {
        static string root;
        static DiskLayout first,second;
        static Page page;
        static int checks;
        static readonly List<string> created=new List<string>();
        const long MB=1024*1024;
        static void Check(bool ok,string title){
            if(!ok)throw new Exception("FAIL "+title);
            ++checks;Console.WriteLine("ok  "+title);
        }
        static string Item(DiskLayout d,string relative,int age=80,long size=512){
            string p=Path.GetFullPath(Path.Combine(d.Root,relative));
            if(!SafePath.Inside(p,root)||!d.Contains(p))throw new IOException("test boundary");
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write)){created.Add(p);f.SetLength(size);}
            DateTime when=DateTime.UtcNow.AddDays(-age);
            File.SetCreationTimeUtc(p,when);File.SetLastWriteTimeUtc(p,when);File.SetLastAccessTimeUtc(p,when);
            return p;
        }
        static ScanResult Scan(DiskLayout d,bool recent=false,string extra=null,int days=7){
            return new Scanner(d,days,CancellationToken.None,null,recent,extra).Run();
        }
        static List<Batch> All(ScanResult s){
            return s.Data.Values.SelectMany(x=>x.Items).ToList();
        }
        static List<Batch> Basic(ScanResult s){return s.Basic.SelectMany(x=>x.Items).ToList();}
        static bool Has(ScanResult s,string p){return All(s).Any(b=>b.Key==p);}
        static void Coverage(){
            var volumes=LocalVolume.List();
            Check(volumes.Count>=1&&volumes[0].SystemDrive,"system volume first");
            Check(volumes.All(v=>v.Matches(LocalVolume.Read(v.Root))),"stable identity readback");
            Check(volumes.Select(v=>v.Key).Distinct().Count()==volumes.Count,"no duplicate aliases");
            Check(volumes.Count<2||!volumes[0].Matches(volumes[1]),"other volume identity differs");
            foreach(var path in new[]{null,"",first.Drive.Substring(0,2),@"\\server\share\",first.Root,@"D:\..\",@"?:\"}){
                long c,b;
                Check(LocalVolume.Read(path)==null&&!NativeShell.BinSize(path,out c,out b),"reject invalid drive argument "+(path??"null"));
            }
            string good=Item(first,@"Temp\MSI1A2B.log",20);
            string old=Item(first,@"Tmp\dd_vcredist_amd64_20240517150000.log",80);
            string fresh=Item(first,@"Temp\MSI0001.log",1);
            string unknown=Item(first,@"Temp\material.tmp");
            string doc=Item(first,@"Temp\private.docx");
            string foreign=Item(second,@"Temp\MSI1A2B.log");
            string random=Item(first,@"Project\Temp\MSI1234.log");
            string setup=Item(first,@"SquirrelTemp\SquirrelSetup.log");
            string package=Item(first,@"SquirrelTemp\MyApp-0.4.1-full.nupkg");
            string shortcut=Item(first,@"SquirrelTemp\RELEASES");
            string dump=Item(first,@"CrashDumps\game.exe.1220.dmp");
            string backup=Item(first,@"备份.zip");
            string iso=Item(first,@"tool.iso");
            string pending=Item(first,@"download.iso");
            Item(first,@"download.iso.aria2");
            string other=Item(first,@"Photos\MSI1234.log");
            Item(first,@"Steam\steam.exe");
            string history=Item(first,@"Steam\logs\cef_log.previous.txt");
            string active=Item(first,@"Steam\logs\cef_log.txt");
            string web=Item(first,@"Steam\appcache\httpcache\aa\"+new string('a',40)+"_"+new string('b',40));
            string wrong=Item(first,@"Steam\appcache\httpcache\bb\"+new string('a',40)+"_"+new string('c',40));
            string shader=Item(first,@"SteamLibrary\steamapps\shadercache\123\fozpipelinesv6\steamapp_pipeline_cache.foz");
            string game=Item(first,@"SteamLibrary\steamapps\common\Test\private.exe");
            string media=Item(first,@"CacheClip\project\source.mov");
            string download=Item(first,@"下载\old.7z",55,55*MB);
            string video=Item(first,@"录制\a\b\clip.mp4",55,101*MB);
            string custom=Path.Combine(first.Root,"Chosen");
            string customItem=Item(first,@"Chosen\a\b\old.mp4",50,101*MB);
            string early=Item(first,@"Chosen\new.mkv",1,102*MB);
            string aside=Item(first,@"Chosen\misc.exe",50,101*MB);
            string deep=Item(first,@"Chosen\a\b\c\deep.zip",50,101*MB);
            string archive=Item(first,@"Chosen\Backup\project.zip",50,101*MB);
            string small=Item(first,@"Chosen\small.7z",50,99*MB);
            string cloud=Item(first,@"OneDrive\video.mp4");
            var a=Scan(first);
            Check(a.Basic.Count()==3&&a.Review.Count()==8,"data groups separate from system profile");
            Check(!a.Data.ContainsKey(Area.Nvidia)&&!a.Data.ContainsKey(Area.Web)&&!a.Data.ContainsKey(Area.Resolve),"system cache rules absent on data disk");
            Check(a.Data.Values.All(s=>!s.Partial),"fixture fully enumerated");
            Check(Basic(a).Count==5&&new[]{good,old,setup,history,web}.All(p=>Basic(a).Any(b=>b.Key==p)),"only recognized old cache and log names in basic");
            Check(!new[]{fresh,unknown,doc,foreign,random,shortcut,backup,pending,other,active,wrong,game,media}.Any(p=>Has(a,p)),"excluded names, scopes and app data protected");
            Check(a.Data[Area.Packages].Count==2&&Has(a,package)&&Has(a,iso),"old installers only for manual review");
            Check(a.Data[Area.Reports].Mode==ActionType.Recycle&&Has(a,dump),"crash report is recycle only");
            Check(Has(a,shader)&&a.Data[Area.ShaderFiles].Mode==ActionType.Recycle,"shader review only");
            Check(Has(a,download)&&Has(a,video),"data downloads and recording candidates");
            Check(a.Data[Area.MediaFolders].Locations.Count==1&&a.Data[Area.GameFolders].Locations.Count==1,"game and media directories shown");
            Check(a.Review.Where(x=>x.Mode==ActionType.Inspect).All(x=>x.Items.Count==0),"inspect only directories never generate actions");
            Check(a.Review.All(x=>x.Mode!=ActionType.Review),"no permanent review action on data drives");
            Check(a.Data[Area.Bin].Count==0,"isolated test never reads real bin");
            Check(!Has(a,customItem)&&!Has(a,early)&&!a.Data.ContainsKey(Area.Extra),"custom directory opt in");
            Check(!Scanner.AllowsFolder(first,first.Root)&&!Scanner.AllowsFolder(first,second.Root)&&!Scanner.AllowsFolder(first,Path.GetDirectoryName(cloud)),"reject root, other drive and cloud folder");
            Check(!Scanner.AllowsFolder(first,Path.GetDirectoryName(game))&&!Scanner.AllowsFolder(first,Path.GetDirectoryName(media))&&!Scanner.AllowsFolder(first,Path.GetDirectoryName(archive)),"reject protected app, media and backup folders");
            Check(!Scanner.AllowsFolder(first,custom+@"\..\Chosen")&&!Scanner.AllowsFolder(first,custom+@"\missing"),"reject noncanonical and missing folders");
            var extra=Scan(first,false,custom);
            Check(extra.Data[Area.Extra].Count==1&&Has(extra,customItem),"two-level folder preview, no recent files");
            Check(!new[]{deep,aside,archive,small,early}.Any(p=>Has(extra,p)),"exclude deep, installed program, backup, small and recent files");
            Check(Has(Scan(first,true,custom),early)&&Basic(Scan(first,true,custom)).Count==5,"recent toggle affects review only");
            var same=Scan(first,false,Path.Combine(first.Root,"录制"));
            Check(All(same).Count(b=>b.Key==video)==1,"overlapping review directories deduplicated");
            Check(!Has(Scan(first,false,null,30),good),"longer retention excludes 20 day old log");
            var extraPlan=extra.Data[Area.Extra].Items;
            Check(Actions.Authorize(extra,extraPlan,ActionType.Recycle,CancellationToken.None).Count==1,"manual folder reauthorized under matching scope");
            Check(Actions.Authorize(extra,extraPlan,ActionType.Basic,CancellationToken.None).Count==0,"manual folder cannot enter one-click cleaning");
            Check(Actions.Authorize(extra,extraPlan,ActionType.Review,CancellationToken.None).Count==0,"manual folder cannot be permanently deleted");
            Item(first,@"Chosen\a\b\old.mp4.aria2");
            Check(Actions.Authorize(extra,extraPlan,ActionType.Recycle,CancellationToken.None).Count==0,"new download marker blocks action after preview");
            var bscan=Scan(second);
            Check(!Has(bscan,good)&&Has(bscan,foreign)&&a.Data.Values.SelectMany(x=>x.Items).All(b=>first.Contains(b.Key)),"roots remain isolated");
            Check(Actions.Authorize(bscan,Basic(a),ActionType.Basic,CancellationToken.None).Count==0,"old selection refused by another disk");
            Check(Actions.Authorize(a,Basic(bscan),ActionType.Basic,CancellationToken.None).Count==0,"foreign file refused");
            Check(Actions.Authorize(a,a.Data[Area.Packages].Items,ActionType.Review,CancellationToken.None).Count==0,"package cannot use direct deletion");
            Scanner.FixtureApps.Add("steam");
            var occupied=Scan(first);
            Check(!Has(occupied,web)&&!Has(occupied,history)&&!Has(occupied,shader)&&Has(occupied,old),"skip Steam data while application open");
            Check(Actions.Authorize(a,a.Data[Area.SteamWeb].Items,ActionType.Basic,CancellationToken.None).Count==0,"app started since scan revokes cache");
            Scanner.FixtureApps.Clear();
            var injected=Item(first,@"Temp\MSI2211.log");
            File.AppendAllText(good,"modified");
            using(File.Open(VerifiedSamplePath(web),FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                var cleared=Actions.Clear(a,Basic(a),ActionType.Basic,CancellationToken.None,null);
                Check(cleared.Removed==3&&cleared.Skipped==2,"changed and locked samples skipped");
            }
            Check(File.Exists(good)&&File.Exists(web)&&File.Exists(injected)&&File.Exists(foreign),"modified, busy, new, other-volume files stay intact");
            Check(!File.Exists(setup)&&!File.Exists(history)&&!File.Exists(old),"only eligible fixture logs removed");
            Check(new[]{package,iso,video,download,customItem,media,game,backup}.All(File.Exists),"no effect on user-like samples");
        }
        static string VerifiedSamplePath(string p){if(!SafePath.Inside(p,root))throw new Exception();return p;}
        static Button ButtonByName(string id){return page.E<Button>(id);}
        static void Tap(Button b){
            if(!(b.Tag is Area)&&!new[]{"Review","Basic","Dismiss","DAction","No","ForgetFolder","DriveClose"}.Contains(b.Name))
                throw new Exception("Unexpected button "+b.Name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));page.Window.UpdateLayout();
        }
        static Button Row(Area id){return page.E<StackPanel>("Rows").Children.OfType<Grid>()
            .SelectMany(r=>r.Children.OfType<Button>()).Single(b=>b.Tag is Area&&(Area)b.Tag==id);}
        static void Picture(string name){
            var grid=page.E<Grid>("Root");grid.UpdateLayout();
            var img=new RenderTargetBitmap((int)page.Window.ActualWidth,(int)page.Window.ActualHeight,96,96,PixelFormats.Pbgra32);img.Render(grid);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(img));
            using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png")))encoder.Save(stream);
        }
        static async Task Ui(){
            await page.Scan();
            Check(page.Ready&&page.result.Disk==first,"first data page");
            var stale=Row(Area.OldLogs);
            await page.OpenDrives();
            Check(!page.E<Grid>("Main").IsEnabled&&page.E<Grid>("DrivePicker").IsVisible,"drive picker isolates main controls");
            await page.ChangeDisk(second);
            Check(page.result.Disk==first,"unexpected switch request while picker is open refused");
            Tap(ButtonByName("DriveClose"));
            Tap(ButtonByName("Review"));
            await page.SelectExtra(second.Root);Check(page.result.ExtraFolder==null,"cannot select alternate volume folder");
            string chosen=Path.Combine(first.Root,"Chosen");
            await page.SelectExtra(chosen);
            Check(page.result.ExtraFolder==chosen&&ButtonByName("ForgetFolder").IsVisible,"selected folder and clear button");
            page.E<CheckBox>("Recent").IsChecked=true;
            await page.Scan();await Task.Delay(40);
            Check(page.result.Data[Area.Extra].Count==1&&page.result.IncludeRecent,"rescan retains folder and filter");
            Picture("data-extra");
            Tap(Row(Area.Extra));
            var list=page.E<ListBox>("Files");
            var entry=(FileRow)list.Items[0];
            Check(!entry.Checked&&!ButtonByName("DAction").IsEnabled,"manual file initially unchecked");
            Check(page.E<TextBlock>("DTitle").Text.Contains(first.Letter+" 盘")&&ButtonByName("DAction").Content.ToString().Contains("回收站"),"manual review identifies drive and destination");
            entry.Checked=true;Tap(ButtonByName("DAction"));
            Check(page.E<Grid>("Confirm").IsVisible&&page.E<TextBlock>("CTitle").Text.Contains(first.Letter+" 盘"),"drive visible on confirmation");
            await page.ChangeDisk(second);
            Check(page.result.Disk==first&&page.E<Grid>("Confirm").IsVisible,"drive change refused during confirmation");
            Tap(ButtonByName("No"));Tap(ButtonByName("Dismiss"));
            await page.ChangeDisk(second);
            Check(page.result.Disk==second&&page.result.ExtraFolder==null&&!page.E<CheckBox>("Recent").IsChecked.Value,"drive switch forgets custom scope and recent filter");
            Check(page.result.Basic.Sum(x=>x.Count)==1&&!ButtonByName("ForgetFolder").IsVisible,"new page counts only its own files");
            Tap(stale);
            Check(!page.E<Grid>("Overlay").IsVisible,"prior drive row cannot reopen");
            await page.ChangeDisk(first);Tap(ButtonByName("Review"));await page.SelectExtra(chosen);await page.SelectExtra(null);
            Check(!page.result.Data.ContainsKey(Area.Extra)&&File.Exists(Path.Combine(chosen,"new.mkv")),"clearing a chosen folder is nondestructive");
            var empty=new DiskLayout(Path.Combine(root,"Empty"),true);Directory.CreateDirectory(empty.Root);
            await page.ChangeDisk(empty);
            Check(!ButtonByName("Go").IsVisible&&page.E<CheckBox>("Recent").IsVisible,"no basic candidates opens review");
            Check(!page.E<StackPanel>("Rows").Children.OfType<Grid>().Any(r=>r.Children.OfType<CheckBox>().Any()),"no bulk control in data review");
            var system=new DiskLayout(Path.Combine(root,"ProfileArea"));Directory.CreateDirectory(system.Root);
            await page.ChangeDisk(system);
            Check(page.result.Basic.Count()==4&&!page.result.Disk.IsData,"return to system layout");
        }
        static void Cleanup(){
            if(!SafePath.Ordinary(root)||!SafePath.Inside(root,AppDomain.CurrentDomain.BaseDirectory)||!Path.GetFileName(root).StartsWith("voltest-"))throw new IOException("test cleanup boundary");
            foreach(string p in created){
                if(!SafePath.Inside(p,root)||!SafePath.Ordinary(Path.GetDirectoryName(p)))throw new IOException("fixture mismatch");
                if(File.Exists(p))File.Delete(p);
            }
            foreach(string d in Directory.GetDirectories(root,"*",SearchOption.AllDirectories).OrderByDescending(d=>d.Length)){
                if(!SafePath.Inside(d,root)||!SafePath.Ordinary(d))throw new IOException("test directory changed");
                Directory.Delete(d,false);
            }
            Directory.Delete(root,false);
        }
        [STAThread] static int Main(){
            root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"voltest-"+Guid.NewGuid().ToString("N"));
            if(!SafePath.Ordinary(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'))||Directory.Exists(root))return 3;
            Directory.CreateDirectory(root);Scanner.testBase=root;
            try{
                first=new DiskLayout(Path.Combine(root,"A"),true);second=new DiskLayout(Path.Combine(root,"B"),true);
                Coverage();
                var app=new Application();
                page=new Page(first,false);
                var w=page.Window;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Top=-11000;w.Left=-11000;
                w.ShowInTaskbar=false;w.ShowActivated=false;w.Opacity=0;
                bool once=false;
                w.ContentRendered+=async(o,e)=>{
                    if(once)return;once=true;
                    try{await Ui();Console.WriteLine("PASS "+checks+" multivolume checks");app.Shutdown(0);}
                    catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
                };
                return app.Run(w);
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{Cleanup();}
        }
    }
}
