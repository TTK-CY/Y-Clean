using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace ClearDrive {
    internal static partial class SelectionTests {
        static BinEntry Sample(int number,string name,long bytes,bool folder=false){
            string physical=Path.Combine(data.Root,"$R"+number.ToString("D6"));
            string origin=Path.Combine(@"D:\SquirrelTemp",name);
            var id=new Guard.BinIdentity{Id=(ulong)number+1,Volume=7,Created=101,Written=102,Bytes=bytes,Directory=folder};
            return new BinEntry(data,physical,origin,bytes,new DateTime(2026,12,25,11,10,54,DateTimeKind.Utc).AddMinutes(-number),id);
        }
        static BinListing Listing(params BinEntry[] items){
            var view=new BinListing{Available=true,Count=items.Length,Size=items.Sum(e=>e.Bytes)};
            view.Items.AddRange(items);return view;
        }
        static void CheckIdle(){
            Check(B("DRestore").IsVisible&&!B("DRestore").IsEnabled&&B("DAction").IsVisible&&!B("DAction").IsEnabled,"no bin action enabled without a check");
        }
        static void NoBulk(){
            Check(!page.drivePages.Any(p=>p.Chosen().Any())&&!B("Go").IsEnabled,"bin selection stays out of all-disk routine plan");
        }
        static async Task ExerciseNew(){
            await page.ScanAll();
            var c=page.drivePages[0];var d=page.drivePages[1];var e=page.drivePages[2];
            Click(c.Card);Tap("Basic");await Layout();
            Check(B("PickAllDrives").IsVisible&&B("PickAllDrives").IsEnabled&&!B("Go").IsEnabled,"all-drive button starts ready");
            Fits(page.E<TextBlock>("AllSize"),B("PickAllDrives"),"all-drive control after total");
            Fits(B("PickAllDrives"),page.E<TextBlock>("AllSpace"),"all-drive control before available space");
            Shot("global-before");Tap("PickAllDrives");
            Check(c.Chosen().Count()==2&&d.Chosen().Count()==2&&!e.Chosen().Any()&&BasicAll.IsChecked==true,"one click across both nonempty disks");
            Check(!B("PickAllDrives").IsEnabled&&B("ClearPicks").IsVisible&&Text("EstSize")=="16 MB"&&Text("Selected").Contains("2 个盘")&&Text("Selected").Contains("4 类"),"global summary and reset");
            Check(!page.drivePages.SelectMany(p=>p.Chosen()).Any(s=>s.Mode!=ActionType.Basic),"global choice cannot contain manual categories");
            Check(created.All(File.Exists)&&!page.E<Grid>("BatchSheet").IsVisible,"one click selects without executing");
            Shot("global-after");
            page.AskBatch();page.Window.UpdateLayout();
            Check(Text("BatchSummary").Contains("2 个盘")&&Text("BatchSummary").Contains("4 类")&&Text("BatchSummary").Contains("16 MB"),"batch review matches selected routine groups");
            Check(!B("PickAllDrives").IsEnabled&&!B("ClearPicks").IsEnabled,"global selection locked by batch confirmation");
            Tap("BatchNo");Click(d.Card);Tap("Basic");
            Check(BasicAll.IsChecked==true&&Categories().All(check=>check.IsChecked==check.IsEnabled),"global checks follow card changes");
            Toggle(Categories().First(b=>b.IsEnabled));
            Check(c.Chosen().Count()==2&&d.Chosen().Count()==1&&BasicAll.IsChecked==null&&B("PickAllDrives").IsEnabled,"single exception after global selection");
            Tap("PickAllDrives");Tap("ClearPicks");
            Check(!c.Chosen().Any()&&!d.Chosen().Any()&&BasicAll.IsChecked==false&&B("PickAllDrives").IsEnabled,"cancel global choices");
            Tap("Review");Tap("PickAllDrives");
            Check(c.Chosen().Count()==2&&d.Chosen().Count()==2&&!BasicAll.IsVisible&&Text("Note").Contains("单独确认"),"global command on review tab only selects routine categories");
            Tap("ClearPicks");data.TestDisconnected=true;
            Tap("PickAllDrives");
            Check(c.Chosen().Count()==2&&!d.Chosen().Any()&&Text("Message").Contains("跳过"),"drive unplugged after scan skipped");
            data.TestDisconnected=false;Tap("ClearPicks");Click(e.Card);Tap("Basic");
            Check(B("PickAllDrives").IsEnabled&&!BasicAll.IsEnabled,"global button available on empty card");
            page.Window.Width=670;page.Window.Height=520;await Layout();
            Tap("PickAllDrives");
            Check(!BasicAll.IsEnabled&&Text("EstSize")=="16 MB","global selection from empty disk");
            Fits(B("PickAllDrives"),page.E<TextBlock>("AllSpace"),"narrow global header");
            Shot("global-compact");Tap("ClearPicks");
            page.Window.Width=808;page.Window.Height=696;await Layout();Click(d.Card);Tap("Review");
            var x=Sample(1,"更新包示例-1.2.0-full.nupkg",262400017);
            var y=Sample(2,"app.7z",258479045);
            var z=Sample(3,"app.7z",424242);
            var folder=Sample(4,"旧安装文件夹",980000,true);
            page.TestBin=Listing(x,y);Open(Area.Bin);await Layout();
            CheckIdle();
            Check(Files.Items.Count==2&&All.IsVisible&&All.IsEnabled&&All.IsChecked==false&&Text("DSubtitle").Contains("496.7 MB"),"two-item D-drive bin with size");
            Check(B("DRestore").Content.ToString()=="还原到原位置"&&B("DAction").Content.ToString()=="永久删除所选"&&B("BinRefresh").IsVisible,"separate restore and delete controls");
            Check(Rows().All(r=>r.Note.Contains(@"D:\SquirrelTemp")&&r.Note.Contains("删除")&&r.Link==Visibility.Collapsed),"original folder and deletion date, no link to internal paths");
            Check(!B("PickAllDrives").IsEnabled&&Text("DHint").Contains("未勾选"),"bin blocks global action");
            Check(Enumerable.Range(0,2).All(i=>FileBox(i).IsVisible&&!FileBox(i).IsChecked.Value),"both listed entries render as individual checkboxes");
            Shot("bin-empty-selection");Toggle(FileBox(1));await Layout();
            Check(B("DRestore").IsEnabled&&B("DAction").IsEnabled&&Text("DFoot").Contains("已选 1 项")&&All.IsChecked==null,"one item can be restored or deleted");
            Shot("bin-one");
            Tap("DRestore");
            Check(Text("CTitle").Contains("还原")&&Text("CTitle").Contains("D 盘")&&Text("CText").Contains("不覆盖")&&Text("CFiles").Contains("app.7z")&&!Text("CFiles").Contains(x.Name),"restore only checked entry");
            Check(!SelectKey()&&!All.IsEnabled&&!B("BinRefresh").IsEnabled&&B("Yes").Content.ToString()=="确认还原","confirmation locks changes");
            Shot("bin-restore");Tap("No");
            Check(Rows().Count(f=>f.Checked)==1&&FileBox(1).IsChecked==true,"cancel restore preserves checked row");
            Tap("DAction");
            Check(Text("CTitle").Contains("永久删除")&&Text("CText").Contains("未勾选")&&Text("CText").Contains("已选 1 项")&&Text("CFiles").Contains("app.7z")&&!Text("CFiles").Contains(x.Name),"delete only selected item");
            Check(B("Yes").Content.ToString()=="确认永久删除"&&Text("CText").Contains("无法"),"permanent deletion unmistakable");
            Shot("bin-delete");Tap("No");Tap("FileClear");CheckIdle();
            Check(SelectKey()&&Rows().All(r=>r.Checked)&&Text("DFoot").Contains("496.7 MB"),"Ctrl+A selects listed entries");
            Tap("DAction");
            Check(Text("CFiles").Contains(x.Name)&&Text("CFiles").Contains(y.Name)&&Text("CText").Contains("2 项"),"all still lists entries, no whole-bin operation");
            Tap("No");Toggle(All);CheckIdle();NoBulk();
            page.TestBin=Listing(x,y,z,folder);Tap("BinRefresh");await Layout();
            Check(!Rows().Any(r=>r.Checked)&&Files.Items.Count==4&&B("BinRefresh").IsEnabled,"refresh resets old selection and includes new arrivals");
            Toggle(All);
            Check(!B("DRestore").IsEnabled&&B("DAction").IsEnabled&&Text("DFoot").Contains("一个版本"),"two versions to the same destination cannot overwrite each other");
            Toggle(FileBox(2));
            Check(B("DRestore").IsEnabled&&Rows().Count(r=>r.Checked)==3,"one version chosen resolves conflict");
            Tap("DRestore");
            Check(Text("CText").Contains("1 个文件夹")&&Text("CFiles").Contains(folder.Name),"folder scope explicit on restore");
            Tap("No");Tap("DAction");
            Check(Text("CText").Contains("文件夹及其内容"),"folder removal warning");
            Tap("No");
            page.Window.Width=500;page.Window.Height=335;await Layout();
            Fits(B("FileClear"),page.E<TextBlock>("DSubtitle"),"compact bin selection controls");
            Fits(page.E<TextBlock>("DSubtitle"),B("BinRefresh"),"compact bin totals fit");
            Fits(page.E<TextBlock>("DFoot"),B("DBack"),"compact bin footer fits");
            Fits(B("DRestore"),B("DAction"),"compact bin actions separate");
            Shot("bin-compact");Tap("Dismiss");Open(Area.Bin);CheckIdle();
            page.TestBin=Listing(Enumerable.Range(1,230).Select(n=>Sample(n,"测试-"+n+".7z",n)).ToArray());
            Tap("BinRefresh");await Layout();Toggle(All);
            Check(Files.Items.Count==230&&Rows().Count(f=>f.Checked)==230,"more than 150 entries with virtualized selection");
            Files.ScrollIntoView(Files.Items[229]);await Layout();
            Check(FileBox(229).IsChecked==true,"last bin row checked after scrolling");
            Toggle(FileBox(229));Tap("DAction");
            Check(Text("CText").Contains("229 项")&&Text("CFiles").Contains("226 项"),"long confirmation respects exception");
            Tap("No");page.TestBin=Listing(x);page.TestBin.Partial=true;page.TestBin.Count=3;Tap("BinRefresh");Toggle(All);Tap("DAction");
            Check(Text("CText").Contains("1 项")&&Text("CFiles").Contains(x.Name)&&!Text("CFiles").Contains(y.Name),"partial listing never expands into invisible entries");
            Tap("No");
            page.TestBin=Listing(Sample(24,"目录大小不明",0,true));Tap("BinRefresh");Toggle(All);
            Check(Text("DFoot").Contains("大小未知")&&Text("DSubtitle").Contains("大小未知")&&Rows().Single().Amount=="大小未知","unknown folder sizes never displayed as zero");
            Tap("DAction");Check(Text("CText").Contains("大小未知")&&Text("CFiles").Contains("大小未知"),"confirmation distinguishes unknown folder size");
            Tap("No");page.TestBin=new BinListing();Tap("BinRefresh");
            CheckIdle();Check(!All.IsEnabled&&!SelectKey()&&Text("DEmpty").Contains("核实"),"unavailable shell blocks all actions");
            page.TestBin=new BinListing{Available=true};Tap("BinRefresh");CheckIdle();
            Check(!SelectKey()&&Text("DEmpty").Contains("为空"),"empty shell after refresh");
            Tap("Dismiss");Open(Area.Videos);
            Check(!B("DRestore").IsVisible&&!B("BinRefresh").IsVisible&&B("DAction").Content.ToString()=="移到回收站","no bin actions leak into personal list");
            Tap("Dismiss");NoBulk();
            page.TestBin=null;
            page.TestDisks=new List<DiskLayout>{empty};await page.ScanAll();
            Check(!B("PickAllDrives").IsEnabled&&!B("Go").IsEnabled,"no eligible drives no global action");
            await page.ChangeDisk(primary);
            Check(!B("PickAllDrives").IsVisible&&created.All(File.Exists),"single-drive mode excludes global button and no fixtures damaged");
        }
    }
}
