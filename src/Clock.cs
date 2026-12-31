// Locks the core clock of an NVIDIA card with the driver's own tool, and compares the choices in CS2 itself.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class ClockCard { public string Name, Driver; public int Bus, Boost, Max, Now; public List<int> Steps = new List<int>(); }
    // Mode: 0 = no lock, 1 = rated boost, 2 = near the highest; Real = the clock the card really held in the game
    public class ClockRun { public int Mode, Mhz, Real; public double Avg, Low; }
    public class ClockResult { public string At, Card; public int Best; public List<ClockRun> Runs = new List<ClockRun>(); }

    public static class Clock
    {
        public static string Key = @"SOFTWARE\SharixOptimization\Clock", TaskName = "SharixClock", File1 = Path.Combine(Path.GetDirectoryName(Engine.LogFile), "clocktest.json");
        const int Same = 3; static readonly object gate = new object(); static bool closing;
        static string Exe { get { return Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"); } }
        public static Func<string, string> Smi = Tool;             // replaced in self-tests: nothing reaches the card
        static string Tool(string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(Exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
            { var err = p.StandardError.ReadToEndAsync(); var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return Answer(p.ExitCode, o + "\n" + err.Result); }
        }
        public class Refused : Exception { public Refused(string s) : base(s) { } }
        // the tool reports some failures only in words, with a normal exit code
        public static string Answer(int code, string text)
        {
            if (Regex.IsMatch(text, @"\bclocks?\b.*not supported|not supported.*\bclocks?\b", RegexOptions.IgnoreCase)) throw new Refused("драйвер не дозволяє фіксувати частоту цієї відеокарти");
            if (code != 0 || Regex.IsMatch(text, @"insufficient permissions|unable to|failed|invalid", RegexOptions.IgnoreCase)) throw new Exception("nvidia-smi: " + (text.Trim() == "" ? "код " + code : text.Trim().Split('\n')[0].Trim())); return text;
        }

        // ---- what the card says about itself
        public static ClockCard ParseCard(string line)
        {
            var v = (line ?? "").Trim().Split('\n')[0].Split(',').Select(x => x.Trim()).ToArray(); if (v.Length != 5) return null; int now, max; int.TryParse(v[3], out now); if (!int.TryParse(v[4], out max) || max < 300) return null;
            var b = Regex.Match(v[1], @"^[0-9A-Fa-f]+:([0-9A-Fa-f]+):"); return new ClockCard { Name = v[0], Bus = b.Success ? Convert.ToInt32(b.Groups[1].Value, 16) : -1, Driver = v[2], Now = now, Max = max };
        }
        public static List<int> ParseSteps(string text) { return Regex.Matches(text ?? "", @"^\s*(\d{3,4})\s*$", RegexOptions.Multiline).Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).Distinct().OrderBy(x => x).ToList(); }
        // the nearest clock the card supports that is not above the wanted one
        public static int Snap(ClockCard c, double mhz) { var l = c.Steps.Where(x => x <= mhz).ToList(); return l.Count > 0 ? l.Last() : (int)(mhz / 15) * 15; }
        // the driver has no "highest stable clock" to ask for: use what the card held in CS2 without a lock, until then 90% of its limit
        public static int High(ClockCard c, int seen) { double want = seen > c.Boost + 15 ? Math.Min(seen, c.Max) : c.Max * 0.9; int h = Snap(c, want); return h > c.Boost + 15 ? h : 0; }
        public static ClockCard Read()
        {
            if (!File.Exists(Exe)) return null;
            try
            {
                var c = ParseCard(Smi("-i 0 --query-gpu=name,pci.bus_id,driver_version,clocks.gr,clocks.max.gr --format=csv,noheader,nounits")); if (c == null) return null; if (Str("Refused") == c.Driver) return null;
                try { c.Steps = ParseSteps(Smi("-i 0 --query-supported-clocks=gr --format=csv,noheader,nounits")); } catch (Exception e) { Engine.Log("clock steps: " + e.Message); }
                try { int b = Card.Mhz(c.Bus, 2); c.Boost = b >= 300 && b <= c.Max ? Snap(c, b) : 0; } catch (Exception e) { Engine.Log("rated clock: " + e.Message); } return c;
            }
            catch (Exception e) { Engine.Log("clock: " + e.Message); return null; }
        }
        // clocks through the driver library: starts no program, so it does not disturb a measurement
        public static class Card
        {
            [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface")] static extern IntPtr Query(uint id);
            delegate int F0(); delegate int FList([Out] IntPtr[] g, out int n); delegate int FBus(IntPtr g, out int bus); delegate int FClocks(IntPtr g, int[] data);
            static T Fn<T>(uint id) where T : class { var p = Query(id); if (p == IntPtr.Zero) throw new Exception("драйвер NVIDIA не має потрібної функції"); return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T)); }
            // type: 0 = now, 1 = rated base, 2 = rated boost
            public static int Mhz(int bus, int type)
            {
                if (Fn<F0>(0x0150E828)() != 0) return 0; var g = new IntPtr[64]; int n; if (Fn<FList>(0xE5AC921F)(g, out n) != 0) return 0; var f = Fn<FBus>(0x1BE0B8E5);
                for (int i = 0; i < n; i++) { int b; if (n > 1 && (f(g[i], out b) != 0 || b != bus)) continue; var d = new int[66]; d[0] = 264 | 2 << 16; d[1] = type; if (Fn<FClocks>(0xDCB616C3)(g[i], d) != 0 || (d[2] & 1) == 0) return 0; return d[3] / 1000; } return 0;
            }
        }

        // ---- the lock
        static object Val(string n) { return Engine.Read("HKLM", Key, n); }
        static string Str(string n) { return Val(n) as string ?? ""; }
        static int Int(string n) { var v = Val(n); return v is int ? (int)v : 0; }
        static void Put(string n, object v) { using (var k = Registry.LocalMachine.CreateSubKey(Key)) if (v == null) k.DeleteValue(n, false); else k.SetValue(n, v); }
        // the driver forgets the lock with every restart, so it is tied to this sign-in
        public static Func<string> Session = () => { int s = Process.GetCurrentProcess().SessionId; foreach (var p in Process.GetProcessesByName("winlogon")) using (p) if (p.SessionId == s) return p.StartTime.ToString("s"); return ""; };
        public static int Mode { get { return Int("Mode") > 0 && (Str("Session") == Session() || Keeps) ? Int("Mode") : 0; } }
        public static int Mhz { get { return Mode == 0 ? 0 : Int("Mhz"); } }
        public static bool Lost { get { return Int("Mode") > 0 && Mode == 0; } }
        public static int Seen { get { return Int("Seen"); } set { Put("Seen", value); } }
        static void Raw(int mhz) { lock (gate) { if (closing) throw new OperationCanceledException(); Send(mhz); } }
        static void Send(int mhz) { Smi(mhz == 0 ? "-i 0 --reset-gpu-clocks" : "-i 0 --lock-gpu-clocks=" + mhz + "," + mhz); if (Smi == Tool) Engine.Log(mhz == 0 ? "gpu clock: no lock" : "gpu clock: " + mhz); }
        public static void Set(ClockCard c, int mode, int mhz)
        {
            if (mode != 0 && (mhz < 300 || mhz > c.Max)) throw new Exception("такої частоти відеокарта не має"); int was = Mhz; Safety.Before(mode == 0 ? "Зняти фіксацію частоти відеокарти" : "Фіксація частоти відеокарти " + mhz + " МГц"); bool keep = Keeps;
            try { Raw(mode == 0 ? 0 : mhz); } catch (Refused) { Put("Refused", c.Driver); throw; }
            Put("Mode", mode); Put("Mhz", mode == 0 ? 0 : mhz); Put("Session", Session()); if (keep) { if (mode == 0) Keep(false); else Keep(true); }
            Journal.Add("Драйвер", "Частота відеокарти: " + (mode == 0 ? "без фіксації" : mhz + " МГц"), "Було: " + (was == 0 ? "без фіксації" : was + " МГц"), 1, null);
        }

        // ---- optional: the same lock again after every sign-in, through a Windows task that runs the driver's tool
        static bool? keeps; public static bool Keeps { get { if (keeps == null) keeps = TimerTask.Xml(TaskName) != ""; return keeps.Value; } }
        public static string TaskXml(int mhz)
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers><LogonTrigger><Enabled>true</Enabled><Delay>PT15S</Delay></LogonTrigger></Triggers><Principals><Principal id=\"Author\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
                + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><Enabled>true</Enabled><ExecutionTimeLimit>PT2M</ExecutionTimeLimit></Settings><Actions Context=\"Author\"><Exec><Command>" + System.Security.SecurityElement.Escape(Exe) + "</Command><Arguments>-i 0 --lock-gpu-clocks=" + mhz + "," + mhz + "</Arguments></Exec></Actions></Task>";
        }
        public static void Keep(bool on)
        {
            try
            {
                if (!on) { if (TimerTask.Xml(TaskName) != "") Engine.Run("schtasks.exe", "/delete /f /tn " + TaskName, true); return; } int mhz = Int("Mhz"); if (mhz < 300) throw new Exception("спершу вибери частоту");
                var tmp = Path.GetTempFileName(); try { File.WriteAllText(tmp, TaskXml(mhz), Encoding.Unicode); Engine.Run("schtasks.exe", "/create /f /tn " + TaskName + " /xml \"" + tmp + "\"", true); } finally { File.Delete(tmp); }
            }
            finally { keeps = null; }
        }
        // uninstalling the app leaves nothing behind
        public static void Remove() { Recover(); if (Mode > 0) Send(0); Keep(false); Registry.LocalMachine.DeleteSubKeyTree(Key, false); }

        // ---- the comparison: the clock from before is written down first, so even a crash can be repaired
        public static void Begin() { Put("Testing", Process.GetCurrentProcess().Id + ";" + Mhz); }
        public static void Try(int mhz) { if (Str("Testing") == "") throw new Exception("порівняння не почато"); Raw(mhz); }
        public static bool Restore() { lock (gate) { var t = Str("Testing"); if (t == "") return false; Send(int.Parse(t.Split(';')[1])); Put("Testing", null); return true; } }
        // at start: a comparison of a copy that is no longer running
        public static bool Recover()
        {
            var t = Str("Testing"); if (t == "") return false; int id = int.Parse(t.Split(';')[0]), me = Process.GetCurrentProcess().Id;
            if (id != me) try { using (var p = Process.GetProcessById(id)) using (var q = Process.GetCurrentProcess()) if (p.ProcessName == q.ProcessName) return false; } catch (ArgumentException) { }
            return Restore();
        }
        public static void Close() { lock (gate) closing = true; try { Restore(); } catch (Exception e) { Engine.Log("ERROR gpu clock on exit: " + e.Message); } }
        // every choice takes every place in the row once, so warming up does not help any of them; "no lock" goes first
        public static List<int> Order(IList<int> modes, int rounds) { var l = new List<int>(); for (int r = 0; r < rounds; r++) for (int i = 0; i < modes.Count; i++) l.Add(modes[(i + r) % modes.Count]); return l; }
        public static double Median(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToList(); return a.Count == 0 ? 0 : a.Count % 2 == 1 ? a[a.Count / 2] : (a[a.Count / 2 - 1] + a[a.Count / 2]) / 2; }
        public static ClockResult Sum(string card, IEnumerable<ClockRun> runs)
        {
            var r = new ClockResult { At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Card = card }; foreach (var g in runs.GroupBy(x => x.Mode).OrderBy(g => g.Key)) r.Runs.Add(new ClockRun { Mode = g.Key, Mhz = g.Max(x => x.Mhz), Real = (int)Median(g.Where(x => x.Real > 0).Select(x => (double)x.Real)), Avg = Median(g.Select(x => x.Avg)), Low = Median(g.Select(x => x.Low)) }); r.Best = Pick(r.Runs); return r;
        }
        public static double Diff(double now, double was) { return was <= 0 ? 0 : (now / was - 1) * 100; }
        // a lock must win something and lose nothing; two equal locks: the lower clock is cooler and quieter
        public static int Pick(List<ClockRun> l)
        {
            var none = l.FirstOrDefault(x => x.Mode == 0); if (none == null) return 0; var good = l.Where(x => x.Mode != 0 && Diff(x.Avg, none.Avg) > -Same && Diff(x.Low, none.Low) > -Same && (Diff(x.Avg, none.Avg) >= Same || Diff(x.Low, none.Low) >= Same)).OrderBy(x => x.Mhz).ToList(); if (good.Count == 0) return 0;
            Func<ClockRun, double> score = x => Math.Sqrt(x.Avg * x.Low); var best = good[0]; foreach (var x in good.Skip(1)) if (Diff(score(x), score(best)) >= Same) best = x; return best.Mode;
        }
        public static void Save(ClockResult r) { File.WriteAllText(File1, new JavaScriptSerializer().Serialize(r), Encoding.UTF8); }
        public static ClockResult Last() { try { return File.Exists(File1) ? new JavaScriptSerializer().Deserialize<ClockResult>(File.ReadAllText(File1)) : null; } catch (Exception e) { Engine.Log("clock result: " + e.Message); return null; } }
        public static string Name(int mode, int mhz) { return mode == 0 ? "Без фіксації" : (mode == 1 ? "Паспортна, " : "Висока, ") + mhz + " МГц"; }
    }

    public partial class Shell
    {
        bool clockTest;
        async Task ClockPart(StackPanel p)
        {
            ClockCard c = null; int mode = 0, mhz = 0, seen = 0; bool lost = false, keep = false; ClockResult last = null; await Task.Run(() => { c = Clock.Read(); if (c == null) return; mode = Clock.Mode; mhz = Clock.Mhz; lost = Clock.Lost; keep = Clock.Keeps; seen = Clock.Seen; last = Clock.Last(); }); if (c == null) return;
            int high = Clock.High(c, seen); var opts = new List<ClockRun> { new ClockRun { Mode = 0 } }; if (c.Boost > 0) opts.Add(new ClockRun { Mode = 1, Mhz = c.Boost }); if (high > 0) opts.Add(new ClockRun { Mode = 2, Mhz = high }); if (opts.Count < 2) return;
            Func<int, int, Task> set = async (m, f) => { bool ok = await Work("Змінюю частоту відеокарти…", () => Clock.Set(c, m, f), m == 0 ? "Готово, відеокарта знову сама керує частотою." : "Готово, частоту зафіксовано: " + f + " МГц."); var s = status.Text; await Go("Драйвер"); if (!ok) Say(s); };
            p.Children.Add(H("Частота відеокарти")); var chips = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in opts) { var o = x; if (o.Mode == mode && mode > 0) o.Mhz = mhz; var b = new RadioButton { Content = o.Mode == 0 ? "Без фіксації" : o.Mhz + " МГц", GroupName = "gpuclock", Style = (Style)root.FindResource("Chip"), IsChecked = o.Mode == mode, VerticalAlignment = VerticalAlignment.Center }; b.Click += async (s, e) => await set(o.Mode, o.Mhz); chips.Children.Add(b); }
            var t = Two("Фіксувати частоту відеокарти", (c.Boost > 0 ? c.Boost + " МГц: паспортна частота твоєї карти. " : "") + (high > 0 ? high + " МГц: " + (seen > c.Boost + 15 ? "стільки карта сама тримала в CS2. " : "приблизно найвища стабільна, тест її уточнить. ") : "") + "Частота менше стрибає, але FPS може й не змінитись. Це не розгін: напругу й пам'ять програма не чіпає. Під час перегріву карта все одно скине частоту" + (mode > 0 ? ". З фіксацією карта тепліша в простої" : "")); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, chips));
            if (lost) { var l = Two("Фіксація злетіла", "Після перезавантаження драйвер її забуває. Вибери частоту ще раз"); l.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, l, Text("увага", 15, "Warn"))); }
            if (mode > 0) { var sw = new CheckBox { IsChecked = keep }; System.Windows.Automation.AutomationProperties.SetName(sw, "Повертати після перезавантаження"); sw.Click += async (s, e) => { bool on = sw.IsChecked == true; await Work("Зберігаю…", () => { Safety.Before("Фіксація частоти після перезавантаження"); Clock.Keep(on); Journal.Add("Драйвер", "Фіксація частоти після перезавантаження: " + (on ? "увімкнено" : "вимкнено"), "", 0, null); }, on ? "Готово, частота повертатиметься щоразу після входу у Windows." : "Готово, після перезавантаження фіксації не буде."); var said = status.Text; await Go("Драйвер"); Say(said); }; p.Children.Add(Row(sw, Two("Повертати після перезавантаження", "Без цього фіксація діє лише до перезавантаження ПК. Завдання Windows вмикає її після входу"), null)); }
            if (Cs2.Exe() != null) { int n = opts.Count * 3; var w = Two("Яка частота краща саме в тебе", "Програма " + n + " разів запустить бенчмарк CS2, по 3 на кожен варіант, і порівняє FPS. Триває близько " + ClockMinutes(n) + " хвилин"); w.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, w, Btn("Порівняти в CS2", false, () => RunClock(c, opts)))); }
            if (last == null || last.Card != c.Name || last.Runs.Count < 2) return; p.Children.Add(H("Порівняння частот")); var none = last.Runs[0]; Func<double, double, string> d = (a, b) => { double q = Clock.Diff(a, b); return Math.Abs(q) < 3 ? "" : " (" + (q > 0 ? "+" : "") + q.ToString("0") + "%)"; };
            foreach (var x in last.Runs) { var two = Two(Clock.Name(x.Mode, x.Mhz), (x.Real > 0 ? "У грі карта тримала " + x.Real + " МГц" : "Частоту в грі не прочитано") + (x.Mode == last.Best ? ". Радимо цей варіант" : "")); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, Text("середній " + x.Avg.ToString("0") + d(x.Avg, none.Avg) + ", 1% low " + x.Low.ToString("0") + d(x.Low, none.Low), 15, x.Mode == last.Best ? "Good" : "Ink"))); }
            var best = last.Runs.First(x => x.Mode == last.Best); var v = Two(ClockVerdict(last), When(last.At) + ". Різницю до 3% рахуємо як однаковий результат"); v.Margin = new Thickness(0, 0, 16, 0); bool have = best.Mode == mode && (mode == 0 || best.Mhz == mhz); p.Children.Add(Row(null, v, have ? (UIElement)Text("стоїть зараз", 15, "Good") : Btn(best.Mode == 0 ? "Зняти фіксацію" : "Увімкнути " + best.Mhz + " МГц", true, () => set(best.Mode, best.Mhz))));
        }
        static int ClockMinutes(int runs) { return (int)Math.Ceiling(runs * 3.3 / 5) * 5; }
        public static string ClockVerdict(ClockResult r)
        {
            if (r.Best != 0) return "Найкраще: " + r.Runs.First(x => x.Mode == r.Best).Mhz + " МГц"; var n = r.Runs[0]; return r.Runs.Skip(1).All(x => Math.Abs(Clock.Diff(x.Avg, n.Avg)) < 3 && Math.Abs(Clock.Diff(x.Low, n.Low)) < 3) ? "Різниці немає, фіксація не потрібна" : "Найкраще без фіксації";
        }
        public static string ClockAsk(List<ClockRun> opts, int runs, int min) { return "Програма порівняє в CS2: " + string.Join("; ", opts.Select(x => Clock.Name(x.Mode, x.Mhz))) + ".\n\n• CS2 сама відкриється й закриється " + runs + " разів, по 3 на кожен варіант упереміш.\n• Це триває близько " + min + " хвилин.\n• Весь цей час не чіпай мишку, клавіатуру й інші програми.\n• Steam має бути запущений, а ти маєш увійти в нього.\n• Після тесту частота стане такою, як зараз. Зупинити можна будь-коли.\n\nЯкщо FPS обмежує процесор, різниці може не бути. Це теж нормальний результат.\n\nПочати?"; }
        async Task RunClock(ClockCard c, List<ClockRun> opts)
        {
            if (CsBusy()) return; var order = Clock.Order(opts.Select(x => x.Mode).ToList(), 3); int min = ClockMinutes(order.Count);
            if (Msg.Show(this, ClockAsk(opts, order.Count, min), Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (!await ReadyToRun(false)) return; benchBusy = clockTest = true; benchStop = false; bool ours = false, done = false; string end; var runs = new List<ClockRun>();
            try
            {
                benchTab = "Тест"; benchSay = "Готую порівняння…"; await Go("Бенчмарк"); await Task.Run(() => { Safety.Before("Порівняння частот відеокарти"); Clock.Begin(); });
                for (int i = 0; i < order.Count; i++)
                {
                    if (benchStop) throw new OperationCanceledException(); var o = opts.First(x => x.Mode == order[i]); string who = "Запуск " + (i + 1) + " з " + order.Count + ", " + Clock.Name(o.Mode, o.Mhz).ToLower() + ". "; benchSay = who + "Запускаю CS2…";
                    runs.Add(await Task.Run(() =>
                    {
                        Clock.Try(o.Mhz); var t = new Cs2Bench.Tail(Cs2Bench.Log); Cs2Bench.Start("+map_workshop " + Cs2Bench.Map + " " + Cs2Bench.MapName); ours = true; bool on = true; var seen = new List<double>(); Thread watch = null; Cs2Report rep; List<double> ms;
                        try { ms = Cs2Bench.Measure(t, 420, 400, 0, () => benchStop, s => { benchSay = who + s; watch = new Thread(() => { try { while (on) { int f = Clock.Card.Mhz(c.Bus, 0); if (f > 0) lock (seen) seen.Add(f); Thread.Sleep(1000); } } catch (Exception e) { Engine.Log("clock in game: " + e.Message); } }) { IsBackground = true }; watch.Start(); }, out rep); } finally { on = false; if (watch != null) watch.Join(3000); }
                        Cs2Bench.Close(); ours = false; if (rep == null) throw new Exception("CS2 не дала звіту"); lock (seen) return new ClockRun { Mode = o.Mode, Mhz = o.Mhz, Avg = rep.Avg, Low = rep.P1, Real = (int)Clock.Median(seen) };
                    }));
                    // the first run without a lock shows which clock this card really holds
                    if (i == 0 && runs[0].Real > 0) { var h = opts.FirstOrDefault(x => x.Mode == 2); int f = Clock.High(c, runs[0].Real); if (h != null && f > 0) h.Mhz = f; Clock.Seen = runs[0].Real; }
                    if (i + 1 < order.Count) { benchSay = who + "Готово. Наступний за 10 секунд"; for (int k = 0; k < 10 && !benchStop; k++) await Task.Delay(1000); }
                }
                var r = Clock.Sum(c.Name, runs); Clock.Save(r); Journal.Add("Драйвер", "Порівняння частот відеокарти в CS2", ClockVerdict(r), 0, null); done = true; end = ClockVerdict(r) + ".";
            }
            catch (OperationCanceledException) { end = "Порівняння зупинено."; } catch (Exception e) { end = "Порівняння не вийшло: " + e.Message.TrimEnd('.') + "."; Engine.Log("ERROR clock test " + e); }
            string back = await Task.Run(() => { if (ours) try { Cs2Bench.Close(); } catch (Exception e) { Engine.Log("close cs2: " + e.Message); } try { Clock.Restore(); return " Частоту повернуто, як була."; } catch (Exception e) { Engine.Log("ERROR gpu clock back: " + e); return " Частота не повернулась: перезавантаж ПК, і фіксація зникне."; } });
            benchBusy = clockTest = false; await Go(done ? "Драйвер" : "Бенчмарк"); Activate(); Say(end + back);
        }
        void ClockClosing() { if (!clockTest) return; benchStop = true; Clock.Close(); }
    }

    // nothing here touches the card: the driver's tool is replaced, settings live under a private key
    public static class ClockTest
    {
        // sample data for a picture of the page
        public static void Fake()
        {
            Clock.Key = @"SOFTWARE\SharixOptimization\ClockShot"; Clock.TaskName = "SharixClockShot"; Clock.File1 = Path.Combine(Path.GetTempPath(), "sharix-clockshot.json"); Clock.Smi = a => a.Contains("query-gpu") ? "NVIDIA GeForce RTX 3060 Ti, 00000000:26:00.0, 617.14, 1665, 2100" : "";
            Clock.Save(new ClockResult { At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Card = "NVIDIA GeForce RTX 3060 Ti", Best = 2, Runs = { new ClockRun { Avg = 680, Low = 201, Real = 1920 }, new ClockRun { Mode = 1, Mhz = 1665, Real = 1665, Avg = 672, Low = 203 }, new ClockRun { Mode = 2, Mhz = 1890, Real = 1890, Avg = 684, Low = 210 } } });
        }
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            var c = Clock.ParseCard("NVIDIA GeForce RTX 3060 Ti, 00000000:26:00.0, 617.14, 1665, 2100\n"); ck("card line read", c != null && c.Name == "NVIDIA GeForce RTX 3060 Ti" && c.Bus == 0x26 && c.Now == 1665 && c.Max == 2100 && c.Driver == "617.14"); ck("no clocks, no card", Clock.ParseCard("X, 00000000:01:00.0, 1.1, [N/A], [N/A]") == null && Clock.ParseCard("") == null);
            c.Steps = Clock.ParseSteps("2100\r\n1905\r\n1890\r\n1665\r\n1650\r\n1890\r\n[N/A]\r\n"); ck("clock list read", string.Join(",", c.Steps) == "1650,1665,1890,1905,2100"); c.Boost = 1665; ck("clock taken from the card's list", Clock.Snap(c, 1904) == 1890 && Clock.Snap(new ClockCard(), 1899) == 1890);
            ck("high clock: estimate, then the measured one", Clock.High(c, 0) == 1890 && Clock.High(c, 1920) == 1905 && Clock.High(c, 5000) == 2100); ck("high clock equal to boost is not offered", Clock.High(new ClockCard { Boost = 1800, Max = 1900 }, 0) == 0);
            Func<int, string, Type> ans = (code, s) => { try { Clock.Answer(code, s); return null; } catch (Exception e) { return e.GetType(); } }; ck("driver answers understood", ans(0, "GPU clocks set to \"(gpuClkMin 1665, gpuClkMax 1665)\" for GPU 00000000:26:00.0\nAll done.") == null && ans(0, "Setting locked GPU clocks is not supported for GPU 00000000:01:00.0.\nTreating as warning and moving on.\nAll done.") == typeof(Clock.Refused) && ans(4, "The current user does not have permission") == typeof(Exception));
            ck("order: every choice in every place", string.Join("", Clock.Order(new[] { 0, 1, 2 }, 3)) == "012120201");
            Func<int, int, double, double, ClockRun> r = (m, f, a, l) => new ClockRun { Mode = m, Mhz = f, Avg = a, Low = l }; Func<ClockRun[], int> pick = l => Clock.Pick(l.ToList());
            ck("under 3% is no difference", pick(new[] { r(0, 0, 680, 200), r(1, 1665, 695, 205), r(2, 1905, 699, 205.9) }) == 0); ck("clear winner", pick(new[] { r(0, 0, 680, 200), r(1, 1665, 685, 202), r(2, 1905, 720, 212) }) == 2); ck("equal winners: the lower clock", pick(new[] { r(0, 0, 680, 200), r(1, 1665, 710, 210), r(2, 1905, 715, 211) }) == 1); ck("more average for worse 1% low is no win", pick(new[] { r(0, 0, 680, 200), r(2, 1905, 750, 180) }) == 0);
            var sum = Clock.Sum("X", new[] { r(0, 0, 680, 200), r(1, 1665, 700, 230), r(0, 0, 100, 10), r(1, 1665, 690, 220), r(0, 0, 690, 202), r(1, 1665, 900, 10) }); ck("median of three", sum.Runs[0].Avg == 680 && sum.Runs[0].Low == 200 && sum.Runs[1].Avg == 700 && sum.Runs[1].Low == 220 && sum.Best == 1);
            ck("verdict in words", Shell.ClockVerdict(sum) == "Найкраще: 1665 МГц" && Shell.ClockVerdict(new ClockResult { Best = 0, Runs = { r(0, 0, 680, 200), r(1, 1665, 685, 201) } }).StartsWith("Різниці немає") && Shell.ClockVerdict(new ClockResult { Best = 0, Runs = { r(0, 0, 680, 200), r(1, 1665, 600, 201) } }) == "Найкраще без фіксації");
            string key = Clock.Key, task = Clock.TaskName, file = Clock.File1; var smi = Clock.Smi; var ses = Clock.Session; var sent = new List<string>(); Clock.Key = @"SOFTWARE\SharixOptimization\ClockSelfTest"; Clock.TaskName = "SharixClockSelfTest"; Clock.File1 = Path.Combine(Path.GetTempPath(), "sharix-clocktest.json"); Clock.Smi = a => { sent.Add(a); return ""; }; Clock.Session = () => "one";
            try
            {
                ck("nothing locked at first", Clock.Mode == 0 && Clock.Mhz == 0 && !Clock.Recover()); Clock.Set(c, 1, 1665); ck("lock sent and remembered", sent.Last() == "-i 0 --lock-gpu-clocks=1665,1665" && Clock.Mode == 1 && Clock.Mhz == 1665);
                Clock.Begin(); Clock.Try(0); Clock.Try(1905); ck("stop: the clock from before returns", Clock.Restore() && sent.Last() == "-i 0 --lock-gpu-clocks=1665,1665" && Clock.Mode == 1 && !Clock.Restore());
                bool no = false; try { Clock.Try(1905); } catch (Exception) { no = true; } ck("no lock outside a comparison", no); Clock.Begin(); Clock.Try(1905); using (var k = Registry.LocalMachine.CreateSubKey(Clock.Key)) k.SetValue("Testing", "999999;0"); ck("crash: the next start repairs the clock", Clock.Recover() && sent.Last() == "-i 0 --reset-gpu-clocks" && !Clock.Recover());
                Clock.Session = () => "two"; ck("after a restart the lock counts as lost", Clock.Mode == 0 && Clock.Lost); Clock.Set(c, 0, 0); ck("lock removed", sent.Last() == "-i 0 --reset-gpu-clocks" && !Clock.Lost); no = false; int count = sent.Count; try { Clock.Set(c, 2, 2500); } catch (Exception) { no = true; } ck("above the card's limit refused", no && sent.Count == count);
                Clock.Smi = a => { throw new Clock.Refused("x"); }; try { Clock.Set(c, 1, 1665); } catch (Clock.Refused) { } ck("refused lock is not remembered", Clock.Mode == 0); Clock.Smi = a => a.Contains("query-gpu") ? "X, 00000000:26:00.0, 617.14, 1665, 2100" : ""; ck("refusing driver hides the section", Clock.Read() == null);
                Clock.Smi = a => { sent.Add(a); return ""; }; Clock.Set(c, 1, 1665); var x = new System.Xml.XmlDocument(); x.LoadXml(Clock.TaskXml(1665).Replace("encoding=\"UTF-16\"", "")); ck("task text is correct", x.InnerText.Contains("nvidia-smi.exe") && x.InnerText.Contains("--lock-gpu-clocks=1665,1665")); Clock.Keep(true); Clock.Session = () => "three"; ck("kept lock survives a restart", Clock.Keeps && Clock.Mode == 1); Clock.Set(c, 0, 0); ck("removing the lock removes the task", !Clock.Keeps && TimerTask.Xml(Clock.TaskName) == "");
                Clock.Save(sum); var back = Clock.Last(); ck("result saved", back != null && back.Best == 1 && back.Runs.Count == 2 && back.Runs[1].Low == 220);
            }
            finally { try { Clock.Keep(false); } catch (Exception) { } Registry.LocalMachine.DeleteSubKeyTree(Clock.Key, false); File.Delete(Clock.File1); Clock.Key = key; Clock.TaskName = task; Clock.File1 = file; Clock.Smi = smi; Clock.Session = ses; try { Clock.Keep(false); } catch (Exception) { } }
            ck("undo data of an older version is completed, not replaced", Nv.Merge("1=5;2=", "1=7;2=8;3=9;4=") == "1=5;2=;3=9;4=");
            // read-only: the real card and the real driver profile
            var real = Clock.Read(); if (real != null) { ck("real card: rated and highest clock", real.Boost > 300 && real.Boost <= real.Max && Clock.High(real, 0) >= real.Boost); o.AppendLine("     " + real.Name + " base " + Clock.Card.Mhz(real.Bus, 1) + " boost " + real.Boost + " max " + real.Max + " now " + Clock.Card.Mhz(real.Bus, 0) + " / " + real.Now + " high " + Clock.High(real, 0) + " steps " + real.Steps.Count); }
            if (Nv.Available()) { foreach (var s in Nv.Report()) o.AppendLine("     " + s); o.AppendLine("     nvidia profile complete: " + Nv.IsOn()); }
        }
    }
}
