// The full cleanup on pretend folders and a pretend registry key, and the whole installation with it on a pretend PC. Nothing of the real driver is changed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace Sharix
{
    class FakeCleaner : Cleaner
    {
        public Dictionary<string, string> Store = new Dictionary<string, string>(); public HashSet<string> Alive = new HashSet<string>(); public bool Stubborn;
        protected override string Location(string oem) { string v; return Store.TryGetValue(oem, out v) ? v : null; }
        protected override bool Running(string n) { return Alive.Contains(n); } protected override void StopService(string n) { if (!Stubborn) Alive.Remove(n); }
    }
    public static class DrvCleanTest
    {
        const string Key = @"Software\SharixTest\clean", Corp = @"NVIDIA Corporation\", Hash = "_amd64_0123456789abcdef", Hash2 = "_amd64_fedcba9876543210", G = ".{27BEA595-91CA-451B-91E5-E4E0DC13122C}", Card = @"PCI\VEN_10DE&DEV_2489\4&1", Un = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Cleaner.Guid + "_";
        const string Inf = "[Version]\r\nClassGuid={4D36E968-E325-11CE-BFC1-08002BE10318}\r\nProvider=%NVIDIA%\r\nDriverVer=11/02/2026, 32.0.16.1714\r\n[Strings]\r\nNVIDIA=\"NVIDIA\"\r\n";
        static string root; static FakeCleaner c; static List<string> ran;
        static void F(string p) { p = Path.Combine(root, p); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, "x"); }
        static void K(string p, string name, object v) { using (var k = Registry.CurrentUser.CreateSubKey(Key + "\\" + p)) if (name != null) k.SetValue(name, v); }
        static bool Has(string p) { p = Path.Combine(root, p); return File.Exists(p) || Directory.Exists(p); } static bool HasK(string p) { using (var k = Registry.CurrentUser.OpenSubKey(Key + "\\" + p)) return k != null; }
        static void Junction(string link, string to) { using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + to + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); } }
        static void Fresh()
        {
            Drop(); root = Path.Combine(Path.GetTempPath(), "sharix-clean-" + System.Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); root = new DirectoryInfo(root).FullName; ran = new List<string>();
            c = new FakeCleaner { Pf = Path.Combine(root, "pf"), X86 = Path.Combine(root, "x86"), Data = Path.Combine(root, "data"), Win = Path.Combine(root, "win"), Profiles = new List<string> { Path.Combine(root, @"users\one") }, Hive = RegistryHive.CurrentUser, Prefix = Key + "\\", UserPrefix = Key + @"\user\" }; c.Exec = (e, a, m) => { ran.Add(e + " " + a); return 0; };
            string repo = @"win\System32\DriverStore\FileRepository\";
            // the driver that is installed, a stale folder without an .inf, a chipset driver, another maker
            F(repo + "nv_dispi.inf" + Hash + @"\nv_dispi.inf"); F(repo + "nv_dispi.inf" + Hash2 + @"\nvwgf2umx.dll"); F(repo + "nvraid.inf" + Hash + @"\nvraid.sys"); F(repo + "nvdimm.inf" + Hash + @"\nvdimm.sys"); F(repo + "u0399.inf" + Hash + @"\x.dll");
            F(@"win\INF\oem6.inf"); File.WriteAllText(Path.Combine(root, @"win\INF\oem6.inf"), Inf); F(@"win\INF\oem7.inf"); File.WriteAllText(Path.Combine(root, @"win\INF\oem7.inf"), Inf.Replace("4D36E968", "36FC9E60")); F(@"win\INF\oem8.inf"); File.WriteAllText(Path.Combine(root, @"win\INF\oem8.inf"), Inf.Replace("4D36E968", "4D36E972"));
            c.Store["oem6.inf"] = Path.Combine(root, repo + "nv_dispi.inf" + Hash); c.Store["oem7.inf"] = Path.Combine(root, repo + "nvppc.inf" + Hash); c.Store["oem8.inf"] = Path.Combine(root, repo + "nvnetfd.inf" + Hash);
            F(@"pf\" + Corp + @"Installer2\Display.Driver" + G + @"\a.dll"); F(@"pf\" + Corp + @"Installer2\Display.PhysX" + G + @"\a.dll"); F(@"pf\" + Corp + @"Installer2\installer" + G + @"\a.dll"); F(@"pf\" + Corp + @"Installer2\InstallerCore\NVI2.DLL"); F(@"x86\" + Corp + @"PhysX\Common\PhysXLoader.dll"); F(@"pf\" + Corp + @"NVIDIA App\app.exe"); F(@"pf\" + Corp + @"NvContainer\nvcontainer.exe");
            F(@"data\" + Corp + @"Drs\nvdrsdb0.bin"); F(@"data\NVIDIA\NVDisplay.ContainerLocalSystem.log_backup1"); F(@"data\NVIDIA\mine.log"); F(@"users\one\AppData\Local\NVIDIA\DXCache\a.nvph"); F(@"users\one\AppData\LocalLow\NVIDIA\DXCache\b.nvph"); F(@"users\one\Videos\NVIDIA\Counter-strike 2\clip.mp4"); F(@"users\one\AppData\Local\" + Corp + @"ShadowPlay\log.txt");
            foreach (var n in new[] { "nvapi64.dll", "nvcuda.dll", "OpenCL.dll", "vulkan-1.dll", @"drivers\nvraid.sys", "nvraid.dll" }) F(@"win\System32\" + n); F(@"win\System32\drivers\" + Corp + @"Drs\nvdrsdb.bin"); F(@"win\System32\Tasks\NvTmRep_CrashReport1_" + Cleaner.Guid); F(@"win\System32\Tasks\NvTmRep"); F(@"win\System32\Tasks\SharixTimer");
            // what has to stay
            F(@"pf\Sharix Optimization\Drivers\617.14-desktop.exe"); F(@"pf\Sharix Optimization\Drivers\setup\old\1\nv_dispi.inf"); F(@"pf\NVIDIA GPU Computing Toolkit\CUDA\nvcc.exe");
            K(@"SYSTEM\CurrentControlSet\Services\nvlddmkm", "ImagePath", @"\SystemRoot\System32\DriverStore\FileRepository\nv_dispi.inf" + Hash + @"\nvlddmkm.sys"); K(@"SYSTEM\CurrentControlSet\Services\NVDisplay.ContainerLocalSystem", "ImagePath", @"C:\WINDOWS\System32\DriverStore\FileRepository\nv_dispi.inf" + Hash + @"\Display.NvContainer\NVDisplay.Container.exe -arg"); K(@"SYSTEM\CurrentControlSet\Services\nvraid", "ImagePath", @"System32\drivers\nvraid.sys"); K(@"SYSTEM\CurrentControlSet\Services\nvvhci", "ImagePath", @"C:\Other\nvvhci.sys");
            K(@"SYSTEM\CurrentControlSet\Enum\" + Card, "ClassGUID", "{4d36e968-e325-11ce-bfc1-08002be10318}"); K(@"SYSTEM\CurrentControlSet\Enum\" + Card, "Driver", @"{4d36e968-e325-11ce-bfc1-08002be10318}\0000"); K(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000", "InfPath", "oem6.inf"); K(@"SYSTEM\CurrentControlSet\Enum\PCI\VEN_10DE&DEV_0057\3&2", "ClassGUID", "{4d36e972-e325-11ce-bfc1-08002be10318}"); K(@"SYSTEM\CurrentControlSet\Enum\PCI\VEN_1002&DEV_1\3&3", "ClassGUID", "{4d36e968-e325-11ce-bfc1-08002be10318}");
            K(@"SOFTWARE\NVIDIA Corporation\Installer2\Cache", "Display.Driver/617.14", "a"); K(@"SOFTWARE\NVIDIA Corporation\Installer2\Cache", "Display.PhysX/9.26", "a"); K(@"SOFTWARE\NVIDIA Corporation\Installer2\Drivers", "OEM6.INF", "Display.Driver/617.14\nC:\\x.inf"); K(@"SOFTWARE\NVIDIA Corporation\Global\NVTweak", "a", 1); K(@"SOFTWARE\WOW6432Node\NVIDIA Corporation\PhysX_SystemSoftware", "a", 1); K(Un + "Display.Driver", "a", 1); K(Un + "Display.PhysX", "a", 1); K(Un + "installer", "a", 1); K(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam", "a", 1); K(@"user\SOFTWARE\NVIDIA Corporation\Global\NVTweak\Devices\1\Color", "a", 1); K(@"user\SOFTWARE\NVIDIA Corporation\Ansel", "a", 1);
        }
        static void Drop()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(Key, false); } catch (Exception) { }
            if (root == null || !Directory.Exists(root)) return; foreach (var d in Directory.GetDirectories(root, "*", SearchOption.TopDirectoryOnly)) Zap(d); try { Directory.Delete(root, true); } catch (Exception) { }
        }
        static void Zap(string d) { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) { Directory.Delete(d, false); return; } foreach (var x in Directory.GetDirectories(d)) Zap(x); }
        static List<string> EraseAll(CleanOptions o) { var bad = new List<string>(); foreach (var i in c.Look(o).Where(x => x.Kind != "package").OrderBy(x => x.Kind == "empty")) { var w = c.Erase(i, o, 1); if (w != null) bad.Add(i.Shown + ": " + w); } return bad; }
        static string Shot() { return string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(x => x).Select(x => x + new FileInfo(x).Length)); }

        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            try { Files(ck, o); } finally { Drop(); root = null; }
            Whole(ck); ck("this PC: the list is read without an error", new Cleaner().Look(new CleanOptions()).Count > 0);
        }
        static void Files(Action<string, bool> ck, StringBuilder o)
        {
            var opt = new CleanOptions(); string repo = @"win\System32\DriverStore\FileRepository\";
            // preview
            Fresh(); string was = Shot(); var l = c.Look(opt); ck("clean: the preview changes nothing", Shot() == was && ran.Count == 0 && HasK(Un + "Display.Driver")); Func<string, string, bool> has = (k, p) => l.Any(i => i.Kind == k && i.Path.EndsWith(p, StringComparison.OrdinalIgnoreCase));
            ck("clean: packages are the display driver and USB-C, not the network card", string.Join(" ", c.Packs(opt)) == "oem6.inf oem7.inf"); ck("clean: USB-C stays when the new package lacks it", string.Join(" ", c.Packs(new CleanOptions { Skip = new List<string> { Cleaner.UsbC } })) == "oem6.inf");
            ck("clean: stale store folder found, the installed one not listed twice", has("store", "nv_dispi.inf" + Hash2) && !has("store", "nv_dispi.inf" + Hash)); ck("clean: nForce and Microsoft store folders left", !l.Any(i => i.Kind == "store" && (i.Path.Contains("nvraid") || i.Path.Contains("nvdimm") || i.Path.Contains("u0399"))));
            ck("clean: only the NVIDIA card among devices", l.Count(i => i.Kind == "device") == 1 && has("device", Card)); ck("clean: services by name and by program", has("kernel", "nvlddmkm") && has("service", "NVDisplay.ContainerLocalSystem") && !has("kernel", "nvraid") && !has("kernel", "nvvhci")); ck("clean: tasks need NVIDIA's own ending", l.Count(i => i.Kind == "task") == 1);
            ck("clean: every found item passes the second check", l.Where(i => i.Kind != "package").All(i => c.Allowed(i, opt)));

            // removal
            var bad = EraseAll(opt); foreach (var b in bad) o.AppendLine("     left " + b); ck("clean: everything from the list is gone", bad.Count == 0 && !Has(@"pf\NVIDIA Corporation") && !Has(@"x86\NVIDIA Corporation") && !Has(@"data\NVIDIA Corporation") && !Has(@"users\one\AppData\Local\NVIDIA") && !Has(repo + "nv_dispi.inf" + Hash2) && !Has(@"win\System32\nvapi64.dll") && !HasK(@"SOFTWARE\NVIDIA Corporation") && !HasK(Un + "Display.Driver") && !HasK(@"SOFTWARE\WOW6432Node\NVIDIA Corporation"));
            ck("clean: kept files", new[] { repo + "nv_dispi.inf" + Hash, repo + "nvraid.inf" + Hash, repo + "nvdimm.inf" + Hash, @"win\System32\OpenCL.dll", @"win\System32\vulkan-1.dll", @"win\System32\drivers\nvraid.sys", @"win\System32\nvraid.dll", @"data\NVIDIA\mine.log", @"users\one\Videos\NVIDIA\Counter-strike 2\clip.mp4", @"pf\Sharix Optimization\Drivers\617.14-desktop.exe", @"pf\Sharix Optimization\Drivers\setup\old\1\nv_dispi.inf", @"pf\NVIDIA GPU Computing Toolkit\CUDA\nvcc.exe", @"win\System32\Tasks\NvTmRep" }.All(Has)); ck("clean: kept registry", HasK(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam") && HasK(@"SYSTEM\CurrentControlSet\Services\nvraid") && HasK(@"user\SOFTWARE\NVIDIA Corporation\Global\NVTweak"));
            ck("clean: commands only for listed things", ran.Count == 4 && ran.All(x => x.Contains("nvlddmkm") || x.Contains("NVDisplay.ContainerLocalSystem") || x.Contains(Card) || x.Contains("CrashReport1_"))); ck("clean: a second run finds no files left", EraseAll(opt).Count == 0 && !c.Look(opt).Any(i => i.Kind == "folder" || i.Kind == "file" || i.Kind == "key")); ck("clean: a missing item is not an error", c.Erase(new CleanItem { Kind = "file", Path = Path.Combine(root, @"win\System32\nvapi64.dll") }, opt, 1) == null);
            var mine = c.LookUser(); ck("clean: settings of the person, by name", mine.Count == 1 && c.Erase(mine[0], opt, 1) == null && !HasK(@"user\SOFTWARE\NVIDIA Corporation\Global\NVTweak") && HasK(@"user\SOFTWARE\NVIDIA Corporation\Ansel"));

            // borders of the list
            Fresh(); string pf = Path.Combine(root, "pf"); Func<string, string, bool> no = (k, p) => !c.Allowed(new CleanItem { Kind = k, Path = p }, opt) && c.Erase(new CleanItem { Kind = k, Path = p }, opt, 1) != null;
            ck("list: whole folders refused", no("folder", Path.Combine(pf, "NVIDIA Corporation")) && no("folder", pf) && no("folder", Path.Combine(root, "win")) && no("folder", Path.Combine(root, @"win\System32")) && no("folder", Path.Combine(root, @"data\NVIDIA")) && no("folder", Path.Combine(root, @"users\one")) && no("folder", @"C:\") && no("folder", ""));
            ck("list: tricks with the address refused", no("folder", Path.Combine(pf, @"NVIDIA Corporation\NVIDIA App\..\..\Sharix Optimization")) && no("folder", Path.Combine(pf, @"NVIDIA Corporation\NVIDIA App\")) && no("folder", pf + "/NVIDIA Corporation/NVIDIA App") && no("store", Path.Combine(root, repo + @"..\nv_dispi.inf" + Hash2)) && no("file", Path.Combine(root, @"data\NVIDIA\mine.log")));
            ck("list: Sharix, CUDA, Broadcast, recordings refused", no("folder", Path.Combine(pf, @"Sharix Optimization\Drivers")) && no("folder", Path.Combine(pf, "NVIDIA GPU Computing Toolkit")) && no("folder", Path.Combine(pf, @"NVIDIA Corporation\NVIDIA Broadcast")) && no("folder", Path.Combine(root, @"users\one\Videos\NVIDIA")) && no("store", Path.Combine(root, repo + "nvraid.inf" + Hash)) && no("store", Path.Combine(root, repo + "nvstor.inf" + Hash)) && no("file", Path.Combine(root, @"win\System32\OpenCL.dll")));
            ck("list: registry, services and tasks refused", no("key", "SOFTWARE") && no("key", @"SOFTWARE\NVIDIA Corporation") && no("key", Un + "CUDAToolkit_12") && no("key", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam") && no("kernel", "nvraid") && no("kernel", "nvstor") && no("service", "Winmgmt") && no("task", "SharixTimer") && no("task", "x\" /f & del") && no("device", "PCI\\A\\1\" /x") && no("userkey", @"SOFTWARE\NVIDIA Corporation") && no("package", "oem1.inf") && no("other", "x") && ran.Count == 0);
            ck("list: the installed driver's folder is never deleted by hand", c.Erase(new CleanItem { Kind = "store", Path = Path.Combine(root, repo + "nv_dispi.inf" + Hash) }, opt, 1) != null && Has(repo + "nv_dispi.inf" + Hash + @"\nv_dispi.inf"));

            // links
            Fresh(); F(@"treasure\gold.txt"); string app = Path.Combine(pf = Path.Combine(root, "pf"), @"NVIDIA Corporation\NVIDIA App"), gold = Path.Combine(root, "treasure"); Junction(Path.Combine(app, "link"), gold); File.SetAttributes(Path.Combine(app, "app.exe"), FileAttributes.ReadOnly);
            ck("link inside: only the link goes", Directory.Exists(Path.Combine(app, "link")) && c.Erase(new CleanItem { Kind = "folder", Path = app }, opt, 1) == null && !Directory.Exists(app) && Has(@"treasure\gold.txt"));
            Junction(app, gold); ck("link instead of the folder: untouched", c.Erase(new CleanItem { Kind = "folder", Path = app }, opt, 1) != null && Has(@"treasure\gold.txt") && Directory.Exists(app)); Directory.Delete(app, false);
            Directory.CreateDirectory(Path.Combine(gold, "DXCache")); F(@"treasure\DXCache\gold.txt"); string nv = Path.Combine(root, @"users\one\AppData\Local\NVIDIA"); Directory.Delete(nv, true); Junction(nv, gold); ck("link above the folder: untouched", c.Erase(new CleanItem { Kind = "folder", Path = Path.Combine(nv, "DXCache") }, opt, 1) != null && Has(@"treasure\DXCache\gold.txt")); EraseAll(opt); ck("links survive the whole cleanup", Has(@"treasure\DXCache\gold.txt") && Has(@"treasure\gold.txt"));
            Directory.Delete(nv, false); string sys = Path.Combine(root, @"win\SysWOW64"); File.WriteAllText(Path.Combine(gold, "nvapi.dll"), "x"); Junction(sys, gold); ck("file behind a link: untouched", c.Erase(new CleanItem { Kind = "file", Path = Path.Combine(sys, "nvapi.dll") }, opt, 1) != null && Has(@"treasure\nvapi.dll")); Directory.Delete(sys, false);

            // busy files, recordings, time
            Fresh(); string one = Path.Combine(root, @"users\one\AppData\Local\NVIDIA\DXCache"); F(@"users\one\AppData\Local\NVIDIA\DXCache\b.nvph"); using (new FileStream(Path.Combine(one, "a.nvph"), FileMode.Open, FileAccess.Read, FileShare.None)) { bad = EraseAll(opt); ck("busy file: reported, the rest is gone", bad.Count == 1 && bad[0].Contains("DXCache") && !File.Exists(Path.Combine(one, "b.nvph")) && !Has(@"pf\NVIDIA Corporation")); }
            Fresh(); using (new FileStream(Path.Combine(root, repo + "nv_dispi.inf" + Hash2 + @"\nvwgf2umx.dll"), FileMode.Open, FileAccess.Read, FileShare.Read)) { F(repo + "nv_dispi.inf" + Hash2 + @"\a.txt"); ck("store folder in use: left whole", EraseAll(opt).Count == 1 && Has(repo + "nv_dispi.inf" + Hash2 + @"\a.txt")); }
            Fresh(); F(@"users\one\AppData\Local\" + Corp + @"ShadowPlay\clip.mp4"); ck("recording inside NVIDIA's folder: folder stays", EraseAll(opt).Count == 1 && Has(@"users\one\AppData\Local\" + Corp + @"ShadowPlay\clip.mp4"));
            Fresh(); ck("no time left: stops and says so", c.Wipe(Path.Combine(root, @"pf\NVIDIA Corporation\NVIDIA App"), DateTime.UtcNow.AddMinutes(-1)) == "не вистачило часу");
            Fresh(); c.Alive.Add("nvlddmkm"); c.Alive.Add("NVDisplay.ContainerLocalSystem"); bad = EraseAll(opt); ck("running kernel driver is not marked for deletion, the container is stopped", bad.Count == 1 && bad[0].StartsWith("nvlddmkm") && !ran.Any(x => x.Contains("delete \"nvlddmkm"))); c.Stubborn = true; c.Alive.Add("NVDisplay.ContainerLocalSystem"); ck("a service that does not stop is left", EraseAll(opt).Count == 2);

            // PhysX and another NVIDIA program stay
            Fresh(); var px = new CleanOptions { KeepPhysX = true }; EraseAll(px); ck("PhysX kept with its uninstaller", Has(@"x86\" + Corp + @"PhysX\Common\PhysXLoader.dll") && Has(@"pf\" + Corp + @"Installer2\InstallerCore\NVI2.DLL") && Has(@"pf\" + Corp + @"Installer2\Display.PhysX" + G) && !Has(@"pf\" + Corp + @"Installer2\Display.Driver" + G) && HasK(Un + "Display.PhysX") && !HasK(Un + "Display.Driver")); using (var k = Registry.CurrentUser.OpenSubKey(Key + @"\SOFTWARE\NVIDIA Corporation\Installer2\Cache")) ck("only the driver leaves the installer's list", string.Join(" ", k.GetValueNames()) == "Display.PhysX/9.26");
            Fresh(); F(@"pf\" + Corp + @"NVIDIA Broadcast\b.exe"); F(@"pf\" + Corp + @"Installer2\NvBroadcast" + G + @"\a.dll"); EraseAll(opt); ck("Broadcast and what it shares stay", Has(@"pf\" + Corp + @"NVIDIA Broadcast\b.exe") && Has(@"pf\" + Corp + @"NvContainer\nvcontainer.exe") && Has(@"pf\" + Corp + @"Installer2\InstallerCore\NVI2.DLL") && Has(@"pf\" + Corp + @"Installer2\NvBroadcast" + G) && !Has(@"pf\" + Corp + "NVIDIA App") && !Has(@"pf\" + Corp + @"Installer2\Display.Driver" + G));
            ck("package folder of USB-C found", Drv.FolderOf(new[] { "setup.exe", "Display.Driver/nv_dispi.inf", "PPC/nvppc.inf" }, Cleaner.UsbC) == "PPC" && Drv.FolderOf(new[] { "Display.Driver/nv_dispi.inf" }, Cleaner.UsbC) == null && Drv.FolderOf(new[] { "PPC/nvppc.inf" }, null) == null);
            ck("service program check", Cleaner.OurImage(@"""C:\Program Files\NVIDIA Corporation\NvContainer\nvcontainer.exe"" -s") && !Cleaner.OurImage(@"C:\Program Files\NVIDIA Corporation\..\x.exe") && !Cleaner.OurImage(@"C:\Temp\NVIDIA Corporation\x.exe") && !Cleaner.OurImage(@"System32\drivers\nvstor.sys") && !Cleaner.OurImage(""));
        }

        // ---- the whole installation with the cleanup
        static FakePc Ready() { var f = new FakePc { Code = 0 }; f.R[DrvSetup.Search + "|SearchOrderConfig"] = 1; f.Things = Sample(); DrvSetup.Arm(f, new SetupState { Version = "617.14", Old = "610.47", Tweaks = true, Full = true }); f.Did.Clear(); f.Ops = 0; return f; }
        static bool Normal(FakePc f) { f.On = true; return !f.Armed && Engine.Same(f.Read(DrvSetup.Search, "SearchOrderConfig"), 1); }
        static void Whole(Action<string, bool> ck)
        {
            var f = Ready(); int loops = f.PowerOn(); var s = DrvSetup.Load(f); Func<string, int> at = x => f.Did.FindIndex(y => y.Contains(x));
            ck("full: installed, one restart", s.Phase == "done" && f.Driver == "617.14" && loops == 1 && Normal(f)); ck("full: order is packages, leftovers, search for the card, installer", at("/delete-driver") > at("quiet") && at("erase") > at("/delete-driver") && at("/scan-devices") > at("erase device") && at("setup.exe") > at("/scan-devices") && f.Did.FindLastIndex(x => x.StartsWith("erase")) < at("setup.exe")); ck("full: Windows Update is held before the first removal", at("SearchOrderConfig=0") < at("/delete-driver") && at("SearchOrderConfig=0") >= 0);
            ck("full: everything reported", s.Kept.Count == 0 && s.Gone.Count == Sample().Count(i => i.Group != null) && f.Things.Count(i => i.Group != null) == 0 && DrvSetup.Report(s, f.Driver).Contains("лишилось 0"));
            f = Ready(); f.NoErase = "nvapi64"; f.PowerOn(); s = DrvSetup.Load(f); ck("full: one leftover does not stop the installation", s.Phase == "done" && s.Kept.Count == 1 && s.Kept[0].Contains("nvapi64") && Normal(f)); f = Ready(); f.EraseThrows = true; f.PowerOn(); s = DrvSetup.Load(f); ck("full: errors on every leftover do not stop it either", s.Phase == "done" && s.Kept.Count > 5); f = Ready(); f.LookThrows = true; f.PowerOn(); ck("full: no list, still installed", DrvSetup.Load(f).Phase == "done" && !f.Did.Any(x => x.StartsWith("erase")));
            f = Ready(); f.Code = 3010; f.PowerOn(); s = DrvSetup.Load(f); ck("full: the card is not taken out while Windows waits for a restart", s.Phase == "done" && !f.Did.Any(x => x.StartsWith("erase device")) && s.Kept.Count(x => x.StartsWith(Cleaner.GDev)) == 1);
            f = Ready(); f.Slow = 2; f.PowerOn(); s = DrvSetup.Load(f); ck("full: slow cleanup stops in time for the installer", s.Phase == "done" && s.Kept.Any(x => x.Contains("не вистачило часу")) && f.Worst < DrvSetup.CleanUntil + 10);
            f = Ready(); f.Lost = true; f.PowerOn(); s = DrvSetup.Load(f); ck("full: card not found again: installer never runs, the old driver is tried", !f.Did.Any(x => x.Contains("setup.exe")) && f.Did.Any(x => x.Contains("/add-driver")) && Normal(f) && DrvSetup.Bad(s));
            f = Ready(); f.SetupCode = 5; f.PowerOn(); s = DrvSetup.Load(f); ck("full: rollback after the cleanup", s.Phase == "restored" && f.Driver == "610.47" && f.SettingsRuns == 1 && Normal(f) && s.Gone.Count > 5); f = Ready(); f.Hang = true; f.PowerOn(); ck("full: time limit, then rollback", DrvSetup.Load(f).Phase == "restored" && f.Driver == "610.47" && f.Worst < DrvSetup.Limit);
            f = Ready(); f.OldWhy = "неповна"; ck("full: bad copy of the old driver: nothing touched", f.PowerOn() == 0 && f.Changes == 0 && f.Things.Count == Sample().Count && DrvSetup.Load(f).Phase == "refused" && Normal(f)); f = new FakePc { OldWhy = "неповна" }; bool no = false; try { DrvSetup.Arm(f, new SetupState { Version = "617.14", Old = "610.47", Full = true }); } catch (Exception) { no = true; } ck("full: bad copy refused before the restart", no && !f.Armed);

            f = Ready(); f.PowerOn(); int all = f.Ops; bool start = true, told = true, back = true, search = true; for (int i = 0; i < all; i++) { f = Ready(); f.CutAt = i; loops = f.PowerOn(); if (f.Armed || loops > 2) start = false; f.On = true; s = DrvSetup.Recover(f, false); if (s == null || s.Phase == "running" || s.Phase == "armed") told = false; if (!Normal(f)) search = false; if (f.Changes > 0) { f.CutAt = -1; DrvSetup.Back(f, s, f.Clock + 60); if (f.Driver != "610.47") back = false; } }
            ck("full: power cut at each of " + all + " actions: normal start, reported, Windows Update back", start && told && search && all > 25); ck("full: after any of those cuts the old driver can be put back", back);
            f = new FakePc { Things = Sample() }; f.R[DrvSetup.Search + "|SearchOrderConfig"] = 1; f.FilesWhy = f.OldWhy = "none"; DrvSetup.Arm(f, new SetupState { Rehearsal = true, Full = true, Version = "r", Old = "610.47" }); f.Did.Clear(); f.PowerOn(); ck("rehearsal with the full cleanup on: nothing erased or stopped", DrvSetup.Load(f).Phase == "rehearsed" && f.Changes == 0 && f.Things.Count == Sample().Count && !f.Did.Any(x => x.StartsWith("erase") || x == "quiet"));
            f = new FakePc { Things = Sample() }; f.R[DrvSetup.Search + "|SearchOrderConfig"] = 1; DrvSetup.Arm(f, new SetupState { Version = "617.14", Old = "610.47" }); f.Did.Clear(); f.PowerOn(); ck("switched off: only the packages, as before", DrvSetup.Load(f).Phase == "done" && f.Things.Count(i => i.Kind != "package") == Sample().Count(i => i.Kind != "package") && DrvSetup.Load(f).Gone == null);
            string ask = Shell.SetupAsk("617.14", "610.47", "драйвер", true, "x", false, true, true); ck("question names what is reset and NVIDIA App", ask.Contains("профілі ігор") && ask.Contains("власні роздільності") && ask.Contains("NVIDIA App стане наново") && Msg.Verb(ask) == "Перезапустити" && !Shell.SetupAsk("617.14", "610.47", "драйвер", true, "x", false).Contains("Повне очищення"));
        }

        // ---- samples for the tests and the pictures
        public static List<CleanItem> Sample()
        {
            Func<string, string, string, int, CleanItem> n = (k, g, p, mb) => new CleanItem { Kind = k, Group = g, Path = p, Bytes = (long)mb << 20 };
            return new List<CleanItem> { n("package", Cleaner.GStore, "oem6.inf", 2600), n("store", Cleaner.GStore, @"C:\Windows\System32\DriverStore\FileRepository\nv_dispi.inf" + Hash2, 254), n("device", Cleaner.GDev, Card, 0), n("service", Cleaner.GSvc, "NVDisplay.ContainerLocalSystem", 0), n("kernel", Cleaner.GSvc, "nvlddmkm", 0), n("folder", Cleaner.GProg, @"C:\Program Files\NVIDIA Corporation\Installer2\InstallerCore", 12), n("folder", Cleaner.GPhys, @"C:\Program Files (x86)\NVIDIA Corporation\PhysX", 140), n("file", Cleaner.GFile, @"C:\Windows\System32\nvapi64.dll", 1), n("folder", Cleaner.GCache, @"C:\Users\User\AppData\Local\NVIDIA\DXCache", 800), n("folder", Cleaner.GSet, @"C:\ProgramData\NVIDIA Corporation\Drs", 4), n("key", Cleaner.GReg, @"SOFTWARE\NVIDIA Corporation\Installer2", 0), new CleanItem { Kind = "empty" } };
        }
        public static SetupState SampleDone() { return new SetupState { Full = true, Gone = Sample().Where(i => i.Group != null).Skip(2).Select(i => i.Group + ": " + i.Shown).ToList(), Kept = new List<string> { Cleaner.GStore + @": C:\Windows\System32\DriverStore\FileRepository\nv_dispi.inf" + Hash2 + " (файли ще в роботі)" } }; }

        // --cleanlook <file>: what would be removed on this PC. Reads only
        public static int Look(string file)
        {
            var o = new StringBuilder(); var c = new Cleaner { Log = s => o.AppendLine("! " + s), Exec = (e, a, m) => { throw new InvalidOperationException("the preview runs nothing"); } }; var w = Stopwatch.StartNew(); var l = c.Look(new CleanOptions()); l.AddRange(c.LookUser());
            o.AppendLine(Cleaner.Totals(l)).AppendLine().AppendLine(Cleaner.List(l, c.Kept(new CleanOptions()))).AppendLine().AppendLine("items " + l.Count(i => i.Group != null) + ", not allowed " + l.Count(i => i.Kind != "package" && !c.Allowed(i, new CleanOptions())) + ", usb-c " + c.HasUsbC() + ", ms " + w.ElapsedMilliseconds); File.WriteAllText(file, o.ToString(), Encoding.UTF8); return 0;
        }
    }
}
