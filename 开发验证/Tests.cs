using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace ClearDrive {
  internal static class TestSuite {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateHardLinkW(string dest,string source,IntPtr none);
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    static DiskLayout disk;static int passed;
    static string Make(string folder,string name,int age=45,long size=450){
        if(!SafePath.Inside(folder,Scanner.testBase))throw new InvalidOperationException();
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,name);using(var s=File.Open(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){s.SetLength(size);}
        DateTime time=DateTime.UtcNow.AddDays(-age);
        File.SetCreationTimeUtc(file,time);File.SetLastWriteTimeUtc(file,time);File.SetLastAccessTimeUtc(file,time);
        return file;
    }
    static void Check(bool ok,string what) {
        if(!ok)throw new Exception("FAIL: "+what); Console.WriteLine("ok  "+what);passed++;
    }
    static ScanResult Scan(int days=7){return new Scanner(disk,days,CancellationToken.None).Run();}
    static Outcome Delete(ScanResult p,IEnumerable<Batch> list,ActionType mode){
        if(!Object.ReferenceEquals(p.Disk,disk))throw new InvalidOperationException();
        return Actions.Clear(p,list.ToList(),mode,CancellationToken.None,null);
    }
    static void CleanTest(string path){
        if(!SafePath.Same(path,Scanner.testBase)&&!SafePath.Inside(path,Scanner.testBase))throw new Exception("outside test");
        if(!SafePath.Ordinary(path))throw new Exception("test guard");
        foreach(var f in new DirectoryInfo(path).GetFiles()){
            if((f.Attributes&FileAttributes.ReparsePoint)!=0)throw new Exception("unexpected link");
            if(f.IsReadOnly)f.IsReadOnly=false;
            f.Delete();
        }
        foreach(var dir in new DirectoryInfo(path).GetDirectories()){
            if((dir.Attributes&FileAttributes.ReparsePoint)!=0)dir.Delete(false);else CleanTest(dir.FullName);
        }
        Directory.Delete(path,false);
    }
    [STAThread] public static int Main(){
      string parent=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
      Scanner.testBase=Path.Combine(parent,"isolated-"+Guid.NewGuid().ToString("N"));
      if(!SafePath.Ordinary(parent)||Directory.Exists(Scanner.testBase))return 3;
      Directory.CreateDirectory(Scanner.testBase);
      try{
        disk=new DiskLayout(Scanner.testBase);
        string nv=Path.Combine(disk.Local,@"NVIDIA\DXCache");
        string gl=Path.Combine(disk.Local,@"NVIDIA\GLCache\1234567890abcdef1234567890abcdef\1234567890abcdef");
        string dx=Path.Combine(disk.Local,@"D3DSCache\1234567890abcdef");
        string web=Path.Combine(disk.Roam,@"obs-studio\plugin_config\obs-browser\Cache\Cache_Data");
        string good=Make(nv,"1111111111111111.nvph",10);
        string recent=Make(nv,"2222222222222222.nvph",1);
        string wrong=Make(nv,"private.nvph");
        string readOnly=Make(nv,"3333333333333333.nvph");File.SetAttributes(readOnly,FileAttributes.ReadOnly);
        string protectedFile=Make(disk.Profile,"original.txt");
        string link=Path.Combine(nv,"4444444444444444.nvph");
        Check(CreateHardLinkW(link,protectedFile,IntPtr.Zero),"fixture hard link");
        string edited=Make(nv,"5555555555555555.nvph");
        string replaced=Make(nv,"6666666666666666.nvph");
        string busy=Make(nv,"7777777777777777.nvph");
        string touch=Make(nv,"8888888888888888.nvph");File.SetLastAccessTimeUtc(touch,DateTime.UtcNow);
        string cc=Make(nv,"9999999999999999.nvph");File.SetCreationTimeUtc(cc,DateTime.UtcNow);
        string bin=Make(gl,"2222222222222222.bin");string toc=Make(gl,"2222222222222222.toc");
        string lone=Make(gl,"3333333333333333.bin");
        string amd=Path.Combine(disk.Local,@"AMD\DxCache");
        string amdold=Make(amd,"11.22.33.44.0.parc");
        string amdold2=Make(amd,"11.22.33.44.1.parc");
        string amdstill=Make(amd,"12.22.33.44.0.parc");string amdnew=Make(amd,"12.22.33.44.1.parc",2);
        string amdother=Make(amd,"personal.parc");
        string vk=Make(Path.Combine(disk.Local,@"AMD\VkCache"),"99990000333344445555666677778888.parc");
        string db=Make(dx,"AAAAAAAA-1234-1234-1234-AAAAAAAAAAAA.dxcache");
        string wal=Make(dx,Path.GetFileName(db)+"-wal");string shm=Make(dx,Path.GetFileName(db)+"-shm");
        string db2=Make(dx,"BBBBBBBB-1234-1234-1234-AAAAAAAAAAAA.dxcache");
        string wal2=Make(dx,Path.GetFileName(db2)+"-wal",2);
        string db3=Make(dx,"CCCCCCCC-1234-1234-1234-AAAAAAAAAAAA.dxcache");
        string webFile=Make(web,"data_1");string webIndex=Make(web,"index");
        string cookie=Make(Path.Combine(disk.Roam,@"obs-studio\plugin_config\obs-browser"),"Cookies");
        string log=Make(disk.Temp,"dd_vcredist_amd64_20260717082311.log");
        string tempPic=Make(disk.Temp,"myphoto.png");string tempDoc=Make(disk.Temp,"draft.docx");
        string tempOther=Make(disk.Temp,"unsaved.tmp");
        string crash=Make(Path.Combine(disk.Local,"CrashDumps"),"sample.exe.100.dmp");
        string dvip=Make(Path.Combine(disk.Roam,@"Blackmagic Design\DaVinci Resolve\Support\DVIP\Cache"),"1234567890abcdef.cache",118);
        string setup=Make(Path.Combine(disk.Local,"miebo-updater"),"installer.exe",60);
        string large=Make(disk.Downloads,"sample-file.iso",56,51L*1024*1024);
        string project=Make(disk.Desktop,"work.project",75,105L*1024*1024);
        string driver=Make(Path.Combine(disk.Common,@"Test\AMD"),"driver.bin");
        string vid=Make(Path.Combine(disk.Videos,"recordings"),"sample.mkv",35,105L*1024*1024);
        string fresh=Make(disk.Downloads,"new download.7z",1,51L*1024*1024);
        var a=Scan();
        Func<string,bool> has=name=>a.Data.Values.SelectMany(x=>x.Items).SelectMany(x=>x.Files).Any(x=>x.PathName==name);
        Check(has(good)&&!has(recent)&&!has(wrong)&&!has(readOnly)&&!has(link),"name, recent, read-only and hard-link protection");
        Check(!has(touch)&&!has(cc),"last access and creation protect new use");
        Check(!Scan(14).Data[Area.Nvidia].Items.Any(b=>b.Key==good)&&Scan(0).Days==7,"retention and invalid choice");
        Check(has(bin)&&has(toc)&&!has(lone)&&has(db)&&has(shm)&&!has(db2)&&!has(wal2),"paired and grouped caches");
        Check(has(amdold)&&has(amdold2)&&has(vk)&&!has(amdnew)&&!has(amdstill)&&!has(amdother),"AMD series and exact names");
        var allLarge=new Scanner(disk,7,CancellationToken.None,null,true).Run();
        Check(!has(fresh)&&allLarge.Data[Area.Downloads].Items.Any(b=>b.Key==fresh),"recent files only after review opt-in");
        Check(allLarge.Basic.Sum(x=>x.Count)==a.Basic.Sum(x=>x.Count),"recent opt-in cannot expand basic scope");
        Check(has(webFile)&&has(webIndex)&&!has(cookie),"web cache scope and cookie isolation");
        Check(has(log)&&!has(tempPic)&&!has(tempDoc)&&!has(tempOther),"strict temporary patterns");
        Check(has(crash)&&has(dvip)&&has(setup)&&has(large)&&has(vid)&&!has(project),"review matches and desktop protection");
        Check(a.Data[Area.Drivers].Bytes==450&&!has(driver),"driver inspection has no delete targets");
        Check(a.Data.Values.SelectMany(x=>x.Items).SelectMany(x=>x.Files).All(f=>File.Exists(f.PathName)),"scan has no deletion side effects");
        Check(Delete(a,a.Data[Area.Reports].Items,ActionType.Basic).Removed==0,"cannot elevate basic to review");
        Check(Delete(a,a.Data[Area.Downloads].Items,ActionType.Review).Removed==0,"personal files cannot enter permanent deletion");
        var stale=a.Basic.SelectMany(x=>x.Items).ToList();
        File.AppendAllText(edited,"modified");
        File.Move(replaced,Path.Combine(nv,"old-copy.tmp"));Make(nv,Path.GetFileName(replaced));
        string newSide=Make(dx,Path.GetFileName(db3)+"-wal",1);
        string newlyFound=Make(nv,"aaaaaaaaaaaaaaaa.nvph");
        var stopped=new CancellationTokenSource();stopped.Cancel();
        Check(Actions.Clear(a,stale,ActionType.Basic,stopped.Token,null).Cancelled && File.Exists(good),"cancellation before delete");
        Outcome done;
        using(var handle=new FileStream(busy,FileMode.Open,FileAccess.Read,FileShare.None)){
            done=Delete(a,stale,ActionType.Basic);
        }
        Console.WriteLine("basic removed="+done.Removed+" skipped="+done.Skipped);
        Check(!File.Exists(good) && !File.Exists(bin)&&!File.Exists(toc)&&!File.Exists(log),"real handle deletion on isolated fixture");
        Check(!File.Exists(db)&&!File.Exists(wal)&&!File.Exists(shm)&&File.Exists(db2)&&File.Exists(wal2),"remove only stale complete database family");
        Check(!File.Exists(amdold)&&!File.Exists(amdold2)&&!File.Exists(vk)&&File.Exists(amdnew)&&File.Exists(amdstill)&&File.Exists(amdother),"AMD group retention");
        Check(File.Exists(db3)&&File.Exists(newSide),"new sidecar blocks deletion");
        Check(!File.Exists(webIndex)&&!File.Exists(webFile)&&File.Exists(cookie),"basic web cleanup retains cookies");
        Check(File.Exists(edited)&&File.Exists(replaced)&&File.Exists(busy)&&File.Exists(newlyFound),"replaced, modified, locked and newly discovered files survive");
        Check(new[]{wrong,recent,readOnly,link,protectedFile,touch,cc,lone,crash,dvip,setup,large,project,driver,vid,tempPic,tempDoc,tempOther}.All(File.Exists),"all protected files remain intact");
        Check(Delete(a,new[]{a.Data[Area.Reports].Items[0],a.Data[Area.Resolve].Items[0]},ActionType.Review).Removed==0,"no bulk deletion across review groups");
        Check(Delete(a,a.Data[Area.Reports].Items,ActionType.Review).Removed==1&&!File.Exists(crash)&&File.Exists(dvip),"review only touches chosen batch");
        Check(Delete(a,a.Data[Area.Reports].Items,ActionType.Review).Removed==0,"stale confirmation is harmless");
        RecycleGuard.StopBeforeDelete=true;
        using(var handle=new FileStream(large,FileMode.Open,FileAccess.Read,FileShare.None)){
            Check(NativeShell.Recycle(GetDesktopWindow(),a,a.Data[Area.Downloads].Items)==0 && RecycleGuard.PreAccepted==0,"busy personal file never queued");
        }
        int recycled=NativeShell.Recycle(GetDesktopWindow(),a,a.Data[Area.Downloads].Items);
        Console.WriteLine("shell dry-run flags="+RecycleGuard.PreFlags+" accepted="+RecycleGuard.PreAccepted);
        Check(recycled==0&&File.Exists(large),"dry-run shell guard cancels before touching recycle bin");
        Check(RecycleGuard.PreAccepted>0 && (RecycleGuard.PreFlags&128)!=0,"Windows shell offers recoverable deletion");
            Check(typeof(NativeShell).GetMethod("Empty")==null&&!BinStore.Apply(IntPtr.Zero,a.Disk,new List<BinEntry>(),false).Invoked,"no whole-bin fallback and no request without a window");
        Console.WriteLine("PASS "+passed+" checks");
        return 0;
      }catch(Exception ex){Console.Error.WriteLine(ex.ToString());return 1;}
      finally {CleanTest(Scanner.testBase);}
    }
  }
}

