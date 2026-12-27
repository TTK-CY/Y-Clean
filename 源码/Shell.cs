using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;

namespace ClearDrive {
    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileOperation {
        void Advise(IntPtr sink,out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)]string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr props);
        void SetOwnerWindow(IntPtr owner);
        void ApplyPropertiesToItem(IntPtr item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IntPtr item,IntPtr name,IntPtr sink);
        void RenameItems(IntPtr items,IntPtr name);
        void MoveItem(IntPtr item,IntPtr folder,IntPtr name,IntPtr sink);
        void MoveItems(IntPtr items,IntPtr folder);
        void CopyItem(IntPtr item,IntPtr folder,IntPtr name,IntPtr sink);
        void CopyItems(IntPtr items,IntPtr folder);
        void DeleteItem(IShellItem item,[MarshalAs(UnmanagedType.Interface)]IFileOperationProgressSink sink);
        void DeleteItems(IntPtr items);
        void NewItem(IntPtr folder,uint attrs,IntPtr name,IntPtr template,IntPtr sink);
        void PerformOperations();
        [return:MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
    }
    [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem {
        void BindToHandler(IntPtr bind,ref Guid handler,ref Guid iid,out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint format,out IntPtr value);
        void GetAttributes(uint mask,out uint attrs);
        void Compare(IShellItem other,uint hint,out int order);
    }
    [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink {
        [PreserveSig]int StartOperations();
        [PreserveSig]int FinishOperations(int status);
        [PreserveSig]int PreRenameItem(uint f,IntPtr item,IntPtr name);
        [PreserveSig]int PostRenameItem(uint f,IntPtr item,IntPtr name,int hr,IntPtr target);
        [PreserveSig]int PreMoveItem(uint f,IntPtr item,IntPtr dest,IntPtr name);
        [PreserveSig]int PostMoveItem(uint f,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr target);
        [PreserveSig]int PreCopyItem(uint f,IntPtr item,IntPtr dest,IntPtr name);
        [PreserveSig]int PostCopyItem(uint f,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr target);
        [PreserveSig]int PreDeleteItem(uint f,IShellItem item);
        [PreserveSig]int PostDeleteItem(uint f,IShellItem item,int hr,IntPtr newItem);
        [PreserveSig]int PreNewItem(uint f,IntPtr folder,IntPtr name);
        [PreserveSig]int PostNewItem(uint f,IntPtr folder,IntPtr name,IntPtr template,uint attrs,int hr,IntPtr target);
        [PreserveSig]int UpdateProgress(uint total,uint completed);
        [PreserveSig]int ResetTimer();
        [PreserveSig]int PauseTimer();
        [PreserveSig]int ResumeTimer();
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class RecycleGuard : IFileOperationProgressSink {
        const int Abort=unchecked((int)0x800704c7);
        readonly Snapshot snapshot;
        readonly long cutoff;
        internal bool Completed;
#if TESTS
        internal static bool StopBeforeDelete=true;
        internal static int PreAccepted;
        internal static uint PreFlags;
#endif
        internal RecycleGuard(Snapshot file,long limit){snapshot=file;cutoff=limit;}
        public int StartOperations(){return 0;}
        public int FinishOperations(int status){return 0;}
        public int PreRenameItem(uint f,IntPtr item,IntPtr name){return Abort;}
        public int PostRenameItem(uint f,IntPtr item,IntPtr name,int hr,IntPtr target){return 0;}
        public int PreMoveItem(uint f,IntPtr item,IntPtr dest,IntPtr name){return Abort;}
        public int PostMoveItem(uint f,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr target){return 0;}
        public int PreCopyItem(uint f,IntPtr item,IntPtr dest,IntPtr name){return Abort;}
        public int PostCopyItem(uint f,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr target){return 0;}
        public int PreDeleteItem(uint flags,IShellItem item){
            IntPtr p=IntPtr.Zero;
            try{
#if TESTS
                PreFlags=flags;
#endif
                if((flags&0x80)==0 || item==null)return Abort;
                item.GetDisplayName(0x80058000,out p); // SIGDN_FILESYSPATH
                if(!SafePath.Same(Marshal.PtrToStringUni(p),snapshot.PathName) ||
                    !SafePath.Ordinary(Path.GetDirectoryName(snapshot.PathName)) ||
                    Scanner.PendingDownload(snapshot.PathName) ||
                    !Guard.Unlocked(snapshot,cutoff))return Abort;
#if TESTS
                PreAccepted++;
                if(StopBeforeDelete)return Abort;
#endif
                return 0;
            }catch{return Abort;}finally{if(p!=IntPtr.Zero)Marshal.FreeCoTaskMem(p);}
        }
        public int PostDeleteItem(uint f,IShellItem item,int hr,IntPtr newItem){
            Completed=hr==0 && (f&0x80)!=0 && newItem!=IntPtr.Zero;return 0;
        }
        public int PreNewItem(uint f,IntPtr folder,IntPtr name){return Abort;}
        public int PostNewItem(uint f,IntPtr folder,IntPtr name,IntPtr template,uint attrs,int hr,IntPtr target){return 0;}
        public int UpdateProgress(uint total,uint completed){return 0;}
        public int ResetTimer(){return 0;}
        public int PauseTimer(){return 0;}
        public int ResumeTimer(){return 0;}
    }
    internal static class NativeShell {
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHQueryRecycleBinW(string root,IntPtr info);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHCreateItemFromParsingName(string name,IntPtr bind,ref Guid iid,out IShellItem item);
        public static bool BinSize(string root,out long count,out long bytes) {
            bytes=0;count=0;
            if(!ValidRoot(root))return false;
            IntPtr p=Marshal.AllocHGlobal(24);
            try{
                foreach(int size in new[]{IntPtr.Size==8?24:20,IntPtr.Size==8?20:24}){
                    for(int n=0;n<24;n+=4)Marshal.WriteInt32(p,n,0);
                    Marshal.WriteInt32(p,size);
                    if(SHQueryRecycleBinW(root,p)!=0)continue;
                    long c=Marshal.ReadInt64(p,size-8),b=Marshal.ReadInt64(p,size-16);
                    if(c<0 || c>Int32.MaxValue || b<0 || b>new DriveInfo(root).TotalSize*10L)continue;
                    bytes=b;count=c;return true;
                }
            }catch{}finally{Marshal.FreeHGlobal(p);}
            return false;
        }
        static bool ValidRoot(string root) {
            return LocalVolume.Read(root)!=null;
        }
        public static void ShowBin(){
            Explorer("shell:RecycleBinFolder");
        }
        public static void ShowPath(string path){
            if(SafePath.Ordinary(path)){Explorer("\""+path+"\"");return;}
            if(File.Exists(path)&&SafePath.Ordinary(Path.GetDirectoryName(path))) Explorer("/select,\""+path+"\"");
        }
        static void Explorer(string args) {
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            Process.Start(new ProcessStartInfo(Path.Combine(windows,"explorer.exe"),args){UseShellExecute=false});
        }
        public static void Storage() {
            Process.Start(new ProcessStartInfo("ms-settings:storagesense"){UseShellExecute=true});
        }
        public static int Recycle(IntPtr owner,ScanResult preview,List<Batch> selection) {
            if(owner==IntPtr.Zero || selection.Count<1)return 0;
            var current=Actions.Authorize(preview,selection,ActionType.Recycle,CancellationToken.None);
            if(current.Count!=selection.Count)return 0;
            var sinks=new List<RecycleGuard>();
            var items=new List<IShellItem>();
            IFileOperation op=null;
            try{
                op=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"),true));
                op.SetOwnerWindow(owner);
                // RecycleOnDelete, AllowUndo, no connected files, warn on any irreversible fallback.
                uint opFlags=0x00080000|0x0040|0x2000|0x4000;
#if TESTS
                if(!RecycleGuard.StopBeforeDelete)return 0;
                opFlags|=0x0414;
#endif
                op.SetOperationFlags(opFlags);
                foreach(var batch in current) {
                    if(batch.Files.Count!=1 || preview.Data[batch.Area].Mode!=ActionType.Recycle)return 0;
                    var file=batch.Files[0];IShellItem item;
                    if(Scanner.PendingDownload(file.PathName) ||
                       !Guard.Unlocked(file,DateTime.UtcNow.AddDays(-preview.Data[batch.Area].Days).ToFileTimeUtc()))return 0;
                    Guid iid=typeof(IShellItem).GUID;
                    if(SHCreateItemFromParsingName(file.PathName,IntPtr.Zero,ref iid,out item)!=0 || item==null)return 0;
                    items.Add(item);
                    var sink=new RecycleGuard(file,DateTime.UtcNow.AddDays(-preview.Data[batch.Area].Days).ToFileTimeUtc());
                    sinks.Add(sink);op.DeleteItem(item,sink);
                }
                if(!preview.Disk.IsCurrent())return 0;
                op.PerformOperations();
            }catch(COMException){}finally{
                if(op!=null)Marshal.ReleaseComObject(op);
                foreach(var item in items)Marshal.ReleaseComObject(item);
                GC.KeepAlive(sinks);
            }
            return sinks.Count(x=>x.Completed);
        }
    }
}
