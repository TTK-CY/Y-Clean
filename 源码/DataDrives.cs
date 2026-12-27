using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ClearDrive {
    // Fixed locations relative to one verified volume. No whole-drive wildcard cleanup.
    internal sealed partial class Scanner {
        static readonly string[] SteamApps={"Steam","steamwebhelper","GameOverlayUI","steamservice"};
        static readonly string[] UpdateApps={"Update","Squirrel","SquirrelSetup","Setup","installer","msiexec"};
        static readonly string[] SteamRoots={"Steam",@"Program Files (x86)\Steam",@"Program Files\Steam"};
        static readonly Regex HttpFile=Rx(@"^[0-9a-f]{40}_[0-9a-f]{40}$");
        static readonly Regex PreviousLog=Rx(@"^[a-z0-9_]+_log\.previous\.txt$");
        static readonly Regex SteamDump=Rx(@"^(assert|crash|steam|dump)_[^\\]+_\d{14}_\d+\.dmp$");
        static readonly Regex InstallerLog=Rx(@"^SquirrelSetup\.log$");
        static readonly Regex UpdatePkg=Rx(@"^([a-z0-9._-]+-\d+\.\d+\.[0-9a-z.-]+-(full|delta)\.nupkg|app\.7z)$");
        static readonly Regex ShaderName=Rx(@"^steamapp_pipeline_cache\.foz$");
        static readonly Regex Backups=Rx(@"备份|还原|恢复|存档|不要删|勿删|backup|restore|recovery|savegame");
        static readonly Regex SetupName=Rx(@"setup|installer|安装|_install|安装程序");
        static readonly Regex ProtectedDir=Rx(@"^(Windows(\.old)?|WindowsApps|System Volume Information|System32|Program Files( \(x86\))?|ProgramData|Users|AppData|Documents and Settings|Config\.Msi|Boot|EFI|MSOCache|OEM|Recovery|OneDrive.*|WPSDrive|WPS Cloud Files|Dropbox|iCloudDrive|Google Drive|BaiduSyncdisk|Steam|Steam ?Library|steamapps|WeGameApps|XboxGames|Epic Games|Riot Games|Games|游戏|CacheClip|JianyingPro.*|Media Cache( Files)?|Adobe After Effects Disk Cache|Saved Games|My Games)$");
        internal static bool AllowsFolder(DiskLayout disk,string path){
            if(disk==null||!disk.IsData||String.IsNullOrWhiteSpace(path))return false;
            try{
                if(path.Length>=245||!disk.Contains(path)||!SafePath.Same(path,Path.GetFullPath(path))||!DataDirectory(path))return false;
                string suffix=path.Substring(disk.Root.TrimEnd('\\').Length+1);
                return !String.IsNullOrWhiteSpace(suffix)&&!Backups.IsMatch(suffix)&&
                    !suffix.Split('\\').Any(n=>String.IsNullOrWhiteSpace(n)||n.EndsWith(" ")||n.EndsWith(".")||n.IndexOf('~')>=0||ProtectedDir.IsMatch(n));
            }catch{return false;}
        }
        static readonly Regex AppId=Rx(@"^\d{1,10}$");
        static readonly Regex Pipeline=Rx(@"^fozpipelinesv\d{1,3}$");
        string DataPath(string relative){return Under(disk.Root,relative);}
        static bool DataDirectory(string path){
            if(!SafePath.Ordinary(path))return false;
            try{
                var d=new DirectoryInfo(path);
                while(d!=null&&d.Parent!=null){
                    if((d.Attributes&(SafePath.Avoid&~FileAttributes.ReadOnly))!=0||d.Name.StartsWith(".")||d.Name.StartsWith("$"))return false;
                    d=d.Parent;
                }
                return true;
            }catch{return false;}
        }
        IEnumerable<string> Places(params string[] relative){
            foreach(string item in relative){
                cancel.ThrowIfCancellationRequested();
                string dir=DataPath(item);
                if(DataDirectory(dir))yield return dir;
            }
        }
        IEnumerable<string> SteamClients(){
            foreach(string place in Places(SteamRoots)){
                var app=new FileInfo(Path.Combine(place,"steam.exe"));
                if(app.Exists&&(app.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0)yield return place;
            }
        }
        void DataSingles(Area id,string path,string origin,Regex filter,string[] names){
            if(DataDirectory(path))Singles(id,path,origin,filter,names);
        }
        void SteamHttp(Section s){
            foreach(string place in SteamClients()){
                string cache=Under(place,@"appcache\httpcache");
                if(!DataDirectory(cache)||!Ready(s,cache)||Busy(s,SteamApps))continue;
                int left=20000;
                foreach(var bucket in Dirs(s,cache)){
                    if(!Regex.IsMatch(bucket.Name,@"^[0-9a-fA-F]{2}$")||!DataDirectory(bucket.FullName))continue;
                    foreach(var file in Files(s,bucket.FullName)){
                        cancel.ThrowIfCancellationRequested();
                        if(--left<0){s.Partial=true;return;}
                        if(HttpFile.IsMatch(file.Name)&&file.Name.StartsWith(bucket.Name,StringComparison.OrdinalIgnoreCase))
                            Consider(s,bucket.FullName,"Steam",new[]{file},SteamApps);
                    }
                }
            }
        }
        void SteamShader(Section s){
            foreach(string dir in Places(SteamRoots.Concat(new[]{"SteamLibrary","Steam Library"}).ToArray())){
                string cache=Under(dir,@"steamapps\shadercache");
                if(!DataDirectory(cache)||!Ready(s,cache)||Busy(s,SteamApps))continue;
                int left=4000;
                foreach(var app in Dirs(s,cache)){
                    if(--left<0){s.Partial=true;return;}
                    if(!AppId.IsMatch(app.Name)||!DataDirectory(app.FullName))continue;
                    foreach(var folder in Dirs(s,app.FullName)){
                        if(!Pipeline.IsMatch(folder.Name)||!DataDirectory(folder.FullName))continue;
                        foreach(var file in Files(s,folder.FullName))
                            if(ShaderName.IsMatch(file.Name))Consider(s,folder.FullName,"Steam "+app.Name,new[]{file},SteamApps);
                    }
                }
            }
        }
        void DataPersonal(Section s,string redirected,int depth,params string[] choices){
            IEnumerable<string> dirs=Places(choices);
            if(redirected!=null&&disk.Contains(redirected)&&DataDirectory(redirected))dirs=new[]{redirected}.Concat(dirs);
            int budget=20000;
            foreach(string dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase)){
                if(Backups.IsMatch(dir)||!Ready(s,dir))continue;
                PersonalFiles(s,dir,depth,ref budget);
                if(budget<=0)break;
            }
        }
        void Packages(Section s){
            int left=12000;
            foreach(string dir in new[]{disk.Root}.Concat(Places("安装包","软件安装包","安装程序","Installers","Packages","SquirrelTemp"))){
                if(!Ready(s,dir))continue;
                bool updates=SafePath.Same(dir,DataPath("SquirrelTemp"));
                if(updates&&Busy(s,UpdateApps))continue;
                var files=Files(s,dir);
                var names=new HashSet<string>(files.Select(x=>x.Name),StringComparer.OrdinalIgnoreCase);
                foreach(var file in files){
                    if(--left<0){s.Partial=true;return;}
                    cancel.ThrowIfCancellationRequested();
                    string name=file.Name;
                    if(!(updates?UpdatePkg:Package).IsMatch(name)||Backups.IsMatch(name)||!SafePath.FileOK(file)||
                       name.StartsWith(".")||name.StartsWith("~")||PendingDownload(name,names)||
                       name.IndexOfAny(new[]{'\u202E','\u202D','\u2066','\u2067','\u2068','\u2069'})>=0)continue;
                    if(SafePath.Same(file.FullName,typeof(Scanner).Assembly.Location))continue;
                    Consider(s,dir,updates?"SquirrelTemp":"安装包与压缩包",new[]{file},updates?UpdateApps:null);
                }
            }
        }
        void ScanData(Section s){
            if(!disk.IsData||!disk.IsCurrent())throw new IOException("磁盘已变化。");
            switch(s.Id){
                case Area.Extra:
                    if(AllowsFolder(disk,result.ExtraFolder))DataPersonal(s,result.ExtraFolder,2);
                    else s.Partial=true;
                    break;
                case Area.Temp:
                    foreach(string dir in Places("Temp","Tmp","SquirrelTemp"))Singles(s.Id,dir,"安装临时文件",TempName,UpdateApps);
                    break;
                case Area.SteamWeb:SteamHttp(s);break;
                case Area.OldLogs:
                    DataSingles(s.Id,DataPath("SquirrelTemp"),"安装日志",InstallerLog,UpdateApps);
                    foreach(string dir in SteamClients())DataSingles(s.Id,Under(dir,"logs"),"Steam",PreviousLog,SteamApps);
                    break;
                case Area.ShaderFiles:SteamShader(s);break;
                case Area.Reports:
                    foreach(string dir in Places("CrashDumps","Temp","Tmp"))Singles(s.Id,dir,"崩溃报告",DumpName);
                    foreach(string dir in SteamClients())DataSingles(s.Id,Under(dir,"dumps"),"Steam",SteamDump,SteamApps);
                    break;
                case Area.Packages:Packages(s);break;
                case Area.Downloads:DataPersonal(s,disk.Downloads,0,"Downloads","Download","下载","下载文件","迅雷下载","BaiduNetdiskDownload");break;
                case Area.Videos:DataPersonal(s,disk.Videos,2,"Videos","视频","录屏","录制","OBS录制","GameVideos","Captures");break;
                case Area.Desktop:DataPersonal(s,disk.Desktop,0);break;
                case Area.Bin:Bin();break;
                case Area.MediaFolders:
                    foreach(string dir in Places("CacheClip","JianyingPro Prerender","Media Cache","Media Cache Files",
                        @"Adobe\Media Cache Files",@"Adobe\Common\Media Cache Files","Adobe After Effects Disk Cache"))
                        Ready(s,dir);
                    break;
                case Area.GameFolders:
                    foreach(string dir in Places(@"SteamLibrary\steamapps\common",@"Steam Library\steamapps\common",
                        @"Steam\steamapps\common",@"Program Files (x86)\Steam\steamapps\common",@"Program Files\Steam\steamapps\common",
                        "WeGameApps","XboxGames","Epic Games","Riot Games","Games","游戏"))Ready(s,dir);
                    break;
            }
        }
    }
}
