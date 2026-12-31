// Stability tests that check every result: memory, processor (all cores or one by one), video chip and video memory. Also starts TestMem5.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    // state of one running test, read by the page every second
    public class Run1
    {
        public string Name, Stage = "", Note = ""; public volatile bool Stop; public int Seconds, Passes; public long Errors; public DateTime From = DateTime.Now; public readonly List<string> Bad = new List<string>(); public Exception Fail;
        public double Left { get { return Math.Max(0, Seconds - (DateTime.Now - From).TotalSeconds); } }
        public bool Go { get { return !Stop && Left > 0; } }
        public void Error(string s) { long n = Interlocked.Increment(ref Errors); if (n <= 200) { lock (Bad) if (!Bad.Contains(s) && Bad.Count < 30) Bad.Add(s); if (n <= 20) Engine.Log("STRESS ERROR " + Name + ": " + s); } if (n >= 5000) Stop = true; }
    }

    public static unsafe class Stress
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAlloc(IntPtr a, UIntPtr n, int t, int p);
        [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr a, UIntPtr n, int t);
        [DllImport("kernel32.dll")] static extern bool VirtualLock(IntPtr a, UIntPtr n);
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] static extern IntPtr SetThreadAffinityMask(IntPtr t, IntPtr m);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemStat m);
        [DllImport("kernel32.dll")] static extern int SetThreadExecutionState(uint f);
        [StructLayout(LayoutKind.Sequential)] struct MemStat { public int Len, Load; public ulong Total, Free, P1, P2, V1, V2, V3; }
        static void Pin(int cpu) { SetThreadAffinityMask(GetCurrentThread(), new IntPtr(1L << cpu)); }
        public static long FreeRam() { var m = new MemStat { Len = Marshal.SizeOf(typeof(MemStat)) }; GlobalMemoryStatusEx(ref m); return (long)m.Free; }

        // ---------------------------------------------------------------- crash marker: tells after a reboot what was running
        static string MarkFile { get { return Path.Combine(Path.GetDirectoryName(Engine.LogFile), "stress-running.txt"); } }
        static void Mark(string s) { try { Directory.CreateDirectory(Path.GetDirectoryName(MarkFile)); using (var f = new FileStream(MarkFile, FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough)) { var b = Encoding.UTF8.GetBytes(s + "|" + DateTime.Now.ToString("dd.MM HH:mm")); f.Write(b, 0, b.Length); } } catch (IOException) { } }
        static void Unmark() { try { File.Delete(MarkFile); } catch (IOException) { } }
        public static string Interrupted() { try { if (!File.Exists(MarkFile)) return null; var s = File.ReadAllText(MarkFile).Split('|'); return s.Length < 2 ? null : s[0] + ", " + s[1]; } catch (Exception) { return null; } }
        public static void ForgetInterrupted() { Unmark(); }

        // runs a test with everything it needs around it: no sleep, crash marker, hardware error watch
        public static void Do(Run1 r, Action<Run1> body)
        {
            Mark(r.Name); SetThreadExecutionState(0x80000003); bool quit = false; var from = DateTime.UtcNow;
            var watch = new Thread(() => { var seen = new HashSet<long>(); while (!quit) { try { foreach (var e in Whea(from)) if (seen.Add(e.Key)) r.Error(e.Value); } catch (Exception) { } for (int i = 0; i < 30 && !quit; i++) Thread.Sleep(100); } }) { IsBackground = true }; watch.Start();
            try { body(r); } catch (Exception e) { r.Fail = e; Engine.Log("STRESS " + r.Name + ": " + e); } finally { quit = true; watch.Join(3000); try { foreach (var e in Whea(from)) lock (r.Bad) if (!r.Bad.Contains(e.Value)) { r.Errors++; r.Bad.Add(e.Value); } } catch (Exception) { } SetThreadExecutionState(0x80000000); Unmark(); }
        }
        // Windows records corrected and fatal hardware errors with the core that made them
        static List<KeyValuePair<long, string>> Whea(DateTime utc)
        {
            var l = new List<KeyValuePair<long, string>>(); var q = new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2 or Level=3) and TimeCreated[@SystemTime>='" + utc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) + "']]]");
            using (var r = new EventLogReader(q)) for (var e = r.ReadEvent(); e != null; e = r.ReadEvent()) using (e) { var m = Regex.Match(e.ToXml(), @"Name='ApicId'>(\d+)<"); l.Add(new KeyValuePair<long, string>(e.RecordId ?? 0, "Апаратна помилка WHEA " + e.Id + (m.Success ? ", ядро " + int.Parse(m.Groups[1].Value) / Hw.PerCore : ""))); }
            return l;
        }

        // ---------------------------------------------------------------- memory
        static ulong Mix(ulong i, ulong seed) { ulong v = (i + seed) * 0x9E3779B97F4A7C15UL; return v ^ (v >> 29); }
        static ulong Pat(int kind, ulong i, ulong seed) { switch (kind) { case 0: return Mix(i, seed); case 1: return ~Mix(i, seed); case 2: return (i & 1) == 0 ? 0x5555555555555555UL : 0xAAAAAAAAAAAAAAAAUL; case 3: return 1UL << (int)((i + seed) & 63); case 4: return ~(1UL << (int)((i + seed) & 63)); default: return i * 8 + seed; } }
        static void Fill(ulong* p, long n, int kind, ulong seed) { if (kind == 0) for (long i = 0; i < n; i++) p[i] = Mix((ulong)i, seed); else for (long i = 0; i < n; i++) p[i] = Pat(kind, (ulong)i, seed); }
        static void Check(Run1 r, ulong* p, long n, int kind, ulong seed, string what)
        {
            for (long i = 0; i < n; i++)
            {
                ulong w = kind == 0 ? Mix((ulong)i, seed) : Pat(kind, (ulong)i, seed), g = p[i]; if (g == w) continue;
                ulong again = p[i]; int bits = 0; for (ulong x = g ^ w; x != 0; x &= x - 1) bits++;
                r.Error(what + ": " + bits + " біт " + (again == w ? "(помилка читання)" : "(пошкоджені дані)")); p[i] = w; if (r.Stop) return;
            }
        }
        public static long RamPlan(int percent) { long keep = 1300L << 20; return Math.Max(256L << 20, (FreeRam() - keep) * percent / 100); }
        public static void Ram(Run1 r, long bytes)
        {
            int threads = Environment.ProcessorCount; const long block = 64L << 20; int blocks = (int)Math.Max(threads, bytes / block); var mem = new List<IntPtr>(); int locked = 0; var me = Process.GetCurrentProcess();
            IntPtr oldMin = me.MinWorkingSet, oldMax = me.MaxWorkingSet; SetProcessWorkingSetSize(me.Handle, new IntPtr(blocks * block + (512L << 20)), new IntPtr(blocks * block + (1024L << 20)));
            try
            {
                r.Stage = "Займаю пам'ять"; for (int i = 0; i < blocks && !r.Stop; i++) { var p = VirtualAlloc(IntPtr.Zero, (UIntPtr)(ulong)block, 0x3000, 4); if (p == IntPtr.Zero) break; mem.Add(p); if (VirtualLock(p, (UIntPtr)(ulong)block)) locked++; }
                if (mem.Count == 0) throw new Exception("не вдалося зайняти пам'ять"); r.Note = "Перевіряється " + (mem.Count * block / 1073741824.0).ToString("0.0") + " ГБ" + (locked == mem.Count ? "" : ", частина може піти у файл підкачки"); long n = block / 8, half = n / 2; int pass = 0;
                while (r.Go)
                {
                    int kind = pass % 7, next = 0; ulong seed = (ulong)(pass + 1) * 0xD1B54A32D192ED03UL; string what = new[] { "випадкові дані", "інверсія", "шахівниця", "бігуча одиниця", "бігучий нуль", "адреси", "копіювання" }[kind]; r.Stage = "Прохід " + (pass + 1) + ": " + what;
                    foreach (bool write in new[] { true, false })
                    {
                        if (!write) Thread.Sleep(400);                                             // the data rests, so weak refresh shows up
                        next = 0; var ts = Enumerable.Range(0, threads).Select(t => new Thread(() =>
                        {
                            Pin(t); int b; while (r.Go && (b = Interlocked.Increment(ref next) - 1) < mem.Count)
                            {
                                var p = (ulong*)mem[b]; ulong s = seed + (ulong)b * 0x10001;
                                if (kind < 6) { if (write) Fill(p, n, kind, s); else Check(r, p, n, kind, s, what); }
                                else if (write) { Fill(p, half, 0, s); Buffer.MemoryCopy(p, p + half, half * 8, half * 8); }
                                else { Check(r, p + half, half, 0, s, what); Buffer.MemoryCopy(p + half, p, half * 8, half * 8); Check(r, p, half, 0, s, what); }
                            }
                        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }).ToList(); ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join());
                    }
                    if (r.Go) r.Passes = pass + 1; pass++;
                }
            }
            finally { foreach (var p in mem) VirtualFree(p, UIntPtr.Zero, 0x8000); SetProcessWorkingSetSize(me.Handle, oldMin, oldMax); }
        }

        // ---------------------------------------------------------------- processor
        // a fixed chain of multiplications, square roots and integer work over a cache-sized table; the answer depends only on the seed
        public static ulong Work(double[] a, int seed, int rounds)
        {
            int n = a.Length; for (int i = 0; i < n; i++) a[i] = 1.0 + ((i * 7919 + seed * 104729) & 0xFFFF) / 65536.0; ulong h = (ulong)seed + 1;
            for (int k = 0; k < rounds; k++)
            {
                double x = 1.1 + k * 1e-3, y = 0.7, z = 1.3, w = 0.9;
                for (int i = 0; i + 4 <= n; i += 4)
                {
                    x = x * 0.999 + a[i] * y; y = y * 0.998 + a[i + 1] * 1e-3; z = Math.Sqrt(z * a[i + 2] + 1.0); w = (w + a[i + 3]) / (1.0 + z); a[i] = 1.0 + w * 0.25; a[i + 2] = 1.0 + (x - Math.Floor(x)) * 0.5;
                    h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(x)) * 0x100000001B3UL; h ^= h >> 31; if (x > 1e6) x *= 1e-6; if (y > 1.9) y *= 0.3;
                }
            }
            return h;
        }
        const int Table = 16384, Seeds = 8;
        // the right answers are taken only when three different cores agree on them
        static ulong[] Answers(int rounds)
        {
            var got = new ulong[3][]; var ts = new List<Thread>(); for (int c = 0; c < 3; c++) { int k = c; var t = new Thread(() => { Pin(k * (Hw.Cores - 1) / 2 * Hw.PerCore); var a = new double[Table]; got[k] = Enumerable.Range(0, Seeds).Select(s => Work(a, s, rounds)).ToArray(); }); ts.Add(t); t.Start(); t.Join(); }
            var ok = new ulong[Seeds]; for (int s = 0; s < Seeds; s++) { if (got[0][s] == got[1][s] || got[0][s] == got[2][s]) ok[s] = got[0][s]; else if (got[1][s] == got[2][s]) ok[s] = got[1][s]; else throw new Exception("ядра рахують по-різному навіть без навантаження: процесор нестабільний"); } return ok;
        }
        static void Load(Run1 r, int cpu, ulong[] ans, int rounds, bool pulse, Func<bool> go)
        {
            Pin(cpu); var a = new double[Table]; int i = cpu; var w = Stopwatch.StartNew();
            while (go()) { int s = i++ % Seeds; if (Work(a, s, rounds) != ans[s]) r.Error("Ядро " + cpu / Hw.PerCore + ": неправильний результат обчислень"); if (pulse && w.ElapsedMilliseconds > 700) { Thread.Sleep(60); w.Restart(); } }   // short rests make the core jump between boost states
        }
        public static void Cpu(Run1 r, bool single)
        {
            const int rounds = 60; r.Stage = "Готую еталон"; var ans = Answers(rounds); int per = Math.Max(5, Math.Min(120, r.Seconds / Hw.Cores));
            if (!single)
            {
                r.Stage = "Усі ядра під навантаженням"; Mark(r.Name); var ts = Enumerable.Range(0, Environment.ProcessorCount).Select(c => new Thread(() => Load(r, c, ans, rounds, false, () => r.Go)) { IsBackground = true, Priority = ThreadPriority.BelowNormal }).ToList(); ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join()); r.Passes = 1; return;
            }
            while (r.Go)
            {
                for (int c = 0; c < Hw.Cores && r.Go; c++)
                {
                    int core = c; r.Stage = "Ядро " + c + ", коло " + (r.Passes + 1); Mark(r.Name + ", ядро " + c); var end = DateTime.Now.AddSeconds(per);
                    // half of the time one thread (highest boost), the other half both threads of the core
                    var mid = DateTime.Now.AddSeconds(per / 2.0); var one = new Thread(() => Load(r, core * Hw.PerCore, ans, rounds, true, () => r.Go && DateTime.Now < end)) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; one.Start(); Thread two = null;
                    if (Hw.PerCore > 1) { two = new Thread(() => { while (r.Go && DateTime.Now < mid) Thread.Sleep(50); Load(r, core * Hw.PerCore + 1, ans, rounds, false, () => r.Go && DateTime.Now < end); }) { IsBackground = true }; two.Start(); }
                    one.Join(); if (two != null) two.Join();
                }
                if (r.Go || r.Left <= 0) r.Passes++;
            }
        }

        // ---------------------------------------------------------------- video card through DirectX 11 compute
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr ad, int type, IntPtr sw, int flags, int[] lv, int nlv, int sdk, out IntPtr dev, out int got, out IntPtr ctx);
        [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte[] src, UIntPtr len, IntPtr name, IntPtr def, IntPtr inc, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, int f1, int f2, out IntPtr code, out IntPtr err);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DBuffer(IntPtr t, int[] desc, IntPtr init, out IntPtr b);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DView(IntPtr t, IntPtr res, int[] desc, out IntPtr v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DShader(IntPtr t, IntPtr code, UIntPtr len, IntPtr link, out IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DReason(IntPtr t);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr DPtr(IntPtr t);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DMap(IntPtr t, IntPtr res, int sub, int type, int flags, out Mapped m);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DUnmap(IntPtr t, IntPtr res, int sub);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DDispatch(IntPtr t, int x, int y, int z);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DCopy(IntPtr t, IntPtr dst, IntPtr src);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DUpdate(IntPtr t, IntPtr res, int sub, IntPtr box, int[] data, int row, int depth);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DSetView(IntPtr t, int slot, int n, IntPtr[] v, IntPtr counts);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DSetShader(IntPtr t, IntPtr s, IntPtr inst, int n);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DSetConst(IntPtr t, int slot, int n, IntPtr[] b);
        [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public int Row, Depth; }
        static T V<T>(IntPtr o, int i) where T : class { return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), i * IntPtr.Size), typeof(T)); }

        const string Hlsl = @"
