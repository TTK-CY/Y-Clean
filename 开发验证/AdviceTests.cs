using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClearDrive {
    // Renders synthetic scan results only. Never starts a scan, file action or shell operation.
    internal static class AdviceTests {
        static Page page;
        static int checks;
        static readonly Dictionary<Area,string> expected=new Dictionary<Area,string>{
            {Area.Nvidia,"推荐清理|游戏"},{Area.DirectX,"推荐清理|重建"},
            {Area.Web,"推荐清理|登录"},{Area.Temp,"推荐清理|安装日志"},
            {Area.Reports,"谨慎删除|闪退"},{Area.Resolve,"谨慎删除|剪辑"},
            {Area.Installers,"谨慎删除|更新"},{Area.Downloads,"谨慎删除|逐个"},
            {Area.Videos,"谨慎删除|备份"},{Area.Desktop,"谨慎删除|压缩包"},
            {Area.Bin,"谨慎处理|无法"},{Area.Drivers,"仅供查看|驱动"},
            {Area.Locations,"仅供查看|进度"}
        };
        static void Check(bool ok,string name){
            if(!ok)throw new Exception("FAIL "+name);
            checks++;
        }
        static IEnumerable<TextBlock> Texts(DependencyObject element){
            var text=element as TextBlock;
            if(text!=null)yield return text;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
                foreach(var t in Texts(VisualTreeHelper.GetChild(element,i)))yield return t;
        }
        static double NaturalWidth(TextBlock t){
            var sample=new TextBlock{Text=t.Text,FontFamily=t.FontFamily,Language=t.Language,FontSize=t.FontSize,FontWeight=t.FontWeight};
            TextOptions.SetTextFormattingMode(sample,TextOptions.GetTextFormattingMode(t));
            sample.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            return sample.DesiredSize.Width;
        }
        static void Tap(Button btn){
            switch(btn.Name){
                case "Basic":case "Review":case "Help":case "Dismiss":break;
                default:if(!(btn.Tag is Area))throw new InvalidOperationException("unexpected control");break;
            }
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,btn));
            page.Window.UpdateLayout();
        }
        static async Task CheckTab(bool review,bool empty,string size){
            Tap(page.E<Button>(review?"Review":"Basic"));
            await Task.Delay(40);page.Window.UpdateLayout();
            var rows=page.E<StackPanel>("Rows").Children.OfType<Grid>().ToArray();
            var ids=new HashSet<Area>();
            Check(rows.Length==(review?9:4),"group count");
            foreach(var row in rows){
                var btn=row.Children.OfType<Button>().Single();
                Area id=(Area)btn.Tag;
                var spec=expected[id].Split('|');
                string context=size+" "+id;
                var texts=Texts(btn).ToList();
                var title=texts.Single(t=>t.Text==page.result.Data[id].Title);
                var tag=texts.Single(t=>AutomationProperties.GetAutomationId(t)=="AdviceLabel");
                var reason=texts.Single(t=>AutomationProperties.GetAutomationId(t)=="AdviceReason");
                Check(ids.Add(id)&&tag.Text==spec[0]&&reason.Text.Contains(spec[1]),context+" classification");
                Check(AutomationProperties.GetHelpText(btn).Contains(tag.Text)&&AutomationProperties.GetHelpText(btn).Contains(reason.Text),context+" accessibility");
                var labelPos=tag.TranslatePoint(new Point(),row);
                var reasonPos=reason.TranslatePoint(new Point(),row);
                var titlePos=title.TranslatePoint(new Point(),row);
                Check(tag.IsVisible&&reason.IsVisible&&labelPos.Y>=titlePos.Y+title.ActualHeight-1
                    &&reasonPos.X>=labelPos.X+tag.ActualWidth&&reasonPos.Y+reason.ActualHeight<=row.ActualHeight,
                    context+" advice beneath heading");
                double width=NaturalWidth(reason);
                Check(reason.ActualWidth+1>=width&&tag.ActualWidth+1>=NaturalWidth(tag),
                    context+" text clipped "+reason.ActualWidth+" / "+width);
                var cb=row.Children.OfType<CheckBox>().SingleOrDefault();
                Check(review?cb==null:cb!=null&&cb.IsChecked==!empty&&cb.IsEnabled==!empty&&AutomationProperties.GetHelpText(cb).Contains(tag.Text),context+" defaults");
                if(empty){
                    Tap(btn);
                    var badge=page.E<ContentControl>("DAdvice");
                    Check(badge.IsVisible&&Texts(badge).Single().Text==tag.Text&&badge.ToolTip.ToString()==reason.Text,context+" detail badge");
                    if(review)Check(page.result.Data[id].Mode==ActionType.Inspect?
                        page.E<Button>("DAction").Content.ToString()=="返回":!page.E<Button>("DAction").IsEnabled,context+" no deletion enabled");
                    Tap(page.E<Button>("Dismiss"));
                }
            }
        }
        static void Shot(string name){
            var root=page.E<StackPanel>("Rows");
            var img=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
            var drawing=new DrawingVisual();
            using(var ctx=drawing.RenderOpen()){
                var bounds=new Rect(0,0,root.ActualWidth,root.ActualHeight);
                ctx.DrawRectangle(Brushes.White,null,bounds);
                ctx.DrawRectangle(new VisualBrush(root){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=bounds},null,bounds);
            }
            img.Render(drawing);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(img));
            using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png")))encoder.Save(stream);
        }
        static async Task Run(DiskLayout disk){
            page.Present(new ScanResult(disk,7));
            await CheckTab(false,true,"empty");
            await CheckTab(true,true,"empty");
            Tap(page.E<Button>("Help"));
            Check(!page.E<ContentControl>("DAdvice").IsVisible,"help has no stale badge");
            var glossary=string.Join(" ",Texts(page.E<StackPanel>("HelpList")).Select(t=>t.Text));
            Check(new[]{"推荐清理","谨慎删除","谨慎处理","仅供查看"}.All(glossary.Contains),"help legend");
            Tap(page.E<Button>("Dismiss"));
            var data=new ScanResult(disk,30,true){Total=256L<<30,Free=74L<<30};
            foreach(var s in data.Data.Values){
                s.Location(disk.Local);
                if(s.Id==Area.Locations)continue;
                s.Count=9876543;s.Bytes=1073312327188L;s.Kept=812L<<30;
            }
            data.Data[Area.Web].Busy=1;
            data.Data[Area.Reports].Partial=true;
            page.Present(data);
            var w=page.Window;
            foreach(var size in new[]{new Size(808,696),new Size(670,520),new Size(500,335)}){
                w.Width=size.Width;w.Height=size.Height;
                await Task.Delay(55);
                await CheckTab(false,false,size.ToString());
                if(size.Width==808)Shot("advice-basic");
                await CheckTab(true,false,size.ToString());
                if(size.Width==808)Shot("advice-review");
                var notes=Texts(page.E<StackPanel>("Rows")).Select(t=>t.Text).ToList();
                Check(notes.Any(t=>t.Contains("部分内容未能读取"))&&notes.Any(t=>t.Contains("包含近期")),"scan status retained");
            }
            Console.WriteLine("PASS "+checks+" advice checks");
        }
        [STAThread]static int Main(){
            try{
                var app=new Application();
                Scanner.testBase=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"synthetic-only");
                var disk=new DiskLayout(Scanner.testBase);
                page=new Page(disk,false);
                var w=page.Window;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Top=-11000;w.Left=-11000;
                w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
                bool once=false;
                w.ContentRendered+=async(o,e)=>{
                    if(once)return;once=true;
                    try{await Run(disk);app.Shutdown(0);}catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
                };
                return app.Run(w);
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
