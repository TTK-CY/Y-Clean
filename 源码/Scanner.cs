using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

namespace ClearDrive {
    internal sealed partial class Scanner {
        static readonly Regex NvName=Rx(@"^[a-f\d]{16}\.nvph$");
        static readonly Regex Sub16=Rx(@"^[a-f\d]{16}$");
        static readonly Regex Sub32=Rx(@"^[a-f\d]{32}$");
        static readonly Regex GlName=Rx(@"^[a-f\d]{16}\.(bin|toc)$");
        static readonly Regex AmdDx=Rx(@"^(?:[a-f\d]{1,16}\.){4}[0-9]{1,4}\.parc$");
        static readonly Regex DxName=Rx(@"^[a-f\d]{8}-[a-f\d]{4}-[a-f\d]{4}-[a-f\d]{4}-[a-f\d]{12}(_VEN_[a-f\d]+&DEV_[a-f\d]+&SUBSYS_[a-f\d]+&REV_[a-f\d]+)?\.dxcache(-wal|-shm)?$");
        static readonly Regex TempName=Rx(@"^([a-f\d]{8}-[a-f\d]{4}-[a-f\d]{4}-[a-f\d]{4}-[a-f\d]{12}\.tmp\.(js|node)|dd_vcredist_(amd64|arm64|x86|x64)_\d{8,20}(\w*)\.log|Microsoft Visual C\+\+ \d{4}\s+x(64|86) Redistributable Setup_\d{8}_\d{6,12}[^\\]*\.(html|txt|log)|wct[a-f\d]{4}\.tmp|MSI[a-f\d]{4,8}\.log|nemu-downloader-aria\.log)$");
        static readonly Regex DumpName=Rx(@"^.+\.exe\.\d+\.dmp$");
        static readonly Regex DvName=Rx(@"^[a-f\d]{16}\.cache$");
        static readonly Regex WebName=Rx(@"^(index|the-real-index|data_[0-3]|f_[a-f\d]{6}|[a-f\d]{16}_[01s])$");
        static readonly Regex Video=Rx(@"\.(mp4|m4v|mkv|mov|avi|flv|wmv|webm|ts|mts|m2ts)$");
        static readonly Regex Package=Rx(@"\.(msi|exe|zip|rar|7z|tar|gz|iso|cab|msix|msixbundle)$");
        static readonly Regex Incomplete=Rx(@"\.(partial|crdownload|part|download|tmp|aria2|td|temp|lnk|url|ini|sys|dll|db|bak|dmp|sav|vhdx?|ost|pst)$");
        // Some downloaders pre-allocate a file under its final name and keep the
        // transfer state in a separate sibling. Neither item belongs in the list.
        static readonly string[] TransferMarkers={
            ".aria2",".crdownload",".part",".partial",".download",".downloading",".xltd",
            ".td",".td.cfg",".!qB",".!ut",".bc!",".opdownload",".filepart",".part.met",
            ".baiduyun.downloading",".idm",".tmp",".temp",".fdmdownload",".qdownload"
        };
        internal static bool PendingDownload(string path,ISet<string> siblings=null) {
            foreach(var ext in TransferMarkers) {
                if(path.EndsWith(ext,StringComparison.OrdinalIgnoreCase))return true;
                if(siblings!=null ? siblings.Contains(Path.GetFileName(path)+ext) : File.Exists(path+ext))return true;
            }
            return false;
        }
        static Regex Rx(string p){return new Regex(p,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(120));}
        readonly DiskLayout disk;
        readonly int days;
        readonly ScanResult result;
        readonly DateTime now;
        readonly CancellationToken cancel;
        readonly HashSet<string> known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> processes;
        readonly HashSet<Area> scope;
        public Scanner(DiskLayout layout,int retention,CancellationToken token,IEnumerable<Area> limited=null,bool includeRecent=false,string extraFolder=null) {
            disk=layout;days=(retention==14||retention==30)?retention:7;
            cancel=token;now=DateTime.UtcNow;result=new ScanResult(layout,days,includeRecent,extraFolder);
            processes=ProcessNames();
            scope=limited==null ? new HashSet<Area>((Area[])Enum.GetValues(typeof(Area))) : new HashSet<Area>(limited);
        }
        static HashSet<string> ProcessNames() {
#if TESTS
            // Simulated profiles have their own application state. Real builds
            // always enumerate running processes and still recheck before removal.
            if(!String.IsNullOrEmpty(testBase))return new HashSet<string>(FixtureApps,StringComparer.OrdinalIgnoreCase);
#endif
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try{
                foreach(Process p in Process.GetProcesses()) using(p){try{names.Add(p.ProcessName);}catch{}}
                return names;
            }catch{return null;}
        }
        public static bool InUse(string[] names){
            var alive=ProcessNames();return alive==null || names.Any(n=>alive.Contains(n));
        }
        bool Busy(Section s,string[] apps) {
            if(apps==null)return false;
            if(processes!=null && !apps.Any(n=>processes.Contains(n)))return false;
            s.Busy++;return true;
        }
        static string Under(string dir,string suffix) {
            if(String.IsNullOrEmpty(dir) || Path.IsPathRooted(suffix))return null;
            string p=Path.GetFullPath(Path.Combine(dir,suffix));
            return SafePath.Inside(p,dir)?p:null;
        }
        bool Ready(Section s,string dir) {
            if(!SafePath.Ordinary(dir)||(!SafePath.Same(disk.Root,dir)&&!disk.Contains(dir)))return false;
            s.Location(dir);return true;
        }
        FileInfo[] Files(Section s,string dir) {
            cancel.ThrowIfCancellationRequested();
            if(SafePath.Ordinary(dir))try{return new DirectoryInfo(dir).GetFiles();}catch{s.Partial=true;}
            return new FileInfo[0];
        }
        DirectoryInfo[] Dirs(Section s,string dir) {
            cancel.ThrowIfCancellationRequested();
            if(SafePath.Ordinary(dir))try{return new DirectoryInfo(dir).GetDirectories();}catch{s.Partial=true;}
            return new DirectoryInfo[0];
        }
        void Consider(Section s,string root,string origin,IEnumerable<FileInfo> fs,string[] apps=null) {
            cancel.ThrowIfCancellationRequested();
            long cutoff=now.AddDays(-s.Days).ToFileTimeUtc();
            var chosen=new List<Snapshot>();
            try {
                foreach(var f in fs){
                    if(!SafePath.FileOK(f) || !SafePath.Inside(f.FullName,root) || !disk.Contains(f.FullName) || known.Contains(f.FullName))return;
                    chosen.Add(new Snapshot(f));
                }
                if(chosen.Count==0)return;
                if(chosen.Any(x=>x.Last>=cutoff)){s.Kept+=chosen.Sum(x=>x.Size);return;}
                if(chosen.Count>16000){s.Partial=true;return;}
                foreach(var v in chosen) {
                    cancel.ThrowIfCancellationRequested();
                    if(!Guard.Check(v,cutoff,true)){s.Busy++;return;}
                }
                foreach(var v in chosen) known.Add(v.PathName);
                s.Add(new Batch(s.Id,root,origin,chosen,apps));
            }catch(OperationCanceledException){throw;}catch{s.Partial=true;}
        }
        void Singles(Area id,string root,string origin,Regex name,string[] apps=null) {
            var s=result.Data[id];
            if(!Ready(s,root)||Busy(s,apps))return;
            foreach(var file in Files(s,root))if(name.IsMatch(file.Name))Consider(s,root,origin,new[]{file},apps);
        }
        void Nvidia(){
            Singles(Area.Nvidia,Under(disk.Local,@"NVIDIA\DXCache"),"NVIDIA DXCache",NvName);
            Singles(Area.Nvidia,Under(disk.Low,@"NVIDIA\DXCache"),"NVIDIA DXCache",NvName);
            var s=result.Data[Area.Nvidia];
            foreach(var src in new[]{disk.Local,disk.Low})
                GpuPairs(s,Under(src,@"NVIDIA\DXCache"),"NVIDIA DirectX");
            foreach(var suffix in new[]{@"AMD\DxCache",@"AMD\DxcCache"}){
                string folder=Under(disk.Local,suffix);
                if(!Ready(s,folder))continue;
                foreach(var group in Files(s,folder).Where(x=>AmdDx.IsMatch(x.Name)).GroupBy(
                    x=>Regex.Replace(x.Name,@"\.[0-9]{1,4}\.parc$","",RegexOptions.IgnoreCase),StringComparer.OrdinalIgnoreCase)){
                    if(group.Any(x=>SafePath.Same(x.Name,group.Key+".0.parc")))Consider(s,folder,"AMD DirectX",group);
                }
            }
            Singles(Area.Nvidia,Under(disk.Local,@"AMD\VkCache"),"AMD Vulkan",Rx(@"^[a-f\d]{32}\.parc$"));
            string root=Under(disk.Local,@"NVIDIA\GLCache");
            if(!Ready(s,root))return;
            foreach(var a in Dirs(s,root).Where(d=>Sub32.IsMatch(d.Name)))
                foreach(var d in Dirs(s,a.FullName).Where(x=>Sub16.IsMatch(x.Name))) GpuPairs(s,d.FullName,"NVIDIA OpenGL");
        }
        void GpuPairs(Section s,string folder,string origin) {
            if(!SafePath.Ordinary(folder))return;
            foreach(var pair in Files(s,folder).Where(x=>GlName.IsMatch(x.Name))
                .GroupBy(x=>Path.GetFileNameWithoutExtension(x.Name),StringComparer.OrdinalIgnoreCase)){
                if(pair.Count()==2 && pair.Any(x=>SafePath.Same(x.Extension,".toc"))&&pair.Any(x=>SafePath.Same(x.Extension,".bin")))
                    Consider(s,folder,origin,pair);
            }
        }
        void DirectX(){
            var s=result.Data[Area.DirectX];string root=Under(disk.Local,"D3DSCache");
            if(!Ready(s,root))return;
            foreach(var d in Dirs(s,root).Where(x=>Sub16.IsMatch(x.Name))) {
                var all=Files(s,d.FullName);
                foreach(var group in all.Where(x=>DxName.IsMatch(x.Name))
                    .GroupBy(x=>Regex.Replace(x.Name,"-(wal|shm)$","",RegexOptions.IgnoreCase),StringComparer.OrdinalIgnoreCase)){
                    if(group.Any(x=>SafePath.Same(x.Name,group.Key)) &&
                       !all.Any(x=>SafePath.Same(x.Name,group.Key+"-journal")))
                        Consider(s,d.FullName,"Windows D3DSCache",group);
                }
            }
        }
        void WebRoot(string root,string title,string[] apps) {
            var s=result.Data[Area.Web];
            if(!SafePath.Ordinary(root))return;
            foreach(string suffix in new[]{@"Cache\Cache_Data","Code Cache"}){
                string path=Under(root,suffix); if(!Ready(s,path))continue;
                if(Busy(s,apps))continue;
                var set=new List<FileInfo>();
                bool valid=true;
                var folders=new List<string>{path};
                if(suffix=="Code Cache"){
                    foreach(string rel in new[]{@"js",@"wasm",@"js\index-dir",@"wasm\index-dir"})
                        folders.Add(Under(path,rel));
                }else folders.Add(Under(path,"index-dir"));
                foreach(string folder in folders){
                    if(!Directory.Exists(folder))continue;
                    if(!SafePath.Ordinary(folder)){valid=false;break;}
                    foreach(var node in new DirectoryInfo(folder).EnumerateFileSystemInfos()){
                        cancel.ThrowIfCancellationRequested();
                        if(node is DirectoryInfo) {
                            if(!folders.Contains(node.FullName,StringComparer.OrdinalIgnoreCase) || (node.Attributes&FileAttributes.ReparsePoint)!=0){valid=false;break;}
                        } else if(node is FileInfo && WebName.IsMatch(node.Name) &&
                                  (!SafePath.Same(Path.GetFileName(folder),"index-dir") || SafePath.Same(node.Name,"the-real-index")))set.Add((FileInfo)node);
                        else{valid=false;break;}
                    }
                    if(!valid)break;
                }
                if(valid)Consider(s,path,title+(suffix=="Code Cache"?" · 脚本":" · 网页"),set,apps);
            }
        }
        void Web() {
            WebRoot(Under(disk.Local,@"Google\Chrome\User Data\Default"),"Chrome",new[]{"chrome","chrome_proxy"});
            WebRoot(Under(disk.Local,@"Microsoft\Edge\User Data\Default"),"Edge",new[]{"msedge"});
            WebRoot(Under(disk.Local,@"Quark\User Data\Default"),"夸克",new[]{"quark","quarkpc","browser"});
            WebRoot(Under(disk.Local,@"UC\User Data\Default"),"UC",new[]{"ucbrowser","browser","uc"});
            WebRoot(Under(disk.Roam,@"obs-studio\plugin_config\obs-browser"),"OBS",new[]{"obs64","obs32","obs-browser-page"});
            WebRoot(Under(disk.Roam,"KOOK"),"KOOK",new[]{"KOOK","KaiHeiLa"});
            WebRoot(Under(disk.Local,@"Steam\htmlcache\Default"),"Steam",new[]{"steam","steamwebhelper"});
            WebRoot(Under(disk.Local,@"Packages\Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe\LocalState\EBWebView\Default"),"Microsoft 365",new[]{"OfficeHub","Microsoft365","M365Copilot","Microsoft.MicrosoftOfficeHub"});
            foreach(var dir in Dirs(result.Data[Area.Web],Under(disk.Local,@"Battle.net\BrowserCaches")).Where(d=>Regex.IsMatch(d.Name,@"^\d{5,15}$")))
                WebRoot(dir.FullName,"战网",new[]{"Battle.net","Agent"});
            foreach(var dir in Dirs(result.Data[Area.Web],Under(disk.Local,@"bililive\User Data")).Where(d=>Regex.IsMatch(d.Name,@"^Browser Cache \d{1,8}$")))
                WebRoot(dir.FullName,"哔哩哔哩直播",new[]{"bililive","blive","livehime","bilibili"});
            foreach(var dir in Dirs(result.Data[Area.Web],Under(disk.Local,@"TFT\Saved")).Where(d=>Regex.IsMatch(d.Name,@"^webcache_\d{2,8}$")))
                WebRoot(Under(dir.FullName,"Default"),"TFT",new[]{"TFT","LeagueClient","LeagueClientUx","RiotClientServices","WeGame"});
        }

