// Program removal: runs the program's own uninstaller, then finds what it left on disk and in the registry.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class AppItem
    {
        public string Name, Publisher, Version, Date, Dir, Command, Hive, Key, Package; public long Size;
        public bool Exists { get { return Package != null || Apps.KeyExists(Hive, Key); } }
    }
    // one leftover: a folder or file, a registry key, a registry value (Value != null), a service or a scheduled task
    public class Left { public string Kind, Path, Hive, Value, Note; public bool Check; public string Show { get { return Kind == "reg" ? Hive + "\\" + Path + (Value == null ? "" : "  →  " + (Value == "" ? "(за замовчуванням)" : Value)) : Path; } } }

    public static class Apps
    {
        const string Un = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", Un32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
        static string Sp(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }
        static RegistryKey Root(string hive) { return RegistryKey.OpenBaseKey(hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64); }
        public static bool KeyExists(string hive, string path) { using (var r = Root(hive)) using (var k = r.OpenSubKey(path)) return k != null; }
        static string[] Subs(string hive, string path) { try { using (var r = Root(hive)) using (var k = r.OpenSubKey(path)) return k == null ? new string[0] : k.GetSubKeyNames(); } catch (Exception) { return new string[0]; } }
        static string[] Names(string hive, string path) { try { using (var r = Root(hive)) using (var k = r.OpenSubKey(path)) return k == null ? new string[0] : k.GetValueNames(); } catch (Exception) { return new string[0]; } }

        public static List<AppItem> Installed()
        {
            var l = new List<AppItem>();
            foreach (var s in new[] { new[] { "HKLM", Un }, new[] { "HKLM", Un32 }, new[] { "HKCU", Un } })
                foreach (var n in Subs(s[0], s[1]))
                {
                    string key = s[1] + "\\" + n; Func<string, string> g = v => (Convert.ToString(Engine.Read(s[0], key, v)) ?? "").Trim();
                    if (g("DisplayName") == "" || g("SystemComponent") == "1" || g("ParentKeyName") != "" || Regex.IsMatch(g("ReleaseType"), "Update|Hotfix")) continue;
                    var a = new AppItem { Name = g("DisplayName"), Publisher = g("Publisher"), Version = g("DisplayVersion"), Dir = Environment.ExpandEnvironmentVariables(g("InstallLocation").Trim('"')).Replace('/', '\\').TrimEnd('\\'), Command = g("UninstallString"), Hive = s[0], Key = key };
                    long kb; if (long.TryParse(g("EstimatedSize"), out kb)) a.Size = kb * 1024; var d = g("InstallDate"); DateTime day; if (DateTime.TryParseExact(d, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day)) a.Date = day.ToString("dd.MM.yyyy");
                    if (a.Dir == "") a.Dir = DirFrom(a.Command);
                    if (a.Command == "" && g("WindowsInstaller") == "1") a.Command = "MsiExec.exe /X" + n;
                    l.Add(a);
                }
            return l.GroupBy(a => a.Name + "|" + a.Version + "|" + a.Dir).Select(g => g.First()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        // the folder of the uninstaller is the program folder, unless it is a shared place
        static string DirFrom(string command)
        {
            var c = Split(command); if (c == null || Regex.IsMatch(c[0], "msiexec", RegexOptions.IgnoreCase)) return "";
            try { return Path.GetDirectoryName(c[0]) ?? ""; } catch (ArgumentException) { return ""; }
        }
        // Store apps of this user that Windows allows to remove
        public static List<AppItem> Store()
        {
            var o = Engine.Run(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -eq 'Store' } | ForEach-Object { $_.Name + '|' + $_.Version + '|' + $_.PackageFullName }\"", false);
            return o.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('|')).Where(x => x.Length == 3 && Regex.IsMatch(x[2], @"^[\w.\-~]+$"))
                .Select(x => new AppItem { Name = x[0], Version = x[1], Publisher = "Microsoft Store", Package = x[2] }).OrderBy(a => a.Name).ToList();
        }
        public static void RemoveStore(AppItem a) { Safety.Before("видалення " + a.Name); Engine.Run(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -Command \"Remove-AppxPackage -Package '" + a.Package + "' -ErrorAction Stop\"", true); Journal.Add("Програми", a.Name, "видалено", 0, null); Engine.Log("removed store app " + a.Package); }

        // ---- the uninstaller command: { program, arguments }
        public static string[] Split(string cmd)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd ?? "").Trim(); if (cmd == "") return null;
            var msi = Regex.Match(cmd, @"^""?(?:[^""]*\\)?msiexec(?:\.exe)?""?\s.*?(\{[0-9A-Fa-f\-]{36}\})", RegexOptions.IgnoreCase); if (msi.Success) return new[] { Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/X" + msi.Groups[1].Value };
            if (cmd[0] == '"') { int e = cmd.IndexOf('"', 1); return e < 0 ? null : new[] { cmd.Substring(1, e - 1), cmd.Substring(e + 1).Trim() }; }
            foreach (Match m in Regex.Matches(cmd, @"\.(exe|bat|cmd)(?=\s|$)", RegexOptions.IgnoreCase)) { var f = cmd.Substring(0, m.Index + m.Length); if (File.Exists(f)) return new[] { f, cmd.Substring(f.Length).Trim() }; }
            int sp = cmd.IndexOf(' '); return sp < 0 ? new[] { cmd, "" } : new[] { cmd.Substring(0, sp), cmd.Substring(sp + 1) };
        }
        // false = the uninstaller is missing, only the leftovers can be removed
        public static bool Start(AppItem a)
        {
            var c = Split(a.Command); if (c == null || (Path.IsPathRooted(c[0]) && !File.Exists(c[0]))) return false;
            Safety.Before("видалення " + a.Name); Engine.Log("uninstall " + a.Name + ": " + a.Command); Process.Start(new ProcessStartInfo(c[0], c[1]) { UseShellExecute = true }); return true;
        }

        // ---- leftovers
        static readonly string[] Generic = { "microsoft", "windows", "nvidia", "nvidia corporation", "intel", "amd", "google", "steam", "valve", "common", "common files", "software", "classes", "policies", "programs", "packages", "temp", "game", "games", "update", "driver", "drivers", "setup", "system", "java", "adobe", "mozilla", "epic games", "riot games", "discord inc", "realtek", "tools", "launcher" };
        public static string Clean(string name)
        {
            name = Regex.Replace(name, @"\s*\((x64|x86|64-bit|32-bit|user|remove only)[^)]*\)", "", RegexOptions.IgnoreCase); name = Regex.Replace(name, @"\s+(version\s+|v)?\d+(\.\d+)+.*$", "", RegexOptions.IgnoreCase); return name.Trim();
        }
        // may this folder be removed as a whole
        public static bool SafeDir(string dir, IEnumerable<string> otherApps)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathRooted(dir) || dir.StartsWith(@"\\")) return false;
            string d; try { d = Path.GetFullPath(dir).TrimEnd('\\') + "\\"; } catch (Exception) { return false; }
            if (d.Count(c => c == '\\') < 3) return false;                                             // C:\ or C:\Something
            string win = Sp(Environment.SpecialFolder.Windows) + "\\", user = Sp(Environment.SpecialFolder.UserProfile), pf = Sp(Environment.SpecialFolder.ProgramFiles), pf86 = Sp(Environment.SpecialFolder.ProgramFilesX86);
            if (d.StartsWith(win, StringComparison.OrdinalIgnoreCase)) return false;
            var keep = new List<string> { win, user, pf, pf86, pf + @"\Common Files", pf86 + @"\Common Files", pf + @"\WindowsApps", Path.Combine(pf, "Sharix Optimization"), AppDomain.CurrentDomain.BaseDirectory };
            foreach (var f in new[] { Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup }) keep.Add(Sp(f));
            keep.Add(Path.Combine(user, "Downloads")); keep.Add(Path.Combine(user, @"AppData\LocalLow")); keep.Add(Path.Combine(Sp(Environment.SpecialFolder.LocalApplicationData), "Programs")); keep.Add(Path.Combine(Sp(Environment.SpecialFolder.LocalApplicationData), "Packages"));
            // neither a protected folder nor a parent of one, and no other installed program inside
            if (keep.Where(k => !string.IsNullOrEmpty(k)).Any(k => (k.TrimEnd('\\') + "\\").StartsWith(d, StringComparison.OrdinalIgnoreCase))) return false;
            if (Regex.IsMatch(d, @"\\steamapps\\(common\\)?$", RegexOptions.IgnoreCase)) return false;
            return !otherApps.Where(o => !string.IsNullOrEmpty(o)).Any(o => (o.TrimEnd('\\') + "\\").StartsWith(d, StringComparison.OrdinalIgnoreCase));
        }
        static bool Inside(object value, string dir) { var s = Convert.ToString(value); return s != "" && Environment.ExpandEnvironmentVariables(s).IndexOf(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) >= 0; }

        public static List<Left> Scan(AppItem a, IEnumerable<string> otherApps)
        {
            var l = new List<Left>(); var others = otherApps.ToList(); bool gone = !a.Exists; var clean = Clean(a.Name); bool named = clean.Length >= 4 && !Generic.Contains(clean.ToLowerInvariant()) && clean.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
            Action<string, string, string, string, string, bool> add = (kind, hive, path, value, note, check) => { if (!l.Any(x => x.Kind == kind && x.Hive == hive && x.Value == value && string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) l.Add(new Left { Kind = kind, Hive = hive, Path = path, Value = value, Note = note, Check = check }); };
            bool safe = SafeDir(a.Dir, others);
            if (safe && Directory.Exists(a.Dir)) add("dir", null, a.Dir, null, "папка програми", true);
            if (!gone) add("reg", a.Hive, a.Key, null, "запис у списку встановлених програм", true);
            if (named)
            {
                foreach (var b in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData }.Select(Sp).Concat(new[] { Path.Combine(Sp(Environment.SpecialFolder.LocalApplicationData), "Programs"), Path.Combine(Sp(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow"), Sp(Environment.SpecialFolder.Programs), Sp(Environment.SpecialFolder.CommonPrograms) }).Distinct())
                    foreach (var sub in new[] { clean, a.Publisher == "" || a.Publisher.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? null : a.Publisher + "\\" + clean })
                    {
                        if (sub == null) continue; var d = Path.Combine(b, sub);
                        if (Directory.Exists(d) && SafeDir(d, others)) { bool menu = b == Sp(Environment.SpecialFolder.Programs) || b == Sp(Environment.SpecialFolder.CommonPrograms); add("dir", null, d, null, menu ? "меню Пуск" : "збіг за назвою, може містити твої налаштування чи збереження", menu); }
                    }
                foreach (var b in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }) { var f = Path.Combine(Sp(b), clean + ".lnk"); if (File.Exists(f)) add("file", null, f, null, "ярлик", true); }
                foreach (var h in new[] { "HKCU", "HKLM" }) foreach (var s in new[] { @"SOFTWARE\", @"SOFTWARE\WOW6432Node\" })
                    {
                        if (KeyExists(h, s + clean)) add("reg", h, s + clean, null, "налаштування, збіг за назвою", false);
                        if (a.Publisher != "" && !a.Publisher.Contains("\\") && KeyExists(h, s + a.Publisher + "\\" + clean)) add("reg", h, s + a.Publisher + "\\" + clean, null, "налаштування програми", true);
                    }
            }
            if (safe)
            {
                const string cv = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
                foreach (var h in new[] { "HKCU", "HKLM" })
                {
                    foreach (var k in new[] { cv + "Run", cv + "RunOnce", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" }) foreach (var v in Names(h, k)) if (v != "" && Inside(Engine.Read(h, k, v), a.Dir)) add("reg", h, k, v, "автозапуск", true);
                    foreach (var s in Subs(h, cv + "App Paths")) if (Inside(Engine.Read(h, cv + @"App Paths\" + s, ""), a.Dir)) add("reg", h, cv + @"App Paths\" + s, null, "шлях до програми", true);
                    foreach (var s in Subs(h, @"SOFTWARE\Classes\Applications")) if (Inside(Engine.Read(h, @"SOFTWARE\Classes\Applications\" + s + @"\shell\open\command", ""), a.Dir)) add("reg", h, @"SOFTWARE\Classes\Applications\" + s, null, "відкриття файлів", true);
                }
                foreach (var k in new[] { @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store", @"Software\Microsoft\DirectX\UserGpuPreferences" })
                    foreach (var v in Names("HKCU", k)) if (v.StartsWith(a.Dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) add("reg", "HKCU", k, v, "сліди запуску", true);
                const string fw = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules"; foreach (var v in Names("HKLM", fw)) if (Inside(Engine.Read("HKLM", fw, v), a.Dir)) add("reg", "HKLM", fw, v, "правило брандмауера", true);
                foreach (var s in Subs("HKLM", @"SYSTEM\CurrentControlSet\Services")) if (Inside(Engine.Read("HKLM", @"SYSTEM\CurrentControlSet\Services\" + s, "ImagePath"), a.Dir)) add("service", null, s, null, "служба", true);
                var tasks = Path.Combine(Environment.SystemDirectory, "Tasks");
                try { foreach (var f in Directory.GetFiles(tasks, "*", SearchOption.AllDirectories)) if (!f.StartsWith(tasks + @"\Microsoft\", StringComparison.OrdinalIgnoreCase)) try { if (Inside(File.ReadAllText(f), a.Dir)) add("task", null, f.Substring(tasks.Length), null, "завдання планувальника", true); } catch (Exception) { } } catch (Exception e) { Engine.Log("tasks: " + e.Message); }
            }
            // the uninstaller has not finished: nothing is preselected, so a working program is not broken by a stray click
            if (!gone && File.Exists((Split(a.Command) ?? new[] { "" })[0])) foreach (var x in l) x.Check = false;
            return l;
        }

        public static string BackupDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sharix Optimization", "Removed");
        // returns what could not be removed; registry goes to a .reg backup first, files go to the Recycle Bin
        public static List<string> Remove(AppItem a, List<Left> items, bool recycle)
        {
            Safety.Before("залишки " + a.Name); var bad = new List<string>(); var dir = Path.Combine(BackupDir, Regex.Replace(Clean(a.Name), @"[^\w\- ]", "_") + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")); int n = 0;
            foreach (var x in items.OrderBy(i => i.Kind == "service" ? 0 : i.Kind == "task" ? 1 : i.Kind == "reg" ? 2 : 3))
                try
                {
                    if (x.Kind == "dir" || x.Kind == "file")
                    {
                        if (!recycle) { if (x.Kind == "dir") Directory.Delete(x.Path, true); else File.Delete(x.Path); }
                        else if (x.Kind == "dir") Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(x.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(x.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    }
                    else
                    {
                        Directory.CreateDirectory(dir); string key = x.Kind == "service" ? @"SYSTEM\CurrentControlSet\Services\" + x.Path : x.Path, hive = x.Kind == "service" ? "HKLM" : x.Hive;
                        if (x.Kind == "task") { File.WriteAllText(Path.Combine(dir, (++n) + "-task.xml"), TimerTask.Xml(x.Path), Encoding.Unicode); Engine.Run("schtasks.exe", "/delete /f /tn \"" + x.Path + "\"", true); }
                        else
                        {
                            Engine.Run("reg.exe", "export \"" + hive + "\\" + key + "\" \"" + Path.Combine(dir, (++n) + ".reg") + "\" /y /reg:64", true);
                            if (x.Kind == "service") { Engine.Run("sc.exe", "stop \"" + x.Path + "\"", false); Engine.Run("sc.exe", "delete \"" + x.Path + "\"", true); }
                            else using (var r = Root(hive)) if (x.Value == null) r.DeleteSubKeyTree(key, false); else using (var k = r.OpenSubKey(key, true)) if (k != null) k.DeleteValue(x.Value, false);
                        }
                    }
                    Engine.Log("leftover removed: " + x.Kind + " " + x.Show);
                }
                catch (Exception e) { bad.Add(x.Show); Engine.Log("leftover kept: " + x.Show + ": " + e.Message); }
            Journal.Add("Програми", a.Name + ": прибрано залишки", (items.Count - bad.Count) + " шт. Копія реєстру: " + dir, 0, null); return bad;
        }
    }

    public partial class Shell
    {
        AppItem leaving; List<Left> lefts; bool storeApps; string appFilter = "";
        async Task FindLefts()
        {
            var a = leaving; await Work("Шукаю залишки на диску й у реєстрі…", () => { var others = Apps.Installed().Where(x => x.Key != a.Key || x.Hive != a.Hive).Select(x => x.Dir).ToList(); lefts = Apps.Scan(a, others); }, "");
            await Go("Програми"); Say(lefts == null ? "Не вдалося знайти залишки." : lefts.Count == 0 ? "Залишків не знайдено." : "Перевір список: усе позначене буде видалено.");
        }
        async Task<UIElement> Programs()
        {
            if (lefts != null) return LeftPage();
            if (leaving != null)
            {
                var w = Head("Видалення", leaving.Name); w.Children.Add(Text("Пройди кроки у вікні самої програми. Коли вона видалиться, залишки знайдуться автоматично.", 15, "Ink")); var a = leaving; bool busy = false;
                var bs = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) }; var f = Btn("Шукати залишки зараз", true, async () => { busy = true; await FindLefts(); }); f.Margin = new Thickness(0, 0, 10, 0); bs.Children.Add(f); bs.Children.Add(Btn("Скасувати", false, async () => { leaving = null; await Go("Програми"); })); w.Children.Add(bs);
                w.Tag = new Action(async () => { if (!busy && !a.Exists) { busy = true; await FindLefts(); } }); return w;
            }
            var list = await Task.Run(() => storeApps ? Apps.Store() : Apps.Installed());
            var p = Head("Програми", "Повне видалення: спершу працює деінсталятор програми, потім знаходяться залишки в папках, реєстрі, автозапуску, службах і завданнях.");
            var line = new WrapPanel { Margin = new Thickness(0, 4, 0, 14) };
            foreach (var x in new[] { false, true }) { var st = x; var r = new RadioButton { Content = st ? "Microsoft Store" : "Звичайні", GroupName = "apps", Style = (Style)root.FindResource("Chip"), IsChecked = storeApps == st, VerticalAlignment = VerticalAlignment.Center }; r.Click += async (s, e) => { storeApps = st; await Go("Програми"); }; line.Children.Add(r); }
            var box = new TextBox { Width = 280, Text = appFilter, Margin = new Thickness(14, 0, 10, 0) }; System.Windows.Automation.AutomationProperties.SetName(box, "Пошук програми"); line.Children.Add(box); line.Children.Add(new TextBlock { Text = "пошук за назвою", Foreground = B("Muted"), VerticalAlignment = VerticalAlignment.Center }); p.Children.Add(line);
            var rows = new StackPanel(); p.Children.Add(rows);
            Action fill = () =>
            {
                rows.Children.Clear(); var hit = list.Where(x => (x.Name + " " + x.Publisher).IndexOf(appFilter, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
                foreach (var x in hit)
                {
                    var a = x; var two = Two(a.Name, string.Join(", ", new[] { a.Publisher, a.Version, a.Date }.Where(s => !string.IsNullOrEmpty(s)))); two.Margin = new Thickness(0, 0, 16, 0);
                    var right = new StackPanel { Orientation = Orientation.Horizontal }; if (a.Size > 0) { var sz = Text(Mb(a.Size), 14, "Muted"); sz.VerticalAlignment = VerticalAlignment.Center; sz.Margin = new Thickness(0, 0, 14, 0); right.Children.Add(sz); }
                    right.Children.Add(Btn("Видалити", false, () => RemoveApp(a))); rows.Children.Add(Row(null, two, right));
                }
                if (hit.Count == 0) rows.Children.Add(Text("Нічого не знайдено.", 15, "Muted")); Cards(rows);
            };
            box.TextChanged += (s, e) => { appFilter = box.Text.Trim(); fill(); }; fill(); return p;
        }
        async Task RemoveApp(AppItem a)
        {
            string warn = Regex.IsMatch(a.Name, @"Visual C\+\+|\.NET|DirectX|WebView2", RegexOptions.IgnoreCase) ? "\n\nУвага: цей компонент потрібен іграм і програмам. Без нього вони можуть не запускатись." : Regex.IsMatch(a.Name, @"NVIDIA.*(драйвер|driver)|chipset|vanguard|anti-?cheat", RegexOptions.IgnoreCase) ? "\n\nУвага: це драйвер або античит. Без нього відеокарта чи деякі ігри не працюватимуть." : "";
            if (Msg.Show(this, "Видалити «" + a.Name + "»?" + warn, Title, MessageBoxButton.YesNo, warn == "" ? MessageBoxImage.Question : MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            if (a.Package != null) { bool ok = await Work("Видаляю " + a.Name + "…", () => Apps.RemoveStore(a), ""); if (ok) { await Go("Програми"); Say(a.Name + ": видалено разом із даними."); } return; }
            bool started = false; if (!await Work("Запускаю деінсталятор…", () => started = Apps.Start(a), "")) return;
            leaving = a; if (started) await Go("Програми"); else { await FindLefts(); if (lefts != null && lefts.Count > 0) Say("Деінсталятора вже немає. Можна прибрати те, що лишилось."); }
        }
        UIElement LeftPage()
        {
            var a = leaving; var p = Head("Залишки", a.Name + (a.Exists ? ". Програма ще є у списку встановлених, тому нічого не позначено." : ". Програму видалено.") + " Папки підуть у Кошик, а реєстр спершу збережеться в копію.");
            var boxes = new List<CheckBox>(); int first = p.Children.Count; foreach (var x in lefts) { var i = x; var sw = new CheckBox { IsChecked = i.Check }; boxes.Add(sw); sw.Click += (s, e) => i.Check = sw.IsChecked == true; System.Windows.Automation.AutomationProperties.SetName(sw, i.Show); p.Children.Add(Row(sw, Two(i.Show, i.Note), null)); }
            if (boxes.Count > 1) p.Children.Insert(first, AllRow(boxes, null)); if (lefts.Count == 0) p.Children.Add(Text("Чисто, залишків немає.", 15, "Good"));
            var bs = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
            if (lefts.Count > 0)
            {
                var del = Btn("Видалити позначене", true, async () =>
                {
                    var sel = lefts.Where(x => x.Check).ToList(); if (sel.Count == 0) { Say("Нічого не позначено."); return; }
                    if (Msg.Show(this, "Видалити залишки програми «" + a.Name + "»: " + sel.Count + " шт.?\n\n" + string.Join("\n", sel.Take(12).Select(x => x.Show)) + (sel.Count > 12 ? "\n…" : ""), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                    List<string> bad = null; await Work("Видаляю залишки…", () => bad = Apps.Remove(a, sel, true), ""); lefts = null; leaving = null; await Go("Програми");
                    Say(bad == null ? "Не вийшло." : bad.Count == 0 ? "Видалено. Копія реєстру: " + Apps.BackupDir : "Не видалилось (" + bad.Count + "), бо зайняте або захищене: " + string.Join("; ", bad.Take(3)));
                }); del.Margin = new Thickness(0, 0, 10, 0); bs.Children.Add(del);
            }
            bs.Children.Add(Btn("До списку програм", false, async () => { lefts = null; leaving = null; await Go("Програми"); })); p.Children.Add(bs); return p;
        }
    }

    // a made-up program in the current user's registry and temp folder; nothing real is removed
    public static class AppsTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), none = null; var no = new string[0];
            foreach (var d in new[] { "C:\\", "C:\\Games", pf, pf + "\\", user, user + "\\Desktop", "C:\\Windows\\System32", "C:\\Program Files\\Common Files", user + "\\AppData\\Local", "D:\\SteamLibrary\\steamapps\\common", "", none, "relative\\dir\\x" }) ck("folder protected: " + d, !Apps.SafeDir(d, no));
            ck("program folder allowed", Apps.SafeDir(pf + "\\Some App", no)); ck("folder with another program refused", !Apps.SafeDir(pf + "\\Some App", new[] { pf + "\\Some App\\Other" }));
            ck("name cleaned", Apps.Clean("Test App 1.2.3 (64-bit)") == "Test App" && Apps.Clean("Notepad++ (64-bit x64)") == "Notepad++");
            var m = Apps.Split("MsiExec.exe /I{11111111-2222-3333-4444-555555555555}"); ck("msi command", m[1] == "/X{11111111-2222-3333-4444-555555555555}"); var q = Apps.Split("\"C:\\A B\\un.exe\" /S x"); ck("quoted command", q[0] == "C:\\A B\\un.exe" && q[1] == "/S x");
            const string name = "SharixSelfTest Program", un = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + name, run = @"Software\Microsoft\Windows\CurrentVersion\Run"; string old = Apps.BackupDir, dir = Path.Combine(Path.GetTempPath(), "SharixSelfTestApp", "bin"); Apps.BackupDir = Path.Combine(Path.GetTempPath(), "SharixSelfTestBackup");
            try
            {
                Directory.CreateDirectory(dir + "\\sub"); File.WriteAllText(dir + "\\sub\\a.txt", "x");
                using (var k = Registry.CurrentUser.CreateSubKey(un)) { k.SetValue("DisplayName", name); k.SetValue("Publisher", "SharixSelfTestPub"); k.SetValue("InstallLocation", dir); k.SetValue("UninstallString", dir + "\\missing.exe /S"); }
                using (var k = Registry.CurrentUser.CreateSubKey(run)) k.SetValue("SharixSelfTestRun", "\"" + dir + "\\app.exe\""); using (var k = Registry.CurrentUser.CreateSubKey(@"Software\SharixSelfTestPub\" + name)) k.SetValue("v", 1);
                var a = Apps.Installed().FirstOrDefault(x => x.Name == name); ck("program listed", a != null && a.Dir == dir); ck("missing uninstaller detected", !Apps.Start(a));
                var l = Apps.Scan(a, no); foreach (var x in l) o.AppendLine("     " + x.Kind + " " + x.Show + " (" + x.Note + ")");
                ck("exactly the four leftovers found", l.Count == 4 && l.All(x => x.Check)); var bad = Apps.Remove(a, l, false); ck("all removed", bad.Count == 0 && !Directory.Exists(dir) && !a.Exists && Engine.Read("HKCU", run, "SharixSelfTestRun") == null && !Apps.KeyExists("HKCU", @"Software\SharixSelfTestPub\" + name));
                ck("rest of autostart kept", Apps.KeyExists("HKCU", run)); ck("registry backup written", Directory.GetFiles(Apps.BackupDir, "*.reg", SearchOption.AllDirectories).Length == 3);
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(un, false); Registry.CurrentUser.DeleteSubKeyTree(@"Software\SharixSelfTestPub", false); using (var k = Registry.CurrentUser.OpenSubKey(run, true)) if (k != null) k.DeleteValue("SharixSelfTestRun", false);
                foreach (var d in new[] { Path.GetDirectoryName(dir), Apps.BackupDir }) if (Directory.Exists(d)) Directory.Delete(d, true); Apps.BackupDir = old;
            }
            var all = Apps.Installed(); ck("real programs listed", all.Count > 5); o.AppendLine("     programs " + all.Count + ", removable folder known " + all.Count(x => Apps.SafeDir(x.Dir, all.Where(y => y != x).Select(y => y.Dir)))); foreach (var x in all) o.AppendLine("     " + x.Name + " | " + x.Dir);
            var st = Apps.Store(); ck("store apps listed", st.Count > 0); o.AppendLine("     store " + st.Count);
        }
    }
}