RWStructuredBuffer<uint> data : register(u0); RWStructuredBuffer<uint> res : register(u1);
cbuffer c : register(b0) { uint seed; uint mode; uint iters; uint pad; }
uint H(uint i) { uint v = (i ^ seed) * 0x9E3779B1u; v ^= v >> 15; v *= 0x85EBCA77u; return v ^ (v >> 13); }
[numthreads(64,1,1)] void main(uint3 g : SV_GroupID, uint t : SV_GroupIndex) {
  uint i = (g.y * 1024 + g.x) * 64 + t; uint v;
  if (mode < 2) v = H(i); else if (mode < 4) v = ~H(i);
  else {
    float4 a = float4(H(i) & 1023, H(i + 1) & 1023, H(i + 2) & 1023, H(i + 3) & 1023) / 1024.0 + 0.5; uint4 u = asuint(a);
    [loop] for (uint k = 0; k < iters; k++) { a = mad(a, float4(0.731, 0.817, 0.653, 0.779), a.yzwx * 0.21 + 0.1); a = sqrt(a * a.zwxy + 0.25); u = u * 1664525u + asuint(a); a.x += sin(a.y) * 0.05; }
    v = u.x ^ u.y ^ u.z ^ u.w; }
  if ((mode & 1) == 0) data[i] = v; else { uint d = data[i]; if (d != v) { uint o; InterlockedAdd(res[0], 1, o); InterlockedOr(res[1], d ^ v, o); } }
}";
        sealed class Gpu : IDisposable
        {
            public IntPtr Dev, Ctx, Shader, Const, Res, ResView, Stage; readonly List<IntPtr> own = new List<IntPtr>(); readonly DDispatch dispatch; readonly DUpdate update; readonly DSetView views; readonly DMap map; readonly DUnmap unmap; readonly DCopy copy;
            void Ok(int hr, string s) { if (hr < 0) throw new Exception(s + " (0x" + hr.ToString("X8") + ")"); }
            IntPtr Own(IntPtr p) { own.Add(p); return p; }
            public Gpu()
            {
                int lv; Ok(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0, new[] { 0xB000 }, 1, 7, out Dev, out lv, out Ctx), "відеокарта не підтримує DirectX 11"); Own(Dev); Own(Ctx); var src = Encoding.ASCII.GetBytes(Hlsl); IntPtr code, err;
                int hr = D3DCompile(src, (UIntPtr)(uint)src.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, "main", "cs_5_0", 1 << 15, 0, out code, out err); if (hr < 0) throw new Exception("шейдер: " + (err == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(V<DPtr>(err, 3)(err)))); if (err != IntPtr.Zero) Marshal.Release(err);
                try { Ok(V<DShader>(Dev, 18)(Dev, V<DPtr>(code, 3)(code), (UIntPtr)(ulong)V<DPtr>(code, 4)(code).ToInt64(), IntPtr.Zero, out Shader), "шейдер"); Own(Shader); } finally { Marshal.Release(code); }
                Const = Buf(16, 0, 4, 0, 0, 0); Res = Buf(16, 0, 128, 0, 0x40, 4); ResView = View(Res, 4); Stage = Buf(16, 3, 0, 0x20000, 0, 0);
                dispatch = V<DDispatch>(Ctx, 41); update = V<DUpdate>(Ctx, 48); views = V<DSetView>(Ctx, 68); map = V<DMap>(Ctx, 14); unmap = V<DUnmap>(Ctx, 15); copy = V<DCopy>(Ctx, 47); V<DSetShader>(Ctx, 69)(Ctx, Shader, IntPtr.Zero, 0); V<DSetConst>(Ctx, 71)(Ctx, 0, 1, new[] { Const });
            }
            public IntPtr Buf(int bytes, int usage, int bind, int cpu, int misc, int stride) { IntPtr b; Ok(V<DBuffer>(Dev, 3)(Dev, new[] { bytes, usage, bind, cpu, misc, stride }, IntPtr.Zero, out b), "немає відеопам'яті"); return Own(b); }
            public IntPtr View(IntPtr b, int count) { IntPtr v; Ok(V<DView>(Dev, 8)(Dev, b, new[] { 0, 1, 0, count, 0 }, out v), "буфер"); return Own(v); }      // unknown format, buffer view
            public void Pass(IntPtr view, uint seed, int mode, int iters, int groups) { update(Ctx, Const, 0, IntPtr.Zero, new[] { unchecked((int)seed), mode, iters, 0 }, 0, 0); views(Ctx, 0, 2, new[] { view, ResView }, IntPtr.Zero); dispatch(Ctx, 1024, groups / 1024, 1); }
            public void Clear() { update(Ctx, Res, 0, IntPtr.Zero, new[] { 0, 0, 0, 0 }, 0, 0); }
            // waits for the card and returns { mismatches, wrong bits }
            public uint[] Read() { copy(Ctx, Stage, Res); Mapped m; int hr = map(Ctx, Stage, 0, 1, 0, out m); if (hr < 0) { int why = V<DReason>(Dev, 39)(Dev); throw new Exception("відеодрайвер перезапустився під навантаженням (0x" + why.ToString("X8") + "). Відеокарта нестабільна або перегрілась"); } var r = new[] { unchecked((uint)Marshal.ReadInt32(m.Data)), unchecked((uint)Marshal.ReadInt32(m.Data, 4)) }; unmap(Ctx, Stage, 0); return r; }
            public void Dispose() { own.Reverse(); foreach (var p in own) if (p != IntPtr.Zero) Marshal.Release(p); own.Clear(); }
        }
        static int Bits(uint x) { int n = 0; for (; x != 0; x &= x - 1) n++; return n; }

        // temperature, clocks and power from the tool that comes with the NVIDIA driver; null = another card
        public static double[] Nvidia()
        {
            var f = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"); if (!File.Exists(f)) return null;
            try { var v = Engine.Run("nvidia-smi.exe", "--query-gpu=temperature.gpu,clocks.gr,clocks.mem,power.draw,memory.free,memory.total --format=csv,noheader,nounits", false).Split('\n')[0].Split(',').Select(x => { double d; return double.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0; }).ToArray(); return v.Length == 6 && v[0] > 0 ? v : null; } catch (Exception) { return null; }
        }
        const int HotGpu = 90;
        static Thread Sensor(Run1 r, Func<bool> go)
        {
            var t = new Thread(() => { double max = 0; while (go()) { var v = Nvidia(); if (v == null) return; max = Math.Max(max, v[0]); r.Note = v[0].ToString("0") + "°C (найбільше " + max.ToString("0") + "°C), ядро " + v[1].ToString("0") + " МГц, пам'ять " + v[2].ToString("0") + " МГц, " + v[3].ToString("0") + " Вт"; if (v[0] >= HotGpu) { r.Error("Відеокарта нагрілась до " + v[0].ToString("0") + "°C, тест зупинено"); r.Stop = true; } for (int i = 0; i < 15 && go(); i++) Thread.Sleep(100); } }) { IsBackground = true }; t.Start(); return t;
        }
        public static void GpuCore(Run1 r)
        {
            bool on = true; var s = Sensor(r, () => on && r.Go);
            try
            {
                using (var g = new Gpu())
                {
                    const int count = 1 << 20, groups = count / 64; var b = g.Buf(count * 4, 0, 128, 0, 0x40, 4); var v = g.View(b, count); int it = 64; r.Stage = "Підбираю навантаження"; g.Clear();
                    // one call stays near 25 ms, far from the 2-second limit after which Windows restarts the driver
                    for (int k = 0; k < 24; k++) { var w = Stopwatch.StartNew(); g.Pass(v, 1, 4, it, groups); g.Read(); double ms = w.Elapsed.TotalMilliseconds; if (ms > 20 || it >= 60000) break; it = Math.Min(60000, (int)(it * Math.Min(2.0, 25 / Math.Max(ms, 1)) + 1)); }
                    r.Stage = "Навантаження ядра відеокарти"; uint seed = 1;
                    while (r.Go) { g.Clear(); g.Pass(v, seed, 4, it, groups); for (int k = 0; k < 8 && r.Go; k++) { g.Pass(v, seed, 5, it, groups); var e = g.Read(); if (e[0] != 0) { r.Error("Ядро відеокарти: неправильні обчислення"); g.Clear(); } } r.Passes++; seed++; }
                }
            }
            finally { on = false; s.Join(3000); }
        }
        public static void GpuMemory(Run1 r, int percent)
        {
            bool on = true; var s = Sensor(r, () => on && r.Go);
            try
            {
                var n = Nvidia(); long free = n == null ? 1L << 30 : (long)(n[4] * 1048576), want = Math.Max(256L << 20, (free - (600L << 20)) * percent / 100);
                using (var g = new Gpu())
                {
                    const int bytes = 128 << 20, count = bytes / 4, groups = count / 64; var vs = new List<IntPtr>(); r.Stage = "Займаю відеопам'ять"; g.Clear();
                    for (long got = 0; got + bytes <= want && !r.Stop; got += bytes) try { vs.Add(g.View(g.Buf(bytes, 0, 128, 0, 0x40, 4), count)); } catch (Exception) { if (vs.Count == 0) throw; break; }
                    uint seed = 7; while (r.Go)
                    {
                        r.Stage = "Відеопам'ять " + (vs.Count * 128 / 1024.0).ToString("0.0") + " ГБ, прохід " + (r.Passes + 1);
                        foreach (int mode in new[] { 0, 2 })
                        {
                            for (int i = 0; i < vs.Count && r.Go; i++) { g.Pass(vs[i], seed + (uint)i, mode, 0, groups); if (i % 4 == 3) g.Read(); } if (!r.Go) break; g.Read(); Thread.Sleep(150);
                            for (int i = 0; i < vs.Count && r.Go; i++) { g.Pass(vs[i], seed + (uint)i, mode + 1, 0, groups); var e = g.Read(); if (e[0] != 0) { r.Error("Відеопам'ять: пошкоджені дані, " + Bits(e[1]) + " біт"); g.Clear(); } }
                        }
                        if (r.Go) r.Passes++; seed += 1000;
                    }
                }
            }
            finally { on = false; s.Join(3000); }
        }

        // proves that the checks notice a wrong value; used by the self-test
        public static bool NoticesRam() { var r = new Run1 { Name = "t", Seconds = 60 }; const int n = 4096; var p = (ulong*)Marshal.AllocHGlobal(n * 8); try { for (int k = 0; k < 6; k++) { Fill(p, n, k, 99); long was = r.Errors; Check(r, p, n, k, 99, "t"); if (r.Errors != was) return false; p[1234] ^= 1UL << 17; Check(r, p, n, k, 99, "t"); if (r.Errors != was + 1) return false; } return true; } finally { Marshal.FreeHGlobal((IntPtr)p); } }
        public static string NoticesGpu() { using (var g = new Gpu()) { const int count = 1 << 20, groups = count / 64; var v = g.View(g.Buf(count * 4, 0, 128, 0, 0x40, 4), count); g.Clear(); g.Pass(v, 5, 0, 0, groups); g.Pass(v, 5, 1, 0, groups); var same = g.Read()[0]; g.Pass(v, 6, 1, 0, groups); var other = g.Read()[0]; g.Clear(); g.Pass(v, 5, 4, 50, groups); g.Pass(v, 5, 5, 50, groups); var calc = g.Read()[0]; g.Pass(v, 5, 5, 51, groups); var wrong = g.Read()[0]; return same + " " + (other > count * 0.99) + " " + calc + " " + (wrong > count * 0.99); } }
    }

    // ---------------------------------------------------------------- TestMem5 stays the user's own copy
    public static class Tm5
    {
        const string Reg = @"SOFTWARE\SharixOptimization";
        public static string Path1()
        {
            var s = Engine.Read("HKLM", Reg, "TestMem5") as string; if (s != null && File.Exists(s)) return s; string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), down = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            foreach (var root in new[] { desk, down }) { var f = Find(root, 5); if (f != null) return f; } return null;
        }
        static string Find(string dir, int depth) { try { var f = Path.Combine(dir, "TM5.exe"); if (File.Exists(f) && Directory.Exists(Path.Combine(dir, "bin"))) return f; if (depth > 0) foreach (var d in Directory.GetDirectories(dir)) { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; var x = Find(d, depth - 1); if (x != null) return x; } } catch (Exception) { } return null; }
        public static void Remember(string f) { using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(Reg)) k.SetValue("TestMem5", f); }
        // { file, "name, author" }; anta777 first
        public static List<string[]> Configs(string exe)
        {
            return Directory.GetFiles(Path.Combine(Path.GetDirectoryName(exe), "bin"), "*.cfg").Select(f => { var t = File.ReadAllText(f, Encoding.Default); var n = Regex.Match(t, @"(?m)^Config Name=(.*?)\s*$").Groups[1].Value; var a = Regex.Match(t, @"(?m)^Config Author=(.*?)\s*$").Groups[1].Value; return new[] { f, (n == "" || n == "Default" ? "" : n + ", ") + a }; }).Where(x => x[1] != "").OrderBy(x => x[1].Contains("anta777") ? 0 : 1).ThenBy(x => x[1]).ToList();
        }
        public static Process Start(string exe, string cfg)
        {
            if (Process.GetProcessesByName("TM5").Length > 0) throw new Exception("TestMem5 уже запущено"); var dir = Path.GetDirectoryName(exe); File.WriteAllText(Path.Combine(dir, @"bin\Cfg.link"), cfg, Encoding.Default); Engine.Log("TestMem5 " + Path.GetFileName(cfg)); return Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = dir });
        }
    }

    public partial class Shell
    {
        class Plan1 { public string Name, Text; public Action<Run1> Body; }
        static readonly Plan1[] stressPlans = {
            new Plan1 { Name = "Оперативна пам'ять", Text = "Майже вся вільна пам'ять, 7 видів перевірки. Закрий браузер, щоб перевірити більше", Body = r => Stress.Ram(r, Stress.RamPlan(100)) },
            new Plan1 { Name = "Процесор, усі ядра", Text = "Постійне навантаження з перевіркою кожного результату", Body = r => Stress.Cpu(r, false) },
            new Plan1 { Name = "Процесор, ядра по черзі", Text = "Найвищий буст на кожному ядрі. Саме тут видно занизький Curve Optimizer", Body = r => Stress.Cpu(r, true) },
            new Plan1 { Name = "Ядро відеокарти", Text = "Обчислення з перевіркою. Зупиниться саме на 90°C", Body = r => Stress.GpuCore(r) },
            new Plan1 { Name = "Відеопам'ять", Text = "Запис і перевірка майже всієї вільної відеопам'яті", Body = r => Stress.GpuMemory(r, 95) } };
        Run1 stress; List<Run1> stressDone = new List<Run1>(); int stressMin = 15; string tmCfg; bool stressBusy;

        async Task StressRun(IEnumerable<Plan1> list)
        {
            if (stressBusy) return; if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2."); return; } if (Process.GetProcessesByName("TM5").Length > 0) { Say("Спершу закрий TestMem5."); return; } var l = list.ToList();
            if (MessageBox.Show(this, (l.Count == 1 ? l[0].Name : "Усі тести по черзі") + ", " + (l.Count * stressMin) + " хв.\n\nПК буде сильно навантажений і нагріється, екран може підгальмовувати. Якщо розгін нестабільний, ПК може зависнути або перезавантажитись. Збережи роботу.\n\nТемпературу процесора ця програма не бачить: стеж за нею в HWiNFO. Почати?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            stressBusy = true; stressDone = new List<Run1>(); Stress.ForgetInterrupted();
            foreach (var x in l) { var p = x; stress = new Run1 { Name = p.Name, Seconds = stressMin * 60 }; await Go("Стрес-тест"); var r = stress; await Task.Run(() => Stress.Do(r, p.Body)); stressDone.Add(r); Journal.Add("Стрес-тест", p.Name, (r.Fail != null ? r.Fail.Message : r.Errors == 0 ? (r.Left > 0 ? "зупинено без помилок" : "без помилок") : "помилок: " + r.Errors + ". " + string.Join("; ", r.Bad.Take(4))) + ", " + (DateTime.Now - r.From).TotalMinutes.ToString("0.#") + " хв", 0, null); if (r.Stop && r.Errors == 0 && r.Fail == null) break; }
            stress = null; stressBusy = false; if (nav["Стрес-тест"].IsChecked == true) await Go("Стрес-тест"); Say(stressDone.All(r => r.Errors == 0 && r.Fail == null) ? "Тест закінчено, помилок немає." : "Тест закінчено, знайдено помилки.");
        }
        async Task<UIElement> StressPage()
        {
            var p = Head("Стрес-тест", "Перевіряє залізо під навантаженням і звіряє кожен результат. Навіть одна помилка означає, що розгін або пам'ять нестабільні."); var r = stress;
            if (r != null)
            {
                var box = new StackPanel { Margin = new Thickness(0, 14, 0, 14) }; var a = Text(r.Name, 19, "Ink"); var b = Text("", 15, "Ink"); b.Margin = new Thickness(0, 8, 0, 0); var n = Text("", 14, "Muted"); n.Margin = new Thickness(0, 4, 0, 0); var bar = new ProgressBar { Height = 8, Maximum = 1, Foreground = B("Accent"), Background = B("Bg2"), BorderThickness = new Thickness(0), Margin = new Thickness(0, 14, 0, 14) }; var e = Text("", 15, "Good");
                foreach (var x in new UIElement[] { a, b, n, bar, e }) box.Children.Add(x); var stop = Btn("Зупинити", true, () => { r.Stop = true; Say("Зупиняю…"); return Task.FromResult(0); }); stop.Margin = new Thickness(0, 14, 0, 0); box.Children.Add(stop);
                Action show = () => { b.Text = r.Stage + ". Лишилось " + TimeSpan.FromSeconds(r.Left).ToString(r.Left >= 3600 ? @"h\:mm\:ss" : @"m\:ss"); n.Text = r.Note; bar.Value = 1 - r.Left / r.Seconds; lock (r.Bad) { e.Text = r.Errors == 0 ? "Помилок немає" : "Помилок: " + r.Errors + "\n" + string.Join("\n", r.Bad.Take(8)); e.Foreground = B(r.Errors == 0 ? "Good" : "Warn"); } }; show(); p.Tag = show; p.Children.Add(Card(box)); return p;
            }
            var broken = Stress.Interrupted(); if (broken != null) { var t = Two("Минулий тест перервався: " + broken, "ПК завис, перезавантажився або програму закрили. Якщо закривав не ти, це ознака нестабільності саме тут."); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, Btn("Зрозуміло", false, async () => { Stress.ForgetInterrupted(); await Go("Стрес-тест"); }))); }
            foreach (var x in stressDone) { var t = Two(x.Name, x.Fail != null ? x.Fail.Message : x.Errors == 0 ? "Перевірено " + (Math.Min(x.Seconds, x.Seconds - x.Left) / 60).ToString("0.#") + " хв" + (x.Note == "" ? "" : ". " + x.Note) : string.Join("\n", x.Bad.Take(8))); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, Text(x.Fail != null ? "збій" : x.Errors == 0 ? "без помилок" : "помилок: " + x.Errors, 17, x.Fail == null && x.Errors == 0 ? "Good" : "Warn"))); }
            if (stressDone.Any(x => x.Errors > 0 || x.Fail != null)) { var h = Text("Що робити: помилки пам'яті лікує слабший таймінг або нижча частота; помилка на ядрі процесора вимагає вищого Curve Optimizer саме для нього (наприклад, з -15 на -10); помилки відеокарти зникають після зняття її розгону.", 14, "Muted"); h.Margin = new Thickness(2, 12, 0, 6); h.MaxWidth = 860; h.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(h); }
            p.Children.Add(H("Вбудовані тести")); var chips = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in new[] { 5, 15, 60, 180 }) { int m = x; var c = new RadioButton { Content = m < 60 ? m + " хв" : m / 60 + " год", GroupName = "smin", Style = (Style)root.FindResource("Chip"), IsChecked = stressMin == m }; c.Click += (s, e) => stressMin = m; chips.Children.Add(c); } var ct = Two("Тривалість кожного тесту", "5 хвилин для швидкої перевірки, 1 година після зміни розгону"); ct.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, ct, chips));
            foreach (var x in stressPlans) { var k = x; var t = Two(k.Name, k.Text); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, Btn("Почати", false, () => StressRun(new[] { k })))); } var all = Btn("Усі тести по черзі", true, () => StressRun(stressPlans)); all.Margin = new Thickness(0, 14, 0, 0); p.Children.Add(all);
            p.Children.Add(H("TestMem5")); string exe = null; List<string[]> cf = null; await Task.Run(() => { exe = Tm5.Path1(); if (exe != null) cf = Tm5.Configs(exe); });
            var pick = Btn(exe == null ? "Вибрати TM5.exe" : "Інша папка", false, async () => { var d = new OpenFileDialog { Filter = "TestMem5 (TM5.exe)|TM5.exe" }; if (d.ShowDialog(this) != true) return; if (!Directory.Exists(Path.Combine(Path.GetDirectoryName(d.FileName), "bin"))) { Say("Поруч із TM5.exe має бути папка bin."); return; } Tm5.Remember(d.FileName); tmCfg = null; await Go("Стрес-тест"); });
            if (exe == null || cf.Count == 0) { var t = Two("TestMem5 не знайдено", "Це окрема безкоштовна програма. Завантаж її сам, розпакуй і вкажи TM5.exe."); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, pick)); return p; }
            if (tmCfg == null || cf.All(x => x[0] != tmCfg)) tmCfg = (cf.FirstOrDefault(x => x[1].StartsWith("Extreme1") && !x[1].Contains("overnight")) ?? cf[0])[0]; var cw = new WrapPanel { MaxWidth = 620 }; foreach (var x in cf) { var c0 = x; var c = new RadioButton { Content = c0[1], GroupName = "tm5", Style = (Style)root.FindResource("Chip"), IsChecked = tmCfg == c0[0], Margin = new Thickness(0, 0, 0, 5) }; c.Click += (s, e) => tmCfg = c0[0]; cw.Children.Add(c); }
            var tt = Two("Конфіг", "Extreme1 від anta777 ретельний і довгий, для швидкої перевірки бери Light1"); tt.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, tt, cw)); var bs = new StackPanel { Orientation = Orientation.Horizontal }; var go = Btn("Запустити TestMem5", true, async () => { if (stressBusy) { Say("Спершу зупини вбудований тест."); return; } if (await Work("Запускаю…", () => { Tm5.Start(exe, tmCfg); Journal.Add("Стрес-тест", "TestMem5", Path.GetFileNameWithoutExtension(tmCfg), 0, null); }, "")) Say("TestMem5 запущено. Помилки він показує у своєму вікні."); }); go.Margin = new Thickness(0, 0, 10, 0); bs.Children.Add(go); bs.Children.Add(pick); var et = Two("Твоя копія TestMem5", exe); et.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, et, bs)); return p;
        }
    }

    public static class StressTest
    {
        public static void Run(string part, Action<string, bool> ck, StringBuilder o)
        {
            Action<string, int, Action<Run1>> go = (n, sec, body) => { var r = new Run1 { Name = n, Seconds = sec }; Stress.Do(r, body); ck(n + ": finished clean", r.Fail == null && r.Errors == 0 && r.Passes > 0); ck(n + ": on time", (DateTime.Now - r.From).TotalSeconds < sec + 12); o.AppendLine("     " + n + " passes " + r.Passes + " errors " + r.Errors + " | " + r.Stage + " | " + r.Note + (r.Fail == null ? "" : " | " + r.Fail.Message) + (r.Bad.Count > 0 ? " | " + string.Join("; ", r.Bad) : "")); };
            if (part == "gpu") { var s = Stress.NoticesGpu(); ck("gpu check notices wrong values: " + s, s == "0 True 0 True"); go("gpu core", 8, Stress.GpuCore); go("gpu memory", 10, r => Stress.GpuMemory(r, 60)); return; }
            ck("ram check notices one flipped bit", Stress.NoticesRam()); var a = new double[16384]; ulong x = Stress.Work(a, 3, 20); ck("cpu work repeatable and seed dependent", x == Stress.Work(a, 3, 20) && x != Stress.Work(a, 4, 20)); go("ram", 14, r => Stress.Ram(r, 2L << 30)); go("cpu all", 6, r => Stress.Cpu(r, false)); go("cpu single", Hw.Cores * 1, r => Stress.Cpu(r, true)); ck("crash marker removed", Stress.Interrupted() == null);
            var t = Tm5.Path1(); o.AppendLine("     tm5 " + t); if (t != null) o.AppendLine("     " + string.Join(" | ", Tm5.Configs(t).Select(c => c[1])));
        }
    }
}
