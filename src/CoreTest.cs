// Per-core stability test for PBO / Curve Optimizer: loads one physical core at a time, checks every result, and remembers on disk which core was tested when the PC crashed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class CoreRes { public int Core, Rounds, Mhz; public double Sec; public string State = "", What = ""; public bool Bad { get { return State != ""; } } }   // State: "" fine so far, "error" wrong answer, "whea" hardware event, "crash" PC restarted here
    public class CoreRun
    {
        public long Begun, Since; public int Per = 360, Rounds = 1, Load, Now = -1, Round, Pid; public string Phase = "", Note = ""; public bool Running; public List<CoreRes> R = new List<CoreRes>();
        public CoreRes Of(int core) { var x = R.FirstOrDefault(c => c.Core == core); if (x == null) { x = new CoreRes { Core = core, Rounds = Rounds }; R.Add(x); } return x; }
        public int Remaining() { return R.Where(c => !c.Bad).Sum(c => Math.Max(0, Rounds - c.Rounds)) * Per; }
    }

    public static class CoreTest
    {
        public const string Name = "Процесор, ядра по черзі", Site = "https://github.com/sp00n/corecycler";
        public static string File1 = Path.Combine(Path.GetDirectoryName(Engine.LogFile), "core-test.json");
        static readonly object gate = new object(); static CoreRun active; static volatile bool quitting;
        // replaced only by self-tests: answers without load, and hardware events
        public static Func<int, bool, int, ulong> Fake; public static Func<DateTime, List<WheaHit>> Events = Stress.Whea;

        // ---------------------------------------------------------------- which logical processors belong to which physical core
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetLogicalProcessorInformation(IntPtr b, ref int len);
        static List<int[]> cores; static List<ulong> l3;
        static void Read()
        {
            if (cores != null) return; var c = new List<int[]>(); var g = new List<ulong>(); int n = 0; GetLogicalProcessorInformation(IntPtr.Zero, ref n); var b = Marshal.AllocHGlobal(Math.Max(n, 32));
            try { if (GetLogicalProcessorInformation(b, ref n)) for (int o = 0; o + 32 <= n; o += 32) { ulong m = (ulong)Marshal.ReadInt64(b, o); int kind = Marshal.ReadInt32(b, o + 8); if (kind == 0) c.Add(Bits(m)); else if (kind == 2 && Marshal.ReadByte(b, o + 16) == 3) g.Add(m); } } finally { Marshal.FreeHGlobal(b); }
            if (c.Count == 0) c = Enumerable.Range(0, Environment.ProcessorCount).Select(i => new[] { i }).ToList(); l3 = g; cores = c.OrderBy(x => x[0]).ToList();
        }
        static int[] Bits(ulong m) { return Enumerable.Range(0, 64).Where(i => (m >> i & 1) != 0).ToArray(); }
        public static List<int[]> Cores { get { Read(); return cores; } }
        public static bool Amd { get { return (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "VendorIdentifier", "") as string ?? "").Contains("AMD"); } }
        // Ryzen numbers APIC ids per core complex with a power-of-two step, so 12 threads take 16 numbers; on Intel the numbering is not predictable
        public static int OfApic(int apic) { Read(); return Amd ? OfApic(apic, cores, l3) : -1; }
        public static int OfApic(int apic, List<int[]> cs, List<ulong> groups)
        {
            var g = groups.Select(Bits).OrderBy(x => x[0]).ToList(); if (g.Count == 0) g.Add(cs.SelectMany(x => x).ToArray()); int step = 1; while (step < g.Max(x => x.Length)) step *= 2;
            int a = apic / step, i = apic % step; if (apic < 0 || a >= g.Count || i >= g[a].Length) return -1; return cs.FindIndex(x => x.Contains(g[a][i]));
        }
        // neighbours rest between turns: 0, 4, 1, 5, 2, 6, 3, 7
        public static List<int> Order(IEnumerable<int> pick) { var l = pick.OrderBy(x => x).ToList(); int h = (l.Count + 1) / 2; return Enumerable.Range(0, l.Count).Select(i => i % 2 == 0 ? l[i / 2] : l[h + i / 2]).ToList(); }
        public static CoreRun New(IEnumerable<int> pick, int per, int rounds, int load) { return new CoreRun { Per = per, Rounds = rounds, Load = load, Begun = DateTime.UtcNow.Ticks, R = Order(pick).Select(c => new CoreRes { Core = c }).ToList() }; }

        // ---------------------------------------------------------------- progress on disk
        public static void Save(CoreRun s)
        {
            lock (gate) try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(File1)); if (quitting) s.Running = false; var b = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(s)); var t = File1 + ".tmp";
                    using (var f = new FileStream(t, FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough)) { f.Write(b, 0, b.Length); f.Flush(true); }
                    if (File.Exists(File1)) File.Replace(t, File1, null); else File.Move(t, File1);
                }
                catch (IOException e) { Engine.Log("core test save: " + e.Message); } catch (UnauthorizedAccessException e) { Engine.Log("core test save: " + e.Message); }
        }
        public static CoreRun Load()
        {
            lock (gate) foreach (var f in new[] { File1, File1 + ".tmp" }) try { if (!File.Exists(f)) continue; var s = new JavaScriptSerializer().Deserialize<CoreRun>(File.ReadAllText(f, Encoding.UTF8)); if (s != null && s.R != null && s.R.Count > 0) return s; } catch (Exception e) { Engine.Log("core test load: " + e.Message); }
            return null;
        }
        public static void Forget() { lock (gate) foreach (var f in new[] { File1, File1 + ".tmp" }) try { File.Delete(f); } catch (IOException) { } }
        // the window is closing normally: this is not a crash
        public static void Quit() { var s = active; if (s == null) return; lock (gate) { quitting = true; s.Note = "Програму закрили під час перевірки ядра " + s.Now + "."; } Save(s); Stress.ForgetInterrupted(); }

        // ---------------------------------------------------------------- load
        // heavy: six independent chains of a chaotic map on 128-bit vectors in the first-level cache. One wrong bit grows with every step, so it cannot disappear before the final check
        public static ulong Heavy(Vector4[] a, int seed, int rounds)
        {
            int n = a.Length; for (int i = 0; i < n; i++) a[i] = new Vector4(3.6f + ((i * 7919 + seed * 104729) & 0xFFF) / 11000f, 3.61f + ((i * 6101 + seed * 7907) & 0xFFF) / 11000f, 3.62f + ((i * 4001 + seed * 6007) & 0xFFF) / 11500f, 3.6f + ((i * 3001 + seed * 5003) & 0xFFF) / 11000f);
            var one = Vector4.One; var k1 = new Vector4(0.39f); var k0 = new Vector4(3.6f); var x = new Vector4(0.31f, 0.37f, 0.41f, 0.43f); var y = x * 1.01f; var z = x * 1.02f; var u = x * 1.03f; var v = x * 1.04f; var w = x * 1.05f;
            for (int k = 0; k < rounds; k++)
                for (int i = 0; i + 6 <= n; i += 6)
                {
                    x = a[i] * x * (one - x); y = a[i + 1] * y * (one - y); z = a[i + 2] * z * (one - z); u = a[i + 3] * u * (one - u); v = a[i + 4] * v * (one - v); w = a[i + 5] * w * (one - w);
                    a[i] = k0 + k1 * y; a[i + 1] = k0 + k1 * z; a[i + 2] = k0 + k1 * u; a[i + 3] = k0 + k1 * v; a[i + 4] = k0 + k1 * w; a[i + 5] = k0 + k1 * x;
                }
            ulong h = (ulong)seed + 1; foreach (var q in a.Concat(new[] { x, y, z, u, v, w })) foreach (var f in new[] { q.X, q.Y, q.Z, q.W }) { h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(f)) * 0x100000001B3UL; h ^= h >> 31; } return h;
        }
        const int LightRounds = 60, HeavyRounds = 8000, HeavyTable = 1536;
        static Func<int, ulong> Worker(int core, bool heavy)
        {
            var fake = Fake; if (fake != null) return s => { Thread.Sleep(5); return fake(core, heavy, s); };
            if (heavy) { var v = new Vector4[HeavyTable]; return s => Heavy(v, s, HeavyRounds); } var a = new double[Stress.Table]; return s => Stress.Work(a, s, LightRounds);
        }
        // light: one thread with short rests, the clock jumps to its maximum. Heavy: all threads of the core without rests
        static string Drive(Run1 r, int core, bool heavy, ulong[] ans, DateTime end)
        {
            string bad = null; var ts = (heavy ? Cores[core] : Cores[core].Take(1)).Select(cpu => new Thread(() =>
            {
                try
                {
                    Stress.Pin(cpu); var f = Worker(core, heavy); int i = cpu; var w = Stopwatch.StartNew();
                    while (!r.Stop && bad == null && DateTime.UtcNow < end) { int s = i++ % Stress.Seeds; if (f(s) != ans[s]) bad = "неправильний результат обчислень"; if (!heavy && w.ElapsedMilliseconds > 700) { Thread.Sleep(60); w.Restart(); } }
                }
                catch (Exception e) { bad = "збій обчислень: " + e.Message; }
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }).ToList();
            ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join()); return bad;
        }

        // real clock of a core from the Windows counters: base clock times "processor performance"
        sealed class Clock : IDisposable
        {
            readonly List<PerformanceCounter[]> l = new List<PerformanceCounter[]>();
            public Clock()
            {
                try { foreach (var i in new PerformanceCounterCategory("Processor Information").GetInstanceNames().Where(x => !x.Contains("Total")).OrderBy(x => int.Parse(x.Split(',')[0])).ThenBy(x => int.Parse(x.Split(',')[1]))) l.Add(new[] { new PerformanceCounter("Processor Information", "Processor Frequency", i), new PerformanceCounter("Processor Information", "% Processor Performance", i) }); }
                catch (Exception e) { l.Clear(); Engine.Log("core clock: " + e.Message); }
            }
            public int Mhz(int cpu) { try { return cpu < l.Count ? (int)(l[cpu][0].NextValue() * l[cpu][1].NextValue() / 100) : 0; } catch (Exception) { return 0; } }
            public void Dispose() { foreach (var x in l) foreach (var c in x) c.Dispose(); }
        }

        // ---------------------------------------------------------------- the test
        static void Fail(CoreRun s, int core, string state, string what) { var c = s.Of(core); if (c.State == "crash" || c.State == "error" && state != "crash") return; c.State = state; c.What = what; }
        // the event names the core itself; if it does not, the core under test is blamed
        static void Whea(CoreRun s, DateTime from, DateTime to, HashSet<long> seen, int now)
        {
            try { foreach (var h in Events(from)) { if (h.At > to || !seen.Add(h.Id) || !h.Curve) continue; int c = h.Core >= 0 ? h.Core : now; if (c >= 0) Fail(s, c, "whea", "Windows записала апаратну помилку WHEA " + h.Event + (h.Core >= 0 ? " на цьому ядрі" : " під час його перевірки")); } } catch (Exception e) { Engine.Log("core test whea: " + e.Message); }
        }
        public static void Run(Run1 r, CoreRun s)
        {
            var from = DateTime.UtcNow; var seen = new HashSet<long>(); s.Running = true; s.Now = -1; s.Note = ""; s.Since = from.Ticks; using (var me = Process.GetCurrentProcess()) s.Pid = me.Id; quitting = false; active = s; bool quit = false; Thread view = null;
            try
            {
                Save(s); r.Stage = "Готую еталон"; r.Seconds = s.Remaining(); var light = Stress.Answers(() => Worker(0, false)); var heavy = Stress.Answers(() => Worker(0, true)); r.From = DateTime.Now;
                view = new Thread(() =>
                {
                    using (var clock = Fake == null ? new Clock() : null) while (!quit)
                        {
                            int c = s.Now; if (c >= 0)
                            {
                                int m = clock == null ? 0 : clock.Mhz(Cores[c][0]); var x = s.R.First(k => k.Core == c); if (m > x.Mhz && m < 9000) x.Mhz = m; var left = Math.Max(0, s.Per - (DateTime.UtcNow - new DateTime(s.Since, DateTimeKind.Utc)).TotalSeconds); var ok = s.R.Where(k => !k.Bad && k.Rounds > 0).Select(k => k.Core).OrderBy(k => k).ToList(); var no = s.R.Where(k => k.Bad).Select(k => k.Core).OrderBy(k => k).ToList();
                                r.Note = "Частота: " + (m > 0 ? m + " МГц" : "невідома") + ". На це ядро лишилось " + TimeSpan.FromSeconds(left).ToString(@"m\:ss") + (ok.Count > 0 ? "\nБез помилок: " + string.Join(", ", ok) : "") + (no.Count > 0 ? "\nНестабільні: " + string.Join(", ", no) : "");
                            }
                            for (int i = 0; i < 10 && !quit; i++) Thread.Sleep(100);
                        }
                }) { IsBackground = true }; view.Start();
                for (int round = 1; round <= s.Rounds && !r.Stop; round++)
                    foreach (var c in s.R.ToList())
                    {
                        if (r.Stop) break; if (c.Bad || c.Rounds >= round) continue; s.Now = c.Core; s.Round = round; s.Since = DateTime.UtcNow.Ticks; var start = new DateTime(s.Since, DateTimeKind.Utc); string bad = null;
                        foreach (bool hard in s.Load == 1 ? new[] { false } : s.Load == 2 ? new[] { true } : new[] { false, true })
                        {
                            s.Phase = hard ? "важке навантаження" : "легке навантаження"; r.Stage = "Ядро " + c.Core + ", коло " + round + " з " + s.Rounds + ", " + s.Phase; Save(s);      // on disk before the load starts
                            bad = Drive(r, c.Core, hard, hard ? heavy : light, start.AddSeconds(s.Load == 0 && !hard ? s.Per / 2.0 : s.Per)); if (bad != null || r.Stop) break;
                        }
                        c.Sec += Math.Min(s.Per, (DateTime.UtcNow - start).TotalSeconds);
                        if (bad != null) { Fail(s, c.Core, "error", bad + " (" + s.Phase + ", коло " + round + ")"); r.Error("Ядро " + c.Core + ": " + bad); } else if (!r.Stop) c.Rounds = round;
                        Whea(s, from, DateTime.MaxValue, seen, c.Core); s.Phase = ""; Save(s); r.Seconds = (int)(DateTime.Now - r.From).TotalSeconds + s.Remaining();
                    }
                Thread.Sleep(Fake == null ? 1000 : 0); Whea(s, from, DateTime.MaxValue, seen, s.Now); r.Passes = s.R.Max(c => c.Rounds);
            }
            finally { quit = true; if (view != null) view.Join(); s.Running = false; s.Now = -1; s.Phase = ""; Save(s); active = null; }
        }
        // one short round over every core, for "all tests"
        public static void Quick(Run1 r) { Run(r, New(Enumerable.Range(0, Cores.Count), Math.Max(4, r.Seconds / Cores.Count), 1, 0)); }

        // ---------------------------------------------------------------- after a crash
        static DateTime? First(string what, DateTime from, DateTime to)
        {
            Func<DateTime, string> t = x => x.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture); var q = new EventLogQuery("System", PathType.LogName, "*[System[" + what + " and TimeCreated[@SystemTime>='" + t(from) + "' and @SystemTime<='" + t(to) + "']]]");
            using (var r = new EventLogReader(q)) using (var e = r.ReadEvent()) return e == null || e.TimeCreated == null ? (DateTime?)null : e.TimeCreated.Value.ToUniversalTime();
        }
        public static DateTime? Boot(DateTime from) { return First("Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12", from, DateTime.UtcNow.AddMinutes(1)); }
        // Windows writes event 41 when the previous session did not end properly
        public static bool Dirty(DateTime boot) { return First("Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41", boot.AddMinutes(-1), boot.AddMinutes(10)) != null; }
        static bool Alive(CoreRun s) { try { using (var me = Process.GetCurrentProcess()) using (var p = Process.GetProcessById(s.Pid)) return p.Id != me.Id && p.ProcessName == me.ProcessName && p.StartTime.ToUniversalTime().Ticks <= s.Since; } catch (Exception) { return false; } }
        // turns an unfinished record into a result; null when there is nothing new to tell
        public static CoreRun Recover() { return Recover(Boot, Dirty); }
        public static CoreRun Recover(Func<DateTime, DateTime?> boot, Func<DateTime, bool> dirty)
        {
            var s = Load(); if (s == null || !s.Running || active != null || Alive(s)) return null; var since = new DateTime(s.Since, DateTimeKind.Utc); var b = boot(since); string where = s.Now < 0 ? "" : " на ядрі " + s.Now;
            if (b != null && dirty(b.Value))
            {
                if (s.Now >= 0) Fail(s, s.Now, "crash", "ПК завис або перезавантажився саме тут (коло " + s.Round + (s.Phase == "" ? "" : ", " + s.Phase) + ")"); Whea(s, since, b.Value.AddMinutes(10), new HashSet<long>(), s.Now); s.Note = "Перевірка обірвалась" + where + ": ПК завис або раптово перезавантажився.";
            }
            else s.Note = "Перевірка обірвалась" + where + ": " + (b != null ? "ПК перезавантажили." : "програму закрили.");
            s.Running = false; s.Now = -1; s.Phase = ""; Save(s); return s;
        }

        // ---------------------------------------------------------------- words
        public static string Summary(CoreRun s)
        {
            Func<Func<CoreRes, bool>, string> l = f => string.Join(", ", s.R.Where(f).Select(c => c.Core).OrderBy(c => c)); var o = new List<string>(); string ok = l(c => !c.Bad && c.Rounds > 0), er = l(c => c.State == "error"), wh = l(c => c.State == "whea"), cr = l(c => c.State == "crash"), no = l(c => !c.Bad && c.Rounds == 0);
            if (cr != "") o.Add("перезавантаження ПК на ядрі: " + cr); if (er != "") o.Add("помилки обчислень на ядрі: " + er); if (wh != "") o.Add("апаратні помилки WHEA на ядрі: " + wh); if (ok != "") o.Add("без помилок: " + ok); if (no != "") o.Add("не перевірено: " + no); return string.Join("; ", o);
        }
        public static List<string> Advice(CoreRun s, bool amd)
        {
            var o = new List<string>(); var bad = s.R.Where(c => c.Bad).OrderBy(c => c.Core).ToList();
            foreach (var c in bad)
            {
                bool hard = c.State != "error"; if (amd) o.Add("Ядро " + c.Core + ": у BIOS зроби криву м'якшою на " + (hard ? "10 (наприклад, з -20 на -10)" : "5 (наприклад, з -20 на -15)") + " тільки для цього ядра."); else o.Add("Ядро " + c.Core + ": послаб зниження напруги (undervolt) приблизно на " + (hard ? "20" : "10") + " мВ або прибери розгін.");
            }
            if (bad.Count > 0 && amd) o.Add("Де це: BIOS → Precision Boost Overdrive → Curve Optimizer → Per Core. Ядра там теж рахуються з 0. Якщо крива ядра вже 0, вимкни PBO і перевір пам'ять: справа не в кривій.");
            if (bad.Count > 0) o.Add("Потім перевір ці ядра ще раз. Помилка повторилась: послаб ще на стільки ж."); else if (s.R.All(c => c.Rounds >= s.Rounds)) o.Add("Помилок не знайдено.");
            o.Add("Навіть чистий результат не є гарантією. Офіційний CoreCycler із Prime95 навантажує інакше й може знайти більше."); return o;
        }
    }

    public partial class Shell
    {
        // a chip that can be switched off again
        class Chip2 : RadioButton { protected override void OnToggle() { IsChecked = IsChecked != true; } }
        HashSet<int> corePick; int corePer = 360, coreRounds = 1, coreLoad;
        static string Long(int sec) { return sec < 3600 ? Math.Max(1, (int)Math.Round(sec / 60.0)) + " хв" : sec / 3600 + " год" + (sec % 3600 >= 60 ? " " + sec % 3600 / 60 + " хв" : ""); }

        public const string CoreMeans = "Що означає результат:\n• без помилок: за цей час ядро не помилилось, але це не гарантія\n• помилка: ядро порахувало неправильно, його крива занизька\n• апаратна помилка: збій ядра записала сама Windows\n• ПК перезавантажився: найслабше ядро, його криву треба послабити найбільше";
        public static string CoreAsk(int sec) { return "Перевірка ядер по черзі, приблизно " + Long(sec) + ".\n\nПрограма навантажує одне ядро за раз на найвищій частоті й звіряє кожен результат. Так видно, якому ядру не вистачає напруги після PBO або Curve Optimizer.\n\nПК може зависнути або перезавантажитись. Збережи роботу, закрий ігри й важливі програми. Після запуску програма покаже, на якому ядрі це сталося.\n\n" + CoreMeans + "\n\nНапругу й BIOS програма не змінює. Зупинити можна будь-коли. Почати?"; }
        async Task CoreStart(CoreRun s)
        {
            if (stressBusy) return; if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2."); return; } if (Process.GetProcessesByName("TM5").Length > 0) { Say("Спершу закрий TestMem5."); return; } if (s.R.Count == 0) { Say("Вибери хоча б одне ядро."); return; }
            if (Msg.Show(this, CoreAsk(s.Remaining()), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            stressBusy = true; stressDone = new List<Run1>(); Stress.ForgetInterrupted(); var r = stress = new Run1 { Name = CoreTest.Name, Seconds = s.Remaining() }; await Go("Стрес-тест"); await Task.Run(() => Stress.Do(r, x => CoreTest.Run(x, s))); if (r.Fail != null) stressDone.Add(r);
            Journal.Add("Стрес-тест", CoreTest.Name, (r.Fail != null ? r.Fail.Message : (r.Stop ? "зупинено; " : "") + CoreTest.Summary(s)) + ", " + (DateTime.Now - r.From).TotalMinutes.ToString("0.#") + " хв", 0, null);
            stress = null; stressBusy = false; if (nav["Стрес-тест"].IsChecked == true) await Go("Стрес-тест"); Say(r.Fail != null ? "Перевірка не вдалася: " + r.Fail.Message : s.R.Any(c => c.Bad) ? "Є нестабільні ядра, порада на сторінці." : r.Stop ? "Перевірку зупинено, помилок не було." : "Перевірку ядер закінчено, помилок немає.");
        }
        async Task CoreRecover()
        {
            var s = await Task.Run(() => CoreTest.Recover()); if (s == null) return; Stress.ForgetInterrupted(); Journal.Add("Стрес-тест", CoreTest.Name, s.Note + " " + CoreTest.Summary(s), 0, null); await Go("Стрес-тест"); Say(s.Note);
        }
        void CorePart(StackPanel p)
        {
            p.Children.Add(H("Ядра по черзі")); var s = CoreTest.Load(); int n = CoreTest.Cores.Count; if (corePick == null) corePick = new HashSet<int>(Enumerable.Range(0, n));
            Action<UIElement, string, string> row = (right, a, b) => { var t = Two(a, b); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, right)); };
            if (s != null && !s.Running)
            {
                foreach (var c in s.R.OrderBy(x => x.Core)) row(Text(c.State == "crash" ? "ПК перезавантажився" : c.State == "whea" ? "апаратна помилка" : c.Bad ? "помилка" : c.Rounds == 0 ? "не перевірено" : "без помилок", 16, c.Bad ? "Warn" : c.Rounds == 0 ? "Muted" : "Good"), "Ядро " + c.Core, c.Bad ? c.What : (c.Sec > 0 ? "Перевірено " + Long((int)c.Sec) : "Ще не перевірялось") + (c.Mhz > 0 ? ", найвища частота " + c.Mhz + " МГц" : ""));
                var h = Text((s.Note == "" ? "" : s.Note + "\n") + string.Join("\n", CoreTest.Advice(s, CoreTest.Amd)), 14, "Muted"); h.Margin = new Thickness(2, 12, 0, 6); h.MaxWidth = 860; h.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(h);
                var bs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 14) }; if (s.Remaining() > 0) { var go = Btn("Продовжити з місця зупинки", true, () => CoreStart(s)); go.Margin = new Thickness(0, 0, 10, 0); bs.Children.Add(go); }
                var bad = s.R.Where(c => c.Bad && c.Core < n).Select(c => c.Core).ToList(); if (bad.Count > 0) { var again = Btn("Перевірити ці ядра ще раз", false, () => CoreStart(CoreTest.New(bad, s.Per, s.Rounds, s.Load))); again.Margin = new Thickness(0, 0, 10, 0); bs.Children.Add(again); }
                bs.Children.Add(Btn("Прибрати результат", false, async () => { CoreTest.Forget(); await Go("Стрес-тест"); })); p.Children.Add(bs);
            }
            Style chip = (Style)root.FindResource("Chip"); var total = Text("", 13, "Muted"); Button all = null; var boxes = new List<Chip2>();
            Action sync = () => { total.Text = "Приблизно " + Long(corePick.Count * corePer * coreRounds) + ". Можна зупинити будь-коли. Напругу й BIOS програма не змінює"; all.Content = corePick.Count == n ? "Зняти все" : "Вибрати все"; };
            var w = new WrapPanel { MaxWidth = 460 }; for (int i = 0; i < n; i++) { int c = i; var x = new Chip2 { Content = c.ToString(), GroupName = "core" + c, Style = chip, IsChecked = corePick.Contains(c), Margin = new Thickness(0, 0, 0, 5) }; System.Windows.Automation.AutomationProperties.SetName(x, "Ядро " + c); x.Checked += (o, e) => { corePick.Add(c); sync(); }; x.Unchecked += (o, e) => { corePick.Remove(c); sync(); }; boxes.Add(x); w.Children.Add(x); }
            all = Btn("", false, () => { bool on = corePick.Count < n; foreach (var x in boxes) x.IsChecked = on; return Task.FromResult(0); }); all.Margin = new Thickness(10, 0, 0, 0); all.VerticalAlignment = VerticalAlignment.Center; var cr = new StackPanel { Orientation = Orientation.Horizontal }; cr.Children.Add(w); cr.Children.Add(all); row(cr, "Ядра", "Найвищий буст на одному ядрі. Саме тут видно занизький Curve Optimizer");
            Func<string, string[], int[], int, Action<int>, UIElement> chips = (g, names, vals, now, set) => { var l = new StackPanel { Orientation = Orientation.Horizontal }; for (int i = 0; i < vals.Length; i++) { int v = vals[i]; var x = new RadioButton { Content = names[i], GroupName = g, Style = chip, IsChecked = v == now }; x.Click += (o, e) => { set(v); sync(); }; l.Children.Add(x); } return l; };
            row(chips("cper", new[] { "Коротко, 1 хв", "Звичайно, 6 хв", "На ніч, 20 хв" }, new[] { 60, 360, 1200 }, corePer, v => corePer = v), "Час на ядро", "Що довше, то більше шансів зловити рідкісну помилку"); row(chips("crnd", new[] { "1", "2", "3", "5" }, new[] { 1, 2, 3, 5 }, coreRounds, v => coreRounds = v), "Скільки кіл", "Після кола ядро встигає охолонути, і тест починається з холодного");
            row(chips("cload", new[] { "Обидва", "Легке", "Важке" }, new[] { 0, 1, 2 }, coreLoad, v => coreLoad = v), "Навантаження", "Легке дає найвищу частоту, важке найбільше гріє ядро"); var tt = Two("Почати перевірку", ""); tt.Children.Add(total); tt.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, tt, Btn("Почати", true, () => CoreStart(CoreTest.New(corePick, corePer, coreRounds, coreLoad)))));
            row(Btn("Відкрити сторінку", false, () => { Process.Start("explorer.exe", "\"" + CoreTest.Site + "\""); return Task.FromResult(0); }), "Офіційний CoreCycler", "Окрема безкоштовна програма з Prime95 для найретельнішої перевірки. Сюди не входить: її ліцензія забороняє комерційне використання"); sync();
        }
    }

    public static class CoreCheck
    {
        public static CoreRun Demo() { var s = CoreTest.New(Enumerable.Range(0, 8), 360, 1, 0); foreach (var c in s.R) { c.Rounds = 1; c.Sec = 360; c.Mhz = 4840 - c.Core * 15; } var a = s.Of(0); a.State = "crash"; a.What = "ПК завис або перезавантажився саме тут (коло 1, легке навантаження)"; a = s.Of(5); a.State = "error"; a.What = "неправильний результат обчислень (важке навантаження, коло 1)"; s.Of(7).Rounds = 0; s.Of(7).Sec = 0; s.Of(7).Mhz = 0; return s; }
        // logic only: answers are pretended, so the processor is not loaded
        public static void Logic(Action<string, bool> ck, StringBuilder o)
        {
            var file = CoreTest.File1; CoreTest.File1 = Path.Combine(Path.GetTempPath(), "sharix-core-test.json"); var none = new List<WheaHit>();
            try
            {
                CoreTest.Forget(); ck("alternate order", string.Join(",", CoreTest.Order(Enumerable.Range(0, 8))) == "0,4,1,5,2,6,3,7" && string.Join(",", CoreTest.Order(new[] { 6, 2, 3 })) == "2,6,3"); ck("every logical processor has one core", CoreTest.Cores.SelectMany(x => x).OrderBy(x => x).SequenceEqual(Enumerable.Range(0, Environment.ProcessorCount)));
                var cs = Enumerable.Range(0, 12).Select(i => new[] { i * 2, i * 2 + 1 }).ToList(); var l3 = new List<ulong> { 0xFFF, 0xFFF000 }; ck("apic numbers of a 12-core Ryzen", CoreTest.OfApic(11, cs, l3) == 5 && CoreTest.OfApic(16, cs, l3) == 6 && CoreTest.OfApic(27, cs, l3) == 11 && CoreTest.OfApic(13, cs, l3) == -1);
                var va = new Vector4[1536]; ulong h = CoreTest.Heavy(va, 3, 50); ck("heavy work repeatable and seed dependent", h == CoreTest.Heavy(va, 3, 50) && h != CoreTest.Heavy(va, 4, 50));

                CoreTest.Fake = (c, heavy, seed) => (ulong)seed; CoreTest.Events = d => none; var s = CoreTest.New(new[] { 0, 1 }, 1, 2, 0); var r = new Run1 { Name = "logic" }; CoreTest.Run(r, s); ck("clean run passes", s.R.All(x => !x.Bad && x.Rounds == 2) && r.Errors == 0 && !CoreTest.Load().Running && s.Remaining() == 0); ck("a pass is not called a guarantee", CoreTest.Advice(s, true).Any(x => x.Contains("не є гарантією")));
                int asked = 0; CoreTest.Fake = (c, heavy, seed) => { if (c == 1 && heavy && ++asked > 20) return 999; return (ulong)seed; };
                s = CoreTest.New(new[] { 0, 1 }, 1, 2, 0); r = new Run1 { Name = "logic" }; CoreTest.Run(r, s); var one = s.Of(1); ck("wrong answer blames only its core: " + one.What, one.State == "error" && one.What.Contains("важке") && s.Of(0).Rounds == 2 && !s.Of(0).Bad && r.Errors == 1); ck("advice for a wrong answer", CoreTest.Advice(s, true)[0].StartsWith("Ядро 1") && CoreTest.Advice(s, true)[0].Contains("на 5 "));
                CoreTest.Fake = (c, heavy, seed) => (ulong)seed; CoreTest.Events = d => new List<WheaHit> { new WheaHit { Id = 7, Event = 18, Core = 0, Curve = true, At = DateTime.UtcNow }, new WheaHit { Id = 8, Event = 17, Core = 1, At = DateTime.UtcNow } }; s = CoreTest.New(new[] { 1 }, 1, 1, 1); CoreTest.Run(new Run1 { Name = "logic" }, s); ck("event blames the core it names", s.Of(0).State == "whea" && !s.Of(1).Bad); CoreTest.Events = d => none;
                var stop = new Run1 { Name = "logic" }; s = CoreTest.New(new[] { 0, 1 }, 30, 1, 1); var w = Stopwatch.StartNew(); var t = Task.Run(() => CoreTest.Run(stop, s)); Thread.Sleep(700); var disk = CoreTest.Load(); stop.Stop = true; ck("stops at once", t.Wait(3000) && w.Elapsed.TotalSeconds < 4 && s.R.All(x => x.Rounds == 0)); ck("core is on disk while tested", disk != null && disk.Running && disk.Now == 0 && disk.Phase.Contains("легке"));

                // crash: the record says "running", Windows says the previous session ended badly
                Func<CoreRun> broken = () => { var b = CoreTest.New(new[] { 0, 1, 2 }, 1, 1, 0); b.R[0].Rounds = 1; b.Running = true; b.Now = b.R[1].Core; b.Round = 1; b.Phase = "легке навантаження"; b.Since = DateTime.UtcNow.AddMinutes(-5).Ticks; CoreTest.Save(b); return b; };
                int hit = broken().Now; var up = DateTime.UtcNow.AddMinutes(-4); s = CoreTest.Recover(d => up, d => true); ck("crash is pinned to the core: " + (s == null ? "" : s.Note), s != null && s.Of(hit).State == "crash" && !s.Running && CoreTest.Advice(s, true)[0].Contains("на 10 ")); ck("told only once", CoreTest.Recover(d => up, d => true) == null);
                s = CoreTest.Load(); CoreTest.Run(new Run1 { Name = "logic" }, s); ck("continues after a crash without that core", s.Of(hit).State == "crash" && s.R.Where(x => x.Core != hit).All(x => x.Rounds == 1 && !x.Bad));
                broken(); s = CoreTest.Recover(d => up, d => false); ck("normal restart is not a crash", s != null && s.R.All(x => !x.Bad) && s.Note.Contains("перезавантажили")); broken(); s = CoreTest.Recover(d => null, d => true); ck("closed program is not a crash", s != null && s.R.All(x => !x.Bad) && s.Note.Contains("закрили"));
                File.WriteAllText(CoreTest.File1, "{broken"); ck("damaged record is ignored", CoreTest.Load() == null && CoreTest.Recover() == null);
            }
            finally { CoreTest.Fake = null; CoreTest.Events = Stress.Whea; CoreTest.Forget(); CoreTest.File1 = file; }
            var old = Stress.Whea(DateTime.UtcNow.AddDays(-14)); o.AppendLine("     whea in 14 days: " + string.Join("; ", old.Select(x => x.At.ToLocalTime().ToString("dd.MM HH:mm") + " " + x.Text + (x.Curve ? "" : " (not curve)")))); var bt = CoreTest.Boot(DateTime.UtcNow.AddDays(-14)); o.AppendLine("     first boot in 14 days " + bt + (bt == null ? "" : " dirty " + CoreTest.Dirty(bt.Value)));
        }
        // real load
        public static void Real(string[] a, Action<string, bool> ck, StringBuilder o)
        {
            var s = CoreTest.New(Enumerable.Range(0, CoreTest.Cores.Count), int.Parse(a[0]), 1, 0); var r = new Run1 { Name = CoreTest.Name, Seconds = s.Remaining() }; Stress.Do(r, x => CoreTest.Run(x, s)); ck("real run finished: " + CoreTest.Summary(s), r.Fail == null && s.R.All(x => x.Rounds == 1 || x.Bad));
            foreach (var c in s.R) o.AppendLine("     core " + c.Core + " " + c.Mhz + " MHz " + c.Sec.ToString("0") + " s " + c.State + " " + c.What); if (r.Fail != null) o.AppendLine("     " + r.Fail);
        }
    }
}
