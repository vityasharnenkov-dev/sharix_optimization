// Install and uninstall. The setup file is this same program under another name, so there is only one thing to build and to trust.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace Sharix
{
    public static class Installer
    {
        const string ExeName = "Sharix Optimization.exe", Site = "https://vityasharnenkov-dev.github.io/sharix_optimization/";
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sharix Optimization"), Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SharixOptimization", Settings = @"SOFTWARE\SharixOptimization", Menu = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Data = Path.GetDirectoryName(Engine.LogFile);
        public static string Exe { get { return Path.Combine(Dir, ExeName); } }
        static string Me { get { return Assembly.GetExecutingAssembly().Location; } }
        public static bool Installed { get { return File.Exists(Exe) && Apps.KeyExists("HKLM", Key); } }
        public static bool Here { get { return string.Equals(Path.GetFullPath(Me), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase); } }
        public static bool Wanted(string[] a) { return a.Contains("--install") || (a.Length == 0 && Regex.IsMatch(Path.GetFileName(Me), @"setup", RegexOptions.IgnoreCase)); }
        static RegistryKey Lm() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }

        static void Link(string file, string target)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell"); var sh = Activator.CreateInstance(t); var l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { file }); Action<string, string> set = (n, v) => l.GetType().InvokeMember(n, BindingFlags.SetProperty, null, l, new object[] { v });
            set("TargetPath", target); set("WorkingDirectory", Path.GetDirectoryName(target)); set("Description", "Налаштування ПК для ігор"); l.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
        }
        static string LinkName { get { return "Sharix Optimization.lnk"; } }
        // other running copies of the installed program; the file itself can be replaced even when it runs
        static void CloseOthers() { int me = Process.GetCurrentProcess().Id; foreach (var p in Process.GetProcessesByName("Sharix Optimization")) using (p) try { if (p.Id == me || !string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) continue; p.CloseMainWindow(); if (!p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(3000); } } catch (Exception e) { Engine.Log("close copy: " + e.Message); } }

        public static void Install(string source, bool desktop)
        {
            Directory.CreateDirectory(Dir); if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase))
            {
                CloseOthers(); string part = Exe + ".new"; File.Copy(source, part, true); if (File.Exists(Exe)) { var old = Exe + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".old"; File.Move(Exe, old); try { File.Move(part, Exe); } catch (Exception) { File.Move(old, Exe); throw; } try { File.Delete(old); } catch (Exception) { } } else File.Move(part, Exe);
            }
            Link(Path.Combine(Menu, LinkName), Exe); var d = Path.Combine(Desktop, LinkName); if (desktop) Link(d, Exe); else if (File.Exists(d)) File.Delete(d); Register(); Engine.Log("installed " + Updater.Show(Updater.Current) + " to " + Dir);
        }
        // the line in the Windows list of programs; also refreshed after every self-update
        public static void Register()
        {
            using (var r = Lm()) using (var k = r.CreateSubKey(Key))
            {
                Action<string, object> s = (n, v) => k.SetValue(n, v, v is int ? RegistryValueKind.DWord : RegistryValueKind.String); s("DisplayName", "Sharix Optimization"); s("DisplayVersion", Updater.Show(Updater.Current)); s("Publisher", "Sharix"); s("DisplayIcon", Exe); s("InstallLocation", Dir); s("UninstallString", "\"" + Exe + "\" --uninstall"); s("QuietUninstallString", "\"" + Exe + "\" --uninstall --quiet"); s("URLInfoAbout", Site); s("NoModify", 1); s("NoRepair", 1); s("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024)); if (k.GetValue("InstallDate") == null) s("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }
        }

        // puts back every value the program has changed, exactly as it was before the first change
        public static List<string> UndoAll(string store, bool custom)
        {
            var bad = new List<string>(); string[] ids; using (var r = Lm()) using (var k = r.OpenSubKey(store)) ids = k == null ? new string[0] : k.GetValueNames(); var js = new JavaScriptSerializer(); List<Tweak> cat = null;
            foreach (var id in ids)
                try
                {
                    foreach (var s in js.Deserialize<List<Saved>>(Convert.ToString(Engine.Read("HKLM", store, id))))
                    {
                        if (s.Id == "custom") { if (!custom) continue; if (cat == null) cat = Catalog.Build(); var t = cat.FirstOrDefault(x => x.Id == id); if (t != null && t.CustomUndo != null) t.CustomUndo(s.Data); continue; }
                        Engine.Restore(s);
                    }
                    using (var r = Lm()) using (var k = r.OpenSubKey(store, true)) if (k != null) k.DeleteValue(id, false); Engine.Log("restored " + id);
                }
                catch (Exception e) { bad.Add(id); Engine.Log("ERROR restore " + id + ": " + e.Message); }
            return bad;
        }
        // tweaks = also put Windows settings back; data = also delete history, journal and saved copies
        public static List<string> Uninstall(bool tweaks, bool data, Action<string> say)
        {
            var bad = new List<string>(); if (tweaks) { say("Створюю точку відновлення й повертаю налаштування Windows…"); Safety.Before("видалення програми"); bad = UndoAll(Settings + @"\Backup", true); }
            if (Settings == @"SOFTWARE\SharixOptimization") try { SetupPc.Forget(); } catch (Exception e) { Engine.Log("driver setup: " + e.Message); }
            say("Прибираю програму…"); CloseOthers(); if (Engine.Store == @"SOFTWARE\SharixOptimization\Backup" && Settings == @"SOFTWARE\SharixOptimization") { try { Cores.Off(); } catch (Exception e) { Engine.Log("cores: " + e.Message); } try { FastAlt.Leave(); } catch (Exception e) { Engine.Log("screen mode: " + e.Message); } try { Clock.Remove(); } catch (Exception e) { Engine.Log("gpu clock: " + e.Message); } if (tweaks || bad.Count == 0) try { if (TimerTask.Xml(TimerTask.OwnTask) != "" && tweaks) { Engine.Run("schtasks.exe", "/end /tn " + TimerTask.OwnTask, false); Engine.Run("schtasks.exe", "/delete /f /tn " + TimerTask.OwnTask, true); } } catch (Exception e) { Engine.Log("timer: " + e.Message); } }
            foreach (var l in new[] { Path.Combine(Menu, LinkName), Path.Combine(Desktop, LinkName) }) try { if (File.Exists(l)) File.Delete(l); } catch (Exception e) { Engine.Log("shortcut: " + e.Message); }
            bool timerStays = File.Exists(Path.Combine(Dir, "SharixTimer.exe")) && Process.GetProcessesByName("SharixTimer").Length > 0;
            foreach (var d in new[] { "Drivers", "Update" }.Concat(data ? new[] { "Removed" } : new string[0])) try { var p = Path.Combine(Dir, d); if (Directory.Exists(p)) Directory.Delete(p, true); } catch (Exception e) { Engine.Log("folder " + d + ": " + e.Message); }
            foreach (var f in Directory.Exists(Dir) ? Directory.GetFiles(Dir).Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(SharixCores\.exe|SharixTimer\.exe|Sharix.*\.xml|Sharix Optimization\.exe(\..*)?)$", RegexOptions.IgnoreCase)) : new string[0]) { if (timerStays && f.EndsWith("SharixTimer.exe")) continue; try { File.Delete(f); } catch (Exception) { } }           // the running file goes last, see Finish
            if (Settings == @"SOFTWARE\SharixOptimization") try { Cs2Guard.Recover(); } catch (Exception e) { Engine.Log("cs2 settings: " + e.Message); }
            using (var r = Lm()) { r.DeleteSubKeyTree(Key, false); if (tweaks && bad.Count == 0) r.DeleteSubKeyTree(Settings, false); } if (data && Directory.Exists(Data)) try { Directory.Delete(Data, true); } catch (Exception) { } return bad;
        }
        // a running program cannot delete itself: a small command waits for it to close; the folder goes only when it is empty
        public static void Finish() { if (!File.Exists(Exe) && !Directory.Exists(Dir)) return; Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 4 127.0.0.1 >nul & del /q \"" + Exe + "\" & rmdir \"" + Dir + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory }); }

        public static int Start(string[] a)
        {
            bool quiet = a.Contains("--quiet"), remove = a.Contains("--uninstall"); if (quiet) { try { if (remove) { Safety.Ask = w => true; Uninstall(false, false, s => { }); Finish(); } else Install(Me, !a.Contains("--no-desktop")); return 0; } catch (Exception e) { Engine.Log("ERROR setup: " + e); return 1; } }
            var app = new Application(); Theme.Apply(app); app.DispatcherUnhandledException += (s, e) => { Engine.Log("CRASH setup " + e.Exception); Msg.Show(e.Exception.Message, "Sharix Optimization"); e.Handled = true; }; return app.Run(new SetupWindow(remove));
        }
    }

    // one window for both jobs, in the look of the program
    public class SetupWindow : Window
    {
        readonly Grid res; readonly StackPanel body = new StackPanel(); readonly TextBlock status; readonly StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) }; bool busy;
        Brush B(string k) { return (Brush)res.FindResource(k); }
        TextBlock T(string s, double size, string b) { return new TextBlock { Text = s, FontSize = size, Foreground = B(b), TextWrapping = TextWrapping.Wrap }; }
        Button Btn(string s, bool main, Func<Task> act) { var b = new Button { Content = s, Style = (Style)res.FindResource(main ? "Primary" : "Plain"), Margin = new Thickness(0, 0, 10, 0), FontSize = 15, Padding = new Thickness(20, 11, 20, 11) }; b.Click += async (x, e) => { if (!busy) await act(); }; return b; }
        CheckBox Opt(string t, bool on) { var c = new CheckBox { Content = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, MaxWidth = 430 }, IsChecked = on, Style = (Style)res.FindResource(typeof(CheckBox)), Margin = new Thickness(0, 12, 0, 0) }; System.Windows.Automation.AutomationProperties.SetName(c, t); return c; }
        void Say(string s) { Dispatcher.BeginInvoke(new Action(() => status.Text = s)); }

        public SetupWindow(bool remove)
        {
            res = Theme.Res; Title = "Sharix Optimization"; Width = 620; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Closing += (a, b) => { if (busy) b.Cancel = true; }; status = T("", 14, "Muted"); status.Margin = new Thickness(0, 14, 0, 0); var p = new StackPanel { Margin = new Thickness(30, 26, 30, 28) }; p.Children.Add(new Mech("Sharix Optimization", 22, Brushes.White, B("Accent"), 7)); body.Margin = new Thickness(0, 12, 0, 0); p.Children.Add(body); p.Children.Add(status); p.Children.Add(buttons); Theme.Frame(this, p, remove ? "Видалення програми" : "Встановлення", Close); if (remove) Remove(); else Setup();
        }
        void Setup()
        {
            bool upd = Installer.Installed; body.Children.Add(T(upd ? "Оновити встановлену програму до версії " + Updater.Show(Updater.Current) + "." : "Програма встановиться для всіх користувачів і далі оновлюватиметься сама.", 16, "Ink")); var where = T("Папка: " + Installer.Dir, 13, "Muted"); where.Margin = new Thickness(0, 6, 0, 6); body.Children.Add(where); var desk = Opt("Ярлик на робочому столі", true); var run = Opt("Відкрити програму після встановлення", true); body.Children.Add(desk); body.Children.Add(run); status.Text = "Саме встановлення нічого не міняє у Windows. Твіки ти вмикаєш сам.";
            buttons.Children.Add(Btn(upd ? "Оновити" : "Встановити", true, async () =>
            {
                busy = true; IsEnabled = false; bool d = desk.IsChecked == true; Say("Встановлюю…"); string err = null; try { await Task.Run(() => Installer.Install(Assembly.GetExecutingAssembly().Location, d)); } catch (Exception e) { err = e.Message; Engine.Log("ERROR install: " + e); } busy = false; IsEnabled = true; if (err != null) { Say("Не встановилось: " + err + " " + Help.Hint(err)); return; }
                if (run.IsChecked == true) { Process.Start(new ProcessStartInfo(Installer.Exe) { UseShellExecute = true }); Close(); return; } buttons.Children.Clear(); buttons.Children.Add(Btn("Готово", true, () => { Close(); return Task.FromResult(0); })); Say("Встановлено. Програма є в меню «Пуск». Файл інсталятора можна видалити.");
            })); buttons.Children.Add(Btn("Скасувати", false, () => { Close(); return Task.FromResult(0); }));
        }
        void Remove()
        {
            body.Children.Add(T("Видалити Sharix Optimization з цього ПК?", 16, "Ink")); var tw = Opt("Повернути налаштування Windows, які змінила програма", true); var da = Opt("Видалити історію бенчмарків, журнал і збережені копії реєстру", false); body.Children.Add(tw); body.Children.Add(da); status.Text = "Без першої галочки твіки лишаться ввімкненими. Драйвери й видалені програми не повертаються.";
            Safety.Tell = Say; Safety.Ask = w => (bool)Dispatcher.Invoke(new Func<bool>(() => Msg.Show(this, "Точку відновлення не створено: " + w + ". Продовжити без неї?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes));
            buttons.Children.Add(Btn("Видалити", true, async () =>
            {
                busy = true; IsEnabled = false; bool t = tw.IsChecked == true, d = da.IsChecked == true; string err = null; List<string> bad = null; try { bad = await Task.Run(() => Installer.Uninstall(t, d, Say)); } catch (Exception e) { err = e.Message; Engine.Log("ERROR uninstall: " + e); } busy = false; IsEnabled = true; if (err != null) { Say("Не видалилось: " + err); return; }
                Installer.Finish(); buttons.Children.Clear(); buttons.Children.Add(Btn("Закрити", true, () => { Close(); return Task.FromResult(0); })); Say(bad.Count == 0 ? "Програму видалено." + (t ? " Перезавантаж ПК, щоб налаштування Windows повернулись повністю." : "") : "Програму видалено, але " + bad.Count + " налаштувань Windows не повернулись. Скористайся точкою відновлення.");
            })); buttons.Children.Add(Btn("Скасувати", false, () => { Close(); return Task.FromResult(0); }));
        }
    }

    public partial class Shell
    {
        // offered while the program runs from Downloads or another loose place
        void InstallPart(StackPanel p)
        {
            if (Installer.Here || Installer.Installed) return; p.Children.Add(H("Встановлення")); var t = Two("Програма ще не встановлена на цьому ПК", "Зараз вона працює з " + System.IO.Path.GetDirectoryName(Updater.Exe) + ". Після встановлення буде в меню «Пуск» і в списку програм Windows"); t.Margin = new Thickness(0, 0, 16, 0);
            p.Children.Add(Row(null, t, Btn("Встановити", true, async () => { if (job != "" || stressBusy || benchBusy || Installing) { Say("Зачекай, поки закінчиться поточна дія."); return; } bool ok = await Work("Встановлюю…", () => Installer.Install(Updater.Exe, true), ""); if (!ok) return; Process.Start(new ProcessStartInfo(Installer.Exe) { UseShellExecute = true }); Application.Current.Shutdown(); })));
        }
    }

    public static class InstallTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            string root = Path.Combine(Path.GetTempPath(), "SharixInstallTest"), d0 = Installer.Dir, k0 = Installer.Key, s0 = Installer.Settings, m0 = Installer.Menu, t0 = Installer.Desktop, a0 = Installer.Data; const string test = @"SOFTWARE\SharixInstallTest"; if (Directory.Exists(root)) Directory.Delete(root, true); foreach (var x in new[] { "menu", "desk", "data" }) Directory.CreateDirectory(Path.Combine(root, x));
            try
            {
                Installer.Dir = Path.Combine(root, "app"); Installer.Key = test + @"\Un"; Installer.Settings = test + @"\Set"; Installer.Menu = Path.Combine(root, "menu"); Installer.Desktop = Path.Combine(root, "desk"); Installer.Data = Path.Combine(root, "data"); string src = Path.Combine(root, "Sharix Setup.exe"), menu = Path.Combine(root, "menu", "Sharix Optimization.lnk"), desk = Path.Combine(root, "desk", "Sharix Optimization.lnk"); File.WriteAllText(src, "one"); ck("not installed at first", !Installer.Installed);
                Installer.Install(src, true); ck("file, shortcuts and Windows record", File.ReadAllText(Installer.Exe) == "one" && File.Exists(menu) && File.Exists(desk) && Installer.Installed && Engine.Same(Engine.Read("HKLM", Installer.Key, "UninstallString"), "\"" + Installer.Exe + "\" --uninstall"));
                File.WriteAllText(src, "two"); using (var hold = new FileStream(Installer.Exe, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) Installer.Install(src, false); ck("installing over a running copy", File.ReadAllText(Installer.Exe) == "two"); ck("desktop shortcut only when wanted", !File.Exists(desk) && File.Exists(menu));
                // two changed values and one that did not exist
                using (var k = Registry.LocalMachine.CreateSubKey(test + @"\Val")) { k.SetValue("num", 5); k.SetValue("added", 1); k.SetValue("bin", new byte[] { 9 }, RegistryValueKind.Binary); } var js = new JavaScriptSerializer(); using (var k = Registry.LocalMachine.CreateSubKey(Installer.Settings + @"\Backup")) { k.SetValue("mmcss", js.Serialize(new[] { new Saved { Id = "HKLM|" + test + @"\Val|num", Existed = true, Kind = (int)RegistryValueKind.DWord, Data = "2" }, new Saved { Id = "HKLM|" + test + @"\Val|added", Existed = false } })); k.SetValue("net:x", js.Serialize(new[] { new Saved { Id = "HKLM|" + test + @"\Val|bin", Existed = true, Kind = (int)RegistryValueKind.Binary, Data = Convert.ToBase64String(new byte[] { 1, 2 }) } })); }
                Directory.CreateDirectory(Path.Combine(Installer.Dir, "Drivers")); Directory.CreateDirectory(Path.Combine(Installer.Dir, "Removed")); File.WriteAllText(Path.Combine(Installer.Dir, "Removed", "a.reg"), "x"); File.WriteAllText(Path.Combine(Installer.Dir, "foreign.txt"), "x"); var bad = Installer.Uninstall(true, false, s => { });
                ck("settings put back exactly", bad.Count == 0 && Engine.Same(Engine.Read("HKLM", test + @"\Val", "num"), 2) && Engine.Read("HKLM", test + @"\Val", "added") == null && Engine.Same(Engine.Read("HKLM", test + @"\Val", "bin"), new byte[] { 1, 2 })); ck("program, shortcuts and record removed", !File.Exists(Installer.Exe) && !File.Exists(menu) && !Apps.KeyExists("HKLM", Installer.Key) && !Directory.Exists(Path.Combine(Installer.Dir, "Drivers"))); ck("saved copies and foreign files stay", File.Exists(Path.Combine(Installer.Dir, "Removed", "a.reg")) && File.Exists(Path.Combine(Installer.Dir, "foreign.txt")) && Directory.Exists(Installer.Data));
                Installer.Install(src, true); Installer.Uninstall(false, true, s => { }); ck("history deleted only when asked", !Directory.Exists(Installer.Data) && !Directory.Exists(Path.Combine(Installer.Dir, "Removed")));
            }
            finally { Installer.Dir = d0; Installer.Key = k0; Installer.Settings = s0; Installer.Menu = m0; Installer.Desktop = t0; Installer.Data = a0; Registry.LocalMachine.DeleteSubKeyTree(test, false); Directory.Delete(root, true); }
        }
    }
}
