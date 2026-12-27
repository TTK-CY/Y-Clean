using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ClearDrive {
    internal sealed partial class Page {
        int driveRequest;
        bool chooseDataTab;
        string extraFolder;
        void SetDriveTitle(){
            Window.Title="逸清理  ·  "+(IsAll?"全部磁盘  ·  ":"")+disk.Letter+" 盘";
            T("DriveLabel").Text=disk.Letter+" 盘";
            T("FreeTitle").Text=disk.Letter+" 盘可用空间";
            T("MiniFree").Text=disk.Letter+" 盘";
            AutomationProperties.SetName(B("DriveButton"),"切换磁盘，当前为 "+disk.Letter+" 盘");
            B("DriveButton").ToolTip="当前为 "+disk.Letter+" 盘"+(disk.IsData?"（数据盘）":"（系统盘）")+"，点击切换";
        }
        void SetupDrivePicker(){
            SetDriveTitle();
            B("DriveButton").Click+=async(o,e)=>await OpenDrives();
            B("DriveClose").Click+=(o,e)=>CloseDrives();
            B("ForgetFolder").Click+=async(o,e)=>await SelectExtra(null);
        }
        sealed class DialogOwner : System.Windows.Forms.IWin32Window {
            public IntPtr Handle {get; private set;}
            public DialogOwner(Window window){Handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;}
        }
        async Task PickFolder(){
            if(busy||!disk.IsData||!showReview||Visible("Overlay")||Visible("DrivePicker")||Visible("BatchSheet"))return;
            try{
                using(var dialog=new System.Windows.Forms.FolderBrowserDialog()){
                    dialog.RootFolder=Environment.SpecialFolder.MyComputer;
                    dialog.Description="请选择 "+disk.Letter+" 盘的普通文件夹，检查 100 MB 以上的视频、压缩包和安装包。不会自动删除。";
                    dialog.SelectedPath=extraFolder??disk.Drive;
                    dialog.ShowNewFolderButton=false;
                    if(dialog.ShowDialog(new DialogOwner(Window))==System.Windows.Forms.DialogResult.OK)
                        await SelectExtra(dialog.SelectedPath);
                }
            }catch{Notice("无法打开文件夹选择器，请检查磁盘是否可用。",true);}
        }
        internal async Task SelectExtra(string path){
            if(busy||!disk.IsData||!showReview||Visible("Overlay")||Visible("DrivePicker")||Visible("BatchSheet"))return;
            if(path!=null&&!Scanner.AllowsFolder(disk,path)){
                Notice("请选择 "+disk.Letter+" 盘的普通文件夹。根目录、系统、游戏库、备份和同步目录等位置会跳过。",true);
                return;
            }
            extraFolder=path;
            intentVersion++;
            T("Summary").ToolTip=null;
            await Scan();
        }
        void CloseDrives(){
            driveRequest++;
            intentVersion++;
            V("DrivePicker",false);
            E<Grid>("Main").IsEnabled=true;
            B("DriveButton").Focus();
        }
        Button VolumeButton(LocalVolume v){
            bool active=disk.Volume!=null&&disk.Volume.Matches(v);
            string letter=v.Root.Substring(0,1)+" 盘";
            string kind=v.SystemDrive?"系统盘":"数据盘";
            string summary="可用 "+Format.Size(v.Free)+"   /   共 "+Format.Size(v.Total);
            var layout=new Grid{Width=402};
            layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(49)});
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(50)});
            var icon=Glyph(Area.Drivers);Grid.SetColumn(icon,0);layout.Children.Add(icon);
            var body=new StackPanel{Margin=new Thickness(4,0,5,0),VerticalAlignment=VerticalAlignment.Center};
            var head=new StackPanel{Orientation=Orientation.Horizontal};
            head.Children.Add(Label(letter,16,"#19344B",true));
            var type=Label(kind+"  ·  "+v.FileSystem,12,"#526E82");
            type.Margin=new Thickness(10,1,0,0);head.Children.Add(type);
            body.Children.Add(head);
            var bar=new Grid{Height=5,Margin=new Thickness(0,4,0,4)};
            var track=new Border{Background=Ink("#DDE7ED"),CornerRadius=new CornerRadius(3)};
            bar.Children.Add(track);
            double used=1-Math.Max(0,Math.Min(1,v.Free/(double)v.Total));
            var fill=new Border{HorizontalAlignment=HorizontalAlignment.Left,Background=Ink(used>.9?"#D98F37":"#25A599"),CornerRadius=new CornerRadius(3)};
            bar.SizeChanged+=(o,e)=>fill.Width=e.NewSize.Width*used;
            bar.Children.Add(fill);body.Children.Add(bar);
            body.Children.Add(Label(summary,12,"#506678"));
            Grid.SetColumn(body,1);layout.Children.Add(body);
            if(active){
                var current=Label("当前",13,"#03766E",true);
                current.HorizontalAlignment=HorizontalAlignment.Right;
                Grid.SetColumn(current,2);layout.Children.Add(current);
            }else{
                var arrow=new Path{Data=Geometry.Parse("M1,1 L6,6 L1,11"),Stroke=Ink("#6C8798"),StrokeThickness=1.7,StrokeLineJoin=PenLineJoin.Round,
                    HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,5,0)};
                Grid.SetColumn(arrow,2);layout.Children.Add(arrow);
            }
            var button=new Button{Style=Style("Button"),Tag=v,Content=layout,Padding=new Thickness(10,8,10,8),Margin=new Thickness(1,2,1,4),
                Background=Ink(active?"#EBF8F5":"#F8FAFC"),BorderBrush=Ink(active?"#60BEAE":"#DFE8EE")};
            AutomationProperties.SetName(button,letter+"，"+kind+"，"+summary+(active?"，当前磁盘":""));
            AutomationProperties.SetAutomationId(button,"Drive"+v.Root.Substring(0,1));
            int request=driveRequest;
            button.Click+=async(o,e)=>{
                if(busy||request!=driveRequest||!Visible("DrivePicker"))return;
                CloseDrives();
                if(active&&disk.IsCurrent()&&result!=null)return;
                try{await ChangeDisk(new DiskLayout(v));}
                catch{Notice("磁盘可能已断开或发生变化，未切换。请重新选择。",true);}
            };
            return button;
        }
        internal async Task OpenDrives(){
            if(IsAll||busy||exiting||Visible("DrivePicker")||Visible("Overlay")||Visible("BatchSheet"))return;
            int request=++driveRequest;
            intentVersion++;
            var panel=E<StackPanel>("DriveList");panel.Children.Clear();
            E<Grid>("Main").IsEnabled=false;V("DrivePicker",true);
            T("DriveFoot").Text="正在读取本地磁盘…";
            B("DriveClose").Focus();
            try{
                var entries=await Task.Run(()=>LocalVolume.List());
                if(request!=driveRequest||!Visible("DrivePicker")||exiting)return;
                foreach(var v in entries)panel.Children.Add(VolumeButton(v));
                T("DriveFoot").Text=entries.Count==0?"没有找到可用的本地固定磁盘。请连接后重试。":"仅列出可用的本地固定磁盘。选择磁盘不会自动删除文件。";
                E<ScrollViewer>("DriveScroll").ScrollToTop();
            }catch{if(request==driveRequest)T("DriveFoot").Text="暂时无法列出磁盘，请关闭后重试。";}
        }
        internal async Task ChangeDisk(DiskLayout next){
            if(next==null||busy||exiting||Visible("Overlay")||Visible("DrivePicker")||Visible("BatchSheet")||!next.IsCurrent())return;
            if(IsAll)LeaveAllMode();
            intentVersion++;overlayId++;
            current=null;pending=null;result=null;selected.Clear();fileRows.Clear();
            E<StackPanel>("Rows").Children.Clear();
            E<ListBox>("Files").ItemsSource=null;
            E<CheckBox>("Recent").IsChecked=false;
            extraFolder=null;V("ForgetFolder",false);T("Summary").ToolTip=null;
            showReview=false;chooseDataTab=next.IsData;
            disk=next;
            SetDriveTitle();V("ReviewBadge",false);
            B("Basic").Foreground=Ink("#007B73");B("Review").Foreground=Ink("#526A7E");
            V("ReviewOn",false);V("BasicOn",true);V("Days",true);V("Recent",false);
            await Scan();
        }
    }
}
