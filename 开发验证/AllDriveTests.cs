using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ClearDrive {
    internal static class AllDriveTests {
        static string root;
        static Page page;
        static int checks;
        static List<DiskLayout> disks;
        static readonly List<string> created=new List<string>();
        static void Check(bool ok,string name){
            if(!ok)throw new Exception("FAIL "+name);
            ++checks;Console.WriteLine("ok  "+name);
        }
        static string Put(DiskLayout d,string name,long size=1000){
            string path=Path.GetFullPath(Path.Combine(d.Root,name));
            if(!SafePath.Inside(path,root)||!d.Contains(path))throw new Exception("fixture outside test");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write)){created.Add(path);file.SetLength(size);}
            DateTime age=DateTime.UtcNow.AddDays(-60);
            File.SetCreationTimeUtc(path,age);File.SetLastWriteTimeUtc(path,age);File.SetLastAccessTimeUtc(path,age);return path;
        }
        static Grid Panel(string name){return page.E<Grid>(name);}
        static Button B(string name){return page.E<Button>(name);}
        static string Text(string name){return page.E<TextBlock>(name).Text;}
        static void Click(Button button){
            if(!button.IsVisible||!button.IsEnabled)throw new Exception("unavailable "+button.Name);
            if(!(button.Tag is Area)&&!(button.Tag is Page.DrivePage)&&
                !new[]{"Go","BatchNo","BatchYes","Review","Basic","Dismiss","TaskAction","SingleButton","ScanAll","Rescan","No","DAction","ClearPicks","PickAllDrives"}.Contains(button.Name))
                throw new Exception("unexpected control");
            if(button.Name=="Go"||button.Name=="BatchYes"){
                if(!page.IsAll||page.drivePages.Any(x=>x.Available&&(!SafePath.Inside(x.Disk.Root,root)||
                   x.Snapshot.Data.Values.SelectMany(s=>s.Items).Any(b=>b.Files.Any(f=>!SafePath.Inside(f.PathName,root))))))
                    throw new Exception("test may act only within its new sample folder");
            }
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));page.Window.UpdateLayout();
        }
        static void Tap(string name){Click(B(name));}
        static Grid Row(Area id){
            return page.E<StackPanel>("Rows").Children.OfType<Grid>().Single(row=>row.Children.OfType<Button>().Any(b=>b.Tag is Area&&(Area)b.Tag==id));
        }
        static CheckBox Box(Area id){return Row(id).Children.OfType<CheckBox>().Single();}
        static void Toggle(Area id){
            var box=Box(id);if(!box.IsEnabled)throw new Exception("disabled "+id);
            box.IsChecked=!(box.IsChecked==true);box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,box));page.Window.UpdateLayout();
        }
        static async Task Wait(Func<bool> ready){
            for(int i=0;i<400&&!ready();i++)await Task.Delay(25);
            if(!ready())throw new Exception("test timed out");
            await Task.Delay(45);page.Window.UpdateLayout();
        }
        static void Screen(string name){
            var w=page.Window;w.UpdateLayout();
            var img=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
            img.Render(Panel("Root"));var file=new PngBitmapEncoder();file.Frames.Add(BitmapFrame.Create(img));
            using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"case-"+name+".png")))file.Save(stream);
        }
        static int Picked(){return page.drivePages.Sum(p=>p.Chosen().Count());}
        static async Task Run(){
            var first=disks[0];var two=disks[1];var third=disks[2];var four=disks[3];
            var cache=Put(first,@"Profile\AppData\Local\NVIDIA\DXCache\000000000000abcd.nvph",512);
            var a=Put(first,@"Profile\AppData\Local\Temp\MSI1234.log",2048);
            var b=Put(two,@"Temp\MSI1234.log",4096);
            var log=Put(two,@"SquirrelTemp\SquirrelSetup.log",3072);
            var pack=Put(two,@"SquirrelTemp\MyApp-2.0.0-full.nupkg",3000);
            var c=Put(third,@"Temp\MSI1234.log",1024);
            var d=Put(four,@"Temp\MSI1234.log",2048);
            var family=Put(two,@"Temp\photos.png");
            var archive=Put(first,@"Profile\AppData\Local\CrashDumps\app.exe.12.dmp");
            await page.Scan();
            Check(!page.IsAll&&Box(Area.Temp).IsChecked==true,"single scan remains compatible");
            Check(Text("AppTitle")=="逸清理"&&page.Window.Title.StartsWith("逸清理"),"localized name");
            page.TestDisks=disks.Take(4).ToList();
            Tap("ScanAll");await Wait(()=>page.IsAll&&page.Ready);
            Check(page.drivePages.Count==4&&page.drivePages.All(x=>x.Available),"four synthetic drives scanned");
            Check(page.drivePages.Select(p=>p.Letter).SequenceEqual(new[]{"C","D","E","F"}),"stable drive order");
            Check(page.drivePages.All(p=>p.Snapshot.Data.Values.SelectMany(x=>x.Items).All(y=>p.Disk.Contains(y.Key))),"no foreign files");
            Check(Picked()==0&&!B("Go").IsEnabled&&Box(Area.Temp).IsChecked==false,"nothing preselected, including former single-drive choices");
            Check(created.All(File.Exists),"scanning leaves all samples intact");
            Check(page.drivePages.Sum(p=>p.Bytes)==12800,"basic totals exclude manual categories");
            Check(page.drivePages[0].Attention==1&&page.drivePages[1].Attention==1,"per-drive sensitive count");
            Check(B("SingleButton").IsVisible&&!B("DriveButton").IsVisible&&Text("ActionText")=="核对所选","all mode labels");
            var firstPage=page.drivePages[0];var secondPage=page.drivePages[1];var thirdPage=page.drivePages[2];var fourthPage=page.drivePages[3];
            var original=page.result;
            Toggle(Area.Temp);
            Check(Picked()==1&&Text("EstSize")=="2 KB"&&B("Go").IsEnabled,"summary of checked category only");
            Click(secondPage.Card);
            Check(Box(Area.Temp).IsChecked==false&&Text("DriveLabel")=="D 盘","same category independent on another drive");
            Toggle(Area.OldLogs);
            Check(Text("EstSize")=="5 KB"&&Text("Selected").Contains("2 个盘"),"cross-drive total");
            Tap("Review");
            Check(!page.E<StackPanel>("Rows").Children.OfType<Grid>().Any(r=>r.Children.OfType<CheckBox>().Any()),"manual groups have no category checkbox");
            Click(Row(Area.Packages).Children.OfType<Button>().Single());
            var f=page.E<ListBox>("Files").Items.OfType<FileRow>().Single();
            Check(!f.Checked&&!B("DAction").IsEnabled,"manual file starts clear");
            f.Checked=true;Tap("DAction");Check(Panel("Confirm").IsVisible&&Text("CTitle").Contains("D 盘"),"per-drive manual confirmation");
            Tap("No");Tap("Dismiss");
            Check(Picked()==2&&File.Exists(pack),"manual choice not in cross-drive plan");
            Click(firstPage.Card);
            Check(page.result==original&&Box(Area.Temp).IsChecked==true&&Box(Area.Nvidia).IsChecked==false,"cached scan and state restored");
            Tap("Go");
            Check(Panel("BatchSheet").IsVisible&&!Panel("Main").IsEnabled,"first click only asks for confirmation");
            Check(page.E<StackPanel>("BatchRows").Children.Count==2&&Text("BatchSummary").Contains("5 KB"),"preview grouped by checked drives");
            Check(created.All(File.Exists),"file state unchanged before confirmation");
            await page.ScanAll();page.ShowPage(thirdPage);
            Check(page.result==original&&Picked()==2,"background actions blocked while confirming");
            Tap("BatchNo");Check(Picked()==2&&created.All(File.Exists),"cancel keeps user's choices");
            Tap("ClearPicks");
            Check(Picked()==0&&Box(Area.Temp).IsChecked==false&&!B("Go").IsEnabled&&!B("ClearPicks").IsVisible,"reset selections on every drive");
            Check(page.result==original&&created.All(File.Exists),"reset retains all preview files");
            Toggle(Area.Temp);Click(secondPage.Card);Tap("Basic");
            Check(Box(Area.OldLogs).IsChecked==false&&Picked()==1,"remote choice also visually reset");
            Toggle(Area.OldLogs);Tap("Review");Click(firstPage.Card);
            Click(secondPage.Card);Check(page.E<CheckBox>("Recent").IsVisible,"per-drive tab restored");
            Tap("Basic");await page.Scan();
            Check(!secondPage.Chosen().Any()&&firstPage.Chosen().Count()==1,"refresh resets current volume only");
            Click(firstPage.Card);
            var cancelled=page.ScanAll();Tap("TaskAction");await cancelled;
            Check(page.IsAll&&Picked()==1&&page.result==original&&B("Go").IsEnabled,"cancel full scan retains previous results");
            var singleCancel=page.Scan();Tap("TaskAction");await singleCancel;
            Check(page.IsAll&&page.result==original&&Picked()==1&&Box(Area.Temp).IsChecked==true,"cancel current scan retains checked state");
            var oldCard=secondPage.Card;
            await page.ScanAll();
            Check(Picked()==0&&page.drivePages[0].Snapshot!=original,"repeat all scan gets new unselected results");
            oldCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,oldCard));
            Check(page.activePage==page.drivePages[0],"detached card cannot change active scan");
            Check(page.SelectionShortcut(System.Windows.Input.ModifierKeys.Control,false)&&Picked()==2,"all eligible on C before per-category exception");
            Toggle(Area.Nvidia);
            Click(page.drivePages[1].Card);
            Check(page.SelectionShortcut(System.Windows.Input.ModifierKeys.Control,false)&&Picked()==3,"all eligible on D before per-category exception");
            Toggle(Area.Temp);
            Tap("ClearPicks");Tap("PickAllDrives");
            Check(Picked()==6&&created.All(File.Exists),"one click selects exactly six eligible groups on four disks, no action yet");
            Toggle(Area.Temp);Click(page.drivePages[0].Card);Toggle(Area.Nvidia);
            Check(Picked()==4&&page.drivePages.All(p=>p.Chosen().Count()==1),"two exceptions after global choice before actual test cleanup");
            Click(page.drivePages[3].Card);
            Tap("Go");Check(page.E<StackPanel>("BatchRows").Children.Count==4,"four-drive review");
            File.AppendAllText(c,"changed since preview");
            var added=Put(first,@"Profile\AppData\Local\Temp\MSIAB12.log",3072);
            four.TestDisconnected=true;
            Tap("BatchYes");await Wait(()=>Panel("BatchSheet").IsVisible&&!B("BatchYes").IsVisible);
            Check(!File.Exists(a)&&!File.Exists(log),"checked files from two scopes cleared");
            Check(File.Exists(b)&&File.Exists(cache)&&File.Exists(family),"same name on unselected drive scope and unselected cache retained");
            Check(File.Exists(pack)&&File.Exists(archive),"sensitive categories untouched");
            Check(File.Exists(added)&&File.Exists(c),"new and modified files excluded at commit");
            Check(File.Exists(d)&&!page.drivePages[3].Available&&!page.drivePages[3].Card.IsEnabled,"disconnected drive skipped and reported");
            Check(Text("BatchSummary").Contains("5 KB")&&Text("BatchSummary").Contains("2 个文件"),"report uses actual removed amount");
            Check(Picked()==0&&!B("Go").IsEnabled,"auto refresh clears checked state");
            Screen("partial");Tap("BatchNo");four.TestDisconnected=false;
            page.TestDisks=disks;
            var g=Put(disks[4],@"Temp\MSI0A43.log",4000);
            var h=Put(disks[5],@"Temp\MSI0A44.log",8000);
            await page.ScanAll();await Task.Delay(60);
            Check(page.E<ScrollViewer>("CardScroll").ScrollableWidth>0&&page.drivePages.Count==6,"overflow volume cards can scroll");
            page.Window.Width=500;page.Window.Height=335;await Task.Delay(80);
            foreach(var p in page.drivePages){
                Click(p.Card);if(p.Review)Tap("Basic");
                if(p.Snapshot.Data[Area.Temp].Count>0)Toggle(Area.Temp);
            }
            string chosen=String.Join("",page.drivePages.Where(v=>v.Chosen().Any()).Select(v=>v.Letter));
            Check(page.activePage.Letter=="H"&&chosen=="CDFGH","small layout and last card accessible, selected "+chosen);
            Screen("many");Tap("Go");await Task.Delay(45);Screen("many-confirm");
            Check(page.E<ScrollViewer>("BatchScroll").ScrollableHeight>0&&B("BatchNo").IsVisible,"long review scrolls and keeps controls visible");
            Tap("BatchNo");
            Tap("SingleButton");await Wait(()=>!page.IsAll&&page.Ready);
            Check(Text("ActionText")=="一键清理"&&B("DriveButton").IsVisible&&page.result.Disk==disks[5],"exit to active single disk");
            page.TestDisks=new List<DiskLayout>{first};
            await page.ScanAll();await Task.Delay(50);
            Check(page.IsAll&&page.drivePages.Count==1&&Picked()==0,"one available volume still uses opt-in mode");
            first.TestDisconnected=true;await page.ScanAll();
            Check(!page.IsAll&&!B("Go").IsEnabled&&B("ScanAll").IsEnabled,"unavailable volume fails closed");
            first.TestDisconnected=false;await page.ScanAll();
            Check(page.Ready&&page.IsAll&&Picked()==0,"retry after volume returns");
            Check(File.Exists(added)&&File.Exists(b)&&File.Exists(d)&&File.Exists(c)&&File.Exists(g)&&File.Exists(h),"no effects from scrolling, refresh, exit or retry");
        }
        static void Cleanup(){
            if(!SafePath.Ordinary(root)||!SafePath.Inside(root,AppDomain.CurrentDomain.BaseDirectory)||!Path.GetFileName(root).StartsWith("alltest-"))throw new IOException("test root changed");
            foreach(var p in created){
                if(!SafePath.Inside(p,root)||!SafePath.Ordinary(Path.GetDirectoryName(p)))throw new IOException("test file changed");
                if(File.Exists(p))File.Delete(p);
            }
            foreach(var d in Directory.GetDirectories(root,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length)){
                if(!SafePath.Inside(d,root)||!SafePath.Ordinary(d))throw new IOException("test directory changed");
                Directory.Delete(d,false);
            }
            Directory.Delete(root,false);
        }
        [STAThread] static int Main(){
            root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"alltest-"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(root)||!SafePath.Ordinary(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')))return 3;
            Directory.CreateDirectory(root);Scanner.testBase=root;
            try{
                disks=new List<DiskLayout>();
                foreach(char ch in "CDEFGH"){
                    string place=Path.Combine(root,ch.ToString());Directory.CreateDirectory(place);
                    disks.Add(new DiskLayout(place,ch!='C'){TestLetter=ch.ToString()});
                }
                var app=new Application();page=new Page(disks[0],false);
                var w=page.Window;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-11000;w.Top=-11000;w.ShowInTaskbar=false;w.ShowActivated=false;w.Opacity=0;
                bool once=false;
                w.ContentRendered+=async(o,e)=>{
                    if(once)return;once=true;
                    try{await Run();Console.WriteLine("PASS "+checks+" all-drive checks");app.Shutdown(0);}
                    catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
                };
                return app.Run(w);
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{Cleanup();}
        }
    }
}
