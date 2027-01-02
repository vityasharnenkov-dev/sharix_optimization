// checks for drivers, core reservation and measurements; installs nothing
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Sharix
{
    public static class SelfTest2
    {
        public static int Run(string file, string part, string[] more)
        {
            Journal.Off = true; Safety.Off = true; var o = new StringBuilder(); int bad = 0; Action<string, bool> ck = (n, ok) => { o.AppendLine((ok ? "PASS " : "FAIL ") + n); if (!ok) bad++; };
            try { if (part == "net") Internet(ck, o); else if (part == "lat") Latency(ck, o); else if (part == "cores") Reserve(ck, o); else if (part == "tune") TuneTest.Run(ck, o); else if (part == "apps") AppsTest.Run(ck, o); else if (part == "care") CareTest.Run(ck, o); else if (part == "manage") ManageTest.Run(ck, o); else if (part == "online") OnlineTest.Run(ck, o); else if (part == "drvsetup") DrvSetupTest.Run(ck, o); else if (part == "drvclean") DrvCleanTest.Run(ck, o); else if (part == "amd") AmdTest.Run(ck, o); else if (part == "clock") ClockTest.Run(ck, o); else if (part == "fastalt") FastAltTest.Run(ck); else if (part == "scale") ScaleTest.Run(ck); else if (part == "batch") BatchTest.Run(ck, o); else if (part == "nic") NicTest.Run(ck, o); else if (part == "update") UpdateTest.Run(ck, o); else if (part == "ready") ReadyTest.Run(ck, o); else if (part == "disks") DiskTest.Run(ck, o); else if (part == "peri") PeriTest.Run(ck, o); else if (part == "ratings") RatingsTest.Run(ck, o); else if (part == "cs2set") Cs2SetTest.Run(ck, o); else if (part == "advice") AdviceTest.Run(ck, o); else if (part == "vbs") VbsTest.Run(ck, o); else if (part == "install") InstallTest.Run(ck, o); else if (part == "safety") SafetyTest.Run(ck, o); else if (part == "coretest") CoreCheck.Logic(ck, o); else if (part == "corereal" && more.Length > 0) CoreCheck.Real(more, ck, o); else if (part == "stress") StressTest.Run("cpu", ck, o); else if (part == "gpu") StressTest.Run("gpu", ck, o); else if (part == "drv") Drivers(ck, o); else if (part != null && File.Exists(part)) Package(ck, o, part); else ck("part", false); }
            catch (Exception e) { ck("exception: " + e, false); }
            File.WriteAllText(file, o.ToString(), Encoding.UTF8); return bad;
        }
        static void Drivers(Action<string, bool> ck, StringBuilder o)
        {
            ck("version format", Drv.Short("32.0.16.1714") == "617.14"); ck("foreign host refused", !Drv.Official("https://evil.com/a.exe") && !Drv.Official("https://download.nvidia.com.evil.com/a.exe") && !Drv.Official("http://us.download.nvidia.com/a.exe"));
            o.AppendLine("     gpu " + Drv.Gpu() + " driver " + Drv.Installed());
            var l = Drv.Fetch(Drv.Gpu(), false, 5); ck("list from NVIDIA", l.Count == 5); o.AppendLine("     " + string.Join("; ", l.Select(x => x.Version + " " + x.Date + " " + x.Size)));
            ck("signature: Windows file is not NVIDIA", !Drv.Signed(Path.Combine(Environment.SystemDirectory, "tar.exe")));
            var tmp = Path.Combine(Drv.Dir, "selftest"); Directory.CreateDirectory(tmp);
            try
            {
                var f = Path.Combine(tmp, "x.exe"); var stop = new CancellationTokenSource(); long got = 0;
                try { Drv.Download(l[0].Url, f, stop.Token, (h, t) => { got = h; if (h > 5 << 20) stop.Cancel(); }); ck("cancel works", false); } catch (OperationCanceledException) { ck("cancel works", !File.Exists(f)); }
                long part = new FileInfo(f + ".part").Length, first = -1; stop = new CancellationTokenSource();
                try { Drv.Download(l[0].Url, f, stop.Token, (h, t) => { if (first < 0) first = h; if (h > part + (3 << 20)) stop.Cancel(); }); } catch (OperationCanceledException) { }
                ck("download resumes", first > part && first <= part + (1 << 18)); ck("cut file has no valid signature", !Drv.Signed(f + ".part"));
            }
            finally { Directory.Delete(tmp, true); }
        }
        // unpacks a real NVIDIA package, checks what would be installed, deletes the copy; setup is never started
        static void Package(Action<string, bool> ck, StringBuilder o, string file)
        {
            ck("real package signature", Drv.Signed(file)); var to = Path.Combine(Drv.Dir, "selftest-unpack");
            try
            {
                Drv.Unpack(file, to, new Drv.Parts()); var top = Directory.GetFileSystemEntries(to).Select(Path.GetFileName).ToList(); o.AppendLine("     " + string.Join(" ", top));
                ck("needed parts present", new[] { "Display.Driver", "NVI2", "NvCpl", "HDAudio", "PhysX", "setup.exe", "setup.cfg", "NvApp" }.All(top.Contains)); ck("extras left out", !top.Contains("ShadowPlay") && !top.Contains("NvTelemetry") && !top.Contains("NvBackend"));
                ck("NVIDIA App itself left out, licences kept", Directory.GetFiles(Path.Combine(to, "NvApp"), "*.nvi").Length == 0 && Directory.Exists(Path.Combine(to, @"NvApp\Unified_EULA")) && Directory.Exists(Path.Combine(to, @"NvApp\PrivacyPolicy")) && Directory.GetFiles(Path.Combine(to, "NvApp"), "FunctionalConsent_*").Length > 0);
            }
            finally { if (Directory.Exists(to)) Directory.Delete(to, true); }
        }
        static void Reserve(Action<string, bool> ck, StringBuilder o)
        {
            string t = Cores.Task, k = Cores.Key; Cores.Task = "SharixCoresSelfTest"; Cores.Key = "CoresSelfTest"; ck("nothing reserved before", CpuSets.Reserved() == 0);
            try
            {
                Cores.On(4, new[] { "PING.EXE" }); ck("task enabled, 4 cores", Cores.Background() == 4); Thread.Sleep(2500); ck("idle: nothing reserved", CpuSets.Reserved() == 0);
                using (var p = Process.Start(new ProcessStartInfo("ping.exe", "-n 8 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                { Thread.Sleep(4000); ulong m = CpuSets.Reserved(); ck("reserved while the game runs: " + m.ToString("X"), m == (CpuSets.Full & ~((1UL << (4 * Hw.PerCore)) - 1))); p.WaitForExit(); }
                Thread.Sleep(3500); ck("released after the game", CpuSets.Reserved() == 0);
                using (var p = Process.Start(new ProcessStartInfo("ping.exe", "-n 8 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                { Thread.Sleep(4000); ck("reserved again", CpuSets.Reserved() != 0); Cores.Off(); ck("turning off in game releases", CpuSets.Reserved() == 0); p.WaitForExit(); }
                if (Cores.GamePossible)
                {
                    Cores.OnGame(new[] { "PING.EXE" }); ck("game only: remembered", Cores.GameOnly); using (var p = Process.Start(new ProcessStartInfo("ping.exe", "-n 6 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) { Thread.Sleep(3500); ck("game only: the game has its cores, nobody is limited", CpuSets.Of(p.Id) == CpuSets.OneEach(Hw.Cores, Hw.PerCore) && CpuSets.Reserved() == 0); p.WaitForExit(); } Cores.On(4, new[] { "PING.EXE" }); ck("game only: the reserve replaces it", !Cores.GameOnly && Cores.Background() == 4); Cores.Off();
                }
                ck("task and helper gone", TimerTask.Xml(Cores.Task) == "" && Process.GetProcessesByName("SharixCores").Length == 0);
            }
            finally { Cores.Off(); Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\SharixOptimization\CoresSelfTest", false); Cores.Task = t; Cores.Key = k; }
        }
        static void Latency(Action<string, bool> ck, StringBuilder o)
        {
            var d = Lat.Drivers(15); ck("driver trace", d.Count > 3); ck("driver names known", d.Count(x => x.Name.EndsWith(".sys") || x.Name.EndsWith(".exe") || x.Name.EndsWith(".dll")) >= d.Count - 1);
            foreach (var x in d.Take(12)) o.AppendLine("     " + x.Name + " n=" + x.Count + " max=" + x.Max.ToString("0.0") + "us avg=" + (x.Sum / x.Count).ToString("0.00") + " load=" + (x.Sum / 15e6 * 100).ToString("0.000") + "%");
            var s = Lat.Stalls(1000); ck("stalls", s.All(x => x > 0)); o.AppendLine("     stalls us " + string.Join(" ", s.Select(x => x.ToString("0"))));
            var z = Lat.Sleep1(800); ck("sleep", z[0] >= 0.9 && z[0] < 20); double ram = Lat.Memory(128 << 20), l3 = Lat.Memory(8 << 20); ck("ram slower than L3", ram > 40 && ram < 300 && l3 < ram && l3 > 3); o.AppendLine("     sleep " + z[0].ToString("0.00") + "/" + z[1].ToString("0.00") + " ram " + ram.ToString("0.0") + " l3 " + l3.ToString("0.0"));
        }
        static void Internet(Action<string, bool> ck, StringBuilder o)
        {
            Func<PingStat, string> f = p => p.Avg.ToString("0.0") + "ms jit " + p.Jitter.ToString("0.0") + " max " + p.Max + " loss " + p.Loss.ToString("0.0") + "%";
            var idle = Task.Run(() => Net.Ping("1.1.1.1", 30, 60, null)).Result; ck("ping", idle.Ok); o.AppendLine("     idle " + f(idle) + " gw " + Net.Gateway() + " dns " + Net.SystemDns());
            var d = Task.Run(() => Net.Load(false, 4)).Result; ck("download speed", d.Mbps > 1); o.AppendLine("     down " + d.Mbps.ToString("0") + " loaded " + f(d.Loaded));
            var u = Task.Run(() => Net.Load(true, 4)).Result; ck("upload speed", u.Mbps > 1); o.AppendLine("     up " + u.Mbps.ToString("0") + " loaded " + f(u.Loaded));
            var c = Task.Run(() => Net.Cs2Regions()).Result; ck("cs2 regions", c.Count > 5); foreach (var x in c.Take(5)) o.AppendLine("     " + x.Name + " " + f(x.P));
            foreach (var s in new[] { Net.SystemDns(), "1.1.1.1", "8.8.8.8" }) o.AppendLine("     dns " + s + " " + Net.Dns(s).ToString("0.0")); ck("dns", Net.Dns("1.1.1.1") > 0); ck("silent dns = -1", Net.Dns("192.0.2.1") == -1);
        }
    }
}