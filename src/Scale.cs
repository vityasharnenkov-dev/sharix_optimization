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
        public static void SaveMode(int w, int h)
        {
            Safety.Before("роздільність CS2");
            var f = VideoFile(); var t = File.ReadAllText(f); int hz = MaxHz(w, h); if (hz == 0) throw new Exception("монітор не має режиму " + w + "x" + h + ". Додай його в панелі NVIDIA"); var n = WithMode(t, w, h, hz); if (!File.Exists(f + ".sharix.bak")) File.Copy(f, f + ".sharix.bak");
            File.WriteAllText(f, n, new UTF8Encoding(false)); Journal.Add("Ігри", "Режим екрана CS2", Value(t, "defaultres") + "x" + Value(t, "defaultresheight") + (Value(t, "fullscreen") == "1" ? "" : " у вікні") + " → " + w + "x" + h + ", " + hz + " Гц, на весь екран", 2, null); Engine.Log("CS2 mode " + w + "x" + h + " " + hz + " Hz fullscreen");
        }
    }
}