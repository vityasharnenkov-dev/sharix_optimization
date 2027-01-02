// Autoexec lines, and the test of CS2 settings: runs the CS2 benchmark with different settings in turn and puts everything back.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Sharix
{
    // CS2 runs autoexec.cfg by itself at every start (seen in its own log before the launch options are carried out)
    public static class Autoexec
    {
        public const string Sleep = "engine_low_latency_sleep_after_client_tick"; const string Mine = "// Sharix Optimization";
        static Regex Rx(string name) { return new Regex("^([ \\t]*" + Regex.Escape(name) + "[ \\t]+\"?)([^\"\\s;/]+)(\"?)", RegexOptions.Multiline | RegexOptions.IgnoreCase); }
        // the last line wins, as in the game; null = no such line
        public static string Get(string t, string name) { var m = Rx(name).Matches(t ?? ""); return m.Count == 0 ? null : m[m.Count - 1].Groups[2].Value; }
        public static bool On(string v) { return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase); }
        static string Eol(string t) { return t == "" || t.Contains("\r\n") ? "\r\n" : "\n"; }
        // off: a line added by this program goes away, the user's own line only changes its value
        public static string With(string t, string name, bool on)
        {
            if (!on) t = Regex.Replace(t, "^[ \\t]*" + Regex.Escape(name) + "[^\\r\\n]*" + Regex.Escape(Mine) + "[ \\t]*(\\r?\\n|$)", "", RegexOptions.Multiline); var r = Rx(name);
            if (r.IsMatch(t)) return r.Replace(t, m => m.Groups[1].Value + (on ? "true" : "false") + m.Groups[3].Value); if (!on) return t; var e = Eol(t); return t + (t == "" || t.EndsWith("\n") ? "" : e) + name + " \"true\" " + Mine + e;
        }
        public static void SaveSleep(bool on)
        {
            Cs2File.Closed(); Safety.Before("autoexec CS2"); var f = Cs2.Autoexec(); bool had = File.Exists(f); var t = had ? Cs2File.Read(f) : ""; var n = With(t, Sleep, on); if (n == t) return;
            if (had && !File.Exists(f + ".sharix.bak")) File.Copy(f, f + ".sharix.bak"); if (n == "") File.Delete(f); else Cs2File.Write(f, n); Journal.Add("Ігри", "Пауза Reflex після такту гри: " + (on ? "увімкнено" : "вимкнено"), Sleep, 1, null); Engine.Log("CS2 sleep after client tick: " + on);
        }
        // the user's launch options without the one that lowers trust; everything else stays
        public static string Trust(string launch) { return Regex.Replace(Regex.Replace(launch ?? "", @"(^|\s)-allow_third_party_software(?=\s|$)", " "), @"\s{2,}", " ").Trim(); }
    }

    // what the test changes for a while, written down before the first change so that a crash or power loss can be repaired
    public class SetState { public int Pid; public string Start, Account, Exec, Cap; public bool Had; public List<string> Tried = new List<string>(); }
    public static class Cs2Guard
    {
        public static string File1 = Path.Combine(Path.GetDirectoryName(Engine.LogFile), "cs2test.json"); const string A = "// sharix-test begin", B = "// sharix-test end";
        public static Func<string> ExecFile = Cs2.Autoexec; public static Func<string, string> VarsFile = id => Path.Combine(Cs2.SteamDir() ?? "", "userdata", id, @"730\local\cfg\cs2_machine_convars.vcfg");      // replaced in self-tests
        static readonly Encoding Raw = Encoding.GetEncoding(28591); static readonly object gate = new object(); static SetState st;
        static readonly Regex CapRx = new Regex("^[ \\t]*\"fps_max(\\$\\d+)?\"[ \\t]+\"([^\"]*)\"[ \\t]*(\\r?\\n)", RegexOptions.Multiline);
        public static string Cap(string vars) { var m = CapRx.Match(vars ?? ""); return m.Success ? m.Groups[2].Value : null; }
        static string SetCap(string vars, string v) { if (v == null) return CapRx.Replace(vars, "", 1); return CapRx.Replace(vars, m => m.Value.Substring(0, m.Groups[2].Index - m.Index) + v + m.Value.Substring(m.Groups[2].Index - m.Index + m.Groups[2].Length), 1); }
        static string ReadOr(string f) { return f != null && File.Exists(f) ? Cs2File.Read(f) : null; }
        public static string Account() { var v = Scale.VideoFile(); if (v == null) return null; var m = Regex.Match(v, @"\\userdata\\(\d+)\\", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : null; }
        static string Born(Process p) { try { return p.StartTime.ToString("s"); } catch (Exception) { return ""; } }
        public static bool Active { get { return File.Exists(File1); } }
        public static void Begin(string account, IEnumerable<int> caps)
        {
            lock (gate)
            {
                Cs2File.Closed(); if (Active) throw new Exception("минулий тест ще не прибрано, закрий CS2 і відкрий програму знову"); if (account == null || !Regex.IsMatch(account, @"^\d+$")) throw new Exception("не знайдено налаштувань CS2 твого акаунта"); var t = ReadOr(ExecFile()); st = new SetState { Account = account, Had = t != null, Exec = t == null ? "" : Convert.ToBase64String(Raw.GetBytes(t)), Cap = Cap(ReadOr(VarsFile(account))), Tried = caps.Select(c => c.ToString()).ToList() };
                using (var p = Process.GetCurrentProcess()) { st.Pid = p.Id; st.Start = Born(p); } Directory.CreateDirectory(Path.GetDirectoryName(File1)); Cs2File.Write(File1, new JavaScriptSerializer().Serialize(st));
            }
        }
        static string Old(SetState s) { return Raw.GetString(Convert.FromBase64String(s.Exec)); }
        // extra lines go after the user's own, because the last one wins; "" = the user's file as it was
        static string With(string old, string lines) { if (lines == "") return old; var e = old.Contains("\r\n") || old == "" ? "\r\n" : "\n"; return old + (old == "" || old.EndsWith("\n") ? "" : e) + A + e + lines + e + B + e; }
        public static void Put(string lines) { lock (gate) { if (st == null) throw new OperationCanceledException(); Cs2File.Closed(); Exec(st, With(Old(st), lines)); Vars(st); } }
        static void Exec(SetState s, string t) { var f = ExecFile(); if (t == "" && !s.Had) { if (File.Exists(f)) File.Delete(f); } else if (ReadOr(f) != t) Cs2File.Write(f, t); }
        // the game remembers the last fps_max by itself; a value the user has chosen since then stays
        static void Vars(SetState s) { var f = VarsFile(s.Account); var v = ReadOr(f); if (v == null) return; var c = Cap(v); if (c != null && c != s.Cap && s.Tried.Contains(c)) Cs2File.Write(f, SetCap(v, s.Cap)); }
        // true = everything is back; false = CS2 is still open and would write its own file again, so the rest waits
        static bool Back(SetState s)
        {
            var old = Old(s); var now = ReadOr(ExecFile()); if (now != null && now != old)
            {
                // edited by the user in the meantime: only the lines of the test go away
                var m = Regex.Match(now, "(\\r?\\n)?" + Regex.Escape(A) + ".*?" + Regex.Escape(B) + "[ \\t]*(\\r?\\n|$)", RegexOptions.Singleline); if (m.Success) Exec(s, now == With(old, m.Value.Trim().Substring(A.Length).Replace(B, "").Trim()) ? old : now.Remove(m.Index, m.Length).Insert(m.Index, m.Groups[1].Value));
            }
            if (Cs2File.Playing()) return false; Vars(s); File.Delete(File1); return true;
        }
        public static bool Restore() { lock (gate) { var s = st ?? Load(); st = null; return s == null || Back(s); } }
        static SetState Load() { return Active ? new JavaScriptSerializer().Deserialize<SetState>(File.ReadAllText(File1)) : null; }
        public static bool Mine { get { return st != null; } }
        // at start: a test of a copy that is no longer running. 0 = nothing to do, 1 = repaired, 2 = CS2 is open, later
        public static int Recover()
        {
            lock (gate) { if (st != null) return 0; var s = Load(); if (s == null) return 0; if (s.Account == null || !Regex.IsMatch(s.Account, @"^\d+$")) throw new Exception("запис тесту пошкоджено"); try { using (var p = Process.GetProcessById(s.Pid)) using (var me = Process.GetCurrentProcess()) if (p.Id != me.Id && Born(p) == s.Start) return 0; } catch (ArgumentException) { } return Back(s) ? 1 : 2; }
        }
    }

    // Id: 0 = as it is now; reflex, cap, sleep = one setting changed
    public class SetVar { public string Id = "", Name, Args = "", Lines = "", Why; public int Cap = -1; }
    public class SetNow { public string Launch = "", Account; public int Cap = -1; public bool Reflex, Sleep, Nvidia, NoReflex, LaunchCap, HasSleep, CoresOk, CoresBusy; }
    public class SetRun { public string Id = "", Name; public int Cap = -1; public double Avg, Low, AvgWob, LowWob; }
    public class SetResult { public string At, Note; public List<SetRun> Runs = new List<SetRun>(); }

    public static class Cs2Set
    {
        public const int Same = 3, Rounds = 3; public static string File1 = Path.Combine(Path.GetDirectoryName(Engine.LogFile), "cs2settings.json");
        public static SetNow Now()
        {
            var exec = Cs2.Autoexec(); var t = exec != null && File.Exists(exec) ? Cs2File.Read(exec) : ""; var n = new SetNow { Launch = Cs2.LaunchOptions() ?? "", Account = Cs2Guard.Account() }; var vars = n.Account == null ? null : Cs2Guard.VarsFile(n.Account); var vf = Scale.VideoFile(); n.CoresOk = Cores.GamePossible; n.CoresBusy = Cores.Background() > 0; return Fill(n, t, vars != null && File.Exists(vars) ? Cs2File.Read(vars) : "", vf == null ? "" : Cs2File.Read(vf), Nv.Available());
        }
        public static SetNow Fill(SetNow n, string exec, string vars, string video, bool nvidia)
        {
            n.Nvidia = nvidia; n.NoReflex = Regex.IsMatch(n.Launch, @"(^|\s)-noreflex(\s|$)", RegexOptions.IgnoreCase); n.LaunchCap = Regex.IsMatch(n.Launch, @"(^|\s)\+fps_max\s", RegexOptions.IgnoreCase); int c; var cap = Autoexec.Get(exec, "fps_max") ?? Cs2Guard.Cap(vars); n.Cap = int.TryParse(cap, out c) ? c : -1; var low = Scale.Value(video, "r_low_latency"); n.Reflex = nvidia && !n.NoReflex && low != null && low != "0"; var s = Autoexec.Get(exec, Autoexec.Sleep); n.HasSleep = s != null; n.Sleep = Autoexec.On(s); return n;
        }
        public static string CapName(int cap) { return cap < 0 ? "ліміт гри" : cap == 0 ? "без ліміту FPS" : "ліміт " + cap + " FPS"; }
        // everything that can be compared; Why = the reason it cannot be done here
        public static List<SetVar> Offer(SetNow n, int cap)
        {
            var l = new List<SetVar>(); l.Add(new SetVar { Id = "reflex", Name = "Reflex вимкнено (-noreflex)", Args = "-noreflex ", Why = !n.Nvidia ? "потрібна відеокарта NVIDIA" : n.NoReflex ? "у Steam уже стоїть -noreflex, прибери його для порівняння" : !n.Reflex ? "Reflex вимкнено в самій CS2" : null });
            int alt = n.Cap > 0 ? 0 : cap; l.Add(new SetVar { Id = "cap", Cap = alt, Name = alt == 0 ? "Без ліміту FPS" : "Ліміт " + alt + " FPS", Lines = "fps_max \"" + alt + "\"", Why = n.LaunchCap ? "ліміт заданий у параметрах запуску Steam, він переважить" : null });
            l.Add(new SetVar { Id = "sleep", Name = n.Sleep ? "Без паузи після такту гри" : "Пауза Reflex після такту гри", Lines = Autoexec.Sleep + " \"" + (n.Sleep ? "false" : "true") + "\"", Why = !n.Reflex ? "діє лише разом із Reflex" : null }); if (n.CoresOk) l.Add(new SetVar { Id = "cores", Name = "Гра без ядра 0 і без SMT", Why = n.CoresBusy ? "спершу вимкни резерв на сторінці «Ядра»" : null }); return l;
        }
        public static string NowName(SetNow n) { return "Як зараз: " + CapName(n.Cap) + (n.Nvidia ? n.Reflex ? ", Reflex увімкнено" : ", Reflex вимкнено" : "") + (n.Sleep ? ", пауза після такту" : ""); }
        // the launch line the game wrote into its own log shows what really reached it
        public static string Check(string log, SetVar v)
        {
            var m = Regex.Match(log ?? "", @"\[CommandLine\] command line arguments:[^\n]*\n([^\n]*)"); if (!m.Success) return "CS2 не записала параметри запуску, тому перевірити тест не можна"; bool has = Regex.IsMatch(m.Groups[1].Value, @"\s-noreflex(\s|$)"); if (v.Id == "reflex" != has) return v.Id == "reflex" ? "Steam не передав -noreflex у гру" : "-noreflex діє там, де не мав";
            if (v.Lines != "" && !Regex.IsMatch(log, @"execing autoexec")) return "CS2 не виконала autoexec"; return null;
        }
        // half of the usual spread between repeats, in percent; one odd run (the first, cold one) does not count
        public static double Wobble(IList<double> v) { double m = Clock.Median(v); return m <= 0 ? 0 : Clock.Median(v.Select(x => Math.Abs(x - m))) / m * 100; }
        public static SetResult Sum(IEnumerable<SetRun> runs, string note)
        {
            return new SetResult { At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Note = note, Runs = runs.GroupBy(x => x.Id).Select(g => new SetRun { Id = g.Key, Name = g.First().Name, Cap = g.First().Cap, Avg = Clock.Median(g.Select(x => x.Avg)), Low = Clock.Median(g.Select(x => x.Low)), AvgWob = Wobble(g.Select(x => x.Avg).ToList()), LowWob = Wobble(g.Select(x => x.Low).ToList()) }).ToList() };
        }
        // the difference in percent, 0 when it is inside the noise
        public static double Diff(double a, double b, double wa, double wb) { double d = Clock.Diff(a, b); return Math.Abs(d) < Math.Max(Same, 2 * Math.Max(wa, wb)) ? 0 : d; }
        // 1 = better than now, -1 = worse, 0 = the same, 2 = one is better, the other worse
        public static int Judge(SetRun now, SetRun x)
        {
            double a = Diff(x.Avg, now.Avg, x.AvgWob, now.AvgWob), l = Diff(x.Low, now.Low, x.LowWob, now.LowWob); if (x.Id == "cap") return Math.Sign(l);          // a cap lowers the average on purpose: only smoothness counts
            return a == 0 && l == 0 ? 0 : a >= 0 && l >= 0 ? 1 : a <= 0 && l <= 0 ? -1 : 2;
        }
        public static string Verdict(SetRun x, int j)
        {
            var s = j == 0 ? x.Id == "cap" ? "1% low однаковий. Радимо лишити, як є" : "Однаково. Радимо лишити, як є" : j == -1 ? "Гірше. Радимо лишити, як є" : j == 2 ? "Одне краще, інше гірше. Радимо лишити, як є" : x.Id == "cap" ? "Кадри рівніші, радимо цей варіант. Затримка миші теж може змінитись" : x.Id == "reflex" ? "FPS більше, але затримка миші може вирости. Вирішуй сам" : "Краще. Радимо цей варіант"; return s + (x.Id == "reflex" && j != 1 ? ". Reflex ще й зменшує затримку" : "");
        }
        public static void Save(SetResult r) { File.WriteAllText(File1, new JavaScriptSerializer().Serialize(r), Encoding.UTF8); }
        public static SetResult Last() { try { return File.Exists(File1) ? new JavaScriptSerializer().Deserialize<SetResult>(File.ReadAllText(File1)) : null; } catch (Exception e) { Engine.Log("cs2 settings: " + e.Message); return null; } }
        public static int Minutes(int runs) { return (int)Math.Ceiling(runs * 3.3 / 5) * 5; }
        public static string Ask(string now, IList<SetVar> l)
        {
            int runs = (l.Count + 1) * Rounds; return "Програма порівняє в CS2 " + (l.Count + 1) + (l.Count + 1 < 5 ? " варіанти" : " варіантів") + "\n\n• " + now + "\n• " + string.Join("\n• ", l.Select(x => x.Name)) + "\n\nCS2 сама відкриється й закриється " + runs + " разів, по " + Rounds + " на кожен варіант упереміш. Це близько " + Minutes(runs) + " хвилин повного навантаження на процесор і відеокарту. Якщо ПК зараз нестабільний, спершу полагодь його.\n\nВесь цей час не чіпай мишку, клавіатуру й інші програми. Steam має бути запущений, а ти маєш увійти в нього.\n\nНа час тесту програма дописує рядки в кінець autoexec.cfg, а потім повертає файл. Параметри запуску в Steam не змінює. Зупинити можна будь-коли.\n\nТест міряє лише FPS і рівність кадрів. Reflex і ліміт FPS впливають ще й на затримку миші, а її він не міряє.\n\nПочати?";
        }
    }

    public partial class Shell
    {
        bool setTest; readonly HashSet<string> setPick = new HashSet<string> { "reflex", "cap", "sleep", "cores" }; int setCap; public static Func<SetNow> SetState1 = Cs2Set.Now;
        async Task SetPart(StackPanel p)
        {
            if (Cs2.Exe() == null) return; SetNow n = null; SetResult last = null; int waits = 0; double low = 0; await Task.Run(() => { waits = Cs2Guard.Recover(); n = SetState1(); last = Cs2Set.Last(); var r = History.Read().LastOrDefault(x => (x.Kind ?? "").StartsWith("CS2")); if (r != null) low = History.Get(r, "P1"); });
            if (setCap == 0) setCap = low >= 60 ? (int)Math.Round(low * 1.15 / 10) * 10 : 300; p.Children.Add(H("Автотест налаштувань CS2")); if (waits == 2) { p.Children.Add(Row(null, Two("Минулий тест перервався", "Закрий CS2 і відкрий цей розділ ще раз: програма поверне ліміт FPS, як був"), Text("увага", 15, "Warn"))); return; }
            var boxes = new List<CheckBox>(); var offer = Cs2Set.Offer(n, setCap); var info = new Dictionary<string, string> { { "reflex", "Порівняє з увімкненим Reflex. Без нього затримка миші зазвичай більша, тест її не міряє" }, { "cap", n.Cap > 0 ? "Порівняє з твоїм лімітом " + n.Cap + " FPS. Ліміт робить кадри рівнішими, але середній FPS менший" : "Порівняє з грою без ліміту. Середній FPS буде менший, дивись на 1% low. Ліміт теж впливає на затримку" }, { "sleep", "Рядок " + Autoexec.Sleep + " в autoexec. Доказів користі немає, тому перевір у себе" }, { "cores", "Гра отримає по одному потоку на ядрах 1-7. У чужому тесті на 7800X3D було +8% FPS і +11% 1% low" } };
            foreach (var x in offer)
            {
                var v = x; var sw = new CheckBox { IsChecked = v.Why == null && setPick.Contains(v.Id), IsEnabled = v.Why == null }; System.Windows.Automation.AutomationProperties.SetName(sw, v.Name); sw.Click += (a, b) => { if (sw.IsChecked == true) setPick.Add(v.Id); else setPick.Remove(v.Id); }; if (v.Why == null) boxes.Add(sw); UIElement right = null;
                if (v.Id == "cap" && v.Cap > 0 && v.Why == null) { var box = new TextBox { Width = 80, Text = setCap.ToString() }; System.Windows.Automation.AutomationProperties.SetName(box, "Ліміт FPS для тесту"); box.TextChanged += (a, b) => { int c; setCap = int.TryParse(box.Text.Trim(), out c) ? c : -1; }; right = box; } p.Children.Add(Row(sw, Two(v.Id == "cap" && v.Cap > 0 ? "Ліміт FPS" : v.Name, v.Why == null ? info[v.Id] : "Недоступно: " + v.Why), right));
            }
            if (boxes.Count > 1) p.Children.Insert(p.Children.Count - offer.Count, AllRow(boxes, null)); var t = Two("Програма сама запустить CS2 з кожним варіантом", "По " + Cs2Set.Rounds + " прогони на варіант, упереміш. Якщо вибрати все, це " + (boxes.Count + 1) * Cs2Set.Rounds + " запусків, близько " + Cs2Set.Minutes((boxes.Count + 1) * Cs2Set.Rounds) + " хвилин. Потім усе повернеться, як було"); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, Btn("Почати…", true, () => RunSet(n))));
            if (last == null || last.Runs.Count < 2 || last.Runs[0].Id != "") return; p.Children.Add(H("Результат автотесту")); var now = last.Runs[0]; Func<double, string> ms = f => f <= 0 ? "?" : (1000 / f).ToString("0.0"); Func<SetRun, string> time = r => "Час кадру " + ms(r.Avg) + " мс, у важких місцях " + ms(r.Low) + " мс"; Func<double, string> pc = d => Math.Abs(d) < 0.5 ? "" : " (" + (d > 0 ? "+" : "−") + Math.Abs(d).ToString("0") + "%)";
            foreach (var x in last.Runs)
            {
                var r = x; int j = r == now ? 0 : Cs2Set.Judge(now, r); var two = Two(r.Name, time(r) + (r == now ? "" : ". " + Cs2Set.Verdict(r, j))); two.Margin = new Thickness(0, 0, 16, 0); var right = new StackPanel { Orientation = Orientation.Horizontal }; var nums = Text("середній " + r.Avg.ToString("0") + (r == now ? "" : pc(Clock.Diff(r.Avg, now.Avg))) + ", 1% low " + r.Low.ToString("0") + (r == now ? "" : pc(Clock.Diff(r.Low, now.Low))), 15, j == 1 ? "Good" : "Ink"); nums.VerticalAlignment = VerticalAlignment.Center; right.Children.Add(nums);
                if (j == 1) { bool set = r.Id == "reflex" ? n.NoReflex : r.Id == "cap" ? n.Cap == r.Cap : r.Id == "cores" ? n.CoresBusy : n.Sleep == r.Name.StartsWith("Пауза"); var b = set ? (FrameworkElement)Text("стоїть зараз", 15, "Good") : Btn(r.Id == "reflex" ? "Скопіювати для Steam" : "Застосувати", r.Id != "reflex", () => SetApply(r, n)); b.Margin = new Thickness(14, 0, 0, 0); b.VerticalAlignment = VerticalAlignment.Center; right.Children.Add(b); } p.Children.Add(Row(null, two, right));
            }
            var note = Text(When(last.At) + (string.IsNullOrEmpty(last.Note) ? "" : ", " + last.Note) + ". Різницю до 3% або в межах розкиду між повторами рахуємо як однаковий результат. Затримку миші цей тест не міряє.", 14, "Muted"); note.Margin = new Thickness(2, 12, 0, 0); p.Children.Add(note);
        }
        async Task SetApply(SetRun r, SetNow n)
        {
            if (r.Id == "reflex") { Clipboard.SetText((n.Launch + " -noreflex").Trim()); Say("Скопійовано. Встав у Steam: CS2, Властивості, Параметри запуску."); return; } bool ok = await Work("Записую…", () => { Cs2File.Closed(); if (r.Id == "cap") Cs2.SaveCap(r.Cap); else if (r.Id == "cores") { Cores.OnGame(new[] { "cs2.exe" }); Journal.Add("Ядра", "CS2 без ядра 0 і без SMT", "увімкнено", 2, null); } else Autoexec.SaveSleep(r.Name.StartsWith("Пауза")); }, "Записано. Діє з наступного запуску CS2."); var said = status.Text; await Go("Бенчмарк"); Say(said);
        }
        async Task RunSet(SetNow n)
        {
            if (CsBusy()) return; if (setPick.Contains("cap") && n.Cap <= 0 && (setCap < 60 || setCap > 1000)) { Say("Введи ліміт від 60 до 1000."); return; } var vars = Cs2Set.Offer(n, setCap).Where(v => v.Why == null && setPick.Contains(v.Id)).ToList(); if (vars.Count == 0) { Say("Вибери, що порівняти."); return; }
            string name = Cs2Set.NowName(n); if (Msg.Show(this, Cs2Set.Ask(name, vars), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return; if (!await ReadyToRun(false)) return;
            vars.Insert(0, new SetVar { Name = name, Cap = n.Cap }); var order = Clock.Order(Enumerable.Range(0, vars.Count).ToList(), Cs2Set.Rounds); benchBusy = setTest = true; benchStop = false; bool ours = false; string end; var runs = new List<SetRun>();
            try
            {
                benchTab = "Тест"; benchSay = "Готую автотест…"; await Go("Бенчмарк"); var note = await Task.Run(() => { Safety.Before("Автотест налаштувань CS2"); Cs2Guard.Begin(n.Account, vars.Where(v => v.Id == "cap").Select(v => v.Cap)); return CsNote(); });
                for (int i = 0; i < order.Count; i++)
                {
                    if (benchStop) throw new OperationCanceledException(); var v = vars[order[i]]; string who = "Запуск " + (i + 1) + " з " + order.Count + ". " + v.Name + ". "; benchSay = who + "Запускаю CS2…";
                    runs.Add(await Task.Run(() =>
                    {
                        Cs2Guard.Put(v.Lines); var t = new Cs2Bench.Tail(Cs2Bench.Log); Cs2Bench.Start(v.Args + "+map_workshop " + Cs2Bench.Map + " " + Cs2Bench.MapName); ours = true; Cs2Report rep; Cs2Bench.Measure(t, 420, 400, () => benchStop, s => { benchSay = who + s; if (v.Id == "cores") foreach (var q in Process.GetProcessesByName("cs2")) using (q) if (!CpuSets.Give(q.Id, CpuSets.OneEach(Hw.Cores, Hw.PerCore))) throw new Exception("Windows не дала змінити ядра для CS2"); }, out rep); Cs2Bench.Close(); if (Cs2File.Playing()) throw new Exception("CS2 не закрилась"); ours = false; if (rep == null) throw new Exception("CS2 не дала звіту");
                        var bad = Cs2Set.Check(t.All, v); if (bad != null) throw new Exception(bad); if (v.Id == "cap") { var f = Cs2Guard.VarsFile(n.Account); var c = File.Exists(f) ? Cs2Guard.Cap(Cs2File.Read(f)) : null; if (c != null && c != v.Cap.ToString()) throw new Exception("CS2 не прийняла ліміт FPS, у неї " + c); } return new SetRun { Id = v.Id, Name = v.Name, Cap = v.Cap, Avg = rep.Avg, Low = rep.P1 };
                    }));
                    if (i + 1 < order.Count) { benchSay = who + "Готово. Наступний за 10 секунд"; for (int k = 0; k < 10 && !benchStop; k++) await Task.Delay(1000); }
                }
                var r = Cs2Set.Sum(runs, note); Cs2Set.Save(r); int good = r.Runs.Skip(1).Count(x => Cs2Set.Judge(r.Runs[0], x) == 1); end = good == 0 ? "Автотест закінчено: кращого за теперішнє не знайшлось." : "Автотест закінчено: є що покращити, дивись результат."; Journal.Add("Бенчмарк", "Автотест налаштувань CS2", string.Join("; ", r.Runs.Select(x => x.Name + ": " + x.Avg.ToString("0") + " / " + x.Low.ToString("0"))), 0, null);
            }
            catch (OperationCanceledException) { end = "Автотест зупинено."; } catch (Exception e) { end = "Автотест не вийшов: " + e.Message.TrimEnd('.') + "."; Engine.Log("ERROR cs2 settings test " + e); }
            string back = await Task.Run(() => { if (ours) try { Cs2Bench.Close(); } catch (Exception e) { Engine.Log("close cs2: " + e.Message); } try { return Cs2Guard.Restore() ? " Налаштування повернуто, як були." : " CS2 ще відкрита: закрий її й відкрий «Бенчмарк», тоді повернеться і ліміт FPS."; } catch (Exception e) { Engine.Log("ERROR cs2 settings back: " + e); return " Налаштування ще не повернулись: закрий CS2 і відкрий програму знову."; } });
            benchBusy = setTest = false; await Go("Бенчмарк"); Activate(); Say(end + back);
        }
        void SetClosing() { if (!setTest) return; benchStop = true; try { Cs2Guard.Restore(); } catch (Exception e) { Engine.Log("ERROR cs2 settings on exit: " + e.Message); } }
        // optional line of autoexec, page "Ігри"
        void SleepRow(StackPanel p, string exec)
        {
            bool on = Autoexec.On(Autoexec.Get(exec, Autoexec.Sleep)); var sw = new CheckBox { IsChecked = on }; System.Windows.Automation.AutomationProperties.SetName(sw, "Пауза Reflex після такту гри"); sw.Click += async (a, b) => { bool v = sw.IsChecked == true; await Work("Записую…", () => Autoexec.SaveSleep(v), v ? "Рядок записано в autoexec. Діє з наступного запуску CS2." : "Паузу вимкнено. Діє з наступного запуску CS2."); var said = status.Text; await Go("Ігри"); Say(said); };
            p.Children.Add(Row(sw, Two("Пауза Reflex після такту гри", "Рядок " + Autoexec.Sleep + " в autoexec. Необов'язково: доведеної користі немає, перевір автотестом у «Бенчмарку». Інші рядки autoexec не змінюються"), Text("перевір у себе", 13, "Muted")));
        }
    }
}
