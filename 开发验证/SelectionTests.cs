using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ClearDrive {
    internal static partial class SelectionTests {
        static CheckBox BasicAll {get{return page.E<CheckBox>("BasicAll");}}
        static IEnumerable<CheckBox> Categories(){
            return page.E<StackPanel>("Rows").Children.OfType<Grid>().SelectMany(x=>x.Children.OfType<CheckBox>());
        }
        static bool SelectKey(){return page.SelectionShortcut(ModifierKeys.Control,false);}
        static void SeedSelection(){
            var cache=Path.Combine(primary.Local,@"NVIDIA\DXCache");
            Make(cache,"1122334455667788.nvph",9);
            Make(primary.Temp,"MSI1234.log",4);
            Make(Path.Combine(primary.Local,"miebo-updater"),"installer.exe",61);
            Make(Path.Combine(primary.Local,"code-updater"),"installer.exe",38);
            Make(Path.Combine(data.Root,"SquirrelTemp"),"SquirrelSetup.log",2);
            Make(Path.Combine(data.Root,"Temp"),"MSI1234.log",1);
            // A relocated Desktop is optional on a data disk.
            typeof(DiskLayout).GetField("Desktop").SetValue(data,Path.Combine(data.Root,"Desktop"));
            for(int i=1;i<=3;i++){
                Make(Path.Combine(primary.Local,"CrashDumps"),"Example.exe."+i+".dmp",i);
                Make(Path.Combine(primary.Roam,@"Blackmagic Design\DaVinci Resolve\Support\DVIP\Cache"),i.ToString("x16")+".cache",i,120);
                Make(primary.Desktop,"课程资料"+i+".zip",105+i);
                Make(primary.Videos,"录屏示例 "+i+".mp4",135+i*12);
                Make(Path.Combine(data.Root,"CrashDumps"),"Example.exe."+i+".dmp",i);
                Make(Path.Combine(data.Root,@"SteamLibrary\steamapps\shadercache\"+i+@"\fozpipelinesv6"),"steamapp_pipeline_cache.foz",i);
                Make(Path.Combine(data.Root,"安装包"),"软件示例 "+i+".zip",8+i);
                Make(Path.Combine(data.Root,"录屏"),"屏幕录像 "+i+".mp4",101+i);
                Make(Path.Combine(data.Root,"素材"),"剪辑素材 "+i+".mov",112+i);
                Make(data.Desktop,"安装文件 "+i+".7z",108+i);
            }
            Make(primary.Videos,"新录制.mp4",108,1);
            Make(Path.Combine(data.Root,"素材"),"新素材.mp4",114,1);
            Make(Path.Combine(data.Root,"素材","备份"),"保留.mov",117);
        }
        static void Fits(FrameworkElement first,FrameworkElement last,string label){
            var w=page.Window;
            var a=first.TranslatePoint(new Point(first.ActualWidth,0),w);
            var b=last.TranslatePoint(new Point(0,0),w);
            Check(first.IsVisible&&last.IsVisible&&first.ActualWidth>0&&a.X<=b.X+1,label);
        }
        static async Task CheckList(Section section){
            bool recycle=section.Mode==ActionType.Recycle;
            string tag=page.result.Disk.Letter+" "+section.Id+" ";
            Open(section.Id);await Layout();
            Check(All.IsVisible&&All.IsEnabled&&All.IsChecked==false&&!B("FileClear").IsVisible&&!B("DAction").IsEnabled,tag+"initial state");
            Check(Files.Items.Count==section.Count&&section.Count>=2&&Rows().All(f=>!f.Checked&&f.Checkbox==Visibility.Visible),tag+"only selectable file rows");
            Check(AutomationProperties.GetName(All)=="全选"+section.Title&&Text("DHint").Contains("Ctrl+A")&&
                Text("DHint").Contains(recycle?"回收站":"永久删除"),tag+"correct operation hint");
            Toggle(All);
            Check(Rows().All(f=>f.Checked)&&All.IsChecked==true&&All.Content.ToString()=="取消全选"&&
                B("DAction").IsEnabled&&!B("FileClear").IsVisible&&Text("DFoot").Contains(Format.Size(section.Bytes)),tag+"all rows and size");
            Check(Rows().All(f=>f.Batch.Area==section.Id&&page.result.Disk.Contains(f.Location)),tag+"disk and category boundary");
            if(section.Id==Area.Videos&&page.result.Disk==primary)Shot("video-selected");
            Toggle(FileBox(0));
            var except=Rows().First();
            Check(All.IsChecked==null&&B("FileClear").IsVisible&&Text("DFoot").Contains(Format.Size(section.Bytes-except.Bytes)),tag+"manual exception");
            Fits(B("FileClear"),page.E<TextBlock>("DSubtitle"),tag+"actions do not overlap summary");
            if(section.Id==Area.Videos&&page.result.Disk==primary)Shot("video-mixed");
            if(B("DSwitch").IsVisible){
                Tap("DSwitch");
                Check(!All.IsVisible&&!B("FileClear").IsVisible&&!SelectKey()&&!B("DAction").IsEnabled,tag+"blocked in locations");
                Tap("DSwitch");await Layout();
                Check(All.IsChecked==null&&B("FileClear").IsVisible&&!except.Checked,tag+"back retains partial state");
            }
            Tap("DAction");
            Check(page.E<Grid>("Confirm").IsVisible&&Text("CTitle").Contains(section.Title)&&Text("CTitle").Contains(page.result.Disk.Letter+" 盘")&&
                !Text("CText").Contains("全部")&&Text("CText").Contains((section.Count-1)+" 个文件")&&
                Text("CText").Contains(Format.Size(section.Bytes-except.Bytes))&&!SelectKey(),tag+"partial confirmation honors exceptions");
            Tap("No");Tap("FileClear");
            Check(!Rows().Any(f=>f.Checked)&&!B("DAction").IsEnabled&&!B("FileClear").IsVisible&&All.IsChecked==false,tag+"one click clears partial");
            Check(SelectKey()&&All.IsChecked==true&&Rows().All(f=>f.Checked),tag+"Ctrl+A");
            Tap("DAction");
            Check(Text("CText").Contains("全部 "+section.Count+" 个文件")&&Text("CText").Contains(Format.Size(section.Bytes))&&
                B("Yes").Content.ToString()==(recycle?"确认移入":"确认永久删除")&&
                Text("CText").Contains(recycle?"交给 Windows":"无法撤销"),tag+"full confirmation destination");
            if(!recycle&&section.Id==Area.Reports)Shot("permanent-confirm");
            Tap("No");
            Check(Rows().All(f=>f.Checked&&File.Exists(f.Location)),tag+"cancel preserves files and selections");
            Toggle(All);
            Check(!Rows().Any(f=>f.Checked)&&All.IsChecked==false&&!B("DAction").IsEnabled,tag+"toggle clears all");
            Toggle(All);Tap("Dismiss");Open(section.Id);
            Check(All.IsChecked==false&&!Rows().Any(f=>f.Checked)&&!B("DAction").IsEnabled,tag+"reopen resets");
            Tap("Dismiss");
        }
        static async Task CheckReviewLists(DiskLayout disk,int count){
            Tap("Review");
            Check(!BasicAll.IsVisible&&!B("BasicClear").IsVisible&&!SelectKey(),disk.Letter+" no cross-category review selection");
            var review=page.result.Review.ToList();
            var files=review.Where(s=>s.Mode==ActionType.Review||s.Mode==ActionType.Recycle).ToList();
            Check(files.Count==count&&page.result.Disk==disk,disk.Letter+" all expected review groups");
            foreach(var s in files)await CheckList(s);
            foreach(var s in review.Except(files)){
                Open(s.Id);
                if(s.Mode==ActionType.Bin)Check(All.IsVisible&&!All.IsEnabled&&!B("DRestore").IsEnabled&&!B("DAction").IsEnabled&&!SelectKey(),disk.Letter+" empty bin protected");
                else Check(!All.IsVisible&&!B("FileClear").IsVisible&&!SelectKey(),disk.Letter+" "+s.Id+" read-only, no bulk action");
                Tap("Dismiss");
            }
        }
        static async Task ExerciseSelection(){
            page.Window.Width=808;page.Window.Height=696;
            SeedSelection();
            await page.ChangeDisk(primary);await Layout();
            Check(BasicAll.IsVisible&&BasicAll.IsEnabled&&BasicAll.IsChecked==true&&BasicAll.Content.ToString()=="取消全选","single defaults reflect current picks");
            Check(Categories().Count(b=>b.IsEnabled)==2&&Categories().Count(b=>b.IsChecked==true)==2,"two eligible categories only");
            Toggle(BasicAll);
            Check(!Categories().Any(b=>b.IsChecked==true)&&!B("Go").IsEnabled&&Text("EstSize")=="","single clear and footer");
            Check(SelectKey()&&BasicAll.IsChecked==true&&Text("EstSize")=="13 MB"&&B("Go").IsEnabled,"single Ctrl+A and total");
            Check(Categories().All(b=>b.IsChecked==b.IsEnabled),"disabled categories left alone");
            Toggle(Categories().First(b=>b.IsEnabled));
            Check(BasicAll.IsChecked==null&&B("BasicClear").IsVisible&&Text("EstSize")=="4 MB","basic partial selection");
            Shot("basic-mixed");
            Open(Area.Temp);
            Check(!All.IsVisible&&!B("FileClear").IsVisible&&!SelectKey()&&BasicAll.IsChecked==null,"basic file preview cannot select");
            Tap("Dismiss");Tap("Help");
            Check(!SelectKey()&&!All.IsVisible,"help does not change main picks");Tap("Dismiss");
            await page.OpenDrives();Check(!SelectKey()&&BasicAll.IsChecked==null,"drive picker blocks Ctrl+A");Tap("DriveClose");
            Tap("BasicClear");
            Check(BasicAll.IsChecked==false&&!B("Go").IsEnabled&&!B("BasicClear").IsVisible,"clear partial basic directly");
            Toggle(Categories().First(b=>b.IsEnabled));Toggle(BasicAll);
            Check(BasicAll.IsChecked==true&&Text("EstSize")=="13 MB","basic mixed click fills rest");
            await CheckReviewLists(primary,6);
            Tap("Basic");
            Check(BasicAll.IsChecked==true&&Text("EstSize")=="13 MB","review selections never change basic choices");
            Tap("Review");page.E<CheckBox>("Recent").IsChecked=true;await page.Scan();
            Open(Area.Videos);Toggle(All);
            Check(Files.Items.Count==4&&Rows().All(f=>f.Checked)&&Rows().Any(f=>f.Title=="新录制.mp4"),"video recent opt-in");
            Tap("Dismiss");
            page.TestDisks=new List<DiskLayout>{primary,data,empty};
            var scanning=page.ScanAll();
            Check(!BasicAll.IsVisible&&!SelectKey(),"scan locks selection controls");
            await scanning;Tap("Basic");await Layout();
            var c=page.drivePages[0];var d=page.drivePages[1];var e=page.drivePages[2];
            Check(BasicAll.IsVisible&&BasicAll.IsChecked==false&&BasicAll.Content.ToString()=="全选本盘"&&!B("Go").IsEnabled,"all disks opt in");
            Toggle(BasicAll);
            Check(c.Chosen().Count()==2&&!d.Chosen().Any()&&!e.Chosen().Any()&&Text("EstSize")=="13 MB","select current system drive only");
            Click(d.Card);Tap("Basic");
            Check(BasicAll.IsChecked==false&&Text("EstSize")=="13 MB","other disk has separate master");
            Check(SelectKey()&&d.Chosen().Count()==2&&c.Chosen().Count()==2&&Text("EstSize")=="16 MB","combined all-drive totals");
            Toggle(Categories().First(b=>b.IsEnabled));
            Check(d.Chosen().Count()==1&&B("BasicClear").IsVisible&&c.Chosen().Count()==2,"mixed state isolated");
            Shot("drives-mixed");
            page.Window.Width=670;page.Window.Height=520;await Layout();
            Fits(B("BasicClear"),B("Days"),"compact basic controls fit");
            Fits(B("ClearPicks"),B("Go"),"compact all-drive footer fits");
            Shot("drives-compact");page.Window.Width=808;page.Window.Height=696;await Layout();
            Tap("BasicClear");
            Check(!d.Chosen().Any()&&c.Chosen().Count()==2&&Text("EstSize")=="13 MB","clear partial only on active drive");
            Toggle(BasicAll);Toggle(BasicAll);
            Check(!d.Chosen().Any()&&c.Chosen().Count()==2,"cancel-all only on active drive");
            page.AskBatch();page.Window.UpdateLayout();
            Check(page.E<Grid>("BatchSheet").IsVisible&&!SelectKey()&&Text("BatchSummary").Contains("1 个盘")&&Text("BatchSummary").Contains("13 MB"),"batch modal isolates current selection");
            Tap("BatchNo");Click(c.Card);
            Check(BasicAll.IsChecked==true&&Categories().Count(b=>b.IsChecked==true)==2,"returning to card reflects snapshot");
            Tap("ClearPicks");
            Check(!c.Chosen().Any()&&!d.Chosen().Any()&&!B("Go").IsEnabled&&BasicAll.IsChecked==false&&Text("Selected")==""&&Text("EstSize")=="","global clear resets all summaries");
            Click(e.Card);Tap("Basic");
            Check(BasicAll.IsVisible&&!BasicAll.IsEnabled&&BasicAll.IsChecked==false&&!SelectKey(),"empty disk bulk action disabled");
            Click(d.Card);Tap("Review");await page.SelectExtra(Path.Combine(data.Root,"素材"));
            await CheckReviewLists(data,7);
            Check(!page.drivePages.Any(p=>p.Chosen().Any())&&!B("Go").IsEnabled,"all manual categories isolated from routine cleanup");
            Open(Area.Extra);Toggle(All);
            Check(Files.Items.Count==3&&Rows().All(f=>!f.Location.Contains("备份")&&f.Title!="新素材.mp4"),"custom folder and date exclusions");
            Tap("Dismiss");Tap("Basic");Toggle(BasicAll);
            await page.Scan();
            Check(BasicAll.IsChecked==false&&!d.Chosen().Any(),"rescan resets active all-drive master");
            Check(created.All(File.Exists),"selection-only suite leaves all fixtures intact");
        }
    }
}
