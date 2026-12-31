// One-button benchmark inside CS2 itself: starts the benchmark map or a replay, measures every frame, reads the game's own report.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class Cs2Report { public double Avg, P1; public Dictionary<string, double[]> Parts = new Dictionary<string, double[]>(); }

    public static class Cs2Bench
    {
        public const string Map = "3240880604", MapName = "de_dust2"; const string Scene = @"Host activate: (?:Loading \((?<map>[^)]+)\)|Playing Demo \((?<demo>[^)]+)\))";
        static string Game { get { var e = Cs2.Exe(); return e == null ? null : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(e), "..", "..", "csgo")); } }
        public static string Log { get { return Path.Combine(Game, "console.log"); } }
        public static bool HasMap() { var e = Cs2.Exe(); if (e == null) return false; var lib = Regex.Match(e, @"^(.*\\steamapps)\\common\\", RegexOptions.IgnoreCase); return lib.Success && Directory.Exists(Path.Combine(lib.Groups[1].Value, @"workshop\content\730", Map)); }

        // text the game has written since the run began
        public class Tail
        {
            readonly string file; readonly DateTime from; long at; public string All = ""; public Tail(string f) { file = f; from = DateTime.Now.AddSeconds(-1); }
            public void Read()
            {
                try { var i = new FileInfo(file); if (!i.Exists || i.LastWriteTime < from) return; if (i.Length < at) { at = 0; All = ""; } if (i.Length == at) return; using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { s.Seek(at, SeekOrigin.Begin); var b = new byte[s.Length - at]; int n = s.Read(b, 0, b.Length); at += n; All += Encoding.UTF8.GetString(b, 0, n); } } catch (IOException) { }
            }
            // everything after the benchmark scene was opened; null = still in the menu
            public string Scene1 { get { var m = Regex.Matches(All, Scene).Cast<Match>().LastOrDefault(); return m == null ? null : All.Substring(m.Index); } }
        }
        // the performance report CS2 prints when a map or a replay ends
        public static Cs2Report Parse(string text)
        {
            var m = Regex.Matches(text ?? "", @"\[VProf\] FPS: Avg=([\d.]+), P1=([\d.]+)").Cast<Match>().LastOrDefault(); if (m == null) return null; Func<string, double> d = s => double.Parse(s, CultureInfo.InvariantCulture); var r = new Cs2Report { Avg = d(m.Groups[1].Value), P1 = d(m.Groups[2].Value) };
            foreach (Match x in Regex.Matches(text.Substring(m.Index), @"\[VProf\]\s+([A-Za-z][\w /]*?)\s+(\d+\.\d+)\s+(\d+\.\d+)\s+\d+\s+\d")) r.Parts[x.Groups[1].Value] = new[] { d(x.Groups[2].Value), d(x.Groups[3].Value) }; return r;
        }
        static Process Cs() { return Process.GetProcessesByName("cs2").FirstOrDefault(); }
        public static void Start(string args)
        {
            if (Cs() != null) throw new Exception("CS2 уже запущено, спершу закрий її"); if (Process.GetProcessesByName("steam").Length == 0) throw new Exception("Steam не запущено. Відкрий Steam, увійди й спробуй ще раз"); Engine.Log("cs2 bench: " + args); Process.Start(new ProcessStartInfo(Path.Combine(Cs2.SteamDir(), "steam.exe"), "-applaunch 730 -condebug " + args) { UseShellExecute = false });
        }
        // waits for the scene, measures until the game's report (or the time limit), gives frames in milliseconds
        public static List<double> Measure(Tail t, int wait, int limit, double skip, Func<bool> stop, Action<string> say, out Cs2Report rep)
        {
            var w = Stopwatch.StartNew(); bool seen = false; while (true) { if (stop()) throw new OperationCanceledException(); t.Read(); if (t.Scene1 != null) break; bool on = Cs() != null; seen |= on; if (seen && !on) throw new Exception("CS2 закрилась, не відкривши мапу"); if (!seen && w.Elapsed.TotalSeconds > 90) throw new Exception("CS2 не запустилась за 90 секунд"); if (w.Elapsed.TotalSeconds > wait) throw new Exception("бенчмарк у CS2 не почався"); Thread.Sleep(400); }
            int pid = Cs().Id; say("CS2 проходить бенчмарк. Нічого не натискай"); bool gone = false, manual = false; var ms = Frames.Capture(pid, limit, () => { t.Read(); if (stop()) return manual = true; if (Parse(t.Scene1) != null) return true; if (Cs() == null) return gone = true; return false; }); if (manual) throw new OperationCanceledException(); Thread.Sleep(1200); t.Read(); rep = Parse(t.Scene1); if (rep == null && gone) throw new Exception("CS2 закрили до кінця бенчмарку"); if (skip > 0) { double sum = 0; int i = 0; while (i < ms.Count && sum < skip * 1000) sum += ms[i++]; ms = ms.Skip(i).ToList(); } return ms;
        }
        public static BenchRec Record(string kind, List<double> ms, Cs2Report rep, int[] load, string note)
        {
            var r = Frames.Result(kind, ms, ms.Sum() / 1000, load[0], load[1], note); if (rep == null) return r; Action<string, double> set = (n, v) => r.M.First(x => x.N == n).V = v; set("Середній FPS", rep.Avg); set("P1", rep.P1); set("Час кадру P99", 1000 / rep.P1); set("Оцінка", Math.Sqrt(rep.Avg * rep.P1)); r.M[0].T = "За звітом самої CS2"; r.M[1].T = "За звітом самої CS2. Головний показник плавності";
            Action<string, string, string> part = (key, name, text) => { double[] v; if (rep.Parts.TryGetValue(key, out v)) r.M.Add(new Metric { N = name, V = v[1], U = "мс", B = -1, T = text }); }; part("Client Rendering", "Малювання", "Скільки забирає у важких кадрах. Найбільше: допоможе нижча графіка"); part("Server Simulation", "Такт сервера", "Логіка гри 64 рази на секунду. Залежить від процесора й пам'яті"); part("Client Simulation", "Логіка гравця", "Рух, анімації, інтерфейс. Залежить від процесора й пам'яті"); return r;
        }
        public static void Close() { var p = Cs(); if (p == null) return; p.CloseMainWindow(); if (!p.WaitForExit(15000)) { p.Refresh(); p.CloseMainWindow(); p.WaitForExit(10000); } }
        // the same run without the window, for checking the whole chain
        public static int Headless(string file)
        {
            var o = new StringBuilder(); int code = 1; try { var load = Frames.Load1(); double busy = Ready.Busy(3000); var t = new Tail(Log); Start("+map_workshop " + Map + " " + MapName); Cs2Report rep; var ms = Measure(t, 420, 400, 0, () => false, s => o.AppendLine(s), out rep); Close(); o.AppendLine("cs2 closed: " + (Cs() == null)); double own = 1000.0 * ms.Count / ms.Sum(); var r = Record("CS2, мапа-бенчмарк", ms, rep, load, "перевірка програми"); r.Load = busy; History.Add(r); o.AppendLine("own average " + own.ToString("0.0") + ", report " + (rep == null ? "none" : rep.Avg + " / " + rep.P1)); foreach (var m in r.M) o.AppendLine(m.N + " " + m.V.ToString("0.0")); code = rep != null && Math.Abs(own - rep.Avg) / rep.Avg < 0.05 ? 0 : 2; } catch (Exception e) { o.AppendLine("FAIL " + e); } File.WriteAllText(file, o.ToString(), Encoding.UTF8); return code;
        }        // CS2 opens replays only from its own folder
        public static string Demo(string file) { var dir = Game; if (string.Equals(Path.GetDirectoryName(file), dir, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(Path.GetFileNameWithoutExtension(file), @"^[\w\-]+$")) return Path.GetFileNameWithoutExtension(file); var to = Path.Combine(dir, "sharix_bench.dem"); if (new DriveInfo(Path.GetPathRoot(to)).AvailableFreeSpace < new FileInfo(file).Length + (1L << 30)) throw new Exception("на диску замало місця для копії повтору"); File.Copy(file, to, true); return "sharix_bench"; }
    }

    public partial class Shell
    {
        int csRuns = 1; string csDemo;
        void Cs2Rows(StackPanel p)
        {
            if (Cs2.Exe() == null) return; var chips = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in new[] { 1, 3 }) { int n = x; var r = new RadioButton { Content = n == 1 ? "1 прогін" : "3 прогони", GroupName = "csruns", Style = (Style)root.FindResource("Chip"), IsChecked = csRuns == n, VerticalAlignment = VerticalAlignment.Center }; r.Click += (s, e) => csRuns = n; chips.Children.Add(r); } var go = Btn("Запустити CS2", false, () => RunCs2Map()); go.Margin = new Thickness(12, 0, 0, 0); chips.Children.Add(go);
            var two = Two("Бенчмарк у самій CS2", "Програма запустить CS2 з мапою-бенчмарком, заміряє й закриє гру. Один прогін триває близько 3 хвилин, натискати нічого не треба" + (Cs2Bench.HasMap() ? "" : ". Мапу CS2 завантажить із майстерні Steam сама, перший раз довше")); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, chips));
            var d = Two("Бенчмарк по повтору матчу", "Твій матч із CS2, FACEIT чи Cybershoke, файл .dem. Програма запустить гру й скопіює команду: у меню натисни ~, потім Ctrl+V і Enter. Далі все саме, замір 2 хвилини"); d.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, d, Btn("Вибрати повтор…", false, () => RunCs2Demo())));
        }
        string CsNote() { string res = ""; try { var t = File.ReadAllText(Scale.VideoFile()); res = ", " + Scale.Value(t, "defaultres") + "x" + Scale.Value(t, "defaultresheight") + (Scale.Value(t, "fullscreen") == "1" ? " на весь екран" : " у вікні"); } catch (Exception) { } return BenchNote() + res; }
        bool CsBusy() { if (benchBusy || stressBusy || job != "") { Say("Зачекай, поки закінчиться поточна дія."); return true; } if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2: програма запустить її сама."); return true; } return false; }
        async Task RunCs2Map()
        {
            if (CsBusy() || !await ReadyToRun(false)) return; int runs = csRuns; benchBusy = true; benchStop = false; string end; var done = new List<BenchRec>(); try
            {
                for (int i = 0; i < runs; i++)
                {
                    string who = runs == 1 ? "" : "Прогін " + (i + 1) + " з " + runs + ". "; benchSay = who + "Запускаю CS2 з мапою-бенчмарком…"; if (i == 0) await Go("Бенчмарк"); var note = await Task.Run(() => CsNote()); var load = await Task.Run(() => Frames.Load1());
                    var r = await Task.Run(() => { var t = new Cs2Bench.Tail(Cs2Bench.Log); Cs2Bench.Start("+map_workshop " + Cs2Bench.Map + " " + Cs2Bench.MapName); Cs2Report rep; var ms = Cs2Bench.Measure(t, 420, 400, 0, () => benchStop, s => benchSay = who + s, out rep); Cs2Bench.Close(); return Cs2Bench.Record("CS2, мапа-бенчмарк", ms, rep, load, note); }); r.Apps = ready.Apps; r.Load = ready.Load; KeepBench(r); done.Add(r); if (i + 1 < runs) { benchSay = who + "Готово. Наступний за 10 секунд"; for (int k = 0; k < 10 && !benchStop; k++) await Task.Delay(1000); }
                }
                var mid = done.OrderBy(x => History.Get(x, "P1")).ElementAt(done.Count / 2); benchOpen = mid.Id; end = (runs == 1 ? "CS2" : "CS2, середній з " + runs + " прогонів") + ": середній FPS " + History.Get(mid, "Середній FPS").ToString("0") + ", 1% low " + History.Get(mid, "P1").ToString("0") + ".";
            }
            catch (OperationCanceledException) { end = "Бенчмарк зупинено. CS2 можеш закрити сам."; } catch (Exception e) { end = "Бенчмарк не вийшов: " + e.Message + "."; Engine.Log("ERROR cs2 bench " + e); } benchBusy = false; await Go("Бенчмарк"); Activate(); Say(end);
        }
        async Task RunCs2Demo()
        {
            if (CsBusy()) return; var dlg = new OpenFileDialog { Filter = "Повтор CS2 (*.dem)|*.dem", FileName = csDemo ?? "", InitialDirectory = Path.GetDirectoryName(Cs2Bench.Log) }; if (dlg.ShowDialog(this) != true) return; csDemo = dlg.FileName; if (!await ReadyToRun(false)) return; benchBusy = true; benchStop = false; string end; try
            {
                benchSay = "Готую повтор…"; await Go("Бенчмарк"); var name = await Task.Run(() => Cs2Bench.Demo(csDemo)); var cmd = "playdemo " + name; Clipboard.SetText(cmd); var note = await Task.Run(() => CsNote()); var load = await Task.Run(() => Frames.Load1()); benchSay = "Коли з'явиться меню CS2: натисни ~, потім Ctrl+V і Enter (команда " + cmd + ")"; string kind = "CS2, повтор " + Path.GetFileNameWithoutExtension(csDemo);
                var r = await Task.Run(() => { var t = new Cs2Bench.Tail(Cs2Bench.Log); Cs2Bench.Start(""); Cs2Report rep; var ms = Cs2Bench.Measure(t, 600, 135, 15, () => benchStop, s => { benchSay = "Записую кадри повтору, 2 хвилини. Нічого не натискай"; System.Media.SystemSounds.Asterisk.Play(); }, out rep); System.Media.SystemSounds.Asterisk.Play(); Cs2Bench.Close(); return Cs2Bench.Record(kind, ms, null, load, note); }); r.Apps = ready.Apps; r.Load = ready.Load; KeepBench(r); benchOpen = r.Id; end = kind + ": середній " + History.Get(r, "Середній FPS").ToString("0") + ", 1% low " + History.Get(r, "P1").ToString("0") + ".";
            }
            catch (OperationCanceledException) { end = "Бенчмарк зупинено. CS2 можеш закрити сам."; } catch (Exception e) { end = "Бенчмарк не вийшов: " + e.Message + "."; Engine.Log("ERROR cs2 demo " + e); } benchBusy = false; await Go("Бенчмарк"); Activate(); Say(end);
        }
    }

    public static class Cs2BenchTest
    {
        const string Sample = "12/31 19:45:45 [HostStateManager] Host activate: Idle (levelload)\n12/31 19:45:47 [HostStateManager] Host activate: Loading (de_dust2)\n12/31 19:47:59 [VProf] FPS: Avg=679.3, P1=201.3\n12/31 19:47:59 [VProf]\n12/31 19:47:59 [VProf]           FrameTotal   1.47   4.97    87897   1.47   4.97     4.90   6.77      129   4.90   6.77\n12/31 19:47:59 [VProf]     Client Rendering   0.90   1.67    87897   0.90   1.67     1.56   3.14      129   1.56   3.14\n12/31 19:47:59 [VProf]    Server Simulation   0.14   1.91     8281   1.53   2.21     1.92   2.72      129   1.92   2.72\n";
        public static void Run(Action<string, bool> ck)
        {
            var r = Cs2Bench.Parse(Sample); ck("CS2 report read", r != null && r.Avg == 679.3 && r.P1 == 201.3 && r.Parts["Client Rendering"][1] == 1.67 && r.Parts["Server Simulation"][1] == 1.91); ck("no report, no result", Cs2Bench.Parse("Host activate: Loading (de_dust2)") == null); var b = Cs2Bench.Record("x", Enumerable.Repeat(1.5, 5000).ToList(), r, new[] { 1, 1 }, ""); ck("the game's own numbers win", History.Get(b, "P1") == 201.3 && History.Get(b, "Такт сервера") == 1.91 && Math.Abs(History.Get(b, "Оцінка") - 369.8) < 0.2);
            var f = Path.Combine(Path.GetTempPath(), "sharix-cs2log.txt"); try { File.WriteAllText(f, "old report\nHost activate: Loading (de_x)\n[VProf] FPS: Avg=1.0, P1=1.0\n"); File.SetLastWriteTime(f, DateTime.Now.AddHours(-1)); var t = new Cs2Bench.Tail(f); t.Read(); ck("yesterday's log ignored", t.All == "" && t.Scene1 == null); File.WriteAllText(f, "Host activate: Idle (levelload)\n"); t.Read(); ck("menu is not a benchmark", t.Scene1 == null); File.AppendAllText(f, "Host activate: Playing Demo (1.dem)\n"); t.Read(); ck("replay start noticed", t.Scene1 != null && t.Scene1.Contains("1.dem")); } finally { File.Delete(f); }
        }
    }
}
