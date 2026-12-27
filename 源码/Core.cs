using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ClearDrive {
    internal enum Area { Nvidia, DirectX, Web, Temp, Reports, Resolve, Installers, Downloads, Videos, Desktop, Bin, Drivers, Locations,
        SteamWeb, OldLogs, ShaderFiles, Packages, MediaFolders, GameFolders, Extra }
    internal enum ActionType { Basic, Review, Recycle, Bin, Inspect }
    internal static class Format {
        public static string Size(long b) {
            string[] suffix={"B","KB","MB","GB","TB","PB"};
            double v=Math.Max(b,0); int i=0;
            while(v>=1024 && i<suffix.Length-1){v/=1024;i++;}
            string pattern=i==0 ? "0" : (v<10?"0.##":"0.#");
            return v.ToString(pattern,CultureInfo.InvariantCulture)+" "+suffix[i];
        }
        public static string Count(long n) {return n.ToString("N0",CultureInfo.InvariantCulture);}
        public static string LocalDate(long ft) {
            try{return DateTime.FromFileTimeUtc(ft).ToLocalTime().ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
            catch{return "日期未知";}
        }
    }

    // Require a real local mount point. Neither a path nor an alias supplied by
    // the caller is allowed to stand in for an enumerated, ready volume.
    internal sealed class LocalVolume {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern bool GetVolumeNameForVolumeMountPointW(string root,StringBuilder name,uint length);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern bool GetVolumeInformationW(string root,IntPtr name,uint length,out uint serial,out uint component,out uint flags,StringBuilder fs,uint size);
        public readonly string Root,Key,FileSystem;
        public readonly long Free,Total;
        public bool SystemDrive {get{return SafePath.Same(Root,SystemRoot);}}
        public static string SystemRoot {get{return Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));}}
        LocalVolume(DriveInfo drive,string key,string fs){
            Root=drive.Name.ToUpperInvariant();Key=key;FileSystem=fs;
            Total=drive.TotalSize;Free=drive.AvailableFreeSpace;
        }
        public static LocalVolume Read(string root){
            if(String.IsNullOrEmpty(root)||root.Length!=3||root[1]!=':'||root[2]!='\\')return null;
            char c=Char.ToUpperInvariant(root[0]);if(c<'A'||c>'Z')return null;
            try{
                var drive=new DriveInfo(root);
                if(drive.DriveType!=DriveType.Fixed||!drive.IsReady||!SafePath.Same(drive.Name,root))return null;
                var name=new StringBuilder(100);var fs=new StringBuilder(48);
                uint serial,component,flags;
                if(!GetVolumeNameForVolumeMountPointW(root,name,(uint)name.Capacity)||
                   !name.ToString().StartsWith(@"\\?\Volume{",StringComparison.OrdinalIgnoreCase)||
                   !GetVolumeInformationW(root,IntPtr.Zero,0,out serial,out component,out flags,fs,(uint)fs.Capacity)||
                   (flags&0x00080000)!=0)return null;
                var v=new LocalVolume(drive,name.ToString()+serial.ToString("X8"),fs.ToString());
                return v.Total>0?v:null;
            }catch{return null;}
        }
        public static List<LocalVolume> List(){
            var entries=new List<LocalVolume>();
            var primary=Read(SystemRoot);if(primary!=null)entries.Add(primary);
            foreach(var d in DriveInfo.GetDrives().OrderBy(x=>x.Name)){
                if(SafePath.Same(d.Name,SystemRoot))continue;
                var v=Read(d.Name);
                if(v!=null&&!entries.Any(x=>SafePath.Same(x.Key,v.Key)))entries.Add(v);
            }
            return entries;
        }
        public bool Matches(LocalVolume other){
            return other!=null&&SafePath.Same(Root,other.Root)&&SafePath.Same(Key,other.Key);
        }
    }
    internal sealed class DiskLayout {
        public readonly string Drive, Profile, Local, Low, Roam, Common, Downloads, Videos, Desktop, Temp, Documents, SavedGames;
        public readonly bool Supported;
        public readonly LocalVolume Volume;
        public readonly string Root;
        public readonly bool IsData;
        public bool IsCurrent(){
#if TESTS
            if(TestDisconnected)return false;
#endif
            return Volume!=null&&Volume.Matches(LocalVolume.Read(Drive));
        }
        public bool Contains(string path){
            return SafePath.Inside(path,Root)&&SafePath.Same(Path.GetPathRoot(path),Drive);
        }
        public string Letter { get {
#if TESTS
            if(!String.IsNullOrEmpty(TestLetter))return TestLetter;
#endif
            return Drive.Substring(0,1).ToUpperInvariant();
        } }
        static string Folder(Environment.SpecialFolder which) {
            return Environment.GetFolderPath(which,Environment.SpecialFolderOption.DoNotVerify);
        }
        static string Here(string p,string parent) {
            if(String.IsNullOrWhiteSpace(p) || String.IsNullOrEmpty(parent) || !Path.IsPathRooted(p))return null;
            try {
                string s=Path.GetFullPath(p).TrimEnd('\\');
                return SafePath.Inside(s,parent) && SafePath.Ordinary(s) ? s : null;
            }catch{return null;}
        }
        static string Known(string id) {
            IntPtr p=IntPtr.Zero;
            try {
                Guid key=new Guid(id);
                return SHGetKnownFolderPath(ref key,0x4000,IntPtr.Zero,out p)==0?Marshal.PtrToStringUni(p):null;
            } catch {return null;} finally {if(p!=IntPtr.Zero) Marshal.FreeCoTaskMem(p);}
        }
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id,uint flags,IntPtr token,out IntPtr path);
        public DiskLayout():this(LocalVolume.Read(LocalVolume.SystemRoot)){}
        internal DiskLayout(LocalVolume choice) {
            if(choice==null||!choice.Matches(LocalVolume.Read(choice.Root)))throw new IOException("磁盘已断开或发生变化。");
            Volume=choice;Root=Drive=choice.Root;IsData=!choice.SystemDrive;
            if(IsData){
                var primary=LocalVolume.Read(LocalVolume.SystemRoot);
                if(primary==null||SafePath.Same(primary.Key,choice.Key))throw new IOException("无法确认磁盘。");
                Downloads=Redirected(Known("374DE290-123F-4565-9164-39C4925E467B"));
                Desktop=Redirected(Folder(Environment.SpecialFolder.DesktopDirectory));
                Videos=Redirected(Folder(Environment.SpecialFolder.MyVideos));
                Supported=true;return;
            }
            Profile=Here(Folder(Environment.SpecialFolder.UserProfile),Drive);
            Common=Here(Folder(Environment.SpecialFolder.CommonApplicationData),Drive);
            if(Profile==null) return;
            string app=Path.Combine(Profile,"AppData");
            Local=Here(Folder(Environment.SpecialFolder.LocalApplicationData),app);
            Low=Here(Known("A520A1A4-1780-4FF6-BD18-167343C5AF16"),app);
            Roam=Here(Folder(Environment.SpecialFolder.ApplicationData),app);
            Downloads=Personal(Known("374DE290-123F-4565-9164-39C4925E467B"),app);
            Desktop=Personal(Folder(Environment.SpecialFolder.DesktopDirectory),app);
            Videos=Personal(Folder(Environment.SpecialFolder.MyVideos),app);
            Documents=Personal(Folder(Environment.SpecialFolder.MyDocuments),app);
            SavedGames=Personal(Path.Combine(Profile,"Saved Games"),app);
            if(Local!=null){
                string t=Here(Path.GetTempPath(),Local);
                if(SafePath.Same(t,Path.Combine(Local,"Temp")))Temp=t;
            }
            Supported=Local!=null;
        }
        string Redirected(string path){
            string p=Here(path,Root);
            if(p==null||!Contains(p))return null;
            if(Regex.IsMatch(p.Substring(3),@"(^|\\)(Windows|Users|AppData|ProgramData|Program Files( \(x86\))?|OneDrive[^\\]*|WPSDrive|WPS Cloud Files|Dropbox|iCloudDrive|Google Drive|BaiduSyncdisk|System Volume Information|\$[^\\]*)(\\|$)",RegexOptions.IgnoreCase))return null;
            return p;
        }
        string Personal(string p,string app) {
            string loc=Here(p,Profile);
            if(loc==null || SafePath.Inside(loc,app) || SafePath.Same(loc,app))return null;
            string suffix=loc.Substring(Profile.Length);
            if(Regex.IsMatch(suffix,@"\\(OneDrive[^\\]*|WPSDrive|WPS Cloud Files|Dropbox|iCloudDrive|Google Drive)(\\|$)",RegexOptions.IgnoreCase))return null;
            return loc;
        }
