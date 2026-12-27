using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Windows.Threading;
namespace ReleaseUI {
 internal static class Verify {
    static int checks;
    static IEnumerable<TextBlock> FindText(DependencyObject node){
       var t=node as TextBlock;
       if(t!=null)yield return t;
       for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
          foreach(var text in FindText(VisualTreeHelper.GetChild(node,i)))yield return text;
    }
    static void CheckLabels(StackPanel rows,bool review,bool data=false){
       rows.UpdateLayout();
       var labels=new List<string>();
       foreach(var row in rows.Children.OfType<Grid>()){
          var texts=FindText(row).Where(t=>t.IsVisible).ToList();
          var tag=texts.Single(t=>AutomationProperties.GetAutomationId(t)=="AdviceLabel");
          var reason=texts.Single(t=>AutomationProperties.GetAutomationId(t)=="AdviceReason");
          Ensure(reason.Text.Length>=10&&tag.ActualWidth>0&&reason.ActualWidth>0,"visible guidance "+row.Children.OfType<Button>().Single().Tag);
          labels.Add(tag.Text);
       }
       if(data){
          Ensure(review?labels.Count(s=>s=="谨慎删除")>=5&&labels.Count(s=>s=="谨慎处理")==1&&labels.Count(s=>s=="仅供查看")==2:
              labels.Count(s=>s=="推荐清理")==3,"data categories "+(review?"review":"basic"));
          return;
       }
       Ensure(review?
          labels.Count(s=>s=="谨慎删除")==6&&labels.Count(s=>s=="谨慎处理")==1&&labels.Count(s=>s=="仅供查看")==2:
          labels.Count(s=>s=="推荐清理")==4,"advice categories "+(review?"review":"basic"));
    }
    static void Ensure(bool ok,string title) {if(!ok)throw new Exception(title);Console.WriteLine("ok  "+title);checks++;}
    static object Construct(Type type,params object[] args){
       return Activator.CreateInstance(type,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,args,null);
    }
    static void Fire(Button b){
       if(new[]{"DriveButton","DriveClose","Basic","Review","Dismiss","ScanAll","SingleButton","PickAllDrives","ClearPicks","BinRefresh"}.Contains(b.Name)||
          AutomationProperties.GetAutomationId(b).StartsWith("AllDrive")||
          AutomationProperties.GetAutomationId(b).StartsWith("Drive")||
          (b.Tag!=null&&b.Tag.GetType().FullName=="ClearDrive.Area")){
          if(!b.IsEnabled||!b.IsVisible)throw new Exception("unavailable "+b.Name);
          b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));return;
       }
       throw new Exception("forbidden real action");
    }
    static async Task Wait(Func<bool> condition){
       for(int k=0;k<600;k++){if(condition()){await Task.Delay(40);return;}await Task.Delay(50);}
       throw new Exception("timeout");
    }
    static void Save(Window w,string name){
       var root=(Grid)w.FindName("Root");
       w.UpdateLayout();
       var img=new RenderTargetBitmap((int)Math.Round(w.ActualWidth),(int)Math.Round(w.ActualHeight),96,96,PixelFormats.Pbgra32);
       img.Render(root);
       var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
       string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"检查记录");
       if(!Directory.Exists(dir))return;
       using(var output=File.Create(Path.Combine(dir,"开箱-"+name+".png")))enc.Save(output);
    }
    static void Toggle(CheckBox c){
       if(!c.IsVisible||!c.IsEnabled||!(c.Name=="FileAll"||c.Name=="BasicAll"))throw new Exception("only master checkboxes allowed");
       typeof(System.Windows.Controls.Primitives.ToggleButton).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(c,null);
       c.UpdateLayout();
    }
    static void CheckBasicHeader(Window w,StackPanel rows,string scope){
       var master=(CheckBox)w.FindName("BasicAll");
       var boxes=rows.Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<CheckBox>()).ToList();
       var initial=boxes.Select(b=>b.IsChecked).ToArray();
       bool isAll=((Button)w.FindName("SingleButton")).IsVisible;
       Ensure(master.IsVisible&&master.IsEnabled==boxes.Any(b=>b.IsEnabled)&&master.IsChecked==(!isAll&&master.IsEnabled),"routine header "+scope);
       Ensure(AutomationProperties.GetAcceleratorKey(master)=="Ctrl+A"&&!((Button)w.FindName("BasicClear")).IsVisible,"routine shortcut "+scope);
       if(!master.IsEnabled)return;
       Toggle(master);
       Ensure(boxes.All(c=>c.IsChecked==(isAll&&c.IsEnabled))&&master.IsChecked==isAll,"toggle only eligible routine groups "+scope);
       Toggle(master);
       Ensure(initial.SequenceEqual(boxes.Select(c=>c.IsChecked)),"routine restored "+scope);
    }
    static async Task CheckReviewHeaders(Window w,StackPanel rows,string scope){
       Ensure(!((CheckBox)w.FindName("BasicAll")).IsVisible,"no bulk selection spanning categories "+scope);
       foreach(var choice in rows.Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<Button>()).ToList()){
          var id=choice.Tag.ToString();
          string title=scope+" "+id;
          Fire(choice);w.UpdateLayout();
          var toggle=(CheckBox)w.FindName("FileAll");
          var items=(ListBox)w.FindName("Files");
          var action=(Button)w.FindName("DAction");
          if(id=="Bin"){
             var restore=(Button)w.FindName("DRestore");
             var refresh=(Button)w.FindName("BinRefresh");
             await Wait(()=>refresh.IsVisible&&refresh.IsEnabled);
             w.UpdateLayout();
             Ensure(toggle.IsVisible&&toggle.IsEnabled==(items.Items.Count>0)&&toggle.IsChecked==false,"bin fresh check state "+title);
             Ensure(restore.IsVisible&&!restore.IsEnabled&&!action.IsEnabled&&action.Content.ToString()=="永久删除所选","explicit bin actions "+title);
             Ensure(((TextBlock)w.FindName("DHint")).Text.Contains("未勾选"),"scope note "+title);
             if(items.Items.Count>0){
                int displayed=Math.Min(2,items.Items.Count);
                Ensure(Enumerable.Range(0,displayed).All(n=>items.ItemContainerGenerator.ContainerFromIndex(n)!=null),"visible bin containers "+title);
                Toggle(toggle);
                Ensure(action.IsEnabled&&toggle.IsChecked==true&&((TextBlock)w.FindName("DFoot")).Text.Contains("已选"),"select bin without action "+title);
                Fire(refresh);
                await Wait(()=>refresh.IsEnabled);
                Ensure(!action.IsEnabled&&!restore.IsEnabled&&toggle.IsChecked==false,"refresh clears old checks "+title);
             }
          }else if(new[]{"Drivers","Locations","GameFolders","MediaFolders"}.Contains(id)){
             Ensure(!toggle.IsVisible&&!((Button)w.FindName("FileClear")).IsVisible,"read-only "+title);
          }else{
             Ensure(toggle.IsVisible&&toggle.Content.ToString()=="全选"&&toggle.IsChecked==false,"file list starts clear "+title);
             Ensure(toggle.IsEnabled==(items.Items.Count>0)&&!action.IsEnabled,"file count and action state "+title);
             Ensure(AutomationProperties.GetAcceleratorKey(toggle)=="Ctrl+A"&&((TextBlock)w.FindName("DHint")).Text.Contains("Ctrl+A"),"shortcut "+title);
             if(toggle.IsEnabled){
                Toggle(toggle);
                Ensure(toggle.IsChecked==true&&toggle.Content.ToString()=="取消全选"&&action.IsEnabled,"select without action "+title);
                Toggle(toggle);
                Ensure(toggle.IsChecked==false&&!action.IsEnabled,"cancel without action "+title);
             }
          }
          Fire((Button)w.FindName("Dismiss"));
          Ensure(!toggle.IsVisible&&!((Grid)w.FindName("Confirm")).IsVisible,"dialog closed "+title);
       }
    }
    static async Task TestVolumes(Window w,object page){
       var type=page.GetType();
       var ready=type.GetProperty("Ready",BindingFlags.NonPublic|BindingFlags.Instance);
       var rows=(StackPanel)w.FindName("Rows");
       var panel=(StackPanel)w.FindName("DriveList");
       Button open=(Button)w.FindName("DriveButton");
       var overlay=(Grid)w.FindName("DrivePicker");
       var main=(Grid)w.FindName("Main");
       string first=((TextBlock)w.FindName("DriveLabel")).Text.Substring(0,1);
       Fire(open);
       await Wait(()=>panel.Children.Count>0);
       var letters=panel.Children.OfType<Button>().Select(b=>AutomationProperties.GetAutomationId(b).Substring(5)).ToArray();
       Ensure(letters.Distinct().Count()==letters.Length&&letters[0]==first,"unique volumes, system drive first");
       Ensure(overlay.IsVisible&&!main.IsEnabled,"drive prompt blocks underlying controls");
       Save(w,"picker");
       w.Width=500;w.Height=335;await Task.Delay(80);Save(w,"compact-picker");
       Fire((Button)w.FindName("DriveClose"));
       Ensure(!overlay.IsVisible&&main.IsEnabled&&rows.Children.Count==9,"cancel picker retains prior view");
       w.Width=808;w.Height=696;await Task.Delay(60);
       var groups=(StackPanel)w.FindName("AllCards");
       var all=(Button)w.FindName("ScanAll");
       var single=(Button)w.FindName("SingleButton");
       var go=(Button)w.FindName("Go");
       Ensure(all.IsVisible&&all.IsEnabled&&((TextBlock)w.FindName("ScanAllText")).Text=="扫描所有盘","scan-all button visible");
       Fire(all);
       await Wait(()=>single.IsVisible&&groups.Children.Count>0&&(bool)ready.GetValue(page,null));
       Ensure(((Border)w.FindName("AllHero")).IsVisible&&groups.Children.Count==letters.Length,"all volumes grouped");
       Ensure(!go.IsEnabled&&((TextBlock)w.FindName("ActionText")).Text=="核对所选","cross-volume cleanup is opt-in");
       Ensure(groups.Children.OfType<Button>().Select(b=>AutomationProperties.GetAutomationId(b).Substring(8)).SequenceEqual(letters),"one group per enumerated volume");
       var pickAll=(Button)w.FindName("PickAllDrives");
       var clearAll=(Button)w.FindName("ClearPicks");
       Ensure(pickAll.IsVisible&&pickAll.Content.ToString()=="全选所有盘常规项","all-drive routine CTA");
       if(pickAll.IsEnabled){
           Fire(pickAll);w.UpdateLayout();
           Ensure(!pickAll.IsEnabled&&go.IsEnabled&&clearAll.IsVisible&&!((Grid)w.FindName("BatchSheet")).IsVisible,"all-drive selection without execution");
           foreach(var card in groups.Children.OfType<Button>()){
               Fire(card);Fire((Button)w.FindName("Basic"));w.UpdateLayout();
               Ensure(rows.Children.OfType<Grid>().SelectMany(x=>x.Children.OfType<CheckBox>()).All(c=>c.IsChecked==c.IsEnabled),"all routine categories selected "+AutomationProperties.GetAutomationId(card));
           }
           Fire(clearAll);w.UpdateLayout();
           Ensure(pickAll.IsEnabled&&!go.IsEnabled&&!clearAll.IsVisible&&((TextBlock)w.FindName("EstSize")).Text=="","all-drive clear resets summary");
           Fire(groups.Children.OfType<Button>().First());
       }
       Save(w,"all");
       var saved=new Dictionary<string,object>();
       var resultField=type.GetField("result",BindingFlags.NonPublic|BindingFlags.Instance);
       foreach(var item in groups.Children.OfType<Button>()){
          var letter=AutomationProperties.GetAutomationId(item).Substring(8);
          Fire(item);Fire((Button)w.FindName("Basic"));w.UpdateLayout();
          saved[letter]=resultField.GetValue(page);
          Ensure(w.Title.Contains("逸清理")&&w.Title.Contains(letter+" 盘")&&((TextBlock)w.FindName("AllSpace")).Text.Contains(letter+" 盘"),"all heading "+letter);
          Ensure(rows.Children.Count==(letter==first?4:3)&&rows.Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<CheckBox>()).All(c=>c.IsChecked==false),"no default picks "+letter);
          CheckBasicHeader(w,rows,"all "+letter);
          Fire((Button)w.FindName("Review"));w.UpdateLayout();
          Ensure(!rows.Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<CheckBox>()).Any(),"review remains independent "+letter);
          await CheckReviewHeaders(w,rows,"all "+letter);
       }
       foreach(var item in groups.Children.OfType<Button>()){
          var letter=AutomationProperties.GetAutomationId(item).Substring(8);
          Fire(item);Ensure(Object.ReferenceEquals(saved[letter],resultField.GetValue(page)),"cached result "+letter);
       }
       Fire(groups.Children.OfType<Button>().First());Fire((Button)w.FindName("Basic"));
       w.Width=500;w.Height=335;await Task.Delay(85);Save(w,"all-compact");
       Ensure(!go.IsEnabled&&groups.Children.OfType<Button>().All(b=>b.ActualWidth>95),"compact group layout");
       w.Width=808;w.Height=696;await Task.Delay(60);
       Fire(single);await Wait(()=>open.IsVisible&&(bool)ready.GetValue(page,null));
       Ensure(!single.IsVisible&&groups.Children.Count==0&&open.IsEnabled&&rows.Children.Count==4,"return to single mode");
       if(letters.Length==1)return;
       foreach(string letter in letters.Skip(1).Concat(new[]{first})){
          Fire(open);
          await Wait(()=>panel.Children.Count>0);
          var choice=panel.Children.OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="Drive"+letter);
          Fire(choice);
          await Wait(()=>!overlay.IsVisible&&main.IsEnabled&&(bool)ready.GetValue(page,null)&&((TextBlock)w.FindName("DriveLabel")).Text.StartsWith(letter));
          Ensure(!((CheckBox)w.FindName("Recent")).IsChecked.Value&&!((Button)w.FindName("ForgetFolder")).IsVisible,"no stale filters "+letter);
          Ensure(w.Title.Contains(letter+" 盘")&&((TextBlock)w.FindName("FreeTitle")).Text.Contains(letter+" 盘"),"correct drive heading "+letter);
          bool data=letter!=first;
          Fire((Button)w.FindName("Basic"));w.UpdateLayout();await Task.Delay(45);
          Ensure(rows.Children.Count==(data?3:4),"correct layout "+letter);
          CheckBasicHeader(w,rows,"single "+letter);
          Save(w,"Basic-"+letter);
          if(!data)continue;
          CheckLabels(rows,false,true);
          Fire((Button)w.FindName("Review"));await Task.Delay(40);w.UpdateLayout();
          CheckLabels(rows,true,true);
          await CheckReviewHeaders(w,rows,"single "+letter);
          Ensure(!rows.Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<CheckBox>()).Any(),"no data review bulk checkbox "+letter);
          Save(w,"Review-"+letter);
          var bin=rows.Children.OfType<Grid>().SelectMany(r=>r.Children.OfType<Button>()).Single(b=>b.Tag.ToString()=="Bin");
          Fire(bin);w.UpdateLayout();
          Ensure(((TextBlock)w.FindName("DTitle")).Text.Contains(letter+" 盘")&&((TextBlock)w.FindName("DHint")).Text.Contains(letter+" 盘"),"per-disk bin prompt "+letter);
          Fire((Button)w.FindName("Dismiss"));
       }
    }
    [STAThread] static int Main(string[] args){
       try{
         string file=Path.GetFullPath(args[0]);
         var exe=Assembly.LoadFrom(file);
         Ensure(exe.EntryPoint.Name=="Main"&&exe.EntryPoint.DeclaringType.Name=="AppEntry","release entry point");
         Ensure(exe.GetType("ClearDrive.DownloadTests")==null&&exe.GetType("ClearDrive.SelectionTests")==null,"no selection tests in release");
         Ensure(exe.GetType("ClearDrive.Preview")==null&&exe.GetType("ClearDrive.Flow")==null&&exe.GetType("ClearDrive.TestSuite")==null&&exe.GetType("ClearDrive.AdviceTests")==null&&exe.GetType("ClearDrive.DriveTests")==null&&exe.GetType("ClearDrive.AllDriveTests")==null,"no developer entry points");
         Ensure(exe.GetType("ClearDrive.DiskLayout").GetProperty("TestLetter",BindingFlags.NonPublic|BindingFlags.Instance)==null&&exe.GetType("ClearDrive.Page").GetProperty("TestDisks",BindingFlags.NonPublic|BindingFlags.Instance)==null,"no mock drive properties");
         Ensure(exe.GetName().Name=="逸清理"&&exe.GetName().Version.ToString()=="1.4.0.0","renamed assembly and version");
         Ensure(exe.GetType("ClearDrive.BinNativeChecks")==null&&exe.GetType("ClearDrive.BinRead")==null&&
           exe.GetType("ClearDrive.Page").GetProperty("TestBin",BindingFlags.NonPublic|BindingFlags.Instance)==null,"no native test code");
         Ensure(exe.GetType("ClearDrive.NativeShell").GetMethod("SHEmptyRecycleBinW",BindingFlags.NonPublic|BindingFlags.Static)==null,"no whole-bin deletion API");
         Ensure(exe.GetManifestResourceNames().Length==2,"only embedded artwork and interface");
         Ensure(exe.GetType("ClearDrive.DiskLayout").GetConstructors().Length==1,"real profile mode only");
         Ensure(Directory.GetFiles(Path.GetDirectoryName(file)).Length==1,"standalone executable");
         var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
         var item=Construct(exe.GetType("ClearDrive.DiskLayout"));
         var page=Construct(exe.GetType("ClearDrive.Page"),item,true);
         var obj=page.GetType();
         var w=(Window)obj.GetField("Window",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(page);
         w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-11500;w.Top=-11500;
         w.Opacity=0;w.ShowActivated=false;w.ShowInTaskbar=false;
         bool once=false;
         w.ContentRendered+=async(o,e)=>{
            if(once)return;once=true;
            try{
               for(int i=0;i<300;i++){
                  if((bool)obj.GetProperty("Ready",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(page,null))break;
                  await Task.Delay(50);
               }
               var main=(Grid)w.FindName("Main");var primary=(Button)w.FindName("Go");
               Ensure(w.Title.StartsWith("逸清理")&&((TextBlock)w.FindName("AppTitle")).Text=="逸清理","renamed window and title");
               Ensure(main.IsEnabled&&main.IsVisible,"read-only startup scan rendered");
               Ensure(((TextBlock)w.FindName("ActionText")).Text=="一键清理","primary action ready");
               var rows=(StackPanel)w.FindName("Rows");
               Ensure(rows.Children.Count==4,"four default categories");
               CheckLabels(rows,false);
               CheckBasicHeader(w,rows,"system");
               Ensure(((TextBlock)w.FindName("Summary")).Text.Contains("清理"),"result present");
               Ensure(((Button)w.FindName("Review")).IsEnabled,"review available");
               ((Button)w.FindName("Review")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent,w.FindName("Review")));
               Ensure(rows.Children.Count==9&&((CheckBox)w.FindName("Recent")).IsChecked==false,"nine review groups, no recent content by default");
               Ensure(!rows.Children.OfType<Grid>().SelectMany(a=>a.Children.OfType<CheckBox>()).Any(),"review has no bulk checkbox");
               CheckLabels(rows,true);
               await CheckReviewHeaders(w,rows,"system");
               await TestVolumes(w,page);
               Console.WriteLine("PASS "+checks+" release checks");
               w.Close();app.Shutdown(0);
            } catch(Exception err){Console.Error.WriteLine(err);app.Shutdown(1);}
         };
         return app.Run(w);
       }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
 }
}

