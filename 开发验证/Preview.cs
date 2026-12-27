using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;
namespace ClearDrive {
  internal static class Preview {
    static Page page;
    static int checks;
    static void Check(bool b,string id){if(!b)throw new Exception("FAIL "+id);checks++;}
    static string FileName(string id){return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,id+".png");}
    static void Shot(string name,double scale=1){
        var root=page.E<Grid>("Root");
        root.UpdateLayout();
        var img=new RenderTargetBitmap((int)Math.Round(root.ActualWidth*scale),(int)Math.Round(root.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        img.Render(root);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
        using(var f=File.Create(FileName(name)))enc.Save(f);
        Console.WriteLine(name+" "+img.PixelWidth+"x"+img.PixelHeight);
    }
    static void Tap(string name){
        if(name=="Go"||name=="Yes"||name=="BatchYes")throw new Exception("Unsafe preview request");
        var b=page.E<Button>(name);Check(b.IsEnabled&&b.Visibility==Visibility.Visible,"active "+name);Click(b);
    }
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));}
    static void Detail(Area id){
        var row=page.E<StackPanel>("Rows").Children.OfType<Grid>().SelectMany(x=>x.Children.OfType<Button>()).First(x=>x.Tag is Area&&(Area)x.Tag==id);
        Click(row);
    }
    static async Task Render(){
        await page.Scan();Check(page.Ready,"open read only");await Task.Delay(100);
        Shot("home");Shot("zoom",1.5);
        Tap("Review");await Task.Delay(50);Shot("review");
        Detail(Area.Installers);await Task.Delay(50);Shot("installer");
        var list=page.E<ListBox>("Files");
        Check(!page.E<Button>("DAction").IsEnabled,"nothing preselected");
        if(list.Items.Count>0) {
            ((FileRow)list.Items[0]).Checked=true;
            Check(page.E<Button>("DAction").IsEnabled,"choose review item");
            Tap("DAction");await Task.Delay(30);
            Check(page.E<Grid>("Confirm").IsVisible,"second click required");Shot("confirmation");
            Tap("No");Tap("Dismiss");Detail(Area.Installers);
            Check(!page.E<Button>("DAction").IsEnabled,"previous selection discarded");
        }
        Tap("Dismiss");Detail(Area.Drivers);
        Check(page.E<Button>("DAction").Content.ToString()=="返回","driver path read-only");
        Tap("DAction");
        page.E<CheckBox>("Recent").IsChecked=true;
        await page.Scan();await Task.Delay(20);Shot("recent");
        Detail(Area.Videos);Check(!page.E<Button>("DAction").IsEnabled,"videos not checked");Tap("Dismiss");
        Tap("Basic");Detail(Area.Web);await Task.Delay(50);Shot("web");
        Tap("DSwitch");Tap("Dismiss");
        Tap("Help");await Task.Delay(30);Shot("help");Tap("Dismiss");
        page.Window.Width=680;page.Window.Height=544;await Task.Delay(70);Shot("small");
        Tap("Review");await Task.Delay(40);Shot("small-review");Tap("Basic");
        page.Window.Width=808;page.Window.Height=696;
        page.Present(new ScanResult(page.result.Disk,7){Free=page.result.Free,Total=page.result.Total});
        await Task.Delay(50);Shot("empty");
        Check(!page.E<Button>("Go").IsEnabled,"empty action disabled");
        await page.ScanAll();await Task.Delay(80);
        Check(page.IsAll&&page.drivePages.Any()&&page.Ready,"all drive scan");
        Check(!page.E<Button>("Go").IsEnabled&&page.drivePages.All(x=>!x.Chosen().Any()),"all categories start unselected");
        Shot("all");Shot("all-zoom",1.5);
        var visited=page.drivePages.Where(v=>v.Available).ToList();
        foreach(var group in visited){
            Click(group.Card);await Task.Delay(35);
            Check(page.result==group.Snapshot&&page.activePage==group,"cached page "+group.Letter);
            Tap("Basic");
            var check=page.E<StackPanel>("Rows").Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<CheckBox>()).FirstOrDefault(c=>c.IsEnabled);
            if(check!=null){
                check.IsChecked=true;check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,check));
                Check(group.Chosen().Count()==1,"one selected "+group.Letter);
            }
            Tap("Review");await Task.Delay(25);
            Check(!page.E<StackPanel>("Rows").Children.OfType<Grid>().Any(r=>r.Children.OfType<CheckBox>().Any()),"no bulk review "+group.Letter);
            if(group.Disk.IsData)Shot("all-review-"+group.Letter);
        }
        Click(visited[0].Card);Tap("Basic");await Task.Delay(45);Shot("all-picked");
        if(visited.Any(g=>g.Chosen().Any())){
            page.AskBatch();await Task.Delay(60);
            Check(page.E<Grid>("BatchSheet").IsVisible&&!page.E<Grid>("Main").IsEnabled,"batch confirmation open");
            Shot("all-confirm");Tap("BatchNo");
        }
        page.Window.Width=500;page.Window.Height=335;await Task.Delay(65);Shot("all-small");
        Tap("Review");await Task.Delay(45);Shot("all-small-review");
        Console.WriteLine("PASS "+checks+" UI checks");
    }
    [STAThread]static int Main(){
      try{
        var app=new Application();
        page=new Page(new DiskLayout(),false);
        var w=page.Window;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-10000;w.Top=-10000;
        w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
        bool rendered=false;
        w.ContentRendered+=async(o,e)=>{
          if(rendered)return;rendered=true;
          try{await Render();app.Shutdown(0);}catch(Exception err){Console.Error.WriteLine(err.ToString());app.Shutdown(1);}
        };
        return app.Run(w);
      }catch(Exception ex){Console.Error.WriteLine(ex.ToString());return 1;}
    }
  }
}