#if TESTS
        internal string TestLetter {get;set;}
        internal bool TestDisconnected {get;set;}
        public DiskLayout(string path):this(path,false){}
        internal DiskLayout(string path,bool asData){
            Drive=Path.GetPathRoot(path);Root=Path.GetFullPath(path).TrimEnd('\\');Volume=LocalVolume.Read(Drive);
            IsData=asData;
            if(asData){Supported=true;return;}
            Profile=Path.Combine(path,"Profile");
            Local=Path.Combine(Profile,@"AppData\Local"); Low=Path.Combine(Profile,@"AppData\LocalLow");
            Roam=Path.Combine(Profile,@"AppData\Roaming"); Temp=Path.Combine(Local,"Temp");
            Desktop=Path.Combine(Profile,"Desktop");Downloads=Path.Combine(Profile,"Downloads");
            Videos=Path.Combine(Profile,"Videos");Common=Path.Combine(path,"ProgramData");Supported=true;
        }
#endif
    }

    internal static class SafePath {
        public const FileAttributes Avoid=FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System|
            FileAttributes.Encrypted|FileAttributes.ReadOnly|FileAttributes.Hidden|FileAttributes.Device|
            (FileAttributes)0x00440000; // RecallOnOpen / RecallOnDataAccess
        public static bool Same(string a,string b) {return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        public static bool Inside(string file,string parent) {
            return !String.IsNullOrEmpty(file) && !String.IsNullOrEmpty(parent)
                && file.StartsWith(parent.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
        }
        public static bool Ordinary(string path) {
            if(String.IsNullOrWhiteSpace(path)||path.Length>=255||!Path.IsPathRooted(path))return false;
            try {
                if(!Same(path,Path.GetFullPath(path))||path.StartsWith(@"\\")||path.IndexOf(':',2)>=0)return false;
                DirectoryInfo dir=new DirectoryInfo(path);
                while(dir!=null) {
                    if(!dir.Exists || (dir.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Encrypted|(FileAttributes)0x00440000))!=0)return false;
                    dir=dir.Parent;
                }
                return true;
            }catch{return false;}
        }
        public static bool FileOK(FileInfo f) {
            return f.Exists && f.FullName.Length<259 && f.Name.IndexOf(':')<0 &&
                !f.Name.EndsWith(".") && !f.Name.EndsWith(" ") &&
                (f.Attributes & (Avoid|FileAttributes.Directory))==0;
        }
    }
    internal sealed class Snapshot {
        public readonly string PathName;
        public readonly long Size, Created, Written, Accessed;
        public long Last {get{return Math.Max(Math.Max(Created,Written),Accessed);}}
        public ulong Identity;
        public uint Volume;
        public Snapshot(FileInfo f) {
            PathName=f.FullName; Size=f.Length; Created=f.CreationTimeUtc.ToFileTimeUtc();
            Written=f.LastWriteTimeUtc.ToFileTimeUtc();Accessed=f.LastAccessTimeUtc.ToFileTimeUtc();
        }
        public bool SameVersion(Snapshot s) {
            return s!=null && SafePath.Same(PathName,s.PathName) && Size==s.Size && Created==s.Created &&
                Written==s.Written && Volume==s.Volume && Identity==s.Identity && Identity!=0;
        }
    }
    internal sealed class Batch {
        public readonly Area Area;
        public readonly List<Snapshot> Files;
        public readonly string Root, Origin, Key;
        public readonly string[] Processes;
        public readonly long Bytes, Last;
        public Batch(Area area,string root,string origin,IEnumerable<Snapshot> items,string[] processes) {
            Area=area; Root=root; Origin=origin; Processes=processes;
            Files=items.OrderBy(x=>x.PathName,StringComparer.OrdinalIgnoreCase).ToList();
            Key=Files[0].PathName;Bytes=Files.Sum(x=>x.Size); Last=Files.Max(x=>x.Last);
        }
        public bool Unchanged(Batch current) {
            return current!=null && Area==current.Area && SafePath.Same(Root,current.Root)
                && Files.Count==current.Files.Count && Files.Zip(current.Files,(a,b)=>a.SameVersion(b)).All(x=>x);
        }
    }
    internal sealed class Section {
        public readonly Area Id;
        public readonly ActionType Mode;
        public readonly string Title, Info, Help;
        public readonly int Days;
        public readonly List<Batch> Items=new List<Batch>();
        public readonly List<string> Locations=new List<string>();
        public readonly Dictionary<string,long> LocationBytes=new Dictionary<string,long>();
        public long Count, Bytes, Kept, Busy;
        public bool Partial;
        public Section(Area id,ActionType mode,string title,string info,string help,int days){
            Id=id;Mode=mode;Title=title;Info=info;Help=help;Days=days;
        }
        public void Add(Batch b){Items.Add(b);Bytes+=b.Bytes;Count+=b.Files.Count;}
        public void Location(string dir) {
            if(!String.IsNullOrEmpty(dir) && !Locations.Contains(dir)) Locations.Add(dir);
        }
    }
    internal sealed class ScanResult {
        public readonly Dictionary<Area,Section> Data=new Dictionary<Area,Section>();
        public readonly DiskLayout Disk;
        public readonly int Days;
        public readonly bool IncludeRecent;
        public readonly string ExtraFolder;
        public long Free, Total;
        public IEnumerable<Section> Basic {get{return Data.Values.Where(x=>x.Mode==ActionType.Basic).OrderBy(x=>x.Id);}}
        public IEnumerable<Section> Review {get{return Data.Values.Where(x=>x.Mode!=ActionType.Basic).OrderBy(x=>x.Id);}}
        public ScanResult(DiskLayout layout,int days,bool includeRecent=false,string extraFolder=null) {
            Disk=layout;Days=days;IncludeRecent=includeRecent;
            if(layout.IsData){
                if(Scanner.AllowsFolder(layout,extraFolder)){
                    ExtraFolder=extraFolder;
                    Add(Area.Extra,ActionType.Recycle,"自选目录大文件",includeRecent?"至少 100 MB，包含近期文件":"至少 100 MB 且 30 天未使用","检查所选文件夹及下两层的常见视频、安装包、压缩包和磁盘映像，至少 100 MB。其他类别不重复列出同一文件。请先核对用途和备份。",includeRecent?0:30);
                }
                Add(Area.Temp,ActionType.Basic,"安装临时文件","指定临时目录中的旧安装日志与组件","仅匹配本盘 Temp、Tmp、SquirrelTemp 顶层已知的临时组件及安装日志。不会清空文件夹，也不会按扩展名全盘删除。",days);
                Add(Area.SteamWeb,ActionType.Basic,"Steam 网络缓存","Steam 的本地网页资源","仅检查常见 Steam 安装位置中 appcache 下的 httpcache，保留游戏、存档、下载内容和账号数据。运行 Steam 时会跳过。",days);
                Add(Area.OldLogs,ActionType.Basic,"应用旧日志","已轮换的 Steam 日志和旧安装日志","只处理已轮换的 Steam 日志和 SquirrelTemp 目录中已知的安装日志。保留当前使用的 Steam 日志。",days);
                Add(Area.ShaderFiles,ActionType.Recycle,"游戏着色器缓存","至少 30 天未使用","只列出常见 Steam 库中符合命名规则的旧着色器缓存。游戏下次运行可能重新下载或编译。请先退出游戏和 Steam。",30);
                Add(Area.Reports,ActionType.Recycle,"程序崩溃报告","至少 "+Math.Max(14,days)+" 天未使用","只检查本盘 CrashDumps、Temp 和 Steam 的崩溃报告。排查游戏或应用故障时请保留。",Math.Max(14,days));
                Add(Area.Packages,ActionType.Recycle,"安装包与压缩包","至少 30 天未使用","仅检查盘符根目录和常见安装包目录顶层的安装程序、压缩包和磁盘映像，以及 SquirrelTemp 的已知更新包。请确认无需重装、恢复或备份。",30);
                Add(Area.Downloads,ActionType.Recycle,"下载文件",includeRecent?"至少 50 MB，包含近期文件":"至少 50 MB 且 30 天未使用","只检查本盘常见下载目录和迁到本盘的下载目录顶层。请保留仍在下载的文件。",includeRecent?0:30);
                Add(Area.Videos,ActionType.Recycle,"视频与录屏",includeRecent?"至少 100 MB，包含近期视频":"至少 100 MB 且 7 天未使用","检查本盘常见视频、录屏目录及下两层的常见视频文件。可能是唯一的原始素材，请先确认有备份。",includeRecent?0:7);
                if(layout.Desktop!=null)Add(Area.Desktop,ActionType.Recycle,"桌面大文件",includeRecent?"至少 100 MB，包含近期文件":"至少 100 MB 且 30 天未使用","只检查迁到本盘的桌面顶层大安装包、压缩包、磁盘映像和视频。",includeRecent?0:30);
                AddBin(layout);
                Add(Area.MediaFolders,ActionType.Inspect,"剪辑与渲染缓存","仅定位常见的剪辑缓存目录","可打开本盘已识别的剪辑和预渲染目录。请在剪辑软件中确认项目和素材后管理缓存。",0);
                Add(Area.GameFolders,ActionType.Inspect,"游戏安装目录","仅定位常见的游戏库","只定位本盘常见的游戏安装目录。请使用对应的游戏客户端移动、管理或卸载游戏。",0);
                return;
            }
            Add(Area.Nvidia,ActionType.Basic,"显卡着色器缓存","NVIDIA 和 AMD 驱动生成的缓存","仅处理指定 NVIDIA 和 AMD 目录中格式匹配的着色器缓存。部分游戏下次运行时需要重新编译，首次加载可能较慢。",days);
            Add(Area.DirectX,ActionType.Basic,"Windows 图形缓存","DirectX 着色器和配套缓存文件","按组检查缓存数据库及其附属文件。同组中有一个文件正在使用或日期较新，就保留整组。",days);
            Add(Area.Web,ActionType.Basic,"应用网页缓存","已退出应用的网页和脚本缓存","只处理指定应用的网页缓存和代码缓存。浏览历史、登录信息、网站存储、离线内容目录和聊天数据均不在范围内。",days);
            Add(Area.Temp,ActionType.Basic,"临时文件","旧安装日志和已知的临时组件","只匹配当前账户临时目录中明确的安装日志与临时组件。不清空整个临时目录，不处理文档、图片或自动保存文件。",days);
            Add(Area.Reports,ActionType.Review,"程序崩溃报告","排查程序故障时可能需要","这些是程序崩溃时留下的诊断文件。删除后无法用它们分析当时的问题。",Math.Max(days,14));
            Add(Area.Resolve,ActionType.Review,"达芬奇加速缓存","清理后可能需要重新优化","只列出 DaVinci Resolve 的 DVIP 加速缓存。不会处理项目、剪辑素材、代理媒体或备份。",90);
            Add(Area.Installers,ActionType.Review,"应用更新安装包","再次安装或更新时可能需要重新下载","只列出已知应用更新目录中的独立安装程序。若有更新尚未完成，请先保留。",30);
            Add(Area.Downloads,ActionType.Recycle,"下载文件",includeRecent?"至少 50 MB，包含近期文件":"至少 50 MB 且 30 天未使用","只检查当前账户「下载」文件夹顶层的大文件。",includeRecent?0:30);
            Add(Area.Videos,ActionType.Recycle,"视频与录屏",includeRecent?"至少 100 MB，包含近期视频":"至少 100 MB 且 7 天未使用","仅检查「视频」目录及下两层的常见视频文件。它们可能是原始素材或珍贵录像，请先确认有备份。",includeRecent?0:7);
            Add(Area.Desktop,ActionType.Recycle,"桌面大文件",includeRecent?"至少 100 MB，包含近期文件":"至少 100 MB 且 30 天未使用","只检查桌面顶层的安装包、压缩包、磁盘映像和视频。不会选中快捷方式或文件夹。",includeRecent?0:30);
            AddBin(layout);
            Add(Area.Drivers,ActionType.Inspect,"显卡驱动安装目录","可能用于修复、升级或回退，仅供查看","列出指定的驱动下载和解压目录。请通过厂商工具管理，不要手动删除正在使用的驱动。这里只能打开目录。",0);
            Add(Area.Locations,ActionType.Inspect,"聊天文件与游戏存档","只定位常用目录，不读取文件内容","只核对微信、QQ 和游戏存档的常见目录是否存在。请在相应应用内管理聊天记录和存档。自定义、云端及其他盘的目录不在范围内。",0);
        }
        void AddBin(DiskLayout layout){
            Add(Area.Bin,ActionType.Bin,"回收站","可还原或永久删除所选项目",
                "仅显示 "+layout.Letter+" 盘回收站。勾选要还原或永久删除的项目，未勾选的会保留。\n还原时跳过同名冲突。永久删除后无法通过回收站恢复。",0);
        }
        void Add(Area id,ActionType mode,string title,string info,string help,int days){
            Data[id]=new Section(id,mode,title,info,help,days);
        }
        public void RefreshSpace() {
            if(!Disk.IsCurrent())throw new IOException("磁盘已断开或发生变化。");
            var d=new DriveInfo(Disk.Drive); Total=d.TotalSize;Free=d.AvailableFreeSpace;
        }
    }
}

