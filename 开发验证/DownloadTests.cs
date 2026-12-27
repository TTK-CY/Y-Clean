using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ClearDrive {
    // Never confirms a real file action. All represented files are under the new test root.
    internal static partial class SelectionTests {
        static int checks;
        static string root;
        static readonly List<string> created=new List<string>();
        static DiskLayout primary,data,empty;
        static Page page;
        static ListBox Files {get{return page.E<ListBox>("Files");}}
        static CheckBox All {get{return page.E<CheckBox>("FileAll");}}
        static Button B(string id){return page.E<Button>(id);}
        static string Text(string id){return page.E<TextBlock>(id).Text;}
        static IEnumerable<FileRow> Rows(){return Files.Items.Cast<FileRow>();}
        static void Check(bool ok,string name){
            if(!ok)throw new Exception("FAIL "+name);
            checks++;Console.WriteLine("ok  "+name);
        }
        static string Make(string folder,string name,int mb,int days=65){
            var path=Path.GetFullPath(Path.Combine(folder,name));
            if(!SafePath.Inside(path,root))throw new IOException("fixture boundary");
            Directory.CreateDirectory(folder);
            using(var f=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created.Add(path);f.SetLength(mb*1024L*1024);
            }
            var date=DateTime.UtcNow.AddDays(-days);
            File.SetCreationTimeUtc(path,date);File.SetLastWriteTimeUtc(path,date);File.SetLastAccessTimeUtc(path,date);
            return path;
        }
        static void Click(Button button){
            if(!(button.Tag is Area)&&!(button.Tag is Page.DrivePage)&&
               !new[]{"Dismiss","DSwitch","DAction","No","Help","Basic","Review","BasicClear","FileClear","ClearPicks","PickAllDrives","BinRefresh","DRestore","BatchNo","DriveClose"}.Contains(button.Name))
                throw new InvalidOperationException("unexpected action");
            if(!button.IsVisible||!button.IsEnabled)throw new InvalidOperationException("inactive "+button.Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));page.Window.UpdateLayout();
        }
        static void Tap(string id){Click(B(id));}
        static void Open(Area id){
            Click(page.E<StackPanel>("Rows").Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<Button>()).Single(b=>(Area)b.Tag==id));
        }
        static void Toggle(CheckBox check){
            if(!check.IsEnabled||!check.IsVisible)throw new Exception("inactive toggle");
            typeof(System.Windows.Controls.Primitives.ToggleButton).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(check,null);
            page.Window.UpdateLayout();
        }
        static CheckBox FindBox(DependencyObject element){
            if(element is CheckBox)return (CheckBox)element;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++){
                var found=FindBox(VisualTreeHelper.GetChild(element,i));if(found!=null)return found;
            }
            return null;
        }
        static CheckBox FileBox(int index){
            var container=Files.ItemContainerGenerator.ContainerFromIndex(index);
            if(container==null)throw new InvalidOperationException("unrealized row "+index);
            var check=FindBox(container);if(check==null)throw new Exception("no file checkbox");
            return check;
        }
        static async Task Layout(){await Task.Delay(35);page.Window.UpdateLayout();}
        static void Shot(string name){
            var w=page.Window;w.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(page.E<Grid>("Root"));
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
            using(var f=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"downloads-"+name+".png")))enc.Save(f);
        }
        static async Task ExerciseDownloads(){
            var p=primary.Downloads;
            Make(p,"安装包示例.zip",124);
            Make(p,"离线课程资料.7z",96);
            Make(p,"图像素材包.zip",83);
            Make(p,"项目归档示例.rar",60);
            Make(p,"会议资料.pdf",50);
            string recent=Make(p,"新下载的文件.zip",58,1);
            string transfer=Make(p,"仍在下载的文件.iso",70);
            Make(p,"仍在下载的文件.iso.aria2",0);
            Make(p,"小文件.txt",1);
            Make(Path.Combine(data.Root,"下载"),"其他盘.zip",55);
            Make(Path.Combine(data.Root,"Downloads"),"其他目录.7z",78);
            await page.Scan();Tap("Review");Open(Area.Downloads);await Layout();
            Check(All.IsVisible&&All.IsEnabled&&All.Content.ToString()=="全选"&&All.IsChecked==false,"download control present, initially off");
            Check(Files.Items.Count==5&&!Rows().Any(f=>f.Checked)&&!B("DAction").IsEnabled,"default filtered review only");
            Check(!Rows().Any(f=>f.Location==transfer||f.Location==recent),"ongoing and recent downloads excluded by default");
            Check(AutomationProperties.GetName(All)=="全选下载文件"&&AutomationProperties.GetAcceleratorKey(All)=="Ctrl+A","accessible command");
            Shot("none");
            Toggle(All);await Layout();
            Check(Rows().All(r=>r.Checked)&&All.IsChecked==true&&All.Content.ToString()=="取消全选","select all");
            Check(B("DAction").IsEnabled&&Text("DFoot").Contains("5 个")&&Text("DFoot").Contains("413 MB"),"selected count and size");
            Check(FileBox(0).IsChecked==true&&FileBox(4).IsChecked==true,"visible checkbox binding repaints");
            Shot("all");
            Toggle(FileBox(2));await Layout();
            Check(All.IsChecked==null&&All.Content.ToString()=="全选"&&Rows().Count(r=>r.Checked)==4&&Text("DFoot").Contains("330 MB"),"manual exception changes master to partial");
            Shot("partial");Toggle(All);
            Check(All.IsChecked==true&&Rows().All(r=>r.Checked),"partial click fills remaining");
            Toggle(All);
            Check(All.IsChecked==false&&!Rows().Any(r=>r.Checked)&&!B("DAction").IsEnabled&&FileBox(0).IsChecked==false,"clear all reflects every row");
            Check(!page.SelectionShortcut(ModifierKeys.Shift,false)&&!page.SelectionShortcut(ModifierKeys.None,false),"unrelated shortcuts ignored");
            Check(page.SelectionShortcut(ModifierKeys.Control,false)&&Rows().All(r=>r.Checked),"Ctrl+A selects all");
            Check(page.SelectionShortcut(ModifierKeys.Control,false)&&Rows().All(r=>r.Checked),"repeat Ctrl+A does not clear");
            Tap("DSwitch");
            Check(!All.IsVisible&&!page.SelectionShortcut(ModifierKeys.Control,false)&&!B("DAction").IsEnabled,"location view cannot select files");
            Tap("DSwitch");await Layout();
            Check(All.IsVisible&&All.IsChecked==true&&Rows().All(r=>r.Checked),"back from locations retains selection");
            Tap("DAction");await Layout();
            Check(page.E<Grid>("Confirm").IsVisible&&Text("CTitle").Contains("下载文件")&&Text("CText").Contains("全部 5 个文件")&&Text("CText").Contains("413 MB"),"explicit all-download confirmation with totals");
            Check(!page.SelectionShortcut(ModifierKeys.Control,false)&&!All.IsEnabled,"confirmation blocks further changes");
            Shot("confirm");Tap("No");
            Check(created.All(File.Exists)&&Rows().Count(r=>r.Checked)==5,"cancellation preserves files and picks");
            Toggle(FileBox(2));Tap("DAction");
            Check(!Text("CText").Contains("全部")&&Text("CText").Contains("4 个文件")&&Text("CText").Contains("330 MB"),"partial confirmation excludes exceptions");
            Tap("No");Tap("Dismiss");
            Check(!page.SelectionShortcut(ModifierKeys.Control,false),"hidden details cannot bulk-select");
            Open(Area.Downloads);Check(All.IsChecked==false&&!Rows().Any(r=>r.Checked),"reopen resets all checks");
            Tap("Dismiss");Open(Area.Videos);
            Check(All.IsVisible&&!All.IsEnabled&&!page.SelectionShortcut(ModifierKeys.Control,false),"empty video control disabled");
            Tap("Dismiss");Open(Area.Reports);
            Check(All.IsVisible&&!All.IsEnabled&&!B("DAction").IsEnabled,"empty direct-deletion control disabled");
            Tap("Dismiss");Tap("Help");
            Check(!All.IsVisible&&!page.SelectionShortcut(ModifierKeys.Control,false),"help has no stale command");
            Tap("Dismiss");
            page.E<CheckBox>("Recent").IsChecked=true;await page.Scan();Open(Area.Downloads);Toggle(All);
            Check(Files.Items.Count==6&&Rows().Any(f=>f.Checked&&f.Location==recent)&&Rows().All(f=>f.Location!=transfer),"recent opt-in still skips incomplete downloads");
            Tap("Dismiss");page.TestDisks=new List<DiskLayout>{primary,data,empty};await page.ScanAll();Tap("Review");
            Open(Area.Downloads);Toggle(All);
            Check(Rows().Count(r=>r.Checked)==5&&!page.drivePages.Any(g=>g.Chosen().Any()),"download picks stay out of cross-disk cleanup");
            Tap("Dismiss");Click(page.drivePages[1].Card);Tap("Review");Open(Area.Downloads);
            Check(All.IsVisible&&All.IsChecked==false&&Files.Items.Count==2,"data disk starts clear");
            Toggle(All);Check(Rows().All(r=>r.Checked&&data.Contains(r.Location))&&Text("DFoot").Contains("133 MB"),"data drive selection limited to listed locations");
            Tap("Dismiss");Click(page.drivePages[2].Card);Tap("Review");Open(Area.Downloads);
            Check(All.IsVisible&&!All.IsEnabled&&Files.Items.Count==0&&!B("DAction").IsEnabled,"empty list disabled");
            Tap("Dismiss");
            await page.ChangeDisk(primary);
            var scan=page.result;var segment=scan.Data[Area.Downloads];var sample=segment.Items[0];
            // Stress the virtualized display with in-memory batches only. Never execute them.
            while(segment.Count<20000)segment.Add(new Batch(Area.Downloads,sample.Root,sample.Origin,sample.Files,null));
            Tap("Review");Open(Area.Downloads);await Layout();
            Check(Files.Items.Count==20000&&Files.ItemContainerGenerator.ContainerFromIndex(19999)==null,"large list is virtualized");
            var clock=Stopwatch.StartNew();Toggle(All);clock.Stop();
            Console.WriteLine("METRIC select 20000 elapsed "+clock.ElapsedMilliseconds+" ms");
            Check(Rows().Count(r=>r.Checked)==20000&&All.IsChecked==true&&Text("DFoot").Contains("20,000"),"virtualized rows included");
            Files.ScrollIntoView(Files.Items[19999]);await Layout();
            Check(FileBox(19999).IsChecked==true,"last row shows selection after scroll");
            Toggle(FileBox(19999));Check(All.IsChecked==null&&Text("DFoot").Contains("19,999"),"exception on last row");
            Toggle(All);Toggle(All);await Layout();
            Check(!Rows().Any(r=>r.Checked)&&!FileBox(19999).IsChecked.Value&&!B("DAction").IsEnabled,"clear includes offscreen rows");
            page.Window.Width=500;page.Window.Height=335;await Layout();Toggle(All);await Layout();
            Check(All.ActualWidth>75&&All.IsVisible&&B("DSwitch").IsVisible&&B("DAction").IsVisible,"compact mode controls visible");
            Shot("compact");Tap("Dismiss");
            Check(created.All(File.Exists),"no test download removed by selection or cancellation");
        }
        static void Cleanup(){
            if(!SafePath.Ordinary(root)||!SafePath.Inside(root,AppDomain.CurrentDomain.BaseDirectory)||!Path.GetFileName(root).StartsWith("downloadtest-"))throw new IOException("test root changed");
            foreach(var p in created){
                if(!SafePath.Inside(p,root)||!SafePath.Ordinary(Path.GetDirectoryName(p)))throw new IOException("test path changed");
                if(File.Exists(p))File.Delete(p);
            }
            foreach(var d in Directory.GetDirectories(root,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length)){
                if(!SafePath.Inside(d,root)||!SafePath.Ordinary(d))throw new IOException("directory changed");
                Directory.Delete(d,false);
            }
            Directory.Delete(root,false);
        }
        [STAThread] static int Main(){
            root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"downloadtest-"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(root)||!SafePath.Ordinary(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')))return 3;
            Directory.CreateDirectory(root);Scanner.testBase=root;
            try{
                primary=new DiskLayout(Path.Combine(root,"Primary")){TestLetter="C"};
                data=new DiskLayout(Path.Combine(root,"Data"),true){TestLetter="D"};
                empty=new DiskLayout(Path.Combine(root,"Empty"),true){TestLetter="E"};
                Directory.CreateDirectory(empty.Root);
                var app=new Application();page=new Page(primary,false);
                var w=page.Window;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-11000;w.Top=-11000;w.Opacity=0;
                w.ShowActivated=false;w.ShowInTaskbar=false;bool once=false;
                w.ContentRendered+=async(o,e)=>{
                    if(once)return;once=true;
                    try{
                        await ExerciseDownloads();
                        Console.WriteLine("PASS "+checks+" download selection checks");checks=0;
                        await ExerciseSelection();
                        Console.WriteLine("PASS "+checks+" per-list selection checks");checks=0;
                        await ExerciseNew();
                        Console.WriteLine("PASS "+checks+" cross-disk and bin checks");app.Shutdown(0);
                    }
                    catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
                };
                return app.Run(w);
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{Cleanup();}
        }
    }
}
