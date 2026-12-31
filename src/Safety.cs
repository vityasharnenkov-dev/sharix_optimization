// A Windows restore point is made before anything on the PC is changed. Without one the change does not start, unless the user agrees.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class RestorePoint { public uint Id; public DateTime At; public string Name; }

    public static class Safety
    {
        public static bool Off;                              // self-tests only
        public static Func<string, bool> Ask;                // reason -> continue without a point?
        public static Action<string> Tell;
        public static Func<string, RestorePoint> Maker = Create; public static Func<List<RestorePoint>> Lister = List;
        public const string Prefix = "Sharix Optimization: "; const int Series = 30; const string Reg = @"SOFTWARE\SharixOptimization", Sr = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
        static readonly object gate = new object(); [ThreadStatic] static int depth; static DateTime skipUntil;

        public static bool Each
        {
            get { return Engine.Same(Engine.Read("HKLM", Reg, "PointEveryChange"), 1); }
            set { using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(Reg)) k.SetValue("PointEveryChange", value ? 1 : 0, RegistryValueKind.DWord); }
        }
        // several changes made by one press share one point
        class Scope : IDisposable { public Scope() { depth++; } public void Dispose() { depth--; } }
        public static IDisposable Once(string what) { Before(what); return new Scope(); }

        public static void Before(string what)
        {
            if (Off || depth > 0) return;
            lock (gate)
            {
                if (!Each) { if (DateTime.Now < skipUntil) return; try { if (Lister().Any(p => p.Name.StartsWith(Prefix) && p.At > DateTime.Now.AddMinutes(-Series) && p.At < DateTime.Now.AddMinutes(5))) return; } catch (Exception e) { Engine.Log("restore points: " + e.Message); } }
                string why; if (Tell != null) Tell("Створюю точку відновлення Windows, до хвилини…");
                try { var p = Maker(what); Engine.Log("restore point " + p.Id + ": " + p.Name); if (Tell != null) Tell("Точку відновлення створено. Роблю зміну…"); return; } catch (Exception e) { why = e.Message; Engine.Log("ERROR restore point: " + e); }
                if (Ask == null || !Ask(why)) throw new Exception("зміну скасовано, бо точку відновлення не створено (" + why + ")");
                skipUntil = DateTime.Now.AddMinutes(Series); Engine.Log("the user continued without a restore point");
            }
        }

        public static List<RestorePoint> List()
        {
            var l = new List<RestorePoint>(); using (var q = new ManagementObjectSearcher(@"root\default", "SELECT * FROM SystemRestore"))
                foreach (ManagementObject o in q.Get()) { DateTime t; try { var s = Convert.ToString(o["CreationTime"]); t = DateTime.SpecifyKind(DateTime.ParseExact(s.Substring(0, 14), "yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc).ToLocalTime(); } catch (Exception) { t = DateTime.MinValue; } l.Add(new RestorePoint { Id = Convert.ToUInt32(o["SequenceNumber"]), At = t, Name = Convert.ToString(o["Description"]) }); }
            return l.OrderByDescending(p => p.At).ToList();
        }
        public static RestorePoint Create(string what)
        {
            var name = Prefix + (what.Length > 80 ? what.Substring(0, 80) : what); var from = DateTime.Now.AddMinutes(-1); string drive = Path.GetPathRoot(Environment.SystemDirectory);
            if (Engine.Same(Engine.Read("HKLM", @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", "DisableSR"), 1)) throw new Exception("відновлення системи заборонене політикою Windows");
            foreach (var s in new[] { "VSS", "swprv" }) if (Engine.Same(Engine.Read("HKLM", @"SYSTEM\CurrentControlSet\Services\" + s, "Start"), 4)) Engine.Run("sc.exe", "config " + s + " start= demand", true);
            using (var c = new ManagementClass(@"root\default", "SystemRestore", null))
            {
                if (Engine.Same(Engine.Read("HKLM", Sr, "RPSessionInterval"), 0)) { Engine.Log("system restore was off, turning it on for " + drive); Call(c, "Enable", "Drive", drive); }
                // Windows silently skips a second point within a day unless this value is zero
                object old = Engine.Read("HKLM", Sr, "SystemRestorePointCreationFrequency");
                using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(Sr))
                {
                    if (!Engine.Same(old, 0)) k.SetValue("SystemRestorePointCreationFrequency", 0, RegistryValueKind.DWord);
                    try { using (var a = c.GetMethodParameters("CreateRestorePoint")) { a["Description"] = name; a["RestorePointType"] = 12; a["EventType"] = 100; using (var res = c.InvokeMethod("CreateRestorePoint", a, new InvokeMethodOptions { Timeout = TimeSpan.FromMinutes(4) })) Code(Convert.ToUInt32(res["ReturnValue"])); } }
                    finally { if (old == null) k.DeleteValue("SystemRestorePointCreationFrequency", false); else if (!Engine.Same(old, 0)) k.SetValue("SystemRestorePointCreationFrequency", old, RegistryValueKind.DWord); }
                }
            }
            // believe only a point that is really in the list
            for (int i = 0; i < 20; i++) { var p = List().FirstOrDefault(x => x.Name == name && x.At > from); if (p != null) return p; Thread.Sleep(500); }
            throw new Exception("Windows не створила точку");
        }
        static void Call(ManagementClass c, string m, string arg, object v) { using (var a = c.GetMethodParameters(m)) { a[arg] = v; using (var r = c.InvokeMethod(m, a, null)) Code(Convert.ToUInt32(r["ReturnValue"])); } }
        static void Code(uint r) { if (r == 0) return; throw new Exception(r == 1058 ? "відновлення системи вимкнене" : r == 112 ? "на диску замало місця" : "код Windows " + r); }
    }

    public partial class Shell
    {
        void SafetySetup()
        {
            Safety.Tell = s => Dispatcher.BeginInvoke(new Action(() => Say(s)));
            Safety.Ask = why => (bool)Dispatcher.Invoke(new Func<bool>(() => MessageBox.Show(this, "Точку відновлення Windows не створено: " + why + ".\n\nЯкщо продовжити, повернути систему цілком не вийде. Лишиться тільки скасування в самій програмі.\n\nЗробити зміну без точки?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes));
        }
        async Task PointsPart(StackPanel p)
        {
            List<RestorePoint> l = null; string err = null; bool each = false; await Task.Run(() => { each = Safety.Each; try { l = Safety.List(); } catch (Exception e) { err = e.Message; } }); p.Children.Add(H("Точки відновлення")); var chips = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var x in new[] { false, true }) { bool v = x; var c = new RadioButton { Content = v ? "Перед кожною зміною" : "Перед серією змін", GroupName = "points", Style = (Style)root.FindResource("Chip"), IsChecked = each == v }; c.Click += async (s, e) => { if (await Work("Зберігаю…", () => Safety.Each = v, v ? "Кожна зміна отримає свою точку. Старі точки Windows видалятиме швидше." : "Одна точка на всі зміни протягом 30 хвилин.")) each = v; }; chips.Children.Add(c); }
            var t = Two("Програма завжди робить точку перед змінами", "Серія це всі зміни за 30 хвилин: так початковий стан зберігається довше. Окрема точка на кожну зміну займає до хвилини і швидше витісняє старі."); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, chips));
            var b = new StackPanel { Orientation = Orientation.Horizontal }; var mk = Btn("Створити зараз", false, async () => { bool ok = await Work("Створюю точку відновлення, до хвилини…", () => Safety.Create("вручну"), ""); if (ok) { await Go("Виправлення"); Say("Точку відновлення створено."); } }); mk.Margin = new Thickness(0, 0, 10, 0); b.Children.Add(mk); b.Children.Add(Btn("Повернути систему…", false, () => { Process.Start(Path.Combine(Environment.SystemDirectory, "rstrui.exe")); return Task.FromResult(0); }));
            var list = Two(err != null ? "Список точок не прочитався: " + err : l.Count == 0 ? "Точок ще немає" : "Є точок: " + l.Count, l == null ? null : string.Join("\n", l.Take(6).Select(x => x.At.ToString("dd.MM.yyyy HH:mm") + "  " + x.Name))); list.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, list, b));
        }
    }

    public static class SafetyTest
    {
        public static void Run(Action<string, bool> ck, System.Text.StringBuilder o)
        {
            // rules with a pretend Windows
            var made = new List<RestorePoint>(); bool fail = false; Safety.Maker = w => { if (fail) throw new Exception("тест"); var p = new RestorePoint { Id = (uint)made.Count + 1, At = DateTime.Now, Name = Safety.Prefix + w }; made.Add(p); return p; }; Safety.Lister = () => made.ToList(); bool each = Safety.Each, off = Safety.Off; var ask = Safety.Ask; Safety.Off = false; object raw = Engine.Read("HKLM", @"SOFTWARE\SharixOptimization", "PointEveryChange");
            try
            {
                Safety.Each = false; Safety.Before("a"); Safety.Before("b"); ck("a series shares one point", made.Count == 1); made[0].At = DateTime.Now.AddMinutes(-31); Safety.Before("c"); ck("a new series gets a new point", made.Count == 2);
                Safety.Each = true; Safety.Before("d"); Safety.Before("e"); ck("every change gets its own point", made.Count == 4); using (Safety.Once("f")) { Safety.Before("g"); Safety.Before("h"); } ck("one press = one point", made.Count == 5);
                fail = true; bool done = false, threw = false; Safety.Ask = w => false; try { Safety.Before("i"); done = true; } catch (Exception) { threw = true; } ck("no point, no change", threw && !done); Safety.Ask = null; threw = false; try { Safety.Before("i"); } catch (Exception) { threw = true; } ck("nobody to ask, no change", threw); Safety.Ask = w => true; Safety.Before("j"); ck("the user may continue", true);
                Safety.Ask = w => false; var t = new Tweak { Id = "game:sharixsafety", Title = "t" }; t.Ops.Add(new Op { Hive = "HKCU", Path = @"Software\SharixSafetyTest", Name = "v", Kind = RegistryValueKind.DWord, Value = 1 }); threw = false; try { Engine.Apply(t); } catch (Exception) { threw = true; } ck("a tweak is not written without a point", threw && Engine.Read("HKCU", @"Software\SharixSafetyTest", "v") == null && !Engine.HasBackup(t.Id));
            }
            finally { Safety.Maker = Safety.Create; Safety.Lister = Safety.List; Safety.Off = off; Safety.Ask = ask; using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(@"SOFTWARE\SharixOptimization")) if (raw == null) k.DeleteValue("PointEveryChange", false); else k.SetValue("PointEveryChange", raw, RegistryValueKind.DWord); Registry.CurrentUser.DeleteSubKeyTree(@"Software\SharixSafetyTest", false); }
            // one real point
            object freq = Engine.Read("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestorePointCreationFrequency"); var w0 = Stopwatch.StartNew(); var real = Safety.Create("перевірка програми"); ck("real restore point created", real.Id > 0 && Math.Abs((DateTime.Now - real.At).TotalMinutes) < 3); ck("Windows setting put back", Engine.Same(freq, Engine.Read("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestorePointCreationFrequency"))); o.AppendLine("     took " + w0.Elapsed.TotalSeconds.ToString("0.0") + " s: " + real.Id + " " + real.At + " " + real.Name); foreach (var p in Safety.List()) o.AppendLine("     " + p.Id + " " + p.At + " " + p.Name);
        }
    }
}
