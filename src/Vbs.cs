// Virtualization-based security: an optional switch and the real running state, with everything that keeps it on.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class VbsState { public int Status = -1; public List<int> Running = new List<int>(); public bool Policy, Locked, Hello, Keys, Memory, Off, Hyper, Waiting; }

    public static class Vbs
    {
        public const string Id = "vbs"; const string Dg = @"SYSTEM\CurrentControlSet\Control\DeviceGuard", Pol = @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", Lsa = @"SYSTEM\CurrentControlSet\Control\Lsa", Hvci = Dg + @"\Scenarios\HypervisorEnforcedCodeIntegrity", Mark = @"SOFTWARE\SharixOptimization"; static bool Is(string path, string name, int v) { return Engine.Same(Engine.Read("HKLM", path, name), v); }
        // a UEFI lock is set on purpose by whoever manages the PC: the program does not touch it
        public static bool UefiLock() { return Is(Dg, "Locked", 1) || Is(Hvci, "Locked", 1) || Is(Lsa, "LsaCfgFlags", 1) || Is(Pol, "LsaCfgFlags", 1) || Is(Pol, "HypervisorEnforcedCodeIntegrity", 1); }
        public static bool ByPolicy() { return Is(Pol, "EnableVirtualizationBasedSecurity", 1); }
        public static bool Faceit() { return System.IO.Directory.Exists(Care.FaceitDir()) || new[] { "FACEIT", "FACEITService" }.Any(s => Engine.Read("HKLM", @"SYSTEM\CurrentControlSet\Services\" + s, "Start") != null); }
        public static string Warn(bool faceit) { return (faceit ? "НЕ ВИМИКАЙ, якщо граєш на FACEIT: він у тебе встановлений, і без VBS античит може не пустити в гру. " : "Якщо граєш на FACEIT, не вимикай: без VBS його античит може не пустити в гру. ") + "Ще це послаблює захист Windows: шкідливій програмі легше дістатися ядра й паролів. Скільки це дасть FPS, невідомо. Якщо VBS увімкнено на сторінці FACEIT, те налаштування буде скасовано."; }
        public static Tweak Make(string group)
        {
            var t = new Tweak { Id = Id, Group = group, Title = "Вимкнути VBS (захист на основі віртуалізації)", Text = Warn(Faceit()), Recommended = false, Reboot = true, Risk = "care" };
            t.Ops.Add(new Op { Hive = "HKLM", Path = Dg, Name = "EnableVirtualizationBasedSecurity", Kind = RegistryValueKind.DWord, Value = 0, Default = null });
            // the FACEIT page writes the same value: only one of the two may hold it, otherwise undo of one breaks the other
            t.First = () => { if (UefiLock()) throw new Exception("VBS замкнено в UEFI, програма такий захист не знімає"); if (ByPolicy()) throw new Exception("VBS увімкнено політикою адміністратора"); foreach (var f in new[] { Care.Vbs(true), Care.Vbs(false) }) if (Engine.HasBackup(f.Id)) Engine.Undo(f); };
            t.After = Noted; return t;
        }
        // called before FACEIT switches VBS on
        public static void Release() { var t = Make(""); if (Engine.HasBackup(Id)) Engine.Undo(t); }
        static void Noted() { using (var k = Registry.LocalMachine.CreateSubKey(Mark)) k.SetValue("VbsChanged", DateTime.UtcNow.Ticks.ToString()); }
        static ManagementObject First(string scope, string q) { try { using (var s = new ManagementObjectSearcher(scope, q)) return s.Get().Cast<ManagementObject>().FirstOrDefault(); } catch (Exception e) { Engine.Log("vbs wmi: " + e.Message); return null; } }

        public static VbsState Read()
        {
            var s = new VbsState { Policy = ByPolicy(), Locked = UefiLock(), Hello = Is(Dg + @"\Scenarios\WindowsHello", "Enabled", 1), Keys = Is(Dg + @"\Scenarios\KeyGuard\Status", "KeyGuardEnabled", 1), Memory = Is(Hvci, "Enabled", 1), Off = Is(Dg, "EnableVirtualizationBasedSecurity", 0) };
            var d = First(@"root\Microsoft\Windows\DeviceGuard", "SELECT * FROM Win32_DeviceGuard"); if (d != null) { s.Status = Convert.ToInt32(d["VirtualizationBasedSecurityStatus"]); var a = d["SecurityServicesRunning"] as Array; if (a != null) s.Running = a.Cast<object>().Select(Convert.ToInt32).Where(x => x != 0).ToList(); }
            if (s.Status == 2) s.Hyper = First(@"root\cimv2", "SELECT Name FROM Win32_OptionalFeature WHERE InstallState=1 AND (Name='Microsoft-Hyper-V' OR Name='VirtualMachinePlatform' OR Name='HypervisorPlatform')") != null;
            long at; var os = First(@"root\cimv2", "SELECT LastBootUpTime FROM Win32_OperatingSystem"); if (long.TryParse(Engine.Read("HKLM", Mark, "VbsChanged") as string, out at) && os != null) s.Waiting = ManagementDateTimeConverter.ToDateTime(Convert.ToString(os["LastBootUpTime"])).ToUniversalTime().Ticks < at; return s;
        }
        static string Service(int n) { return n == 1 ? "Credential Guard (захист паролів)" : n == 2 ? "цілісність пам'яті" : n == 3 || n == 4 ? "захищений запуск System Guard" : n == 5 || n == 6 ? "захист стека ядра" : "служба захисту " + n; }
        // what works through VBS right now or asks for it
        public static List<string> Holds(VbsState s)
        {
            var l = s.Running.Select(Service).Distinct().ToList(); if (s.Memory && !s.Running.Contains(2)) l.Add("цілісність пам'яті, увімкнена в налаштуваннях"); if (s.Locked) l.Add("замок UEFI"); if (s.Policy) l.Add("політика адміністратора"); if (s.Keys) l.Add("ізоляція ключів Windows"); if (s.Hello) l.Add("захист Windows Hello"); if (s.Hyper) l.Add("Hyper-V або платформа віртуальних машин"); return l;
        }
        public static string Title(VbsState s) { return s.Status == 2 ? "VBS зараз працює" : s.Status == 1 ? "VBS увімкнено, але зараз не працює" : s.Status == 0 ? "VBS зараз не працює" : "Стан VBS не вдалося прочитати"; }
        public static string Say(VbsState s)
        {
            if (s.Status < 0) return "Windows не відповіла на запит"; var h = Holds(s); var why = h.Count == 0 ? "" : " Можуть тримати: " + string.Join("; ", h) + ".";
            if (s.Waiting && s.Off != (s.Status == 0)) return "Зміну записано, вона запрацює після перезавантаження."; if (s.Off && s.Status == 2) return "Вимкнено в налаштуваннях, але після перезавантаження VBS усе одно працює." + why + " Програма цих захистів не знімає."; if (s.Status == 2) return "Це справжній стан, а не запис у реєстрі." + why; return "Це справжній стан, а не запис у реєстрі." + (s.Off ? "" : " Програма VBS не вимикала.");
        }
    }

    public partial class Shell
    {
        async Task VbsPart(StackPanel p) { bool fc = false; var s = await Task.Run(() => { fc = Vbs.Faceit(); return Vbs.Read(); }); p.Children.Add(H("Стан VBS")); var t = Two(Vbs.Title(s), Vbs.Say(s) + (!fc ? "" : s.Status == 2 ? " Для FACEIT так і треба." : " Для FACEIT VBS потрібен: увімкни його на сторінці «FACEIT».")); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, Text(s.Status == 2 ? "працює" : s.Status < 0 ? "невідомо" : "не працює", 15, s.Status < 0 ? "Warn" : "Ink"))); }
    }

    // works on private keys; the real state is only read
    public static class VbsTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            var all = Catalog.Build(); var t = all.FirstOrDefault(x => x.Id == Vbs.Id); ck("VBS: optional, with a warning", t != null && !t.Recommended && t.Risk == "care" && t.Reboot && t.Ops.Count == 1 && Engine.Same(t.Ops[0].Value, 0)); ck("VBS: never in the batch, not even as a choice", !Batch.Default(t) && Batch.Weakens(t) && !Batch.Offer(all, x => 0).Contains(t) && !Batch.Default(new Tweak { Id = Vbs.Id, Recommended = true }));
            ck("VBS: same value as the FACEIT fix", Care.Vbs(false).Ops.Any(x => x.Id == t.Ops[0].Id) && !all.First(x => x.Id == "hvci").Ops.Any(x => x.Id == t.Ops[0].Id));
            var s = new VbsState { Status = 2, Off = true, Hello = true }; ck("VBS: still running after a restart is said", Vbs.Say(s).Contains("усе одно працює") && Vbs.Say(s).Contains("Windows Hello")); s.Waiting = true; ck("VBS: waits for the restart", Vbs.Say(s).Contains("після перезавантаження")); ck("VBS: really off", Vbs.Title(new VbsState { Status = 0, Off = true }) == "VBS зараз не працює" && !Vbs.Say(new VbsState { Status = 0, Off = true }).Contains("усе одно")); ck("VBS: unreadable is said", Vbs.Title(new VbsState()).Contains("не вдалося")); ck("VBS: reasons named", Vbs.Holds(new VbsState { Running = { 1, 2 }, Locked = true, Policy = true }).Count == 4);
            ck("VBS: FACEIT comes first in the warning", Vbs.Warn(true).StartsWith("НЕ ВИМИКАЙ, якщо граєш на FACEIT") && Vbs.Warn(false).StartsWith("Якщо граєш на FACEIT") && t.Text == Vbs.Warn(Vbs.Faceit())); o.AppendLine("     faceit installed: " + Vbs.Faceit());
            // the order of a tweak's steps, on a private key
            const string T = @"Software\SharixVbsTest"; string store = Engine.Store; Engine.Store = @"SOFTWARE\SharixOptimization\VbsSelfTest"; try { var log = ""; var x = new Tweak { Id = "x", Title = "x" }; x.Ops.Add(new Op { Hive = "HKCU", Path = T, Name = "v", Kind = RegistryValueKind.DWord, Value = 0 }); x.First = () => { log += Engine.Read("HKCU", T, "v") ?? "none"; throw new Exception("lock"); }; bool no = false; try { Engine.Apply(x); } catch (Exception) { no = true; } ck("VBS: a lock stops the change before anything is written", no && log == "none" && Engine.Read("HKCU", T, "v") == null && !Engine.HasBackup("x")); } finally { Registry.CurrentUser.DeleteSubKeyTree(T, false); Registry.LocalMachine.DeleteSubKeyTree(Engine.Store, false); Engine.Store = store; }
            var w = System.Diagnostics.Stopwatch.StartNew(); var real = Vbs.Read(); o.AppendLine("     " + Vbs.Title(real) + " | " + Vbs.Say(real) + " | " + w.ElapsedMilliseconds + " ms"); ck("VBS: real state read", real.Status >= 0);
        }
    }
}