        void Installers(){
            var sources=new Dictionary<string,string>{
                {"@deepseek-aidsh-desktop-updater","DeepSeek"},{"@genieworkbuddy-desktop-updater","WorkBuddy"},
                {"mchosehub-updater","MCHOSE Hub"},{"miebo-updater","Miebo"},{"antigravity-updater","Antigravity"},
                {"discord-updater","Discord"},{"code-updater","Code"}
            };
            foreach(var source in sources){
                Singles(Area.Installers,Under(disk.Local,source.Key),source.Value,Rx(@"^installer\.exe$"),new[]{
                    "Update","installer","WorkBuddy","DeepSeek","dsh","Antigravity","mchosehub","miebo","Discord","Code"});
            }
        }
        void Personal(Area id,string root,int depth) {
            Section s=result.Data[id];
            if(!Ready(s,root))return;
            int limit=20000;
            PersonalFiles(s,root,depth,ref limit);
        }
        void PersonalFiles(Section s,string dir,int depth,ref int budget) {
            if(!SafePath.Ordinary(dir)){return;}
            var entries=Files(s,dir);
            var siblings=new HashSet<string>(entries.Select(x=>x.Name),StringComparer.OrdinalIgnoreCase);
            foreach(var f in entries){
                cancel.ThrowIfCancellationRequested();
                if(--budget<0){s.Partial=true;return;}
                try{
                    if(!SafePath.FileOK(f)||f.Length<(s.Id==Area.Downloads?50L:100L)*1024*1024 ||
                       Incomplete.IsMatch(f.Name) || PendingDownload(f.Name,siblings) || f.Name.StartsWith("~") || f.Name.StartsWith(".") ||
                       f.Name.IndexOfAny(new[]{'\u202E','\u202D','\u2066','\u2067','\u2068','\u2069'})>=0)continue;
                    if(s.Id==Area.Videos && !Video.IsMatch(f.Name))continue;
                    if(s.Id==Area.Desktop && !Video.IsMatch(f.Name) && !Package.IsMatch(f.Name))continue;
                    if(disk.IsData&&(Backups.IsMatch(f.Name)||SafePath.Same(f.FullName,typeof(Scanner).Assembly.Location)))continue;
                    if(s.Id==Area.Extra&&(!Video.IsMatch(f.Name)&&!Package.IsMatch(f.Name)||
                        (SafePath.Same(f.Extension,".exe")&&!SetupName.IsMatch(f.Name))))continue;
                    Consider(s,dir,s.Title,new[]{f});
                }catch(OperationCanceledException){throw;}catch{s.Partial=true;}
            }
            if(depth>0)foreach(var d in Dirs(s,dir)){
                if(--budget<0){s.Partial=true;return;}
                if((d.Attributes&(SafePath.Avoid&~FileAttributes.ReadOnly))!=0 || d.Name.StartsWith("."))continue;
                if(disk.IsData&&!AllowsFolder(disk,d.FullName))continue;
                PersonalFiles(s,d.FullName,depth-1,ref budget);
            }
        }
        void DriverFolders() {
            Section s=result.Data[Area.Drivers];
            string[] roots=new[]{ Under(disk.Common,@"NVIDIA Corporation\NVIDIA App\UpdateFramework\ota-artifacts"),
#if TESTS
                Under(disk.Common,@"Test\AMD"),Under(disk.Common,@"Test\NVIDIA")};
#else
                Under(disk.Drive,@"AMD\AMD-Software-Installer"),Under(disk.Drive,@"NVIDIA\DisplayDriver")};
#endif
            foreach(string dir in roots){
                if(!Ready(s,dir))continue;
                long before=s.Bytes;
                int budget=45000; Tally(s,dir,0,ref budget);
                s.LocationBytes[dir]=s.Bytes-before;
            }
        }
        void Tally(Section s,string dir,int depth,ref int budget) {
            if(depth>12 || budget<=0){s.Partial=true;return;}
            if(!SafePath.Ordinary(dir))return;
            foreach(var f in Files(s,dir)){
                if(--budget<0){s.Partial=true;return;}
                if((f.Attributes&(FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.System))==0){s.Bytes+=f.Length;s.Count++;}
            }
            foreach(var child in Dirs(s,dir)){
                if(--budget<0){s.Partial=true;return;}
                Tally(s,child.FullName,depth+1,ref budget);
            }
        }
        void Bin(){
            Section s=result.Data[Area.Bin];
#if TESTS
            if(!String.IsNullOrEmpty(testBase)||!SafePath.Same(disk.Root,disk.Drive)){return;}
#endif
            s.Partial=!NativeShell.BinSize(disk.Drive,out s.Count,out s.Bytes);
        }
#if TESTS
        public static string testBase;
        internal static readonly HashSet<string> FixtureApps=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
#endif
        public ScanResult Run(Action<string> report=null) {
            result.RefreshSpace();
            if(!disk.Supported)return result;
            foreach(var section in result.Data.Values){
                if(!scope.Contains(section.Id))continue;
                cancel.ThrowIfCancellationRequested();
                if(report!=null)report(section.Title);
                try {
                    if(disk.IsData)ScanData(section);
                    else switch(section.Id){
                        case Area.Nvidia:Nvidia();break;
                        case Area.DirectX:DirectX();break;
                        case Area.Web:Web();break;
                        case Area.Temp:Singles(Area.Temp,disk.Temp,"临时文件",TempName);break;
                        case Area.Reports:Singles(Area.Reports,Under(disk.Local,"CrashDumps"),"程序崩溃报告",DumpName);break;
                        case Area.Resolve:Singles(Area.Resolve,Under(disk.Roam,@"Blackmagic Design\DaVinci Resolve\Support\DVIP\Cache"),"DaVinci Resolve",DvName,new[]{"Resolve","Fusion","FusionStudio","fuscript","DPDecoder"});break;
                        case Area.Installers:Installers();break;
                        case Area.Downloads:Personal(Area.Downloads,disk.Downloads,0);break;
                        case Area.Videos:Personal(Area.Videos,disk.Videos,2);break;
                        case Area.Desktop:Personal(Area.Desktop,disk.Desktop,0);break;
                        case Area.Bin:Bin();break;
                        case Area.Drivers:DriverFolders();break;
                        case Area.Locations:
                            Ready(section,disk.SavedGames);
                            foreach(var folder in new[]{"My Games","Tencent Files","WeChat Files","xwechat_files"})
                                Ready(section,Under(disk.Documents,folder));
                            break;
                    }
                }catch(OperationCanceledException){throw;}catch{section.Partial=true;}
                section.Items.Sort((a,b)=>b.Bytes.CompareTo(a.Bytes));
            }
            result.RefreshSpace();return result;
        }
    }
    internal sealed class Outcome {
        public int Removed, Skipped;
        public long Bytes,Before,After;
        public bool Cancelled;
    }

    internal static class Actions {
        // No command line, imported file, user path or registry value supplies deletion targets.
        // At action time re-run the fixed rules, then intersect with the exact preview.
        public static List<Batch> Authorize(ScanResult preview,List<Batch> requested,ActionType mode, CancellationToken cancel) {
            var matching=new List<Batch>();
            if(preview==null || !preview.Disk.Supported || !preview.Disk.IsCurrent() || requested==null || requested.Count==0 ||
               (mode!=ActionType.Basic && mode!=ActionType.Review && mode!=ActionType.Recycle))return matching;
            if(requested.Any(b=>b==null||!preview.Data.ContainsKey(b.Area)||b.Files.Any(f=>!preview.Disk.Contains(f.PathName))))return matching;
            if(mode!=ActionType.Basic && requested.Select(b=>b.Area).Distinct().Count()!=1)return matching;
            var areas=requested.Select(b=>b.Area).Distinct().ToList();
            if(areas.Any(a=>preview.Data[a].Mode!=mode))return matching;
            var valid=new HashSet<Batch>(areas.SelectMany(a=>preview.Data[a].Items));
            if(requested.Any(b=>!valid.Contains(b)))return matching;
            var latest=new Scanner(preview.Disk,preview.Days,cancel,areas,preview.IncludeRecent,preview.ExtraFolder).Run();
            if(!preview.Disk.IsCurrent())return matching;
            var lookup=latest.Data.Values.SelectMany(s=>s.Items).ToDictionary(b=>b.Key,StringComparer.OrdinalIgnoreCase);
            foreach(var old in requested.Distinct()){
                Batch current;
                if(lookup.TryGetValue(old.Key,out current) && old.Unchanged(current))matching.Add(current);
            }
            return matching;
        }
        public static Outcome Clear(ScanResult preview,List<Batch> requested,ActionType mode,CancellationToken cancel,Action<int,int> progress) {
            if(mode!=ActionType.Basic && mode!=ActionType.Review)throw new InvalidOperationException();
            var r=new Outcome{Before=new DriveInfo(preview.Disk.Drive).AvailableFreeSpace};
            int total=requested.Sum(x=>x.Files.Count);
            try{
                var allowed=Authorize(preview,requested,mode,cancel);
                int done=total-allowed.Sum(x=>x.Files.Count);
                foreach(Batch b in allowed) {
                    cancel.ThrowIfCancellationRequested();
                    try{
                        if(!preview.Disk.IsCurrent())break;
                        long cutoff=DateTime.UtcNow.AddDays(-preview.Data[b.Area].Days).ToFileTimeUtc();
                        int n=Guard.Discard(b,cutoff,cancel);
                        if(n>0) {
                            r.Removed+=n;
                            r.Bytes+=n==b.Files.Count ? b.Bytes : b.Files.Where(f=>!File.Exists(f.PathName)).Sum(f=>f.Size);
                        }
                    }catch(OperationCanceledException){throw;}catch(IOException){}catch(UnauthorizedAccessException){}
                    done+=b.Files.Count;
                    if(progress!=null)progress(done,total);
                }
            }catch(OperationCanceledException){r.Cancelled=true;}
            r.Skipped=total-r.Removed;
            r.After=new DriveInfo(preview.Disk.Drive).AvailableFreeSpace;return r;
        }
    }
}

