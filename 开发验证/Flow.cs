using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Reflection;
namespace ClearDrive {
    internal static class Flow {
        static Page page;
        static int total;
        static string temp;
        static void Check(bool ok,string msg) {
            if(!ok)throw new Exception("FAIL "+msg);++total;Console.WriteLine("ok  "+msg);
        }
        static string Make(string folder,string name,int days=60,long size=128){
            if(!SafePath.Inside(folder,temp))throw new Exception();
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,name);
            using(var stream=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.SetLength(size);
            var t=DateTime.UtcNow.AddDays(-days);
            File.SetCreationTimeUtc(path,t);File.SetLastWriteTimeUtc(path,t);File.SetLastAccessTimeUtc(path,t);return path;
        }
        static void CleanFixture(string path){
            if((!SafePath.Same(path,temp)&&!SafePath.Inside(path,temp))||!SafePath.Ordinary(path))throw new Exception();
            foreach(var f in new DirectoryInfo(path).GetFiles()){
                if((f.Attributes&FileAttributes.ReparsePoint)!=0)throw new Exception();
                f.Delete();
            }
            foreach(var d in Directory.GetDirectories(path))CleanFixture(d);
            Directory.Delete(path,false);
        }
        static void Fire(Button b){
            if(!b.IsVisible||!b.IsEnabled||page.result.Disk.Profile!=Path.Combine(temp,"Profile"))throw new Exception("invalid test action "+b.Name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        }
        static void Tap(string id){ Fire(page.E<Button>(id));}
        static void Row(Area id){
            var b=page.E<StackPanel>("Rows").Children.OfType<Grid>().SelectMany(x=>x.Children.OfType<Button>()).First(x=>x.Tag is Area && (Area)x.Tag==id);
            Fire(b);
        }
        static async Task Wait(){
            for(int k=0;k<300&&!page.Ready;k++)await Task.Delay(20);
            if(!page.Ready)throw new Exception("did not rescan");
            await Task.Delay(55);page.Window.UpdateLayout();
        }
        static void Shot(string name){
            var grid=page.E<Grid>("Root");grid.UpdateLayout();
            var img=new RenderTargetBitmap((int)grid.ActualWidth,(int)grid.ActualHeight,96,96,PixelFormats.Pbgra32);img.Render(grid);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(img));
            using(var f=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png")))encoder.Save(f);
        }
        static T Find<T>(DependencyObject obj) where T:DependencyObject {
            if(obj is T)return (T)obj;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++){
                var child=Find<T>(VisualTreeHelper.GetChild(obj,i));if(child!=null)return child;
            }
            return null;
        }
        static async Task Exercise(DiskLayout d){
            string gpu=Make(Path.Combine(d.Local,@"NVIDIA\DXCache"),"1122334455667788.nvph",10,4000000);
            string recent=Make(Path.Combine(d.Local,@"NVIDIA\DXCache"),"1122334455667789.nvph",1);
            string log=Make(d.Temp,"dd_vcredist_amd64_20260717082311.log");
            string personal=Make(d.Downloads,"example-old-download.7z",80,54000000);
            string report=Make(Path.Combine(d.Local,"CrashDumps"),"TESTAPP.exe.1100.dmp",46,1234567);
            string reports2=Make(Path.Combine(d.Local,"CrashDumps"),"TESTAPP.exe.1101.dmp",45,25000);
            string insta=Make(Path.Combine(d.Local,"miebo-updater"),"installer.exe",50);
            string video=Make(d.Videos,"recording.mp4",2,108000000);
            await page.Scan();await Wait();
            Check(File.Exists(gpu)&&File.Exists(log)&&File.Exists(personal),"app startup scan is read-only");
            Check(page.result.Basic.Sum(x=>x.Count)==2&&page.E<Button>("Go").IsEnabled,"expected number of basic files");
            Check(page.SelectionShortcut(System.Windows.Input.ModifierKeys.Control,false)&&page.E<CheckBox>("BasicAll").IsChecked==true,"select all before single-drive exception");
            var gpuCheck=page.E<StackPanel>("Rows").Children.OfType<Grid>().First().Children.OfType<CheckBox>().First();
            gpuCheck.IsChecked=false;gpuCheck.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,gpuCheck));
            Check(page.E<TextBlock>("Selected").Text.Contains("1 "),"basic checkbox recalculates amount");
            Tap("Go");await Wait();
            Check(File.Exists(gpu)&&File.Exists(recent)&&!File.Exists(log),"one-click honors unchecked items");
            Check(!page.E<Button>("Go").IsEnabled&&page.E<Border>("Toast").IsVisible,"show result and rescan");
            var row=page.E<StackPanel>("Rows").Children.OfType<Grid>().First();
            gpuCheck=row.Children.OfType<CheckBox>().First();
            gpuCheck.IsChecked=true;gpuCheck.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,gpuCheck));
            Tap("Go");await Wait();
            Check(!File.Exists(gpu)&&File.Exists(recent)&&File.Exists(report)&&File.Exists(insta)&&File.Exists(personal),"second cleanup preserves all sensitive items");
            Check(page.result.Basic.Sum(x=>x.Count)==0&&!page.E<Button>("Go").IsEnabled,"no double delete");
            Shot("success");
            Tap("Review");Row(Area.Reports);await Task.Delay(60);page.Window.UpdateLayout();
            var files=page.E<ListBox>("Files");
            var visual=files.ItemContainerGenerator.ContainerFromIndex(0);
            var toggle=Find<CheckBox>(visual);
            Check(toggle!=null&&!toggle.IsChecked.Value&&!page.E<Button>("DAction").IsEnabled,"review default unchecked in visual tree");
            toggle.IsChecked=true;await Task.Delay(30);
            Check(page.E<Button>("DAction").IsEnabled,"real checkbox binding");
            Tap("DAction");Check(File.Exists(report)&&page.E<Grid>("Confirm").IsVisible,"review asks before delete");
            Tap("No");Check(File.Exists(report)&&!page.E<Grid>("Confirm").IsVisible,"cancel retains files");
            Check(page.SelectionShortcut(System.Windows.Input.ModifierKeys.Control,false)&&files.Items.Cast<FileRow>().All(f=>f.Checked),"select all before direct-delete exception");
            var excluded=files.Items.Cast<FileRow>().Single(f=>f.Location==reports2);
            excluded.Checked=false;
            Check(page.E<CheckBox>("FileAll").IsChecked==null&&page.E<Button>("FileClear").IsVisible,"mixed selection before explicit confirmation");
            Tap("DAction");Tap("Yes");await Wait();
            Check(!File.Exists(report)&&File.Exists(reports2)&&File.Exists(personal),"confirm only removes one selected review file");
            Row(Area.Downloads);await Task.Delay(40);
            Check(!page.E<Button>("DAction").IsEnabled,"personal items start unselected");
            ((FileRow)page.E<ListBox>("Files").Items[0]).Checked=true;
            Tap("DAction");Check(page.E<TextBlock>("CTitle").Text.Contains("回收站"),"personal request uses recycle workflow");
            Tap("No");Tap("Dismiss");
            Check(File.Exists(personal)&&File.Exists(video),"no personal deletion on cancel");
            Check(page.result.Data[Area.Videos].Count==0,"recent video hidden until opted in");
            var more=page.E<CheckBox>("Recent");more.IsChecked=true;more.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,more));await Wait();
            Check(page.result.Data[Area.Videos].Count==1&&page.result.Basic.Sum(x=>x.Count)==0,"include new files is review-only");
            Row(Area.Videos);await Task.Delay(25);
            Check(!page.E<Button>("DAction").IsEnabled,"newly visible video not selected");
            Tap("Dismiss");Row(Area.Bin);
            Check(!page.E<Button>("DAction").IsEnabled,"empty recycle bin cannot be cleared");
            Tap("Dismiss");Row(Area.Locations);
            Check(page.E<Button>("DAction").Content.ToString()=="返回","related folders locate only");Tap("DAction");
            Console.WriteLine("PASS "+total+" flow checks");
        }
        [STAThread] static int Main(){
            string root=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if(!SafePath.Ordinary(root))return 2;
            temp=Path.Combine(root,"flow-"+Guid.NewGuid().ToString("N"));Scanner.testBase=temp;
            if(Directory.Exists(temp))return 2;Directory.CreateDirectory(temp);
            try{
                var app=new Application();
                var d=new DiskLayout(temp);
                page=new Page(d,false);var w=page.Window;
                w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-10000;w.Top=-10000;w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
                bool ready=false;
                w.ContentRendered+=async(o,e)=>{if(ready)return;ready=true;
                    try{await Exercise(d);app.Shutdown(0);}catch(Exception ex){Console.Error.WriteLine(ex.ToString());app.Shutdown(1);}
                };return app.Run(w);
            }finally{CleanFixture(temp);}
        }
    }
}

