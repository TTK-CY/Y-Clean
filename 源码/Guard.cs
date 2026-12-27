using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ClearDrive {
    // No path-based recursive delete. Open each allowed file without following a final
    // reparse point, verify its path, file ID, times and link count, then act on that handle.
    internal static class Guard {
        [StructLayout(LayoutKind.Sequential)]
        struct Times { public uint Low,High; public long Value {get{return ((long)High<<32)|Low;}} }
        [StructLayout(LayoutKind.Sequential)]
        struct Info {
            public FileAttributes Flags;
            public Times Created,Accessed,Written;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
            public ulong Id { get {return ((ulong)IndexHigh<<32)|IndexLow;} }
            public long Bytes { get {return ((long)SizeHigh<<32)|SizeLow;} }
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path,uint desired,uint sharing,IntPtr security,uint creation,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out Info info);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder path,uint capacity,uint flags);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,ref byte value,uint size);
        // Recycle Bin contents are owned by the shell. Open only for identity checks,
        // including directories. Never request write or delete access on these handles.
        internal struct BinIdentity {
            internal ulong Id;
            internal uint Volume;
            internal long Created,Written,Bytes;
            internal bool Directory;
            internal bool SameObject(BinIdentity other){
                return Id!=0&&Id==other.Id&&Volume==other.Volume&&Directory==other.Directory&&Created==other.Created;
            }
            internal bool Unchanged(BinIdentity other){
                return SameObject(other)&&Bytes==other.Bytes&&Written==other.Written;
            }
        }
        internal static bool BinInfo(string path,out BinIdentity result){
            result=new BinIdentity();
            try{
                if(String.IsNullOrWhiteSpace(path)||path.Length>=259||!SafePath.Same(Path.GetFullPath(path),path))return false;
                using(var h=CreateFileW(path,0x80,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
                    Info i;
                    if(h.IsInvalid||!GetFileInformationByHandle(h,out i)||i.Id==0||
                        (i.Flags&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Device|(FileAttributes)0x00440000))!=0)return false;
                    var buf=new StringBuilder(520);
                    uint n=GetFinalPathNameByHandleW(h,buf,(uint)buf.Capacity,0);
                    if(n==0||n>=buf.Capacity||!SafePath.Same(@"\\?\"+path,buf.ToString()))return false;
                    result=new BinIdentity{Id=i.Id,Volume=i.Volume,Created=i.Created.Value,Written=i.Written.Value,
                        Bytes=i.Bytes,Directory=(i.Flags&FileAttributes.Directory)!=0};
                    return true;
                }
            }catch{return false;}
        }
        static SafeFileHandle Get(Snapshot s,long cutoff,bool capture,bool delete) {
            if(s.Last>=cutoff || s.PathName.Length>=259 || !SafePath.Same(Path.GetFullPath(s.PathName),s.PathName))return null;
            // A metadata-only open can succeed even when another process has denied
            // sharing. Probe for read access without reading the file or marking it for deletion.
            var h=CreateFileW(s.PathName,delete?0x10080u:0x81u,0u,IntPtr.Zero,3,0x00200000,IntPtr.Zero);
            if(h.IsInvalid){h.Dispose();return null;}
            bool keep=false;
            try {
                Info info;
                if(!GetFileInformationByHandle(h,out info) || info.Links!=1 || info.Id==0 ||
                    (info.Flags&(SafePath.Avoid|FileAttributes.Directory))!=0 ||
                    info.Bytes!=s.Size || info.Created.Value!=s.Created || info.Written.Value!=s.Written ||
                    info.Accessed.Value>=cutoff)return null;
                var buf=new StringBuilder(520);
                uint len=GetFinalPathNameByHandleW(h,buf,(uint)buf.Capacity,0);
                if(len==0 || len>=buf.Capacity || !SafePath.Same(@"\\?\"+s.PathName,buf.ToString()))return null;
                if(capture){s.Identity=info.Id;s.Volume=info.Volume;}
                else if(s.Identity!=info.Id || s.Volume!=info.Volume)return null;
                keep=true;return h;
            }finally{if(!keep)h.Dispose();}
        }
        public static bool Check(Snapshot s,long cutoff,bool capture) {
            try {using(var h=Get(s,cutoff,capture,false)){return h!=null;}}
            catch{return false;}
        }
        public static bool Unlocked(Snapshot s,long cutoff) {
            try {using(var h=Get(s,cutoff,false,true)){return h!=null;}}
            catch{return false;}
        }
        // Only the engine passes a newly enumerated and re-authorized batch.
        public static int Discard(Batch b,long cutoff,CancellationToken token) {
            if(b.Area!=Area.Nvidia && b.Area!=Area.DirectX && b.Area!=Area.Temp && b.Area!=Area.Web &&
               b.Area!=Area.Reports && b.Area!=Area.Resolve && b.Area!=Area.Installers &&
               b.Area!=Area.SteamWeb && b.Area!=Area.OldLogs) return 0;
            if(!SafePath.Ordinary(b.Root)||b.Files.Count==0||b.Files.Count>16000)return 0;
            var handles=new List<SafeFileHandle>();
            int marked=0;
            try {
                foreach(Snapshot file in b.Files) {
                    token.ThrowIfCancellationRequested();
                    if(!SafePath.Inside(file.PathName,b.Root))return 0;
                    SafeFileHandle handle=Get(file,cutoff,false,true);
                    if(handle==null)return 0;
                    handles.Add(handle);
                }
                token.ThrowIfCancellationRequested();
                if(b.Processes!=null && Scanner.InUse(b.Processes)) return 0;
                if(!SafePath.Ordinary(b.Root))return 0;
                // A new SQLite sidecar means the cache is in use again.
                if(b.Area==Area.DirectX) {
                    string db=b.Files.Select(x=>x.PathName).FirstOrDefault(p=>p.EndsWith(".dxcache",StringComparison.OrdinalIgnoreCase));
                    if(db==null || new[]{"-shm","-wal","-journal"}.Any(u=>File.Exists(db+u) &&
                       !b.Files.Any(f=>SafePath.Same(f.PathName,db+u))))return 0;
                }
                byte yes=1,no=0;
                foreach(SafeFileHandle h in handles){
                    if(!SetFileInformationByHandle(h,4,ref yes,1)) {
                        int failedRollback=0;
                        for(int k=0;k<marked;k++)if(!SetFileInformationByHandle(handles[k],4,ref no,1))failedRollback++;
                        return failedRollback;
                    }
                    marked++;
                }
            } finally {foreach(var h in handles)h.Dispose();}
            return marked;
        }
    }
}

