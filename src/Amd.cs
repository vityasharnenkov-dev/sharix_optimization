// AMD: graphics drivers with settings, and the chipset driver for this motherboard. Lists come from amd.com.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public static class Amd
    {
        const string Site = "https://www.amd.com", Agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)", Cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"; public const string Maker = @"(^|, )O=""?Advanced Micro Devices";
        static string Get(string url)
        {
            var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = Agent; r.Timeout = r.ReadWriteTimeout = 30000; r.Headers["Accept-Language"] = "en-US"; r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var a = r.GetResponse()) using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return WebUtility.HtmlDecode(s.ReadToEnd());
        }
        public static bool Official(string url) { Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https" && u.Host == "drivers.amd.com" && u.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase); }

        // ---- which product page belongs to this PC
        static Dictionary<string, string> index;                  // page address -> product name
        static Dictionary<string, string> Index()
        {
            if (index != null) return index; var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(Get(Site + "/en/support/download/drivers.html"), "\"url\":\"([^\"]*/support/downloads/drivers\\.html/[^\"]+)\",(?:\"items\":\\[\\],)?\"title\":\"([^\"]*)\"")) { var u = m.Groups[1].Value; d[u.StartsWith("/") ? Site + u : u] = m.Groups[2].Value; }
            if (d.Count < 50) throw new Exception("сайт AMD змінився, список продуктів не прочитався"); return index = d;
        }
        public static string Plain(string s) { s = Regex.Replace(s ?? "", @"[™®©]|\((TM|R|C)\)", "", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"\b(AMD|Series|Graphics|Desktop)\b", "", RegexOptions.IgnoreCase); return Regex.Replace(s, @"\s+", " ").Trim().ToLowerInvariant(); }
        public static string PageFor(IDictionary<string, string> all, string gpu, string cpu)
        {
            var g = Plain(gpu); string hit = g == "radeon" || g == "" ? null : all.Where(x => x.Key.Contains("/graphics/") && Plain(x.Value) == g).Select(x => x.Key).FirstOrDefault(); if (hit != null) return hit;
            // built-in graphics have no name of their own: the driver belongs to the processor
            var c = Regex.Match(Plain(cpu), @"(ryzen|athlon)\D*[\w ]*?\d{3,5}\w*").Value; return c == "" ? null : all.Where(x => x.Key.Contains("/processors/")).Where(x => { var t = Plain(x.Value); return t == c || t.StartsWith(c + " "); }).Select(x => x.Key).FirstOrDefault();
        }
        // "B450 TOMAHAWK MAX", "ROG STRIX B650E-F", "PRIME X570-P", "B550M" -> page name of the chipset
        public static string ChipsetOf(string board) { var m = Regex.Match((board ?? "").ToUpperInvariant(), @"(?<![A-Z0-9])((?:TRX|WRX)\d{2}|[ABX]\d{3}E?)(?=M?(?![A-Z0-9]))"); if (!m.Success) m = Regex.Match((board ?? "").ToUpperInvariant(), @"(?<![A-Z0-9])((?:TRX|WRX)\d{2}|[ABX]\d{3}E?)"); return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null; }
        public static string ChipsetPage(IDictionary<string, string> all, string chip) { foreach (var c in new[] { chip, (chip ?? "").TrimEnd('e') }) { if (string.IsNullOrEmpty(c)) continue; var h = all.Keys.FirstOrDefault(k => k.Contains("/chipsets/") && k.EndsWith("/" + c + ".html", StringComparison.OrdinalIgnoreCase)); if (h != null) return h; } return null; }

        // every download on a page for this Windows; the details stand before their link
        public static List<DrvItem> Parse(string html, int windows)
        {
            var l = new List<DrvItem>(); int at = 0; string os = null;
            foreach (Match m in Regex.Matches(html, @"https?://drivers[^""'\s<>]+?\.(?:exe|zip)", RegexOptions.IgnoreCase))
            {
                var seg = Regex.Replace(Regex.Replace(html.Substring(at, m.Index - at), @"<script.*?</script>|<[^>]+>", " ", RegexOptions.Singleline), @"\s+", " "); at = m.Index + m.Length; var o = Regex.Matches(seg, @"Windows (\d+)\D{0,6}64-Bit Edition"); if (o.Count > 0) os = o[o.Count - 1].Groups[1].Value;
                if (os != windows.ToString() || !Official(m.Value) || m.Value.Contains("minimalsetup")) continue; Func<string, string> f = p => { var x = Regex.Matches(seg, p); return x.Count == 0 ? "" : x[x.Count - 1].Groups[1].Value.Trim(); };
                var v = f(@"Revision Number ((?:(?!Revision Number).)*?) File Size"); DateTime t; var date = f(@"Release Date (\d{4}-\d\d-\d\d)"); if (DateTime.TryParse(date, out t)) date = t.ToString("dd.MM.yyyy"); if (v == "" || l.Any(x => x.Url == m.Value)) continue;
                l.Add(new DrvItem { Version = v.Replace("Adrenalin ", "").Replace("2020 Edition ", ""), Date = date, Size = f(@"File Size ([\d.]+ ?[MG]B)"), Url = m.Value });
            }
            return l;
        }
        static int Win() { int b; return int.TryParse(Convert.ToString(Engine.Read("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber")), out b) && b < 22000 ? 10 : 11; }

        // ---- this PC
        static string One(string cls, string prop) { using (var q = new ManagementObjectSearcher("SELECT " + prop + " FROM " + cls)) return Convert.ToString(q.Get().Cast<ManagementObject>().Select(o => o[prop]).FirstOrDefault()); }
        public static string Board() { return One("Win32_BaseBoard", "Product"); }
        public static string Cpu() { return One("Win32_Processor", "Name"); }
        public static string Gpu() { using (var q = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController")) return q.Get().Cast<ManagementObject>().Select(o => Convert.ToString(o["Name"])).FirstOrDefault(n => Regex.IsMatch(n, @"\b(AMD|ATI|Radeon)\b", RegexOptions.IgnoreCase)); }
        public static string ClassKey() { using (var k = Registry.LocalMachine.OpenSubKey(Cls)) foreach (var n in k == null ? new string[0] : k.GetSubKeyNames().Where(x => Regex.IsMatch(x, @"^\d{4}$"))) if (Regex.IsMatch(Convert.ToString(Engine.Read("HKLM", Cls + "\\" + n, "ProviderName")), "Advanced Micro|AMD")) return Cls + "\\" + n; return null; }
        public static string InstalledGpu() { var k = ClassKey(); if (k == null) return null; var v = Convert.ToString(Engine.Read("HKLM", k, "RadeonSoftwareVersion")); return v == "" ? Convert.ToString(Engine.Read("HKLM", k, "DriverVersion")) : v; }
        public static string InstalledChipset()
        {
            foreach (var u in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" }) using (var k = Registry.LocalMachine.OpenSubKey(u)) if (k != null) foreach (var n in k.GetSubKeyNames()) if (Regex.IsMatch(Convert.ToString(Engine.Read("HKLM", u + "\\" + n, "DisplayName")), "^AMD.Chipset.(Software|Drivers)$")) return Convert.ToString(Engine.Read("HKLM", u + "\\" + n, "DisplayVersion")); return null;
        }
        public static List<DrvItem> GpuList(string gpu, string cpu)
        {
            var page = PageFor(Index(), gpu, cpu); if (page == null) throw new Exception("AMD не має в списку карти " + gpu); var l = Parse(Get(page), Win()).Where(x => !x.Url.Contains("chipset") && !x.Url.Contains("raid")).ToList();
            try { foreach (var x in Parse(Get(page.Replace("/downloads/drivers.html/", "/downloads/previous-drivers.html/")), Win())) if (l.All(y => y.Url != x.Url)) l.Add(x); } catch (WebException e) { Engine.Log("amd previous: " + e.Message); } if (l.Count == 0) throw new Exception("для цієї карти на сайті AMD немає драйверів під твою Windows"); return l;
        }
        // { driver, chipset name or null when the shared AMD package is offered }
        public static KeyValuePair<DrvItem, string> ChipsetLatest(string board)
        {
            var all = Index(); var chip = ChipsetOf(board); var page = ChipsetPage(all, chip); if (page == null) { chip = null; page = ChipsetPage(all, "x870") ?? ChipsetPage(all, "b650"); } if (page == null) throw new Exception("сторінку чіпсета на сайті AMD не знайдено");
            var d = Parse(Get(page), Win()).FirstOrDefault(x => x.Url.Contains("amd_chipset_software")); if (d == null) throw new Exception("для цього чіпсета AMD не пропонує драйвера під твою Windows"); return new KeyValuePair<DrvItem, string>(d, chip == null ? null : chip.ToUpperInvariant());
        }
        public static void Download(DrvItem d, string file, CancellationToken stop, Action<long, long> progress) { if (!Official(d.Url)) throw new Exception("адреса не з сайту AMD"); Drv.Fetch1(d.Url, file, stop, progress, Site + "/", Agent); }
        static void Check(string file) { if (!Drv.Signed(file, Maker)) throw new Exception("файл не має дійсного підпису AMD, встановлення скасовано"); }

        public static void InstallChipset(string file, string version, Action<string> say)
        {
            say("Перевіряю підпис AMD…"); Check(file); Safety.Before("драйвер чіпсета"); say("Встановлюю драйвер чіпсета, це кілька хвилин. Мишка чи звук можуть на мить зникнути…"); string was = InstalledChipset() ?? "немає"; var sum = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), @"AMD\Chipset_Software\Logs\AMD_Chipset_Software_Install_Summary.txt"); var from = DateTime.Now; int code;
            using (var p = Process.Start(new ProcessStartInfo(file, "/S") { UseShellExecute = false })) { if (!p.WaitForExit(15 * 60000)) throw new Exception("інсталятор AMD не завершився за 15 хвилин"); code = p.ExitCode; }
            // the outer installer may leave earlier than the real one: wait for its summary
            for (int i = 0; i < 180 && !(File.Exists(sum) && File.GetLastWriteTime(sum) > from); i++) Thread.Sleep(1000); Thread.Sleep(2000); var now = InstalledChipset() ?? "немає"; Engine.Log("chipset driver exit " + code + ": " + was + " -> " + now); Journal.Add("Драйвер", "Драйвер чіпсета AMD", "Було " + was + ", стало " + now, 1, null);
            if (now != version) throw new Exception("інсталятор AMD закінчив з кодом " + code + ", але стоїть " + now + ". Запусти його вручну: " + file); if (File.Exists(sum) && File.GetLastWriteTime(sum) > from && Regex.IsMatch(File.ReadAllText(sum), @"Install\s*:\s*Fail", RegexOptions.IgnoreCase)) throw new Exception("частина драйверів чіпсета не встановилась. Подробиці: " + sum);
        }
        // full = AMD's own window with everything; otherwise only the display driver, without AMD Software
        public static void InstallGpu(string file, bool full, Action<string> say)
        {
            if (Process.GetProcessesByName("cs2").Length > 0) throw new Exception("спершу закрий CS2"); say("Перевіряю підпис AMD…"); Check(file); Safety.Before("драйвер AMD Radeon"); string was = InstalledGpu() ?? "немає", note = "";
            if (full) { say("Пройди кроки у вікні AMD…"); using (var p = Process.Start(new ProcessStartInfo(file) { UseShellExecute = false })) p.WaitForExit(); }
            else
            {
                var work = Path.Combine(Drv.Dir, "work-amd"); if (Directory.Exists(work)) Directory.Delete(work, true); Directory.CreateDirectory(work);
                try
                {
                    say("Розпаковую драйвер…"); Engine.Run("tar.exe", "-xf \"" + file + "\" -C \"" + work + "\" \"Packages/Drivers/Display\"", true); var root = Path.Combine(work, @"Packages\Drivers\Display"); var inf = Directory.GetFiles(root, "u*.inf", SearchOption.AllDirectories).FirstOrDefault(f => Regex.IsMatch(Path.GetFileName(f), @"^u\d+\.inf$", RegexOptions.IgnoreCase)); if (inf == null) throw new Exception("у пакеті немає драйвера екрана");
                    say("Встановлюю драйвер. Екран може кілька разів погаснути…"); using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), "/add-driver \"" + Path.Combine(root, "*.inf") + "\" /subdirs /install") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) { note = p.StandardOutput.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0 && p.ExitCode != 3010 && p.ExitCode != 259) throw new Exception("Windows не прийняла драйвер (код " + p.ExitCode + ")"); }
                }
                finally { try { Directory.Delete(work, true); } catch (Exception e) { Engine.Log("work folder: " + e.Message); } }
            }
            var now = InstalledGpu() ?? "немає"; Engine.Log("amd driver: " + was + " -> " + now + " " + note); Journal.Add("Драйвер", "Драйвер AMD Radeon", "Було " + was + ", стало " + now, 2, null);
        }

        // ---- settings of the Radeon driver; stored where AMD Software keeps them
        public static List<Tweak> Settings()
        {
            var l = new List<Tweak>(); var k = ClassKey(); if (k == null) return l; Func<string, string, byte[], Op> b = (p, n, v) => new Op { Hive = "HKLM", Path = p, Name = n, Kind = RegistryValueKind.Binary, Value = v }; Func<string, int, Op> d = (n, v) => new Op { Hive = "HKLM", Path = k, Name = n, Kind = RegistryValueKind.DWord, Value = v }; string u = k + @"\UMD";
            Action<string, string, string, Op[]> add = (id, t, s, o) => l.Add(new Tweak { Id = id, Group = "AMD Radeon", Title = t, Text = s, Reboot = true, ExactUndo = true, Ops = o.ToList() });
            add("amdlag", "Anti-Lag", "Менша затримка, коли гру стримує відеокарта. У CS2 краще ввімкнути Anti-Lag 2 у самій грі, а цей пункт лишити вимкненим", new[] { d("KMD_DeLagEnabled", 1) });
            add("amdvsync", "Вертикальна синхронізація завжди вимкнена", "Прибирає затримку, але картинка може розриватись", new[] { b(u, "VSyncControl", new byte[] { 0x30, 0 }) });
            add("amdtex", "Фільтрація текстур: продуктивність", "Трохи більше FPS, далекі текстури простіші", new[] { b(u, "TFQ", new byte[] { 0x32, 0 }) });
            add("amdcache", "Кеш шейдерів завжди ввімкнено", "Менше ривків, коли гра вперше показує ефект", new[] { b(u, "ShaderCache", new byte[] { 0x32, 0 }) });
            add("amdulps", "Не присипляти відеокарту", "Вимикає глибокий сон ULPS. Допомагає від чорного екрана й затримок пробудження", new[] { d("EnableUlps", 0) }); return l;
        }
    }

    public partial class Shell
    {
        public void ShowChipset() { drvTab = "Чіпсет"; }
        string drvTab; bool amdFull; bool amdAll;
        void DrvTabs(StackPanel p)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) }; foreach (var x in new[] { "NVIDIA", "AMD Radeon", "Чіпсет" }) { var n = x; var r = new RadioButton { Content = n, GroupName = "drvtab", Style = (Style)root.FindResource("Chip"), IsChecked = drvTab == n }; r.Click += async (s, e) => { if (job != "") { Say("Зачекай, поки закінчиться поточна дія."); await Go("Драйвер"); return; } drvTab = n; await Go("Драйвер"); }; w.Children.Add(r); } p.Children.Add(w);
        }
        async Task<UIElement> Driver()
        {
            if (drvTab == null) drvTab = await Task.Run(() => Drv.Gpu() == null && Amd.Gpu() != null) ? "AMD Radeon" : "NVIDIA"; return drvTab == "NVIDIA" ? await DriverNvidia() : drvTab == "Чіпсет" ? await DriverChipset() : await DriverAmd();
        }
        // progress of the running job; true when the page should show nothing else
        bool JobCard(StackPanel p)
        {
            if (job == "") return false; var bar = new ProgressBar { Height = 8, Maximum = 1, Foreground = B("Accent"), Background = B("Bg2"), BorderThickness = new Thickness(0), Margin = new Thickness(0, 10, 0, 0) }; var msg = Text("", 15, "Ink"); var box = new StackPanel { Margin = new Thickness(0, 12, 0, 12) }; box.Children.Add(msg); box.Children.Add(bar);
            var stop = Btn("Зупинити", false, () => { var s = jobStop; if (s != null) s.Cancel(); return Task.FromResult(0); }); stop.Margin = new Thickness(0, 12, 0, 0); box.Children.Add(stop); Action show = () => { msg.Text = job; bar.IsIndeterminate = jobPart < 0; if (jobPart >= 0) bar.Value = jobPart; stop.Visibility = jobStop == null ? Visibility.Collapsed : Visibility.Visible; }; show(); p.Tag = show; var c = Card(box); c.Margin = new Thickness(0, 14, 0, 0); p.Children.Add(c); return true;
        }
        void AmdFetch(DrvItem d, string file)
        {
            if (File.Exists(file)) return; jobStop = new CancellationTokenSource(); var w = Stopwatch.StartNew(); long first = -1;
            Amd.Download(d, file, jobStop.Token, (h, t) => { if (first < 0) first = h; jobPart = (double)h / t; job = "Завантажую " + d.Version + ": " + Mb(h) + " з " + Mb(t) + ", " + ((h - first) / 1048576.0 / Math.Max(0.5, w.Elapsed.TotalSeconds)).ToString("0") + " МБ/с"; }); jobStop = null; jobPart = -1;
        }

        async Task<UIElement> DriverChipset()
        {
            var p = Head("Драйвер", "Драйвер чіпсета для твоєї материнської плати. Відповідає за живлення процесора, USB і PCI Express."); DrvTabs(p); string board = null, cpu = null, inst = null; await Task.Run(() => { board = Amd.Board(); cpu = Amd.Cpu(); inst = Amd.InstalledChipset(); });
            bool amd = cpu.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0; var t = Two(board, cpu.Trim()); t.Margin = new Thickness(0); p.Children.Add(Row(null, t, Text(amd ? inst ?? "не встановлено" : "Intel", 19, amd && inst == null ? "Warn" : "Ink"))); if (JobCard(p)) return p;
            if (!amd) { var i = Two("Чіпсет Intel", "Сайт Intel не дозволяє програмам завантажувати драйвер, тому відкрию офіційну сторінку. Завантаж Chipset INF Utility і запусти."); i.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, i, Btn("Відкрити сайт Intel", true, () => { Process.Start("explorer.exe", "\"https://www.intel.com/content/www/us/en/download/19347/chipset-inf-utility.html\""); return Task.FromResult(0); }))); return p; }
            var box = new StackPanel(); box.Children.Add(Text("Шукаю найновіший драйвер на сайті AMD…", 15, "Muted")); p.Children.Add(box); Func<Task> load = async () =>
            {
                try
                {
                    var r = await Task.Run(() => Amd.ChipsetLatest(board)); var d = r.Key; bool same = d.Version == inst; box.Children.Clear(); var two = Two("AMD Chipset Drivers " + d.Version + (same ? ", уже стоїть" : ""), d.Date + ", " + d.Size.Replace("MB", "МБ") + (r.Value == null ? ". Чіпсет плати не розпізнано, це спільний пакет AMD" : ". Для чіпсета " + r.Value)); two.Margin = new Thickness(0, 0, 16, 0);
                    box.Children.Add(Row(null, two, Btn(same ? "Перевстановити" : inst == null ? "Завантажити і встановити" : "Оновити", !same, async () =>
                    {
                        if (MessageBox.Show(this, "Завантажити з сайту AMD і встановити драйвер чіпсета " + d.Version + " (" + d.Size + ")?\n\nВстановлення тихе, кілька хвилин. Потім потрібне перезавантаження.\nПродовжуючи, ти приймаєш ліцензію AMD.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; var file = Drv.FileFor(d);
                        await DriverJob("Готую…", () => { AmdFetch(d, file); Installing = true; Amd.InstallChipset(file, d.Version, s => job = s); try { File.Delete(file); } catch (IOException) { } Dispatcher.Invoke(new Action(NeedReboot)); }, "Готово, драйвер чіпсета " + d.Version + " встановлено. Перезавантаж ПК.");
                    }))); Cards(box);
                }
                catch (Exception e) { Engine.Log("chipset list: " + e.Message); box.Children.Clear(); box.Children.Add(Text("Не вдалося перевірити: " + e.Message, 15, "Warn")); }
            }; var bg = load(); return p;
        }

        async Task<UIElement> DriverAmd()
        {
            var p = Head("Драйвер", "Офіційні драйвери AMD Radeon і налаштування, які зазвичай ховаються в AMD Software."); DrvTabs(p); string gpu = null, ver = null, cpu = null; List<Tweak> set = null; await Task.Run(() => { gpu = Amd.Gpu(); ver = Amd.InstalledGpu(); cpu = Amd.Cpu(); set = Amd.Settings(); });
            if (gpu == null) { p.Children.Add(Text("Відеокарти AMD на цьому ПК немає. Якщо вона з'явиться, тут будуть її драйвери й налаштування.", 15, "Muted")); return p; }
            var cur = Two(gpu, "Встановлений драйвер"); cur.Margin = new Thickness(0); p.Children.Add(Row(null, cur, Text(ver ?? "немає", 19, ver == null ? "Warn" : "Ink"))); if (JobCard(p)) return p;
            if (set.Count > 0)
            {
                p.Children.Add(H("Налаштування Radeon")); var st = await Task.Run(() => set.ToDictionary(x => x, x => Engine.State(x)));
                foreach (var x in set) { var t = x; var sw = new CheckBox { IsChecked = st[t] == 2 }; System.Windows.Automation.AutomationProperties.SetName(sw, t.Title); sw.Click += async (s, e) => { bool on = st[t] != 2, ok = await Work("Змінюю…", () => { if (on) Engine.Apply(t); else Engine.Undo(t); }, t.Title + (on ? ": увімкнено" : ": повернуто") + ". Запрацює після перезавантаження."); st[t] = await Task.Run(() => Engine.State(t)); sw.IsChecked = st[t] == 2; if (ok) NeedReboot(); }; p.Children.Add(Row(sw, Two(t.Title, t.Text), null)); }
            }
            p.Children.Add(H("Версії")); var chips = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in new[] { false, true }) { bool v = x; var c = new RadioButton { Content = v ? "Разом з AMD Software" : "Лише драйвер", GroupName = "amdfull", Style = (Style)root.FindResource("Chip"), IsChecked = amdFull == v }; c.Click += (s, e) => amdFull = v; chips.Children.Add(c); } var ct = Two("Що встановити", "Лише драйвер ставиться сам. З AMD Software відкриється вікно інсталятора AMD."); ct.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, ct, chips));
            var list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; list.Children.Add(Text("Завантажую список із сайту AMD…", 15, "Muted")); p.Children.Add(list); Action<List<DrvItem>> fill = null; fill = items =>
            {
                list.Children.Clear(); foreach (var x in items.Take(amdAll ? items.Count : 12)) { var d = x; var two = Two(d.Version + (d == items[0] ? ", найновіший" : ""), d.Date + ", " + d.Size.Replace("GB", "ГБ").Replace("MB", "МБ")); two.Margin = new Thickness(0, 0, 16, 0); list.Children.Add(Row(null, two, Btn("Встановити", d == items[0], async () =>
                    {
                        if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2."); return; } bool full = amdFull; if (MessageBox.Show(this, "Встановити драйвер AMD " + d.Version + (full ? " разом з AMD Software" : ", лише драйвер") + "?\n\nЗавантажиться " + d.Size + ". Екран може кілька разів погаснути. Закрий ігри й збережи роботу.\nПродовжуючи, ти приймаєш ліцензію AMD.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; var file = Drv.FileFor(d);
                        await DriverJob("Готую…", () => { AmdFetch(d, file); Installing = true; Amd.InstallGpu(file, full, s => job = s); Dispatcher.Invoke(new Action(NeedReboot)); }, "Встановлення закінчено. Перезавантаж ПК.");
                    }))); } Cards(list); if (!amdAll && items.Count > 12) { var m = Btn("Показати всі (" + items.Count + ")", false, () => { amdAll = true; fill(items); return Task.FromResult(0); }); m.Margin = new Thickness(0, 14, 0, 0); list.Children.Add(m); }
            };
            Func<Task> load = async () => { try { fill(await Task.Run(() => Amd.GpuList(gpu, cpu))); } catch (Exception e) { Engine.Log("amd list: " + e.Message); list.Children.Clear(); list.Children.Add(Text("Список не завантажився: " + e.Message, 15, "Warn")); } }; var bg = load(); return p;
        }
    }

    public static class AmdTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            foreach (var x in new[] { "B450 TOMAHAWK MAX (MS-7C02)=b450", "ROG STRIX B650E-F GAMING WIFI=b650e", "PRIME B550M-A II=b550", "X570 AORUS ELITE=x570", "MAG X870E TOMAHAWK WIFI=x870e", "A320M-K=a320", "TRX50 AERO D=trx50", "B650M DS3H=b650" }) { var p = x.Split('='); ck("board: " + x, Amd.ChipsetOf(p[0]) == p[1]); } ck("Intel board gives nothing", Amd.ChipsetOf("PRIME Z790-P") == null);
            ck("foreign address refused", !Amd.Official("https://drivers.amd.com.evil.com/a.exe") && !Amd.Official("http://drivers.amd.com/a.exe") && Amd.Official("https://drivers.amd.com/drivers/a.exe")); ck("card name cleaned", Amd.Plain("AMD Radeon(TM) RX 580 Series") == Amd.Plain("AMD Radeon™ RX 580"));
            var board = Amd.Board(); var c = Amd.ChipsetLatest(board); ck("chipset driver found for this board", c.Value == "B450" && Regex.IsMatch(c.Key.Version, @"^\d+(\.\d+){3}$") && Amd.Official(c.Key.Url)); o.AppendLine("     " + board + ": " + c.Key.Version + " " + c.Key.Date + " " + c.Key.Size + " installed " + Amd.InstalledChipset());
            foreach (var g in new[] { "AMD Radeon RX 6700 XT|", "AMD Radeon RX 580 Series|", "AMD Radeon RX 7800 XT|", "AMD Radeon RX 9070 XT|", "AMD Radeon(TM) Graphics|AMD Ryzen 5 5600G with Radeon Graphics" }) { var p = g.Split('|'); string er = null; List<DrvItem> l = null; try { l = Amd.GpuList(p[0], p[1]); } catch (Exception e) { er = e.Message; } ck("driver list: " + p[0] + " " + er, l != null && l.Count > 0 && l[0].Version != ""); if (l != null) o.AppendLine("     " + l.Count + " versions, newest " + l[0].Version + " " + l[0].Date + " " + l[0].Size + " " + Path.GetFileName(l[0].Url)); }
            var tmp = Path.Combine(Drv.Dir, "selftest-amd"); Directory.CreateDirectory(tmp); try { var f = Path.Combine(tmp, "x.exe"); var stop = new CancellationTokenSource(); try { Amd.Download(c.Key, f, stop.Token, (h, t) => { if (h > 2 << 20) stop.Cancel(); }); } catch (OperationCanceledException) { } var b = File.ReadAllBytes(f + ".part"); ck("AMD gives the real file", b.Length > 1 << 20 && b[0] == 'M' && b[1] == 'Z'); ck("cut file refused", !Drv.Signed(f + ".part", Amd.Maker)); } finally { Directory.Delete(tmp, true); }
            var real = @"C:\Program Files (x86)\AMD\Chipset_Software"; var ex = Directory.Exists(real) ? Directory.GetFiles(real, "AMD_Chipset_Drivers.exe", SearchOption.AllDirectories).FirstOrDefault() : null; if (ex != null) { ck("AMD signature recognised", Drv.Signed(ex, Amd.Maker)); ck("AMD is not NVIDIA", !Drv.Signed(ex)); } ck("no Radeon settings without a Radeon", Amd.Gpu() != null || Amd.Settings().Count == 0);
        }
    }
}
