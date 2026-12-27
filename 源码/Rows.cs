using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;
using System.Windows.Shapes;

namespace ClearDrive {
    internal sealed partial class Page {
        static FrameworkElement Glyph(Area id) {
            if(id==Area.SteamWeb)id=Area.Web;
            if(id==Area.OldLogs)id=Area.Reports;
            if(id==Area.ShaderFiles)id=Area.Nvidia;
            if(id==Area.Packages)id=Area.Installers;
            if(id==Area.MediaFolders)id=Area.Videos;
            if(id==Area.GameFolders)id=Area.Desktop;
            if(id==Area.Extra)id=Area.Temp;
            string fg="#087C76",bg="#E2F5EF";
            string data="M3,6 H21 V18 H3 Z M7,9 H13 V15 H7 Z M17,10 V14 M8,18 V21 M15,18 V21 M1,4 V20";
            switch(id){
                case Area.DirectX: fg="#4064C7";bg="#E9EEFF";data="M3,6 H21 V17 H3 Z M12,17 V21 M8,21 H16 M7,12 L10,9 M10,14 L15,9";break;
                case Area.Web: fg="#7354C0";bg="#F0EBFC";data="M2.5,12 A9.5,9.5 0 1 1 21.5,12 A9.5,9.5 0 1 1 2.5,12 Z M12,2.5 C6,7 6,17 12,21.5 C18,17 18,7 12,2.5 M3,12 H21";break;
                case Area.Temp: fg="#B9711D";bg="#FFF1DB";data="M2,6 Q2,4 4,4 H9 L12,7 H20 Q22,7 22,9 V18 Q22,20 20,20 H4 Q2,20 2,18 Z M3,10 H21";break;
                case Area.Reports: fg="#9D5D27";bg="#FDF0DB";data="M5,2 H14 L19,7 V22 H5 Z M14,2 V8 H19 M12,11 V15 M12,18 L12,18.3";break;
                case Area.Resolve: fg="#AE4874";bg="#FBE7F0";data="M12,12 C2,1 22,1 12,12 Z M12,12 C-4,10 6,26 12,12 Z M12,12 C28,10 18,26 12,12 Z";break;
                case Area.Installers: fg="#405CBA";bg="#E9EFFF";data="M3,7 L12,2 L21,7 V17 L12,22 L3,17 Z M3,7 L12,12 L21,7 M12,12 V22 M7.5,4.5 L16.5,9.5";break;
                case Area.Downloads: data="M12,2 V15 M6,9 L12,15 L18,9 M3,15 V20 Q3,21 5,21 H19 Q21,21 21,20 V15";break;
                case Area.Videos: fg="#99549F";bg="#F8E8F9";data="M4,5 H14 Q16,5 16,7 V17 Q16,19 14,19 H4 Q2,19 2,17 V7 Q2,5 4,5 Z M16,10 L22,6 V18 L16,14";break;
                case Area.Desktop: fg="#315DA2";bg="#E6F1FF";data="M2,4 H22 V17 H2 Z M7,21 H17 M12,17 V21 M2,14 H22";break;
                case Area.Bin: fg="#B04C40";bg="#FDEBE7";data="M3,6 H21 M9,6 V3 H15 V6 M5,6 L6,21 H18 L19,6 M10,10 V17 M14,10 V17";break;
                case Area.Drivers: fg="#526981";bg="#EAF0F5";data="M3,13 L6,4 H18 L21,13 V20 H3 Z M3,13 H21 M7,16.5 H8 M12,16.5 H17";break;
                case Area.Locations: fg="#427A67";bg="#E2F3EC";data="M3,5 H21 V17 H11 L6,21 V17 H3 Z M7,10 H17 M7,13 H14";break;
            }
            var p=new Path{Data=Geometry.Parse(data),Stroke=Ink(fg),StrokeThickness=1.75,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            var canvas=new Canvas{Width=24,Height=24,Children={p}};
            return new Border{Width=39,Height=39,CornerRadius=new CornerRadius(11),Background=Ink(bg),Child=new Viewbox{Width=22,Height=22,Child=canvas},VerticalAlignment=VerticalAlignment.Center};
        }
        static TextBlock Label(string text,int size,string color,bool bold=false){
            return new TextBlock{Text=text,FontSize=size,Foreground=Ink(color),FontWeight=bold?FontWeights.DemiBold:FontWeights.Normal,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        }
        // Advice describes the category only. It never controls eligibility or selection.
        static string AdviceTitle(Section s){
            switch(s.Mode){
                case ActionType.Basic:return "推荐清理";
                case ActionType.Bin:return "谨慎处理";
                case ActionType.Inspect:return "仅供查看";
                default:return "谨慎删除";
            }
        }
        static string AdviceReason(Area id){
            switch(id){
                case Area.Nvidia:return "游戏会重建缓存，下次启动可能稍慢。";
                case Area.DirectX:return "系统会重建缓存，画面加载可能稍慢。";
                case Area.Web:return "保留登录信息和浏览记录，网页会重新加载。";
                case Area.Temp:return "只清理旧安装日志和临时组件，保留文档。";
                case Area.Reports:return "若还在排查程序闪退，请保留这些报告。";
                case Area.Resolve:return "重建缓存需要时间，剪辑期间建议保留。";
                case Area.Installers:return "更新未完成时请保留，以免重新下载。";
                case Area.Downloads:return "请逐个核对，保留还需要的下载文件。";
                case Area.Videos:return "可能是唯一的录像或原片，请先备份。";
                case Area.Desktop:return "请确认安装包、压缩包或视频不再需要。";
                case Area.Bin:return "可单独还原。永久删除后无法从回收站找回。";
                case Area.Drivers:return "修复或回退驱动时可能需要这些文件。";
                case Area.Locations:return "请在应用内管理，避免丢失记录或进度。";
                case Area.SteamWeb:return "网页资源会重新加载，保留游戏和存档。";
                case Area.OldLogs:return "只清旧日志，排查安装故障时建议保留。";
                case Area.ShaderFiles:return "游戏可能重新下载或编译，首次加载会变慢。";
                case Area.Packages:return "请确认不再需要重装，并检查是否有备份。";
                case Area.MediaFolders:return "请在剪辑软件里清理，避免影响在用项目。";
                case Area.GameFolders:return "请用游戏客户端管理，避免损坏游戏文件。";
                case Area.Extra:return "可能有原始素材或安装包，请先核对备份。";
                default:return "请先查看明细，确认文件用途。";
            }
        }
        static Border AdviceBadge(Section s){
            string fg="#8D490B",bg="#FFF0D8";
            switch(s.Mode){
                case ActionType.Basic:fg="#056653";bg="#DCF5EB";break;
                case ActionType.Bin:fg="#A42D26";bg="#FDE8E4";break;
                case ActionType.Inspect:fg="#425E78";bg="#E8EFF6";break;
            }
            var tag=Label(AdviceTitle(s),12,fg,true);
            AutomationProperties.SetAutomationId(tag,"AdviceLabel");
            return new Border{Background=Ink(bg),CornerRadius=new CornerRadius(5),Padding=new Thickness(6,2,6,2),
                VerticalAlignment=VerticalAlignment.Center,Child=tag};
        }
        static string StatusNote(Section s){
            if(s.Partial)return "部分内容未能读取";
            if(s.Mode==ActionType.Bin)return s.Count==0?"回收站为空":"";
            if(s.Locations.Count==0)return "未找到对应目录";
            if(s.Busy>0)return (s.Id==Area.SteamWeb||s.Id==Area.ShaderFiles)?"已跳过占用项，请退出 Steam 后重扫":"已跳过占用项";
            if(s.Mode==ActionType.Recycle)return s.Info+(s.Kept>0?"  ·  近期 "+Format.Size(s.Kept):"");
            if(s.Mode==ActionType.Basic&&s.Kept>0)return "已保留 "+Format.Size(s.Kept);
            if(s.Mode==ActionType.Review)return "至少 "+s.Days+" 天未使用";
            if(s.Id==Area.Nvidia)return "NVIDIA / AMD";
            if(s.Id==Area.DirectX)return "DirectX";
            return "";
        }
        static FrameworkElement RowText(Section s,string status){
            var words=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,7,0)};
            var heading=new DockPanel();
            heading.Children.Add(Label(s.Title,15,"#183045",true));
            var note=Label(status.Length==0?"":"·  "+status,12,"#62788A");
            note.Margin=new Thickness(9,1,0,0);
            heading.Children.Add(note);
            var line=new DockPanel{Margin=new Thickness(0,4,0,0)};
            line.Children.Add(AdviceBadge(s));
            var reason=Label(AdviceReason(s.Id),13,"#506678");
            reason.Margin=new Thickness(8,0,0,0);
            AutomationProperties.SetAutomationId(reason,"AdviceReason");
            line.Children.Add(reason);
            words.Children.Add(heading);words.Children.Add(line);
            return words;
        }
        void Populate(){
            if(result==null)return;
            var panel=E<StackPanel>("Rows");panel.Children.Clear();
            var list=showReview ? result.Review.OrderByDescending(s=>s.Id==Area.Extra).ThenByDescending(s=>s.Count>0)
                .ThenByDescending(s=>disk.IsData&&s.Mode==ActionType.Inspect&&s.Locations.Count>0)
                .ThenBy(s=>s.Mode==ActionType.Inspect).ThenByDescending(s=>s.Bytes).ToList() : result.Basic.ToList();
            for(int i=0;i<list.Count;i++){
                var s=list[i];
                string status=StatusNote(s);
                string advice=AdviceTitle(s)+"。"+AdviceReason(s.Id);
                string description=status.Length==0?s.Info:status.StartsWith(s.Info,StringComparison.Ordinal)?status:s.Info+"  ·  "+status;
                var row=new Grid{Height=showReview?67:70,Margin=new Thickness(3,0,3,0)};
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(showReview?3:41)});
                row.ColumnDefinitions.Add(new ColumnDefinition());
                if(!showReview){
                    var cb=new CheckBox{Tag=s.Id,Style=Style("Select"),IsEnabled=s.Count>0,IsChecked=s.Count>0&&selected[s.Id],VerticalAlignment=VerticalAlignment.Center};
                    AutomationProperties.SetName(cb,s.Title);
                    AutomationProperties.SetHelpText(cb,advice);
                    var bound=result;
                    cb.Click+=(sender,e)=>{
                        if(busy||showReview||result!=bound||!cb.IsEnabled||!cb.IsVisible)return;
                        intentVersion++;selected[s.Id]=cb.IsChecked==true;Footer();
                    };
                    row.Children.Add(cb);
                }
                var inside=new Grid{Margin=new Thickness(0,0,8,0)};
                foreach(int width in new[]{52,0,-1,25})
                    inside.ColumnDefinitions.Add(new ColumnDefinition{Width=width>0?new GridLength(width):width<0?GridLength.Auto:new GridLength(1,GridUnitType.Star)});
                var icon=Glyph(s.Id);icon.HorizontalAlignment=HorizontalAlignment.Left;inside.Children.Add(icon);
                var words=RowText(s,status);Grid.SetColumn(words,1);inside.Children.Add(words);
                var numbers=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};
                bool folders=s.Mode==ActionType.Inspect&&s.Count==0&&s.Locations.Count>0;
                var amount=Label(s.Count>0?Format.Size(s.Bytes):folders?s.Locations.Count+" 个位置":"—",16,s.Count>0?"#162F44":"#718897",true);
                if(!folders)amount.FontFamily=new FontFamily("Segoe UI");else amount.FontSize=13;
                amount.HorizontalAlignment=HorizontalAlignment.Right;numbers.Children.Add(amount);
                if(s.Count>0){
                    var count=Label(Format.Count(s.Count)+(s.Id==Area.Bin?" 项":" 个文件"),12,"#607787");
                    count.HorizontalAlignment=HorizontalAlignment.Right;count.Margin=new Thickness(0,2,0,0);numbers.Children.Add(count);
                }
                Grid.SetColumn(numbers,2);inside.Children.Add(numbers);
                var arrow=new Path{Data=Geometry.Parse("M1,1 L6,6 L1,11"),Stroke=Ink("#839BAA"),StrokeThickness=1.7,StrokeLineJoin=PenLineJoin.Round,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
                Grid.SetColumn(arrow,3);inside.Children.Add(arrow);
                var detail=new Button{Content=inside,Style=Style("RowButton"),ToolTip=description+"\n"+advice,Tag=s.Id};
                AutomationProperties.SetName(detail,s.Title+"，"+amount.Text+"，查看明细");
                AutomationProperties.SetHelpText(detail,advice+" "+description);
                detail.Click+=(o,e)=>{
                    Section visible;
                    if(result!=null&&result.Data.TryGetValue(s.Id,out visible)&&visible==s)Inspect(s);
                };
                Grid.SetColumn(detail,1);row.Children.Add(detail);
                if(i<list.Count-1){
                    var separator=new Border{Background=Ink("#E7EDF1"),Height=1,Margin=new Thickness(10,0,10,0),VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false};
                    Grid.SetColumnSpan(separator,2);row.Children.Add(separator);
                }
                panel.Children.Add(row);
            }
            E<ScrollViewer>("Scroll").ScrollToTop();Footer();Fit();
        }
    }
}

