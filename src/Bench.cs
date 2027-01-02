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
        // P1 and P0.1 are the names in the saved history; people see the same words as in the rating
        public static string Shown(string n) { return n == "P1" ? "1% low" : n == "P0.1" ? "0.1% low" : n; }
        public const string Synthetic = "Ігровий тест 3";
        // the picture has the size CS2 uses on this PC, so a weak video card meets the same number of pixels
        public static int[] Size() { try { var t = File.ReadAllText(Scale.VideoFile()); int w = int.Parse(Scale.Value(t, "defaultres")), h = int.Parse(Scale.Value(t, "defaultresheight")); if (w >= 640 && h >= 480 && w <= 7680 && h <= 4320) return new[] { w, h }; } catch (Exception) { } return new[] { 1920, 1080 }; }
        static string BaseFile { get { return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Engine.LogFile), "benchmark-before.txt"); } }
        // the result marked as "before", one for every kind of test
        public static Dictionary<string, string> Before() { var d = new Dictionary<string, string>(); try { if (File.Exists(BaseFile)) foreach (var l in File.ReadAllLines(BaseFile)) { int i = l.IndexOf('|'); if (i > 0) d[l.Substring(i + 1)] = l.Substring(0, i); } } catch (IOException) { } return d; }
        public static void SetBefore(string kind, string id) { var d = Before(); if (id == null) d.Remove(kind); else d[kind] = id; File.WriteAllLines(BaseFile, d.Select(x => x.Value + "|" + x.Key)); }
        public static BenchRec Compare(List<BenchRec> all, BenchRec r, Dictionary<string, string> before) { string id; if (before.TryGetValue(r.Kind, out id) && id != r.Id) { var b = all.FirstOrDefault(x => x.Id == id); if (b != null) return b; } return all.LastOrDefault(x => x.Kind == r.Kind && x.Id != r.Id && string.CompareOrdinal(x.At, r.At) <= 0); }
        // 1 better, -1 worse, 0 within the usual scatter; the smoothness counts first
        public static int Verdict(BenchRec now, BenchRec old) { double p = History.Get(old, "P1"), a = History.Get(old, "Середній FPS"); if (p <= 0 || a <= 0) return 0; double dp = (History.Get(now, "P1") - p) / p * 100, da = (History.Get(now, "Середній FPS") - a) / a * 100; if (dp >= 3 && da > -3) return 1; if (dp <= -3 && da < 3) return -1; if (Math.Abs(dp) < 3) return da >= 3 ? 1 : da <= -3 ? -1 : 0; return dp > 0 ? 1 : -1; }
        // ms per frame -> the usual numbers; P1 is the frame rate at the 99th percentile of frame time
        public static BenchRec Result(string kind, List<double> ms, double sec, int threads, int handles, string note)
        {
            if (ms.Count < 100) throw new Exception("замало кадрів для результату"); var s = ms.OrderBy(x => x).ToArray(); Func<double, double> p = q => s[Math.Min(s.Length - 1, (int)Math.Ceiling(q * s.Length) - 1)]; double avg = 1000.0 * ms.Count / ms.Sum(), p99 = p(0.99), p999 = p(0.999), jump = 0; for (int i = 1; i < ms.Count; i++) jump += Math.Abs(ms[i] - ms[i - 1]); jump /= ms.Count - 1;
            var m = new List<Metric> {
                new Metric { N = "Середній FPS", V = avg, U = "FPS", B = 1, T = "Середня частота кадрів за тест" }, new Metric { N = "P1", V = 1000 / p99, U = "FPS", B = 1, T = "99% кадрів були швидші за це. Головний показник плавності" }, new Metric { N = "P0.1", V = 1000 / p999, U = "FPS", B = 1, T = "Рідкісні, найважчі просідання" },
                new Metric { N = "Час кадру P99", V = p99, U = "мс", B = -1, T = "99% кадрів готові за цей час" }, new Metric { N = "Різниця сусідніх кадрів", V = jump, U = "мс", B = -1, T = "Менше: картинка йде рівніше" }, new Metric { N = "Найдовший кадр", V = s[s.Length - 1], U = "мс", B = -1, T = "Один найгірший ривок за весь тест" },
                new Metric { N = "Оцінка", V = Math.Sqrt(avg * 1000 / p99), U = "", B = 1, T = "Корінь із середнього FPS × 1% low" } };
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
cbuffer D : register(b0) { float4 p; float4 c; float4 z; } cbuffer F : register(b1) { row_major float4x4 vp; float4 k; float4 rt; float4 up; float4 fl; }
static const float2 Q[6] = { float2(-1,-1), float2(-1,1), float2(1,1), float2(-1,-1), float2(1,1), float2(1,-1) };
struct V { float4 h : SV_Position; float3 w : TEXCOORD0; float3 n : TEXCOORD1; float3 o : TEXCOORD2; };
V box(uint i : SV_VertexID) { uint f = i / 6; float2 a = Q[i % 6]; float s = (f & 1) ? 1 : -1; float3 n, o; if (f < 2) { n = float3(s,0,0); o = float3(s,a); } else if (f < 4) { n = float3(0,s,0); o = float3(a.x,s,a.y); } else { n = float3(0,0,s); o = float3(a,s); }
  float cs = cos(p.w), sn = sin(p.w); V v; v.o = o; o *= z.xyz; o.xz = float2(o.x*cs + o.z*sn, -o.x*sn + o.z*cs); n.xz = float2(n.x*cs + n.z*sn, -n.x*sn + n.z*cs); v.w = p.xyz + o; v.n = n; v.h = mul(float4(v.w,1), vp); return v; }
float N(float2 x) { float2 i = floor(x), f = frac(x); f = f*f*(3-2*f); float4 h = frac(sin(float4(dot(i,float2(127.1,311.7)), dot(i+float2(1,0),float2(127.1,311.7)), dot(i+float2(0,1),float2(127.1,311.7)), dot(i+1,float2(127.1,311.7)))) * 43758.5); return lerp(lerp(h.x,h.y,f.x), lerp(h.z,h.w,f.x), f.y); }
float M(float2 q) { float s = 0, a = .5; [loop] for (uint i = 0; i < 4; i++) { s += a * N(q); q = q * 2.03 + 7.1; a *= .5; } return s; }
float4 lit(V v) : SV_Target { float3 n = normalize(v.n); float2 q = abs(n.x) > .5 ? v.w.zy : abs(n.y) > .5 ? v.w.xz : v.w.xy; float m = M(q * 1.3), g = M(q * 9); float3 b = c.rgb; int t = (int)c.w;
  if (t == 1) b *= .78 + .3 * m + .1 * g; else if (t == 2) { float2 r = q * float2(1.6, 3.6); r.x += .5 * (int(floor(r.y)) & 1); float2 e = frac(r); float l = step(.05, e.x) * step(.09, e.y); b *= (.62 + .3 * N(floor(r) * 3.7) + .25 * g) * lerp(.62, 1, l); } else if (t == 3) { float2 e = abs(abs(n.x) > .5 ? v.o.zy : abs(n.y) > .5 ? v.o.xz : v.o.xy); float rim = step(.8, max(e.x, e.y)); b *= (.7 + .35 * M(q * float2(2, 16))) * lerp(.86, 1.15, rim) * (rim > 0 ? 1 : step(.06, frac(q.y * 3)) * .3 + .7); } else if (t == 4) { b *= .74 + .3 * m + .16 * g; b *= 1 - .2 * step(.975, frac(q.x * .5)) - .2 * step(.975, frac(q.y * .5)); }
  if (t == 5) return float4(b, 1); float3 sun = normalize(float3(.5,.78,.36)); float day = saturate(dot(n, sun)); float3 L = float3(.36,.42,.52) * (.62 + .38 * n.y) + float3(1.15,1.0,.8) * day; L *= abs(n.y) > .5 ? 1 : saturate(.5 + v.w.y * .28);
  [loop] for (uint i = 0; i < 9; i++) { float a = i * .698; float3 d = float3(cos(a) * 38, 6, sin(a) * 38) - v.w; float e = dot(d,d); L += saturate(dot(n, d / sqrt(e))) * float3(1,.85,.6) * 3.2 / (e + 30); } { float3 d = fl.xyz - v.w; float e = dot(d,d); L += fl.w * (saturate(dot(n, d / sqrt(e + .01))) + .2) * float3(1,.72,.35) * 14 / (e + 2); }
  float dist = length(v.w - k.yzw); return float4(lerp(float3(.72,.74,.72), b * L, exp(-dist * .0085)), 1); }
struct S { float4 h : SV_Position; float2 u : TEXCOORD0; };
S puff(uint i : SV_VertexID) { float2 a = Q[i]; S v; v.u = a; v.h = mul(float4(p.xyz + (rt.xyz * a.x + up.xyz * a.y) * z.x, 1), vp); return v; }
float4 smoke(S v) : SV_Target { float r = dot(v.u,v.u); clip(1 - r); float s = M(v.u * 1.7 + p.w + k.x * (c.w > 1.5 ? 1.6 : .12)); float a = saturate(s * 1.7 * (1 - r)); return c.w > 1.5 ? float4(c.rgb * (.6 + 1.6 * s), a * z.y) : float4(c.rgb * (.68 + .5 * s) * (.8 + .2 * v.u.y), a * z.y); }";
        readonly List<IntPtr> own = new List<IntPtr>(); IntPtr dev, ctx, swap, rtv, dsv, boxVs, litPs, puffVs, smokePs, cbDraw, cbFrame, blend, raster, seeOnly; public readonly List<double> Ms = new List<double>(400000); public volatile bool Stop; public double At;
        DPresent present; DSetB vsB, psB; DSetS vsS, psS; DDraw draw; DTarget target; DPort port; DUpdate update; DClear clear; DClearD clearD; DBlend setBlend; DDepth setDepth; public static int W = 1920, H = 1080; const int Agents = 6000, Jobs = 6;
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
            boxVs = Shader("box", "vs_5_0", 12); puffVs = Shader("puff", "vs_5_0", 12); litPs = Shader("lit", "ps_5_0", 15); smokePs = Shader("smoke", "ps_5_0", 15); cbDraw = Const(48); cbFrame = Const(128);
            var b = stackalloc int[66]; for (int i = 0; i < 66; i++) b[i] = 0; for (int i = 0; i < 8; i++) { int o = 2 + i * 8; b[o] = i == 0 ? 1 : 0; b[o + 1] = 5; b[o + 2] = 6; b[o + 3] = 1; b[o + 4] = 2; b[o + 5] = 1; b[o + 6] = 1; b[o + 7] = 15; } Ok(V<DState>(dev, 20)(dev, b, out blend), "змішування"); Own(blend);
            var r = stackalloc int[10]; for (int i = 0; i < 10; i++) r[i] = 0; r[0] = 3; r[1] = 1; r[6] = 1; Ok(V<DState>(dev, 22)(dev, r, out raster), "растр"); Own(raster);
            var z = stackalloc int[13]; for (int i = 0; i < 13; i++) z[i] = 0; z[0] = 1; z[2] = 2; z[5] = z[6] = z[7] = 1; z[8] = 8; z[9] = z[10] = z[11] = 1; z[12] = 8; Ok(V<DState>(dev, 21)(dev, z, out seeOnly), "глибина диму"); Own(seeOnly); setDepth = V<DDepth>(ctx, 36);
            present = V<DPresent>(swap, 8); vsB = V<DSetB>(ctx, 7); psB = V<DSetB>(ctx, 16); vsS = V<DSetS>(ctx, 11); psS = V<DSetS>(ctx, 9); draw = V<DDraw>(ctx, 13); target = V<DTarget>(ctx, 33); port = V<DPort>(ctx, 44); update = V<DUpdate>(ctx, 48); clear = V<DClear>(ctx, 50); clearD = V<DClearD>(ctx, 53); setBlend = V<DBlend>(ctx, 35); V<DInt>(ctx, 24)(ctx, 4); V<DOne>(ctx, 43)(ctx, raster);
        }

        // ---- game logic: agents on several threads; every step reads scattered memory, as game worlds do
        readonly int[] world = new int[12 << 20]; readonly float[] ax = new float[Agents], az = new float[Agents], ay = new float[Agents], ar = new float[Agents]; readonly AutoResetEvent[] go = new AutoResetEvent[Jobs]; readonly ManualResetEventSlim done = new ManualResetEventSlim(false); int left, sink; float now; long frameNo; int hops; volatile bool quit;
        [StructLayout(LayoutKind.Sequential)] struct Lp { public UIntPtr Mask; public int Kind; public int Pad; public ulong A, B; } [DllImport("kernel32.dll")] static extern bool GetLogicalProcessorInformation([Out] Lp[] b, ref int len); [DllImport("kernel32.dll")] static extern uint SetThreadIdealProcessor(IntPtr h, uint n); [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        // first logical processor of every physical core, the cores with two threads (fast ones) first
        public static int[] CoreList() { try { int len = 0; GetLogicalProcessorInformation(null, ref len); var b = new Lp[len / Marshal.SizeOf(typeof(Lp))]; if (b.Length == 0 || !GetLogicalProcessorInformation(b, ref len)) return new int[0]; return b.Where(x => x.Kind == 0 && x.Mask != UIntPtr.Zero).Select(x => { ulong m = (ulong)x.Mask; int first = 0, n = 0; while ((m >> first & 1) == 0) first++; for (int i = 0; i < 64; i++) n += (int)(m >> i & 1); return new[] { first, n }; }).OrderByDescending(x => x[1]).ThenBy(x => x[0]).Select(x => x[0]).ToArray(); } catch (Exception) { return new int[0]; } }
        public static int Mode = 3; static readonly int[] cores = CoreList(); static void Seat(int n) { if ((Mode & 2) != 0 && cores.Length > Jobs) SetThreadIdealProcessor(GetCurrentThread(), (uint)cores[cores.Length - 1 - n]); }
        void Job(int j)
        {
            Seat(j); bool wide = (Mode & 1) != 0; int size = world.Length; int from = Agents / Jobs * j, to = from + Agents / Jobs, mask = world.Length - 1 >> 1; while (true)
            {
                go[j].WaitOne(); if (quit) return; float t = now; long fr = frameNo; int h = hops, x = 0; for (int i = from; i < to; i++)
                {
                    int p = (int)((i * 7919L + fr * 104729L) % size); if (!wide) p &= mask; if (wide) for (int k = 0; k < h; k++) { p = world[p] + k; if (p >= size) p -= size; } else for (int k = 0; k < h; k++) p = (world[p] + k) & mask; x ^= p; float a = i * 0.61803f, r = 4 + (i % 97) * 0.42f, s = t * (0.15f + (i % 13) * 0.02f); ax[i] = (float)Math.Cos(a + s) * r; az[i] = (float)Math.Sin(a + s) * r; ay[i] = 0.5f * (float)Math.Abs(Math.Sin(t * 2 + i)) + (p & 7) * 0.01f; ar[i] = a + t;
                }
                Interlocked.Add(ref sink, x); if (Interlocked.Decrement(ref left) == 0) done.Set();
            }
        }
        // ---- the map: streets between blocks of houses, built once from the same seed
        const float Step = 26; struct Box1 { public float X, Y, Z, A, R, G, B, K, Sx, Sy, Sz; } readonly List<Box1> map = new List<Box1>(); struct Ev1 { public float From, To, X, Z; public int Kind; } readonly List<Ev1> plan = new List<Ev1>();
        static readonly int[] route = { -2,-2, -1,-2, 0,-2, 0,-1, 1,-1, 1,0, 0,0, 0,1, -1,1, -1,0, -2,0, -2,1, -1,1, 0,1, 1,1, 1,0, 1,-1, 1,-2, 0,-2, 0,-1, -1,-1, -1,0, -2,0, -2,-1 };
        void Add(float x, float y, float z, float a, float r, float g, float b, int k, float sx, float sy, float sz) { map.Add(new Box1 { X = x, Y = y, Z = z, A = a, R = r, G = g, B = b, K = k, Sx = sx, Sy = sy, Sz = sz }); }
        static void Path1(float s, out float x, out float z) { int n = route.Length / 2; s /= Step; int i = (int)Math.Floor(s); float f = s - i; i = ((i % n) + n) % n; int j = (i + 1) % n; x = (route[i * 2] + (route[j * 2] - route[i * 2]) * f + 0.5f) * Step; z = (route[i * 2 + 1] + (route[j * 2 + 1] - route[i * 2 + 1]) * f + 0.5f) * Step; }
        void Build()
        {
            var r = new Random(20); Func<double, double, float> f = (a, b) => (float)(a + r.NextDouble() * (b - a)); Add(0, -0.5f, 0, 0, 0.78f, 0.66f, 0.47f, 4, 120, 0.5f, 120);
            for (int i = -2; i <= 2; i++) for (int j = -2; j <= 2; j++)
                {
                    float x = i * Step, z = j * Step, h = f(2.4, 4.6), w = 8.7f; bool brick = r.Next(3) == 0; float t = f(0.88, 1.06); Add(x, h, z, 0, (brick ? 0.66f : 0.86f) * t, (brick ? 0.45f : 0.73f) * t, (brick ? 0.34f : 0.53f) * t, brick ? 2 : 1, w, h, w); Add(x, h * 2 + 0.18f, z, 0, 0.7f, 0.6f, 0.45f, 1, w + 0.3f, 0.2f, w + 0.3f); Add(x, 0.25f, z, 0, 0.55f, 0.47f, 0.36f, 1, w + 0.12f, 0.3f, w + 0.12f);
                    for (int side = 0; side < 4; side++) for (int n = 0; n < 5; n++)
                        {
                            float a = side * 1.5708f, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), o = (n - 2) * 3.3f, wx = x + ca * w - sa * o, wz = z + sa * w + ca * o; bool door = n == 2; float y = door ? 1.2f : 2.6f, hh = door ? 1.2f : 0.75f, yaw = -a; Add(wx, y, wz, yaw, 0.93f, 0.86f, 0.72f, 1, 0.1f, hh + 0.14f, 0.78f); Add(wx, y, wz, yaw, door ? 0.3f : 0.12f, door ? 0.42f : 0.2f, door ? 0.42f : 0.25f, door ? 3 : 1, 0.14f, hh, 0.62f); if (!door) { Add(wx, y - hh - 0.2f, wz, yaw, 0.8f, 0.7f, 0.55f, 1, 0.26f, 0.07f, 0.9f); Add(wx, y, wz, yaw, 0.85f, 0.78f, 0.62f, 1, 0.17f, hh, 0.04f); } else Add(wx, 2.75f, wz, yaw, 0.62f, 0.22f, 0.16f, 1, 0.7f, 0.05f, 1.1f);
                        }
                    // crates and barrels stand by the walls, the middle of the street stays free
                    for (int n = 0; n < 9; n++) { int side = r.Next(4); float a = side * 1.5708f, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), o = f(-7.5, 7.5), e = w + f(0.8, 1.3), bx = x + ca * e - sa * o, bz = z + sa * e + ca * o, c = f(0.45, 0.72); bool green = r.Next(4) == 0; Add(bx, c, bz, f(-0.3, 0.3), green ? 0.36f : 0.62f, green ? 0.42f : 0.45f, green ? 0.27f : 0.25f, 3, c, c, c); if (r.Next(2) == 0) { float c2 = c * 0.8f; Add(bx + 0.05f, c * 2 + c2, bz, f(-0.6, 0.6), 0.66f, 0.48f, 0.27f, 3, c2, c2, c2); } }
                }
            for (int i = 0; i < 4; i++) { bool ew = i < 2; float o = (i % 2 == 0 ? -1 : 1) * 2.62f * Step; Add(ew ? o : 0, 3.6f, ew ? 0 : o, 0, 0.8f, 0.68f, 0.5f, 2, ew ? 0.6f : 70, 3.6f, ew ? 70 : 0.6f); }
            // smokes, fires, grenades and shootings always at the same moments, ahead of the player
            Action<float, float, int, float> ev = (from, len, kind, ahead) => { float x, z; Path1(from * Speed + ahead, out x, out z); plan.Add(new Ev1 { From = from, To = from + len, Kind = kind, X = x + f(-1.2, 1.2), Z = z + f(-1.2, 1.2) }); };
            for (float t = 5; t < 118; t += f(6.5, 9.5)) ev(t, 13, 0, f(16, 26)); for (float t = 11; t < 118; t += f(11, 16)) ev(t, 6.5f, 1, f(12, 20)); for (float t = 4; t < 118; t += f(3.2, 6.2)) ev(t, 0.3f, 2, f(9, 17)); for (float t = 3; t < 117; t += f(5, 8)) ev(t, f(1.6, 4), 3, f(14, 22));
        }
        const float Speed = 5.2f; float camX, camZ, camA, lightX, lightZ, lightP;
        void Camera(float t, float* m, float* k)
        {
            float s = t * Speed, x, z, x1, z1, x0, z0; Path1(s, out x, out z); Path1(s + 5, out x1, out z1); Path1(s - 1.5f, out x0, out z0); float dx = x1 - x0, dz = z1 - z0; if (Math.Abs(dx) + Math.Abs(dz) < 0.01f) dx = 1; float a = (float)Math.Atan2(dx, dz) + 0.16f * (float)Math.Sin(t * 0.9f) + 0.05f * (float)Math.Sin(t * 3.7f), y = 1.72f + 0.035f * (float)Math.Sin(t * 9); camX = x; camZ = z; camA = a; float fx = (float)Math.Sin(a), fz = (float)Math.Cos(a), rx = fz, rz = -fx, sy = 1.33f, sx = sy * H / W, n = 0.08f, f = 260, q = f / (f - n);
            m[0] = rx * sx; m[1] = 0; m[2] = fx * q; m[3] = fx; m[4] = 0; m[5] = sy; m[6] = 0; m[7] = 0; m[8] = rz * sx; m[9] = 0; m[10] = fz * q; m[11] = fz; m[12] = -(rx * x + rz * z) * sx; m[13] = -y * sy; m[14] = -(fx * x + fz * z) * q - n * q; m[15] = -(fx * x + fz * z); k[0] = t; k[1] = x; k[2] = y; k[3] = z; k[4] = rx; k[5] = 0; k[6] = rz; k[7] = 0; k[8] = 0; k[9] = 1; k[10] = 0; k[11] = 0; k[12] = lightX; k[13] = 1.6f; k[14] = lightZ; k[15] = lightP;
        }
        void Put(float* o, float x, float y, float z, float a, float r, float g, float b, float k, float sx, float sy, float sz) { o[0] = x; o[1] = y; o[2] = z; o[3] = a; o[4] = r; o[5] = g; o[6] = b; o[7] = k; o[8] = sx; o[9] = sy; o[10] = sz; o[11] = 0; update(ctx, cbDraw, 0, IntPtr.Zero, o, 0, 0); }
        // a soldier of seven boxes
        void Man(float* o, float x, float z, float a, float step, bool blue, bool fire)
        {
            float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), l = 0.22f * (float)Math.Sin(step), r = blue ? 0.2f : 0.55f, g = blue ? 0.27f : 0.44f, b = blue ? 0.38f : 0.28f;
            Part(o, x, z, ca, sa, a, -0.13f, 0.42f, l, r * 0.7f, g * 0.7f, b * 0.7f, 0.1f, 0.42f, 0.12f); Part(o, x, z, ca, sa, a, 0.13f, 0.42f, -l, r * 0.7f, g * 0.7f, b * 0.7f, 0.1f, 0.42f, 0.12f); Part(o, x, z, ca, sa, a, 0, 1.15f, 0, r, g, b, 0.25f, 0.32f, 0.15f); Part(o, x, z, ca, sa, a, 0, 1.62f, 0.02f, blue ? 0.18f : 0.8f, blue ? 0.2f : 0.6f, blue ? 0.24f : 0.45f, 0.12f, 0.14f, 0.13f);
            Part(o, x, z, ca, sa, a, -0.27f, 1.2f, 0.18f, r, g, b, 0.07f, 0.08f, 0.28f); Part(o, x, z, ca, sa, a, 0.27f, 1.2f, 0.18f, r, g, b, 0.07f, 0.08f, 0.28f); Part(o, x, z, ca, sa, a, 0.1f, 1.24f, 0.5f, 0.1f, 0.1f, 0.1f, 0.03f, 0.05f, 0.42f); if (fire) { Put(o, x + sa * 0.98f + ca * 0.1f, 1.24f, z + ca * 0.98f - sa * 0.1f, a, 1, 0.8f, 0.35f, 5, 0.09f, 0.09f, 0.14f); draw(ctx, 36, 0); }
        }
        void Part(float* o, float x, float z, float ca, float sa, float a, float side, float y, float fwd, float r, float g, float b, float sx, float sy, float sz) { Put(o, x + sa * fwd + ca * side, y, z + ca * fwd - sa * side, a, r, g, b, 1, sx, sy, sz); draw(ctx, 36, 0); }

        public static double Weight = 0.43, Peak = 4.7;                 // tuned on a Ryzen 7 5800X with an RTX 3060 Ti against a CS2 benchmark map
        public void Play(int seconds, Action<double> tick)
        {
            Seat(Jobs); Build(); var boxes = map.ToArray(); var evs = plan.ToArray(); var rnd = new Random(11); for (int i = 0; i < world.Length; i++) world[i] = rnd.Next(world.Length); var th = Enumerable.Range(0, Jobs).Select(j => { go[j] = new AutoResetEvent(false); return new Thread(() => Job(j)) { IsBackground = true }; }).ToList(); th.ForEach(x => x.Start()); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            const double warm = 3; double freq = Stopwatch.Frequency; long t0 = Stopwatch.GetTimestamp(), last = t0, beat = 0; var cb = stackalloc float[32]; var one = stackalloc float[12]; var vp = stackalloc float[6]; vp[0] = vp[1] = vp[4] = 0; vp[2] = W; vp[3] = H; vp[5] = 1; var bg = stackalloc float[4]; bg[0] = 0.62f; bg[1] = 0.74f; bg[2] = 0.86f; bg[3] = 1; var bufs = stackalloc IntPtr[2]; bufs[0] = cbDraw; bufs[1] = cbFrame; var rts = stackalloc IntPtr[1]; rts[0] = rtv; double shown = 0;
            try
            {
                while (!Stop)
                {
                    double el = (Stopwatch.GetTimestamp() - t0) / freq; if (el >= warm + seconds) break; double u = Math.Max(0, el - warm) / seconds; float t = (float)(u * 120); At = u; if (el - shown > 0.5) { shown = el; tick(u); }
                    int smokes = 0, fires = 0; bool blast = false, fight = false; float bx = 0, bz = 0; for (int i = 0; i < evs.Length; i++) { if (t < evs[i].From || t > evs[i].To) continue; if (evs[i].Kind == 0) smokes++; else if (evs[i].Kind == 1) fires++; else if (evs[i].Kind == 2) { blast = true; bx = evs[i].X; bz = evs[i].Z; } else { fight = true; bx = evs[i].X; bz = evs[i].Z; } }
                    // the world moves 64 times a second like a CS2 server; those frames cost more, a fight and a grenade cost more still
                    long now64 = (long)(el * 64); bool server = now64 != beat; beat = now64; double load = 46 + smokes * 5 + fires * 7; if (blast) load *= Peak * (server ? 1.12 : 1); else { if (server) load *= 1.55; if (fight) load *= 1.35; } hops = (int)(load * Weight); now = t; frameNo++; left = Jobs; done.Reset(); for (int j = 0; j < Jobs; j++) go[j].Set();
                    bool shot = fight && (int)(t * 11) % 2 == 0; lightX = bx; lightZ = bz; lightP = blast ? 5 : shot ? 1.4f : 0; Camera(t, cb, cb + 16); update(ctx, cbFrame, 0, IntPtr.Zero, cb, 0, 0); port(ctx, 1, vp); target(ctx, 1, rts, dsv); clear(ctx, rtv, bg); clearD(ctx, dsv, 1, 1, 0); vsB(ctx, 0, 2, bufs); psB(ctx, 0, 2, bufs); setBlend(ctx, IntPtr.Zero, null, 0xFFFFFFFF); setDepth(ctx, IntPtr.Zero, 0); vsS(ctx, boxVs, IntPtr.Zero, 0); psS(ctx, litPs, IntPtr.Zero, 0); float fx = (float)Math.Sin(camA), fz = (float)Math.Cos(camA);
                    // gun in the hands, then the near things first: the card skips what is hidden
                    float kick = shot ? 0.03f : 0; for (int i = 0; i < 4; i++) { float fw = i == 0 ? 0.62f : i == 1 ? 0.95f : i == 2 ? 0.5f : 0.42f, dn = i == 2 ? 0.36f : i == 3 ? 0.26f : 0.21f, sd = 0.2f; fw -= kick; Put(one, camX + fx * fw + fz * sd, 1.72f - dn, camZ + fz * fw - fx * sd, camA, i == 3 ? 0.45f : 0.13f, i == 3 ? 0.27f : 0.13f, i == 3 ? 0.14f : 0.14f, 1, i == 1 ? 0.015f : 0.03f, i == 2 ? 0.09f : i == 1 ? 0.015f : 0.04f, i == 0 ? 0.24f : i == 1 ? 0.2f : i == 2 ? 0.03f : 0.14f); draw(ctx, 36, 0); }
                    done.Wait(); int men = 10 + (fight ? 6 : 0); for (int i = 0; i < men; i++) { float mx, mz; bool near = i >= 10; if (near) { mx = bx + (i - 12.5f) * 0.9f; mz = bz + (i % 3 - 1) * 1.3f; } else { Path1(t * Speed + 9 + i * 7.5f + 3 * (float)Math.Sin(t * 0.4f + i), out mx, out mz); mx += (i % 3 - 1) * 1.6f; mz += (i % 2 - 0.5f) * 2.2f; } float ma = near || i % 3 == 0 ? (float)Math.Atan2(camX - mx, camZ - mz) : camA + 0.4f * (float)Math.Sin(t + i); Man(one, mx, mz, ma, near ? 0 : t * 9 + i, i % 2 == 0, near && shot); }
                    for (int i = 0; i < boxes.Length; i++) { float x = boxes[i].X - camX, z = boxes[i].Z - camZ, d = x * fx + z * fz; if (i > 0 && d < -13) continue; Put(one, boxes[i].X, boxes[i].Y, boxes[i].Z, boxes[i].A, boxes[i].R, boxes[i].G, boxes[i].B, boxes[i].K, boxes[i].Sx, boxes[i].Sy, boxes[i].Sz); draw(ctx, 36, 0); }
                    int bits = blast ? 700 : fight ? 260 : 90; for (int i = 0; i < bits; i++) { int g = i * 7 % Agents; float a = i * 2.4f, e = blast || fight ? 0.3f + (i % 29) * 0.16f : 3 + i % 17, cx = blast || fight ? bx : camX + fx * 9, cz = blast || fight ? bz : camZ + fz * 9; Put(one, cx + (float)Math.Cos(a) * e, 0.04f + (blast ? ay[g] * 2.4f : 0), cz + (float)Math.Sin(a) * e, a, 0.5f, 0.42f, 0.3f, 1, 0.03f, 0.03f, 0.05f); draw(ctx, 36, 0); }
                    setBlend(ctx, blend, null, 0xFFFFFFFF); setDepth(ctx, seeOnly, 0); vsS(ctx, puffVs, IntPtr.Zero, 0); psS(ctx, smokePs, IntPtr.Zero, 0);
                    for (int e = 0; e < evs.Length; e++)
                    {
                        if (t < evs[e].From || t > evs[e].To) continue; float age = t - evs[e].From, end = evs[e].To - t; int kind = evs[e].Kind; if (kind == 0) { float grow = Math.Min(1, age * 0.9f), fade = Math.Min(1, end * 0.5f); for (int i = 0; i < 26; i++) { float a = i * 2.4f, q = (float)Math.Sqrt(i / 26f) * 2.6f * grow; Put(one, evs[e].X + (float)Math.Cos(a) * q, 0.9f + (i % 5) * 0.55f * grow, evs[e].Z + (float)Math.Sin(a) * q, i * 3.7f, 0.8f, 0.82f, 0.82f, 0, 1.5f * grow + 0.2f, 0.85f * fade, 0); draw(ctx, 6, 0); } }
                        else if (kind == 1) for (int i = 0; i < 26; i++) { float a = i * 2.4f, q = (float)Math.Sqrt(i / 26f) * 2.2f; Put(one, evs[e].X + (float)Math.Cos(a) * q, 0.35f + 0.18f * (float)Math.Sin(t * 7 + i), evs[e].Z + (float)Math.Sin(a) * q, i * 3.1f, 1, 0.45f, 0.1f, 2, 0.62f, Math.Min(1, end), 0); draw(ctx, 6, 0); }
                        else if (kind == 2) for (int i = 0; i < 16; i++) { float a = i * 2.4f, q = age * 9 * (0.4f + i / 16f); Put(one, evs[e].X + (float)Math.Cos(a) * q, 0.8f + (i % 4) * 0.4f, evs[e].Z + (float)Math.Sin(a) * q, i * 2.3f, i < 8 ? 1 : 0.4f, i < 8 ? 0.6f : 0.36f, i < 8 ? 0.2f : 0.3f, i < 8 ? 2 : 0, 0.9f + age * 3, Math.Max(0, 1 - age * 2.6f), 0); draw(ctx, 6, 0); }
                    }
                    int hr = present(swap, 0, 0x200); if (hr < 0) throw new Exception("відеодрайвер перервав тест (0x" + hr.ToString("X8") + ")"); long n = Stopwatch.GetTimestamp(); if (el > warm) Ms.Add((n - last) * 1000 / freq); last = n;
                }
            }
            finally { quit = true; done.Wait(500); for (int j = 0; j < Jobs; j++) go[j].Set(); th.ForEach(x => x.Join(1000)); }
        }        public void Dispose() { own.Reverse(); foreach (var p in own) if (p != IntPtr.Zero) Marshal.Release(p); own.Clear(); }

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
            History.File1 = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sharix-hist-shot.jsonl"); try { File.Delete(History.File1); } catch (IOException) { } Journal.Off = true; var rnd = new Random(3); foreach (var slow in new[] { 5.6, 5.0 }) History.Add(Frames.Result(Frames.Synthetic + ", 1280x960", Enumerable.Range(0, 60000).Select(i => 1.5 + rnd.NextDouble() * 0.4 + (i / 200 % 25 == 0 ? slow - 1.7 : 0)).ToList(), 120, 2808, 80512, "пробні дані")); History.Add(FromLatency(new LatResult { DpcMax = 91, DpcWorst = "nvlddmkm.sys", Ram = 80.9, L3 = 13.1, SleepAvg = 1.5, Stall = 210 })); benchTab = tab; benchOpen = null;
        }
        static string Num(Metric m) { return m.V.ToString(m.U == "мс" ? "0.00" : m.V >= 100 ? "#,##0" : "0.#", CultureInfo.GetCultureInfo("uk-UA")) + (m.U == "" ? "" : " " + m.U); }
        async Task<UIElement> BenchPage()
        {
            var p = Head("Бенчмарк", benchTab == "Тест" ? "Заміряй до змін і після них. Для чесного порівняння закрий зайве й роби по 3 прогони." : "Усі результати: ігровий тест, справжні ігри, затримки й інтернет. Порівнюються лише однакові тести."); var tabs = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
            foreach (var x in new[] { "Тест", "Історія" }) { var n = x; var r = new RadioButton { Content = n, GroupName = "benchtab", Style = (Style)root.FindResource("Chip"), IsChecked = benchTab == n }; r.Click += async (s, e) => { benchTab = n; await Go("Бенчмарк"); }; tabs.Children.Add(r); } p.Children.Add(tabs); if (benchTab == "Історія") return await BenchHistory(p);
            if (benchBusy) { var box = new StackPanel { Margin = new Thickness(0, 14, 0, 14) }; var t = Text(benchSay, 17, "Ink"); box.Children.Add(t); var st = Btn("Зупинити", false, () => { benchStop = true; return Task.FromResult(0); }); st.Margin = new Thickness(0, 14, 0, 0); box.Children.Add(st); p.Children.Add(Card(box)); p.Tag = new Action(() => t.Text = benchSay); return p; }
            var sz = Frames.Size(); var one = Two("Ігровий тест, 2 хвилини", "Вулиці, гравці, смоки, молотови й перестрілки, як у матчі CS2. Щоразу той самий маршрут. Роздільність як у твоїй CS2: " + sz[0] + "x" + sz[1] + ". Цифри зазвичай трохи нижчі, ніж у грі. Esc зупиняє"); one.Margin = new Thickness(0, 0, 16, 0); var rc = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in new[] { 1, 3 }) { int k = x; var q = new RadioButton { Content = k == 1 ? "1 прогін" : "3 прогони", GroupName = "scruns", Style = (Style)root.FindResource("Chip"), IsChecked = sceneRuns == k, VerticalAlignment = VerticalAlignment.Center }; q.Click += (s, e) => sceneRuns = k; rc.Children.Add(q); } var rb = Btn("Запустити", true, () => RunScene()); rb.Margin = new Thickness(12, 0, 0, 0); rc.Children.Add(rb); p.Children.Add(Row(null, one, rc));
            var ab = Two("Як знайти налаштування, з якими CS2 піде краще", "1. Зроби 3 прогони й натисни «Запам'ятати як до».  2. Зміни щось одне: твік, таймінг, план живлення.  3. Знову 3 прогони. Програма скаже, чи стало краще.  4. Підсумок звір у самій CS2"); ab.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, ab, null));
            var game = await Task.Run(() => Running()); var chips = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in new[] { 30, 60, 120 }) { int n = x; var r = new RadioButton { Content = n < 60 ? n + " с" : n / 60 + " хв", GroupName = "gsec", Style = (Style)root.FindResource("Chip"), IsChecked = gameSec == n, VerticalAlignment = VerticalAlignment.Center }; r.Click += (s, e) => gameSec = n; chips.Children.Add(r); }
            var g = Btn(game == null ? "Оновити" : "Заміряти " + game.Value.Value, game != null, async () => { if (game == null) { await Go("Бенчмарк"); return; } await RunGame(game.Value.Key, game.Value.Value); }); g.Margin = new Thickness(12, 0, 0, 0); chips.Children.Add(g); var two = Two("Замір справжньої гри", game == null ? "Запусти CS2 або іншу гру й натисни «Оновити». Найкраще міряти на мапі-бенчмарку" : "Після натискання буде 10 секунд, щоб повернутись у гру. Сигнал означає початок, другий кінець. Програма лише слухає події Windows і гри не торкається"); two.Margin = new Thickness(0, 0, 16, 0); var gameRow = Row(null, two, chips);
            p.Children.Add(H("Звірка з грою")); Cs2Rows(p); p.Children.Add(gameRow); await SetPart(p); var last = await Task.Run(() => History.Read()); var rec = last.LastOrDefault(x => x.Line != null); DateTime ra; bool fresh = rec != null && DateTime.TryParse(rec.At, out ra) && (DateTime.Now - ra).TotalMinutes < 15; if (!fresh) await ReadyPart(p, game != null); if (rec != null) { p.Children.Add(H("Останній результат")); var bf = Frames.Before(); BenchVerdict(p, rec, Frames.Compare(last, rec, bf), bf, last); BenchTable(p, rec, Frames.Compare(last, rec, bf)); } if (fresh) await ReadyPart(p, game != null); return p;
        }
        static KeyValuePair<int, string>? Running()
        {
            foreach (var g in GameProfiles.All().Where(x => x.Exe != null)) foreach (var q in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(g.Exe))) using (q) return new KeyValuePair<int, string>(q.Id, g.Name);
            using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(Ifeo)) foreach (var n in k.GetSubKeyNames().Where(n => Engine.Same(Engine.Read("HKLM", Ifeo + "\\" + n + @"\PerfOptions", "CpuPriorityClass"), 3))) foreach (var q in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(n))) using (q) if (q.MainWindowHandle != IntPtr.Zero) return new KeyValuePair<int, string>(q.Id, q.ProcessName); return null;
        }
        string BenchNote() { var f = Hw.Facts.FirstOrDefault(x => x[0] == "Пам'ять"); return string.Join(", ", new[] { "драйвер " + (Drv.Installed() ?? Amd.InstalledGpu() ?? "?"), f == null ? null : f[1], "план «" + Plans.Name(Power.Active()) + "»" }.Where(x => x != null)); }
        void KeepBench(BenchRec r) { History.Add(r); Journal.Bench(r.Kind, History.Get(r, "Середній FPS"), History.Get(r, "P1")); }
        int sceneRuns = 1;
        // the answer in one line, and the mark "before"
        void BenchVerdict(StackPanel p, BenchRec r, BenchRec old, Dictionary<string, string> bf, List<BenchRec> all)
        {
            string id; bool mine = bf.TryGetValue(r.Kind, out id) && id == r.Id, marked = old != null && id == old.Id; int v = old == null ? 0 : Frames.Verdict(r, old); string d = old == null ? "" : "1% low " + History.Get(old, "P1").ToString("0") + " → " + History.Get(r, "P1").ToString("0") + ", середній " + History.Get(old, "Середній FPS").ToString("0") + " → " + History.Get(r, "Середній FPS").ToString("0");
            var two = old == null || mine ? Two(mine ? "Це твоє «до»" : "Перший результат цього тесту", mine ? "Зміни щось одне й запусти тест ще раз: наступні результати порівнюватимуться з цим" : "Запам'ятай його як «до», потім зміни налаштування й повтори") : Two(v > 0 ? "Стало краще" : v < 0 ? "Стало гірше" : "Різниці немає", d + (marked ? ". Порівняно з «до» від " : ". Порівняно з ") + When(old.At) + (v == 0 ? ". До 3% це звичайна похибка" : ". У CS2 зміна має бути в той самий бік, перевір її там")); two.Margin = new Thickness(0, 0, 16, 0);
            var right = new StackPanel { Orientation = Orientation.Horizontal }; if (old != null && !mine) { var t = Text(v > 0 ? "краще" : v < 0 ? "гірше" : "так само", 19, v > 0 ? "Good" : v < 0 ? "Warn" : "Muted"); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 16, 0); right.Children.Add(t); } right.Children.Add(Btn(mine ? "Скинути «до»" : "Запам'ятати як «до»", false, async () => { Frames.SetBefore(r.Kind, mine ? null : r.Id); await Go("Бенчмарк"); Say(mine ? "Позначку знято." : "Наступні результати порівнюватимуться з цим."); })); p.Children.Add(Row(null, two, right));
            if (r.Kind.StartsWith("Ігровий тест")) { var cs = all.LastOrDefault(x => x.Kind == "CS2, мапа-бенчмарк"); if (cs != null) { double k = (History.Get(r, "P1") / History.Get(cs, "P1") - 1) * 100; var c = Two("Поруч із твоєю CS2", "У грі " + When(cs.At) + ": середній " + History.Get(cs, "Середній FPS").ToString("0") + ", 1% low " + History.Get(cs, "P1").ToString("0") + ". 1% low тесту " + (k <= 0 ? "нижчий на " : "вищий на ") + Math.Abs(k).ToString("0") + "%"); c.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, c, null)); } }
            p.Children.Add(new Border { Height = 12 });
        }
        async Task RunScene()
        {
            if (benchBusy || stressBusy || job != "") { Say("Зачекай, поки закінчиться поточна дія."); return; } if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2: вона забере частину потужності."); return; } if (!await ReadyToRun(false)) return; benchBusy = true; string end;
            try { var note = await Task.Run(() => BenchNote()); var l = await Task.Run(() => Frames.Load1()); var z = Frames.Size(); Scene.W = z[0]; Scene.H = z[1]; var done = new List<BenchRec>(); int runs = sceneRuns; for (int i = 0; i < runs; i++) { onTick = null; var ms = await SceneWindow.Show(120, false, null); var x = Frames.Result(Frames.Synthetic + ", " + z[0] + "x" + z[1], ms, 120, l[0], l[1], note); x.Apps = ready.Apps; x.Load = ready.Load; done.Add(x); if (i + 1 < runs) await Task.Delay(4000); }
                // of three runs the middle one is kept: one accidental hitch does not decide
                var r = done.OrderBy(x => History.Get(x, "P1")).ElementAt(done.Count / 2); if (runs > 1) r.Note += ", середній з " + runs + " прогонів"; KeepBench(r); benchOpen = r.Id; end = "Готово: середній " + History.Get(r, "Середній FPS").ToString("0") + ", 1% low " + History.Get(r, "P1").ToString("0") + "."; }
            catch (OperationCanceledException) { end = "Тест зупинено, результат не записано."; } catch (Exception e) { end = "Тест не вийшов: " + e.Message; Engine.Log("ERROR bench " + e); } benchBusy = false; await Go("Бенчмарк"); Activate(); Say(end);
        }
        async Task RunGame(int pid, string name)
        {
            if (benchBusy || stressBusy || job != "") return; if (!await ReadyToRun(true)) return; benchBusy = true; benchStop = false; string end; try
            {
                var note = await Task.Run(() => BenchNote()); for (int i = 10; i > 0 && !benchStop; i--) { benchSay = "Повернись у гру. Почну через " + i + " с"; if (i == 10) await Go("Бенчмарк"); await Task.Delay(1000); } if (benchStop) throw new OperationCanceledException(); benchSay = "Записую кадри гри, " + gameSec + " с. Грай далі"; System.Media.SystemSounds.Asterisk.Play(); int sec = gameSec; var l = await Task.Run(() => Frames.Load1()); var ms = await Task.Run(() => Frames.Capture(pid, sec, () => benchStop)); System.Media.SystemSounds.Asterisk.Play(); if (benchStop) throw new OperationCanceledException();
                var cs = name == "Counter-Strike 2" ? Online.ThisPc().Res : ""; var r = Frames.Result(name, ms, sec, l[0], l[1], note + (cs == "" ? "" : ", " + cs)); r.Apps = ready.Apps; r.Load = ready.Load; KeepBench(r); benchOpen = r.Id; end = name + ": середній " + History.Get(r, "Середній FPS").ToString("0") + ", 1% low " + History.Get(r, "P1").ToString("0") + ".";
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
                double was = prev == null ? 0 : History.Get(prev, m.N), diff = was > 0 ? (m.V - was) / was * 100 : 0; bool any = was > 0 && m.B != 0, same = Math.Abs(diff) < 3; var right = new StackPanel { Orientation = Orientation.Horizontal }; if (any) { var d = Text((diff >= 0 ? "+" : "") + diff.ToString("0.#") + "%", 14, same ? "Muted" : diff * m.B > 0 ? "Good" : "Warn"); d.VerticalAlignment = VerticalAlignment.Center; d.Margin = new Thickness(0, 0, 16, 0); right.Children.Add(d); } right.Children.Add(Text(Num(m), 19, "Ink")); var two = Two(Frames.Shown(m.N), m.T); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, right));
            }
            var foot = Text((prev == null ? "" : "Відсотки порівняно з " + When(prev.At) + ". Різниця до 3% зазвичай випадкова. ") + (string.IsNullOrEmpty(r.Note) ? "" : "Умови: " + r.Note + "."), 13, "Muted"); foot.Margin = new Thickness(2, 10, 0, 0); if (foot.Text != "") p.Children.Add(foot);
        }
        static string When(string at) { DateTime t; return DateTime.TryParse(at, out t) ? t.ToString("dd.MM.yyyy HH:mm") : at; }
        async Task<UIElement> BenchHistory(StackPanel p)
        {
            var all = await Task.Run(() => { var l = History.Read(); l.AddRange(Journal.Read().Where(x => x.Avg > 0 && x.What == "Бенчмарк").Select(x => new BenchRec { At = x.At, Kind = "Введені вручну", M = new List<Metric> { new Metric { N = "Середній FPS", V = x.Avg, U = "FPS", B = 1, T = "Записано в журналі" }, new Metric { N = "P1", V = x.Low, U = "FPS", B = 1, T = "Записано в журналі" } } })); return l.OrderBy(x => x.At).ToList(); });
            if (all.Count == 0) { p.Children.Add(Text("Результатів ще немає. Запусти перший тест.", 15, "Muted")); return p; } var kinds = new[] { "Усе" }.Concat(all.Select(x => x.Kind).Distinct()).ToList(); if (!kinds.Contains(benchKind)) benchKind = "Усе"; var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; foreach (var x in kinds) { var n = x; var r = new RadioButton { Content = n, GroupName = "bkind", Style = (Style)root.FindResource("Chip"), IsChecked = benchKind == n, Margin = new Thickness(0, 0, 0, 6) }; r.Click += async (s, e) => { benchKind = n; await Go("Бенчмарк"); }; chips.Children.Add(r); } p.Children.Add(chips);
            var bf0 = Frames.Before(); foreach (var g in all.Where(x => benchKind == "Усе" || x.Kind == benchKind).Reverse().Take(150))
            {
                var r = g; int at = all.IndexOf(r); var prev = r.Id == null ? all.Take(at).LastOrDefault(x => x.Kind == r.Kind) : Frames.Compare(all, r, bf0); var main = r.M.FirstOrDefault(m => m.N == "P1") ?? r.M[0]; double was = prev == null ? 0 : History.Get(prev, main.N), diff = was > 0 ? (main.V - was) / was * 100 : 0; var best = all.Where(x => x.Kind == r.Kind).OrderByDescending(x => History.Get(x, main.N) * (main.B < 0 ? -1 : 1)).First(); bool open = r.Id != null && benchOpen == r.Id;
                var two = Two(r.Kind + (best == r && all.Count(x => x.Kind == r.Kind) > 1 ? ", найкращий" : ""), When(r.At) + ". " + string.Join(", ", r.M.Take(3).Select(m => Frames.Shown(m.N) + " " + Num(m)))); two.Margin = new Thickness(0, 0, 16, 0); var right = new StackPanel { Orientation = Orientation.Horizontal }; if (was > 0) { var d = Text((diff >= 0 ? "+" : "") + diff.ToString("0.#") + "%", 15, Math.Abs(diff) < 3 ? "Muted" : diff * main.B > 0 ? "Good" : "Warn"); d.VerticalAlignment = VerticalAlignment.Center; d.Margin = new Thickness(0, 0, 14, 0); d.ToolTip = Frames.Shown(main.N) + " проти попереднього такого тесту"; right.Children.Add(d); }
                if (r.Id != null) { var o = Btn(open ? "Сховати" : "Докладно", false, async () => { benchOpen = open ? null : r.Id; await Go("Бенчмарк"); }); o.Margin = new Thickness(0, 0, 8, 0); right.Children.Add(o); right.Children.Add(Btn("Видалити", false, async () => { if (Msg.Show(this, "Видалити результат «" + r.Kind + "» від " + When(r.At) + "?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; bool ok = await Work("Видаляю…", () => History.Delete(r.Id), ""); await Go("Бенчмарк"); if (ok) Say("Результат видалено."); })); }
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
            var ms = Enumerable.Range(0, 10000).Select(i => i % 100 == 0 ? 10.0 : 2.0).ToList(); var r = Frames.Result("x", ms, 20, 1, 1, null); ck("average is frames over time", Math.Abs(History.Get(r, "Середній FPS") - 1000 / 2.08) < 0.1); ms = Enumerable.Range(0, 10000).Select(i => i % 50 == 0 ? 10.0 : 2.0).ToList(); r = Frames.Result("x", ms, 20, 1, 1, null); ck("P1 finds the slow 2 percent", History.Get(r, "P1") == 100 && History.Get(r, "Найдовший кадр") == 10); Func<double, double, BenchRec> br = (av, p1) => new BenchRec { M = new List<Metric> { new Metric { N = "Середній FPS", V = av }, new Metric { N = "P1", V = p1 } } }; ck("verdict: better, worse, same", Frames.Verdict(br(560, 200), br(550, 185)) == 1 && Frames.Verdict(br(540, 170), br(550, 185)) == -1 && Frames.Verdict(br(555, 187), br(550, 185)) == 0); ck("score like in the picture", Math.Abs(Math.Sqrt(625.0 * 201) - 354) < 0.6); bool threw = false; try { Frames.Result("x", new List<double> { 1, 2 }, 1, 0, 0, null); } catch (Exception) { threw = true; } ck("too few frames refused", threw);
            var f = History.File1; History.File1 = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sharix-hist-test.jsonl"); try { File.Delete(History.File1); foreach (var k in new[] { "a", "b", "c" }) { r.Kind = k; History.Add(r); } var l = History.Read(); ck("history keeps everything", l.Count == 3 && l[1].Line.Length == 240 && l[1].M.Count == r.M.Count && l[0].Kind == "a"); History.Delete(l[1].Id); var l2 = History.Read(); ck("one result deleted, others kept", l2.Count == 2 && l2[0].Kind == "a" && l2[1].Kind == "c"); } finally { File.Delete(History.File1); History.File1 = f; }
        }
        // the scene in a small window while Windows counts the same frames from outside
        public static async Task Live(Action<string, bool> ck, StringBuilder o, bool full)
        {
            int sec = 12; var tw = Environment.GetEnvironmentVariable("SHARIX_TUNE"); { var z = Frames.Size(); Scene.W = z[0]; Scene.H = z[1]; } if (!string.IsNullOrEmpty(tw)) { var q = tw.Split(';'); Scene.Weight = double.Parse(q[0], CultureInfo.InvariantCulture); Scene.Peak = double.Parse(q[1], CultureInfo.InvariantCulture); if (q.Length > 2) Scene.Mode = int.Parse(q[2]); if (q.Length > 3) sec = int.Parse(q[3]); }
            Task<List<double>> cap = null; var ms = await SceneWindow.Show(full && string.IsNullOrEmpty(tw) ? 120 : sec, !full, h => { if (!full) cap = Task.Run(() => Frames.Capture(Process.GetCurrentProcess().Id, 13, () => false)); }); var r = Frames.Result("тест", ms, 12, 0, 0, null); o.AppendLine("     scene: " + ms.Count + " frames; " + string.Join(", ", r.M.Select(m => m.N + " " + m.V.ToString("0.00")))); ck("scene runs", ms.Count > 300);
            if (cap != null) { var c = await cap; double a = History.Get(r, "Середній FPS"), b = 1000.0 * c.Count / c.Sum(); o.AppendLine("     Windows counted " + c.Count + " frames, average " + b.ToString("0")); ck("outside measurement agrees within 12%", Math.Abs(a - b) / a < 0.12); }
        }
    }
}
