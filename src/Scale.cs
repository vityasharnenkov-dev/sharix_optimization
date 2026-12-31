// Full-screen scaling, the same setting as "Adjust desktop size and position" in NVIDIA Control Panel, and the CS2 resolution.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Sharix
{
    public static class Scale
    {
        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface")] static extern IntPtr Query(uint id);
        delegate int F0(); delegate int FGet(ref int n, IntPtr p); delegate int FSet(int n, IntPtr p, int flags);
        static T Fn<T>(uint id) where T : class
        {
            var p = Query(id); if (p == IntPtr.Zero) throw new Exception("драйвер NVIDIA не має потрібної функції");
            return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }
        static void Ok(int r, string s) { if (r != 0) throw new Exception("NVIDIA: " + s + " (код " + r + ")"); }
        const int PathSize = 48, TargetSize = 24, DetailSize = 128, ModeSize = 32;
        public const int FullGpu = 2, AspectGpu = 5, CenterGpu = 3;
        public class Screen { public int Scaling, Width, Height; public uint Id; public double Hz; }

        // reads the whole active layout, lets the caller change it, optionally writes it back
        static List<Screen> Visit(int? want, int flags)
        {
            Ok(Fn<F0>(0x0150E828)(), "запуск"); var get = Fn<FGet>(0x11ABCCF8); int n = 0; Ok(get(ref n, IntPtr.Zero), "екрани"); var mem = new List<IntPtr>();
            Func<int, IntPtr> alloc = size => { var p = Marshal.AllocHGlobal(size); Marshal.Copy(new byte[size], 0, p, size); mem.Add(p); return p; };
            try
            {
                var paths = alloc(PathSize * n); for (int i = 0; i < n; i++) Marshal.WriteInt32(paths, i * PathSize, PathSize | 0x20000);
                Ok(get(ref n, paths), "екрани");
                for (int i = 0; i < n; i++)
                {
                    int o = i * PathSize, c = Marshal.ReadInt32(paths, o + 8); var t = alloc(Math.Max(1, c) * TargetSize);
                    for (int k = 0; k < c; k++) { var d = alloc(DetailSize); Marshal.WriteInt32(d, DetailSize | 0x10000); Marshal.WriteIntPtr(t, k * TargetSize + 8, d); }
                    Marshal.WriteIntPtr(paths, o + 16, t); Marshal.WriteIntPtr(paths, o + 24, alloc(ModeSize));
                }
                Ok(get(ref n, paths), "параметри екрана"); var l = new List<Screen>();
                for (int i = 0; i < n; i++)
                {
                    int o = i * PathSize; if ((Marshal.ReadInt32(paths, o + 32) & 1) != 0) continue;         // a screen on another video card
                    var t = Marshal.ReadIntPtr(paths, o + 16); var m = Marshal.ReadIntPtr(paths, o + 24);
                    for (int k = 0; k < Marshal.ReadInt32(paths, o + 8); k++)
                    {
                        var d = Marshal.ReadIntPtr(t, k * TargetSize + 8); l.Add(new Screen { Id = unchecked((uint)Marshal.ReadInt32(t, k * TargetSize)), Scaling = Marshal.ReadInt32(d, 8), Hz = Marshal.ReadInt32(d, 12) / 1000.0, Width = Marshal.ReadInt32(m), Height = Marshal.ReadInt32(m, 4) });
                        if (want != null) Marshal.WriteInt32(d, 8, want.Value);
                    }
                }
                if (want != null) Ok(Fn<FSet>(0x5D8CF8DE)(n, paths, flags), "масштабування");
                return l;
            }
            finally { foreach (var p in mem) Marshal.FreeHGlobal(p); }
        }
        public static List<Screen> Read() { return Visit(null, 0); }
        public static void Set(int mode) { Safety.Before("масштабування екрана"); int old = Read().Select(s => s.Scaling).FirstOrDefault(); Visit(mode, 2); if (old != mode) Journal.Add("Ігри", "Масштабування екрана", Name(old) + " → " + Name(mode), 1, null); Engine.Log("scaling " + old + " -> " + mode); }
        public static string Name(int s)
        {
            switch (s)
            {
                case 1: return "на весь екран, розтягує монітор"; case 2: return "на весь екран, розтягує відеокарта"; case 3: case 7: return "без масштабування, картинка по центру";
                case 5: case 6: return "зі збереженням пропорцій, чорні смуги з боків"; case 8: return "цілочисельне"; default: return "за замовчуванням драйвера";
            }
        }

        // ---- CS2 video settings of the account used last
        public static string VideoFile()
        {
            var u = Path.Combine(Cs2.SteamDir() ?? "", "userdata"); if (!Directory.Exists(u)) return null;
            var f = Directory.GetDirectories(u).Where(d => File.Exists(Path.Combine(d, @"config\localconfig.vdf"))).OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d, @"config\localconfig.vdf"))).Select(d => Path.Combine(d, @"730\local\cfg\cs2_video.txt")).FirstOrDefault();
            return f != null && File.Exists(f) ? f : null;
        }
        public static string Value(string text, string key) { var m = Regex.Match(text, "\"setting\\." + key + "\"\\s+\"([^\"]*)\""); return m.Success ? m.Groups[1].Value : null; }
        public static string With(string text, string key, string v) { return Regex.Replace(text, "(\"setting\\." + key + "\"\\s+\")[^\"]*(\")", m => m.Groups[1].Value + v + m.Groups[2].Value); }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Mode { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Dev; public short Spec, Drv, Size, Extra; public int Fields, X, Y, Rot, Fix; public short Color, Duplex, YRes, Tt, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short Log; public int Bpp, W, H, Flags, Hz, R1, R2, R3, R4, R5, R6, R7, R8; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int i, ref Mode m);
        // highest refresh rate Windows offers for this resolution on the main screen, 0 = the resolution is missing
        public static int MaxHz(int w, int h)
        {
            var m = new Mode { Size = (short)Marshal.SizeOf(typeof(Mode)) }; int best = 0;
            for (int i = 0; EnumDisplaySettingsW(null, i, ref m); i++) if (m.W == w && m.H == h && m.Hz > best) best = m.Hz;
            return best;
        }
        // width, height and refresh rate right now
        public static int[] Now() { var m = new Mode { Size = (short)Marshal.SizeOf(typeof(Mode)) }; return EnumDisplaySettingsW(null, -1, ref m) ? new[] { m.W, m.H, m.Hz } : new[] { 0, 0, 0 }; }
        // every size the main screen accepts, largest first
        public static List<int[]> Modes()
        {
            var m = new Mode { Size = (short)Marshal.SizeOf(typeof(Mode)) }; var l = new List<int[]>(); for (int i = 0; EnumDisplaySettingsW(null, i, ref m); i++) if (!l.Any(x => x[0] == m.W && x[1] == m.H)) l.Add(new[] { m.W, m.H });
            return l.OrderByDescending(x => x[0]).ThenByDescending(x => x[1]).ToList();
        }
        public static string WithMode(string t, int w, int h, int hz)
        {
            if (Value(t, "defaultres") == null || Value(t, "defaultresheight") == null || Value(t, "fullscreen") == null) throw new Exception("файл налаштувань CS2 має незнайомий вигляд");
            t = With(With(With(With(t, "defaultres", w.ToString()), "defaultresheight", h.ToString()), "fullscreen", "1"), "coop_fullscreen", "0");
            if (hz > 0) t = With(With(t, "refreshrate_numerator", hz.ToString()), "refreshrate_denominator", "1");
            return With(t, "aspectratiomode", w * 3 == h * 4 ? "0" : w * 9 == h * 16 ? "1" : "2");
        }
        // ---- Alt+Tab: with a resolution other than the desktop's the game must minimise, otherwise its picture stays unscaled in the corner
        const string Tab = "fullscreen_min_on_focus_loss"; public static string Key = @"SOFTWARE\SharixOptimization";
        // the desktop's own size, even while a game has switched the screen
        public static int[] Desktop() { var back = FastAlt.Back(); if (back != null) return new[] { back.Old.W, back.Old.H }; var m = new Mode { Size = (short)Marshal.SizeOf(typeof(Mode)) }; return EnumDisplaySettingsW(null, -2, ref m) ? new[] { m.W, m.H } : new[] { 0, 0 }; }
        public static bool NeedTab(string t, int[] desk) { int w, h; return desk[0] > 0 && Value(t, "fullscreen") == "1" && int.TryParse(Value(t, "defaultres"), out w) && int.TryParse(Value(t, "defaultresheight"), out h) && (w != desk[0] || h != desk[1]); }
        public static bool TabOn(string t) { return Value(t, Tab) == "1"; }
        public static string WithTab(string t, bool on)
        {
            string v = on ? "1" : "0"; if (Value(t, Tab) != null) return With(t, Tab, v); if (!on) return t;
            return new Regex("^([ \\t]*)\"setting\\.fullscreen\"([ \\t]+)\"[^\"]*\"[ \\t]*(\\r?\\n)", RegexOptions.Multiline).Replace(t, m => m.Value + m.Groups[1].Value + "\"setting." + Tab + "\"" + m.Groups[2].Value + "\"" + v + "\"" + m.Groups[3].Value, 1);
        }
        // the user switched it off on purpose: later changes of resolution or preset respect that
        public static bool Stay { get { return Engine.Same(Engine.Read("HKLM", Key, "Cs2StayOnTab"), 1); } set { using (var k = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(Key)) if (value) k.SetValue("Cs2StayOnTab", 1); else k.DeleteValue("Cs2StayOnTab", false); } }
        public static string AutoTab(string t, int[] desk) { return !Stay && NeedTab(t, desk) ? WithTab(t, true) : t; }
        // the game writes the file again when it closes, so a change made now would be lost
        static void Closed() { var p = System.Diagnostics.Process.GetProcessesByName("cs2"); foreach (var x in p) x.Dispose(); if (p.Length > 0) throw new Exception("спершу закрий CS2"); }
        public static void SaveTab(bool on)
        {
            Closed(); Safety.Before("згортання CS2 при Alt+Tab"); var f = VideoFile(); var t = File.ReadAllText(f); var n = WithTab(t, on); if (on && !TabOn(n)) throw new Exception("файл налаштувань CS2 має незнайомий вигляд"); if (n != t) { if (!File.Exists(f + ".sharix.bak")) File.Copy(f, f + ".sharix.bak"); File.WriteAllText(f, n, new UTF8Encoding(false)); }
            Stay = !on; Journal.Add("Ігри", "Згортати CS2 при Alt+Tab: " + (on ? "увімкнено" : "вимкнено"), "", 0, null); Engine.Log("CS2 minimise on focus loss: " + on);
        }
        public static void SaveMode(int w, int h)
        {
            Closed();
            Safety.Before("роздільність CS2");
            var f = VideoFile(); var t = File.ReadAllText(f); int hz = MaxHz(w, h); if (hz == 0) throw new Exception("монітор не має режиму " + w + "x" + h + ". Додай його в панелі NVIDIA"); var n = AutoTab(WithMode(t, w, h, hz), Desktop()); if (!File.Exists(f + ".sharix.bak")) File.Copy(f, f + ".sharix.bak");
            File.WriteAllText(f, n, new UTF8Encoding(false)); Journal.Add("Ігри", "Режим екрана CS2", Value(t, "defaultres") + "x" + Value(t, "defaultresheight") + (Value(t, "fullscreen") == "1" ? "" : " у вікні") + " → " + w + "x" + h + ", " + hz + " Гц, на весь екран", 2, null); Engine.Log("CS2 mode " + w + "x" + h + " " + hz + " Hz fullscreen");
        }
    }

    public static class ScaleTest
    {
        public static void Run(Action<string, bool> ck)
        {
            string key = Scale.Key; Scale.Key = @"SOFTWARE\SharixOptimization\ScaleSelfTest"; try
            {
                int[] full = { 1920, 1080 }; string a = "\"video.cfg\"\r\n{\r\n\t\"setting.defaultres\"\t\t\"1280\"\r\n\t\"setting.defaultresheight\"\t\t\"960\"\r\n\t\"setting.fullscreen\"\t\t\"1\"\r\n\t\"setting.fullscreen_min_on_focus_loss\"\t\t\"0\"\r\n\t\"setting.coop_fullscreen\"\t\t\"0\"\r\n\t\"setting.mat_vsync\"\t\t\"0\"\r\n}\r\n", want = a.Replace("focus_loss\"\t\t\"0\"", "focus_loss\"\t\t\"1\"");
                ck("Alt+Tab: minimise with a stretched picture, no other line touched", Scale.AutoTab(a, full) == want && Scale.TabOn(want) && !Scale.TabOn(a)); ck("Alt+Tab: off gives the old file back", Scale.WithTab(want, false) == a);
                ck("Alt+Tab: same size as the desktop is left alone", Scale.AutoTab(a, new[] { 1280, 960 }) == a && !Scale.NeedTab(a, new[] { 0, 0 })); var win = a.Replace("fullscreen\"\t\t\"1\"", "fullscreen\"\t\t\"0\""); ck("Alt+Tab: a window is left alone", win != a && Scale.AutoTab(win, full) == win);
                var line = "\t\"setting.fullscreen_min_on_focus_loss\"\t\t\"0\"\r\n"; ck("Alt+Tab: a missing line is added", Scale.AutoTab(a.Replace(line, ""), full) == want); Scale.Stay = true; ck("Alt+Tab: the user's own choice stays", Scale.Stay && Scale.AutoTab(a, full) == a); Scale.Stay = false; ck("Alt+Tab: on again", Scale.AutoTab(a, full) == want); ck("desktop size read", Scale.Desktop()[0] >= 640);
            }
            finally { Microsoft.Win32.Registry.LocalMachine.DeleteSubKeyTree(Scale.Key, false); Scale.Key = key; }
        }
    }
}
