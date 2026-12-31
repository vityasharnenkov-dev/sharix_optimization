// Game-specific parts: NVIDIA driver profile, CS2 config, background programs, scheduled tasks.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Sharix
{
    // ---------------------------------------------------------------- NVIDIA driver settings (NVAPI DRS)
    public static class Nv
    {
        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface")] static extern IntPtr Query(uint id);
        delegate int F0(); delegate int F1(out IntPtr s); delegate int F2(IntPtr s); delegate int F3(IntPtr s, out IntPtr p);
        delegate int FApp(IntPtr s, IntPtr name, out IntPtr p, IntPtr app); delegate int FGet(IntPtr s, IntPtr p, uint id, IntPtr v);
        delegate int FSet(IntPtr s, IntPtr p, IntPtr v); delegate int FDef(IntPtr s, IntPtr p, uint id);
        static T Fn<T>(uint id) where T : class
        {
            var p = Query(id); if (p == IntPtr.Zero) throw new Exception("драйвер NVIDIA не має потрібної функції");
            return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }
        static void Ok(int r, string what) { if (r != 0) throw new Exception("NVIDIA: " + what + " (код " + r + ")"); }

        // setting id, value; Base = the global profile, otherwise the CS2 profile
        class Want { public bool Base; public uint Id, Value; public Want(bool b, uint i, uint v) { Base = b; Id = i; Value = v; } }
        static readonly Want[] All = {
            new Want(false, 0x1057EB71, 1),            // power management: prefer maximum performance
            new Want(false, 0x00A879CF, 0x08416747),   // vertical sync: off
            new Want(false, 0x007BA09E, 1),            // pre-rendered frames: 1
            new Want(false, 0x00CE2691, 20),           // texture filtering: high performance
            new Want(true,  0x00AC8497, 0xFFFFFFFF),   // shader cache size: unlimited
            new Want(true,  0x50166C5E, 0),            // CUDA - Force P2 State: off; global, because CUDA programs are not the game
            new Want(false, 0x0064B541, 1),            // preferred refresh rate: highest available
            new Want(false, 0x0084CD70, 1),            // anisotropic filter optimization: on
            new Want(false, 0x00E73211, 1),            // anisotropic sample optimization: on
            new Want(false, 0x20C1221E, 1),            // threaded optimization: on (OpenGL only)
            new Want(false, 0x1075D972, 0),            // Ansel: off
            new Want(false, 0x1035DB89, 0) };          // Ansel allowed for this game: no
        public static List<string> Report()
        {
            var o = new List<string>(); bool own; Session((s, b, g) => { foreach (var w in All) { var v = Get(s, w.Base ? b : g, w.Id, out own); o.Add(w.Id.ToString("X8") + (w.Base ? " global" : " cs2   ") + " now " + (v == null ? "not set" : v.Value.ToString("X8")) + " wanted " + w.Value.ToString("X8") + (v == w.Value ? "" : "  MISSING")); } }, false); return o;
        }
        // an earlier version backed up fewer settings: its values stay, the new ones are added
        public static string Merge(string old, string now)
        {
            var a = (old ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList(); var ids = new HashSet<string>(a.Select(x => x.Split('=')[0])); a.AddRange((now ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Where(x => !ids.Contains(x.Split('=')[0]))); return string.Join(";", a);
        }

        const int SetSize = 12320, OId = 4100, OType = 4104, OLoc = 4108, OPre = 4112, OCur = 8220;

        static bool Session(Action<IntPtr, IntPtr, IntPtr> act, bool save)
        {
            Ok(Fn<F0>(0x0150E828)(), "запуск"); IntPtr s, b, g;
            Ok(Fn<F1>(0x0694D52E)(out s), "сесія");
            var name = Marshal.AllocHGlobal(4096); var app = Marshal.AllocHGlobal(12296);
            try
            {
                Ok(Fn<F2>(0x375DBD6B)(s), "читання профілів"); Ok(Fn<F3>(0xDA8466A0)(s, out b), "загальний профіль");
                Marshal.Copy(new byte[4096], 0, name, 4096); Marshal.Copy(new byte[12296], 0, app, 12296);
                var n = Encoding.Unicode.GetBytes("cs2.exe"); Marshal.Copy(n, 0, name, n.Length); Marshal.WriteInt32(app, 12296 | 0x10000);
                if (Fn<FApp>(0xEEE566B2)(s, name, out g, app) != 0) return false;      // this driver has no CS2 profile
                act(s, b, g);
                if (save) Ok(Fn<F2>(0xFCBC7E14)(s), "збереження");
                return true;
            }
            finally { Marshal.FreeHGlobal(name); Marshal.FreeHGlobal(app); Fn<F2>(0xDAD9CFF8)(s); }
        }

        // value, and whether it was set by the user in this very profile
        static uint? Get(IntPtr s, IntPtr p, uint id, out bool own)
        {
            var m = Marshal.AllocHGlobal(SetSize);
            try
            {
                Marshal.Copy(new byte[SetSize], 0, m, SetSize); Marshal.WriteInt32(m, SetSize | 0x10000); own = false;
                if (Fn<FGet>(0x73BF8338)(s, p, id, m) != 0) return null;
                own = Marshal.ReadInt32(m, OLoc) == 0 && Marshal.ReadInt32(m, OPre) == 0;
                return unchecked((uint)Marshal.ReadInt32(m, OCur));
            }
            finally { Marshal.FreeHGlobal(m); }
        }
        static void Set(IntPtr s, IntPtr p, uint id, uint v)
        {
            var m = Marshal.AllocHGlobal(SetSize);
            try
            {
                Marshal.Copy(new byte[SetSize], 0, m, SetSize); Marshal.WriteInt32(m, SetSize | 0x10000);
                Marshal.WriteInt32(m, OId, unchecked((int)id)); Marshal.WriteInt32(m, OType, 0); Marshal.WriteInt32(m, OCur, unchecked((int)v));
                Ok(Fn<FSet>(0x577DD202)(s, p, m), "запис параметра " + id.ToString("X8"));
            }
            finally { Marshal.FreeHGlobal(m); }
        }

        public static bool Available()
        {
            try { return File.Exists(Path.Combine(Environment.SystemDirectory, "nvapi64.dll")) && Session((s, b, g) => { }, false); }
            catch (Exception e) { Engine.Log("nvapi: " + e.Message); return false; }
        }
        public static bool IsOn()
        {
            bool all = true, own;
            return Session((s, b, g) => { foreach (var w in All) if (Get(s, w.Base ? b : g, w.Id, out own) != w.Value) all = false; }, false) && all;
        }
        // "id=value" for settings the user had changed, "id=" for driver defaults
        public static string Snapshot()
        {
            var o = new List<string>(); bool own;
            Session((s, b, g) => { foreach (var w in All) { var v = Get(s, w.Base ? b : g, w.Id, out own); o.Add(w.Id + "=" + (own && v != null ? v.ToString() : "")); } }, false);
            return string.Join(";", o);
        }
        public static string On()
        {
            var old = Snapshot(); bool own;
            if (!Session((s, b, g) => { foreach (var w in All) if (Get(s, w.Base ? b : g, w.Id, out own) != w.Value) Set(s, w.Base ? b : g, w.Id, w.Value); }, true)) throw new Exception("у драйвері немає профілю CS2");
            return old;
        }
        public static void Undo(string data)
        {
            var old = (data ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=')).ToDictionary(x => uint.Parse(x[0]), x => x[1]);
            Session((s, b, g) =>
            {
                foreach (var w in All)
                {
                    string v; if (old.Count > 0 && !old.ContainsKey(w.Id)) continue;      // this backup never covered it: not ours to reset
                    if (old.TryGetValue(w.Id, out v) && v != "") Set(s, w.Base ? b : g, w.Id, uint.Parse(v));
                    else Fn<FDef>(0x53F0381E)(s, w.Base ? b : g, w.Id);      // back to the driver default; "nothing to reset" is fine
                }
            }, true);
        }
    }

    // ---------------------------------------------------------------- Windows tasks that suddenly load the CPU
    public static class BgTasks
    {
        static readonly string[] Names = {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip" };
        static List<string> Active() { return Names.Where(n => TimerTask.Enabled(TimerTask.Xml(n))).ToList(); }
        public static bool IsOn() { return Active().Count == 0; }
        public static string On()
        {
            var a = Active();
            foreach (var n in a) Engine.Run("schtasks.exe", "/change /tn \"" + n + "\" /disable", true);
            return string.Join("|", a);
        }
        public static void Undo(string data)
        {
            foreach (var n in data == null ? Names.Where(x => TimerTask.Xml(x) != "") : data.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                Engine.Run("schtasks.exe", "/change /tn \"" + n + "\" /enable", false);
        }
    }

    // ---------------------------------------------------------------- CS2 files
    public static class Cs2
    {
        public static string SteamDir()
        {
            var s = Engine.Read("HKCU", @"Software\Valve\Steam", "SteamPath") as string;
            return s == null ? null : s.Replace('/', '\\');
        }
        public static string Exe()
        {
            var steam = SteamDir(); if (steam == null) return null;
            var libs = new List<string> { steam };
            var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"(.+?)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            return libs.Select(l => Path.Combine(l, @"steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe")).FirstOrDefault(File.Exists);
        }
        public static string Autoexec()
        {
            var e = Exe(); return e == null ? null : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(e), @"..\..\csgo\cfg\autoexec.cfg"));
        }
        static readonly Regex Cap = new Regex(@"^(\s*fps_max\s+""?)(\d+)(""?)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        public static int GetCap(string text) { var m = Cap.Match(text); return m.Success ? int.Parse(m.Groups[2].Value) : -1; }
        public static string WithCap(string text, int cap)
        {
            if (Cap.IsMatch(text)) return Cap.Replace(text, m => m.Groups[1].Value + cap + m.Groups[3].Value);
            return text.TrimEnd() + (text.Trim() == "" ? "" : "\r\n") + "fps_max \"" + cap + "\"\r\n";
        }
        public static void SaveCap(int cap) { Save(t => WithCap(t, cap), "fps_max " + cap); }
        static void Save(Func<string, string> edit, string note)
        {
            Safety.Before("CS2 " + note);
            var f = Autoexec(); var old = File.Exists(f) ? File.ReadAllText(f) : "";
            if (old != "" && !File.Exists(f + ".sharix.bak")) File.Copy(f, f + ".sharix.bak");
            File.WriteAllText(f, edit(old), new UTF8Encoding(false));
            Journal.Add("Ігри", "Ліміт FPS у CS2", note, 2, null); Engine.Log("CS2 " + note);
        }
        public static string LaunchOptions()
        {
            // the most recently used Steam account on this PC
            var u = Path.Combine(SteamDir() ?? "", "userdata"); if (!Directory.Exists(u)) return null;
            var f = Directory.GetDirectories(u).Select(d => Path.Combine(d, @"config\localconfig.vdf")).Where(File.Exists).OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
            if (f == null) return null;
            var t = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(t, "\"LaunchOptions\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\""))
            {
                var ids = Regex.Matches(t.Substring(0, m.Index), "\"(\\d+)\"\\s*\\{");
                if (ids.Count > 0 && ids[ids.Count - 1].Groups[1].Value == "730") return m.Groups[1].Value;
            }
            return "";
        }
    }

    // ---------------------------------------------------------------- programs running next to the game
    public class BgApp
    {
        public string Name, Title; public long Bytes; public double Cpu; public bool Check; public List<int> Ids = new List<int>();
        static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "explorer", "steam", "steamwebhelper", "steamservice", "cs2", "vgtray", "vgc", "faceitservice", "SharixTimer", "Sharix Optimization", "RtkAudUService64", "MsMpEng" };

        public static List<BgApp> Scan()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\"; int me = Process.GetCurrentProcess().SessionId;
            var first = new Dictionary<int, double>(); var l = new Dictionary<string, BgApp>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses()) using (p) try { if (p.SessionId == me) first[p.Id] = p.TotalProcessorTime.TotalMilliseconds; } catch (Exception) { }
            System.Threading.Thread.Sleep(1000);
            foreach (var p in Process.GetProcesses()) using (p)
                    try
                    {
                        double t0; if (!first.TryGetValue(p.Id, out t0) || Skip.Contains(p.ProcessName)) continue;
                        if (p.MainModule.FileName.StartsWith(win, StringComparison.OrdinalIgnoreCase)) continue;
                        BgApp a; if (!l.TryGetValue(p.ProcessName, out a)) { var d = p.MainModule.FileVersionInfo.FileDescription; l[p.ProcessName] = a = new BgApp { Name = p.ProcessName, Title = string.IsNullOrWhiteSpace(d) ? p.ProcessName : d.Trim() }; }
                        a.Ids.Add(p.Id); a.Bytes += p.WorkingSet64; a.Cpu += (p.TotalProcessorTime.TotalMilliseconds - t0) / 10.0 / Environment.ProcessorCount;
                    }
                    catch (Exception) { }                       // protected or already closed
            return l.Values.Where(a => a.Bytes > 60L << 20 || a.Cpu >= 0.5).OrderByDescending(a => a.Bytes).ToList();
        }

        // asks windows to close; ends only programs that have no window to ask. Returns true when it is gone.
        public bool Close()
        {
            var ps = new List<Process>();
            foreach (var id in Ids) try { var p = Process.GetProcessById(id); if (p.ProcessName == Name) ps.Add(p); } catch (ArgumentException) { }
            var asked = ps.Where(p => p.MainWindowHandle != IntPtr.Zero).ToList();
            foreach (var p in asked) p.CloseMainWindow();
            foreach (var p in asked) if (!p.WaitForExit(6000)) return false;       // unsaved work or went to the tray
            foreach (var p in ps) try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch (Exception) { }
            Engine.Log("closed " + Name);
            return true;
        }
    }
}
