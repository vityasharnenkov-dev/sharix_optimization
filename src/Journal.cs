// Change journal: what was changed, from what to what, whether it can affect FPS, and benchmark results between the changes.
using System;
using System.Collections.Generic;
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
    public class Entry1
    {
        public string At { get; set; } public string Page { get; set; } public string What { get; set; } public string Detail { get; set; } public int Fps { get; set; }   // 2 = can change FPS, 1 = a little, 0 = no
        public string Id { get; set; } public double Avg { get; set; } public double Low { get; set; }
    }

    public static class Journal
    {
        public static bool Off; public static string File1 = Path.Combine(Path.GetDirectoryName(Engine.LogFile), "journal.jsonl"); static readonly object gate = new object();
        static readonly string[] Strong = { "power", "nvprofile", "cs2prio", "hvci", "faceit-hvci", "faceit-vbs", "vbs", "mitig", "p0", "hags", "mpo", "gamemode", "amdlag", "amdvsync", "amdtex", "amdcache", "amdulps" }, Weak = { "timer", "foreground", "throttle", "bgtasks", "mmcss", "dvr", "mousethrottle", "fso", "maint", "bgapps", "sysmain", "search", "xbox", "telemetry", "anim" };
        public static int Impact(string id) { return id.StartsWith("irq:") || id.StartsWith("net:") || id.StartsWith("game:") || Strong.Contains(id) ? 2 : id.StartsWith("msi:") || id.StartsWith("auto:") || Weak.Contains(id) ? 1 : 0; }
        static string Section(string id) { return id.StartsWith("net:") ? "Мережа" : id.StartsWith("irq:") ? "Пристрої" : id.StartsWith("game:") ? "Ігри" : id.StartsWith("auto:") ? "Автозапуск" : id.StartsWith("faceit") ? "FACEIT" : id.StartsWith("msi:") || id.StartsWith("amd") ? "Драйвер" : "Твіки"; }

        public static void Add(string page, string what, string detail, int fps, string id) { Write(new Entry1 { At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Page = page, What = what, Detail = detail, Fps = fps, Id = id }); }
        public static void Bench(string kind, double avg, double low) { Write(new Entry1 { At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Page = "Бенчмарк", What = kind, Avg = Math.Round(avg, 1), Low = Math.Round(low, 1) }); }
        public static void Bench(double avg, double low) { Write(new Entry1 { At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Page = "Бенчмарк", What = "Бенчмарк", Avg = avg, Low = low }); }
        static void Write(Entry1 e)
        {
            if (Off) return;
            lock (gate) try { Import(); File.AppendAllText(File1, new JavaScriptSerializer().Serialize(e) + "\n", new UTF8Encoding(false)); } catch (Exception x) { Engine.Log("journal: " + x.Message); }
        }
        // the first run takes over what the text log already knows about real tweaks
        static void Import()
        {
            if (File.Exists(File1)) return; Directory.CreateDirectory(Path.GetDirectoryName(File1)); var o = new StringBuilder(); var js = new JavaScriptSerializer();
            if (File.Exists(Engine.LogFile))
            {
                var ids = Catalog.Build().Select(t => t.Id).ToList();
                foreach (var s in File.ReadAllLines(Engine.LogFile))
                {
                    var m = Regex.Match(s, @"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  (ON|OFF) +(\S+)  (.+)$");
                    if (m.Success && ids.Contains(m.Groups[3].Value)) o.Append(js.Serialize(new Entry1 { At = m.Groups[1].Value, Page = "Твіки", What = m.Groups[4].Value, Detail = m.Groups[2].Value == "ON" ? "увімкнено" : "вимкнено", Fps = Impact(m.Groups[3].Value), Id = m.Groups[3].Value })).Append("\n");
                    m = Regex.Match(s, @"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  CS2 mode (.+)$"); if (m.Success) o.Append(js.Serialize(new Entry1 { At = m.Groups[1].Value, Page = "Ігри", What = "Режим екрана CS2", Detail = m.Groups[2].Value, Fps = 2 })).Append("\n");
                    m = Regex.Match(s, @"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  scaling (\d) -> (\d)$"); if (m.Success && m.Groups[2].Value != m.Groups[3].Value) o.Append(js.Serialize(new Entry1 { At = m.Groups[1].Value, Page = "Ігри", What = "Масштабування екрана", Detail = Scale.Name(int.Parse(m.Groups[2].Value)) + " → " + Scale.Name(int.Parse(m.Groups[3].Value)), Fps = 1 })).Append("\n");
                }
            }
            File.WriteAllText(File1, o.ToString(), new UTF8Encoding(false));
        }
        public static List<Entry1> Read()
        {
            lock (gate)
            {
                try { Import(); } catch (Exception x) { Engine.Log("journal: " + x.Message); }
                var l = new List<Entry1>(); if (!File.Exists(File1)) return l; var js = new JavaScriptSerializer();
                foreach (var s in File.ReadAllLines(File1)) try { if (s.Trim() != "") l.Add(js.Deserialize<Entry1>(s)); } catch (Exception) { }
                return l;
            }
        }

        static string Show(object v) { if (v == null) return "не задано"; var b = v as byte[]; return b != null ? BitConverter.ToString(b).Replace("-", " ") : v.ToString() == "" ? "порожньо" : v.ToString(); }
        // values before a tweak is written; called again afterwards to describe the difference
        public static List<string> Values(Tweak t) { return Off ? null : t.Ops.Where(Engine.Applicable).Select(o => Show(Engine.Read(o.Hive, o.Path, o.Name))).ToList(); }
        public static void Tweak(Tweak t, bool on, List<string> before)
        {
            if (Off || before == null || Engine.Store != @"SOFTWARE\SharixOptimization\Backup") return; var now = Values(t); var ops = t.Ops.Where(Engine.Applicable).ToList(); var d = new List<string>();
            for (int i = 0; i < ops.Count && i < before.Count; i++) if (before[i] != now[i]) d.Add((ops[i].Name == "" ? "за замовчуванням" : ops[i].Name) + ": " + before[i] + " → " + now[i]);
            if (d.Count == 0 && t.CustomState == null) return;
            Add(Section(t.Id), t.Title, (on ? "увімкнено" : "вимкнено") + (d.Count == 0 ? "" : ". " + string.Join("; ", d.Take(4))), Impact(t.Id), t.Id);
        }
    }

    public partial class Shell
    {
        string journalPage = "Усе";
        UIElement JournalLink(string name)
        {
            int n = Journal.Read().Count(x => x.Page == name); if (n == 0) return null;
            var b = Btn("Журнал змін цього розділу (" + n + ")", false, async () => { journalPage = name; await Go("Журнал"); }); b.Margin = new Thickness(0, 22, 0, 0); return b;
        }
        async Task<UIElement> JournalView()
        {
            var all = await Task.Run(() => Journal.Read()); var states = await Task.Run(() => tweaks.ToDictionary(t => t.Id, t => Engine.State(t)));
            var p = Head("Журнал", "Що змінювала програма, з якого значення на яке, і чи могло це вплинути на FPS. Записуй результати бенчмарку, і буде видно, яка зміна допомогла.");
            p.Children.Add(H("Додати результат бенчмарку")); var line = new WrapPanel(); Func<string, TextBox> box = s => { var l = Text(s, 14, "Muted"); l.VerticalAlignment = VerticalAlignment.Center; l.Margin = new Thickness(0, 0, 8, 0); line.Children.Add(l); var t = new TextBox { Width = 80, Margin = new Thickness(0, 0, 16, 0) }; System.Windows.Automation.AutomationProperties.SetName(t, s); line.Children.Add(t); return t; };
            var av = box("Середній FPS"); var lo = box("1% low"); line.Children.Add(Btn("Записати", true, async () =>
            {
                double a, l; if (!double.TryParse(av.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out a) || !double.TryParse(lo.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out l) || a < 10 || l < 5 || a > 3000 || l > a) { Say("Введи обидва числа, наприклад 420 і 210."); return; }
                Journal.Bench(a, l); await Go("Журнал"); Say("Результат записано.");
            })); p.Children.Add(line);
            p.Children.Add(H("Зміни")); var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; var names = new[] { "Усе", "Впливає на FPS" }.Concat(all.Select(x => x.Page).Distinct()).ToList(); if (!names.Contains(journalPage)) journalPage = "Усе";
            foreach (var x in names) { var n = x; var r = new RadioButton { Content = n, GroupName = "journal", Style = (Style)root.FindResource("Chip"), IsChecked = n == journalPage, Margin = new Thickness(0, 0, 0, 6) }; r.Click += async (s, e) => { journalPage = n; await Go("Журнал"); }; chips.Children.Add(r); } p.Children.Add(chips);
            var bench = all.Where(x => x.Avg > 0).ToList(); var hit = all.Where(x => journalPage == "Усе" || x.Avg > 0 || (journalPage == "Впливає на FPS" ? x.Fps > 0 : x.Page == journalPage)).Reverse().ToList(); var seen = new HashSet<string>();
            foreach (var x in hit.Take(200))
            {
                DateTime at; var when = DateTime.TryParse(x.At, out at) ? at.ToString("dd.MM HH:mm") : x.At; UIElement right;
                if (x.Avg > 0)
                {
                    int i = bench.IndexOf(x); var prev = bench.Take(i).LastOrDefault(y => y.What == x.What); double dl = prev == null ? 0 : x.Low - prev.Low, da = prev == null ? 0 : x.Avg - prev.Avg; Func<double, string> sg = v => (v >= 0 ? "+" : "") + v.ToString("0.#");
                    var tb = Two(x.What + ": середній " + x.Avg.ToString("0.#") + ", 1% low " + x.Low.ToString("0.#"), when + (prev == null ? ". Перший запис" : ". Проти попереднього: середній " + sg(da) + ", 1% low " + sg(dl) + (Math.Abs(dl) < prev.Low * 0.03 && Math.Abs(da) < prev.Avg * 0.03 ? ". Це в межах похибки, повтори тест" : ""))); tb.Margin = new Thickness(0, 0, 16, 0);
                    p.Children.Add(Row(null, tb, Text(prev == null ? "старт" : sg(dl), 19, prev == null || Math.Abs(dl) < prev.Low * 0.03 ? "Ink" : dl > 0 ? "Good" : "Warn"))); continue;
                }
                var mark = Text(x.Fps == 2 ? "може змінити FPS" : x.Fps == 1 ? "вплив малий" : "FPS не змінює", 13, x.Fps == 2 ? "Warn" : "Muted"); mark.VerticalAlignment = VerticalAlignment.Center; right = mark; var t = tweaks.FirstOrDefault(k => k.Id == x.Id);
                if (t != null && seen.Add(x.Id) && states[t.Id] > 0) { var s = new StackPanel { Orientation = Orientation.Horizontal }; mark.Margin = new Thickness(0, 0, 14, 0); s.Children.Add(mark); s.Children.Add(Btn("Вимкнути", false, async () => { bool ok = await Work("Повертаю…", () => Engine.Undo(t), ""); if (ok && t.Reboot) NeedReboot(); await Go("Журнал"); if (ok) Say(t.Title + ": вимкнено."); })); right = s; }
                var two = Two(x.What, when + ", " + x.Page + (string.IsNullOrEmpty(x.Detail) ? "" : "\n" + x.Detail)); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, right));
            }
            if (hit.Count == 0) p.Children.Add(Text("Змін ще немає.", 15, "Muted"));
            return p;
        }
    }
}
