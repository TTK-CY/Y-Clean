using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;

namespace ClearDrive {
    // Ask the Windows Recycle Bin for a menu over the exact selected child PIDLs.
    // Never invoke a command on a file-system parsing name or on the bin itself.
    internal sealed class BinMenu : IDisposable {
        [ComImport,Guid("000214E6-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFolder {
            void ParseDisplayName();
            void EnumObjects();
            void BindToObject();
            void BindToStorage();
            void CompareIDs();
            void CreateViewObject();
            void GetAttributesOf();
            void GetUIObjectOf(IntPtr hwnd,uint count,[In,MarshalAs(UnmanagedType.LPArray,SizeParamIndex=1)]IntPtr[] children,
                ref Guid iid,IntPtr reserved,[MarshalAs(UnmanagedType.Interface)]out IMenu menu);
        }
        [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMenu {
            [PreserveSig]int QueryContextMenu(IntPtr menu,uint index,uint first,uint last,uint flags);
            [PreserveSig]int InvokeCommand(ref Command data);
            [PreserveSig]int GetCommandString(UIntPtr index,uint kind,IntPtr reserved,IntPtr buffer,uint length);
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)]
        struct Command {
            public int Size;
            public uint Mask;
            public IntPtr Window;
            [MarshalAs(UnmanagedType.LPStr)]public string Verb;
            public IntPtr Parameters,Directory;
            public int Show;
            public uint HotKey;
            public IntPtr Icon;
        }
        [DllImport("shell32.dll")]static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)]object obj,out IntPtr pidl);
        [DllImport("shell32.dll")]static extern int SHGetSpecialFolderLocation(IntPtr owner,int folder,out IntPtr pidl);
        [DllImport("shell32.dll")]static extern bool ILIsParent(IntPtr parent,IntPtr item,bool immediate);
        [DllImport("shell32.dll")]static extern IntPtr ILFindLastID(IntPtr pidl);
        [DllImport("shell32.dll")]static extern int SHBindToParent(IntPtr pidl,ref Guid iid,out IFolder parent,out IntPtr leaf);
        [DllImport("shell32.dll")]static extern int SHCreateItemFromIDList(IntPtr pidl,ref Guid iid,out IShellItem item);
        [DllImport("user32.dll")]static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")]static extern bool DestroyMenu(IntPtr menu);
        readonly List<IntPtr> items=new List<IntPtr>();
        IntPtr bin;
        internal BinMenu(){
            Marshal.ThrowExceptionForHR(SHGetSpecialFolderLocation(IntPtr.Zero,10,out bin));
            if(bin==IntPtr.Zero)throw new IOException();
        }
        internal bool Add(object shellItem,string actual){
            IntPtr id=IntPtr.Zero,name=IntPtr.Zero;IShellItem native=null;
            try{
                if(SHGetIDListFromObject(shellItem,out id)!=0||id==IntPtr.Zero||!ILIsParent(bin,id,true))return false;
                Guid iid=typeof(IShellItem).GUID;
                if(SHCreateItemFromIDList(id,ref iid,out native)!=0||native==null)return false;
                native.GetDisplayName(0x80058000,out name);
                if(!SafePath.Same(actual,Marshal.PtrToStringUni(name)))return false;
                items.Add(id);id=IntPtr.Zero;return true;
            }finally{
                if(name!=IntPtr.Zero)Marshal.FreeCoTaskMem(name);
                if(id!=IntPtr.Zero)Marshal.FreeCoTaskMem(id);
                if(native!=null)Marshal.ReleaseComObject(native);
            }
        }
        internal bool Invoke(IntPtr owner,bool restore,Func<bool> valid){
            if(owner==IntPtr.Zero||items.Count==0)return false;
            IFolder folder=null;IMenu menu=null;IntPtr popup=IntPtr.Zero;
            try{
                Guid iid=typeof(IFolder).GUID;IntPtr first;
                if(SHBindToParent(items[0],ref iid,out folder,out first)!=0||folder==null||first==IntPtr.Zero)return false;
                IntPtr[] children=items.Select(ILFindLastID).ToArray();
                if(children.Any(i=>i==IntPtr.Zero||Marshal.ReadInt16(i)==0))return false;
                iid=typeof(IMenu).GUID;
                folder.GetUIObjectOf(owner,(uint)children.Length,children,ref iid,IntPtr.Zero,out menu);
                if(menu==null)return false;
                popup=CreatePopupMenu();
                if(popup==IntPtr.Zero||menu.QueryContextMenu(popup,0,1,0x7FFF,0)<=0)return false;
                var info=new Command{Size=Marshal.SizeOf(typeof(Command)),Window=owner,Mask=0x100,
                    Verb=restore?"undelete":"delete",Show=1};
                return valid()&&menu.InvokeCommand(ref info)==0;
            }finally{
                if(popup!=IntPtr.Zero)DestroyMenu(popup);
                if(menu!=null)Marshal.ReleaseComObject(menu);
                if(folder!=null)Marshal.ReleaseComObject(folder);
            }
        }
        public void Dispose(){
            foreach(IntPtr id in items)Marshal.FreeCoTaskMem(id);
            items.Clear();if(bin!=IntPtr.Zero)Marshal.FreeCoTaskMem(bin);bin=IntPtr.Zero;
        }
    }
}
