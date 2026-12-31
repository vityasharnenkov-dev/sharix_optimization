// Fast Alt+Tab: while CS2 runs the desktop has the game's resolution, so the monitor has no mode to switch. The old mode always comes back.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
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
    public class ScreenMode { public int W, H, Hz, X, Y, Bpp; public bool Like(ScreenMode m) { return m != null && W == m.W && H == m.H && Hz == m.Hz; } public override string ToString() { return W + "x" + H + ", " + Hz + " Гц"; } }
    // Others = where the other monitors stood, because Windows moves them when this one changes its size
    public class ScreenBack { public string Dev; public bool Saved; public ScreenMode Old, Ours; public Dictionary<string, int[]> Others = new Dictionary<string, int[]>(); }

    // the real display; self-tests put a pretend one in its place
    public class Display
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Dm { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Dev; public short Spec, Drv, Size, Extra; public int Fields, X, Y, Rot, Fix; public short Color, Duplex, YRes, Tt, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short Log; public int Bpp, W, H, Flags, Hz, R1, R2, R3, R4, R5, R6, R7, R8; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Dd { public int Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id, Key; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int i, ref Dm m);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string dev, int i, ref Dd d, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string dev, ref Dm m, IntPtr w, uint flags, IntPtr p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w, out int pid);
        const int Pos = 0x20, Size = 0x40000 | 0x80000 | 0x100000 | 0x400000;
        // the main monitor first, the way the game counts them
        public virtual List<string> Monitors() { var l = new List<string>(); for (int i = 0; ; i++) { var d = new Dd { Size = Marshal.SizeOf(typeof(Dd)) }; if (!EnumDisplayDevicesW(null, i, ref d, 0)) return l; if ((d.Flags & 1) == 0) continue; if ((d.Flags & 4) != 0) l.Insert(0, d.Name); else l.Add(d.Name); } }
        // saved = what Windows keeps for the next start, otherwise what is on the screen now
        public virtual ScreenMode Get(string dev, bool saved) { var m = new Dm { Size = (short)Marshal.SizeOf(typeof(Dm)) }; return EnumDisplaySettingsW(dev, saved ? -2 : -1, ref m) ? new ScreenMode { W = m.W, H = m.H, Hz = m.Hz, X = m.X, Y = m.Y, Bpp = m.Bpp } : null; }
        static Dm Make(ScreenMode m, int fields) { return new Dm { Size = (short)Marshal.SizeOf(typeof(Dm)), Fields = fields, W = m.W, H = m.H, Hz = m.Hz, Bpp = m.Bpp, X = m.X, Y = m.Y }; }
        public virtual bool Can(string dev, ScreenMode m) { var d = Make(m, Size); return ChangeDisplaySettingsExW(dev, ref d, IntPtr.Zero, 2, IntPtr.Zero) == 0; }
        // place: the position too; quiet: only written down for later, the picture is not touched
        public virtual int Set(string dev, ScreenMode m, bool saved, bool place, bool quiet) { var d = Make(m, Size | (place ? Pos : 0)); return ChangeDisplaySettingsExW(dev, ref d, IntPtr.Zero, saved ? quiet ? 0x10000001u : 1u : place ? 0u : 4u, IntPtr.Zero); }
        public virtual bool Running() { var p = Process.GetProcessesByName("cs2"); foreach (var x in p) x.Dispose(); return p.Length > 0; }
        // only asks Windows whose window is in front; the game itself is never opened
        public virtual bool InFront() { int id; GetWindowThreadProcessId(GetForegroundWindow(), out id); var p = Process.GetProcessesByName("cs2"); bool y = p.Any(x => x.Id == id); foreach (var x in p) x.Dispose(); return y; }
        public virtual string Video() { var f = Scale.VideoFile(); return f == null ? null : File.ReadAllText(f); }
    }

    public static class FastAlt
    {
        // true = the game's resolution is also written down as the desktop's own while the game runs: CS2 (SDL3) asks Windows for the written mode when it minimises,
        // so a temporary change would be lost at the first Alt+Tab. Not tried in the real game yet; false = temporary only
        public static bool Saved = true;
        public static Display D = new Display(); public static string Key = @"SOFTWARE\SharixOptimization", File1 = Path.Combine(Path.GetDirectoryName(Engine.LogFile), "screenmode.json"); static readonly object gate = new object();
        public static bool On { get { return Engine.Same(Engine.Read("HKLM", Key, "FastAltTab"), 1); } set { using (var k = Registry.LocalMachine.CreateSubKey(Key)) if (value) k.SetValue("FastAltTab", 1); else k.DeleteValue("FastAltTab", false); } }
        public static string Note = ""; public static bool Watching; static bool handled;          // handled = this launch of the game was already dealt with
        public static ScreenBack Back() { try { return File.Exists(File1) ? new JavaScriptSerializer().Deserialize<ScreenBack>(File.ReadAllText(File1)) : null; } catch (Exception e) { Engine.Log("screen mode file: " + e.Message); return null; } }
        static void Write(ScreenBack b) { using (var f = new FileStream(File1, FileMode.Create)) { var x = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(b)); f.Write(x, 0, x.Length); f.Flush(true); } }

        static int Num(string t, string k) { int v; return int.TryParse(Scale.Value(t, k), out v) ? v : 0; }
        // null = nothing to do, why says the reason
        public static ScreenMode Wanted(string t, ScreenMode desk, Func<ScreenMode, bool> can, out string why)
        {
            why = "файл налаштувань CS2 не знайдено"; if (t == null) return null; why = "CS2 не в режимі «На весь екран»"; if (Scale.Value(t, "fullscreen") != "1") return null; int w = Num(t, "defaultres"), h = Num(t, "defaultresheight"); why = "роздільність CS2 не прочиталась"; if (w < 640 || h < 480) return null;
            why = "роздільність гри така сама, як у Windows"; if (w == desk.W && h == desk.H) return null; int a = Num(t, "refreshrate_numerator"), b = Num(t, "refreshrate_denominator"); double hz = a > 0 && b > 0 ? (double)a / b : desk.Hz;
            foreach (var x in new[] { Math.Round(hz), Math.Floor(hz), Math.Ceiling(hz) }.Distinct()) { var m = new ScreenMode { W = w, H = h, Hz = (int)x, Bpp = desk.Bpp }; if (can(m)) { why = ""; return m; } } why = "монітор не має режиму " + w + "x" + h + ", " + Math.Round(hz) + " Гц"; return null;
        }
        public static bool Enter()
        {
            lock (gate)
            {
                if (Back() != null) return true; var t = D.Video(); var all = D.Monitors(); int n = t == null ? 0 : Num(t, "monitor_index"); if (all.Count == 0) return false; var dev = all[n >= 0 && n < all.Count ? n : 0]; var old = D.Get(dev, true); if (old == null) return false; string why; var m = Wanted(t, old, x => D.Can(dev, x), out why); if (m == null) { Note = "Роздільність Windows не змінено: " + why; Engine.Log("fast alt+tab: " + why); return false; }
                // the way back is on the disk before anything changes
                var b = new ScreenBack { Dev = dev, Saved = Saved, Old = old, Ours = m }; foreach (var o in all.Where(x => x != dev)) { var p = D.Get(o, true); if (p != null) b.Others[o] = new[] { p.X, p.Y }; } Write(b);
                int r = D.Set(dev, m, Saved, false, false); if (r != 0) { File.Delete(File1); Note = "Роздільність Windows не змінено: Windows відмовила (код " + r + ")"; Engine.Log("fast alt+tab: code " + r); return false; } var now = D.Get(dev, Saved); if (now != null) { b.Ours = now; Write(b); } Note = ""; Engine.Log("desktop " + old + " -> " + b.Ours); return true;
            }
        }
        // false = there was nothing to return
        public static bool Leave()
        {
            lock (gate)
            {
                var b = Back(); if (b == null) { if (File.Exists(File1)) File.Delete(File1); return false; } var now = D.Get(b.Dev, b.Saved);
                // someone has chosen another resolution since then: theirs stays. A monitor that is gone needs nothing
                if (now == null || !now.Like(b.Ours)) { File.Delete(File1); Engine.Log("desktop left at " + (now == null ? "no monitor" : now.ToString())); return now != null && now.Like(b.Old); }
                // the game is on the screen in this very mode: only the written one changes, Windows takes it when the game lets go
                bool quiet = D.Running() && D.InFront(); if (quiet && !b.Saved) { File.Delete(File1); return true; }
                int r = D.Set(b.Dev, b.Old, b.Saved, true, quiet); if (r != 0) { Note = "Роздільність не повернулась (код " + r + "). Натисни «Повернути роздільність» або вибери " + b.Old + " у параметрах екрана Windows"; throw new Exception("Windows не прийняла " + b.Old + " (код " + r + ")"); }
                foreach (var o in b.Others) { var p = D.Get(o.Key, b.Saved); if (p == null || p.X == o.Value[0] && p.Y == o.Value[1]) continue; p.X = o.Value[0]; p.Y = o.Value[1]; if (D.Set(o.Key, p, b.Saved, true, quiet) != 0) Engine.Log("monitor " + o.Key + " did not move back"); }
                File.Delete(File1); Note = ""; Engine.Log("desktop back to " + b.Old); return true;
            }
        }
        // what to do at this moment; busy = the app's own benchmark runs the game
        public static void Step(bool busy)
        {
            bool run = D.Running(); if (!run) { handled = false; if (Back() != null || File.Exists(File1)) Leave(); return; } if (handled) return; handled = true; if (On && !busy) Enter();
        }
        // a game that is already open keeps its screen as it is; after a crash of the app the old record is taken over
        public static void First() { handled = D.Running(); if (!handled) Step(false); else if (Back() == null && On) Note = "CS2 вже відкрита: запрацює з наступного запуску гри"; }
        public static void Turn(bool on) { if (on) { Safety.Before("швидкий Alt+Tab"); On = true; handled = D.Running(); } else { On = false; Note = ""; Leave(); } Journal.Add("Ігри", "Швидкий Alt+Tab: " + (on ? "увімкнено" : "вимкнено"), "", 0, null); }

        static readonly AutoResetEvent wake = new AutoResetEvent(false); static volatile bool stop;
        // Windows itself reports the start and the end of cs2.exe; the slow look at the process list is only a safety net
        public static void Watch(Func<bool> busy)
        {
            var th = new Thread(() =>
            {
                using (var one = new Mutex(false, @"Local\SharixFastAlt")) try
                {
                    while (true) { try { if (one.WaitOne(5000)) break; } catch (AbandonedMutexException) { break; } if (stop) return; } ManagementEventWatcher w = null; int soon = 0, idle = 5000;
                    try { w = new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_ProcessTrace WHERE ProcessName = 'cs2.exe'")); w.EventArrived += (s, e) => { e.NewEvent.Dispose(); wake.Set(); }; w.Start(); } catch (Exception e) { idle = 2000; Engine.Log("process events: " + e.Message); }
                    try { First(); } catch (Exception e) { Engine.Log("ERROR screen mode: " + e); } Watching = true; try { while (!stop) { if (wake.WaitOne(soon > 0 ? 500 : idle)) soon = 6; else if (soon > 0) soon--; if (stop) break; try { Step(busy()); } catch (Exception e) { Engine.Log("ERROR screen mode: " + e.Message); } } } finally { Watching = false; if (w != null) try { w.Stop(); w.Dispose(); } catch (Exception) { } one.ReleaseMutex(); }
                }
                catch (Exception e) { Engine.Log("ERROR fast alt+tab: " + e); }
            }) { IsBackground = true, Name = "fast alt+tab" }; th.Start();
        }
        // the app closes or the user signs out
        public static void Quit() { bool mine = Watching; stop = true; wake.Set(); if (mine) try { Leave(); } catch (Exception e) { Engine.Log("ERROR screen mode on exit: " + e.Message); } }
        public const string ByHand = "Параметри → Система → Дисплей → Роздільна здатність";
        public static string Ask(string game, string desk)
        {
            return "Увімкнути швидкий Alt+Tab?\n\nЗараз Windows працює в " + desk + ", а CS2 в " + game + ". Тому на кожному Alt+Tab монітор перемикає режим, і екран на 1-2 секунди чорний.\n\nПоки CS2 відкрита, програма поставить Windows таку саму роздільність, як у грі. Перемикати стане нічого, тож Alt+Tab має бути швидшим.\n\n• Браузер, Discord та інші вікна під час гри будуть більші й розтягнуті.\n• Іконки на робочому столі можуть зміститись.\n• Коли закриєш CS2, роздільність " + desk + " повернеться сама.\n• FPS у грі від цього не зміниться.\n• Програма має бути відкрита, можна згорнути. Якщо її закрити, це не працює.\n• Якщо під час гри зникне світло або програма аварійно закриється, Windows лишиться в " + game + ", доки не відкриєш програму: вона поверне " + desk + " сама. Разом із Windows вона не запускається.\n• Повернути можна й кнопкою «Повернути роздільність» у розділі «Ігри» або вручну: " + ByHand + ".";
        }
    }

    public partial class Shell
    {
        public void WatchAlt() { Application.Current.SessionEnding += (s, e) => FastAlt.Quit(); FastAlt.Watch(() => benchBusy); }
        void FastPart(StackPanel p, int w, int h)
        {
            var b = FastAlt.Back(); var d = b == null ? Scale.Desktop() : new[] { b.Old.W, b.Old.H }; bool on = FastAlt.On; string game = w + "x" + h, desk = d[0] + "x" + d[1]; var sw = new CheckBox { IsChecked = on }; System.Windows.Automation.AutomationProperties.SetName(sw, "Швидкий Alt+Tab"); sw.Click += async (s, e) =>
            {
                bool want = sw.IsChecked == true; if (want && Msg.Show(this, FastAlt.Ask(game, desk), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { sw.IsChecked = false; return; }
                await Work(want ? "Вмикаю…" : "Вимикаю…", () => FastAlt.Turn(want), want ? "Готово. Запрацює з наступного запуску CS2, якщо програма буде відкрита." : "Готово, роздільність Windows більше не змінюється."); var said = status.Text; await Go("Ігри"); Say(said);
            };
            string now = !on ? "" : b != null ? "\nЗараз: Windows у " + b.Ours + ", після гри повернеться " + b.Old : FastAlt.Note != "" ? "\n" + FastAlt.Note : FastAlt.Watching ? "\nЗараз: чекаю запуску CS2. Не закривай програму, можна згорнути" : "\nЗараз не працює: перезапусти програму";
            p.Children.Add(Row(sw, Two("Швидкий Alt+Tab", "Поки CS2 відкрита, Windows отримує роздільність гри, " + game + " замість " + desk + ". Монітору не треба перемикати режим, тому Alt+Tab має бути без чорного екрана. Інші вікна під час гри будуть більші й розтягнуті, іконки можуть зміститись. Після гри все повернеться. FPS не зміниться. Програма має бути відкрита.\nЯкщо під час гри зникне світло, Windows лишиться в " + game + ", доки не відкриєш програму. Вручну: " + FastAlt.ByHand + now), on || b != null ? Btn("Повернути роздільність", false, async () => { bool any = false; bool ok = await Work("Повертаю роздільність…", () => any = FastAlt.Leave(), ""); var said = status.Text; await Go("Ігри"); Say(!ok ? said : any ? "Роздільність Windows повернуто." : "Повертати нічого: програма зараз не міняла роздільність."); }) : null));
        }
    }

    // a pretend display: the real resolution is never changed here
    public static class FastAltTest
    {
        class Fake : Display
        {
            public Dictionary<string, ScreenMode> Now = new Dictionary<string, ScreenMode>(), Kept = new Dictionary<string, ScreenMode>(); public bool Game, Front, Bad, No; public string Cfg; public int Calls; public bool FileFirst = true;
            static ScreenMode C(ScreenMode m) { return new ScreenMode { W = m.W, H = m.H, Hz = m.Hz, X = m.X, Y = m.Y, Bpp = m.Bpp }; }
            public Fake() { foreach (var k in new[] { Now, Kept }) { k["A"] = new ScreenMode { W = 1920, H = 1080, Hz = 240, Bpp = 32 }; k["B"] = new ScreenMode { W = 1920, H = 1080, Hz = 60, X = 1920, Bpp = 32 }; } Cfg = "\"setting.defaultres\" \"1280\"\n\"setting.defaultresheight\" \"960\"\n\"setting.refreshrate_numerator\" \"240001\"\n\"setting.refreshrate_denominator\" \"1000\"\n\"setting.fullscreen\" \"1\"\n\"setting.monitor_index\" \"0\""; }
            public override List<string> Monitors() { return new List<string> { "A", "B" }; } public override ScreenMode Get(string d, bool s) { return C((s ? Kept : Now)[d]); } public override bool Can(string d, ScreenMode m) { return !Bad && m.Hz == 240; } public override bool Running() { return Game; } public override bool InFront() { return Front; } public override string Video() { return Cfg; }
            public override int Set(string d, ScreenMode m, bool saved, bool place, bool quiet)
            {
                Calls++; FileFirst &= File.Exists(FastAlt.File1); if (No) return -1; var n = C(m); if (!place) { n.X = Now[d].X; n.Y = Now[d].Y; if (d == "A") { Now["B"].X = m.W; if (saved) Kept["B"].X = m.W; } } if (saved) Kept[d] = C(n); if (!quiet) Now[d] = n; return 0;
            }
            // what the game does when it minimises or closes: the mode Windows has written down
            public void Reset() { Now["A"] = C(Kept["A"]); }
            public string S { get { return Now["A"].W + "/" + Kept["A"].W + "/" + Now["B"].X; } }
        }
        public static void Run(Action<string, bool> ck)
        {
            var d0 = FastAlt.D; string k0 = FastAlt.Key, f0 = FastAlt.File1; bool s0 = FastAlt.Saved; FastAlt.Key = @"SOFTWARE\SharixOptimization\FastAltSelfTest"; FastAlt.File1 = Path.Combine(Path.GetTempPath(), "sharix-screen-test.json"); File.Delete(FastAlt.File1);
            try
            {
                foreach (var saved in new[] { false, true })
                {
                    string n = saved ? "fast Alt+Tab, saved mode: " : "fast Alt+Tab, temporary: "; FastAlt.Saved = saved; FastAlt.On = false; var f = new Fake(); FastAlt.D = f; FastAlt.First(); f.Game = true; FastAlt.Step(false); ck(n + "off means off", f.Calls == 0 && FastAlt.Back() == null); f.Game = false; FastAlt.Step(false);
                    FastAlt.On = true; f.Game = true; FastAlt.Step(false); ck(n + "the desktop follows the game", f.Now["A"].W == 1280 && f.Now["A"].Hz == 240 && f.Kept["A"].W == (saved ? 1280 : 1920) && FastAlt.Back().Old.W == 1920 && f.FileFirst); int c = f.Calls; FastAlt.Step(false); FastAlt.Step(false); ck(n + "changed once per launch", f.Calls == c);
                    f.Game = false; FastAlt.Step(false); ck(n + "back after the game, other monitor in place", f.S == "1920/1920/1920" && FastAlt.Back() == null);
                    f.Game = true; FastAlt.Step(false); f.Game = false; FastAlt.First(); ck(n + "back at the next start after a crash", f.S == "1920/1920/1920" && FastAlt.Back() == null);
                    f.Game = true; FastAlt.Step(false); FastAlt.First(); ck(n + "app restarted during the game: still in charge", FastAlt.Back() != null); f.Now["A"].W = f.Kept["A"].W = 1600; f.Game = false; FastAlt.Step(false); ck(n + "the user's own resolution stays", f.Now["A"].W == 1600 && f.Kept["A"].W == 1600 && FastAlt.Back() == null);
                    f = new Fake { Bad = true, Game = true }; FastAlt.D = f; f.Game = false; FastAlt.Step(false); f.Game = true; FastAlt.Step(false); ck(n + "unsupported mode skipped with a reason", f.Calls == 0 && FastAlt.Note.Contains("1280x960, 240 Гц") && FastAlt.Back() == null); f.Bad = false; f.No = true; f.Game = false; FastAlt.Step(false); f.Game = true; FastAlt.Step(false); ck(n + "refused change leaves nothing behind", FastAlt.Back() == null && FastAlt.Note.Contains("відмовила"));
                    f = new Fake(); FastAlt.D = f; FastAlt.Step(false); f.Game = true; FastAlt.Step(true); ck(n + "not during the app's benchmark", f.Calls == 0); f.Game = false; FastAlt.Step(false); f.Game = true; FastAlt.Step(false); FastAlt.Turn(false); ck(n + "switching off brings it back", f.S == "1920/1920/1920" && !FastAlt.On); FastAlt.On = true;
                    f.Game = false; FastAlt.Step(false); f.Game = true; FastAlt.Step(false); f.Front = true; FastAlt.Leave(); ck(n + "the picture of a running game is not touched", f.Now["A"].W == 1280 && f.Kept["A"].W == 1920 && FastAlt.Back() == null);
                    f = new Fake(); FastAlt.D = f; FastAlt.Step(false); f.Game = true; FastAlt.Step(false); f.No = true; bool bad = false; f.Game = false; try { FastAlt.Step(false); } catch (Exception) { bad = true; } ck(n + "failed return is kept for another try", bad && FastAlt.Back() != null); f.No = false; FastAlt.Leave(); ck(n + "second try works", f.Now["A"].W == 1920);
                    f.Game = true; FastAlt.First(); ck(n + "a game opened earlier is left alone", f.Calls > 0 && FastAlt.Back() == null && FastAlt.Note.Contains("вже відкрита")); f.Game = false; FastAlt.Step(false); f.Game = true; FastAlt.Step(false); f.Reset(); ck(n + (saved ? "minimising keeps the game's resolution" : "minimising goes back to the old one (known limit)"), f.Now["A"].W == (saved ? 1280 : 1920)); f.Game = false; FastAlt.Step(false); ck(n + "clean end", f.Now["A"].W == 1920 && f.Kept["A"].W == 1920 && FastAlt.Back() == null);
                }
                string why; var desk = new ScreenMode { W = 1280, H = 960, Hz = 240 }; var x = new Fake(); ck("same resolution or a window: nothing to do", FastAlt.Wanted(x.Cfg, desk, m => true, out why) == null && why.Contains("така сама") && FastAlt.Wanted(x.Cfg.Replace("fullscreen\" \"1", "fullscreen\" \"0"), new ScreenMode { W = 1920, H = 1080 }, m => true, out why) == null && why.Contains("весь екран"));
                var real = new Display(); var all = real.Monitors(); ck("the saved mode is used", s0); ck("real monitor read", all.Count > 0 && real.Get(all[0], true).W >= 640 && real.Get(all[0], true).Hz > 20); ck("explanation is complete", new[] { "чорний", "розтягнуті", "Іконки", "повернеться", "FPS", "відкрита", "зникне світло", FastAlt.ByHand }.All(FastAlt.Ask("1280x960", "1920x1080").Contains));
            }
            finally { FastAlt.D = d0; File.Delete(FastAlt.File1); Registry.LocalMachine.DeleteSubKeyTree(FastAlt.Key, false); FastAlt.Key = k0; FastAlt.File1 = f0; FastAlt.Saved = s0; FastAlt.Note = ""; }
        }
    }
}
