// Tries different cores for the interrupts of one device, measures its driver latency on each, keeps the best.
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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Sharix
{
    public class Trial { public int Core; public List<double> Runs = new List<double>(); public double Score { get { return Runs.Count == 0 ? double.MaxValue : Runs.Average(); } } }
    public class TuneResult { public List<Trial> Trials; public int Before, Best; public bool Clear; public double Noise; }

    public static class Tune
    {
        public static string Mark = "TuneRunning";
        const string Root = @"SOFTWARE\SharixOptimization";
        public static readonly string[] Gpu = { "nvlddmkm.sys", "dxgkrnl.sys", "dxgmms2.sys", "amdkmdag.sys" }, Usb = { "usbxhci.sys", "wdf01000.sys", "ucx01000.sys" };

        // mean + 99th percentile of the device's driver calls, microseconds; null = the device was idle or the core setting did not work
        public static double? Score(List<Sample> all, string[] names, int core, int min)
        {
            var mine = all.Where(s => names.Contains(s.Name, StringComparer.OrdinalIgnoreCase) && (core < 0 || s.Cpu / Hw.PerCore == core)).Select(s => s.Us).OrderBy(x => x).ToList();
            if (mine.Count < min) return null;
            return mine.Average() + mine[(int)((mine.Count - 1) * 0.99)];
        }

        // a clear winner must beat the current setting by more than the repeat error and by at least 5%
        public static TuneResult Decide(List<Trial> t, int before)
        {
            var full = t.Where(x => x.Runs.Count > 1).ToList(); var cur = full.FirstOrDefault(x => x.Core == before);
            if (cur == null || full.Count < 2) throw new Exception("замало вдалих замірів, налаштування не змінено");
            var err = full.Select(x => x.Runs.Max() - x.Runs.Min()).OrderBy(x => x).ToList(); double noise = err[err.Count / 2];
            var best = full.OrderBy(x => x.Score).First(); bool clear = best != cur && cur.Score - best.Score > Math.Max(noise, cur.Score * 0.05);
            return new TuneResult { Trials = t, Before = before, Best = clear ? best.Core : before, Clear = clear, Noise = noise };
        }

        // set = write the core and restart the device; measure = null when the device was idle
        public static TuneResult Run(int before, IEnumerable<int> cores, Action<int> set, Func<int, double?> measure, Func<bool> stop, Action<string> say)
        {
            var t = new[] { before }.Concat(cores).Distinct().Select(c => new Trial { Core = c }).ToList(); int done = 0; bool kept = false;
            try
            {
                foreach (var pass in new[] { t, Enumerable.Reverse(t).ToList() })      // the reversed second pass evens out slow drift
                    foreach (var x in pass)
                    {
                        if (stop()) throw new OperationCanceledException();
                        say((++done) + " з " + t.Count * 2 + ": " + (x.Core < 0 ? "авто" : "ядро " + x.Core)); set(x.Core);
                        double? v = measure(x.Core); if (v == null && !stop()) v = measure(x.Core);
                        if (v != null) x.Runs.Add(v.Value);
                    }
                var r = Decide(t, before); set(r.Best); kept = true; return r;
            }
            finally { if (!kept) set(before); }
        }

        public static void Restart(string id)
        {
            var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), "/restart-device \"" + id + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            var o = p.StandardOutput.ReadToEndAsync(); if (!p.WaitForExit(30000)) throw new Exception("пристрій не відповідає на перезапуск, перезавантаж ПК");
            if (p.ExitCode == 3010) throw new Exception("Windows дозволяє змінити цей пристрій лише через перезавантаження ПК");
            if (p.ExitCode != 0) throw new Exception("пристрій не перезапустився (код " + p.ExitCode + "): " + o.Result.Trim());
            Thread.Sleep(2500);                                 // let it come back before measuring
        }
        public static void Put(Dev d, int core, bool restart)
        {
            d.NewCore = core; Engine.Apply(d.ToTweak()); d.Core = core; if (restart) Restart(d.Id);
        }

        // the original core survives a crash or power loss in the middle of a run
        static void SetMark(string v)
        {
            using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(Root)) if (v == null) k.DeleteValue(Mark, false); else k.SetValue(Mark, v);
        }
        public static bool Recover()
        {
            var m = Engine.Read("HKLM", Root, Mark) as string; if (m == null) return false;
            int i = m.IndexOf('|'), core;
            if (i > 0 && int.TryParse(m.Substring(0, i), out core)) { var d = Dev.Scan().FirstOrDefault(x => x.Id == m.Substring(i + 1)); if (d != null) Put(d, core, false); }
            SetMark(null); return true;
        }
        public static TuneResult Device(Dev d, string[] names, IEnumerable<int> cores, Func<bool> stop, Action<string> say)
        {
            using (Safety.Once("автопідбір ядер")) return Device2(d, names, cores, stop, say);
        }
        static TuneResult Device2(Dev d, string[] names, IEnumerable<int> cores, Func<bool> stop, Action<string> say)
        {
            int before = d.Core; SetMark(before + "|" + d.Id); bool quiet = Journal.Off; Journal.Off = true;
            try
            {
                var r = Run(before, cores, c => Put(d, c, true), c => Score(Lat.Record(5), names, c, 300), stop, say);
                Journal.Off = quiet; Journal.Add("Пристрої", "Автопідбір: " + d.Name, "ядро " + (before < 0 ? "авто" : before.ToString()) + " → " + (r.Best < 0 ? "авто" : r.Best.ToString()), 2, null); Engine.Log("tune " + d.Name + ": " + string.Join(", ", r.Trials.Select(t => t.Core + "=" + string.Join("/", t.Runs.Select(x => x.ToString("0.0"))))) + " -> " + r.Best); return r;
            }
            finally
            {
                // when even the last restart failed, the registry still gets the original core for the next boot
                if (Engine.Read("HKLM", Root, Mark) != null) { var now = Dev.Scan().FirstOrDefault(x => x.Id == d.Id); if (now != null && now.Core != d.Core) Put(now, before, false); }
                SetMark(null); Journal.Off = quiet;
            }
        }

        public static bool UsbDisk()
        {
            using (var q = new ManagementObjectSearcher("SELECT InterfaceType, PNPDeviceID FROM Win32_DiskDrive"))
                return q.Get().Cast<ManagementObject>().Any(o => Convert.ToString(o["InterfaceType"]) == "USB" || Convert.ToString(o["PNPDeviceID"]).StartsWith("USB", StringComparison.OrdinalIgnoreCase));
        }

        // ---- which PCI controller is the moving mouse on
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out int node, string id, int f);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out int parent, int node, int f);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(int node, StringBuilder s, int len, int f);
        public static string PciParent(string id)
        {
            int n, up; if (CM_Locate_DevNodeW(out n, id, 0) != 0) return null;
            for (int i = 0; i < 12; i++)
            {
                var s = new StringBuilder(260); if (CM_Get_Device_IDW(n, s, 260, 0) != 0) return null;
                if (s.ToString().StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) return s.ToString();
                if (CM_Get_Parent(out up, n, 0) != 0) return null;
                n = up;
            }
            return null;
        }
        [StructLayout(LayoutKind.Sequential)] struct Rid { public ushort Page, Usage; public int Flags; public IntPtr Wnd; }
        [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(Rid[] r, int n, int size);
        [DllImport("user32.dll")] static extern int GetRawInputData(IntPtr h, int cmd, IntPtr b, ref int size, int head);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetRawInputDeviceInfoW(IntPtr h, int cmd, StringBuilder b, ref int size);
        public static void Listen(IntPtr wnd, bool on)
        {
            RegisterRawInputDevices(new[] { new Rid { Page = 1, Usage = 2, Flags = on ? 0 : 1, Wnd = on ? wnd : IntPtr.Zero } }, 1, Marshal.SizeOf(typeof(Rid)));
        }
        public static IntPtr Source(IntPtr lparam)
        {
            int size = 24; var b = Marshal.AllocHGlobal(24);
            try { return GetRawInputData(lparam, 0x10000005, b, ref size, 24) == 24 ? Marshal.ReadIntPtr(b, 8) : IntPtr.Zero; }
            finally { Marshal.FreeHGlobal(b); }
        }
        // raw input path (parts split by '#') to a device instance id
        public static string Instance(string path)
        {
            var p = path.Split('#'); if (p.Length < 3) return null;
            return p[0].Substring(p[0].LastIndexOf('\\') + 1) + "\\" + p[1] + "\\" + p[2];
        }
        public static string Name(IntPtr dev) { int n = 512; var s = new StringBuilder(n); return GetRawInputDeviceInfoW(dev, 0x20000007, s, ref n) > 0 ? Instance(s.ToString()) : null; }
    }

    public partial class Shell
    {
        volatile bool tuning, tuneStop; Func<UIElement> tuneShown;

        async Task<string> MovingMouse()
        {
            var hits = new Dictionary<IntPtr, int>(); var src = (HwndSource)PresentationSource.FromVisual(this);
            HwndSourceHook hook = delegate(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done)
            {
                if (m == 0xFF) { var d = Tune.Source(l); int n; hits.TryGetValue(d, out n); hits[d] = n + 1; }
                return IntPtr.Zero;
            };
            src.AddHook(hook); Tune.Listen(src.Handle, true);
            try { await Task.Delay(4000); } finally { Tune.Listen(src.Handle, false); src.RemoveHook(hook); }
            var best = hits.Where(x => x.Key != IntPtr.Zero && x.Value > 50).OrderByDescending(x => x.Value).Select(x => x.Key).FirstOrDefault();
            if (best == IntPtr.Zero) return null;
            var id = Tune.Name(best); return id == null ? null : Tune.PciParent(id);
        }

        async Task AutoTune(List<Dev> devs)
        {
            if (job != "" || tuning) return;
            if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2."); return; }
            var gpu = devs.FirstOrDefault(d => d.Kind == "Відеокарта"); int n = Hw.Cores - 1; bool disk = await Task.Run(() => Tune.UsbDisk());
            if (MessageBox.Show(this, "Програма по черзі поставить відеокарту й мишку на кожне ядро і двічі заміряє затримки.\n\nТриває близько 5 хвилин. Весь цей час екран блиматиме, а мишка й клавіатура ненадовго відключатимуться. Рухай мишкою по колу до кінця.\n\nЗакрий ігри, браузер, запис і стрім, збережи роботу: через перезапуск відеокарти деякі програми можуть закритись."
                + (disk ? "\n\nПідключено USB-диск, тому перевірю лише відеокарту. Щоб підібрати й мишку, витягни диск." : "") + "\n\nEsc зупиняє підбір і повертає як було. Почати?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            tuning = true; tuneStop = false; Installing = true; var bar = (UIElement)root.FindName("Nav"); bar.IsEnabled = false;
            var res = new List<KeyValuePair<string, TuneResult>>(); string end = "Підбір завершено.";
            var box = Head("Підбір ядер", "Рухай мишкою по колу. Esc зупиняє і повертає початкові налаштування.");
            var msg = Text("Шукаю, до якого контролера підключено мишку…", 19, "Ink"); box.Children.Add(msg);
            box.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 8, Foreground = B("Accent"), Background = B("Bg2"), BorderThickness = new Thickness(0), Margin = new Thickness(0, 16, 0, 0) });
            onTick = null; page.Content = box; Focus();
            Func<string, Action<string>> say = who => s => Dispatcher.BeginInvoke(new Action(() => msg.Text = who + ", замір " + s));
            try
            {
                Dev usb = null; if (!disk) { var id = await MovingMouse(); usb = devs.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)); }
                int taken = -1;
                if (gpu != null)
                {
                    var r = await Task.Run(() => Tune.Device(gpu, Tune.Gpu, Enumerable.Range(1, n), () => tuneStop, say("Відеокарта")));
                    res.Add(new KeyValuePair<string, TuneResult>("Відеокарта", r)); taken = r.Best;
                }
                if (usb != null)
                {
                    var r = await Task.Run(() => Tune.Device(usb, Tune.Usb, Enumerable.Range(1, n).Where(c => c != taken), () => tuneStop, say("Мишка")));
                    res.Add(new KeyValuePair<string, TuneResult>("Мишка", r));
                }
                else if (!disk) end = "Мишку не перевірено: не вдалося визначити її USB-контролер. Запусти ще раз і рухай мишкою від самого початку.";
            }
            catch (OperationCanceledException) { end = "Підбір зупинено, початкове ядро цього пристрою повернуто."; }
            catch (Exception e) { end = "Підбір зупинено: " + e.Message; Engine.Log("ERROR tune " + e); }
            finally { tuning = false; Installing = false; bar.IsEnabled = true; }
            if (res.Count > 0) tuneShown = () => TuneTable(res);
            await Go("Пристрої"); Say(end);
        }

        UIElement TuneTable(List<KeyValuePair<string, TuneResult>> res)
        {
            var s = new StackPanel(); s.Children.Add(H("Результат підбору")); Func<int, string> nm = c => c < 0 ? "Авто" : "ядро " + c;
            foreach (var x in res)
            {
                var r = x.Value; var list = r.Trials.OrderBy(t => t.Score).Select(t => nm(t.Core) + ": " + (t.Runs.Count == 0 ? "немає даних" : t.Score.ToString("0.0") + " мкс"));
                var two = Two(x.Key, (r.Clear ? "Було " + nm(r.Before) + ", нове ядро швидше. " : "Помітної різниці немає, лишив як було. ") + "Похибка заміру " + r.Noise.ToString("0.0") + " мкс.\n" + string.Join(", ", list));
                two.Margin = new Thickness(0, 0, 16, 0); s.Children.Add(Row(null, two, Text(nm(r.Best), 19, r.Clear ? "Good" : "Ink")));
            }
            Cards(s); return s;
        }
    }

    // the whole selection logic with a pretend device; no real device is restarted
    public static class TuneTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            int at = -9; var truth = new Dictionary<int, double> { { -1, 20 }, { 1, 18 }, { 2, 9 }, { 3, 15 } }; double wob = 0.2;
            Func<int, double?> m = c => { wob = -wob; return truth[c] + wob; };
            var r = Tune.Run(-1, new[] { 1, 2, 3 }, c => at = c, m, () => false, s => { }); ck("clear winner chosen and set", r.Clear && r.Best == 2 && at == 2);
            truth[2] = 19.9; truth[1] = 20.1; truth[3] = 20;
            r = Tune.Run(-1, new[] { 1, 2, 3 }, c => at = c, m, () => false, s => { }); ck("no real difference keeps the current core", !r.Clear && at == -1);
            int k = 0;
            try { Tune.Run(3, new[] { 1, 2 }, c => at = c, m, () => ++k > 2, s => { }); ck("stop throws", false); } catch (OperationCanceledException) { ck("stop restores the original", at == 3); }
            bool threw = false; try { Tune.Run(3, new[] { 1, 2 }, c => at = c, c => null, () => false, s => { }); } catch (Exception) { threw = true; }
            ck("idle device refused, original restored", threw && at == 3);
            var d = Dev.Scan().First(x => x.Kind == "Відеокарта"); var all = Lat.Record(5); var v = Tune.Score(all, Tune.Gpu, -1, 300);
            ck("real GPU measurement", v != null); o.AppendLine("     gpu core " + d.Core + " score " + v);
            foreach (var g in all.Where(x => Tune.Gpu.Contains(x.Name.ToLower()) || Tune.Usb.Contains(x.Name.ToLower())).GroupBy(x => x.Name + " core " + x.Cpu / Hw.PerCore)) o.AppendLine("     " + g.Key + ": " + g.Count());
            ck("raw input name", Tune.Instance("\\\\?\\HID#VID_1&MI_02#8&2&0&0000#{378de44c}") == "HID\\VID_1&MI_02\\8&2&0&0000");
            using (var q = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_PointingDevice"))
                foreach (ManagementObject x in q.Get()) { var id = Convert.ToString(x["PNPDeviceID"]); var pci = Tune.PciParent(id); o.AppendLine("     mouse " + id + " -> " + pci); ck("mouse controller is in the list", Dev.Scan().Any(y => string.Equals(y.Id, pci, StringComparison.OrdinalIgnoreCase))); }
            o.AppendLine("     usb disk " + Tune.UsbDisk());
        }
    }
}
