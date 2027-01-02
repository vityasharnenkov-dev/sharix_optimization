// NVIDIA driver installed during a restart, before anyone signs in.
//
// Why a one-time SYSTEM service and not the Windows setup mode or Safe Mode:
//  - A service that is missing, broken or crashes never stops Windows from reaching the sign-in screen. The setup mode (HKLM\SYSTEM\Setup, SetupType + CmdLine)
//    makes the whole start-up wait for one program and has to be repaired from the recovery console when that program fails.
//    Microsoft offers it to nobody but its own Setup; whether device installation works inside it is not documented.
//  - Safe Mode has no Windows Installer by default, needs a change of the boot configuration and stays on until somebody switches it off.
//  - The boot configuration and HKLM\SYSTEM\Setup are never touched. Safe Mode does not start the service, so it is always a way out.
// Order after the restart: the service switches itself off, only then looks at the driver. One attempt, no automatic second one.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Sharix
{
    public class SetupPin { public string Id { get; set; } public int Core { get; set; } public bool High { get; set; } }
    public class SetupState
    {
        // armed -> running -> done | restored | failed | limit;  refused = the driver was not touched;  interrupted = the PC stopped in the middle;  rehearsed = everything except the driver
        public string Phase { get; set; }
        public string Version { get; set; } public string Old { get; set; } public string Message { get; set; } public string Step { get; set; }
        public DateTime Armed { get; set; } public int Files { get; set; } public long Bytes { get; set; }
        public bool Tweaks { get; set; } public bool HadP0 { get; set; } public List<SetupPin> Pins { get; set; }
        public bool SearchSaved { get; set; } public int Search { get; set; }      // SearchOrderConfig before the start, -1 = there was no value
        public bool Full { get; set; } public bool KeepPhysX { get; set; } public List<string> Skip { get; set; } public int OldFiles { get; set; } public long OldBytes { get; set; }      // full cleanup of the old driver, the size of its saved copy
        public List<string> Gone { get; set; } public List<string> Kept { get; set; }      // what the cleanup removed and what it could not
        public bool Reported { get; set; } public bool Rehearsal { get; set; }     // the driver is never touched and there is no package on the disk
    }
    // what decides whether the special way is allowed now
    public class SetupFacts { public bool Card = true, OnBattery, Updates, Cs2, SafeMode; public int BitLocker; /* 0 off or suspended, 1 on, 2 unknown */ public long Free = long.MaxValue; }

    // everything the procedure does to the PC goes through here, so the tests can pretend
    public abstract class SetupIo
    {
        public abstract object Read(string path, string name);
        public abstract void Write(string path, string name, object value);          // HKLM; null deletes; on the disk before it returns
        public abstract int Run(string exe, string args, double minutes);            // exit code, -1 = stopped by the time limit
        public abstract SetupFacts Facts();
        public abstract string BadFiles(SetupState s);                               // null = the unpacked package is complete and signed
        public abstract string Card();                                               // version of the NVIDIA driver that really runs the card, null = none
        public abstract List<string> Infs();                                         // oemNN.inf of NVIDIA display and HDMI sound drivers
        public abstract List<string> Packs(SetupState s);                            // the same and everything else the full cleanup removes from the driver store
        public abstract string BadOld(SetupState s);                                 // null = the saved copy of the old driver is complete, or there was no old driver
        public abstract List<CleanItem> Look(SetupState s);                          // what the full cleanup would remove; reads only
        public abstract void Quiet(SetupState s);                                    // stop NVIDIA's services until the next start
        public abstract string Erase(SetupState s, CleanItem i, double minutes);     // null = gone, otherwise why not
        public abstract bool Visible();                                              // Windows sees the card, with any driver
        public abstract void Settings(SetupState s);
        public abstract void CreateService(); public abstract void RemoveService();
        public abstract void Settle();                                               // wait until Windows has finished starting devices
        public abstract void Wait(double seconds); public abstract void Restart();
        public abstract void Tell(int step, int from, int to, double minutes, string text);
        public abstract void Log(string s);
        public abstract double Minutes { get; }                                      // since the start of the service
        public abstract DateTime Now { get; }                                        // UTC
        public abstract string New { get; } public abstract string OldDir { get; }
        public abstract bool HasOld { get; }
    }

    public static class DrvSetup
    {
        public const string Service = "SharixDriver", Svc = @"SYSTEM\CurrentControlSet\Services\" + Service, Reg = @"SOFTWARE\SharixOptimization\DriverSetup", Search = @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching";
        public const double Fresh = 60, InstallLimit = 20, WorkLimit = 30, Limit = 45, CleanLimit = 5, CleanUntil = 15;    // minutes
        public const long Need = 10L << 30, NeedBoot = 4L << 30;
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();

        // ---- state lives in the registry: Windows keeps a log of it, so a power cut does not leave half a file
        public static SetupState Load(SetupIo io) { try { var s = io.Read(Reg, "State") as string; return s == null ? null : Js.Deserialize<SetupState>(s); } catch (Exception e) { io.Log("state unreadable: " + e.Message); return null; } }
        public static void Save(SetupIo io, SetupState s) { io.Write(Reg, "State", Js.Serialize(s)); }

        // reasons in the user's language, null = allowed
        public static string Why(SetupFacts f, bool boot)
        {
            if (!f.Card) return "відеокарти NVIDIA не знайдено";
            if (f.SafeMode) return "Windows запущена в безпечному режимі. Перезапусти ПК звичайно";
            if (f.OnBattery) return "ноутбук працює від батареї. Підключи зарядку";
            if (f.Updates) return "Windows ще не закінчила оновлення. Перезавантаж ПК, дочекайся кінця оновлень і спробуй знову";
            if (f.Free < (boot ? NeedBoot : Need)) return "на диску Windows треба щонайменше " + ((boot ? NeedBoot : Need) >> 30) + " ГБ вільного місця";
            if (boot) return null;                                                   // checked before the restart; a suspended BitLocker comes back by itself after it
            if (f.BitLocker == 1) return "диск Windows захищений BitLocker. Якщо щось піде не так, відновлення попросить довгий ключ. Відкрий «Керування BitLocker», натисни «Призупинити захист» і спробуй знову";
            if (f.BitLocker == 2) return "не вдалося дізнатися, чи захищений диск Windows через BitLocker";
            if (f.Cs2) return "відкрита CS2. Закрий гру";
            return null;
        }

        // ---- before the restart
        public static void Arm(SetupIo io, SetupState s)
        {
            var why = Why(io.Facts(), false); if (why != null) throw new Exception(why);
            why = s.Rehearsal ? null : io.BadFiles(s) ?? (s.Full ? io.BadOld(s) : null); if (why != null) throw new Exception(why);
            if (!s.Rehearsal) { var o = io.Read(Search, "SearchOrderConfig"); s.SearchSaved = true; s.Search = o == null ? -1 : Convert.ToInt32(o); }
            s.Phase = "armed"; s.Armed = io.Now; s.Reported = false; s.Message = s.Step = null;
            io.Write(Reg, "Attempts", 0); Save(io, s);
            try { io.CreateService(); if (!Engine.Same(io.Read(Svc, "Start"), 2)) throw new Exception("Windows не записала одноразову службу"); }
            catch (Exception) { Cancel(io); throw; }
            io.Log("armed for " + s.Version + ", now " + (s.Old ?? "none"));
        }
        public static void Cancel(SetupIo io) { Off(io); io.RemoveService(); io.Write(Reg, "State", null); io.Write(Reg, "Attempts", null); }

        // ---- after the restart. The very first action: the next start of Windows is a normal one
        static bool Off(SetupIo io)
        {
            if (io.Read(Svc, "Start") != null) io.Write(Svc, "Start", 4);
            return !Engine.Same(io.Read(Svc, "Start"), 2);
        }
        public static bool Disarm(SetupIo io) { try { return Off(io); } catch (Exception e) { io.Log("ERROR start value: " + e.Message); return false; } }

        // true = the PC has to be restarted
        public static bool Boot(SetupIo io)
        {
            if (!Disarm(io)) return false;                                           // not certain of a normal next start: leave the driver alone
            int n = Convert.ToInt32(io.Read(Reg, "Attempts") ?? 0) + 1; io.Write(Reg, "Attempts", n);
            var s = Load(io); io.Log("start, attempt " + n + ", phase " + (s == null ? "none" : s.Phase)); io.RemoveService();
            if (s == null || s.Phase != "armed") return false;                       // "running" stays: the program reports an interrupted attempt
            string no = n > 1 ? "це вже друга спроба, а дозволена одна" : Math.Abs((io.Now - s.Armed).TotalMinutes) > Fresh ? "від підготовки до перезапуску минуло забагато часу" : null;
            if (no == null) { io.Tell(1, 0, 8, 1, "Перевіряю файли"); io.Settle(); no = Why(io.Facts(), true) ?? (s.Rehearsal ? null : io.BadFiles(s) ?? (s.Full ? io.BadOld(s) : null)); }
            if (no != null) { s.Phase = "refused"; s.Message = no; Save(io, s); io.Log("refused: " + no); return false; }

            if (s.Rehearsal) { Rehearse(io, s); return true; }
            s.Phase = "running"; Save(io, s); string end = "failed";
            try
            {
                Step(io, s, "прибирання старого драйвера"); io.Write(Search, "SearchOrderConfig", 0);     // Windows must not fetch its own driver in between
                io.Tell(2, 8, s.Full ? 18 : 25, 1.5, "Прибираю старий драйвер");
                if (s.Full) Full(io, s); else Remove(io, io.Infs(), WorkLimit);
                Step(io, s, "встановлення нового драйвера"); io.Tell(3, 25, 88, 5, "Встановлюю драйвер " + s.Version);
                int code = io.Run(Path.Combine(io.New, "setup.exe"), "-s -clean -noreboot", Left(io, InstallLimit, WorkLimit));
                if (code == -1) throw new System.TimeoutException("інсталятор NVIDIA не закінчив вчасно");
                if (code != 0 && code != 1) throw new Exception("інсталятор NVIDIA повернув код " + code);
                var now = io.Card(); if (now != s.Version) throw new Exception("після встановлення відеокарта працює на драйвері " + (now ?? "Windows") + ", а не " + s.Version);
                if (s.Tweaks) { Step(io, s, "налаштування"); io.Tell(4, 88, 97, 0.5, "Повертаю налаштування"); try { io.Settings(s); } catch (Exception e) { io.Log("ERROR settings: " + e); } }
                end = "done"; s.Message = null;
            }
            catch (Exception e)
            {
                io.Log("ERROR " + e); s.Message = e.Message; bool late = e is System.TimeoutException;
                try { if (s.Old != null && io.HasOld) { io.Tell(4, 88, 97, 2, "Повертаю попередній драйвер " + s.Old); Back(io, s, Limit - 3); end = "restored"; if (s.Full && s.Tweaks) try { io.Settings(s); } catch (Exception x) { io.Log("ERROR settings: " + x); } } } catch (Exception x) { io.Log("ERROR going back: " + x); }
                if (end == "failed" && late) end = "limit";
            }
            Finish(io, s, end); io.Tell(4, 100, 100, 0, "Перезапускаю Windows"); return true;
        }
        // same service, screen, restarts and report; only looks at the driver
        static void Rehearse(SetupIo io, SetupState s)
        {
            s.Phase = "running"; Save(io, s); Step(io, s, "репетиція"); string end = "failed";
            try
            {
                io.Log("rehearsal: driver " + (io.Card() ?? "none") + ", files " + string.Join(" ", io.Infs())); try { io.Log("full cleanup would remove:" + Environment.NewLine + Cleaner.List(io.Look(s), null)); } catch (Exception e) { io.Log("list: " + e.Message); }
                io.Tell(2, 8, 25, 0.3, "Репетиція: старий драйвер не чіпаю"); io.Wait(20); io.Tell(3, 25, 88, 0.6, "Репетиція: новий драйвер не ставлю"); io.Wait(40); io.Tell(4, 88, 97, 0.2, "Репетиція: налаштування не міняю"); io.Wait(10);
                var now = io.Card(); if (now != s.Old) throw new Exception("версія драйвера стала " + (now ?? "невідома")); end = "rehearsed"; s.Message = null;
            }
            catch (Exception e) { io.Log("ERROR " + e); s.Message = e.Message; }
            Finish(io, s, end); io.Tell(4, 100, 100, 0, "Перезапускаю Windows");
        }
        public static void Finish(SetupIo io, SetupState s, string phase)
        {
            Unsearch(io, s); s.Phase = phase; Save(io, s); io.Log("finished: " + phase + (s.Message == null ? "" : ", " + s.Message));
        }
        static void Step(SetupIo io, SetupState s, string what) { s.Step = what; Save(io, s); io.Log(what); }
        static void Unsearch(SetupIo io, SetupState s) { if (!s.SearchSaved) return; io.Write(Search, "SearchOrderConfig", s.Search < 0 ? null : (object)s.Search); s.SearchSaved = false; }
        static double Left(SetupIo io, double most, double until) { var m = Math.Min(most, until - io.Minutes); if (m <= 0) throw new System.TimeoutException("вийшов час"); return m; }
        // everything of the old driver. The packages are the essential part; one leftover that stays is only written down
        static void Full(SetupIo io, SetupState s)
        {
            s.Gone = new List<string>(); s.Kept = new List<string>(); List<CleanItem> was = null, now = null; double until = Math.Min(io.Minutes + CleanLimit + 4, CleanUntil);
            try { was = io.Look(s); } catch (Exception e) { io.Log("ERROR list: " + e); s.Kept.Add("Перелік залишків не склався: " + e.Message); }
            try { io.Quiet(s); } catch (Exception e) { io.Log("ERROR services: " + e.Message); }
            bool later = Remove(io, io.Packs(s), WorkLimit); Step(io, s, "повне очищення"); io.Tell(2, 18, 25, 2, "Прибираю залишки старого драйвера"); if (was == null) return;
            // what belonged to the removed packages is known only from before; what is still there, only from now
            try { now = io.Look(s); } catch (Exception e) { io.Log("ERROR list: " + e); now = was.Where(i => i.Kind != "package").ToList(); }
            var ids = new HashSet<string>(now.Select(i => i.Id)); var todo = was.Where(i => i.Kind == "device" && !ids.Contains(i.Id)).Concat(now).ToList(); ids.UnionWith(todo.Select(i => i.Id)); bool moved = false;
            foreach (var i in was.Where(i => i.Group != null && !ids.Contains(i.Id))) Note(io, s.Gone, i, null);
            foreach (var i in todo.OrderBy(i => Array.IndexOf(Order, i.Kind)))
            {
                string why; if (i.Kind == "package") why = "Windows лишила пакет";
                else if (i.Kind == "device" && later) why = "Windows спершу просить перезапуск";          // a half-removed card could not be found by the installer
                else if (io.Minutes >= until) why = "не вистачило часу";
                else try { why = io.Erase(s, i, until - io.Minutes); } catch (Exception e) { io.Log("ERROR " + i.Id + ": " + e); why = e.Message; }
                if (i.Kind == "device" && !(later || why == "не вистачило часу")) moved = true; if (i.Group != null) Note(io, why == null ? s.Gone : s.Kept, i, why);
            }
            Save(io, s); if (moved) Find(io, WorkLimit); io.Log("full cleanup: removed " + s.Gone.Count + ", left " + s.Kept.Count);
        }
        static readonly string[] Order = { "package", "service", "task", "device", "kernel", "store", "folder", "file", "value", "key", "userkey", "empty" };
        static void Note(SetupIo io, List<string> to, CleanItem i, string why) { to.Add(i.Group + ": " + i.Shown + (why == null ? "" : " (" + why + ")")); io.Log((why == null ? "gone " : "LEFT ") + i.Kind + " " + i.Shown + (why == null ? "" : ": " + why)); }
        // the card was taken out of the list of devices: Windows has to find it again before anything is installed on it
        static void Find(SetupIo io, double until)
        {
            io.Run("pnputil.exe", "/scan-devices", Left(io, 2, until)); for (int i = 0; i < 12 && !io.Visible(); i++) io.Wait(5); if (!io.Visible()) throw new Exception("після очищення Windows не знайшла відеокарту");
        }
        // true = Windows wants a restart to finish
        static bool Remove(SetupIo io, List<string> infs, double until)
        {
            bool later = false; foreach (var i in infs) { int c = io.Run("pnputil.exe", "/delete-driver " + i + " /uninstall /force", Left(io, 4, until)); io.Log("remove " + i + ": " + c); if (c == -1) throw new System.TimeoutException("Windows не прибрала старий драйвер вчасно"); if (c == 3010 || c == 1641) later = true; } return later;
        }
        // the saved package of the previous driver. Windows prefers a newer driver, so the new one has to go first
        public static void Back(SetupIo io, SetupState s, double until)
        {
            if (!io.HasOld) throw new Exception("копії попереднього драйвера немає");
            Remove(io, io.Infs(), until); if (s.Full) io.Run("pnputil.exe", "/scan-devices", Left(io, 2, until)); int c = io.Run("pnputil.exe", "/add-driver \"" + Path.Combine(io.OldDir, "*.inf") + "\" /subdirs /install", Left(io, 8, until)); io.Log("put back: " + c);
            if (c != 0 && c != 259 && c != 3010 && c != 1641) throw new Exception("Windows повернула код " + c);
            var now = io.Card(); if (now != s.Old) throw new Exception("зараз стоїть " + (now ?? "базовий драйвер Windows") + ", а не " + s.Old);
        }

        // ---- the next start of the program. Returns the state once more settled, null = nothing happened
        public static SetupState Recover(SetupIo io, bool serviceRuns)
        {
            var s = Load(io); if (s == null || serviceRuns) return s;
            if (s.Phase == "running") { Off(io); io.RemoveService(); s.Message = "ПК вимкнувся або перезапустився посеред роботи" + (s.Step == null ? "" : ", крок «" + s.Step + "»"); Finish(io, s, "interrupted"); }
            else if (s.Phase == "armed" && !Engine.Same(io.Read(Svc, "Start"), 2)) { io.RemoveService(); s.Message = "одноразова служба не запустилась"; Finish(io, s, "refused"); }
            else if (s.Phase != "armed" && s.SearchSaved) { Unsearch(io, s); Save(io, s); }
            return s;
        }
        public static bool Bad(SetupState s) { return s != null && (s.Phase == "failed" || s.Phase == "limit" || s.Phase == "restored" || s.Phase == "interrupted" || s.Phase == "refused"); }
        public static string Report(SetupState s, string now)
        {
            return Report1(s, now) + (!s.Full || s.Rehearsal || s.Gone == null || s.Phase == "refused" ? "" : " Повне очищення: прибрано " + s.Gone.Count + ", лишилось " + (s.Kept == null ? 0 : s.Kept.Count) + ".");
        }
        static string Report1(SetupState s, string now)
        {
            string card = "Зараз стоїть: " + (now ?? "базовий драйвер Windows") + "."; string m = (s.Message ?? "").TrimEnd('.');
            if (s.Rehearsal) return s.Phase == "rehearsed" ? "Репетиція пройшла, драйвер не чіпали. " + card : "Репетиція не вдалася: " + (m == "" ? "причина невідома" : m) + ". Драйвер не чіпали. " + card;
            if (s.Phase == "done") return now == s.Version ? "Драйвер " + s.Version + " встановлено до входу у Windows. Було: " + (s.Old ?? "немає") + "." : "Драйвер " + s.Version + " встановився, але після перезапуску працює інший. " + card;
            if (s.Phase == "restored") return "Новий драйвер не став: " + m + ". Програма повернула попередній. " + card;
            if (s.Phase == "refused") return "Драйвер не чіпали: " + m + ". " + card;
            if (s.Phase == "interrupted") return "Встановлення перервалось: " + m + ". Само воно не повториться. " + card;
            return "Драйвер не встановився: " + m + ". " + card;
        }
    }

    // ---------------------------------------------------------------- the real PC
    public class SetupPc : SetupIo
    {
        public static string Root { get { return Path.Combine(Drv.Dir, "setup"); } }          // administrators only, like the other packages
        public static string Exe { get { return Path.Combine(Root, "SharixDriver.exe"); } }
        public static string Screen { get { return Path.Combine(Root, "SharixScreen.exe"); } }
        public static string Status { get { return Path.Combine(Root, "status.txt"); } }
        public static string LogFile { get { return Path.Combine(Root, "log.txt"); } }
        public override string New { get { return Path.Combine(Root, "new"); } }
        public override string OldDir { get { return Path.Combine(Root, "old"); } }
        public override bool HasOld { get { return Directory.Exists(OldDir) && Directory.GetFiles(OldDir, "*.inf", SearchOption.AllDirectories).Length > 0; } }
        readonly Stopwatch clock = Stopwatch.StartNew(); readonly object gate = new object();
        public override double Minutes { get { return clock.Elapsed.TotalMinutes; } }
        public override DateTime Now { get { return DateTime.UtcNow; } }

        static RegistryKey Lm() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }
        public override object Read(string path, string name) { return Engine.Read("HKLM", path, name); }
        public override void Write(string path, string name, object value)
        {
            using (var r = Lm())
            {
                if (value == null) { using (var k = r.OpenSubKey(path, true)) if (k != null) { k.DeleteValue(name, false); k.Flush(); } return; }
                using (var k = r.CreateSubKey(path)) { k.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String); k.Flush(); }
            }
        }
        public override void Log(string s)
        {
            lock (gate) try { Directory.CreateDirectory(Root); using (var f = new FileStream(LogFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough)) { var b = Encoding.UTF8.GetBytes(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss  ") + s + Environment.NewLine); f.Write(b, 0, b.Length); } } catch (Exception) { }
        }
        public override int Run(string exe, string args, double minutes)
        {
            bool own = Path.IsPathRooted(exe); var i = new ProcessStartInfo(own ? exe : Path.Combine(Environment.SystemDirectory, exe), args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = own ? Path.GetDirectoryName(exe) : Environment.SystemDirectory };
            using (var p = Process.Start(i))
            {
                if (p.WaitForExit((int)(minutes * 60000))) { Log(Path.GetFileName(exe) + " " + args + " -> " + p.ExitCode); return p.ExitCode; }
                Log("time limit: " + Path.GetFileName(exe)); try { using (var k = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/pid " + p.Id + " /t /f") { UseShellExecute = false, CreateNoWindow = true })) k.WaitForExit(20000); } catch (Exception e) { Log("stop: " + e.Message); } return -1;
            }
        }

        // ---- facts
        [StructLayout(LayoutKind.Sequential)] struct Power1 { public byte Ac, Flag, Percent, Saver; public int Life, Full; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out Power1 p);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        static bool Has(string path) { using (var r = Lm()) using (var k = r.OpenSubKey(path)) return k != null; }
        static int BitLocker()
        {
            try
            {
                var d = Path.GetPathRoot(Environment.SystemDirectory).Substring(0, 2);
                using (var q = new ManagementObjectSearcher(@"root\cimv2\Security\MicrosoftVolumeEncryption", "SELECT ProtectionStatus FROM Win32_EncryptableVolume WHERE DriveLetter='" + d + "'"))
                    foreach (ManagementObject o in q.Get()) { int s = Convert.ToInt32(o["ProtectionStatus"]); return s == 0 ? 0 : s == 1 ? 1 : 2; }
                return 0;
            }
            catch (ManagementException e) { if (e.ErrorCode == ManagementStatus.InvalidNamespace) return 0; Engine.Log("bitlocker: " + e.Message); return 2; }     // this Windows has no BitLocker
            catch (Exception e) { Engine.Log("bitlocker: " + e.Message); return 2; }
        }
        public override SetupFacts Facts()
        {
            var f = new SetupFacts(); f.SafeMode = GetSystemMetrics(67) != 0; Power1 p; f.OnBattery = GetSystemPowerStatus(out p) && p.Ac == 0;
            using (var q = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_VideoController")) f.Card = q.Get().Cast<ManagementObject>().Any(o => Convert.ToString(o["PNPDeviceID"]).StartsWith(@"PCI\VEN_10DE", StringComparison.OrdinalIgnoreCase));
            const string cv = @"SOFTWARE\Microsoft\Windows\CurrentVersion\"; f.Updates = Has(cv + @"Component Based Servicing\RebootPending") || Has(cv + @"Component Based Servicing\PackagesPending") || Has(cv + @"WindowsUpdate\Auto Update\RebootRequired");
            f.Free = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)).AvailableFreeSpace; f.Cs2 = Process.GetProcessesByName("cs2").Length > 0; f.BitLocker = BitLocker(); return f;
        }
        public override string Card()
        {
            for (int i = 0; i < 6; i++)
            {
                using (var q = new ManagementObjectSearcher("SELECT Name, PNPDeviceID, DriverVersion, ConfigManagerErrorCode FROM Win32_VideoController"))
                    foreach (ManagementObject o in q.Get())
                    {
                        if (!Convert.ToString(o["PNPDeviceID"]).StartsWith(@"PCI\VEN_10DE", StringComparison.OrdinalIgnoreCase) || !Convert.ToString(o["Name"]).Contains("NVIDIA")) continue;
                        int e = Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0); if (e == 0 || e == 14) return Drv.Short(Convert.ToString(o["DriverVersion"]));     // 14 = works after a restart
                    }
                if (!serving) return null; Thread.Sleep(5000);
            }
            return null;
        }
        // read from the .inf files: the output of pnputil is translated
        public static bool FromNvidia(string text)
        {
            var p = Regex.Match(text, @"^\s*Provider\s*=\s*(%?)([^%\r\n;]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase); if (!p.Success) return false;
            var who = p.Groups[2].Value.Trim(); if (p.Groups[1].Value == "%") { var m = Regex.Match(text, @"^\s*" + Regex.Escape(who) + @"\s*=\s*""?([^""\r\n]*)", RegexOptions.Multiline | RegexOptions.IgnoreCase); who = m.Groups[1].Value; }
            return who.Trim(' ', '"').StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase);
        }
        public static bool OurInf(string text)
        {
            var c = Regex.Match(text, @"^\s*ClassGuid\s*=\s*""?(\{[0-9a-fA-F-]+\})", RegexOptions.Multiline | RegexOptions.IgnoreCase); if (!c.Success || !FromNvidia(text)) return false; var g = c.Groups[1].Value.ToLowerInvariant();
            return g == "{4d36e968-e325-11ce-bfc1-08002be10318}" || g == "{4d36e96c-e325-11ce-bfc1-08002be10318}" && text.IndexOf(@"HDAUDIO\", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        public override List<string> Infs()
        {
            var l = new List<string>(); foreach (var f in Directory.GetFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF"), "oem*.inf")) try { if (OurInf(File.ReadAllText(f))) l.Add(Path.GetFileName(f)); } catch (IOException e) { Log(Path.GetFileName(f) + ": " + e.Message); }
            return l;
        }
        // ---- full cleanup
        Cleaner cleaner; Cleaner Clean1 { get { return cleaner ?? (cleaner = new Cleaner { Log = Log, Exec = Run }); } }
        static CleanOptions Opt(SetupState s) { return new CleanOptions { KeepPhysX = s.KeepPhysX, Skip = s.Skip ?? new List<string>() }; }
        public override List<string> Packs(SetupState s) { return Clean1.Packs(Opt(s)); }
        public override List<CleanItem> Look(SetupState s) { return Clean1.Look(Opt(s)); }
        public override void Quiet(SetupState s) { Clean1.Quiet(); }
        public override string Erase(SetupState s, CleanItem i, double minutes) { return Clean1.Erase(i, Opt(s), minutes); }
        public override bool Visible() { return Facts().Card; }
        public override string BadOld(SetupState s)
        {
            if (s.Old == null) return null; if (!HasOld) return "збереженої копії старого драйвера немає"; var t = new SetupState(); Count(OldDir, t);
            return t.Files != s.OldFiles || t.Bytes != s.OldBytes ? "збережена копія старого драйвера неповна" : !OldHas(s.Old) ? "у збереженій копії немає драйвера " + s.Old : null;
        }
        // the display driver of that version with its signed catalogue
        bool OldHas(string version)
        {
            foreach (var f in Directory.GetFiles(OldDir, "*.inf", SearchOption.AllDirectories)) { var t = File.ReadAllText(f); if (!OurInf(t) || t.IndexOf("{4D36E968-", StringComparison.OrdinalIgnoreCase) < 0) continue; var m = Regex.Match(t, @"^\s*DriverVer\s*=\s*[\d/]+\s*,\s*([\d.]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase); if (m.Success && Drv.Short(m.Groups[1].Value) == version && Directory.GetFiles(Path.GetDirectoryName(f), "*.cat").Length > 0) return true; }
            return false;
        }
        static void Count(string dir, SetupState s) { var f = new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories); s.Files = f.Length; s.Bytes = f.Sum(x => x.Length); }
        public override string BadFiles(SetupState s)
        {
            if (!Directory.Exists(New)) return "розпакованого драйвера немає на диску"; var t = new SetupState(); Count(New, t);
            return t.Files != s.Files || t.Bytes != s.Bytes ? "файли драйвера на диску неповні" : !Drv.Signed(Path.Combine(New, "setup.exe")) ? "підпис інсталятора не від NVIDIA" : null;
        }
        // "617.14" from the display .inf of the unpacked package
        public static string VersionOf(string dir)
        {
            foreach (var f in Directory.GetFiles(Path.Combine(dir, "Display.Driver"), "nv*.inf")) { var m = Regex.Match(File.ReadAllText(f), @"^\s*DriverVer\s*=\s*[\d/]+\s*,\s*([\d.]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase); if (m.Success) return Drv.Short(m.Groups[1].Value); }
            return null;
        }

        // ---- before the restart, called after the download. Nothing starts by itself after this: see Arm
        public SetupState Prepare(string package, Drv.Parts parts, bool tweaks, bool full, Action<string> say)
        {
            var why = DrvSetup.Why(Facts(), false); if (why != null) throw new Exception(why);
            say("Перевіряю підпис NVIDIA…"); if (!Drv.Signed(package)) throw new Exception("файл не має дійсного підпису NVIDIA, встановлення скасовано");
            Safety.Before("встановлення драйвера NVIDIA до входу");
            if (!Safety.Lister().Any(p => p.Name.StartsWith(Safety.Prefix) && p.At > DateTime.Now.AddMinutes(-45))) throw new Exception("для цього способу потрібна точка відновлення Windows, а створити її не вдалося");
            try
            {
                Clean(); Directory.CreateDirectory(Root); say("Розпаковую потрібні частини…"); bool usb = full && Clean1.HasUsbC(); bool brings = Drv.Unpack(package, New, parts, usb ? Cleaner.UsbC : null);
                var s = new SetupState { Version = VersionOf(New), Old = Card(), Tweaks = tweaks, Full = full, KeepPhysX = full && !parts.PhysX, Skip = usb && !brings ? new List<string> { Cleaner.UsbC } : new List<string>() }; Count(New, s); if (s.Version == null) throw new Exception("не вдалося прочитати версію драйвера в пакеті");
                say("Зберігаю копію драйвера, який стоїть зараз…"); int n = 0;
                if (s.Old != null) foreach (var i in full ? Packs(s) : Infs()) { var to = Path.Combine(OldDir, (++n).ToString()); Directory.CreateDirectory(to); Engine.Run("pnputil.exe", "/export-driver " + i + " \"" + to + "\"", true); }
                if (s.Old != null && !HasOld) throw new Exception("не вдалося зберегти копію драйвера, який стоїть зараз");
                if (full && s.Old != null) { var t = new SetupState(); Count(OldDir, t); s.OldFiles = t.Files; s.OldBytes = t.Bytes; why = BadOld(s); if (why != null) throw new Exception(why); }
                s.Pins = Dev.Scan().Where(d => d.Kind == "Відеокарта" || d.Kind == "Звук").Select(d => new SetupPin { Id = d.Id, Core = d.Core, High = d.High }).ToList();
                var p0 = Catalog.Build().FirstOrDefault(t => t.Id == "p0"); s.HadP0 = p0 != null && Engine.State(p0) == 2;
                Helpers(); return s;
            }
            catch (Exception) { Clean(); throw; }
        }
        // nothing is downloaded or unpacked, so a real installation could not start from this even by mistake
        public SetupState PrepareRehearsal(Action<string> say)
        {
            var why = DrvSetup.Why(Facts(), false); if (why != null) throw new Exception(why); Safety.Before("репетиція встановлення драйвера");
            try { say("Готую репетицію…"); Clean(); Directory.CreateDirectory(Root); Helpers(); return new SetupState { Rehearsal = true, Version = "репетиція", Old = Card() }; } catch (Exception) { Clean(); throw; }
        }
        static void Helpers()
        {
            // copies in the protected folder: the program itself may lie where any program can replace it
            File.Copy(Assembly.GetExecutingAssembly().Location, Exe, true); using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("SharixScreen.exe")) using (var f = File.Create(Screen)) r.CopyTo(f);
        }
        public static void Clean() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }

        public override void CreateService()
        {
            Engine.Run("sc.exe", "create " + DrvSetup.Service + " binPath= \"\\\"" + Exe + "\\\" --driver-service\" start= auto error= ignore depend= Winmgmt/PlugPlay DisplayName= \"Sharix: driver installation (one time)\"", true);
            if (Convert.ToString(Read(DrvSetup.Svc, "ImagePath")) != "\"" + Exe + "\" --driver-service") throw new Exception("Windows записала службу інакше, ніж треба");
        }
        public override void RemoveService() { if (Read(DrvSetup.Svc, "ImagePath") != null) try { Engine.Run("sc.exe", "delete " + DrvSetup.Service, true); } catch (Exception e) { Log("service: " + e.Message); } }
        public static bool ServiceRuns() { try { using (var s = new ServiceController(DrvSetup.Service)) return s.Status != ServiceControllerStatus.Stopped; } catch (Exception) { return false; } }
        public override void Wait(double seconds) { Thread.Sleep((int)(seconds * 1000)); }
        public override void Restart()
        {
            for (int i = 0; i < 6; i++) { if (Run("shutdown.exe", "/r /t 5 /d p:2:4", 1) == 0) return; Thread.Sleep(10000); }
            Log("ERROR restart did not start");
        }

        // ---- inside the service
        bool serving; volatile bool over; int step, from, to; double expect; string text = ""; Stopwatch since = Stopwatch.StartNew();
        [DllImport("cfgmgr32.dll")] static extern uint CMP_WaitNoPendingInstallEvents(uint ms);
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
        public override void Settle() { Thread.Sleep(15000); CMP_WaitNoPendingInstallEvents(90000); }
        public override void Settings(SetupState s)
        {
            Hw.LoadCpu(); Safety.Off = true; Journal.Off = true;                         // the restore point was made before the restart; the journal belongs to the user
            Drv.After((s.Pins ?? new List<SetupPin>()).Select(p => new Dev { Id = p.Id, Core = p.Core, High = p.High }).ToList(), s.HadP0);
        }
        public override void Tell(int step1, int from1, int to1, double minutes, string text1) { lock (gate) { step = step1; from = from1; to = to1; expect = minutes; text = text1; since = Stopwatch.StartNew(); } Pulse(); }
        // the installer does not report progress: the line slows down towards the end of a step and never passes it
        public static double Ease(int from, int to, double expect, double minutes) { return expect <= 0 ? to : from + (to - from) * (1 - Math.Exp(-1.6 * minutes / expect)); }
        void Pulse()
        {
            string s; lock (gate) s = DateTime.UtcNow.Ticks + "|" + step + "|" + (int)Ease(from, to, expect, since.Elapsed.TotalMinutes) + "|" + text;
            try { using (var f = new FileStream(Status, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { var b = Encoding.UTF8.GetBytes(s); f.Write(b, 0, b.Length); } } catch (Exception) { }
        }
        public void Serve()
        {
            serving = true; Tell(1, 0, 8, 1, "Готую встановлення"); var show = new SetupScreen(this);
            new Thread(() => { while (!over) { Pulse(); try { show.Keep(); } catch (Exception e) { Log("screen: " + e.Message); } Thread.Sleep(1000); } }) { IsBackground = true }.Start();
            // whatever hangs, the PC restarts normally
            new Thread(() => { while (!over && Minutes < DrvSetup.Limit) Thread.Sleep(2000); if (over) return; Log("ERROR time limit"); try { var s = DrvSetup.Load(this); if (s != null && s.Phase == "running") { s.Message = "вийшов час, " + DrvSetup.Limit + " хвилин"; DrvSetup.Finish(this, s, "limit"); } } catch (Exception e) { Log("limit: " + e.Message); } Restart(); }) { IsBackground = true }.Start();
            SetThreadExecutionState(0x80000001); bool again = false;
            try { again = DrvSetup.Boot(this); } catch (Exception e) { Log("ERROR " + e); var s = DrvSetup.Load(this); again = s != null && s.Phase == "running"; }
            if (again) { Restart(); Thread.Sleep(120000); }
            over = true; show.Close(); try { File.Delete(Status); } catch (Exception) { }
        }
        // the command line of the service: --driver-service
        public static int Service()
        {
            if (Environment.UserInteractive || !System.Security.Principal.WindowsIdentity.GetCurrent().IsSystem) return 1;
            DrvSetup.Disarm(new SetupPc());                                              // before anything else can go wrong
            ServiceBase.Run(new SetupService()); return 0;
        }
        // the program is being removed
        public static void Forget() { var io = new SetupPc(); if (DrvSetup.Load(io) == null && io.Read(DrvSetup.Svc, "ImagePath") == null) return; DrvSetup.Recover(io, false); DrvSetup.Cancel(io); }
    }
    class SetupService : ServiceBase
    {
        public SetupService() { ServiceName = DrvSetup.Service; CanStop = false; }
        protected override void OnStart(string[] a) { new Thread(() => { try { new SetupPc().Serve(); } catch (Exception e) { new SetupPc().Log("ERROR service: " + e); } Stop(); }).Start(); }
    }

    // keeps the picture on the screen: on the sign-in desktop, and on the user's desktop if Windows signs in by itself
    class SetupScreen
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Startup { public int Size; public string R1, Desktop, Title; public int X, Y, W, H, Cx, Cy, Fill, Flags; public short Show, R2; public IntPtr R3, In, Out, Err; }
        [StructLayout(LayoutKind.Sequential)] struct Proc { public IntPtr P, T; public int Pid, Tid; }
        [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSQueryUserToken(uint s, out IntPtr t);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr t);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr t, uint access, IntPtr a, int level, int type, out IntPtr n);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr t, int kind, ref uint v, int size);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessAsUser(IntPtr t, string app, StringBuilder cmd, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string dir, ref Startup s, out Proc p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        readonly SetupPc io; Process now; string where = ""; int starts; public SetupScreen(SetupPc io) { this.io = io; }
        public void Keep()
        {
            uint s = WTSGetActiveConsoleSessionId(); if (s == 0xFFFFFFFF || s == 0) return; IntPtr user; bool signed = WTSQueryUserToken(s, out user);
            try
            {
                string want = s + (signed ? "u" : "w"); if (now != null && !now.HasExited && want == where) return; if (want != where) starts = 0; if (starts >= 5) { where = want; return; } Close(); starts++; where = want;
                IntPtr t = user; if (!signed) { IntPtr own; if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x02000000, out own)) throw new System.ComponentModel.Win32Exception(); try { if (!DuplicateTokenEx(own, 0x02000000, IntPtr.Zero, 2, 1, out t)) throw new System.ComponentModel.Win32Exception(); } finally { CloseHandle(own); } }
                try
                {
                    if (!signed && !SetTokenInformation(t, 12, ref s, 4)) throw new System.ComponentModel.Win32Exception();
                    var si = new Startup { Desktop = signed ? @"winsta0\default" : @"winsta0\winlogon" }; si.Size = Marshal.SizeOf(typeof(Startup)); Proc p;
                    if (!CreateProcessAsUser(t, SetupPc.Screen, new StringBuilder("\"" + SetupPc.Screen + "\" \"" + SetupPc.Status + "\""), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, SetupPc.Root, ref si, out p)) throw new System.ComponentModel.Win32Exception();
                    now = Process.GetProcessById(p.Pid); CloseHandle(p.P); CloseHandle(p.T); io.Log("screen shown, " + si.Desktop);
                }
                finally { if (!signed) CloseHandle(t); }
            }
            finally { if (signed) CloseHandle(user); }
        }
        public void Close() { if (now == null) return; try { if (!now.HasExited) now.Kill(); } catch (Exception) { } now.Dispose(); now = null; }
    }
}
