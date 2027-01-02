// NVIDIA drivers: official list, download, signature check, trimmed clean install, tweaks afterwards. Also core reservation setup.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Sharix
{
    public class DrvItem { public string Version { get; set; } public string Date { get; set; } public string Size { get; set; } public string Url { get; set; } }

    public static class Drv
    {
        // administrators-only folder: nobody can swap the package between the check and the install
        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sharix Optimization", "Drivers"); } }
        const string Cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        public static string Gpu()
        {
            using (var q = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController"))
                foreach (ManagementObject o in q.Get())
                {
                    var n = Convert.ToString(o["Name"]);
                    if (n.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) return Regex.Replace(n, @"^NVIDIA\s+", "").Trim();
                }
            return null;
        }
        // "32.0.16.1714" -> "617.14"
        public static string Short(string v)
        {
            var d = (v ?? "").Replace(".", ""); if (d.Length < 5) return null;
            d = d.Substring(d.Length - 5); return d.Substring(0, 3) + "." + d.Substring(3);
        }
        public static string Installed()
        {
            using (var q = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController"))
                foreach (ManagementObject o in q.Get()) if (Convert.ToString(o["Name"]).Contains("NVIDIA")) return Short(Convert.ToString(o["DriverVersion"]));
            return null;
        }

        // ---- list
        static string Get(string url, int seconds)
        {
            var r = (HttpWebRequest)WebRequest.Create(url); r.Timeout = r.ReadWriteTimeout = seconds * 1000; r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var a = r.GetResponse()) using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd();
        }
        static string CacheFile(bool studio) { return Path.Combine(Path.GetDirectoryName(Engine.LogFile), studio ? "drivers-studio.json" : "drivers-game.json"); }
        public static List<DrvItem> Cached(bool studio)
        {
            try { var f = CacheFile(studio); return File.Exists(f) ? new JavaScriptSerializer().Deserialize<List<DrvItem>>(File.ReadAllText(f)) : null; } catch (Exception) { return null; }
        }
        public static bool Stale(bool studio) { var f = CacheFile(studio); return !File.Exists(f) || DateTime.Now - File.GetLastWriteTime(f) > TimeSpan.FromHours(12); }

        public static List<DrvItem> Fetch(string gpu, bool studio, int count)
        {
            var x = Get("https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3", 30);
            var m = Regex.Matches(x, @"ParentID=""(\d+)""[^>]*>\s*<Name>([^<]*)</Name>\s*<Value>(\d+)<").Cast<Match>().FirstOrDefault(k => string.Equals(WebUtility.HtmlDecode(k.Groups[2].Value).Replace("NVIDIA ", "").Trim(), gpu, StringComparison.OrdinalIgnoreCase));
            if (m == null) throw new Exception("NVIDIA не має в списку карти " + gpu);
            string os = Environment.OSVersion.Version.Build >= 22000 || Convert.ToString(Engine.Read("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber")).CompareTo("22000") >= 0 ? "135" : "57";
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var d = js.Deserialize<Dictionary<string, object>>(Get("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psfid=" + m.Groups[1].Value + "&pfid=" + m.Groups[3].Value
                + "&osID=" + os + "&languageCode=1033&beta=0&isWHQL=0&dltype=-1&dch=1&upCRD=" + (studio ? 1 : 0) + "&qnf=0&sort1=1&numberOfResults=" + count, 90));
            var l = new List<DrvItem>(); object ids;
            if (d.TryGetValue("IDS", out ids))
                foreach (var o in (System.Collections.IEnumerable)ids)
                {
                    var i = (Dictionary<string, object>)((Dictionary<string, object>)o)["downloadInfo"]; DateTime t; var date = Convert.ToString(i["ReleaseDateTime"]);
                    if (DateTime.TryParse(date, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t)) date = t.ToString("dd.MM.yyyy");
                    var it = new DrvItem { Version = Convert.ToString(i["Version"]), Date = date, Size = Convert.ToString(i["DownloadURLFileSize"]), Url = Convert.ToString(i["DownloadURL"]) };
                    if (Official(it.Url)) l.Add(it);
                }
            if (l.Count == 0) throw new Exception("сайт NVIDIA повернув порожній список");
            if (count >= 100) { Directory.CreateDirectory(Path.GetDirectoryName(CacheFile(studio))); File.WriteAllText(CacheFile(studio), js.Serialize(l)); }
            return l;
        }
        public static bool Official(string url)
        {
            Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https" && u.Host.EndsWith(".download.nvidia.com", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        }

        // ---- download with resume
        public static string FileFor(DrvItem d) { return Path.Combine(Dir, Path.GetFileName(new Uri(d.Url).AbsolutePath)); }
        public static void Download(string url, string file, CancellationToken stop, Action<long, long> progress)
        {
            if (!Official(url)) throw new Exception("адреса не з сайту NVIDIA"); Fetch1(url, file, stop, progress, null, null);
        }
        // the caller has checked the address
        public static void Fetch1(string url, string file, CancellationToken stop, Action<long, long> progress, string referer, string agent)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var part = file + ".part"; long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            var r = (HttpWebRequest)WebRequest.Create(url); r.Timeout = 30000; r.ReadWriteTimeout = 30000; if (have > 0) r.AddRange(have); if (referer != null) r.Referer = referer; if (agent != null) r.UserAgent = agent;
            HttpWebResponse a;
            try { a = (HttpWebResponse)r.GetResponse(); }
            catch (WebException e)
            {
                var bad = e.Response as HttpWebResponse; if (bad == null || (int)bad.StatusCode != 416) throw;
                File.Delete(part); throw new Exception("недокачаний файл пошкоджено, натисни ще раз");
            }
            using (a)
            {
                if ((a.ContentType ?? "").StartsWith("text/")) throw new Exception("сайт віддав сторінку замість файлу, спробуй пізніше");
                if (have > 0 && a.StatusCode != HttpStatusCode.PartialContent) have = 0;
                long total = have + a.ContentLength;
                var free = new DriveInfo(Path.GetPathRoot(file)).AvailableFreeSpace; if (free < total - have + (4L << 30)) throw new Exception("на диску треба щонайменше 5 ГБ вільного місця");
                using (var s = a.GetResponseStream()) using (var f = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write))
                {
                    var b = new byte[1 << 18]; int n;
                    while ((n = s.Read(b, 0, b.Length)) > 0) { stop.ThrowIfCancellationRequested(); f.Write(b, 0, n); have += n; progress(have, total); }
                }
                if (have != total) throw new Exception("зв'язок обірвався, натисни ще раз: завантаження продовжиться");
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
        }

        // ---- signature
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] class FileInfoW { public int Size = Marshal.SizeOf(typeof(FileInfoW)); public string Path; public IntPtr H, Subject; }
        [StructLayout(LayoutKind.Sequential)] class TrustData { public int Size = Marshal.SizeOf(typeof(TrustData)); public IntPtr Policy, Sip; public int Ui = 2, Revoke = 0, Choice = 1; public IntPtr File; public int Action = 0; public IntPtr State, Url; public int Flags = 0x1000, UiContext = 0; public IntPtr Sig; }
        [DllImport("wintrust.dll")] static extern int WinVerifyTrust(IntPtr w, [MarshalAs(UnmanagedType.LPStruct)] Guid a, TrustData d);
        public static bool Signed(string file) { return Signed(file, @"(^|, )O=NVIDIA Corporation(,|$)"); }
        public static bool Signed(string file, string maker)
        {
            var fi = new FileInfoW { Path = file }; var p = Marshal.AllocHGlobal(fi.Size); Marshal.StructureToPtr(fi, p, false);
            try
            {
                if (WinVerifyTrust(new IntPtr(-1), new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"), new TrustData { File = p }) != 0) return false;
                return Regex.IsMatch(X509Certificate.CreateFromSignedFile(file).Subject, maker, RegexOptions.IgnoreCase);
            }
            catch (Exception e) { Engine.Log("signature: " + e.Message); return false; }
            finally { Marshal.DestroyStructure(p, typeof(FileInfoW)); Marshal.FreeHGlobal(p); }
        }

        // ---- unpack only what is needed
        public class Parts { public bool Panel = true, Audio = true, PhysX = true, App = false; }
        public static List<string> Keep(IEnumerable<string> top, Parts c)
        {
            var k = new List<string>();
            foreach (var t in top)
            {
                bool ok = t == "Display.Driver" || t == "NVI2" || t == "MSVCRT" || t.Contains(".") && (t.EndsWith(".exe") || t.EndsWith(".cfg") || t.EndsWith(".txt"));
                if (t == "NvCpl") ok = c.Panel; else if (t == "HDAudio") ok = c.Audio; else if (t == "PhysX") ok = c.PhysX; else if (!ok) ok = c.App;
                if (ok) k.Add(t);
            }
            // the installer checks that its licence files exist even when NVIDIA App is left out
            if (!c.App) { k.Add("NvApp/Unified_EULA"); k.Add("NvApp/PrivacyPolicy"); k.Add("NvApp/FunctionalConsent_*"); }
            return k;
        }
        public static void Unpack(string package, string to, Parts c) { Unpack(package, to, c, null); }
        // also = an .inf whose folder is needed too; returns whether the package has it
        public static string FolderOf(IEnumerable<string> names, string inf) { return inf == null ? null : names.Where(n => n.Split('/').Length == 2 && n.EndsWith("/" + inf, StringComparison.OrdinalIgnoreCase)).Select(n => n.Split('/')[0]).FirstOrDefault(); }
        public static bool Unpack(string package, string to, Parts c, string also)
        {
            var names = Engine.Run("tar.exe", "-tf \"" + package + "\"", true).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var top = names.Select(n => n.Split('/')[0]).Distinct().ToList();
            if (!top.Contains("Display.Driver") || !top.Contains("setup.exe")) throw new Exception("це не пакет драйвера NVIDIA");
            var more = FolderOf(names, also); var keep = Keep(top, c).Concat(more == null ? new string[0] : new[] { more }).Distinct().Where(k => names.Any(n => n.StartsWith(k.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)));
            Directory.CreateDirectory(to);
            Engine.Run("tar.exe", "-xf \"" + package + "\" -C \"" + to + "\" " + string.Join(" ", keep.Select(k => "\"" + k + "\"")), true);
            if (!Signed(Path.Combine(to, "setup.exe"))) throw new Exception("підпис інсталятора не від NVIDIA"); return more != null;
        }

        // ---- install
        public static void Install(string package, Parts c, bool window, bool tweaks, Action<string> say)
        {
            if (Process.GetProcessesByName("cs2").Length > 0) throw new Exception("спершу закрий CS2");
            say("Перевіряю підпис NVIDIA…"); if (!Signed(package)) throw new Exception("файл не має дійсного підпису NVIDIA, встановлення скасовано");
            var work = Path.Combine(Dir, "work"); if (Directory.Exists(work)) Directory.Delete(work, true);
            try
            {
                using (Safety.Once("встановлення драйвера NVIDIA")) {
                say("Розпаковую потрібні частини…"); Unpack(package, work, c);
                // settings that a new driver may reset
                var pins = Dev.Scan().Where(d => d.Kind == "Відеокарта" || d.Kind == "Звук").ToList();
                var p0 = Catalog.Build().FirstOrDefault(t => t.Id == "p0"); bool hadP0 = p0 != null && Engine.State(p0) == 2;
                say(window ? "Пройди кроки у вікні NVIDIA…" : "Встановлюю начисто. Екран може кілька разів погаснути…");
                string was = Installed() ?? "немає"; Engine.Log("driver install " + Path.GetFileName(package));
                int code;
                using (var p = Process.Start(new ProcessStartInfo(Path.Combine(work, "setup.exe"), window ? "-clean -noreboot" : "-s -clean -noreboot") { UseShellExecute = false, WorkingDirectory = work })) { p.WaitForExit(); code = p.ExitCode; }
                Engine.Log("driver install exit " + code + ", version now " + Installed());
                Journal.Add("Драйвер", "Встановлення драйвера NVIDIA", "Було " + was + ", стало " + (Installed() ?? "немає"), 2, null);
                if (code != 0 && code != 1) throw new Exception("інсталятор NVIDIA повернув код " + code + ". Зараз стоїть: " + (Installed() ?? "драйвера немає"));
                if (tweaks) { say("Повертаю твіки…"); After(pins, hadP0); } }
            }
            finally { try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch (Exception e) { Engine.Log("work folder: " + e.Message); } }
        }
        public static void After(List<Dev> pins, bool hadP0)
        {
            Action<string, Action> step = (n, a) => { try { a(); } catch (Exception e) { Engine.Log("ERROR after driver, " + n + ": " + e.Message); } };
            foreach (var d in Dev.Scan())
            {
                var x = d; var old = pins.FirstOrDefault(o => o.Id == x.Id);
                step("irq", () => { if (old != null && (old.Core != x.Core || old.High != x.High)) { x.NewCore = old.Core; x.NewHigh = old.High; Engine.Apply(x.ToTweak()); } });
                step("msi", () =>
                {
                    if (x.Kind != "Відеокарта" || x.Msi) return;
                    var t = new Tweak { Id = "msi:" + x.Id.Replace('\\', '/'), Title = "MSI: " + x.Name, ExactUndo = true };
                    t.Ops.Add(new Op { Hive = "HKLM", Path = x.Base + "MessageSignaledInterruptProperties", Name = "MSISupported", Kind = RegistryValueKind.DWord, Value = 1 }); Engine.Apply(t);
                });
            }
            foreach (var t in Catalog.Build())
            {
                var x = t; if (x.Id == "nvprofile" || x.Id == "nvtelemetry" || x.Id == "wudrivers" || (x.Id == "p0" && hadP0)) step(x.Id, () => { if (Engine.State(x) >= 0 && Engine.State(x) != 2) Engine.Apply(x); });
            }
        }
    }

    // ---------------------------------------------------------------- core reservation while a game runs
    public static class Cores
    {
        public static string Task = "SharixCores", Key = "Cores";
        static string Reg { get { return @"SOFTWARE\SharixOptimization\" + Key; } }
        public static bool Possible { get { return Hw.Cores >= 6 && Environment.ProcessorCount <= 64; } }
        // number of cores left for the background, 0 = off
        public static int Background()
        {
            ulong m; if (!TimerTask.Enabled(TimerTask.Xml(Task)) || !ulong.TryParse(Convert.ToString(Engine.Read("HKLM", Reg, "Background")), out m)) return 0;
            int n = 0; for (; m != 0; m >>= 1) n += (int)(m & 1); return n / Hw.PerCore;
        }
        // the other way: the game itself gets one thread of every core except core 0, nobody else is limited
        public static bool GamePossible { get { return Hw.Cores == 8 && Hw.PerCore == 2; } }
        public static bool GameOnly { get { ulong m; return Background() > 0 && ulong.TryParse(Convert.ToString(Engine.Read("HKLM", Reg, "Game")), out m) && m != 0; } }
        public static void OnGame(IEnumerable<string> games)
        {
            if (!GamePossible) throw new Exception("це перевірено лише на 8 ядрах із SMT"); Safety.Before("ядра для гри"); Off();
            using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(Reg)) { k.SetValue("Background", CpuSets.Full.ToString()); k.SetValue("Game", CpuSets.OneEach(Hw.Cores, Hw.PerCore).ToString()); k.SetValue("Games", games.ToArray(), RegistryValueKind.MultiString); }
            TimerTask.Install("SharixCores.exe", Task, Key, true); Engine.Log("ON   cores: game without core 0 and SMT");
        }
        public static List<string> Games() { return ((Engine.Read("HKLM", Reg, "Games") as string[]) ?? new string[0]).ToList(); }
        public static void On(int cores, IEnumerable<string> games)
        {
            if (!Possible || cores < 1 || cores >= Hw.Cores) throw new Exception("на цьому процесорі резерв не потрібен");
            Safety.Before("резерв ядер"); Off();
            ulong mask = (1UL << (cores * Hw.PerCore)) - 1;
            using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(Reg))
            { k.DeleteValue("Game", false); k.SetValue("Background", mask.ToString()); k.SetValue("Games", games.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), RegistryValueKind.MultiString); }
            TimerTask.Install("SharixCores.exe", Task, Key, true);
            Engine.Log("ON   cores: background " + cores);
        }
        // same settings, newer helper program
        public static void Renew(int cores) { var g = Games(); foreach (var p in Process.GetProcessesByName("SharixCores")) using (p) { p.Kill(); p.WaitForExit(3000); } CpuSets.Release(); TimerTask.Install("SharixCores.exe", Task, Key, true); Engine.Log("cores helper renewed, background " + cores + ", games " + g.Count); }
        public static void Off()
        {
            if (TimerTask.Xml(Task) != "") { Engine.Run("schtasks.exe", "/end /tn " + Task, false); Engine.Run("schtasks.exe", "/delete /f /tn " + Task, true); Engine.Log("OFF  cores"); }
            foreach (var p in Process.GetProcessesByName("SharixCores")) using (p) { p.Kill(); p.WaitForExit(3000); }
            CpuSets.Release();                                  // a stopped helper cannot do it itself
        }
    }
}