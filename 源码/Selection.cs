using System;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ClearDrive {
    internal sealed partial class Page {
        static bool CanPickFiles(Section section){
            return section!=null&&(section.Mode==ActionType.Review||section.Mode==ActionType.Recycle||section.Mode==ActionType.Bin);
        }

        void WireSelection(){
            E<CheckBox>("BasicAll").Click+=(o,e)=>{
                if(BasicSelectionActive())SelectBasic(!result.Basic.Where(s=>s.Count>0).All(s=>selected[s.Id]));
            };
            B("BasicClear").Click+=(o,e)=>{
                if(BasicSelectionActive()&&B("BasicClear").IsVisible)SelectBasic(false);
            };
            E<CheckBox>("FileAll").Click+=(o,e)=>{
                if(FileSelectionActive())SelectFiles(!fileRows.All(row=>row.Checked));
            };
            B("FileClear").Click+=(o,e)=>{
                if(FileSelectionActive()&&B("FileClear").IsVisible)SelectFiles(false);
            };
        }
        bool BasicSelectionActive(){
            var box=E<CheckBox>("BasicAll");
            return !exiting&&Ready&&!showReview&&!BlockingPanel&&box.IsVisible&&box.IsEnabled&&
                result.Disk==disk&&(!IsAll||activePage.Snapshot==result);
        }
        bool FileSelectionActive(){
            var box=E<CheckBox>("FileAll");
            return !exiting&&Ready&&!locations&&CanPickFiles(current)&&fileRows.Count>0&&
                Visible("Overlay")&&!Visible("Confirm")&&box.IsVisible&&box.IsEnabled&&
                Object.ReferenceEquals(E<ListBox>("Files").ItemsSource,fileRows);
        }
        internal bool SelectionShortcut(ModifierKeys modifiers,bool repeat){
            if(modifiers!=ModifierKeys.Control)return false;
            if(FileSelectionActive()){
                if(!repeat)SelectFiles(true);
                return true;
            }
            if(!BasicSelectionActive())return false;
            if(!repeat)SelectBasic(true);
            return true;
        }
        void SelectFiles(bool check){
            // Work on the current scan, including virtualized rows. Recalculate the summary once.
            foreach(var row in fileRows)row.SetChecked(check,false);
            SelectionChanged();
        }
        void SelectBasic(bool check){
            // In all-drive mode selected belongs only to the active card.
            intentVersion++;
            foreach(var s in result.Basic)if(s.Count>0)selected[s.Id]=check;
            SyncBasicBoxes();
            Footer();
        }
        void SyncBasicBoxes(){
            foreach(var row in E<StackPanel>("Rows").Children.OfType<Grid>())
                foreach(var box in row.Children.OfType<CheckBox>())
                    box.IsChecked=box.IsEnabled&&selected[(Area)box.Tag];
        }
        void UpdateBasicSelection(){
            V("BasicSelection",!showReview);
            if(showReview)return;
            var eligible=result.Basic.Where(s=>s.Count>0).ToList();
            UpdateSelection(false,eligible.Count(s=>selected[s.Id]),eligible.Count);
        }
        void UpdateSelection(bool files,int count,int total){
            var box=E<CheckBox>(files?"FileAll":"BasicAll");
            var clear=B(files?"FileClear":"BasicClear");
            bool all=count>0&&count==total;
            string name=files?current.Title:disk.Letter+" 盘常规清理项目";
            string unit=files?(current.Mode==ActionType.Bin?" 项":" 个文件"):" 类";
            string scope=files?"当前「"+current.Title+"」清单":disk.Letter+" 盘可勾选的常规项目";
            box.IsEnabled=total>0;
            box.IsChecked=count==0?false:all?(bool?)true:null;
            box.Content=all?"取消全选":!files&&IsAll?"全选本盘":"全选";
            clear.ToolTip="取消"+scope+"的全部勾选，不会删除文件。";
            box.ToolTip=total==0?"暂无可勾选的项目。":all?clear.ToolTip:
                "全选"+scope+"（Ctrl+A）。"+(files?"包括滚动后才能看到的文件。":"不影响其他盘或需确认的项目。");
            AutomationProperties.SetName(box,(all?"取消全选":"全选")+name);
            AutomationProperties.SetName(clear,"取消全选"+name);
            AutomationProperties.SetHelpText(box,"已选 "+Format.Count(count)+unit+"，共 "+Format.Count(total)+unit+"。");
            // Mixed state offers both directions without having to select the rest first.
            V(clear.Name,count>0&&!all);
        }
    }
}
