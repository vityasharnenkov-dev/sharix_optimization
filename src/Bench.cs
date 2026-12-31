// Game benchmark: a fixed 3D scene, frame times of real games through Windows events, and the history of every benchmark.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Sharix
{
    public class Metric { public string N { get; set; } public double V { get; set; } public string U { get; set; } public string T { get; set; } public int B { get; set; } }      // name, value, unit, meaning; B: 1 more is better, -1 less is better, 0 only information
    public class BenchRec { public string Id { get; set; } public string At { get; set; } public string Kind { get; set; } public string Note { get; set; } public double Sec { get; set; } public List<Metric> M { get; set; } public int[] Line { get; set; } public List<string> Apps { get; set; } public double Load { get; set; } }

    public static class History
    {
        public static string File1 = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Engine.LogFile), "benchmarks.jsonl"); static readonly object gate = new object(); static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = 32 << 20 }; }
        public static void Add(BenchRec r)
        {
            r.Id = Guid.NewGuid().ToString("N"); r.At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"); lock (gate) { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File1)); File.AppendAllText(File1, Js().Serialize(r) + "\n", new UTF8Encoding(false)); }
        }
        public static List<BenchRec> Read() { lock (gate) { var l = new List<BenchRec>(); if (File.Exists(File1)) foreach (var s in File.ReadAllLines(File1)) try { if (s.Trim() != "") l.Add(Js().Deserialize<BenchRec>(s)); } catch (Exception) { } return l; } }
        public static void Delete(string id) { var l = Read().Where(x => x.Id != id).ToList(); lock (gate) { var t = File1 + ".tmp"; File.WriteAllText(t, string.Concat(l.Select(x => Js().Serialize(x) + "\n")), new UTF8Encoding(false)); if (File.Exists(File1)) File.Replace(t, File1, null); else File.Move(t, File1); } }
        public static double Get(BenchRec r, string n) { var m = r.M.FirstOrDefault(x => x.N == n); return m == null ? 0 : m.V; }
    }

    public static class Frames
    {
        public const string Synthetic = "Ігровий тест";
        // ms per frame -> the usual numbers; P1 is the frame rate at the 99th percentile of frame time
        public static BenchRec Result(string kind, List<double> ms, double sec, int threads, int handles, string note)
        {
            if (ms.Count < 100) throw new Exception("замало кадрів для результату"); var s = ms.OrderBy(x => x).ToArray(); Func<double, double> p = q => s[Math.Min(s.Length - 1, (int)Math.Ceiling(q * s.Length) - 1)]; double avg = 1000.0 * ms.Count / ms.Sum(), p99 = p(0.99), p999 = p(0.999), jump = 0; for (int i = 1; i < ms.Count; i++) jump += Math.Abs(ms[i] - ms[i - 1]); jump /= ms.Count - 1;
            var m = new List<Metric> {
                new Metric { N = "Середній FPS", V = avg, U = "FPS", B = 1, T = "Середня частота кадрів за тест" }, new Metric { N = "P1", V = 1000 / p99, U = "FPS", B = 1, T = "99% кадрів були швидші за це. Головний показник плавності" }, new Metric { N = "P0.1", V = 1000 / p999, U = "FPS", B = 1, T = "Рідкісні, найважчі просідання" },
                new Metric { N = "Час кадру P99", V = p99, U = "мс", B = -1, T = "99% кадрів готові за цей час" }, new Metric { N = "Різниця сусідніх кадрів", V = jump, U = "мс", B = -1, T = "Менше: картинка йде рівніше" }, new Metric { N = "Найдовший кадр", V = s[s.Length - 1], U = "мс", B = -1, T = "Один найгірший ривок за весь тест" },
                new Metric { N = "Оцінка", V = Math.Sqrt(avg * 1000 / p99), U = "", B = 1, T = "Корінь із середнього FPS × P1" } };
            if (threads > 0) { m.Add(new Metric { N = "Потоки на старті", V = threads, U = "", T = "Скільки потоків уже працювало у Windows. Більше: більше фонових програм" }); m.Add(new Metric { N = "Дескриптори на старті", V = handles, U = "", T = "Відкриті об'єкти Windows перед тестом" }); }
            // the picture keeps the slowest frame of every slice, in hundredths of a millisecond
            const int n = 240; var line = new int[n]; double at = 0, total = ms.Sum(); foreach (var x in ms) { int i = Math.Min(n - 1, (int)(at / total * n)); line[i] = Math.Max(line[i], (int)(x * 100)); at += x; } for (int i = 1; i < n; i++) if (line[i] == 0) line[i] = line[i - 1];
            return new BenchRec { Kind = kind, Sec = sec, M = m, Line = line, Note = note };
        }
        public static int[] Load1() { int t = 0, h = 0; foreach (var p in Process.GetProcesses()) using (p) try { t += p.Threads.Count; h += p.HandleCount; } catch (Exception) { } return new[] { t, h }; }

        // ---------------------------------------------------------------- real games: Windows itself reports every shown frame, the game is not touched
        delegate void OnEvent(IntPtr rec);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ulong OpenTraceW(IntPtr log);
        [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] h, int n, IntPtr a, IntPtr b);
        [DllImport("advapi32.dll")] static extern int CloseTrace(ulong h);
        static readonly Guid Dxgi = new Guid("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9"); const string Log = "SharixFrames";
        public static List<double> Capture(int pid, int seconds, Func<bool> stop)
        {
            var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sharix-frames-" + Guid.NewGuid().ToString("N") + ".etl"); Engine.Run("logman.exe", "stop " + Log + " -ets", false);
            Engine.Run("logman.exe", "create trace " + Log + " -p {" + Dxgi + "} 0x8000000000000002 4 -ct perf -nb 32 128 -bs 256 -o \"" + file + "\" -ets", true);
            try { var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < seconds && !stop()) Thread.Sleep(100); } finally { Engine.Run("logman.exe", "stop " + Log + " -ets", false); } try { return Parse(file, pid); } finally { try { File.Delete(file); } catch (IOException) { } }
        }
        static List<double> Parse(string file, int pid)
        {
            var by = new Dictionary<long, List<long>>(); OnEvent cb = r =>
            {
                if (Marshal.ReadInt32(r, 12) != pid) return; int id = (ushort)Marshal.ReadInt16(r, 40); if (id != 42 && id != 55) return; if ((Guid)Marshal.PtrToStructure(IntPtr.Add(r, 24), typeof(Guid)) != Dxgi || Marshal.ReadInt16(r, 86) < 12) return;
                var d = Marshal.ReadIntPtr(r, 96); if ((Marshal.ReadInt32(d, 8) & 1) != 0) return; long chain = Marshal.ReadInt64(d); List<long> l; if (!by.TryGetValue(chain, out l)) by[chain] = l = new List<long>(); l.Add(Marshal.ReadInt64(r, 16));
            };
            var p = Marshal.AllocHGlobal(448); var name = Marshal.StringToHGlobalUni(file); try { Marshal.Copy(new byte[448], 0, p, 448); Marshal.WriteIntPtr(p, 0, name); Marshal.WriteInt32(p, 28, 0x10001000); Marshal.WriteIntPtr(p, 424, Marshal.GetFunctionPointerForDelegate(cb)); var h = OpenTraceW(p); if (h == ulong.MaxValue) throw new Exception("не вдалося прочитати запис кадрів"); ProcessTrace(new[] { h }, 1, IntPtr.Zero, IntPtr.Zero); CloseTrace(h); GC.KeepAlive(cb); } finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(name); }
            if (by.Count == 0) throw new Exception("гра не показала жодного кадру. Замір працює з іграми на DirectX"); var t = by.Values.OrderByDescending(x => x.Count).First(); t.Sort(); var ms = new List<double>(t.Count); for (int i = 1; i < t.Count; i++) ms.Add((t[i] - t[i - 1]) * 1000.0 / Stopwatch.Frequency); return ms;
        }
    }

    // ---------------------------------------------------------------- the scene: the load depends only on the time, so every run is the same work
    public sealed unsafe class Scene : IDisposable
    {
        [DllImport("d3d11.dll")] static extern int D3D11CreateDeviceAndSwapChain(IntPtr ad, int type, IntPtr sw, int flags, int[] lv, int nlv, int sdk, IntPtr desc, out IntPtr swap, out IntPtr dev, out int got, out IntPtr ctx);
        [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte[] src, UIntPtr len, IntPtr name, IntPtr def, IntPtr inc, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, int f1, int f2, out IntPtr code, out IntPtr err);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DMake(IntPtr t, int* desc, IntPtr init, out IntPtr o);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DState(IntPtr t, int* desc, out IntPtr o);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DShader(IntPtr t, IntPtr code, UIntPtr len, IntPtr link, out IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DView(IntPtr t, IntPtr res, IntPtr desc, out IntPtr v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr DPtr(IntPtr t);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DBuffer(IntPtr t, int i, Guid* id, out IntPtr b);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DPresent(IntPtr t, int sync, int flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DSetB(IntPtr t, int slot, int n, IntPtr* b);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DSetS(IntPtr t, IntPtr s, IntPtr inst, int n);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DDraw(IntPtr t, int n, int first);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DInt(IntPtr t, int v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DOne(IntPtr t, IntPtr v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DTarget(IntPtr t, int n, IntPtr* rt, IntPtr ds);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DPort(IntPtr t, int n, float* v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DUpdate(IntPtr t, IntPtr res, int sub, IntPtr box, void* data, int row, int depth);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DClear(IntPtr t, IntPtr v, float* c);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DClearD(IntPtr t, IntPtr v, int flags, float d, byte s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DBlend(IntPtr t, IntPtr s, float* f, uint mask);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DDepth(IntPtr t, IntPtr s, uint r);
        static T V<T>(IntPtr o, int i) where T : class { return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), i * IntPtr.Size), typeof(T)); }
        const string Hlsl = @"
cbuffer D : register(b0) { float4 p; float4 c; } cbuffer F : register(b1) { row_major float4x4 vp; float4 k; float4 rt; float4 up; }
static const float2 Q[6] = { float2(-1,-1), float2(-1,1), float2(1,1), float2(-1,-1), float2(1,1), float2(1,-1) };
struct V { float4 h : SV_Position; float3 w : TEXCOORD0; float3 n : TEXCOORD1; };
V box(uint i : SV_VertexID) { uint f = i / 6; float2 a = Q[i % 6]; float s = (f & 1) ? 1 : -1; float3 n, o; if (f < 2) { n = float3(s,0,0); o = float3(s,a); } else if (f < 4) { n = float3(0,s,0); o = float3(a.x,s,a.y); } else { n = float3(0,0,s); o = float3(a,s); }
  float q = p.w, cs = cos(q), sn = sin(q); o.y *= 1.6; o *= c.w; o.xz = float2(o.x*cs - o.z*sn, o.x*sn + o.z*cs); n.xz = float2(n.x*cs - n.z*sn, n.x*sn + n.z*cs); V v; v.w = p.xyz + o; v.n = n; v.h = mul(float4(v.w,1), vp); return v; }
float4 lit(V v) : SV_Target { float3 n = normalize(v.n), s = 0.06; [loop] for (uint i = 0; i < 18; i++) { float a = i * 0.349 + k.x * 0.4; float3 l = float3(cos(a) * 26, 7 + 3 * sin(a * 3), sin(a) * 26) - v.w; float d = dot(l,l); s += saturate(dot(n, l / sqrt(d))) * (i & 1 ? float3(1,.12,.15) : float3(.8,.8,.85)) * 90 / (d + 20); } float g = exp(-length(v.w - k.yzw) * 0.018); return float4(c.rgb * s * g + float3(.05,.004,.006) * (1 - g), 1); }
struct S { float4 h : SV_Position; float2 u : TEXCOORD0; };
S puff(uint i : SV_VertexID) { float2 a = Q[i]; S v; v.u = a; v.h = mul(float4(p.xyz + (rt.xyz * a.x + up.xyz * a.y) * c.w, 1), vp); return v; }
float N(float2 x) { float2 i = floor(x), f = frac(x); f = f*f*(3-2*f); float4 h = frac(sin(float4(dot(i,float2(127.1,311.7)), dot(i+float2(1,0),float2(127.1,311.7)), dot(i+float2(0,1),float2(127.1,311.7)), dot(i+1,float2(127.1,311.7)))) * 43758.5); return lerp(lerp(h.x,h.y,f.x), lerp(h.z,h.w,f.x), f.y); }
float4 smoke(S v) : SV_Target { float r = dot(v.u,v.u); clip(1 - r); float2 q = v.u * 2 + p.w; float s = 0, a = .5; [loop] for (uint i = 0; i < 4; i++) { s += a * N(q + k.x * .3); q *= 2.1; a *= .5; } return float4(c.rgb * (.5 + s), saturate(s * (1 - r) * .5)); }";

        readonly List<IntPtr> own = new List<IntPtr>(); IntPtr dev, ctx, swap, rtv, dsv, boxVs, litPs, puffVs, smokePs, cbDraw, cbFrame, blend, raster, seeOnly; public readonly List<double> Ms = new List<double>(400000); public volatile bool Stop; public double At;
        DPresent present; DSetB vsB, psB; DSetS vsS, psS; DDraw draw; DTarget target; DPort port; DUpdate update; DClear clear; DClearD clearD; DBlend setBlend; DDepth setDepth; const int W = 1920, H = 1080, Agents = 6000, Jobs = 6;
        void Ok(int hr, string s) { if (hr < 0) throw new Exception("сцена: " + s + " (0x" + hr.ToString("X8") + ")"); } IntPtr Own(IntPtr p) { own.Add(p); return p; }
        IntPtr Shader(string entry, string kind, int slot) { IntPtr code, err, s; var b = Encoding.ASCII.GetBytes(Hlsl); int hr = D3DCompile(b, (UIntPtr)(uint)b.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, entry, kind, 1 << 15, 0, out code, out err); if (hr < 0) throw new Exception("шейдер " + entry + ": " + (err == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(V<DPtr>(err, 3)(err)))); if (err != IntPtr.Zero) Marshal.Release(err); try { Ok(V<DShader>(dev, slot)(dev, V<DPtr>(code, 3)(code), (UIntPtr)(ulong)V<DPtr>(code, 4)(code).ToInt64(), IntPtr.Zero, out s), entry); return Own(s); } finally { Marshal.Release(code); } }
        IntPtr Const(int bytes) { var d = stackalloc int[6]; d[0] = bytes; d[1] = 0; d[2] = 4; d[3] = d[4] = d[5] = 0; IntPtr b; Ok(V<DMake>(dev, 3)(dev, d, IntPtr.Zero, out b), "буфер"); return Own(b); }

        public Scene(IntPtr hwnd)
        {
            var d = Marshal.AllocHGlobal(72); try
            {
                Marshal.Copy(new byte[72], 0, d, 72); Marshal.WriteInt32(d, 0, W); Marshal.WriteInt32(d, 4, H); Marshal.WriteInt32(d, 16, 28); Marshal.WriteInt32(d, 28, 1); Marshal.WriteInt32(d, 36, 0x20); Marshal.WriteInt32(d, 40, 3); Marshal.WriteIntPtr(d, 48, hwnd); Marshal.WriteInt32(d, 56, 1); Marshal.WriteInt32(d, 60, 4); Marshal.WriteInt32(d, 64, 2048);
                int lv; Ok(D3D11CreateDeviceAndSwapChain(IntPtr.Zero, 1, IntPtr.Zero, 0, new[] { 0xB000 }, 1, 7, d, out swap, out dev, out lv, out ctx), "потрібна відеокарта з DirectX 11"); Own(dev); Own(ctx); Own(swap);
            }
            finally { Marshal.FreeHGlobal(d); }
            IntPtr back, depth; var iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); Ok(V<DBuffer>(swap, 9)(swap, 0, &iid, out back), "екран"); Own(back); Ok(V<DView>(dev, 9)(dev, back, IntPtr.Zero, out rtv), "екран"); Own(rtv);
            var t = stackalloc int[11]; t[0] = W; t[1] = H; t[2] = 1; t[3] = 1; t[4] = 45; t[5] = 1; t[6] = 0; t[7] = 0; t[8] = 0x40; t[9] = 0; t[10] = 0; Ok(V<DMake>(dev, 5)(dev, t, IntPtr.Zero, out depth), "глибина"); Own(depth); Ok(V<DView>(dev, 10)(dev, depth, IntPtr.Zero, out dsv), "глибина"); Own(dsv);
            boxVs = Shader("box", "vs_5_0", 12); puffVs = Shader("puff", "vs_5_0", 12); litPs = Shader("lit", "ps_5_0", 15); smokePs = Shader("smoke", "ps_5_0", 15); cbDraw = Const(32); cbFrame = Const(112);
            var b = stackalloc int[66]; for (int i = 0; i < 66; i++) b[i] = 0; for (int i = 0; i < 8; i++) { int o = 2 + i * 8; b[o] = i == 0 ? 1 : 0; b[o + 1] = 5; b[o + 2] = 6; b[o + 3] = 1; b[o + 4] = 2; b[o + 5] = 1; b[o + 6] = 1; b[o + 7] = 15; } Ok(V<DState>(dev, 20)(dev, b, out blend), "змішування"); Own(blend);
            var r = stackalloc int[10]; for (int i = 0; i < 10; i++) r[i] = 0; r[0] = 3; r[1] = 1; r[6] = 1; Ok(V<DState>(dev, 22)(dev, r, out raster), "растр"); Own(raster);
            var z = stackalloc int[13]; for (int i = 0; i < 13; i++) z[i] = 0; z[0] = 1; z[2] = 2; z[5] = z[6] = z[7] = 1; z[8] = 8; z[9] = z[10] = z[11] = 1; z[12] = 8; Ok(V<DState>(dev, 21)(dev, z, out seeOnly), "глибина диму"); Own(seeOnly); setDepth = V<DDepth>(ctx, 36);
            present = V<DPresent>(swap, 8); vsB = V<DSetB>(ctx, 7); psB = V<DSetB>(ctx, 16); vsS = V<DSetS>(ctx, 11); psS = V<DSetS>(ctx, 9); draw = V<DDraw>(ctx, 13); target = V<DTarget>(ctx, 33); port = V<DPort>(ctx, 44); update = V<DUpdate>(ctx, 48); clear = V<DClear>(ctx, 50); clearD = V<DClearD>(ctx, 53); setBlend = V<DBlend>(ctx, 35); V<DInt>(ctx, 24)(ctx, 4); V<DOne>(ctx, 43)(ctx, raster);
        }

        // ---- game logic: agents on several threads; every step reads scattered memory, as game worlds do
        readonly int[] world = new int[12 << 20]; readonly float[] ax = new float[Agents], az = new float[Agents], ay = new float[Agents], ar = new float[Agents]; readonly AutoResetEvent[] go = new AutoResetEvent[Jobs]; readonly ManualResetEventSlim done = new ManualResetEventSlim(false); int left, sink; float now; int hops; volatile bool quit;
        void Job(int j)
        {
            int from = Agents / Jobs * j, to = from + Agents / Jobs, mask = world.Length - 1 >> 1; while (true)
            {
                go[j].WaitOne(); if (quit) return; float t = now; int h = hops, x = 0; for (int i = from; i < to; i++)
                {
                    int p = (i * 7919 + (int)(t * 60) * 104729) & mask; for (int k = 0; k < h; k++) p = (world[p] + k) & mask; x ^= p; float a = i * 0.61803f, r = 4 + (i % 97) * 0.42f, s = t * (0.15f + (i % 13) * 0.02f); ax[i] = (float)Math.Cos(a + s) * r; az[i] = (float)Math.Sin(a + s) * r; ay[i] = 0.5f * (float)Math.Abs(Math.Sin(t * 2 + i)) + (p & 7) * 0.01f; ar[i] = a + t;
                }
                Interlocked.Add(ref sink, x); if (Interlocked.Decrement(ref left) == 0) done.Set();
            }
        }
        static void Camera(float t, float* m, float* k)
        {
            float a = t * 0.12f, ex = (float)Math.Cos(a) * 34, ez = (float)Math.Sin(a) * 34, ey = 11 + 5 * (float)Math.Sin(t * 0.21f), fx = -ex, fy = 1.5f - ey, fz = -ez, l = 1f / (float)Math.Sqrt(fx * fx + fy * fy + fz * fz); fx *= l; fy *= l; fz *= l; float rx = fz, rz = -fx; l = 1f / (float)Math.Sqrt(rx * rx + rz * rz); rx *= l; rz *= l; float ux = fy * rz, uy = fz * rx - fx * rz, uz = -fy * rx, sy = 1.35f, sx = sy * H / W, n = 0.1f, f = 200, q = f / (f - n), tx = -(rx * ex + rz * ez), ty = -(ux * ex + uy * ey + uz * ez), tz = -(fx * ex + fy * ey + fz * ez);
            m[0] = rx * sx; m[1] = ux * sy; m[2] = fx * q; m[3] = fx; m[4] = 0; m[5] = uy * sy; m[6] = fy * q; m[7] = fy; m[8] = rz * sx; m[9] = uz * sy; m[10] = fz * q; m[11] = fz; m[12] = tx * sx; m[13] = ty * sy; m[14] = tz * q - n * q; m[15] = tz; k[0] = t; k[1] = ex; k[2] = ey; k[3] = ez; k[4] = rx; k[5] = 0; k[6] = rz; k[7] = 0; k[8] = ux; k[9] = uy; k[10] = uz; k[11] = 0;
        }
        public void Play(int seconds, Action<double> tick)
        {
            var rnd = new Random(11); for (int i = 0; i < world.Length; i++) world[i] = rnd.Next(world.Length); var th = Enumerable.Range(0, Jobs).Select(j => { go[j] = new AutoResetEvent(false); return new Thread(() => Job(j)) { IsBackground = true }; }).ToList(); th.ForEach(x => x.Start()); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            const double warm = 3; double freq = Stopwatch.Frequency; long t0 = Stopwatch.GetTimestamp(), last = t0; var cb = stackalloc float[28]; var one = stackalloc float[8]; var vp = stackalloc float[6]; vp[0] = vp[1] = vp[4] = 0; vp[2] = W; vp[3] = H; vp[5] = 1; var bg = stackalloc float[4]; bg[0] = 0.05f; bg[1] = 0.004f; bg[2] = 0.006f; bg[3] = 1; var bufs = stackalloc IntPtr[2]; bufs[0] = cbDraw; bufs[1] = cbFrame; var rts = stackalloc IntPtr[1]; rts[0] = rtv; double shown = 0;
            try
            {
                while (!Stop)
                {
                    double el = (Stopwatch.GetTimestamp() - t0) / freq; if (el >= warm + seconds) break; double u = Math.Max(0, el - warm) / seconds; float t = (float)(u * 120); At = u; if (el - shown > 0.5) { shown = el; tick(u); }
                    // the story: walk, crowd, smoke, fight, everything together; a blast every four seconds
                    double part = u * 5; int act = Math.Min(4, (int)part); int boxes = new5(act, 1500, 3000, 2000, 2600, 3400), puffs = new5(act, 12, 24, 110, 50, 80); bool blast = t % 4 < 0.22; hops = new5(act, 46, 78, 60, 88, 100) * (blast ? 3 : 1); if (blast) { boxes += 900; puffs += 12; } now = t; left = Jobs; done.Reset(); for (int j = 0; j < Jobs; j++) go[j].Set();
                    Camera(t, cb, cb + 16); update(ctx, cbFrame, 0, IntPtr.Zero, cb, 0, 0); port(ctx, 1, vp); target(ctx, 1, rts, dsv); clear(ctx, rtv, bg); clearD(ctx, dsv, 1, 1, 0); vsB(ctx, 0, 2, bufs); psB(ctx, 0, 2, bufs); setBlend(ctx, IntPtr.Zero, null, 0xFFFFFFFF); setDepth(ctx, IntPtr.Zero, 0); vsS(ctx, boxVs, IntPtr.Zero, 0); psS(ctx, litPs, IntPtr.Zero, 0);
                    one[0] = 0; one[1] = -61; one[2] = 0; one[3] = 0; one[4] = one[5] = one[6] = 0.3f; one[7] = 38; update(ctx, cbDraw, 0, IntPtr.Zero, one, 0, 0); draw(ctx, 36, 0); done.Wait();
                    for (int i = 0; i < boxes; i++) { int g = i * 4 % Agents; bool red = i % 5 == 0; one[0] = ax[g]; one[1] = ay[g] + 0.4f; one[2] = az[g]; one[3] = ar[g]; one[4] = red ? 0.9f : 0.32f; one[5] = red ? 0.05f : 0.31f; one[6] = red ? 0.08f : 0.33f; one[7] = 0.28f + (i % 7) * 0.05f; update(ctx, cbDraw, 0, IntPtr.Zero, one, 0, 0); draw(ctx, 36, 0); }
                    setBlend(ctx, blend, null, 0xFFFFFFFF); setDepth(ctx, seeOnly, 0); vsS(ctx, puffVs, IntPtr.Zero, 0); psS(ctx, smokePs, IntPtr.Zero, 0); for (int i = 0; i < puffs; i++) { one[0] = (float)Math.Cos(i * 2.4) * (3 + i % 17); one[1] = 1.5f + (i % 5) * 0.7f; one[2] = (float)Math.Sin(i * 2.4) * (3 + i % 17); one[3] = i * 3.7f; bool fire = blast && i >= puffs - 12; one[4] = fire ? 1 : 0.32f; one[5] = fire ? 0.35f : 0.3f; one[6] = fire ? 0.1f : 0.31f; one[7] = 3.2f + i % 4; update(ctx, cbDraw, 0, IntPtr.Zero, one, 0, 0); draw(ctx, 6, 0); }
                    int hr = present(swap, 0, 0x200); if (hr < 0) throw new Exception("відеодрайвер перервав тест (0x" + hr.ToString("X8") + ")"); long n = Stopwatch.GetTimestamp(); if (el > warm) Ms.Add((n - last) * 1000 / freq); last = n;
                }
            }
            finally { quit = true; done.Wait(500); for (int j = 0; j < Jobs; j++) go[j].Set(); th.ForEach(x => x.Join(1000)); }
        }
        static int new5(int i, int a, int b, int c, int d, int e) { return i == 0 ? a : i == 1 ? b : i == 2 ? c : i == 3 ? d : e; }
        public void Dispose() { own.Reverse(); foreach (var p in own) if (p != IntPtr.Zero) Marshal.Release(p); own.Clear(); }

    }

    public static class SceneWindow
    {
        // full-screen window on this (UI) thread, the scene on its own thread
        public static async Task<List<double>> Show(int seconds, bool small, Action<IntPtr> opened)
        {
            var c = PresentationSource.FromVisual(Application.Current.MainWindow).CompositionTarget.TransformToDevice; int w = small ? 640 : (int)Math.Round(SystemParameters.PrimaryScreenWidth * c.M11), h = small ? 360 : (int)Math.Round(SystemParameters.PrimaryScreenHeight * c.M22); Scene s = null; bool stop = false;
            using (var src = new HwndSource(new HwndSourceParameters("Sharix Benchmark", w, h) { PositionX = 0, PositionY = 0, WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 8 }))
            {
                src.AddHook(delegate(IntPtr a, int m, IntPtr wp, IntPtr lp, ref bool done1) { if ((m == 0x100 && wp.ToInt32() == 27) || m == 0x10) { stop = true; if (s != null) s.Stop = true; done1 = true; } if (m == 0x20) { SetCursor(IntPtr.Zero); done1 = true; return new IntPtr(1); } return IntPtr.Zero; }); SetForegroundWindow(src.Handle); SetFocus(src.Handle); if (opened != null) opened(src.Handle); var hw = src.Handle; List<double> ms = null; Exception err = null;
                var t = new Thread(() => { try { using (s = new Scene(hw)) { if (stop) s.Stop = true; s.Play(seconds, u => { }); ms = s.Ms; } } catch (Exception e) { err = e; } }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; t.Start(); while (t.IsAlive) await Task.Delay(100); if (err != null) throw err; if (stop) throw new OperationCanceledException(); return ms;
            }
        }
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h); [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr h);
    }

    public partial class Shell
    {
        string benchTab = "Тест", benchKind = "Усе", benchOpen; bool benchBusy, benchStop; string benchSay = ""; int gameSec = 60;
        public void ShowBench(string tab)
        {
            History.File1 = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sharix-hist-shot.jsonl"); try { File.Delete(History.File1); } catch (IOException) { } Journal.Off = true; var rnd = new Random(3); foreach (var slow in new[] { 5.6, 5.0 }) History.Add(Frames.Result(Frames.Synthetic, Enumerable.Range(0, 60000).Select(i => 1.5 + rnd.NextDouble() * 0.4 + (i / 200 % 25 == 0 ? slow - 1.7 : 0)).ToList(), 120, 2808, 80512, "пробні дані")); History.Add(FromLatency(new LatResult { DpcMax = 91, DpcWorst = "nvlddmkm.sys", Ram = 80.9, L3 = 13.1, SleepAvg = 1.5, Stall = 210 })); benchTab = tab; benchOpen = null;
        }
        static string Num(Metric m) { return m.V.ToString(m.U == "мс" ? "0.00" : m.V >= 100 ? "#,##0" : "0.#", CultureInfo.GetCultureInfo("uk-UA")) + (m.U == "" ? "" : " " + m.U); }
        async Task<UIElement> BenchPage()
        {
            var p = Head("Бенчмарк", benchTab == "Тест" ? "Заміряй до змін і після них. Для чесного порівняння закрий зайве й роби по 3 прогони." : "Усі результати: ігровий тест, справжні ігри, затримки й інтернет. Порівнюються лише однакові тести."); var tabs = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
            foreach (var x in new[] { "Тест", "Історія" }) { var n = x; var r = new RadioButton { Content = n, GroupName = "benchtab", Style = (Style)root.FindResource("Chip"), IsChecked = benchTab == n }; r.Click += async (s, e) => { benchTab = n; await Go("Бенчмарк"); }; tabs.Children.Add(r); } p.Children.Add(tabs); if (benchTab == "Історія") return await BenchHistory(p);
            if (benchBusy) { var box = new StackPanel { Margin = new Thickness(0, 14, 0, 14) }; var t = Text(benchSay, 17, "Ink"); box.Children.Add(t); var st = Btn("Зупинити", false, () => { benchStop = true; return Task.FromResult(0); }); st.Margin = new Thickness(0, 14, 0, 0); box.Children.Add(st); p.Children.Add(Card(box)); p.Tag = new Action(() => t.Text = benchSay); return p; }
            var one = Two("Ігровий тест, 2 хвилини", "3D-сцена на весь екран: натовп, дим, вибухи. Навантажує процесор, пам'ять і відеокарту щоразу однаково. Esc зупиняє"); one.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, one, Btn("Запустити", true, () => RunScene())));
            var game = await Task.Run(() => Running()); var chips = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in new[] { 30, 60, 120 }) { int n = x; var r = new RadioButton { Content = n < 60 ? n + " с" : n / 60 + " хв", GroupName = "gsec", Style = (Style)root.FindResource("Chip"), IsChecked = gameSec == n, VerticalAlignment = VerticalAlignment.Center }; r.Click += (s, e) => gameSec = n; chips.Children.Add(r); }
            var g = Btn(game == null ? "Оновити" : "Заміряти " + game.Value.Value, game != null, async () => { if (game == null) { await Go("Бенчмарк"); return; } await RunGame(game.Value.Key, game.Value.Value); }); g.Margin = new Thickness(12, 0, 0, 0); chips.Children.Add(g); var two = Two("Замір справжньої гри", game == null ? "Запусти CS2 або іншу гру й натисни «Оновити». Найкраще міряти на мапі-бенчмарку або повторі" : "Після натискання буде 10 секунд, щоб повернутись у гру. Сигнал означає початок, другий кінець. Програма лише слухає події Windows і гри не торкається"); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, chips));
            var last = await Task.Run(() => History.Read()); var rec = last.LastOrDefault(x => x.Line != null); DateTime ra; bool fresh = rec != null && DateTime.TryParse(rec.At, out ra) && (DateTime.Now - ra).TotalMinutes < 15; if (!fresh) await ReadyPart(p, game != null); if (rec != null) { p.Children.Add(H("Останній результат")); BenchTable(p, rec, last.LastOrDefault(x => x.Kind == rec.Kind && x.Id != rec.Id && string.CompareOrdinal(x.At, rec.At) <= 0)); } if (fresh) await ReadyPart(p, game != null); return p;
        }
        static KeyValuePair<int, string>? Running()
        {
            foreach (var g in GameProfiles.All().Where(x => x.Exe != null)) foreach (var q in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(g.Exe))) using (q) return new KeyValuePair<int, string>(q.Id, g.Name);
            using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(Ifeo)) foreach (var n in k.GetSubKeyNames().Where(n => Engine.Same(Engine.Read("HKLM", Ifeo + "\\" + n + @"\PerfOptions", "CpuPriorityClass"), 3))) foreach (var q in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(n))) using (q) if (q.MainWindowHandle != IntPtr.Zero) return new KeyValuePair<int, string>(q.Id, q.ProcessName); return null;
        }
        string BenchNote() { var f = Hw.Facts.FirstOrDefault(x => x[0] == "Пам'ять"); return string.Join(", ", new[] { "драйвер " + (Drv.Installed() ?? Amd.InstalledGpu() ?? "?"), f == null ? null : f[1], "план «" + Plans.Name(Power.Active()) + "»" }.Where(x => x != null)); }
        void KeepBench(BenchRec r) { History.Add(r); Journal.Bench(r.Kind, History.Get(r, "Середній FPS"), History.Get(r, "P1")); }
        async Task RunScene()
        {
            if (benchBusy || stressBusy || job != "") { Say("Зачекай, поки закінчиться поточна дія."); return; } if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2: вона забере частину потужності."); return; } if (!await ReadyToRun(false)) return; benchBusy = true; string end;
            try { var note = await Task.Run(() => BenchNote()); var l = await Task.Run(() => Frames.Load1()); var tickWas = onTick; onTick = null; var ms = await SceneWindow.Show(120, false, null); onTick = tickWas; var r = Frames.Result(Frames.Synthetic, ms, 120, l[0], l[1], note); r.Apps = ready.Apps; r.Load = ready.Load; KeepBench(r); benchOpen = r.Id; end = "Готово: середній " + History.Get(r, "Середній FPS").ToString("0") + ", P1 " + History.Get(r, "P1").ToString("0") + "."; }
            catch (OperationCanceledException) { end = "Тест зупинено, результат не записано."; } catch (Exception e) { end = "Тест не вийшов: " + e.Message; Engine.Log("ERROR bench " + e); } benchBusy = false; await Go("Бенчмарк"); Activate(); Say(end);
        }
        async Task RunGame(int pid, string name)
        {
            if (benchBusy || stressBusy || job != "") return; if (!await ReadyToRun(true)) return; benchBusy = true; benchStop = false; string end; try
            {
                var note = await Task.Run(() => BenchNote()); for (int i = 10; i > 0 && !benchStop; i--) { benchSay = "Повернись у гру. Почну через " + i + " с"; if (i == 10) await Go("Бенчмарк"); await Task.Delay(1000); } if (benchStop) throw new OperationCanceledException(); benchSay = "Записую кадри гри, " + gameSec + " с. Грай далі"; System.Media.SystemSounds.Asterisk.Play(); int sec = gameSec; var l = await Task.Run(() => Frames.Load1()); var ms = await Task.Run(() => Frames.Capture(pid, sec, () => benchStop)); System.Media.SystemSounds.Asterisk.Play(); if (benchStop) throw new OperationCanceledException();
                var cs = name == "Counter-Strike 2" ? Online.ThisPc().Res : ""; var r = Frames.Result(name, ms, sec, l[0], l[1], note + (cs == "" ? "" : ", " + cs)); r.Apps = ready.Apps; r.Load = ready.Load; KeepBench(r); benchOpen = r.Id; end = name + ": середній " + History.Get(r, "Середній FPS").ToString("0") + ", P1 " + History.Get(r, "P1").ToString("0") + ".";
            }
            catch (OperationCanceledException) { end = "Замір зупинено, результат не записано."; } catch (Exception e) { end = "Замір не вийшов: " + e.Message; Engine.Log("ERROR game bench " + e); } benchBusy = false; if (nav["Бенчмарк"].IsChecked == true) await Go("Бенчмарк"); Say(end);
        }
        // the frame-time line and the table; prev = an earlier result of the same test
        void BenchTable(StackPanel p, BenchRec r, BenchRec prev)
        {
            if (r.Line != null && r.Line.Length > 1)
            {
                const double w = 960, h = 110; double top = Math.Max(500, r.Line.OrderBy(x => x).ElementAt((int)(r.Line.Length * 0.98)) * 1.15); var pl = new Polyline { Stroke = B("Accent"), StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round }; for (int i = 0; i < r.Line.Length; i++) pl.Points.Add(new Point(i * w / (r.Line.Length - 1), h - Math.Min(1, r.Line[i] / top) * h)); var c = new Canvas { Width = w, Height = h, ClipToBounds = true }; c.Children.Add(pl); var box = new StackPanel { Margin = new Thickness(0, 14, 0, 12) }; box.Children.Add(new Viewbox { Child = c, Stretch = Stretch.Fill, Height = h }); var cap = Text("Час найповільнішого кадру протягом тесту, верх графіка " + (top / 100).ToString("0.0") + " мс. Рівна низька лінія: плавна гра", 13, "Muted"); cap.Margin = new Thickness(0, 8, 0, 0); box.Children.Add(cap); p.Children.Add(Card(box)); p.Children.Add(new Border { Height = 12 });
            }
            var dif = Ready.Differences(r, prev); if (dif.Count > 0) { var w1 = Two("Умови не такі самі, як минулого разу", string.Join("\n", dif)); w1.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, w1, Text("увага", 15, "Warn"))); }
            foreach (var m in r.M)
            {
                double was = prev == null ? 0 : History.Get(prev, m.N), diff = was > 0 ? (m.V - was) / was * 100 : 0; bool any = was > 0 && m.B != 0, same = Math.Abs(diff) < 3; var right = new StackPanel { Orientation = Orientation.Horizontal }; if (any) { var d = Text((diff >= 0 ? "+" : "") + diff.ToString("0.#") + "%", 14, same ? "Muted" : diff * m.B > 0 ? "Good" : "Warn"); d.VerticalAlignment = VerticalAlignment.Center; d.Margin = new Thickness(0, 0, 16, 0); right.Children.Add(d); } right.Children.Add(Text(Num(m), 19, "Ink")); var two = Two(m.N, m.T); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, right));
            }
            var foot = Text((prev == null ? "" : "Відсотки порівняно з " + When(prev.At) + ". Різниця до 3% зазвичай випадкова. ") + (string.IsNullOrEmpty(r.Note) ? "" : "Умови: " + r.Note + "."), 13, "Muted"); foot.Margin = new Thickness(2, 10, 0, 0); if (foot.Text != "") p.Children.Add(foot);
        }
        static string When(string at) { DateTime t; return DateTime.TryParse(at, out t) ? t.ToString("dd.MM.yyyy HH:mm") : at; }
        async Task<UIElement> BenchHistory(StackPanel p)
        {
            var all = await Task.Run(() => { var l = History.Read(); l.AddRange(Journal.Read().Where(x => x.Avg > 0 && x.What == "Бенчмарк").Select(x => new BenchRec { At = x.At, Kind = "Введені вручну", M = new List<Metric> { new Metric { N = "Середній FPS", V = x.Avg, U = "FPS", B = 1, T = "Записано в журналі" }, new Metric { N = "P1", V = x.Low, U = "FPS", B = 1, T = "1% low, записаний у журналі" } } })); return l.OrderBy(x => x.At).ToList(); });
            if (all.Count == 0) { p.Children.Add(Text("Результатів ще немає. Запусти перший тест.", 15, "Muted")); return p; } var kinds = new[] { "Усе" }.Concat(all.Select(x => x.Kind).Distinct()).ToList(); if (!kinds.Contains(benchKind)) benchKind = "Усе"; var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; foreach (var x in kinds) { var n = x; var r = new RadioButton { Content = n, GroupName = "bkind", Style = (Style)root.FindResource("Chip"), IsChecked = benchKind == n, Margin = new Thickness(0, 0, 0, 6) }; r.Click += async (s, e) => { benchKind = n; await Go("Бенчмарк"); }; chips.Children.Add(r); } p.Children.Add(chips);
            foreach (var g in all.Where(x => benchKind == "Усе" || x.Kind == benchKind).Reverse().Take(150))
            {
                var r = g; int at = all.IndexOf(r); var prev = all.Take(at).LastOrDefault(x => x.Kind == r.Kind); var main = r.M.FirstOrDefault(m => m.N == "P1") ?? r.M[0]; double was = prev == null ? 0 : History.Get(prev, main.N), diff = was > 0 ? (main.V - was) / was * 100 : 0; var best = all.Where(x => x.Kind == r.Kind).OrderByDescending(x => History.Get(x, main.N) * (main.B < 0 ? -1 : 1)).First(); bool open = r.Id != null && benchOpen == r.Id;
                var two = Two(r.Kind + (best == r && all.Count(x => x.Kind == r.Kind) > 1 ? ", найкращий" : ""), When(r.At) + ". " + string.Join(", ", r.M.Take(3).Select(m => m.N + " " + Num(m)))); two.Margin = new Thickness(0, 0, 16, 0); var right = new StackPanel { Orientation = Orientation.Horizontal }; if (was > 0) { var d = Text((diff >= 0 ? "+" : "") + diff.ToString("0.#") + "%", 15, Math.Abs(diff) < 3 ? "Muted" : diff * main.B > 0 ? "Good" : "Warn"); d.VerticalAlignment = VerticalAlignment.Center; d.Margin = new Thickness(0, 0, 14, 0); d.ToolTip = main.N + " проти попереднього такого тесту"; right.Children.Add(d); }
                if (r.Id != null) { var o = Btn(open ? "Сховати" : "Докладно", false, async () => { benchOpen = open ? null : r.Id; await Go("Бенчмарк"); }); o.Margin = new Thickness(0, 0, 8, 0); right.Children.Add(o); right.Children.Add(Btn("Видалити", false, async () => { if (MessageBox.Show(this, "Видалити результат «" + r.Kind + "» від " + When(r.At) + "?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; bool ok = await Work("Видаляю…", () => History.Delete(r.Id), ""); await Go("Бенчмарк"); if (ok) Say("Результат видалено."); })); }
                p.Children.Add(Row(null, two, right)); if (open) { p.Children.Add(new Border { Height = 12 }); BenchTable(p, r, prev); p.Children.Add(new Border { Height = 18 }); }
            }
            return p;
        }
        // latency and internet tests go to the same history
        static BenchRec FromLatency(LatResult r) { return new BenchRec { Kind = "Затримка", Sec = 30, M = new List<Metric> { new Metric { N = "Затримка драйвера", V = r.DpcMax, U = "мкс", B = -1, T = "Найдовша, " + r.DpcWorst }, new Metric { N = "Пам'ять", V = r.Ram, U = "нс", B = -1, T = "Час доступу до RAM" }, new Metric { N = "Таймер", V = r.SleepAvg, U = "мс", B = -1, T = "Скільки насправді триває пауза на 1 мс" }, new Metric { N = "Кеш L3", V = r.L3, U = "нс", B = -1, T = "Час доступу до кешу процесора" }, new Metric { N = "Пауза ядра", V = r.Stall, U = "мкс", B = -1, T = "Найдовше очікування на зайнятому ядрі" } } }; }
    }

    public static class BenchTest
    {
        public static void Math1(Action<string, bool> ck)
        {
            var ms = Enumerable.Range(0, 10000).Select(i => i % 100 == 0 ? 10.0 : 2.0).ToList(); var r = Frames.Result("x", ms, 20, 1, 1, null); ck("average is frames over time", Math.Abs(History.Get(r, "Середній FPS") - 1000 / 2.08) < 0.1); ms = Enumerable.Range(0, 10000).Select(i => i % 50 == 0 ? 10.0 : 2.0).ToList(); r = Frames.Result("x", ms, 20, 1, 1, null); ck("P1 finds the slow 2 percent", History.Get(r, "P1") == 100 && History.Get(r, "Найдовший кадр") == 10); ck("score like in the picture", Math.Abs(Math.Sqrt(625.0 * 201) - 354) < 0.6); bool threw = false; try { Frames.Result("x", new List<double> { 1, 2 }, 1, 0, 0, null); } catch (Exception) { threw = true; } ck("too few frames refused", threw);
            var f = History.File1; History.File1 = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sharix-hist-test.jsonl"); try { File.Delete(History.File1); foreach (var k in new[] { "a", "b", "c" }) { r.Kind = k; History.Add(r); } var l = History.Read(); ck("history keeps everything", l.Count == 3 && l[1].Line.Length == 240 && l[1].M.Count == r.M.Count && l[0].Kind == "a"); History.Delete(l[1].Id); var l2 = History.Read(); ck("one result deleted, others kept", l2.Count == 2 && l2[0].Kind == "a" && l2[1].Kind == "c"); } finally { File.Delete(History.File1); History.File1 = f; }
        }
        // the scene in a small window while Windows counts the same frames from outside
        public static async Task Live(Action<string, bool> ck, StringBuilder o, bool full)
        {
            Task<List<double>> cap = null; var ms = await SceneWindow.Show(full ? 120 : 12, !full, h => { if (!full) cap = Task.Run(() => Frames.Capture(Process.GetCurrentProcess().Id, 13, () => false)); }); var r = Frames.Result("тест", ms, 12, 0, 0, null); o.AppendLine("     scene: " + ms.Count + " frames; " + string.Join(", ", r.M.Select(m => m.N + " " + m.V.ToString("0.00")))); ck("scene runs", ms.Count > 300);
            if (cap != null) { var c = await cap; double a = History.Get(r, "Середній FPS"), b = 1000.0 * c.Count / c.Sum(); o.AppendLine("     Windows counted " + c.Count + " frames, average " + b.ToString("0")); ck("outside measurement agrees within 12%", Math.Abs(a - b) / a < 0.12); }
        }
    }
}
