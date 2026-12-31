// Process manager and power plans.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class ProcRow { public string Name, Title, Path1; public List<int> Ids = new List<int>(); public double Cpu; public long Bytes; public bool System1; public ProcessPriorityClass? Pri; }

    public static class Procs
    {
        // ending any of these stops Windows or signs the user out
        static readonly string[] Core = { "system", "idle", "registry", "memory compression", "secure system", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost", "ntoskrnl", "sihost", "logonui", "vmmem", "vmcompute", "msmpeng", "mpdefendercoreservice", "securityhealthservice", "audiodg", "spoolsv", "sharix optimization" };
        public static bool Critical(string name) { return Core.Contains(name.ToLowerInvariant()); }
        static readonly Dictionary<string, string> titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<int, double> last = new Dictionary<int, double>(); static DateTime when;

        // CPU is measured between two calls
        public static List<ProcRow> Scan()
        {
            var now = new Dictionary<int, double>(); var d = new Dictionary<string, ProcRow>(StringComparer.OrdinalIgnoreCase); double span = (DateTime.UtcNow - when).TotalMilliseconds; string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
            foreach (var p in Process.GetProcesses()) using (p)
                {
                    if (p.Id == 0) continue; ProcRow r; if (!d.TryGetValue(p.ProcessName, out r)) d[p.ProcessName] = r = new ProcRow { Name = p.ProcessName, Title = p.ProcessName, System1 = Critical(p.ProcessName) };
                    r.Ids.Add(p.Id); try { r.Bytes += p.WorkingSet64; } catch (Exception) { }
                    try { double t = p.TotalProcessorTime.TotalMilliseconds, o; now[p.Id] = t; if (last.TryGetValue(p.Id, out o) && span > 0 && t >= o) r.Cpu += (t - o) / span / Environment.ProcessorCount * 100; } catch (Exception) { }
                    try { if (r.Pri == null) r.Pri = p.PriorityClass; } catch (Exception) { }
                    if (r.Path1 == null) try
                        {
                            string s; if (titles.TryGetValue(p.ProcessName, out s)) { var i = s.IndexOf('|'); r.Path1 = s.Substring(0, i); r.Title = s.Substring(i + 1); }
                            else { r.Path1 = p.MainModule.FileName; var v = p.MainModule.FileVersionInfo.FileDescription; if (!string.IsNullOrWhiteSpace(v)) r.Title = v.Trim(); titles[p.ProcessName] = r.Path1 + "|" + r.Title; }
                        }
                        catch (Exception) { r.Path1 = ""; titles[p.ProcessName] = "|" + r.Title; }
                }
            last = now; when = DateTime.UtcNow; return d.Values.ToList();
        }
        public static int Kill(ProcRow r)
        {
            if (Critical(r.Name)) throw new Exception("цей процес потрібен Windows"); int left = 0;
            foreach (var id in r.Ids) try { using (var p = Process.GetProcessById(id)) if (p.ProcessName == r.Name) { p.Kill(); if (!p.WaitForExit(3000)) left++; } } catch (ArgumentException) { } catch (InvalidOperationException) { } catch (Exception) { left++; }
            Engine.Log("ended process " + r.Name + ", left " + left); return left;
        }
        public static void Priority(ProcRow r, ProcessPriorityClass c) { foreach (var id in r.Ids) try { using (var p = Process.GetProcessById(id)) if (p.ProcessName == r.Name) p.PriorityClass = c; } catch (ArgumentException) { } catch (InvalidOperationException) { } }
    }

    public class Plan { public string Id, Name; public bool Active, BuiltIn; }
    public static class Plans
    {
        const string Cpu = "54533251-82be-4824-96c1-47b60b740d00 ";
        public class Setting { public string Key, Title, Text; public string[] Names; public int[] Values; }
        public static readonly Setting[] All = {
            new Setting { Key = Cpu + "893dee8e-2bef-41e0-89c6-b55d0929964c", Title = "Мінімальна частота процесора", Text = "100% тримає частоту в іграх рівнішою, але в простої тепліше", Names = new[] { "5%", "50%", "100%" }, Values = new[] { 5, 50, 100 } },
            new Setting { Key = Cpu + "bc5038f7-23e0-4960-96da-33abaf5935ec", Title = "Максимальна частота процесора", Text = "99% вимикає буст: холодніше, але повільніше", Names = new[] { "80%", "99%", "100%" }, Values = new[] { 80, 99, 100 } },
            new Setting { Key = Cpu + "0cc5b647-c1df-4637-891a-dec35c318583", Title = "Ядра, які не засинають", Text = "100% вимикає паркування ядер", Names = new[] { "10%", "50%", "100%" }, Values = new[] { 10, 50, 100 } },
            new Setting { Key = Cpu + "be337238-0d82-4146-a960-4f3749d470c7", Title = "Буст процесора", Text = "Агресивний швидше піднімає частоту", Names = new[] { "Вимкнено", "Звичайний", "Агресивний" }, Values = new[] { 0, 1, 2 } },
            new Setting { Key = Cpu + "36687f9e-e3a5-4dbf-b1dc-15eb381c6863", Title = "Перевага", Text = "Що важливіше: швидкість чи економія", Names = new[] { "Швидкість", "Баланс", "Економія" }, Values = new[] { 0, 50, 90 } },
            new Setting { Key = Cpu + "5d76a2ca-e8c0-402f-a133-2158492d58ad", Title = "Сон ядер", Text = "На Ryzen краще лишити увімкненим: без нього падає буст і росте температура", Names = new[] { "Увімкнено", "Вимкнено" }, Values = new[] { 0, 1 } },
            new Setting { Key = "501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5", Title = "Економія PCI Express", Text = "Вимкнена прибирає затримку пробудження відеокарти", Names = new[] { "Вимкнено", "Помірна", "Максимальна" }, Values = new[] { 0, 1, 2 } },
            new Setting { Key = "2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226", Title = "Сон USB", Text = "Вимкнений не дає мишці й клавіатурі засинати", Names = new[] { "Вимкнено", "Увімкнено" }, Values = new[] { 0, 1 } },
            new Setting { Key = "7516b95f-f776-4464-8c53-06167f40cc99 3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e", Title = "Вимикати екран", Text = "Час без дій", Names = new[] { "Ніколи", "10 хв", "30 хв" }, Values = new[] { 0, 600, 1800 } } };
        static readonly string[] Standard = { "381b4222-f694-41f0-9685-ff5bb260df2e", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", "a1841308-3541-4fab-bc81-f71556f20b4a", "e9a42b02-d5df-448d-aa00-03f14749eb61" };
        const string Guid1 = "[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}";
        [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] static extern int PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr set, StringBuilder b, ref int size);
        [DllImport("powrprof.dll")] static extern int PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid set, out int v);

        public static string Name(string id) { var g = new Guid(id); int n = 1024; var b = new StringBuilder(512); return PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, b, ref n) == 0 && b.Length > 0 ? b.ToString() : id; }
        public static List<Plan> List() { var a = Power.Active(); return Regex.Matches(Engine.Run("powercfg.exe", "/list", false), Guid1).Cast<Match>().Select(m => m.Value.ToLowerInvariant()).Distinct().Select(i => new Plan { Id = i, Name = Name(i), Active = i == a, BuiltIn = Standard.Contains(i) }).ToList(); }
        public static int? Get(string id, Setting s) { var k = s.Key.Split(' '); Guid g = new Guid(id), a = new Guid(k[0]), b = new Guid(k[1]); int v; return PowerReadACValueIndex(IntPtr.Zero, ref g, ref a, ref b, out v) == 0 ? v : (int?)null; }
        public static void Set(string id, Setting s, int v) { Safety.Before("план живлення"); Engine.Run("powercfg.exe", "/setacvalueindex " + id + " " + s.Key + " " + v, true); if (Power.Active() == id) Engine.Run("powercfg.exe", "/setactive " + id, true); }
        static string Safe(string name) { name = Regex.Replace(name ?? "", "[\"\\r\\n]", "").Trim(); if (name == "" || name.Length > 60) throw new Exception("введи назву до 60 символів"); return name; }
        public static string Create(string name, string from)
        {
            name = Safe(name); Safety.Before("план живлення"); var id = Guid.NewGuid().ToString(); Engine.Run("powercfg.exe", "/duplicatescheme " + from + " " + id, true); Engine.Run("powercfg.exe", "/changename " + id + " \"" + name + "\"", true); return id;
        }
        public static void Rename(string id, string name) { Safety.Before("план живлення"); Engine.Run("powercfg.exe", "/changename " + id + " \"" + Safe(name) + "\"", true); }
        public static string Import(string file) { Safety.Before("план живлення"); var id = Guid.NewGuid().ToString(); Engine.Run("powercfg.exe", "/import \"" + file + "\" " + id, true); return id; }
        public static void Export(string id, string file) { if (File.Exists(file)) File.Delete(file); Engine.Run("powercfg.exe", "/export \"" + file + "\" " + id, true); }
        // a copy is kept, so a deleted plan can be imported again
        public static string Delete(Plan p)
        {
            if (Power.Active() == p.Id) throw new Exception("спершу ввімкни інший план"); Safety.Before("видалення плану живлення"); Directory.CreateDirectory(Apps.BackupDir); var f = Path.Combine(Apps.BackupDir, Regex.Replace(p.Name, @"[^\w\- ]", "_") + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".pow"); Export(p.Id, f); Engine.Run("powercfg.exe", "/delete " + p.Id, true); return f;
        }
    }

    public partial class Shell
    {
        string procFilter = "", procSort = "Процесор"; bool procAll;
        async Task<UIElement> ProcessPage()
        {
            await Task.Run(() => { Procs.Scan(); System.Threading.Thread.Sleep(500); }); var data = await Task.Run(() => Procs.Scan());
            var p = Head("Процеси", "Усе, що зараз працює. Список оновлюється сам. Процеси, без яких Windows зупиниться, закрити не можна.");
            var line = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) }; var rows = new StackPanel(); Action draw = null;
            foreach (var x in new[] { "Процесор", "Пам'ять", "Назва" }) { var n = x; var r = new RadioButton { Content = n, GroupName = "procs", Style = (Style)root.FindResource("Chip"), IsChecked = procSort == n, VerticalAlignment = VerticalAlignment.Center }; r.Click += (s, e) => { procSort = n; draw(); }; line.Children.Add(r); }
            var box = new TextBox { Width = 240, Text = procFilter, Margin = new Thickness(14, 0, 12, 0) }; System.Windows.Automation.AutomationProperties.SetName(box, "Пошук процесу"); box.TextChanged += (s, e) => { procFilter = box.Text.Trim(); draw(); }; line.Children.Add(box); var sum = Text("", 14, "Muted"); sum.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(sum); p.Children.Add(line); p.Children.Add(rows);
            draw = () =>
            {
                rows.Children.Clear(); var hit = data.Where(x => (x.Name + " " + x.Title).IndexOf(procFilter, StringComparison.CurrentCultureIgnoreCase) >= 0); hit = procSort == "Назва" ? hit.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase) : procSort == "Пам'ять" ? hit.OrderByDescending(x => x.Bytes) : hit.OrderByDescending(x => Math.Round(x.Cpu, 1)).ThenByDescending(x => x.Bytes); var l = hit.ToList();
                sum.Text = data.Sum(x => x.Ids.Count) + " процесів, CPU " + Math.Min(100, data.Sum(x => x.Cpu)).ToString("0") + "%, пам'ять " + Mb(data.Sum(x => x.Bytes));
                foreach (var x in l.Take(procAll ? l.Count : 40))
                {
                    var a = x; var two = Two(a.Title + (a.Ids.Count > 1 ? " (" + a.Ids.Count + ")" : ""), a.Name + ".exe" + (a.Pri == null || a.Pri == ProcessPriorityClass.Normal ? "" : ", пріоритет " + (a.Pri == ProcessPriorityClass.High ? "високий" : a.Pri == ProcessPriorityClass.BelowNormal ? "нижчий за звичайний" : a.Pri == ProcessPriorityClass.AboveNormal ? "вищий за звичайний" : a.Pri == ProcessPriorityClass.Idle ? "низький" : "реального часу"))); two.Margin = new Thickness(0, 0, 16, 0);
                    var right = new StackPanel { Orientation = Orientation.Horizontal }; var v = Text(a.Cpu.ToString("0.0") + "%   " + Mb(a.Bytes), 14, a.Cpu >= 5 ? "Warn" : "Ink"); v.VerticalAlignment = VerticalAlignment.Center; v.Margin = new Thickness(0, 0, 14, 0); right.Children.Add(v);
                    if (a.System1) { var s = Text("Windows", 13, "Muted"); s.VerticalAlignment = VerticalAlignment.Center; right.Children.Add(s); }
                    else
                    {
                        bool lowp = a.Pri == ProcessPriorityClass.BelowNormal; var pr = Btn(lowp ? "Звичайний" : "Знизити", false, async () => { if (await Work("Змінюю…", () => Procs.Priority(a, lowp ? ProcessPriorityClass.Normal : ProcessPriorityClass.BelowNormal), a.Title + (lowp ? ": звичайний пріоритет." : ": поступається грі до наступного запуску."))) await Go("Процеси"); }); pr.ToolTip = "Пріоритет процесу"; pr.Margin = new Thickness(0, 0, 8, 0); right.Children.Add(pr);
                        right.Children.Add(Btn("Завершити", false, async () =>
                        {
                            if (MessageBox.Show(this, "Завершити «" + a.Title + "»" + (a.Ids.Count > 1 ? ", " + a.Ids.Count + " процесів" : "") + "?\n\nНезбережене в ньому пропаде." + (Care.AntiCheat(a.Name) ? "\nЦе античит: гра може закритись." : "") + (a.Name == "explorer" ? "\nПанель завдань зникне й має з'явитися знову." : ""), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                            int left = 0; bool ok = await Work("Завершую…", () => left = Procs.Kill(a), ""); await Go("Процеси"); if (ok) Say(left == 0 ? a.Title + ": завершено." : a.Title + ": частина процесів захищена й лишилась.");
                        }));
                    }
                    rows.Children.Add(Row(null, two, right));
                }
                Cards(rows); if (!procAll && l.Count > 40) { var m = Btn("Показати всі (" + l.Count + ")", false, () => { procAll = true; draw(); return Task.FromResult(0); }); m.Margin = new Thickness(0, 12, 0, 0); rows.Children.Add(m); }
            };
            draw(); int beat = 0; bool busy = false;
            p.Tag = new Action(async () => { if (++beat % 3 != 0 || busy || rows.IsMouseOver && System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed) return; busy = true; data = await Task.Run(() => Procs.Scan()); draw(); busy = false; }); return p;
        }

        string editPlan;
        async Task<UIElement> PowerPage()
        {
            var l = await Task.Run(() => Plans.List()); if (l.All(x => x.Id != editPlan)) editPlan = null; var p = Head("Живлення", "Плани живлення Windows. Створи свій, додай із файлу .pow або видали зайвий. Перед видаленням зберігається копія.");
            foreach (var x in l)
            {
                var a = x; var two = Two(a.Name, a.Active ? "Працює зараз" : a.BuiltIn ? "Стандартний план Windows" : "Свій план"); two.Margin = new Thickness(0, 0, 16, 0); var r = new StackPanel { Orientation = Orientation.Horizontal }; Action<Button> put = b => { b.Margin = new Thickness(8, 0, 0, 0); r.Children.Add(b); };
                if (!a.Active) put(Btn("Увімкнути", false, async () => { var old = l.FirstOrDefault(y => y.Active); bool ok = await Work("Вмикаю…", () => { Safety.Before("план живлення"); Engine.Run("powercfg.exe", "/setactive " + a.Id, true); Journal.Add("Живлення", "План живлення", (old == null ? "?" : old.Name) + " → " + a.Name, 2, null); }, ""); await Go("Живлення"); if (ok) Say("Працює план «" + a.Name + "»."); }));
                put(Btn(editPlan == a.Id ? "Сховати" : "Налаштувати", false, async () => { editPlan = editPlan == a.Id ? null : a.Id; await Go("Живлення"); }));
                put(Btn("Зберегти у файл", false, async () => { var d = new SaveFileDialog { Filter = "План живлення (*.pow)|*.pow", FileName = Regex.Replace(a.Name, @"[^\w\- ]", "_") + ".pow" }; if (d.ShowDialog(this) == true) await Work("Зберігаю…", () => Plans.Export(a.Id, d.FileName), "План збережено: " + d.FileName); }));
                if (!a.Active && !a.BuiltIn) put(Btn("Видалити", false, async () =>
                {
                    if (MessageBox.Show(this, "Видалити план «" + a.Name + "»? Копія лишиться у файлі .pow.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; string f = null; bool ok = await Work("Видаляю…", () => { f = Plans.Delete(a); Journal.Add("Живлення", "План видалено", a.Name + ". Копія: " + f, 0, null); }, ""); await Go("Живлення"); if (ok) Say("Видалено. Копія: " + f);
                }));
                p.Children.Add(Row(null, two, r));
            }
            if (editPlan != null)
            {
                var a = l.First(x => x.Id == editPlan); p.Children.Add(H("Налаштування плану")); var nb = new TextBox { Width = 280, Text = a.Name, Margin = new Thickness(0, 0, 10, 0) }; System.Windows.Automation.AutomationProperties.SetName(nb, "Назва плану"); var nr = new StackPanel { Orientation = Orientation.Horizontal }; nr.Children.Add(nb); nr.Children.Add(Btn("Перейменувати", false, async () => { if (await Work("Змінюю…", () => Plans.Rename(a.Id, nb.Text), "")) { await Go("Живлення"); Say("Назву змінено."); } })); var nt = Two("Назва", null); nt.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, nt, nr));
                var vals = await Task.Run(() => Plans.All.Select(s => Plans.Get(a.Id, s)).ToArray());
                for (int i = 0; i < Plans.All.Length; i++)
                {
                    var s = Plans.All[i]; int? v = vals[i]; if (v == null) continue; var chips = new StackPanel { Orientation = Orientation.Horizontal };
                    for (int k = 0; k < s.Values.Length; k++) { int n = s.Values[k]; string nm = s.Names[k]; var c = new RadioButton { Content = nm, GroupName = "plan" + i, Style = (Style)root.FindResource("Chip"), IsChecked = v == n }; c.Click += async (q, e) => { int was = v.Value; if (await Work("Змінюю…", () => { Plans.Set(a.Id, s, n); Journal.Add("Живлення", a.Name + ": " + s.Title.ToLower(), was + " → " + n, 2, null); }, s.Title + ": " + nm + ".")) v = n; else await Go("Живлення"); }; chips.Children.Add(c); }
                    var t = Two(s.Title, s.Text + (s.Values.Contains(v.Value) ? "" : ". Зараз " + v)); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, chips));
                }
            }
            p.Children.Add(H("Додати план")); var line = new WrapPanel(); var name = new TextBox { Width = 280, Text = "Мій план", Margin = new Thickness(0, 0, 10, 0) }; System.Windows.Automation.AutomationProperties.SetName(name, "Назва нового плану"); line.Children.Add(name); var act = l.FirstOrDefault(x => x.Active);
            var cr = Btn("Створити з поточного", true, async () => { string id = null; if (act != null && await Work("Створюю…", () => { id = Plans.Create(name.Text, act.Id); Journal.Add("Живлення", "План створено", name.Text, 0, null); }, "")) { editPlan = id; await Go("Живлення"); Say("План створено. Налаштуй його й увімкни."); } }); cr.Margin = new Thickness(0, 0, 10, 0); line.Children.Add(cr);
            var im = Btn("Додати з файлу .pow", false, async () => { var d = new OpenFileDialog { Filter = "План живлення (*.pow)|*.pow" }; if (d.ShowDialog(this) != true) return; string id = null; if (await Work("Додаю…", () => { id = Plans.Import(d.FileName); Journal.Add("Живлення", "План додано з файлу", Plans.Name(id), 0, null); }, "")) { editPlan = id; await Go("Живлення"); Say("План додано: " + Plans.Name(id) + "."); } }); im.Margin = new Thickness(0, 0, 10, 0); line.Children.Add(im);
            if (l.All(x => x.Id != Power.Pack && x.Id != Power.Own)) line.Children.Add(Btn("Ігровий план Sharix", false, async () => { if (await Work("Створюю…", () => { Safety.Before("план живлення"); Power.On(); }, "")) { await Go("Живлення"); Say("Ігровий план створено й увімкнено."); } })); p.Children.Add(line); return p;
        }
    }
}
