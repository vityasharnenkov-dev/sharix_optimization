// Is the PC ready for a fair benchmark: background programs, load, power plan, and the same conditions as last time.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Sharix
{
    public class ReadyItem { public string Title, Text; public bool Ok; }
    public class ReadyState { public List<ReadyItem> Items = new List<ReadyItem>(); public List<BgApp> Close = new List<BgApp>(); public List<string> Apps = new List<string>(); public double Load; public int Bad { get { return Items.Count(x => !x.Ok); } } }

    public static class Ready
    {
        // these cost frames even when they look idle: video, recording, second renderers
        static readonly Regex Heavy = new Regex(@"^(chrome|msedge|firefox|opera|opera_gx|brave|vivaldi|browser|obs64|obs32|streamlabs.*|xsplit.*|action|bandicam|medal.*|wallpaper(32|64)|vean.?cam|spotify|teams|ms-teams|zoom|epicgameslauncher|eadesktop|riotclientservices|ultraapp|hwinfo64|msiafterburner|rtss)$", RegexOptions.IgnoreCase);
        public static double Busy(int ms)
        {
            var a = Native.CpuTimes(); Thread.Sleep(ms); var b = Native.CpuTimes(); if (a == null || b == null) return 0; double idle = 0, all = 0; for (int i = 0; i < a.Length; i++) { idle += b[i][0] - a[i][0]; all += b[i][1] - a[i][1]; } return all <= 0 ? 0 : Math.Max(0, 100 * (1 - idle / all));
        }
        public static bool ShouldClose(BgApp a) { return a.Cpu >= 1 || Heavy.IsMatch(a.Name); }
        // game = the measured game is running on purpose, so its own load is not a fault
        public static ReadyState Check(bool game)
        {
            var s = new ReadyState(); Action<string, bool, string, string> add = (t, ok, good, bad) => s.Items.Add(new ReadyItem { Title = t, Ok = ok, Text = ok ? good : bad }); var known = new HashSet<string>(GameProfiles.All().Where(g => g.Exe != null).Select(g => System.IO.Path.GetFileNameWithoutExtension(g.Exe)), StringComparer.OrdinalIgnoreCase);
            var bg = BgApp.Scan().Where(a => !known.Contains(a.Name)).ToList(); s.Apps = bg.Select(a => a.Title).Distinct().OrderBy(x => x).ToList(); s.Close = bg.Where(ShouldClose).OrderByDescending(a => a.Cpu).ThenByDescending(a => a.Bytes).ToList(); foreach (var a in s.Close) a.Check = true;
            add("Зайві програми закрито", s.Close.Count == 0, "Нічого важкого у фоні немає", "Закрий: " + string.Join(", ", s.Close.Take(6).Select(a => a.Title + (a.Cpu >= 0.5 ? " (" + a.Cpu.ToString("0") + "% CPU)" : ""))) + (s.Close.Count > 6 ? " та інші" : ""));
            if (!game) { var g = Process.GetProcesses().Where(p => { using (p) return known.Contains(p.ProcessName); }).Select(p => p.ProcessName).Distinct().ToList(); add("Ігри закрито", g.Count == 0, "Жодна гра не працює", "Закрий гру: " + string.Join(", ", g)); s.Load = Busy(3000); add("Процесор вільний", s.Load < 6, "Фонове навантаження " + s.Load.ToString("0.0") + "%", "Фонове навантаження " + s.Load.ToString("0.0") + "%, а має бути до 6%. Зачекай хвилину або закрий програми"); }
            double up = Environment.TickCount < 0 ? 9999 : Environment.TickCount / 60000.0; add("Windows встигла запуститись", up >= 3, "ПК працює достатньо довго", "ПК увімкнено " + up.ToString("0") + " хв тому. Зачекай, поки мине 3 хвилини: автозапуск ще працює");
            var upd = new[] { "TiWorker", "TrustedInstaller", "MoUsoCoreWorker", "wuauclt" }.Where(n => { var p = Process.GetProcessesByName(n); bool any = p.Length > 0; foreach (var x in p) x.Dispose(); return any; }).ToList(); add("Оновлення не працюють", upd.All(n => n == "MoUsoCoreWorker"), "Windows зараз нічого не встановлює", "Windows встановлює оновлення. Дочекайся кінця");
            add("Ігровий план живлення", Power.IsOn(), "Працює «" + Plans.Name(Power.Active()) + "»", "Зараз «" + Plans.Name(Power.Active()) + "». Увімкни ігровий у розділі «Живлення»"); var ps = System.Windows.Forms1.OnBattery(); if (ps != null) add("Живлення від мережі", ps == false, "Зарядку під'єднано", "Ноутбук працює від батареї, результат буде нижчий"); return s;
        }
        // what changed since the earlier result; empty = conditions are the same
        public static List<string> Differences(BenchRec now, BenchRec old)
        {
            var d = new List<string>(); if (old == null) return d; if (now.Apps != null && old.Apps != null) { var more = now.Apps.Except(old.Apps).ToList(); var less = old.Apps.Except(now.Apps).ToList(); if (more.Count > 0) d.Add("додались програми: " + string.Join(", ", more.Take(6))); if (less.Count > 0) d.Add("закрито: " + string.Join(", ", less.Take(6))); if (Math.Abs(now.Load - old.Load) >= 3) d.Add("фонове навантаження було " + old.Load.ToString("0") + "%, стало " + now.Load.ToString("0") + "%"); }
            if (!string.IsNullOrEmpty(now.Note) && !string.IsNullOrEmpty(old.Note) && now.Note != old.Note) d.Add("було «" + old.Note + "», стало «" + now.Note + "»"); return d;
        }
    }

    public partial class Shell
    {
        ReadyState ready; DateTime readyAt;
        static readonly string[] steps = { "Перезавантаж ПК і зачекай 3 хвилини, поки відпрацює автозапуск.", "Закрий усе, що показує перевірка нижче. Discord можна лишити, але тоді щоразу лишай.", "Не чіпай мишку й клавіатуру під час ігрового тесту.", "Для CS2 найкраще «Бенчмарк у самій CS2»: та сама мапа й той самий маршрут. Роздільність і графіку не міняй.", "Зроби 3 прогони й дивись на середній з них. Перший часто гірший: кеші ще порожні.", "Міняй щось одне за раз, а потім повтори ті самі 3 прогони." };
        async Task ReadyPart(StackPanel p, bool game)
        {
            p.Children.Add(H("Як зробити однаковий тест")); var how = new StackPanel { Margin = new Thickness(0, 12, 0, 12) }; for (int i = 0; i < steps.Length; i++) { var g = new DockPanel { Margin = new Thickness(0, i == 0 ? 0 : 7, 0, 0) }; var n = Text((i + 1).ToString(), 15, "Accent"); n.Width = 26; DockPanel.SetDock(n, Dock.Left); g.Children.Add(n); g.Children.Add(Text(steps[i], 14, "Ink")); how.Children.Add(g); } p.Children.Add(Card(how));
            if (ready == null || (DateTime.Now - readyAt).TotalSeconds > 60) { ready = await Task.Run(() => Ready.Check(game)); readyAt = DateTime.Now; } var s = ready; p.Children.Add(H("Готовність ПК"));
            var top = Two(s.Bad == 0 ? "Усе готово, можна міряти" : "Зауважень: " + s.Bad, s.Bad == 0 ? "Умови чисті, результат буде чесний" : "Тест запуститься й так, але цифри можуть бути нижчі та стрибати"); top.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, top, Btn("Перевірити ще раз", false, async () => { ready = null; await Go("Бенчмарк"); })));
            foreach (var x in s.Items) { var two = Two(x.Title, x.Text); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, Text(x.Ok ? "готово" : "увага", 15, x.Ok ? "Good" : "Warn"))); }
            if (s.Close.Count == 0) return; p.Children.Add(H("Закрити перед тестом"));
            var boxes = new List<CheckBox>(); int first = p.Children.Count; foreach (var x in s.Close.Take(12)) { var a = x; var sw = new CheckBox { IsChecked = a.Check }; boxes.Add(sw); sw.Click += (o, e) => a.Check = sw.IsChecked == true; System.Windows.Automation.AutomationProperties.SetName(sw, a.Title); p.Children.Add(Row(sw, Two(a.Title, a.Name + ".exe"), Text(Mb(a.Bytes) + ", CPU " + a.Cpu.ToString("0.0") + "%", 14, "Ink"))); }
            if (boxes.Count > 1) p.Children.Insert(first, AllRow(boxes, null)); var b = Btn("Закрити вибране", false, async () =>
            {
                var sel = s.Close.Where(a => a.Check).ToList(); if (sel.Count == 0) { Say("Спершу вибери, що закрити."); return; } if (Msg.Show(this, "Закрити: " + string.Join(", ", sel.Select(a => a.Title)) + "?\n\nСпершу збережи роботу в них.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                var left = new List<string>(); await Work("Закриваю…", () => { foreach (var a in sel) if (!a.Close()) left.Add(a.Title); }, ""); ready = null; await Go("Бенчмарк"); Say(left.Count == 0 ? "Закрито." : "Не закрились самі (є незбережене або згорнулись у трей): " + string.Join(", ", left) + ".");
            }); b.Margin = new Thickness(0, 14, 0, 0); p.Children.Add(b);
        }
        // fresh check right before the run; false = the user decided to prepare first
        async Task<bool> ReadyToRun(bool game)
        {
            Say("Перевіряю, чи ПК готовий…"); ready = await Task.Run(() => Ready.Check(game)); readyAt = DateTime.Now; if (ready.Bad == 0) return true; var a = Msg.Show(this, "ПК не зовсім готовий до чесного тесту:\n\n• " + string.Join("\n• ", ready.Items.Where(x => !x.Ok).Select(x => x.Title + ": " + x.Text)) + "\n\nЗапустити все одно?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes; if (!a) { await Go("Бенчмарк"); Say("Тест не запущено. Закрий зайве й спробуй ще раз."); } return a;
        }
    }

    public static class ReadyTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            ck("a loud program must be closed", Ready.ShouldClose(new BgApp { Name = "something", Cpu = 2 })); ck("a browser must be closed even when idle", Ready.ShouldClose(new BgApp { Name = "chrome", Cpu = 0 }) && Ready.ShouldClose(new BgApp { Name = "VEAN CAM", Cpu = 0 })); ck("a quiet small program may stay", !Ready.ShouldClose(new BgApp { Name = "Telegram", Cpu = 0.1 }));
            var a = new BenchRec { Note = "x", Load = 2, Apps = new List<string> { "A", "B" } }; ck("same conditions: nothing to say", Ready.Differences(a, new BenchRec { Note = "x", Load = 3, Apps = new List<string> { "A", "B" } }).Count == 0); var d = Ready.Differences(a, new BenchRec { Note = "y", Load = 12, Apps = new List<string> { "A", "C" } }); ck("differences named", d.Count == 4 && d[0].Contains("B") && d[1].Contains("C")); ck("old results without data do not break", Ready.Differences(a, new BenchRec()).Count == 0 && Ready.Differences(a, null).Count == 0);
            var s = Ready.Check(false); ck("check of this PC works", s.Items.Count >= 5 && s.Load >= 0 && s.Load <= 100); foreach (var x in s.Items) o.AppendLine("     " + (x.Ok ? "ok   " : "WARN ") + x.Title + ": " + x.Text); o.AppendLine("     apps: " + string.Join(", ", s.Apps));
        }
    }
}
namespace System.Windows
{
    // battery state without the Windows Forms library; null = a desktop PC
    static class Forms1
    {
        [Runtime.InteropServices.StructLayout(Runtime.InteropServices.LayoutKind.Sequential)] struct Status { public byte Ac, Battery, Percent, Saver; public int Life, Full; }
        [Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out Status s);
        public static bool? OnBattery() { Status s; if (!GetSystemPowerStatus(out s) || s.Battery == 128 || s.Battery == 255) return null; return s.Ac == 0; }
    }
}
