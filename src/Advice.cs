// "Поради": is the hardware working at full speed, what else helps, and popular advice that does not.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    // Windows setting "Optimizations for windowed games": one key inside a shared string, the others stay
    public static class Windowed
    {
        public static string Path1 = @"Software\Microsoft\DirectX\UserGpuPreferences"; const string Name = "DirectXUserGlobalSettings", Key = "SwapEffectUpgradeEnable";
        public static string Get(string s) { var m = Regex.Match(s ?? "", @"(?:^|;)" + Key + @"=([^;]*)"); return m.Success ? m.Groups[1].Value : null; }
        public static string With(string s, string v) { var l = (s ?? "").Split(';').Where(x => x.Trim() != "" && !x.StartsWith(Key + "=")).ToList(); if (v != null) l.Add(Key + "=" + v); return l.Count == 0 ? "" : string.Join(";", l) + ";"; }
        static string Now() { return Engine.Read("HKCU", Path1, Name) as string; }
        static void Put(string v) { var n = With(Now(), v); using (var k = Registry.CurrentUser.CreateSubKey(Path1)) if (n == "") k.DeleteValue(Name, false); else k.SetValue(Name, n); }
        public static Tweak Make(string group)
        {
            return new Tweak { Id = "windowed", Group = group, Risk = "test", Title = "Оптимізація ігор у вікні", Text = "Налаштування Windows 11 для ігор DirectX 10 і 11 у вікні або без рамки. За описом Microsoft зменшує затримку. На CS2 «На весь екран» не діє.", Available = () => Environment.OSVersion.Version.Build >= 22000, CustomState = () => Get(Now()) == "1", CustomApply = () => { var old = Get(Now()); Put("1"); return old ?? "-"; }, CustomUndo = d => Put(d == null || d == "-" ? null : d) };
        }
    }

    // Ok: true = fine, false = worth fixing, null = only information
    public class HardCheck { public string Title, Text, Tag; public bool? Ok; }
    public class Stick { public int Type, Mhz; public string Where = ""; }

    public static class Advice
    {
        public static HardCheck Channels(IList<Stick> l)
        {
            var ch = l.Select(x => Regex.Match(x.Where, @"CHANNEL[\s_-]*([A-H])", RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => m.Groups[1].Value.ToUpperInvariant()).Distinct().Count(); var c = new HardCheck { Title = "Пам'ять у двох каналах" };
            if (l.Count == 0) { c.Text = "Windows не показала планки пам'яті"; c.Tag = "невідомо"; } else if (l.Count == 1 || ch == 1) { c.Ok = false; c.Text = l.Count == 1 ? "Стоїть одна планка. Друга така сама помітно піднімає FPS у CS2, бо гра залежить від пам'яті" : "Усі планки в одному каналі. Перестав їх у слоти, вказані в інструкції до плати, зазвичай другий і четвертий від процесора"; } else if (ch >= 2) { c.Ok = true; c.Text = "Планок: " + l.Count + ", каналів: " + ch; } else { c.Text = "Планок: " + l.Count + ", але канал плата не показує"; c.Tag = "невідомо"; } return c;
        }
        public static HardCheck Speed(IList<Stick> l)
        {
            var c = new HardCheck { Title = "Швидкість пам'яті" }; int mhz = l.Count == 0 ? 0 : l.Min(x => x.Mhz), type = l.Count == 0 ? 0 : l[0].Type; if (mhz == 0 || (type != 26 && type != 34)) { c.Text = mhz == 0 ? "Не прочитано" : mhz + " МТ/с"; c.Tag = "невідомо"; return c; }
            bool low = type == 26 ? mhz < 3000 : mhz < 5200; c.Ok = !low; c.Text = (type == 26 ? "DDR4, " : "DDR5, ") + mhz + " МТ/с. " + (low ? "Схоже, профіль XMP або EXPO вимкнено. Увімкни його в BIOS, а потім перевір пам'ять у «Стрес-тесті»" : "Профіль XMP або EXPO, схоже, працює"); return c;
        }
        public static HardCheck Screen(int[] now, int max) { var c = new HardCheck { Title = "Частота монітора" }; if (now[2] <= 1 || max <= 1) { c.Text = "Не прочитано"; c.Tag = "невідомо"; return c; } c.Ok = max - now[2] <= 2; c.Text = "Зараз " + now[2] + " Гц у " + now[0] + "x" + now[1] + (c.Ok == true ? ", це максимум" : ", а монітор може " + max + ". Параметри, Система, Дисплей, Додаткові параметри дисплея"); return c; }
        public static HardCheck Link(string csv) { var m = Regex.Match(csv ?? "", @"(\d+)\s*,\s*(\d+)"); if (!m.Success) return null; int now = int.Parse(m.Groups[1].Value), max = int.Parse(m.Groups[2].Value); return new HardCheck { Title = "Лінії PCI Express відеокарти", Ok = now >= max, Text = now >= max ? "Працюють усі, x" + now : "Працює x" + now + " з x" + max + ". Перестав відеокарту у верхній слот і перевір, чи M.2 диск не забирає її лінії" }; }
        public static HardCheck Bar(string q)
        {
            Func<string, int> get = s => { var m = Regex.Match(q ?? "", s + @" Memory Usage\s*\r?\n\s*Total\s*:\s*(\d+)"); return m.Success ? int.Parse(m.Groups[1].Value) : 0; }; int fb = get("FB"), bar = get("BAR1"); if (fb == 0 || bar == 0) return null; bool on = bar >= fb / 2; return new HardCheck { Title = "Resizable BAR", Ok = on ? (bool?)true : null, Tag = on ? null : "вимкнено", Text = on ? "Увімкнено" : "Вимкнено. У деяких іграх дає кілька відсотків, заміру для CS2 ми не знайшли. Вмикається в BIOS разом із Above 4G Decoding" };
        }
        public static HardCheck Clock1(string bcd) { if (string.IsNullOrEmpty(bcd)) return null; bool bad = Regex.IsMatch(bcd, @"(?im)^useplatformclock\s+(yes|так|да)"); return new HardCheck { Title = "Таймер процесора", Ok = !bad, Text = bad ? "Увімкнено useplatformclock з порад в інтернеті: гра читає час через повільніший таймер. Прибрати: bcdedit /deletevalue useplatformclock у терміналі адміністратора, потім перезавантаж ПК" : "Стандартний, порада useplatformclock не застосована" }; }
        public static HardCheck Page(int files) { return new HardCheck { Title = "Файл підкачки", Ok = files > 0, Text = files > 0 ? "Увімкнено" : "Вимкнено. FPS від цього не росте, а ігри можуть вилітати через брак пам'яті. Увімкни автоматичний розмір" }; }

        static List<ManagementObject> Q(string q) { try { using (var s = new ManagementObjectSearcher(@"root\cimv2", q)) return s.Get().Cast<ManagementObject>().ToList(); } catch (Exception e) { Engine.Log("advice: " + e.Message); return new List<ManagementObject>(); } }
        static string Smi(string a) { try { return Clock.Smi(a); } catch (Exception) { return ""; } }
        static int Int(object o) { return o == null ? 0 : Convert.ToInt32(o); }
        public static List<HardCheck> Read()
        {
            var st = Q("SELECT * FROM Win32_PhysicalMemory").Select(o => new Stick { Type = Int(o["SMBIOSMemoryType"]), Mhz = Int(o["ConfiguredClockSpeed"]), Where = o["BankLabel"] + " " + o["DeviceLocator"] }).ToList(); var now = Scale.Now(); var l = new List<HardCheck> { Channels(st), Speed(st), Screen(now, Scale.MaxHz(now[0], now[1])) };
            if (Nv.Available()) { l.Add(Link(Smi("-i 0 --query-gpu=pcie.link.width.current,pcie.link.width.max --format=csv,noheader"))); l.Add(Bar(Smi("-i 0 -q -d MEMORY"))); } l.Add(Clock1(Engine.Run("bcdedit.exe", "/enum {current}", false))); l.Add(Page(Q("SELECT Name FROM Win32_PageFileUsage").Count)); return l.Where(x => x != null).ToList();
        }
        // measured numbers: github.com/9Erza/CS2-Optimization-Guide (7800X3D, RX 9070 XT, 3 runs, April 2026)
        public static readonly string[][] More = {
            new[] { "Контраст гравців у CS2", "Налаштування «Підвищений контраст гравців» у графіці гри. Суперників видно краще, а втрати FPS у чужому тесті не було. У файлі графіки його немає, тож увімкни в самій грі" },
            new[] { "Завантаження Steam під час гри", "Вимкни в Steam: Налаштування, Завантаження, «Дозволити завантаження під час гри». Оновлення іншої гри навантажує диск, мережу й процесор" },
            new[] { "Кабель замість Wi-Fi", "FPS не змінить, але прибирає стрибки пінгу й втрату пакетів" },
            new[] { "Античит FACEIT", "У чужому тесті він забирав близько 5% FPS (900 → 856). Поради прив'язати його до ядра 0 там не допомогли й можуть дати помилку античита" } };
        public static readonly string[][] Myths = {
            new[] { "-novid, -nojoy, -limitvsconst, r_dynamic 0", "Рядки з CS:GO. У CS2 нічого не дають, різниця в межах похибки", "не допоможе" }, new[] { "-high", "+0,2% FPS у тесті, це похибка. Високий пріоритет уже дає твік у цій програмі", "не допоможе" },
            new[] { "-threads і -mainthreadpriority 2", "CS2 сама розподіляє потоки. З -mainthreadpriority 2 у тесті стало на 6 FPS менше", "шкодить" }, new[] { "r_drawparticles 0", "Дає близько 3% FPS, але прибирає дим і вогонь. На офіційних серверах заборонено", "не для гри" },
            new[] { "Особливі плани живлення", "У тесті Balanced, High Performance й Ultimate дали 895, 891 і 893 FPS. На іншому процесорі може бути інакше, порівняй бенчмарком", "майже однаково" }, new[] { "HAGS та ігровий режим Windows", "Приблизно по +0,7% FPS у тесті, це похибка", "майже однаково" },
            new[] { "Nagle, TCPNoDelay, TcpAckFrequency", "Ці налаштування стосуються TCP, а бій у CS2 іде через UDP", "не допоможе" }, new[] { "Вимкнути файл підкачки", "FPS не росте, зате ігри вилітають, коли бракує пам'яті", "шкодить" },
            new[] { "MouseDataQueueSize, disabledynamictick, useplatformtick", "Про них багато пишуть, але замірів користі в іграх ми не знайшли", "без доказів" }, new[] { "Чистильники реєстру й пам'яті", "FPS не додають. Чистильник пам'яті викидає з неї дані, які грі доведеться читати знову", "не допоможе" } };
    }

    public partial class Shell
    {
        const string AdvicePage = "Поради";
        async Task<UIElement> AdviceView()
        {
            var l = await Task.Run(() => Advice.Read()); int bad = l.Count(x => x.Ok == false); var p = Head(AdvicePage, "Що найчастіше радять для CS2: що справді важить, а що лише повторюють. Ця сторінка нічого не змінює."); Action<string, string, UIElement> row = (a, b, r) => { var t = Two(a, b); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, r)); };
            p.Children.Add(H("Залізо на повну")); foreach (var x in l) row(x.Title, x.Text, Text(x.Tag ?? (x.Ok == true ? "добре" : "увага"), 15, x.Ok == true ? "Good" : x.Ok == false ? "Warn" : "Muted")); p.Children.Add(H("Що ще допомагає")); foreach (var x in Advice.More) row(x[0], x[1], null);
            p.Children.Add(H("Популярні поради без користі")); foreach (var x in Advice.Myths) row(x[0], x[1], Text(x[2], 14, x[2] == "шкодить" ? "Warn" : "Muted")); var n = Text("Цифри взято з чужого тесту CS2 на Ryzen 7 7800X3D і RX 9070 XT (по 3 прогони, квітень 2026). На твоєму ПК може бути інакше. Свої налаштування порівняй автотестом у «Бенчмарку».", 14, "Muted"); n.Margin = new Thickness(2, 16, 0, 0); p.Children.Add(n); Badge(AdvicePage, bad == 0 ? "" : bad.ToString(), "Warn"); return p;
        }
        async Task GameCorePart(StackPanel p)
        {
            if (!Cores.GamePossible) return; bool on = await Task.Run(() => Cores.GameOnly); p.Children.Add(H("Ядра для самої гри")); var sw = new CheckBox { IsChecked = on }; System.Windows.Automation.AutomationProperties.SetName(sw, "CS2 без ядра 0 і без SMT");
            sw.Click += async (a, b) => { bool v = sw.IsChecked == true, ok = await Work("Змінюю…", () => { if (v) Cores.OnGame(new[] { "cs2.exe" }); else { Safety.Before("ядра для гри"); Cores.Off(); } Journal.Add("Ядра", "CS2 без ядра 0 і без SMT", v ? "увімкнено" : "вимкнено", 2, null); }, v ? "Увімкнено. Діє, поки працює CS2, перезавантаження не треба." : "Вимкнено. Якщо CS2 відкрита, перезапусти її."); var said = status.Text; await Go("Ядра"); Say(said); };
            p.Children.Add(Row(sw, Two("CS2 без ядра 0 і без SMT", "SMT: одне ядро працює як два потоки. Тут гра отримує по одному потоку на ядрах 1-7, щоб потоки не заважали один одному. У чужому тесті на 7800X3D: +8% FPS і +11% 1% low. Замінює резерв вище, разом вони не працюють. Спершу порівняй автотестом у «Бенчмарку»"), Text("перевір у себе", 13, "Muted")));
        }
    }

    // pretend data; the real PC is only read
    public static class AdviceTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            Func<string, int, int, Stick> s = (w, t, m) => new Stick { Where = w, Type = t, Mhz = m }; ck("advice: memory channels", Advice.Channels(new[] { s("P0 CHANNEL A", 26, 3600), s("P0 CHANNEL B", 26, 3600) }).Ok == true && Advice.Channels(new[] { s("P0 CHANNEL A", 26, 3600), s("P0 CHANNEL A", 26, 3600) }).Ok == false && Advice.Channels(new[] { s("", 26, 3600) }).Ok == false && Advice.Channels(new[] { s("BANK 0", 26, 1), s("BANK 1", 26, 1) }).Ok == null);
            ck("advice: memory profile", Advice.Speed(new[] { s("", 26, 2133) }).Ok == false && Advice.Speed(new[] { s("", 26, 3600) }).Ok == true && Advice.Speed(new[] { s("", 34, 4800) }).Ok == false && Advice.Speed(new Stick[0]).Ok == null); ck("advice: refresh rate", Advice.Screen(new[] { 1920, 1080, 60 }, 240).Ok == false && Advice.Screen(new[] { 1920, 1080, 239 }, 240).Ok == true && Advice.Screen(new[] { 0, 0, 0 }, 0).Ok == null);
            ck("advice: PCI Express and Resizable BAR", Advice.Link("8, 16\n").Ok == false && Advice.Link("16, 16").Ok == true && Advice.Link("[N/A]") == null && Advice.Bar("    FB Memory Usage\r\n        Total : 8192 MiB\r\n    BAR1 Memory Usage\r\n        Total : 256 MiB").Ok == null && Advice.Bar("FB Memory Usage\n Total : 8192 MiB\nBAR1 Memory Usage\n Total : 8192 MiB").Ok == true && Advice.Bar("") == null); ck("advice: timer and page file", Advice.Clock1("useplatformclock        Yes").Ok == false && Advice.Clock1("disabledynamictick      Yes").Ok == true && Advice.Page(0).Ok == false);
            ck("windowed games: only its own key changes", Windowed.With("VRROptimizeEnable=0;", "1") == "VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;" && Windowed.With("SwapEffectUpgradeEnable=1;VRROptimizeEnable=0;", null) == "VRROptimizeEnable=0;" && Windowed.With("SwapEffectUpgradeEnable=1;", null) == "" && Windowed.Get("A=1;SwapEffectUpgradeEnable=0;") == "0");
            const string T = @"Software\SharixAdviceTest"; string p0 = Windowed.Path1, store = Engine.Store; Windowed.Path1 = T; Engine.Store = @"SOFTWARE\SharixOptimization\AdviceSelfTest"; try { using (var k = Registry.CurrentUser.CreateSubKey(T)) k.SetValue("DirectXUserGlobalSettings", "VRROptimizeEnable=0;"); var t = Windowed.Make(""); t.Available = null; Engine.Apply(t); bool on = Engine.State(t) == 2; Engine.Undo(t); ck("windowed games: on and back", on && Engine.State(t) == 0 && Engine.Same(Engine.Read("HKCU", T, "DirectXUserGlobalSettings"), "VRROptimizeEnable=0;")); } finally { Registry.CurrentUser.DeleteSubKeyTree(T, false); Registry.LocalMachine.DeleteSubKeyTree(Engine.Store, false); Engine.Store = store; Windowed.Path1 = p0; }
            ck("cores: one thread of each, core 0 free", CpuSets.OneEach(8, 2) == 0x5554UL && CpuSets.OneEach(4, 1) == 0xEUL); using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 3 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) { ck("cores: given to a running program", Environment.ProcessorCount < 4 || CpuSets.Of(p.Id) == 0 && CpuSets.Give(p.Id, CpuSets.OneEach(Environment.ProcessorCount / 2, 2)) && CpuSets.Of(p.Id) == CpuSets.OneEach(Environment.ProcessorCount / 2, 2)); p.WaitForExit(); } ck("cores: a missing program is refused", !CpuSets.Give(999999, 2));
            foreach (var x in Advice.Read()) o.AppendLine("     " + x.Title + ": " + (x.Ok == null ? "info" : x.Ok.ToString()) + " | " + x.Text);
        }
    }
}
