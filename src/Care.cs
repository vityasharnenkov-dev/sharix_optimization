// Cleanup, autostart services and tasks, FACEIT anti-cheat readiness.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class Junk { public string Group, Title, Sub, Match; public string[] Dirs; public int MinHours; public bool Check, Bin; public long Size; }
    public class AutoItem { public string Name, Title, Cmd; public bool Task, On; }
    public class FaceitCheck { public string Title, Text, Fix; public bool? Ok; public bool Must = true; }

    public static class Care
    {
        // ---------------------------------------------------------------- junk
        public static IEnumerable<FileInfo> Files(string dir, DateTime before)
        {
            var stack = new Stack<DirectoryInfo>(); stack.Push(new DirectoryInfo(dir));
            while (stack.Count > 0)
            {
                var d = stack.Pop(); FileInfo[] fs; DirectoryInfo[] ds;
                try { if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) continue; fs = d.GetFiles(); ds = d.GetDirectories(); }
                catch (Exception) { continue; }                      // no access: leave it alone
                foreach (var s in ds) stack.Push(s);
                foreach (var f in fs) if (f.LastWriteTime < before && f.CreationTime < before && (f.Attributes & FileAttributes.ReparsePoint) == 0) yield return f;
            }
        }
        public static IEnumerable<FileInfo> Files(Junk j) { var t = DateTime.Now.AddHours(-j.MinHours); return j.Dirs.SelectMany(d => Files(d, t)).Where(f => j.Match == null || Regex.IsMatch(f.Name, j.Match, RegexOptions.IgnoreCase)); }

        [StructLayout(LayoutKind.Sequential)] struct BinInfo { public int Size; public long Bytes, Count; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref BinInfo i);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr h, string root, int flags);
        static long BinSize() { var i = new BinInfo { Size = Marshal.SizeOf(typeof(BinInfo)) }; return SHQueryRecycleBinW(null, ref i) == 0 ? i.Bytes : 0; }

        public static List<Junk> List()
        {
            string loc = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string low = Path.Combine(Path.GetDirectoryName(loc), "LocalLow"), steam = Cs2.SteamDir() ?? "C:\\NoSteam", drive = Path.GetPathRoot(win);
            const string sys = "Windows", gpu = "Відеокарта", apps = "Програми";
            // only cache folders of every browser profile: passwords, cookies, history and tabs live elsewhere
            var caches = new List<string>();
            foreach (var b in new[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data", @"Vivaldi\User Data" })
            {
                var root = Path.Combine(loc, b); if (!Directory.Exists(root)) continue;
                foreach (var p in Directory.GetDirectories(root).Where(x => Regex.IsMatch(Path.GetFileName(x), @"^(Default|Profile \d+)$"))) foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" }) caches.Add(Path.Combine(p, c));
            }
            foreach (var o in new[] { "Opera Stable", "Opera GX Stable" }) foreach (var c in new[] { @"Default\Cache", @"Default\Code Cache", "Cache", "Code Cache" }) caches.Add(Path.Combine(loc, "Opera Software", o, c));
            var ff = Path.Combine(loc, @"Mozilla\Firefox\Profiles"); if (Directory.Exists(ff)) foreach (var p in Directory.GetDirectories(ff)) caches.Add(Path.Combine(p, "cache2"));
            var l = new List<Junk> {
                new Junk { Group = sys, Title = "Тимчасові файли", Sub = "Старші за 2 дні", Dirs = new[] { Path.Combine(loc, "Temp"), Path.Combine(win, "Temp") }, MinHours = 48, Check = true },
                new Junk { Group = sys, Title = "Завантажені оновлення Windows", Sub = "Уже встановлені або застарілі, старші за 3 дні", Dirs = new[] { Path.Combine(win, @"SoftwareDistribution\Download"), Path.Combine(win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") }, MinHours = 72, Check = true },
                new Junk { Group = sys, Title = "Журнали Windows", Sub = "Старі журнали оновлень, старші за тиждень", Dirs = new[] { Path.Combine(win, @"Logs\CBS"), Path.Combine(win, @"Logs\DISM"), Path.Combine(win, @"Logs\WindowsUpdate"), Path.Combine(win, @"Logs\MoSetup") }, MinHours = 168, Check = true },
                new Junk { Group = sys, Title = "Кеш мініатюр", Sub = "Windows створить його знову", Match = @"^(thumbcache|iconcache)_.*\.db$", Dirs = new[] { Path.Combine(loc, @"Microsoft\Windows\Explorer") } },
                new Junk { Group = sys, Title = "Звіти про збої", Sub = "Не видаляй, якщо ще шукаєш причину вильоту чи перезавантаження", Dirs = new[] { Path.Combine(loc, "CrashDumps"), Path.Combine(win, "Minidump"), Path.Combine(win, "LiveKernelReports"), Path.Combine(pd, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(pd, @"Microsoft\Windows\WER\ReportQueue"), Path.Combine(loc, @"Microsoft\Windows\WER") } },
                new Junk { Group = sys, Title = "Кошик", Sub = "Після цього файли з Кошика не повернути", Dirs = new string[0], Bin = true },
                new Junk { Group = gpu, Title = "Кеш шейдерів NVIDIA і DirectX", Sub = "Після очищення ігри трохи смикаються, поки не створять його знову. Корисно після зміни драйвера", Dirs = new[] { Path.Combine(loc, @"NVIDIA\DXCache"), Path.Combine(loc, @"NVIDIA\GLCache"), Path.Combine(low, @"NVIDIA\PerDriverVersion\DXCache"), Path.Combine(loc, "D3DSCache") } },
                new Junk { Group = gpu, Title = "Інсталятори драйверів NVIDIA", Sub = "Завантажені цією програмою, UltraApp, NVIDIA App і старими інсталяторами. Сам драйвер лишається", Match = @"\.(exe|part|7z|cab|dll|inf|sys|cat|nvi|cfg|txt|bin|dl_|ex_|sy_)$", Dirs = new[] { Drv.Dir, Path.Combine(loc, @"UltraApp\Drivers\Packages"), Path.Combine(drive, "NVIDIA"), Path.Combine(pd, @"NVIDIA Corporation\Downloader") } },
                new Junk { Group = apps, Title = "Кеш браузерів", Sub = "Паролі, вкладки, історія й входи на сайти лишаються. Спершу закрий браузер", Dirs = caches.ToArray() },
                new Junk { Group = apps, Title = "Кеш Discord", Sub = "Вхід і налаштування лишаються. Спершу закрий Discord", Dirs = new[] { Path.Combine(roam, @"discord\Cache"), Path.Combine(roam, @"discord\Code Cache"), Path.Combine(roam, @"discord\GPUCache") } },
                new Junk { Group = apps, Title = "Кеш Steam", Sub = "Вебсторінки, журнали й дампи Steam. Ігри та вхід лишаються", Dirs = new[] { Path.Combine(loc, @"Steam\htmlcache\Cache"), Path.Combine(loc, @"Steam\htmlcache\Code Cache"), Path.Combine(loc, @"Steam\htmlcache\Default\Cache"), Path.Combine(loc, @"Steam\htmlcache\Default\Code Cache"), Path.Combine(steam, "logs"), Path.Combine(steam, "dumps"), Path.Combine(steam, @"appcache\httpcache") } } };
            foreach (var j in l) j.Size = j.Bin ? BinSize() : Files(j).Sum(f => f.Length);
            return l;
        }
        // freed bytes, skipped files
        public static long[] Clean(Junk j)
        {
            long freed = 0, skipped = 0;
            if (j.Bin) { long b = BinSize(); if (b > 0 && SHEmptyRecycleBinW(IntPtr.Zero, null, 7) == 0) freed = b; return new[] { freed, 0L }; }
            foreach (var f in Files(j).ToList()) try { long n = f.Length; f.Delete(); freed += n; } catch (Exception) { skipped++; }
            foreach (var d in j.Dirs) Empty(d, false, DateTime.Now.AddHours(-Math.Max(1, j.MinHours)));
            if (freed > 0) Journal.Add("Очищення", j.Title, "звільнено " + (freed >> 20) + " МБ", 0, null); Engine.Log("cleaned " + j.Title + ": " + freed + " bytes, skipped " + skipped); return new[] { freed, skipped };
        }
        static void Empty(string dir, bool self, DateTime before)
        {
            try
            {
                var d = new DirectoryInfo(dir); if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) return; bool old = d.CreationTime < before;
                foreach (var s in d.GetDirectories()) Empty(s.FullName, true, before); if (self && old && d.GetFileSystemInfos().Length == 0) d.Delete();
            }
            catch (Exception) { }
        }

        // ---------------------------------------------------------------- autostart: services and tasks that are not part of Windows
        const string Svc = @"SYSTEM\CurrentControlSet\Services\";
        static string ExeOf(string cmd) { var c = Apps.Split((cmd ?? "").Replace(@"\??\", "")); return c == null ? "" : c[0]; }
        public static bool AntiCheat(string s) { return Regex.IsMatch(s, @"faceit|vanguard|^vgc|^vgk|easyanticheat|battleye|^BEService", RegexOptions.IgnoreCase); }
        public static List<AutoItem> Auto()
        {
            var l = new List<AutoItem>(); string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
            using (var q = new ManagementObjectSearcher("SELECT Name, DisplayName, PathName, StartMode FROM Win32_Service"))
                foreach (ManagementObject o in q.Get())
                {
                    string n = Convert.ToString(o["Name"]), cmd = Convert.ToString(o["PathName"]), exe = ExeOf(cmd); bool auto = Convert.ToString(o["StartMode"]) == "Auto";
                    if (exe == "" || (!auto && !Engine.HasBackup("auto:" + n))) continue;
                    if (exe.StartsWith(win, StringComparison.OrdinalIgnoreCase) && exe.IndexOf(@"\DriverStore\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (exe.IndexOf(@"\DriverStore\", StringComparison.OrdinalIgnoreCase) >= 0) continue;                       // belongs to a driver
                    try { if (File.Exists(exe) && (FileVersionInfo.GetVersionInfo(exe).CompanyName ?? "").StartsWith("Microsoft")) continue; } catch (Exception) { }
                    l.Add(new AutoItem { Name = n, Title = Convert.ToString(o["DisplayName"]), Cmd = cmd, On = auto });
                }
            var root = Path.Combine(Environment.SystemDirectory, "Tasks");
            foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                if (f.StartsWith(root + @"\Microsoft\", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var x = File.ReadAllText(f); if (!x.Contains("<LogonTrigger") && !x.Contains("<BootTrigger")) continue;
                    var m = Regex.Match(x, @"<Command>(.*?)</Command>", RegexOptions.Singleline); l.Add(new AutoItem { Task = true, Name = f.Substring(root.Length), Title = Path.GetFileName(f), Cmd = m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Trim()) : "", On = TimerTask.Enabled(x) });
                }
                catch (Exception) { }
            }
            return l.OrderBy(x => x.Task).ThenBy(x => x.Title).ToList();
        }
        // a service becomes "manual": it no longer starts with Windows, but its program can still start it
        public static void SetAuto(AutoItem a, bool on)
        {
            Safety.Before("автозапуск " + a.Title); if (a.Task) { Engine.Run("schtasks.exe", "/change /tn \"" + a.Name + "\" /" + (on ? "enable" : "disable"), true); Journal.Add("Автозапуск", a.Title, on ? "увімкнено" : "вимкнено", 1, null); Engine.Log("autostart task " + a.Name + " " + on); return; }
            var t = new Tweak { Id = "auto:" + a.Name, Title = a.Title, ExactUndo = true }; t.Ops.Add(new Op { Hive = "HKLM", Path = Svc + a.Name, Name = "Start", Kind = RegistryValueKind.DWord, Value = 3, Default = 2 });
            if (on) Engine.Undo(t); else Engine.Apply(t);
        }

        // ---------------------------------------------------------------- FACEIT
        static ManagementObject First(string scope, string query) { try { using (var q = new ManagementObjectSearcher(scope, query)) return q.Get().Cast<ManagementObject>().FirstOrDefault(); } catch (Exception e) { Engine.Log("faceit wmi: " + e.Message); return null; } }
        static bool Has(object list, int v) { var a = list as Array; return a != null && a.Cast<object>().Any(x => Convert.ToInt32(x) == v); }
        const string Dg = @"SYSTEM\CurrentControlSet\Control\DeviceGuard", Ci = @"SYSTEM\CurrentControlSet\Control\CI\Config";

        public static Tweak Vbs(bool memory)
        {
            var t = new Tweak { Id = memory ? "faceit-hvci" : "faceit-vbs", Title = memory ? "FACEIT: цілісність пам'яті" : "FACEIT: VBS", Reboot = true, ExactUndo = true };
            t.Ops.Add(new Op { Hive = "HKLM", Path = Dg, Name = "EnableVirtualizationBasedSecurity", Kind = RegistryValueKind.DWord, Value = 1 });
            t.Ops.Add(new Op { Hive = "HKLM", Path = Dg, Name = "RequirePlatformSecurityFeatures", Kind = RegistryValueKind.DWord, Value = 1 });
            if (memory) t.Ops.Add(new Op { Hive = "HKLM", Path = Dg + @"\Scenarios\HypervisorEnforcedCodeIntegrity", Name = "Enabled", Kind = RegistryValueKind.DWord, Value = 1 });
            return t;
        }
        public static Tweak Blocklist() { var t = new Tweak { Id = "faceit-blocklist", Title = "FACEIT: список небезпечних драйверів", Reboot = true, ExactUndo = true }; t.Ops.Add(new Op { Hive = "HKLM", Path = Ci, Name = "VulnerableDriverBlocklistEnable", Kind = RegistryValueKind.DWord, Value = 1 }); return t; }
        public static string FaceitDir() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FACEIT AC"); }

        public static List<FaceitCheck> Faceit()
        {
            var l = new List<FaceitCheck>(); Action<string, bool?, string, string, bool> add = (t, ok, s, fix, must) => l.Add(new FaceitCheck { Title = t, Ok = ok, Text = s, Fix = fix, Must = must });
            bool inst = Directory.Exists(FaceitDir()) || Apps.KeyExists("HKLM", Svc + "FACEIT") || Apps.KeyExists("HKLM", Svc + "FACEITService");
            add("Античит FACEIT встановлено", inst, inst ? "Після встановлення потрібне одне перезавантаження." : "Завантаж його з офіційного сайту.", inst ? null : "site", true);
            if (inst)
            {
                var off = new[] { "FACEIT", "FACEITService" }.Where(s => Engine.Same(Engine.Read("HKLM", Svc + s, "Start"), 4)).ToList();
                add("Служби античита не вимкнено", off.Count == 0, off.Count == 0 ? "" : "Вимкнено: " + string.Join(", ", off), off.Count == 0 ? null : "service", true);
            }
            var sb = Engine.Read("HKLM", @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled"); bool uefi = Engine.Same(Engine.Read("HKLM", @"SYSTEM\CurrentControlSet\Control", "PEFirmwareType"), 2) || sb != null;
            add("Secure Boot", Engine.Same(sb, 1), Engine.Same(sb, 1) ? "Увімкнено, режим UEFI." : "BIOS: Settings, Advanced, Windows OS Configuration, Secure Boot. Режим завантаження має бути UEFI" + (uefi ? " (зараз UEFI)." : ". Зараз старий режим Legacy: спершу диск треба перевести в GPT, інакше Windows не запуститься."), null, true);
            var tpm = First(@"root\cimv2\Security\MicrosoftTpm", "SELECT * FROM Win32_Tpm"); string spec = tpm == null ? "" : Convert.ToString(tpm["SpecVersion"]).Split(',')[0];
            add("TPM 2.0", tpm != null && spec.StartsWith("2") && Equals(tpm["IsEnabled_InitialValue"], true), tpm == null ? "Не знайдено. BIOS: Settings, Security, Trusted Computing, AMD fTPM." : "Версія " + spec + ".", null, true);
            var dg = First(@"root\Microsoft\Windows\DeviceGuard", "SELECT * FROM Win32_DeviceGuard"); bool vbs = dg != null && Convert.ToInt32(dg["VirtualizationBasedSecurityStatus"]) == 2, hv = dg != null && Has(dg["SecurityServicesRunning"], 2), io = dg != null && Has(dg["AvailableSecurityProperties"], 3);
            var cpu = First(@"root\cimv2", "SELECT VirtualizationFirmwareEnabled FROM Win32_Processor"); bool virt = vbs || (cpu != null && Equals(cpu["VirtualizationFirmwareEnabled"], true));
            add("Віртуалізація процесора (SVM)", virt, virt ? "Увімкнено." : "BIOS: OC, CPU Features, SVM Mode.", null, true); add("IOMMU", io, io ? "Увімкнено." : "BIOS: OC або Settings, Advanced, AMD CBS, NBIO, IOMMU: Enabled, а не Auto.", null, true);
            bool vset = Engine.Same(Engine.Read("HKLM", Dg, "EnableVirtualizationBasedSecurity"), 1), hset = Engine.Same(Engine.Read("HKLM", Dg + @"\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled"), 1);
            add("VBS, захист на основі віртуалізації", vbs, vbs ? "Працює." : vset ? "Увімкнено в налаштуваннях, але не працює. Перезавантаж ПК і перевір пункти BIOS вище." : "Вимкнено. FACEIT вимагає його на частині ПК.", vbs || vset ? null : "vbs", true);
            add("Цілісність пам'яті", hv, hv ? "Працює." : hset ? "Увімкнеться після перезавантаження." : "Забирає кілька відсотків FPS. Вмикай, лише якщо FACEIT прямо про це пише.", hv || hset ? null : "hvci", false);
            var bcd = Engine.Run("bcdedit.exe", "/enum {current}", false); bool test = Regex.IsMatch(bcd, @"(?im)^testsigning\s+(yes|так|да)"), nointeg = Regex.IsMatch(bcd, @"(?im)^nointegritychecks\s+(yes|так|да)");
            add("Перевірка підпису драйверів", bcd == "" ? (bool?)null : !test && !nointeg, test || nointeg ? "Увімкнено тестовий режим Windows, античит із ним не працює." : "Тестовий режим вимкнено.", test || nointeg ? "sign" : null, true);
            bool block = !Engine.Same(Engine.Read("HKLM", Ci, "VulnerableDriverBlocklistEnable"), 0); add("Блокування небезпечних драйверів", block, block ? "Увімкнено." : "Вимкнено, античит може не запуститись.", block ? null : "block", true);
            return l;
        }
        public static void Fix(string f)
        {
            Safety.Before("виправлення для FACEIT"); if (f == "vbs" || f == "hvci") Sharix.Vbs.Release(); if (f == "vbs") Engine.Apply(Vbs(false)); else if (f == "hvci") Engine.Apply(Vbs(true)); else if (f == "block") Engine.Apply(Blocklist());
            else if (f == "sign") { Engine.Run("bcdedit.exe", "/set {current} testsigning off", true); Engine.Run("bcdedit.exe", "/set {current} nointegritychecks off", true); Engine.Log("testsigning off"); }
            else if (f == "service") foreach (var s in new[] { "FACEIT", "FACEITService" }) if (Engine.Same(Engine.Read("HKLM", Svc + s, "Start"), 4)) Engine.Run("sc.exe", "config " + s + " start= " + (s == "FACEIT" ? "system" : "demand"), true);
        }
    }

    public partial class Shell
    {
        async Task<UIElement> Clean()
        {
            var list = await Task.Run(() => Care.List()); var p = Head("Очищення", "Звільняє місце на диску. FPS від цього не росте. Файли, які зараз зайняті, пропускаються.");
            var sum = Text("", 15, "Ink"); Action count = () => sum.Text = "Вибрано " + Mb(list.Where(j => j.Check).Sum(j => j.Size)) + " з " + Mb(list.Sum(j => j.Size)); count(); p.Children.Add(sum); var boxes = new List<CheckBox>(); int first = p.Children.Count;
            foreach (var g in list.GroupBy(j => j.Group))
            {
                p.Children.Add(H(g.Key));
                foreach (var x in g)
                {
                    var j = x; var sw = new CheckBox { IsChecked = j.Check }; boxes.Add(sw); sw.Click += (a, b) => { j.Check = sw.IsChecked == true; count(); }; System.Windows.Automation.AutomationProperties.SetName(sw, j.Title);
                    p.Children.Add(Row(sw, Two(j.Title, j.Sub), Text(Mb(j.Size), 15, "Ink")));
                }
            }
            p.Children.Insert(first, new Border { Height = 12 }); p.Children.Insert(first + 1, AllRow(boxes, count)); var bs = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) };
            var go = Btn("Очистити вибране", true, async () =>
            {
                var sel = list.Where(j => j.Check && j.Size > 0).ToList(); if (sel.Count == 0) { Say("Нічого не вибрано або вже чисто."); return; }
                if (Msg.Show(this, "Видалити назавжди " + Mb(sel.Sum(j => j.Size)) + "?\n\n• " + string.Join("\n• ", sel.Select(j => j.Title)), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                long freed = 0, skipped = 0; bool ok = await Work("Очищаю…", () => { foreach (var j in sel) { var r = Care.Clean(j); freed += r[0]; skipped += r[1]; } }, ""); await Go("Очищення");
                if (ok) Say("Звільнено " + Mb(freed) + (skipped > 0 ? ". Пропущено файлів, які зараз використовуються: " + skipped + "." : "."));
            }); go.Margin = new Thickness(0, 0, 10, 0); bs.Children.Add(go);
            bs.Children.Add(Btn("Прибрати старі компоненти оновлень", false, async () =>
            {
                if (Msg.Show(this, "Windows видалить замінені версії своїх компонентів. Це триває від 2 до 20 хвилин. Програму в цей час не закривай. Продовжити?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                Installing = true; try { await Work("Windows прибирає старі компоненти, зачекай…", () => { Safety.Before("очищення компонентів Windows"); Engine.Run("Dism.exe", "/Online /Cleanup-Image /StartComponentCleanup /Quiet /NoRestart", true); Engine.Log("component cleanup"); }, "Старі компоненти прибрано."); } finally { Installing = false; }
            })); p.Children.Add(bs); return p;
        }

        async Task AutoPart(StackPanel p)
        {
            var all = await Task.Run(() => Care.Auto());
            foreach (var g in all.GroupBy(x => x.Task))
            {
                p.Children.Add(H(g.Key ? "Завдання при вході" : "Служби програм"));
                var t = Text(g.Key ? "Заплановані завдання, які стартують разом із Windows." : "Вимкнена служба не стартує з Windows, але її програма зможе запустити її сама.", 14, "Muted"); t.Margin = new Thickness(0, 0, 0, 10); p.Children.Add(t);
                foreach (var x in g)
                {
                    var a = x; bool ac = Care.AntiCheat(a.Name + " " + a.Title); var sw = new CheckBox { IsChecked = a.On }; System.Windows.Automation.AutomationProperties.SetName(sw, a.Title);
                    sw.Click += async (s, e) =>
                    {
                        bool on = sw.IsChecked == true;
                        if (!on && ac && Msg.Show(this, a.Title + " належить античиту. Без автозапуску гра може не пустити на сервер, поки не перезавантажиш ПК. Вимкнути?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) { sw.IsChecked = true; return; }
                        if (await Work("Змінюю…", () => Care.SetAuto(a, on), a.Title + (on ? ": запускатиметься з Windows." : ": більше не запускатиметься з Windows."))) a.On = on; else sw.IsChecked = a.On;
                    };
                    p.Children.Add(Row(sw, Two(a.Title, a.Cmd), ac ? Text("античит", 13, "Warn") : null));
                }
            }
        }

        async Task<UIElement> FaceitPage()
        {
            var l = await Task.Run(() => Care.Faceit()); var bad = l.Count(x => x.Must && x.Ok == false); Badge("FACEIT", bad == 0 ? "" : bad.ToString(), "Warn");
            var p = Head("FACEIT", bad == 0 ? "Усе, що перевіряє програма, готове для античита." : "Треба виправити: " + bad + ". Пункти BIOS вмикаються лише вручну, решту можна виправити тут.");
            foreach (var x in l)
            {
                var c = x; UIElement right = Text(c.Ok == null ? "невідомо" : c.Ok == true ? "готово" : c.Must ? "ні" : "вимкнено", 15, c.Ok == true ? "Good" : c.Must ? "Warn" : "Muted");
                if (c.Fix != null) right = Btn(c.Fix == "site" ? "Відкрити сайт" : c.Must ? "Виправити" : "Увімкнути", c.Must, async () =>
                {
                    if (c.Fix == "site") { Process.Start("explorer.exe", "\"https://www.faceit.com/en/anti-cheat\""); return; }
                    if (await Work("Виправляю…", () => Care.Fix(c.Fix), "")) { if (c.Fix != "service") NeedReboot(); await Go("FACEIT"); Say(c.Title + ": записано. Запрацює після перезавантаження."); }
                });
                var two = Two(c.Title, c.Text); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, right));
            }
            var back = new[] { Care.Vbs(true), Care.Vbs(false), Care.Blocklist() }.Where(t => Engine.HasBackup(t.Id)).ToList();
            if (back.Count > 0) { var u = Btn("Повернути як було", false, async () => { if (await Work("Повертаю…", () => { foreach (var t in back) Engine.Undo(t); }, "")) { NeedReboot(); await Go("FACEIT"); Say("Повернуто. Запрацює після перезавантаження."); } }); u.Margin = new Thickness(0, 18, 0, 0); p.Children.Add(u); }
            var n = Text("Вимоги FACEIT залежать від ПК і змінюються. Якщо античит показує помилку, її текст важливіший за цей список. Назви пунктів BIOS наведено для плат MSI на AMD.", 14, "Muted"); n.Margin = new Thickness(2, 16, 0, 0); p.Children.Add(n); return p;
        }
    }

    public static class CareTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            var root = Path.Combine(Path.GetTempPath(), "SharixCleanTest");
            try
            {
                Directory.CreateDirectory(root + "\\old\\deep"); Directory.CreateDirectory(root + "\\new"); File.WriteAllText(root + "\\old\\deep\\a.tmp", "12345"); File.WriteAllText(root + "\\new\\b.tmp", "1"); File.WriteAllText(root + "\\old\\keep.dat", "1"); var t = DateTime.Now.AddDays(-9);
                foreach (var f in new[] { root + "\\old\\deep\\a.tmp", root + "\\old\\keep.dat" }) { File.SetCreationTime(f, t); File.SetLastWriteTime(f, t); } Directory.SetCreationTime(root + "\\old\\deep", t);
                var r = Care.Clean(new Junk { Title = "test", Dirs = new[] { root }, MinHours = 48, Match = @"\.tmp$" });
                ck("cleanup: only old matching files", r[0] == 5 && r[1] == 0 && !File.Exists(root + "\\old\\deep\\a.tmp") && File.Exists(root + "\\new\\b.tmp") && File.Exists(root + "\\old\\keep.dat")); ck("cleanup: empty old folder removed, others kept", !Directory.Exists(root + "\\old\\deep") && Directory.Exists(root + "\\new"));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            foreach (var j in Care.List()) o.AppendLine("     junk " + j.Title + " " + (j.Size >> 20) + " MB");
            var a = Care.Auto(); ck("autostart services and tasks listed", a.Count > 0); foreach (var x in a) o.AppendLine("     auto " + (x.Task ? "task " : "service ") + x.Name + " " + x.On + " | " + x.Cmd);
            var fc = Care.Faceit(); ck("faceit checks", fc.Count >= 9); foreach (var x in fc) o.AppendLine("     faceit " + x.Title + " = " + x.Ok + " fix " + x.Fix);
        }
    }
}
