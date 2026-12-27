using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace ClearDrive {
    internal sealed class BinEntry {
        internal readonly DiskLayout Disk;
        internal readonly string Physical,Original;
        internal readonly long Bytes;
        internal readonly DateTime DeletedUtc;
        internal readonly Guard.BinIdentity Identity;
        internal string Name {get{return Path.GetFileName(Original);}}
        internal string Folder {get{return Path.GetDirectoryName(Original);}}
        internal bool IsFolder {get{return Identity.Directory;}}
        internal BinEntry(DiskLayout disk,string physical,string original,long size,DateTime when,Guard.BinIdentity identity){
            Disk=disk;Physical=physical;Original=original;Bytes=size;DeletedUtc=when;Identity=identity;
        }
        internal bool Matches(BinEntry other){
            return other!=null&&Disk==other.Disk&&SafePath.Same(Physical,other.Physical)&&Original==other.Original&&
                Bytes==other.Bytes&&DeletedUtc==other.DeletedUtc&&Identity.Unchanged(other.Identity);
        }
        internal bool Present(){
            Guard.BinIdentity now;
            return Guard.BinInfo(Physical,out now)&&Identity.Unchanged(now);
        }
        // Absence must be established explicitly. Errors and inaccessible paths never count as missing.
        internal static bool Missing(string path){
            try{File.GetAttributes(path);return false;}
            catch(FileNotFoundException){return true;}
            catch{return false;}
        }
        internal bool CanRestore(){
            return SafePath.Ordinary(Folder)&&Missing(Original);
        }
        internal bool Restored(){
            Guard.BinIdentity now;
            return Guard.BinInfo(Original,out now)&&Identity.SameObject(now);
        }
    }

    internal sealed class BinListing {
        internal readonly List<BinEntry> Items=new List<BinEntry>();
        internal bool Available,Partial;
        internal long Count,Size;
    }
    internal sealed class BinResult {
        internal int Requested,Done,Conflict;
        internal bool Invoked,Uncertain;
        internal string Message(bool restore){
            string a=restore?"还原":"永久删除";
            string msg=Done>0?"已"+a+" "+Format.Count(Done)+" 项。":Uncertain?"暂时无法核实处理结果。":"未"+a+"任何项目。";
            if(Conflict>0)msg+=Format.Count(Conflict)+" 项原位置冲突或不可用，已跳过。";
            if(Done+Conflict<Requested)msg+="其余项目可能已变化、被取消或仍在处理，请刷新核对。";
            if(Uncertain)msg+="请在系统回收站核对。";
            return msg;
        }
    }

    internal static class BinStore {
        static string AccountRoot(DiskLayout disk){
            if(disk==null||!disk.Supported||!SafePath.Same(disk.Drive,disk.Root)||!disk.IsCurrent())return null;
            using(var identity=WindowsIdentity.GetCurrent()){
                if(identity.User==null)return null;
                return Path.Combine(disk.Drive,"$Recycle.Bin",identity.User.Value);
            }
        }
        static bool ValidOriginal(DiskLayout disk,string folder,string name,out string origin){
            origin=null;
            if(String.IsNullOrWhiteSpace(folder)||String.IsNullOrWhiteSpace(name)||name=="."||name==".."||
               name.EndsWith(" ")||name.EndsWith(".")||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
               !Path.IsPathRooted(folder)||!SafePath.Same(Path.GetFullPath(folder),folder))return false;
            string path=Path.Combine(folder,name);
            if(path.Length>=259||!disk.Contains(path)||!SafePath.Same(path,Path.GetFullPath(path))||
                SafePath.Inside(path,Path.Combine(disk.Drive,"$Recycle.Bin"))||
                path.IndexOfAny(new[]{'\u202E','\u202D','\u2066','\u2067','\u2068','\u2069','\r','\n'})>=0)return false;
            foreach(var part in path.Substring(3).Split('\\'))
                if(String.IsNullOrWhiteSpace(part)||part.EndsWith(" ")||part.EndsWith(".")||part.Contains(":"))return false;
            origin=path;return true;
        }
        static BinEntry Describe(DiskLayout disk,string account,object raw,string path){
            if(!SafePath.Same(Path.GetDirectoryName(path),account)||
                !Path.GetFileName(path).StartsWith("$R",StringComparison.OrdinalIgnoreCase)||!disk.Contains(path))return null;
            dynamic item=raw;
            string folder=Convert.ToString(item.ExtendedProperty("System.Recycle.DeletedFrom"));
            string name=Convert.ToString(item.ExtendedProperty("System.FileName"));
            string original;
            if(!ValidOriginal(disk,folder,name,out original))return null;
            Guard.BinIdentity identity;
            if(!Guard.BinInfo(path,out identity))return null;
            object d=item.ExtendedProperty("System.Recycle.DateDeleted");
            if(!(d is DateTime))return null;
            var deleted=DateTime.SpecifyKind((DateTime)d,DateTimeKind.Utc);
            object amount=item.ExtendedProperty("System.Size");
            long bytes=amount==null?identity.Bytes:Convert.ToInt64(amount);
            if(bytes<0||(!identity.Directory&&bytes!=identity.Bytes))return null;
            return new BinEntry(disk,path,original,bytes,deleted,identity);
        }
        static void Release(object obj){if(obj!=null&&Marshal.IsComObject(obj))Marshal.ReleaseComObject(obj);}
        // Enumerate the shell namespace, not the physical bin directory. Only native items belonging
        // to this account and this exact volume can enter a listing or a pending command.
        internal static BinListing Read(DiskLayout disk,CancellationToken cancel){
            return Enumerate(disk,cancel,null,null);
        }
        static BinListing Enumerate(DiskLayout disk,CancellationToken cancel,HashSet<string> wanted,Action<BinEntry,object> accept){
            var output=new BinListing();
            dynamic shell=null,folder=null,items=null;
            try{
                string account=AccountRoot(disk);
                if(account==null)return output;
                cancel.ThrowIfCancellationRequested();
                if(!NativeShell.BinSize(disk.Drive,out output.Count,out output.Size))return output;
                if(output.Count==0){output.Available=true;return output;}
                if(!SafePath.Ordinary(account))return output;
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
                folder=shell.NameSpace(10);items=folder.Items();
                int count=(int)items.Count;
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<count;i++){
                    cancel.ThrowIfCancellationRequested();
                    dynamic item=null;
                    try{
                        item=items.Item(i);
                        string actual=Convert.ToString(item.Path);
                        if(!SafePath.Inside(actual,account)||!seen.Add(actual)||(wanted!=null&&!wanted.Contains(actual)))continue;
                        var entry=Describe(disk,account,(object)item,actual);
                        if(entry==null){output.Partial=true;continue;}
                        if(accept!=null)accept(entry,(object)item);
                        output.Items.Add(entry);
                    }catch(OperationCanceledException){throw;}catch{output.Partial=true;}
                    finally{Release((object)item);}
                }
                if(!disk.IsCurrent()){output.Items.Clear();return output;}
                output.Available=true;
                if(wanted==null&&output.Items.Count!=output.Count)output.Partial=true;
            }catch(OperationCanceledException){throw;}
            catch{output.Partial=true;output.Items.Clear();}
            finally{Release((object)items);Release((object)folder);Release((object)shell);}
            return output;
        }

        internal static BinResult Apply(IntPtr owner,DiskLayout disk,IList<BinEntry> selection,bool restore){
            var result=new BinResult{Requested=selection==null?0:selection.Count};
            if(owner==IntPtr.Zero||result.Requested<1||disk==null||selection.Any(e=>e==null||e.Disk!=disk))return result;
            try{
                var selected=selection.ToDictionary(e=>e.Physical,StringComparer.OrdinalIgnoreCase);
                var conflicts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if(restore)foreach(var group in selection.GroupBy(e=>e.Original,StringComparer.OrdinalIgnoreCase))
                    if(group.Count()>1)conflicts.Add(group.Key);
                var plan=new List<BinEntry>();
                using(var menu=new BinMenu()){
                    var listing=Enumerate(disk,CancellationToken.None,new HashSet<string>(selected.Keys,StringComparer.OrdinalIgnoreCase),(entry,item)=>{
                        BinEntry prior;
                        if(!selected.TryGetValue(entry.Physical,out prior)||!prior.Matches(entry))return;
                        if(restore&&(conflicts.Contains(entry.Original)||!entry.CanRestore())){result.Conflict++;return;}
                        if(menu.Add(item,entry.Physical))plan.Add(entry);
                    });
                    if(!listing.Available||plan.Count==0||!disk.IsCurrent())return result;
                    result.Invoked=menu.Invoke(owner,restore,()=>disk.IsCurrent()&&plan.All(e=>e.Present()&&(!restore||e.CanRestore())));
                }
                if(!result.Invoked)return result;
                // The shell may return before a background move finishes. Report only verified outcomes.
                var left=new List<BinEntry>(plan);
                for(int retry=0;retry<=16;retry++){
                    if(!disk.IsCurrent()){result.Uncertain=true;break;}
                    left.RemoveAll(e=>BinEntry.Missing(e.Physical)&&(restore?e.Restored():!e.Restored()));
                    if(left.Count==0||retry==16)break;
                    Thread.Sleep(75);
                }
                result.Done=plan.Count-left.Count;
                result.Uncertain|=left.Count>0;
            }catch{result.Uncertain=true;}
            return result;
        }
    }
}
