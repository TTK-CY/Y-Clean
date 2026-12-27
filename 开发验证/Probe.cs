using System;
using System.Threading;
using System.Diagnostics;
using System.Linq;
namespace ClearDrive {
    class Probe {
        [STAThread] static void Main(){
            var timer=Stopwatch.StartNew();
            var disk=new DiskLayout();
            var r=new Scanner(disk,7,CancellationToken.None).Run();
            Console.WriteLine("Supported {0}; Low {1}; Local {2}; Temp {3}; Disk {4} / {5}",disk.Supported,disk.Low!=null,disk.Local!=null,disk.Temp!=null,Format.Size(r.Free),Format.Size(r.Total));
            foreach(var s in r.Data.Values)Console.WriteLine("{0,-14} sources={1,2} count={2,4} size={3,10} held={4,10} busy={5} partial={6}",s.Id,s.Locations.Count,s.Count,Format.Size(s.Bytes),Format.Size(s.Kept),s.Busy,s.Partial);
            Console.WriteLine("Read only {0}ms",timer.ElapsedMilliseconds);
        }
    }
}

