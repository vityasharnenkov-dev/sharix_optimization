// Measurements: driver latency (DPC/ISR), core stalls, sleep accuracy, memory latency, internet.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Sharix
{
    public struct Sample { public string Name; public int Cpu; public double Us; }
    public class DrvLat { public string Name; public int Count; public double Max, Sum; }
    public class LatResult
    {
        public double DpcMax { get; set; } public string DpcWorst { get; set; } public double Stall { get; set; } public double SleepAvg { get; set; } public double SleepMax { get; set; } public double Ram { get; set; } public double L3 { get; set; } public string At { get; set; }
    }

    public static class Lat
    {
        // ---------------- kernel trace
        delegate void OnEvent(IntPtr rec);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ulong OpenTraceW(IntPtr log);
        [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] h, int n, IntPtr a, IntPtr b);
        [DllImport("advapi32.dll")] static extern int CloseTrace(ulong h);
        [DllImport("psapi.dll")] static extern bool EnumDeviceDrivers([Out] IntPtr[] b, int len, out int need);
        [DllImport("psapi.dll", CharSet = CharSet.Unicode)] static extern int GetDeviceDriverBaseNameW(IntPtr b, StringBuilder s, int n);
        [DllImport("ntdll.dll")] static extern int RtlAdjustPrivilege(int p, bool on, bool thread, out bool old);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] static extern IntPtr SetThreadAffinityMask(IntPtr t, IntPtr m);
        static readonly Guid Perf = new Guid("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");

        public static List<DrvLat> Drivers(int seconds)
        {
            return Record(seconds).GroupBy(s => s.Name).Select(g => new DrvLat { Name = g.Key, Count = g.Count(), Sum = g.Sum(s => s.Us), Max = g.Max(s => s.Us) }).OrderByDescending(x => x.Max).ToList();
        }
        public static List<Sample> Record(int seconds)
        {
            var file = Path.Combine(Path.GetTempPath(), "sharix-latency-" + Guid.NewGuid().ToString("N") + ".etl");
            const string log = "\"NT Kernel Logger\"";
            try { Engine.Run("logman.exe", "create trace " + log + " -p {9e814aad-3204-11d2-9a82-006008a86939} 0x60 -ct perf -nb 64 256 -bs 256 -o \"" + file + "\" -ets", true); }
            catch (Exception) { throw new Exception("запис затримок зайнятий іншою програмою (LatencyMon, UltraApp чи подібною). Закрий її"); }
            try { Thread.Sleep(seconds * 1000); } finally { Engine.Run("logman.exe", "stop " + log + " -ets", false); }
            try { return Parse(file); } finally { try { File.Delete(file); } catch (IOException) { } }
        }
        static List<Sample> Parse(string file)
        {
            bool old; RtlAdjustPrivilege(20, true, false, out old); int need; EnumDeviceDrivers(new IntPtr[0], 0, out need);
            var raw = new IntPtr[need / 8 + 16]; EnumDeviceDrivers(raw, raw.Length * 8, out need);
            var mods = raw.Take(need / 8).Where(b => b != IntPtr.Zero).Select(b => { var s = new StringBuilder(260); GetDeviceDriverBaseNameW(b, s, 260); return new KeyValuePair<ulong, string>((ulong)b.ToInt64(), s.ToString()); }).OrderBy(x => x.Key).ToList();
            var bases = mods.Select(m => m.Key).ToArray(); var res = new List<Sample>();
            double us = 1e6 / Stopwatch.Frequency;
            OnEvent cb = r =>
            {
                int op = Marshal.ReadByte(r, 45); if (op < 66 || op > 69 || Marshal.ReadInt16(r, 86) < 16) return;
                if ((Guid)Marshal.PtrToStructure(IntPtr.Add(r, 24), typeof(Guid)) != Perf) return;
                var d = Marshal.ReadIntPtr(r, 96); double t = (Marshal.ReadInt64(r, 16) - Marshal.ReadInt64(d)) * us; if (t < 0 || t > 1e6) return;
                int i = Array.BinarySearch(bases, (ulong)Marshal.ReadInt64(d, 8)); if (i < 0) i = ~i - 1;
                res.Add(new Sample { Name = i < 0 ? "невідомо" : mods[i].Value, Cpu = Marshal.ReadByte(r, 80), Us = t });
            };
            var p = Marshal.AllocHGlobal(448); var name = Marshal.StringToHGlobalUni(file);
            try
            {
                Marshal.Copy(new byte[448], 0, p, 448); Marshal.WriteIntPtr(p, 0, name); Marshal.WriteInt32(p, 28, 0x10001000); Marshal.WriteIntPtr(p, 424, Marshal.GetFunctionPointerForDelegate(cb));
                var h = OpenTraceW(p); if (h == ulong.MaxValue) throw new Exception("не вдалося прочитати запис затримок");
                ProcessTrace(new[] { h }, 1, IntPtr.Zero, IntPtr.Zero); CloseTrace(h); GC.KeepAlive(cb);
            }
            finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(name); }
            if (res.Count == 0) throw new Exception("запис затримок порожній");
            return res;
        }

        // ---------------- longest pause of a busy thread on every core, microseconds
        public static double[] Stalls(int msPerCore)
        {
            var r = new double[Hw.Cores];
            for (int c = 0; c < Hw.Cores; c++)
            {
                int core = c; var t = new Thread(() =>
                {
                    SetThreadAffinityMask(GetCurrentThread(), new IntPtr(1L << (core * Hw.PerCore))); Thread.Sleep(1);
                    long end = Stopwatch.GetTimestamp() + Stopwatch.Frequency * msPerCore / 1000, last = Stopwatch.GetTimestamp(), max = 0, now;
                    do { now = Stopwatch.GetTimestamp(); if (now - last > max) max = now - last; last = now; } while (now < end);
                    r[core] = max * 1e6 / Stopwatch.Frequency;
                }) { Priority = ThreadPriority.Highest, IsBackground = true };
                t.Start(); t.Join();
            }
            return r;
        }
        public static double[] Sleep1(int n)
        {
            double sum = 0, max = 0;
            var t = new Thread(() => { for (int i = 0; i < n; i++) { var s = Stopwatch.GetTimestamp(); Thread.Sleep(1); double ms = (Stopwatch.GetTimestamp() - s) * 1e3 / Stopwatch.Frequency; sum += ms; if (ms > max) max = ms; } }) { Priority = ThreadPriority.Highest };
            t.Start(); t.Join(); return new[] { sum / n, max };
        }
        // pointer chase through one random cycle; best of three, nanoseconds per access
        static int sink;
        public static double Memory(int bytes)
        {
            int n = bytes / 64; var order = new int[n]; for (int i = 0; i < n; i++) order[i] = i; var rnd = new Random(1);
            for (int i = n - 1; i > 0; i--) { int j = rnd.Next(i + 1), x = order[i]; order[i] = order[j]; order[j] = x; }
            var a = new int[n * 16]; for (int i = 0; i < n; i++) a[order[i] * 16] = order[(i + 1) % n] * 16;
            double best = double.MaxValue; int hops = 4000000;
            for (int k = 0; k < 3; k++) { int p = 0; var s = Stopwatch.StartNew(); for (int i = 0; i < hops; i++) p = a[p]; best = Math.Min(best, s.Elapsed.TotalMilliseconds * 1e6 / hops); sink += p; }
            return best;
        }

        static string HistFile { get { return Path.Combine(Path.GetDirectoryName(Engine.LogFile), "latency-last.json"); } }
        public static LatResult Last() { try { return File.Exists(HistFile) ? new JavaScriptSerializer().Deserialize<LatResult>(File.ReadAllText(HistFile)) : null; } catch (Exception) { return null; } }
        public static void Save(LatResult r) { Directory.CreateDirectory(Path.GetDirectoryName(HistFile)); File.WriteAllText(HistFile, new JavaScriptSerializer().Serialize(r)); }
    }

    public class PingStat { public double Avg = -1, Jitter, Max, Loss; public bool Ok { get { return Avg >= 0; } } }

    public static class Net
    {
        public static async Task<PingStat> Ping(string host, int n, int gap, Func<bool> stop)
        {
            var ok = new List<long>(); int sent = 0;
            using (var p = new Ping())
                for (; sent < n && (stop == null || !stop()); sent++)
                {
                    try { var r = await p.SendPingAsync(host, 1000); if (r.Status == IPStatus.Success) ok.Add(r.RoundtripTime); } catch (PingException) { }
                    await Task.Delay(gap);
                }
            var s = new PingStat { Loss = sent == 0 ? 0 : 100.0 * (sent - ok.Count) / sent }; if (ok.Count == 0) return s;
            s.Avg = ok.Average(); s.Max = ok.Max(); for (int i = 1; i < ok.Count; i++) s.Jitter += Math.Abs(ok[i] - ok[i - 1]); if (ok.Count > 1) s.Jitter /= ok.Count - 1; return s;
        }

        public class Speed { public double Mbps; public PingStat Loaded; }
        // six parallel streams for a fixed time; ping is measured under this load
        public static async Task<Speed> Load(bool up, int seconds)
        {
            long bytes = 0, t0 = 0; bool stop = false; Exception err = null; var payload = new byte[1 << 18]; new Random(1).NextBytes(payload);
            var ts = Enumerable.Range(0, 6).Select(i => Task.Factory.StartNew(() =>
            {
                var b = new byte[1 << 16];
                while (!Volatile.Read(ref stop))
                    try
                    {
                        var r = (HttpWebRequest)WebRequest.Create(up ? "https://speed.cloudflare.com/__up" : "https://speed.cloudflare.com/__down?bytes=50000000"); r.Timeout = r.ReadWriteTimeout = 10000; r.KeepAlive = true;
                        if (up)
                        {
                            r.Method = "POST"; r.ContentType = "application/octet-stream"; r.ContentLength = payload.Length * 16L; r.AllowWriteStreamBuffering = false;
                            var s = r.GetRequestStream();
                            for (int k = 0; k < 16; k++) { if (Volatile.Read(ref stop)) { r.Abort(); return; } s.Write(payload, 0, payload.Length); Interlocked.Add(ref bytes, payload.Length); }
                            s.Close(); r.GetResponse().Close();
                        }
                        else
                            using (var a = r.GetResponse()) using (var s = a.GetResponseStream())
                            { int n; while ((n = s.Read(b, 0, b.Length)) > 0) { Interlocked.Add(ref bytes, n); if (Volatile.Read(ref stop)) { r.Abort(); return; } } }
                    }
                    catch (Exception e) { if (Volatile.Read(ref stop)) return; err = e; Thread.Sleep(300); }
            }, TaskCreationOptions.LongRunning)).ToArray();
            await Task.Delay(1000);                              // skip the slow start
            t0 = Interlocked.Read(ref bytes); var w = Stopwatch.StartNew();
            var ping = Ping("1.1.1.1", 1000, 100, () => w.Elapsed.TotalSeconds >= seconds);
            await Task.Delay(seconds * 1000); double mb = (Interlocked.Read(ref bytes) - t0) * 8 / 1e6 / w.Elapsed.TotalSeconds; Volatile.Write(ref stop, true);
            var res = new Speed { Mbps = mb, Loaded = await ping }; await Task.WhenAny(Task.WhenAll(ts), Task.Delay(3000));
            var web = err as WebException; var ans = web == null ? null : web.Response as HttpWebResponse;
            if (mb <= 0 && ans != null && (int)ans.StatusCode == 429) throw new Exception("Cloudflare тимчасово обмежив тести швидкості, спробуй за годину");
            if (mb <= 0) throw new Exception("сервер швидкості не відповів" + (err == null ? "" : ": " + err.Message));
            return res;
        }
        public static string Grade(double extra) { return extra < 5 ? "A+" : extra < 30 ? "A" : extra < 60 ? "B" : extra < 200 ? "C" : "D"; }

        public class Region { public string Name; public PingStat P; }
        public static async Task<List<Region>> Cs2Regions()
        {
            string t; using (var w = new WebClient { Encoding = Encoding.UTF8 }) t = await w.DownloadStringTaskAsync("https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730");
            var pops = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(t)["pops"]; var l = new List<Task<Region>>();
            foreach (Dictionary<string, object> v in pops.Values)
            {
                object rel, desc; if (!v.TryGetValue("relays", out rel) || !v.TryGetValue("desc", out desc)) continue;
                var ip = ((System.Collections.IEnumerable)rel).Cast<Dictionary<string, object>>().Select(x => Convert.ToString(x["ipv4"])).FirstOrDefault(); if (ip == null) continue;
                l.Add(One(Convert.ToString(desc), ip));
            }
            return (await Task.WhenAll(l)).Where(x => x.P.Ok).OrderBy(x => x.P.Avg).ToList();
        }
        static async Task<Region> One(string n, string ip) { return new Region { Name = n, P = await Ping(ip, 10, 100, null) }; }

        // average answer time of a DNS server, ms; -1 = no answer
        public static double Dns(string server)
        {
            var names = new[] { "steampowered.com", "google.com", "youtube.com", "discord.com", "faceit.com", "cloudflare.com", "microsoft.com", "nvidia.com" }; var ok = new List<double>(); ushort id = 77;
            foreach (var n in names.Concat(names))
                using (var u = new UdpClient(server.Contains(":") ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork))
                    try
                    {
                        id++; var q = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
                        foreach (var part in n.Split('.')) { q.Add((byte)part.Length); q.AddRange(Encoding.ASCII.GetBytes(part)); }
                        q.AddRange(new byte[] { 0, 0, 1, 0, 1 }); u.Client.ReceiveTimeout = 1000; u.Connect(server, 53);
                        var s = Stopwatch.StartNew(); u.Send(q.ToArray(), q.Count); IPEndPoint from = null; var a = u.Receive(ref from);
                        if (a.Length > 12 && a[0] == q[0] && a[1] == q[1]) ok.Add(s.Elapsed.TotalMilliseconds);
                    }
                    catch (SocketException) { if (ok.Count == 0 && n == names[1]) return -1; }
            return ok.Count == 0 ? -1 : ok.OrderBy(x => x).Skip(ok.Count / 2).First();
        }
        public static NetworkInterface MainNic()
        {
            return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                && n.GetIPProperties().GatewayAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.Address.ToString() != "0.0.0.0"));
        }
        public static string Gateway() { var n = MainNic(); return n == null ? null : n.GetIPProperties().GatewayAddresses.Select(a => a.Address).First(a => a.AddressFamily == AddressFamily.InterNetwork).ToString(); }
        public static string SystemDns() { var n = MainNic(); return n == null ? null : n.GetIPProperties().DnsAddresses.Select(a => a.ToString()).FirstOrDefault(); }
    }
}