// Full cleanup of the old NVIDIA driver before the new one is installed.
// Everything that may be removed is named here exactly. Sources: the uninstall steps in NVIDIA's own DisplayDriver.nvi, the file lists and services in nv_dispi.inf,
// the package names in NVIDIA's setup.cfg. Nothing is ever chosen by "contains nvidia": what is not in these lists stays.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Sharix
{
    public class CleanItem
    {
        // package (removed by pnputil), service, task, device, kernel, store, folder, file, key, value, userkey, empty
        public string Kind { get; set; } public string Group { get; set; } public string Path { get; set; } public string Name { get; set; } public long Bytes { get; set; } public string Title { get; set; }
        public string Shown { get { return Title ?? (Path + (Kind == "value" ? " → " + Name : "")); } }
        public string Id { get { return (Kind + "|" + Path + "|" + Name).ToLowerInvariant(); } }
    }
    public class CleanOptions { public bool KeepPhysX; public List<string> Skip = new List<string>(); }

    public class Cleaner
    {
        public const string Guid = "{B2FE1952-0186-46C3-BAEC-A80AA35AC5B8}", Corp = "NVIDIA Corporation";
        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        public const string GStore = "Драйвер у сховищі Windows", GDev = "Пристрої", GSvc = "Служби й завдання", GProg = "Програми й компоненти NVIDIA", GPhys = "PhysX", GApp = "NVIDIA App і GeForce Experience", GFile = "Файли драйвера в Windows", GCache = "Кеш шейдерів", GSet = "Налаштування, профілі ігор і журнали", GReg = "Записи реєстру";

        // ---- places; the tests point them at a temporary folder and a temporary registry key
        public string Pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), X86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        public List<string> Profiles; public RegistryHive Hive = RegistryHive.LocalMachine; public string Prefix = "", UserPrefix = "";
        public Action<string> Log = s => { }; public Func<string, string, double, int> Exec;
        string Sys { get { return Path.Combine(Win, "System32"); } } string Repo { get { return Path.Combine(Sys, @"DriverStore\FileRepository"); } }

        // ---- the allow-list
        static string[] L(string s) { return s.Split('|'); }
        // original names of the packages in the driver store. Display drivers of laptop makers have other names, so those are recognised by their contents (SetupPc.OurInf)
        static readonly string[] Display = L("nv_dispi.inf|nv_dispig.inf|nv_disp.inf|nv_dispsi.inf|nv_dispwi.inf|nvhda.inf"), Extra = L("nvvad.inf|nvvhci.inf|nvmoduletracker.inf|nvswcfilter.inf|nvppc.inf");
        public const string UsbC = "nvppc.inf";                                      // hardware: removed only when the new package brings it again
        // packages of the NVIDIA installer, without the "{guid}" part
        static readonly string[] PkDriver = L("Display.Driver|Display.ControlPanel|Display.Optimus|Display.NVIRUSB|Display.3DVision|Display.Update|Display.NVWMI|HDAudio.Driver|NVDisplayContainer|USBC|Ansel"),
            PkApp = L("Display.NvApp|Display.NvApp.MessageBus|Display.NvApp.NvBackend|Display.NvApp.NvCPL|Display.GFExperience|GFExperience|GFExperience.NvStreamSrv|ShadowPlay|VirtualAudio.Driver|NvvHci|NvModuleTracker|NvModuleTracker.Driver|ShieldWirelessController|FrameViewSdk|NvDLISR|NvBackend|Update.Core|NvNodejs|NvAbHub|NvCamera"),
            PkShared = L("NvContainer|NvContainer.LocalSystem|NvContainer.NetworkService|NvContainer.Session|NvContainer.User|NvPlugin.Watchdog|NvTelemetry|MSVCRuntime2017|MSVCRuntime2019"), PkPhysX = L("Display.PhysX");
        // folders inside "Program Files\NVIDIA Corporation", both 64 and 32 bit
        static readonly string[] DirDriver = L("Display|Control Panel Client|coprocmanager|Display.NvContainer|NvFBC|NvTopps|NvProfileUpdater|3D Vision"), DirApp = L("NVIDIA App|NVIDIA GeForce Experience|ShadowPlay|NvBackend|NvNode|NvDLISR|NvDriverUpdateCheck|NvStreamSrv|Update Core|NvVAD|NvVHCI|Ansel|FrameViewSDK"), DirShared = L("NvContainer|NvTelemetry");
        static readonly string[] DataSet = L("DisplayDriverRAS|Drs|GameSessionTelemetry|NvProfileUpdaterPlugin|nvtopps|umdlogs|NvDriverUpdateCheck"), DataApp = L("NVIDIA App|GeForce Experience|ShadowPlay|NvBackend|NvNode|NvStreamSrv"), DataShared = L("NvContainer|NvTelemetry");
        static readonly string[] Ngx = L("sl_common_0|sl_deepdvc_0|sl_dlss_0|sl_dlss_d_0|sl_dlss_g_0|sl_nis_0|sl_nvperf_0|sl_pcl_0|sl_reflex_0|sl_sdk_0");
        static readonly string[] Caches = { @"AppData\Local\NVIDIA\DXCache", @"AppData\Local\NVIDIA\GLCache", @"AppData\Local\NVIDIA\OptixCache", @"AppData\LocalLow\NVIDIA\DXCache", @"AppData\LocalLow\NVIDIA\GLCache", @"AppData\LocalLow\NVIDIA\PerDriverVersion", @"AppData\Roaming\NVIDIA\GLCache", @"AppData\Roaming\NVIDIA\ComputeCache", @"AppData\Local\NVIDIA Corporation\NV_Cache", @"AppData\Local\Temp\NVIDIA Corporation\NV_Cache" };
        static readonly string[] UserApp = L("NVIDIA App|NVIDIA Overlay|NVIDIA Share|GeForce Experience|NVIDIA GeForce Experience|ShadowPlay|NvBackend|NvNode|NvTmMon|NvTmRep");
        // nv_dispi.inf: nv_system32_copyfiles, nv_nvsmi_copyfiles, nv_cplSetup_copy_nvcpl_dll. OpenCL.dll and vulkan-1*.dll are common loaders, not NVIDIA's own: they stay
        static readonly string[] Files64 = L("nvapi64.dll|nvcpl.dll|nvcuda.dll|nvcudadebugger.dll|nvcuvid.dll|nvEncodeAPI64.dll|NvFBC64.dll|NvIFR64.dll|nvidia-pcc.exe|nvinfo.pb|nvml.dll|nvofapi64.dll|nvopencl64.dll|MCU.exe|nvdebugdump.exe|nvidia-smi.exe|nvdrsdb0.bin|nvdrsdb1.bin|nvdrssel.bin|nvdrswr.lk|nvAppTimestamps"),
            Files32 = L("nvapi.dll|nvcuda.dll|nvcuvid.dll|nvEncodeAPI.dll|NvFBC.dll|NvIFR.dll|nvofapi.dll|nvopencl32.dll");
        static readonly string[] Links = { @"Microsoft\Windows\Start Menu\Programs\NVIDIA Corporation\NVIDIA App.lnk", @"Microsoft\Windows\Start Menu\Programs\NVIDIA Corporation\GeForce Experience.lnk" };
        static readonly string[] SvcDriver = L("NVDisplay.ContainerLocalSystem|NVWMI|nvsvc|nvUpdatusService|Stereo Service"), SvcApp = L("GfExperienceService|NvStreamSvc|NvStreamNetworkSvc|FvSvc"), SvcShared = L("NvContainerLocalSystem|NvContainerNetworkService|NvTelemetryContainer"), SvcKernel = L("nvlddmkm|NVHDA|nvvad_WaveExtensible|nvvhci|NVSWCFilter|NVModuleTracker|NvStreamKms"), SvcUsb = L("UcmCxUcsiNvppc");
        static readonly Regex Task = new Regex(@"^(NvProfileUpdaterDaily|NvProfileUpdaterOnLogon|NvDriverUpdateCheckDaily|NvTmMon|NvTmRep|NvTmRepOnLogon|NvTmRep_CrashReport[1-4]|NvNodeLauncher|NvBatteryBoostCheckOnLogon|NVIDIA GeForce Experience SelfUpdate|NVIDIA App SelfUpdate)_" + Regex.Escape(Guid) + "$", I),
            DataLog = new Regex(@"^(NVDisplay\.ContainerLocalSystem|NVDisplay\.Container|NVDisplayContainerWatchdog|DisplaySessionContainer\d{1,3}|NvcDispCorePlugin|NvContainerLocalSystem|NvContainerNetworkService|NvContainerUser\d{0,3}|nvtopps)\.log(_backup\d{1,2})?$", I), Pack = new Regex(@"^(?<n>[A-Za-z0-9.]+)\.\{[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}\}$", I), StoreDir = new Regex(@"^(?<n>nv[a-z0-9_]+\.inf)_(amd64|arm64)_[0-9a-f]{16}$", I);
        // keys inside SOFTWARE\NVIDIA Corporation, 64 and 32 bit
        static readonly string[] KeyDriver = L(@"Global\CoProcManager|Global\NGXCore|Global\NVTweak|Global\DRSPath|Global\NVSMI|Global\NvCplApi|Global\FTS|NVDisplay.Container|Parameters\Global\DrsPath|Uxd|NVControlPanel2"), KeyApp = L(@"Global\NvApp|Global\GFExperience|Global\ShadowPlay|NvBackend|NvTray|NVIDIA App"), KeyShared = L("NvContainer|NvTelemetry"), KeyPhysX = L("PhysXUpdateLoader|PhysX_SystemSoftware");
        static readonly string[] KeyUser = L(@"Global\NVTweak|Global\CoProcManager|Global\NvCplApi|Global\NVHotkey|Global\MediaCenterTray|Global\Hybrid|Global\NvSvc|Global\Startup|Global\UserLoggedIn|NVControlPanel2|NVIDIA Control Panel|NvTray|NvBackend");
        static readonly string[] KeyShell = { @"SOFTWARE\Classes\Directory\Background\shellex\ContextMenuHandlers\NvCplDesktopContext", @"SOFTWARE\Classes\Directory\Background\shellex\ContextMenuHandlers\NvAppDesktopContext", @"SOFTWARE\Classes\CLSID\{3D1975AF-48C6-4f8e-A182-BE0E08FA86A9}" };
        const string Un = @"Microsoft\Windows\CurrentVersion\Uninstall\", Inst = @"SOFTWARE\NVIDIA Corporation\Installer2", EnumKey = @"SYSTEM\CurrentControlSet\Enum", ClassKey = @"SYSTEM\CurrentControlSet\Control\Class", Services = @"SYSTEM\CurrentControlSet\Services";
        static readonly string[] Soft = { @"SOFTWARE\", @"SOFTWARE\WOW6432Node\" };
        static bool In(string[] l, string n) { return l.Contains(n, StringComparer.OrdinalIgnoreCase); }

        // ---- registry
        RegistryKey Open(string path, bool write) { using (var b = RegistryKey.OpenBaseKey(Hive, RegistryView.Registry64)) return b.OpenSubKey(Prefix + path, write); }
        RegistryKey OpenUser(string path, bool write) { using (var b = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64)) return b.OpenSubKey(UserPrefix + path, write); }
        string[] Subs(string path) { using (var k = Open(path, false)) return k == null ? new string[0] : k.GetSubKeyNames(); }
        string[] Names(string path) { using (var k = Open(path, false)) return k == null ? new string[0] : k.GetValueNames(); }
        object Val(string path, string name) { using (var k = Open(path, false)) return k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames); }
        bool HasKey(string path) { using (var k = Open(path, false)) return k != null; }

        // ---- packages of the driver store: oemNN.inf -> its folder there
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupGetInfDriverStoreLocationW(string inf, IntPtr platform, string locale, StringBuilder to, int size, out int need);
        protected virtual string Location(string oem) { int n; var b = new StringBuilder(1024); return SetupGetInfDriverStoreLocationW(oem, IntPtr.Zero, null, b, b.Capacity, out n) ? Path.GetDirectoryName(b.ToString()) : null; }
        string[] Oems() { var d = Path.Combine(Win, "INF"); return Directory.Exists(d) ? Directory.GetFiles(d, "oem*.inf").Select(Path.GetFileName).Where(x => Regex.IsMatch(x, @"^oem\d+\.inf$", I)).ToArray() : new string[0]; }
        string Text1(string file) { try { return File.ReadAllText(file); } catch (IOException e) { Log(Path.GetFileName(file) + ": " + e.Message); return ""; } catch (UnauthorizedAccessException e) { Log(Path.GetFileName(file) + ": " + e.Message); return ""; } }
        static string Original(string dir) { var m = dir == null ? null : StoreDir.Match(Path.GetFileName(dir)); return m != null && m.Success ? m.Groups["n"].Value : null; }
        // what pnputil has to remove
        public List<string> Packs(CleanOptions c)
        {
            var l = new List<string>(); foreach (var o in Oems()) { var t = Text1(Path.Combine(Win, "INF", o)); string orig = Original(Location(o)); if (SetupPc.OurInf(t) || orig != null && In(Extra, orig) && !In(c.Skip.ToArray(), orig) && SetupPc.FromNvidia(t)) l.Add(o); } return l;
        }
        public bool HasUsbC() { return Oems().Any(o => string.Equals(Original(Location(o)), UsbC, StringComparison.OrdinalIgnoreCase)); }

        // ---- what is there now. Reads only
        bool others;                                                                 // another NVIDIA program lives here (Broadcast, CUDA, Canvas…): the parts it shares stay
        static string PackName(string folder) { var m = Pack.Match(folder); return m.Success ? m.Groups["n"].Value : null; }
        static bool KnownPack(string n) { return In(PkDriver, n) || In(PkApp, n) || In(PkShared, n) || In(PkPhysX, n) || n.Equals("installer", StringComparison.OrdinalIgnoreCase); }
        bool TakePack(string n, CleanOptions c) { return In(PkDriver, n) && !(n.Equals("USBC", StringComparison.OrdinalIgnoreCase) && c.Skip.Count > 0) || In(PkApp, n) || In(PkShared, n) && !others || In(PkPhysX, n) && !c.KeepPhysX || n.Equals("installer", StringComparison.OrdinalIgnoreCase) && Core(c); }
        bool Core(CleanOptions c) { return !others && !c.KeepPhysX && c.Skip.Count == 0; }         // the common part of NVIDIA's installer: needed to uninstall whatever stays
        static string PackGroup(string n) { return In(PkPhysX, n) ? GPhys : In(PkApp, n) ? GApp : GProg; }
        IEnumerable<string> Uninstalls() { foreach (var s in Soft) foreach (var k in Subs(s + Un.TrimEnd('\\'))) if (k.StartsWith(Guid + "_", StringComparison.OrdinalIgnoreCase)) yield return s + Un + k; }
        static string UnName(string key) { return key.Substring(key.IndexOf(Guid, StringComparison.OrdinalIgnoreCase) + Guid.Length + 1); }
        static string[] Dirs(string d) { return Directory.Exists(d) ? Directory.GetDirectories(d).Select(Path.GetFileName).ToArray() : new string[0]; }
        bool Others() { return Dirs(Path.Combine(Pf, Corp, "Installer2")).Select(PackName).Concat(Uninstalls().Select(UnName)).Any(n => n != null && !KnownPack(n)) || Directory.Exists(Path.Combine(Pf, Corp, "NVIDIA Broadcast")); }

        // folders and files with fixed names, whether they exist or not
        IEnumerable<CleanItem> Fixed(CleanOptions c)
        {
            Func<string, string, string, CleanItem> d = (g, a, b) => new CleanItem { Kind = "folder", Group = g, Path = Path.Combine(a, b) }, f = (g, a, b) => new CleanItem { Kind = "file", Group = g, Path = Path.Combine(a, b) };
            foreach (var r in new[] { Path.Combine(Pf, Corp), Path.Combine(X86, Corp) })
            {
                foreach (var n in DirDriver) yield return d(GProg, r, n); foreach (var n in DirApp) yield return d(GApp, r, n); if (!others) foreach (var n in DirShared) yield return d(GProg, r, n); if (!c.KeepPhysX) yield return d(GPhys, r, "PhysX");
            }
            if (Core(c)) yield return d(GProg, Path.Combine(Pf, Corp, "Installer2"), "InstallerCore");
            var pd = Path.Combine(Data, Corp); foreach (var n in DataSet) yield return d(GSet, pd, n); yield return d(GCache, pd, "NV_Cache"); foreach (var n in DataApp) yield return d(GApp, pd, n); if (!others) foreach (var n in DataShared) yield return d(GSet, pd, n);
            foreach (var n in new[] { "nvModes.dat", "nvModes.001" }) yield return f(GSet, Data, n); foreach (var n in Links) yield return f(GApp, Data, n);
            if (!others) { foreach (var n in Ngx) yield return d(GSet, Path.Combine(Data, @"NVIDIA\NGX\models"), n); yield return f(GSet, Path.Combine(Data, @"NVIDIA\NGX\models"), "nvngx_config.txt"); }
            foreach (var n in Files64) yield return f(GFile, Sys, n); foreach (var n in Files32) yield return f(GFile, Path.Combine(Win, "SysWOW64"), n);
            yield return d(GFile, Path.Combine(Sys, @"drivers\NVIDIA Corporation"), "Drs"); yield return f(GFile, Path.Combine(Sys, @"drivers\NVIDIA Corporation"), "license.txt");
            foreach (var u in People()) { foreach (var n in Caches) yield return d(GCache, u, n); foreach (var n in UserApp) yield return d(GApp, Path.Combine(u, @"AppData\Local\NVIDIA Corporation"), n); }
        }
        List<string> People()
        {
            if (Profiles != null) return Profiles; var l = new List<string>(); const string pl = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
            foreach (var s in Subs(pl)) if (s.StartsWith("S-1-5-21-") || s.StartsWith("S-1-12-1-")) { var p = Environment.ExpandEnvironmentVariables(Convert.ToString(Val(pl + "\\" + s, "ProfileImagePath"))); if (Path.IsPathRooted(p)) l.Add(p.TrimEnd('\\')); }
            l.Add(Path.Combine(Sys, @"config\systemprofile")); return Profiles = l.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        IEnumerable<CleanItem> FixedKeys(CleanOptions c)
        {
            Func<string, CleanItem> k = p => new CleanItem { Kind = "key", Group = GReg, Path = p };
            foreach (var s in Soft) { foreach (var n in KeyDriver.Concat(KeyApp).Concat(others ? new string[0] : KeyShared).Concat(c.KeepPhysX ? new string[0] : KeyPhysX)) yield return k(s + Corp + "\\" + n); }
            foreach (var n in KeyShell) yield return k(n); if (Core(c)) yield return k(Inst);
        }
        public List<CleanItem> Look(CleanOptions c)
        {
            others = Others(); var l = new List<CleanItem>(); var packs = Packs(c); var all = Oems().Select(Location).Where(x => x != null).ToList();
            foreach (var p in packs) { var at = Location(p); l.Add(new CleanItem { Kind = "package", Group = GStore, Path = p, Bytes = at == null ? 0 : Size(at), Title = p + (at == null ? "" : ", " + Path.GetFileName(at)) }); }
            foreach (var n in Dirs(Repo)) { var full = Path.Combine(Repo, n); if (StaleName(n, c) && !all.Contains(full, StringComparer.OrdinalIgnoreCase)) l.Add(new CleanItem { Kind = "store", Group = GStore, Path = full, Bytes = Size(full) }); }
            l.AddRange(Devices(packs));
            foreach (var n in SvcDriver.Concat(SvcApp).Concat(others ? new string[0] : SvcShared)) AddService(l, n, "service"); foreach (var n in SvcKernel.Concat(c.Skip.Count > 0 ? new string[0] : SvcUsb)) AddService(l, n, "kernel");
            var tasks = Path.Combine(Sys, "Tasks"); if (Directory.Exists(tasks)) foreach (var t in Directory.GetFiles(tasks).Select(Path.GetFileName).Where(t => Task.IsMatch(t))) l.Add(new CleanItem { Kind = "task", Group = GSvc, Path = t });
            foreach (var i in Fixed(c)) if (i.Kind == "folder" ? Directory.Exists(i.Path) : File.Exists(i.Path)) { i.Bytes = i.Kind == "folder" ? Size(i.Path) : new FileInfo(i.Path).Length; l.Add(i); }
            var i2 = Path.Combine(Pf, Corp, "Installer2"); foreach (var n in Dirs(i2)) { var p = PackName(n); if (p != null && TakePack(p, c)) l.Add(new CleanItem { Kind = "folder", Group = PackGroup(p), Path = Path.Combine(i2, n), Bytes = Size(Path.Combine(i2, n)) }); }
            var logs = Path.Combine(Data, "NVIDIA"); if (Directory.Exists(logs)) foreach (var f in Directory.GetFiles(logs)) if (DataLog.IsMatch(Path.GetFileName(f))) l.Add(new CleanItem { Kind = "file", Group = GSet, Path = f, Bytes = new FileInfo(f).Length });
            foreach (var k in FixedKeys(c)) if (HasKey(k.Path)) l.Add(k);
            foreach (var u in Uninstalls()) if (TakePack(UnName(u), c)) l.Add(new CleanItem { Kind = "key", Group = GReg, Path = u });
            // the list of the NVIDIA installer, when a part of it stays
            if (!Core(c)) foreach (var s in Subs(Inst)) foreach (var v in Names(Inst + "\\" + s)) if (TakeValue(Inst + "\\" + s, v, c)) l.Add(new CleanItem { Kind = "value", Group = GReg, Path = Inst + "\\" + s, Name = v });
            l.Add(new CleanItem { Kind = "empty" }); return l;
        }
        bool TakeValue(string key, string name, CleanOptions c)
        {
            string n = name; if (key.EndsWith(@"\Drivers", StringComparison.OrdinalIgnoreCase)) n = (Convert.ToString(Val(key, name)) ?? "").Split('\n')[0].Trim(); int i = n.IndexOf('/'); return i > 0 && TakePack(n.Substring(0, i), c);
        }
        bool StaleName(string folder, CleanOptions c) { var m = StoreDir.Match(folder); if (!m.Success) return false; var n = m.Groups["n"].Value; return In(Display, n) || In(Extra, n) && !In(c.Skip.ToArray(), n); }
        // settings of the signed-in person; removed after the sign-in, because nobody's registry is loaded before it
        public List<CleanItem> LookUser() { var l = new List<CleanItem>(); foreach (var n in KeyUser) { var p = @"SOFTWARE\NVIDIA Corporation\" + n; using (var k = OpenUser(p, false)) if (k != null) l.Add(new CleanItem { Kind = "userkey", Group = GSet, Path = p, Title = @"HKCU\" + p }); } return l; }

        // only devices that run on one of the packages above, and old records of NVIDIA display cards. An nForce board has VEN_10DE too, so the maker's number alone decides nothing
        protected virtual List<CleanItem> Devices(List<string> packs)
        {
            var l = new List<CleanItem>();
            foreach (var bus in new[] { "PCI", "HDAUDIO", "ROOT", "USB", "SWD" }) foreach (var d in Subs(EnumKey + "\\" + bus)) foreach (var n in Subs(EnumKey + "\\" + bus + "\\" + d))
                    {
                        string id = bus + "\\" + d + "\\" + n, key = EnumKey + "\\" + id, drv = Convert.ToString(Val(key, "Driver")); bool card = bus == "PCI" && d.StartsWith("VEN_10DE&", StringComparison.OrdinalIgnoreCase) && string.Equals(Convert.ToString(Val(key, "ClassGUID")), "{4d36e968-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase);
                        if (!card && (drv == "" || !packs.Contains(Convert.ToString(Val(ClassKey + "\\" + drv, "InfPath")), StringComparer.OrdinalIgnoreCase))) continue;
                        var name = Convert.ToString(Val(key, "FriendlyName") ?? Val(key, "DeviceDesc")); name = name.Substring(name.LastIndexOf(';') + 1); l.Add(new CleanItem { Kind = "device", Group = GDev, Path = id, Title = (name == "" ? "Пристрій" : name) + ", " + id });
                    }
            return l;
        }
        void AddService(List<CleanItem> l, string n, string kind) { if (HasKey(Services + "\\" + n) && OurImage(Convert.ToString(Val(Services + "\\" + n, "ImagePath")))) l.Add(new CleanItem { Kind = kind, Group = GSvc, Path = n }); }
        // a service with a familiar name counts only when its program is NVIDIA's too
        public static bool OurImage(string path)
        {
            var p = (path ?? "").Replace('/', '\\').ToLowerInvariant(); if (p.Contains("..")) return false;
            return Regex.IsMatch(p, @"\\driverstore\\filerepository\\nv[a-z0-9_]+\.inf_(amd64|arm64)_[0-9a-f]{16}\\") || Regex.IsMatch(p, @"^""?[a-z]:\\program files( \(x86\))?\\nvidia corporation\\") || Regex.IsMatch(p, @"(^|\\)system32\\(drivers\\(nvlddmkm|nvhda64v|nvvad64v|nvvhci|nvmoduletracker|nvswcfilter|nvstreamkms|ucmcxucsinvppc)\.sys|nvvsvc\.exe|nvwmi64\.exe)");
        }

        // ---- what stays although it is NVIDIA's, for the preview
        public List<string> Kept(CleanOptions c)
        {
            var l = new List<string>(); var take = new HashSet<string>(Look(c).Select(i => i.Id.Split('|')[1]), StringComparer.OrdinalIgnoreCase);
            foreach (var r in new[] { Path.Combine(Pf, Corp), Path.Combine(X86, Corp), Path.Combine(Data, Corp), Path.Combine(Pf, Corp, "Installer2"), Path.Combine(Data, "NVIDIA"), Path.Combine(Sys, @"drivers\NVIDIA Corporation") }) if (Directory.Exists(r)) foreach (var x in Directory.GetFileSystemEntries(r)) if (!take.Contains(x) && Path.GetFileName(x) != "Installer2") l.Add(x);
            foreach (var x in new[] { Path.Combine(Pf, "NVIDIA GPU Computing Toolkit"), Path.Combine(Path.GetPathRoot(Win), "NVIDIA") }) if (Directory.Exists(x)) l.Add(x);
            foreach (var s in Soft) foreach (var k in Subs(s + Corp)) foreach (var x in new[] { k }.Concat(Subs(s + Corp + "\\" + k).Select(z => k + "\\" + z))) { var p = s + Corp + "\\" + x; if (!take.Any(t => p.Equals(t, StringComparison.OrdinalIgnoreCase) || p.StartsWith(t + "\\", StringComparison.OrdinalIgnoreCase) || t.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))) l.Add(@"HKLM\" + p); }
            return l;
        }

        // ---- removal. Returns null = gone, otherwise the reason in the user's language
        // the item is checked against the list once more, so a damaged or foreign item can never reach a deletion
        public bool Allowed(CleanItem i, CleanOptions c)
        {
            if (i == null) return false; if (i.Kind == "empty") return true; var p = i.Path ?? ""; if (p == "" || p.Contains("..") || p.Contains("/") || p.EndsWith("\\")) return false;
            others = Others(); StringComparison ic = StringComparison.OrdinalIgnoreCase;
            if (i.Kind == "folder" || i.Kind == "file") { if (Fixed(c).Any(x => x.Kind == i.Kind && x.Path.Equals(p, ic))) return true; string dir = Path.GetDirectoryName(p) ?? "", n = Path.GetFileName(p), k = PackName(n); return i.Kind == "folder" ? k != null && dir.Equals(Path.Combine(Pf, Corp, "Installer2"), ic) && TakePack(k, c) : dir.Equals(Path.Combine(Data, "NVIDIA"), ic) && DataLog.IsMatch(n); }
            if (i.Kind == "store") return Repo.Equals(Path.GetDirectoryName(p), ic) && StaleName(Path.GetFileName(p), c);
            if (i.Kind == "key") return FixedKeys(c).Any(x => x.Path.Equals(p, ic)) || Soft.Any(s => p.StartsWith(s + Un + Guid + "_", ic)) && TakePack(UnName(p), c);
            if (i.Kind == "value") return p.StartsWith(Inst + "\\", ic) && TakeValue(p, i.Name, c);
            if (i.Kind == "userkey") return KeyUser.Any(x => p.Equals(@"SOFTWARE\NVIDIA Corporation\" + x, ic));
            if (i.Kind == "task") return Task.IsMatch(p);
            if (i.Kind == "service") return In(SvcDriver, p) || In(SvcApp, p) || In(SvcShared, p) && !others; if (i.Kind == "kernel") return In(SvcKernel, p) || In(SvcUsb, p) && c.Skip.Count == 0;
            return i.Kind == "device" && Regex.IsMatch(p, @"^(PCI|HDAUDIO|ROOT|USB|SWD)\\[^\\""]+\\[^\\""]+$", I);
        }
        public string Erase(CleanItem i, CleanOptions c, double minutes)
        {
            if (!Allowed(i, c)) return "немає в переліку дозволеного"; var end = DateTime.UtcNow.AddMinutes(Math.Max(0.02, minutes));
            switch (i.Kind)
            {
                case "folder": if (i.Group == GApp && Media(i.Path)) return "усередині є відео або знімки"; return Wipe(i.Path, end);
                case "store": if (Oems().Select(Location).Any(x => x != null && x.Equals(i.Path, StringComparison.OrdinalIgnoreCase))) return "Windows ще вважає цей драйвер установленим"; if (Busy(i.Path)) return "файли ще в роботі"; return Wipe(i.Path, end);
                case "file": return Unlink(i.Path);
                case "key": case "userkey": return DropKey(i);
                case "value": using (var k = Open(i.Path, true)) if (k != null) k.DeleteValue(i.Name, false); return null;
                case "task": int t = Exec("schtasks.exe", "/delete /tn \"\\" + i.Path + "\" /f", 0.5); return t == 0 ? null : "Windows повернула код " + t;
                case "device": int d = Exec("pnputil.exe", "/remove-device \"" + i.Path + "\"", 1); return d == 0 ? null : d == 3010 || d == 1641 ? "зникне після перезапуску" : "Windows повернула код " + d;
                case "service": case "kernel":
                    if (!HasKey(Services + "\\" + i.Path)) return null; if (!OurImage(Convert.ToString(Val(Services + "\\" + i.Path, "ImagePath")))) return "програма служби не від NVIDIA";
                    if (Running(i.Path) && i.Kind == "service") StopService(i.Path);
                    if (Running(i.Path)) return "ще працює";                         // deleting it now would only mark it, and the new driver could not create it again
                    int s = Exec("sc.exe", "delete \"" + i.Path + "\"", 0.5); return s == 0 || s == 1060 ? null : "Windows повернула код " + s;
                case "empty": Tidy(); return null;
            }
            return "невідомий вид";
        }
        // stops what holds the files of the old driver; a restart brings all of it back
        public void Quiet()
        {
            others = Others(); foreach (var n in SvcDriver.Concat(SvcApp).Concat(others ? new string[0] : SvcShared)) if (HasKey(Services + "\\" + n) && OurImage(Convert.ToString(Val(Services + "\\" + n, "ImagePath"))) && Running(n)) StopService(n);
            foreach (var n in new[] { "NVDisplay.Container", "NVIDIA App", "NVIDIA Overlay", "NVIDIA Share", "NVIDIA Web Helper", "nvsphelper64" }.Concat(others ? new string[0] : new[] { "nvcontainer" })) foreach (var p in Process.GetProcessesByName(n)) using (p) try { if (OurImage(p.MainModule.FileName)) { p.Kill(); p.WaitForExit(5000); } } catch (Exception e) { Log(n + ": " + e.Message); }
        }
        protected virtual bool Running(string service)
        {
            try { foreach (var s in System.ServiceProcess.ServiceController.GetServices().Concat(System.ServiceProcess.ServiceController.GetDevices())) using (s) if (s.ServiceName.Equals(service, StringComparison.OrdinalIgnoreCase)) return s.Status != System.ServiceProcess.ServiceControllerStatus.Stopped; return false; } catch (Exception e) { Log(service + ": " + e.Message); return true; }
        }
        protected virtual void StopService(string n) { Exec("sc.exe", "stop \"" + n + "\"", 0.5); for (int i = 0; i < 20 && Running(n); i++) Thread.Sleep(500); }

        // ---- files. A folder is held open while it is being emptied: then neither it nor anything above it can be swapped for a link to another place
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string f, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr t);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle h, StringBuilder b, int size, int flags);
        static bool Link(string p) { return (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0; }
        // null = the folder is not really at this address: it or a folder above it is a link
        static Microsoft.Win32.SafeHandles.SafeFileHandle Hold(string dir)
        {
            var h = CreateFileW(dir, 0x81, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero); if (h.IsInvalid) throw new System.ComponentModel.Win32Exception();      // list + attributes; nobody may rename; the link itself, not its target
            var b = new StringBuilder(2048); int n = GetFinalPathNameByHandleW(h, b, b.Capacity, 0); string real = b.ToString(); if (real.StartsWith(@"\\?\")) real = real.Substring(4);
            if (n <= 0 || n >= b.Capacity || !real.Equals(dir, StringComparison.OrdinalIgnoreCase) || Link(dir)) { h.Dispose(); return null; } return h;
        }
        const string Moved = "адреса веде в інше місце (посилання), не чіпаю";
        public string Wipe(string dir, DateTime end)
        {
            if (!Directory.Exists(dir)) return null; int left = 0; bool late = false; try { using (var h = Hold(dir)) { if (h == null) return Moved; Empty(dir, end, ref left, ref late); } if (left == 0) Directory.Delete(dir, false); } catch (Exception e) { Log(dir + ": " + e.Message); return "немає доступу: " + e.Message.Trim(); }
            return late ? "не вистачило часу" : left > 0 ? "не видалилось файлів: " + left + ", вони зайняті або захищені" : null;
        }
        void Empty(string dir, DateTime end, ref int left, ref bool late)
        {
            foreach (var x in new DirectoryInfo(dir).GetFileSystemInfos())
            {
                if (DateTime.UtcNow > end) { late = true; left++; return; }
                try
                {
                    bool link = (x.Attributes & FileAttributes.ReparsePoint) != 0, folder = (x.Attributes & FileAttributes.Directory) != 0;
                    if (folder && !link) { int mine = 0; using (var h = Hold(x.FullName)) { if (h == null) { left++; continue; } Empty(x.FullName, end, ref mine, ref late); } left += mine; if (mine == 0) Directory.Delete(x.FullName, false); }
                    else { if (!link && (x.Attributes & FileAttributes.ReadOnly) != 0) x.Attributes = FileAttributes.Normal; if (folder) Directory.Delete(x.FullName, false); else File.Delete(x.FullName); }       // of a link only the link itself goes
                }
                catch (Exception e) { left++; if (left < 4) Log(x.FullName + ": " + e.Message); }
            }
        }
        string Unlink(string f)
        {
            if (!File.Exists(f)) return null; try { using (var h = Hold(Path.GetDirectoryName(f))) { if (h == null) return Moved; if (Link(f)) return Moved; var a = File.GetAttributes(f); if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly); File.Delete(f); } return null; } catch (Exception e) { Log(f + ": " + e.Message); return "зайнятий або захищений"; }
        }
        static IEnumerable<FileInfo> Walk(string dir)
        {
            if (Link(dir)) yield break; FileSystemInfo[] l; try { l = new DirectoryInfo(dir).GetFileSystemInfos(); } catch (Exception) { yield break; }
            foreach (var x in l) { if ((x.Attributes & FileAttributes.ReparsePoint) != 0) continue; var f = x as FileInfo; if (f != null) yield return f; else foreach (var y in Walk(x.FullName)) yield return y; }
        }
        public static long Size(string dir) { try { return Walk(dir).Sum(f => f.Length); } catch (Exception) { return 0; } }
        static bool Media(string dir) { return Walk(dir).Any(f => In(L(".mp4|.mkv|.mov|.avi|.jxr"), f.Extension)); }
        static bool Busy(string dir) { foreach (var f in Walk(dir).Where(f => In(L(".sys|.dll|.exe"), f.Extension))) try { using (new FileStream(f.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } } catch (UnauthorizedAccessException) { } catch (IOException) { return true; } return false; }
        string DropKey(CleanItem i)
        {
            bool user = i.Kind == "userkey"; int n = i.Path.LastIndexOf('\\'); using (var k = user ? OpenUser(i.Path.Substring(0, n), true) : Open(i.Path.Substring(0, n), true)) if (k != null) k.DeleteSubKeyTree(i.Path.Substring(n + 1), false); return null;
        }
        // common folders and keys go only when nothing is left in them
        void Tidy()
        {
            var d = new List<string> { Path.Combine(Pf, Corp, "Installer2"), Path.Combine(Pf, Corp), Path.Combine(X86, Corp), Path.Combine(Data, Corp), Path.Combine(Data, @"NVIDIA\NGX\models"), Path.Combine(Data, @"NVIDIA\NGX"), Path.Combine(Data, "NVIDIA"), Path.Combine(Sys, @"drivers\NVIDIA Corporation"), Path.Combine(Data, @"Microsoft\Windows\Start Menu\Programs\NVIDIA Corporation") };
            foreach (var u in People()) foreach (var n in new[] { @"Local\NVIDIA", @"Local\NVIDIA Corporation", @"LocalLow\NVIDIA", @"Roaming\NVIDIA", @"Local\Temp\NVIDIA Corporation" }) d.Add(Path.Combine(u, "AppData", n));
            foreach (var x in d) try { if (!Directory.Exists(x)) continue; using (var h = Hold(x)) if (h == null || Directory.GetFileSystemEntries(x).Length > 0) continue; Directory.Delete(x, false); } catch (Exception e) { Log(x + ": " + e.Message); }
            foreach (var s in Soft) foreach (var n in new[] { @"\Installer2", @"\Global", @"\Parameters\Global", @"\Parameters", "" }) try { var p = s + Corp + n; bool none; using (var k = Open(p, false)) none = k != null && k.SubKeyCount == 0 && k.ValueCount == 0; if (none) using (var k = Open(p.Substring(0, p.LastIndexOf('\\')), true)) k.DeleteSubKey(p.Substring(p.LastIndexOf('\\') + 1), false); } catch (Exception e) { Log(s + Corp + n + ": " + e.Message); }
        }

        // ---- text
        public static string Mb(long b) { return b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " ГБ" : b >= 1 << 20 ? (b >> 20) + " МБ" : b > 0 ? "до 1 МБ" : ""; }
        public static string List(IEnumerable<CleanItem> items, IEnumerable<string> kept)
        {
            var o = new StringBuilder(); foreach (var g in items.Where(i => i.Group != null).GroupBy(i => i.Group)) { var size = Mb(g.Sum(i => i.Bytes)); o.AppendLine(g.Key + (size == "" ? "" : ", " + size)); foreach (var i in g) o.AppendLine("   " + i.Shown); o.AppendLine(); }
            if (kept != null) { o.AppendLine("Лишиться"); foreach (var k in Stays.Concat(kept)) o.AppendLine("   " + k); } return o.ToString().TrimEnd();
        }
        public static readonly string[] Stays = { "Програма «Панель керування NVIDIA» (скидаються лише її налаштування)", "OpenCL і Vulkan: ними користуються всі відеокарти", "Файли NVIDIA для Linux у Windows (WSL): новий драйвер їх замінить", "Завантажені драйвери, збережена копія старого, файли Sharix", "NVIDIA Broadcast, CUDA, драйвери чіпсета nForce, якщо вони є", "Твої відео й знімки екрана" };
        public static string Totals(IEnumerable<CleanItem> items) { return string.Join("\n", items.Where(i => i.Group != null).GroupBy(i => i.Group).Select(g => "• " + g.Key + ": " + g.Count() + (g.Sum(i => i.Bytes) > 0 ? ", " + Mb(g.Sum(i => i.Bytes)) : ""))); }
    }
}
