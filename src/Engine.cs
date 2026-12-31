// Sharix Optimization - tweak engine: read state, apply, back up, undo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Sharix
{
    public class Op
    {
        public string Hive;            // "HKLM" | "HKCU"
        public string Path;
        public string Name;
        public RegistryValueKind Kind;
        public object Value;           // null = value must be absent
        public object Default;         // Windows default used by undo when there is no backup; null = delete
        public string RemoveRoot;      // undo without backup: remove empty keys up to and including this one
        public string Service;         // also stop this service on apply; op is skipped when the service is missing
        public bool AbsentIsOn;        // Windows treats a missing value as "on"
        public string Id { get { return Hive + "|" + Path + "|" + Name; } }
    }

    public class Saved
    {
        public string Id { get; set; }
        public bool Existed { get; set; }
        public int Kind { get; set; }
        public string Data { get; set; }
        public string CreatedFrom { get; set; }
    }

    public class Tweak
    {
        public string Id, Group, Title, Text, Risk = "";   // Risk: "" | "test" | "care"
        public bool Recommended, Reboot, ExactUndo;   // ExactUndo: undo always means "exactly the saved value"
        public List<Op> Ops = new List<Op>();
        public Func<bool> Available;            // null = always
        public Func<bool> CustomState;          // extra non-registry part
        public Func<string> CustomApply;        // returns data needed for undo
        public Action<string> CustomUndo;       // null argument = no backup
        public Func<string, string, string> CustomMerge;   // adds to an older backup what it did not cover
        public Action After, First;             // First: checks that may refuse, before anything is written
    }

    public static class Engine
    {
        public static string Store = @"SOFTWARE\SharixOptimization\Backup";   // HKLM: only administrators can change it
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();

        static RegistryKey Root(string hive)
        {
            return RegistryKey.OpenBaseKey(hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);
        }

        public static object Read(string hive, string path, string name)
        {
            using (var r = Root(hive))
            using (var k = r.OpenSubKey(path))
                return k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        static bool KeyExists(string hive, string path)
        {
            using (var r = Root(hive))
            using (var k = r.OpenSubKey(path)) return k != null;
        }

        public static bool Applicable(Op o)
        {
            return o.Service == null || KeyExists(o.Hive, o.Path);
        }

        public static bool Same(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            var x = a as byte[]; var y = b as byte[];
            if (x != null || y != null) return x != null && y != null && x.SequenceEqual(y);
            return string.Equals(a.ToString(), b.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        static bool IsOn(Op o)
        {
            var v = Read(o.Hive, o.Path, o.Name);
            return Same(v, o.Value) || (v == null && o.AbsentIsOn);
        }

        // 0 = off, 1 = partly, 2 = on, -1 = not available on this PC
        public static int State(Tweak t)
        {
            if (t.Available != null && !t.Available()) return -1;
            int total = 0, ok = 0;
            foreach (var o in t.Ops)
            {
                if (!Applicable(o)) continue;
                total++;
                if (IsOn(o)) ok++;
            }
            if (t.CustomState != null) { total++; if (t.CustomState()) ok++; }
            if (total == 0) return -1;
            return ok == total ? 2 : ok > 0 ? 1 : 0;
        }

        static string Encode(object v, RegistryValueKind k)
        {
            if (v == null) return null;
            if (k == RegistryValueKind.Binary) return Convert.ToBase64String((byte[])v);
            if (k == RegistryValueKind.MultiString) return Js.Serialize(v);
            return v.ToString();
        }

        static object Decode(string s, RegistryValueKind k)
        {
            switch (k)
            {
                case RegistryValueKind.Binary: return Convert.FromBase64String(s);
                case RegistryValueKind.DWord: return int.Parse(s);
                case RegistryValueKind.QWord: return long.Parse(s);
                case RegistryValueKind.MultiString: return Js.Deserialize<string[]>(s);
                default: return s;
            }
        }

        static string FirstMissing(string hive, string path)
        {
            string cur = "";
            foreach (var part in path.Split('\\'))
            {
                cur = cur.Length == 0 ? part : cur + "\\" + part;
                if (!KeyExists(hive, cur)) return cur;
            }
            return null;
        }

        static Saved Capture(Op o)
        {
            var s = new Saved { Id = o.Id, CreatedFrom = FirstMissing(o.Hive, o.Path) };
            using (var r = Root(o.Hive))
            using (var k = r.OpenSubKey(o.Path))
            {
                if (k == null) return s;
                var v = k.GetValue(o.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v == null) return s;
                var kind = k.GetValueKind(o.Name);
                s.Existed = true; s.Kind = (int)kind; s.Data = Encode(v, kind);
            }
            return s;
        }

        static void WriteValue(string hive, string path, string name, object value, RegistryValueKind kind)
        {
            using (var r = Root(hive))
            {
                if (value == null)
                {
                    using (var k = r.OpenSubKey(path, true)) if (k != null) k.DeleteValue(name, false);
                }
                else
                {
                    using (var k = r.CreateSubKey(path)) k.SetValue(name, value, kind);
                }
            }
        }

        static void PruneEmpty(string hive, string path, string top)
        {
            using (var r = Root(hive))
                while (path.Length >= top.Length)
                {
                    using (var k = r.OpenSubKey(path))
                        if (k != null && (k.ValueCount > 0 || k.SubKeyCount > 0)) return;
                    r.DeleteSubKey(path, false);
                    int i = path.LastIndexOf('\\');
                    if (i < 0) return;
                    path = path.Substring(0, i);
                }
        }

        // ---- backup store
        static Dictionary<string, Saved> Load(string id)
        {
            var s = Read("HKLM", Store, id) as string;
            return s == null ? new Dictionary<string, Saved>() : Js.Deserialize<List<Saved>>(s).ToDictionary(x => x.Id);
        }
        static void Save(string id, Dictionary<string, Saved> d)
        {
            WriteValue("HKLM", Store, id, d.Count == 0 ? null : Js.Serialize(d.Values.ToList()), RegistryValueKind.String);
        }
        public static bool HasBackup(string id) { return Read("HKLM", Store, id) != null; }

        public static void Apply(Tweak t) { Apply(t, null); }
        // note: gets the values right before this change, first the registry ones, then with the custom part
        public static void Apply(Tweak t, Action<List<Saved>> note)
        {
            if (t.First != null) t.First();
            if (t.Title != null) Safety.Before(t.Title);
            var before = Journal.Values(t);
            var saved = Load(t.Id);
            var ops = t.Ops.Where(Applicable).ToList();
            foreach (var o in ops) if (!saved.ContainsKey(o.Id)) saved[o.Id] = Capture(o);
            var was = note == null ? null : ops.Select(Capture).ToList(); if (note != null) note(was);
            Save(t.Id, saved);                                   // the backup is written before anything changes
            foreach (var o in ops)
            {
                WriteValue(o.Hive, o.Path, o.Name, o.Value, o.Kind);
                if (o.Service != null) StopService(o.Service);
            }
            if (t.CustomApply != null && !t.CustomState())
            {
                var data = t.CustomApply(); if (note != null) { was.Add(new Saved { Id = "custom", Existed = true, Data = data }); note(was); }
                if (!saved.ContainsKey("custom")) { saved["custom"] = new Saved { Id = "custom", Existed = true, Data = data }; Save(t.Id, saved); }
                else if (t.CustomMerge != null) { saved["custom"].Data = t.CustomMerge(saved["custom"].Data, data); Save(t.Id, saved); }
            }
            if (t.After != null) t.After();
            Journal.Tweak(t, true, before); Log("ON   " + t.Id + "  " + t.Title);
        }

        // back to exactly the given values; forget = this tweak had no backup of its own before
        public static void UndoTo(Tweak t, List<Saved> was, bool forget)
        {
            Safety.Before(t.Title); var before = Journal.Values(t); foreach (var s in was.Where(x => x.Id != "custom")) { Restore(s); var o = t.Ops.FirstOrDefault(x => x.Id == s.Id); if (o != null && o.Service != null) StartServiceIfAuto(o); }
            var c = was.FirstOrDefault(x => x.Id == "custom"); if (c != null && t.CustomUndo != null) t.CustomUndo(c.Data); if (forget) Save(t.Id, new Dictionary<string, Saved>()); if (t.After != null) t.After(); Journal.Tweak(t, false, before); Log("BACK " + t.Id + "  " + t.Title);
        }

        public static void Undo(Tweak t)
        {
            if (t.Title != null) Safety.Before(t.Title);
            var before = Journal.Values(t);
            var saved = Load(t.Id);
            foreach (var o in t.Ops.Where(Applicable))
            {
                Saved s;
                if (saved.TryGetValue(o.Id, out s))
                {
                    var kind = (RegistryValueKind)s.Kind;
                    if (s.Existed) WriteValue(o.Hive, o.Path, o.Name, Decode(s.Data, kind), kind);
                    else
                    {
                        WriteValue(o.Hive, o.Path, o.Name, null, o.Kind);
                        if (s.CreatedFrom != null) PruneEmpty(o.Hive, o.Path, s.CreatedFrom);
                    }
                    // the tweak was already on before this app touched it: fall back to the Windows default
                    if (!t.ExactUndo && IsOn(o)) ToDefault(o);
                }
                else ToDefault(o);
                if (o.Service != null) StartServiceIfAuto(o);
            }
            if (t.CustomUndo != null)
            {
                Saved c; t.CustomUndo(saved.TryGetValue("custom", out c) ? c.Data : null);
            }
            Save(t.Id, new Dictionary<string, Saved>());
            if (t.After != null) t.After();
            Journal.Tweak(t, false, before); Log("OFF  " + t.Id + "  " + t.Title);
        }

        // exactly the saved value, or nothing when there was nothing
        public static void Restore(Saved s)
        {
            var p = s.Id.Split(new[] { '|' }, 3); if (p.Length != 3) throw new Exception("пошкоджений запис"); var kind = (RegistryValueKind)s.Kind; if (s.Existed) { WriteValue(p[0], p[1], p[2], Decode(s.Data, kind), kind); return; } WriteValue(p[0], p[1], p[2], null, RegistryValueKind.String); if (s.CreatedFrom != null) PruneEmpty(p[0], p[1], s.CreatedFrom);
        }
        static void ToDefault(Op o)
        {
            WriteValue(o.Hive, o.Path, o.Name, o.Default, o.Kind);
            if (o.Default == null && o.RemoveRoot != null) PruneEmpty(o.Hive, o.Path, o.RemoveRoot);
        }

        static void StopService(string name)
        {
            try
            {
                using (var s = new ServiceController(name))
                    if (s.Status == ServiceControllerStatus.Running && s.CanStop) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); }
            }
            catch (Exception e) { Log("     service " + name + " not stopped now: " + e.Message); }
        }
        static void StartServiceIfAuto(Op o)
        {
            if (!Same(Read(o.Hive, o.Path, o.Name), 2)) return;
            try { using (var s = new ServiceController(o.Service)) if (s.Status == ServiceControllerStatus.Stopped) s.Start(); }
            catch (Exception e) { Log("     service " + o.Service + " starts after reboot: " + e.Message); }
        }

        public static string LogFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SharixOptimization", "log.txt"); }
        }
        public static void Log(string s)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(LogFile)); File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss  ") + s + Environment.NewLine); }
            catch { }
        }

        public static string Run(string exe, string args, bool check)
        {
            var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            var err = p.StandardError.ReadToEndAsync();
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (check && p.ExitCode != 0) throw new Exception(exe + " " + args + ": " + err.Result.Trim());
            return p.ExitCode == 0 ? o : "";
        }
    }

    // ------------------------------------------------------------------ catalog
    public static class Catalog
    {
        const string CV = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
        const string Pol = @"SOFTWARE\Policies\Microsoft\Windows\";
        const string Svc = @"SYSTEM\CurrentControlSet\Services\";
        const string Adv = CV + @"Explorer\Advanced";

        static Op D(string hive, string path, string name, int val, object def)
        { return new Op { Hive = hive, Path = path, Name = name, Kind = RegistryValueKind.DWord, Value = val, Default = def }; }
        static Op S(string hive, string path, string name, string val, object def)
        { return new Op { Hive = hive, Path = path, Name = name, Kind = RegistryValueKind.String, Value = val, Default = def }; }
        static Op Off(string service, int def)
        { return new Op { Hive = "HKLM", Path = Svc + service, Name = "Start", Kind = RegistryValueKind.DWord, Value = 4, Default = def, Service = service }; }

        static Tweak T(string id, string group, string title, string text, bool rec, bool reboot, string risk, params Op[] ops)
        { return new Tweak { Id = id, Group = group, Title = title, Text = text, Recommended = rec, Reboot = reboot, Risk = risk, Ops = ops.ToList() }; }

        public static Tweak GamePriority(string exe)
        {
            return T("game:" + exe.ToLowerInvariant(), "", exe, "", false, false, "",
                D("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + exe + @"\PerfOptions", "CpuPriorityClass", 3, null));
        }

        public static List<Tweak> Build()
        {
            var l = new List<Tweak>();
            const string fps = "FPS і затримка", bg = "Фонові процеси", ui = "Інтерфейс", priv = "Реклама і телеметрія", test = "Перевір у бенчмарку";
            const string sp = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";

            l.Add(new Tweak
            {
                Id = "power", Group = fps, Title = "План живлення для гри", Recommended = true,
                Text = "Ядра не паркуються, буст одразу, USB і PCIe не засинають. Сон ядер лишається, бо без нього Ryzen втрачає буст.",
                CustomState = Power.IsOn, CustomApply = Power.On, CustomUndo = Power.Undo
            });
            var timer = T("timer", fps, "Таймер Windows 0,5 мс", "Рівніший час кадру. Запускається разом із Windows.", true, true, "",
                D("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1, null));
            timer.CustomState = TimerTask.IsOn; timer.CustomApply = TimerTask.On; timer.CustomUndo = TimerTask.Undo;
            l.Add(timer);
            l.Add(T("foreground", fps, "Більше часу процесора активній грі", "Вікно на передньому плані отримує довші відрізки часу CPU.", true, false, "",
                D("HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x26, 2)));
            l.Add(T("cs2prio", fps, "Високий пріоритет для CS2", "Windows сама запускає cs2.exe з пріоритетом High.", true, false, "",
                GamePriority("cs2.exe").Ops[0]));
            l.Add(new Tweak
            {
                Id = "nvprofile", Group = fps, Title = "Профіль NVIDIA для CS2", Recommended = true,
                Text = "Відеокарта не скидає частоти в грі, фільтрація текстур на швидкість, без Ansel і вертикальної синхронізації, кеш шейдерів без ліміту. CUDA - Force P2 State вимкнено: це для програм на CUDA поруч із грою, сам по собі FPS не додає. Зникає після чистого встановлення драйвера.",
                Available = Nv.Available, CustomState = Nv.IsOn, CustomApply = Nv.On, CustomUndo = Nv.Undo, CustomMerge = Nv.Merge
            });
            l.Add(T("throttle", fps, "Не сповільнювати процеси", "Вимикає Power Throttling: Windows не переводить програми в економний режим.", true, true, "",
                D("HKLM", @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1, null)));
            l.Add(new Tweak
            {
                Id = "bgtasks", Group = fps, Title = "Без раптових завдань Windows", Recommended = true,
                Text = "Вимикає збір даних про сумісність, який може на кілька хвилин навантажити процесор посеред гри.",
                CustomState = BgTasks.IsOn, CustomApply = BgTasks.On, CustomUndo = BgTasks.Undo
            });
            l.Add(T("mmcss", fps, "Менше резерву CPU під фон", "Для фонових задач резервується 10% замість 20%, без обмеження мережі під час звуку.", true, true, "",
                D("HKLM", sp, "SystemResponsiveness", 10, 20),
                D("HKLM", sp, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), 10)));
            l.Add(T("dvr", fps, "Вимкнути запис Xbox Game Bar", "Прибирає фоновий запис екрана під час гри.", true, false, "",
                D("HKCU", @"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                D("HKCU", CV + "GameDVR", "AppCaptureEnabled", 0, 1),
                D("HKLM", Pol + "GameDVR", "AllowGameDVR", 0, null)));
            l.Add(T("gamemode", fps, "Ігровий режим Windows", "Відкладає оновлення й фонові задачі, поки йде гра.", true, false, "",
                D("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 0)));
            l[l.Count - 1].Ops[0].AbsentIsOn = true;
            var mouse = T("mouse", fps, "Вимкнути прискорення миші", "Курсор рухається 1:1. У CS2 на приціл не впливає, бо там raw input.", true, false, "",
                S("HKCU", @"Control Panel\Mouse", "MouseSpeed", "0", "1"),
                S("HKCU", @"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                S("HKCU", @"Control Panel\Mouse", "MouseThreshold2", "0", "10"));
            mouse.After = Native.ReloadMouse;
            l.Add(mouse);
            l.Add(T("mousethrottle", fps, "Не обмежувати мишу у фонових вікнах", "Вимикає урізання частоти миші для вікон у фоні.", true, true, "",
                D("HKCU", @"Control Panel\Mouse", "RawMouseThrottleEnabled", 0, null)));

            l.Add(T("mpo", test, "Вимкнути Multiplane Overlay", "Лікує мерехтіння й ривки на частині ПК. На інших додає затримку у віконному режимі.", false, true, "test",
                D("HKLM", @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5, null)));
            l.Add(T("hags", test, "Вимкнути апаратне планування GPU", "HAGS потрібен для генерації кадрів DLSS. У CS2 різниця залежить від драйвера.", false, true, "test",
                D("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1, null)));
            l.Add(T("hvci", test, "Вимкнути цілісність пам'яті", "Дає кілька відсотків FPS, але послаблює захист Windows. FACEIT може вимагати її увімкненою.", false, true, "care",
                D("HKLM", @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0, null)));
            l.Add(Vbs.Make(test));

            var exe = Cs2.Exe();
            if (exe != null)
                l.Add(T("fso", test, "Вимкнути оптимізацію повного екрана для CS2", "Діє, лише якщо в CS2 вибрано «На весь екран», а не вікно.", false, false, "test",
                    S("HKCU", @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", exe, "~ DISABLEDXMAXIMIZEDWINDOWEDMODE", null)));
            const string cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            using (var k = Registry.LocalMachine.OpenSubKey(cls))
                foreach (var n in k == null ? new string[0] : k.GetSubKeyNames().Where(x => Regex.IsMatch(x, @"^\d{4}$")))
                    if (Convert.ToString(Engine.Read("HKLM", cls + "\\" + n, "ProviderName")).Contains("NVIDIA"))
                    {
                        l.Add(T("p0", test, "Тримати відеокарту на максимальних частотах завжди", "Навіть на робочому столі. Тепліше й більше світла, ніж із профілем NVIDIA, який діє тільки в грі.", false, true, "test",
                            D("HKLM", cls + "\\" + n, "DisableDynamicPstate", 1, null)));
                        break;
                    }
            const string mm = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
            l.Add(T("mitig", test, "Вимкнути захист від Spectre і Meltdown", "Приріст на Ryzen 5000 малий, зазвичай 1-3%. Знімає захист процесора від крадіжки даних через браузер.", false, true, "care",
                D("HKLM", mm, "FeatureSettingsOverride", 3, null), D("HKLM", mm, "FeatureSettingsOverrideMask", 3, null)));

            l.Add(T("wudrivers", bg, "Не міняти драйвери через Windows Update", "Windows не поставить свій драйвер відеокарти замість твого. Інші драйвери теж оновлюй сам.", false, false, "",
                D("HKLM", Pol + "WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1, null)));
            l.Add(T("nvtelemetry", priv, "Вимкнути телеметрію NVIDIA", "Є лише в частини старих драйверів. На роботу відеокарти не впливає.", false, false, "", Off("NvTelemetryContainer", 2)));
            l.Add(T("maint", bg, "Вимкнути автоматичне обслуговування", "Windows не перевіряє й не оптимізує диск у простої. На SSD раз на місяць запускай оптимізацію сам.", false, false, "",
                D("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled", 1, null)));
            l.Add(T("bgapps", bg, "Заборонити фонову роботу програм Store", "Програми з Microsoft Store не працюють, поки закриті. Сповіщень від них не буде.", false, false, "",
                D("HKLM", Pol + "AppPrivacy", "LetAppsRunInBackground", 2, null)));
            l.Add(T("delivery", bg, "Не роздавати оновлення іншим ПК", "Windows не вантажить твій інтернет роздачею оновлень.", true, false, "",
                D("HKLM", Pol + "DeliveryOptimization", "DODownloadMode", 0, null)));
            l.Add(T("faststartup", bg, "Вимкнути швидкий запуск", "Кожне вимкнення ПК стає повним, драйвери стартують начисто.", true, false, "",
                D("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1)));
            l.Add(T("xbox", bg, "Вимкнути служби Xbox", "Не вмикай, якщо граєш через Game Pass або з геймпадом Xbox.", false, false, "",
                Off("XblAuthManager", 3), Off("XblGameSave", 3), Off("XboxGipSvc", 3), Off("XboxNetApiSvc", 3)));
            l.Add(T("print", bg, "Вимкнути службу друку", "Тільки якщо немає принтера.", false, false, "", Off("Spooler", 2)));
            l.Add(T("sysmain", bg, "Вимкнути SysMain", "Менше фонового читання диска. На SSD різниця мала.", false, false, "", Off("SysMain", 2)));
            l.Add(T("search", bg, "Вимкнути індексацію пошуку", "Менше фонової роботи, але пошук файлів стане повільним.", false, false, "", Off("WSearch", 2)));

            l.Add(T("telemetry", priv, "Вимкнути телеметрію", "Зупиняє службу DiagTrack і зменшує збір даних до мінімуму.", true, false, "",
                D("HKLM", Pol + "DataCollection", "AllowTelemetry", 0, null), Off("DiagTrack", 2)));
            const string cdm = CV + "ContentDeliveryManager";
            l.Add(T("ads", priv, "Прибрати рекламу й поради", "Без рекомендованих програм у Пуску і без тихого встановлення застосунків.", true, false, "",
                D("HKCU", cdm, "SilentInstalledAppsEnabled", 0, 1),
                D("HKCU", cdm, "SystemPaneSuggestionsEnabled", 0, 1),
                D("HKCU", cdm, "SubscribedContent-338389Enabled", 0, 1),
                D("HKCU", CV + "AdvertisingInfo", "Enabled", 0, 1)));
            l.Add(T("bing", priv, "Пошук у Пуску без Bing", "Меню Пуск шукає тільки на цьому ПК.", true, false, "",
                D("HKCU", @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null)));
            l.Add(T("widgets", priv, "Вимкнути віджети", "Прибирає панель новин. Нові версії Windows можуть не дозволити цю зміну, тоді вимкни віджети в параметрах панелі завдань.", false, false, "",
                D("HKLM", @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null)));

            var anim = T("anim", ui, "Без анімацій і прозорості", "Вікна й меню відкриваються одразу. Діє після повторного входу.", false, false, "",
                S("HKCU", @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1"),
                D("HKCU", Adv, "TaskbarAnimations", 0, 1),
                D("HKCU", CV + @"Themes\Personalize", "EnableTransparency", 0, 1),
                S("HKCU", @"Control Panel\Desktop", "MenuShowDelay", "0", "400"));
            l.Add(anim);
            const string ctx = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
            var menu = T("context", ui, "Повне контекстне меню", "Правий клік одразу показує всі пункти, як у Windows 10. Діє після повторного входу.", false, false, "",
                S("HKCU", ctx + @"\InprocServer32", "", "", null));
            menu.Ops[0].RemoveRoot = ctx;
            l.Add(menu);
            l.Add(T("alttab", ui, "Класичний Alt+Tab", "Компактні іконки замість великих мініатюр.", false, false, "",
                D("HKCU", CV + "Explorer", "AltTabSettings", 1, null)));
            l.Add(T("sticky", ui, "Без вікна залипання клавіш", "П'ять натискань Shift або довгий правий Shift більше не викидають із гри. Не вимикай, якщо користуєшся спеціальними можливостями.", false, false, "",
                S("HKCU", @"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510"), S("HKCU", @"Control Panel\Accessibility\Keyboard Response", "Flags", "122", "126"), S("HKCU", @"Control Panel\Accessibility\ToggleKeys", "Flags", "58", "62")));
            l.Add(Windowed.Make(test));
            l.Add(T("toasts", ui, "Вимкнути сповіщення", "Нічого не вилазить поверх гри. Повідомлень із месенджерів теж не буде.", false, false, "",
                D("HKCU", CV + "PushNotifications", "ToastEnabled", 0, 1)));
            return l;
        }
    }

    public static class Power
    {
        public static string Pack = "99999999-9999-4999-8999-999999999999", Own = "5a415249-5800-4000-8000-000000000001";
        const string High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public static string Active()
        {
            return Regex.Match(Engine.Run("powercfg.exe", "/getactivescheme", false), "[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}").Value.ToLowerInvariant();
        }
        public static bool IsOn() { var a = Active(); return a == Pack || a == Own || a == High || a == Ultimate; }
        public static string On()
        {
            var old = Active();
            var list = Engine.Run("powercfg.exe", "/list", false).ToLowerInvariant();
            string use = list.Contains(Pack) ? Pack : Own;
            if (use == Own && !list.Contains(Own))
            {
                if (Engine.Run("powercfg.exe", "/duplicatescheme " + Ultimate + " " + Own, false) == "")
                    Engine.Run("powercfg.exe", "/duplicatescheme " + High + " " + Own, true);
                Engine.Run("powercfg.exe", "/changename " + Own + " \"Sharix Performance\"", true);
                const string cpu = "54533251-82be-4824-96c1-47b60b740d00 ";
                foreach (var v in new[] {
                    cpu + "0cc5b647-c1df-4637-891a-dec35c318583 100",      // no core parking
                    cpu + "be337238-0d82-4146-a960-4f3749d470c7 2",        // aggressive boost
                    cpu + "36687f9e-e3a5-4dbf-b1dc-15eb381c6863 0",        // energy preference: performance
                    cpu + "bc5038f7-23e0-4960-96da-33abaf5935ec 100",      // maximum state 100%
                    "501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5 0",     // PCIe link power saving off
                    "2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0" })   // USB selective suspend off
                    Engine.Run("powercfg.exe", "/setacvalueindex " + Own + " " + v, false);
            }
            Engine.Run("powercfg.exe", "/setactive " + use, true);
            return old;
        }
        public static void Undo(string old)
        {
            Engine.Run("powercfg.exe", "/setactive " + (string.IsNullOrEmpty(old) ? Balanced : old), true);
        }
    }

    public static class TimerTask
    {
        public static string PackTask = "TimerResolution0.5ms", OwnTask = "SharixTimer";
        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sharix Optimization"); } }
        public static string Xml(string task) { return Engine.Run("schtasks.exe", "/query /tn \"" + task + "\" /xml", false); }
        public static bool Enabled(string xml)
        {
            if (xml == "") return false;
            var m = Regex.Match(xml, @"<Settings>.*?<Enabled>(\w+)</Enabled>.*?</Settings>", RegexOptions.Singleline);
            return !m.Success || m.Groups[1].Value.ToLowerInvariant() == "true";
        }
        public static bool IsOn() { return Enabled(Xml(PackTask)) || Enabled(Xml(OwnTask)); }
        public static string On()
        {
            if (Xml(PackTask) != "")
            {
                Engine.Run("schtasks.exe", "/change /tn \"" + PackTask + "\" /enable", true);
                Engine.Run("schtasks.exe", "/run /tn \"" + PackTask + "\"", true);
                return "pack";
            }
            Install("SharixTimer.exe", OwnTask, "", false);
            return "own";
        }
        // unpacks a helper program and starts it with Windows; no 72-hour limit, works on battery too
        public static void Install(string file, string task, string args, bool system)
        {
            Directory.CreateDirectory(Dir);
            var exe = Path.Combine(Dir, file);
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file))) { p.Kill(); p.WaitForExit(3000); }
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
            using (var f = File.Create(exe)) s.CopyTo(f);
            Func<string, string> x = System.Security.SecurityElement.Escape; string user = Environment.UserDomainName + "\\" + Environment.UserName;
            var xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers>"
                + (system ? "<BootTrigger><Enabled>true</Enabled></BootTrigger>" : "<LogonTrigger><Enabled>true</Enabled><UserId>" + x(user) + "</UserId></LogonTrigger>")
                + "</Triggers><Principals><Principal id=\"Author\">" + (system ? "<UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel>" : "<UserId>" + x(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel>")
                + "</Principal></Principals><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><Enabled>true</Enabled><ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings>"
                + "<Actions Context=\"Author\"><Exec><Command>" + x(exe) + "</Command>" + (args == "" ? "" : "<Arguments>" + x(args) + "</Arguments>") + "</Exec></Actions></Task>";
            var tmp = Path.Combine(Dir, task + ".xml");
            try { File.WriteAllText(tmp, xml, System.Text.Encoding.Unicode); Engine.Run("schtasks.exe", "/create /f /tn " + task + " /xml \"" + tmp + "\"", true); } finally { File.Delete(tmp); }
            Engine.Run("schtasks.exe", "/run /tn " + task, true);
        }
        public static void Undo(string data)
        {
            if (Xml(PackTask) != "")
            {
                Engine.Run("schtasks.exe", "/end /tn \"" + PackTask + "\"", false);
                Engine.Run("schtasks.exe", "/change /tn \"" + PackTask + "\" /disable", true);
            }
            if (Xml(OwnTask) != "")
            {
                Engine.Run("schtasks.exe", "/end /tn " + OwnTask, false);
                Engine.Run("schtasks.exe", "/delete /f /tn " + OwnTask, true);
                foreach (var p in Process.GetProcessesByName("SharixTimer")) { p.Kill(); p.WaitForExit(3000); }
            }
        }
    }

    public static class Native
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint a, uint b, int[] c, uint d);
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        [DllImport("ntdll.dll")] static extern int NtQueryTimerResolution(out uint min, out uint max, out uint cur);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        public static void ReloadMouse()
        {
            Func<string, int> g = n => { int v; return int.TryParse(Convert.ToString(Engine.Read("HKCU", @"Control Panel\Mouse", n)), out v) ? v : 0; };
            SystemParametersInfo(0x0004, 0, new[] { g("MouseThreshold1"), g("MouseThreshold2"), g("MouseSpeed") }, 0x02);
        }
        public static double TimerMs() { uint a, b, c; NtQueryTimerResolution(out a, out b, out c); return c / 10000.0; }

        // per logical CPU: idle, total, dpc + interrupt (100 ns units)
        public static long[][] CpuTimes()
        {
            int n = Environment.ProcessorCount, len = n * 48, ret;
            var p = Marshal.AllocHGlobal(len);
            try
            {
                if (NtQuerySystemInformation(8, p, len, out ret) != 0) return null;
                var r = new long[n][];
                for (int i = 0; i < n; i++)
                {
                    long idle = Marshal.ReadInt64(p, i * 48), kernel = Marshal.ReadInt64(p, i * 48 + 8), user = Marshal.ReadInt64(p, i * 48 + 16);
                    long dpc = Marshal.ReadInt64(p, i * 48 + 24), irq = Marshal.ReadInt64(p, i * 48 + 32);
                    r[i] = new[] { idle, kernel + user, dpc + irq };
                }
                return r;
            }
            finally { Marshal.FreeHGlobal(p); }
        }
    }

    // ------------------------------------------------------------------ interrupt pinning
    public class Dev
    {
        public string Id, Name, Kind;
        public int Core = -1;            // -1 = Windows decides
        public bool High, Msi;
        public int NewCore; public bool NewHigh;
        public string Base { get { return @"SYSTEM\CurrentControlSet\Enum\" + Id + @"\Device Parameters\Interrupt Management\"; } }
        public bool Changed { get { return NewCore != Core || NewHigh != High; } }

        public Tweak ToTweak()
        {
            var t = new Tweak { Id = "irq:" + Id.Replace('\\', '/'), Title = Name, Reboot = true, ExactUndo = true };
            string p = Base + "Affinity Policy";
            byte[] mask = null;
            if (NewCore >= 0)
            {
                ulong m = 0;
                for (int i = 0; i < Hw.PerCore; i++) m |= 1UL << (NewCore * Hw.PerCore + i);
                mask = BitConverter.GetBytes(m);
            }
            t.Ops.Add(new Op { Hive = "HKLM", Path = p, Name = "DevicePolicy", Kind = RegistryValueKind.DWord, Value = NewCore >= 0 ? (object)4 : null });
            t.Ops.Add(new Op { Hive = "HKLM", Path = p, Name = "AssignmentSetOverride", Kind = RegistryValueKind.Binary, Value = mask });
            t.Ops.Add(new Op { Hive = "HKLM", Path = p, Name = "DevicePriority", Kind = RegistryValueKind.DWord, Value = NewHigh ? (object)3 : null });
            return t;
        }

        public static List<Dev> Scan()
        {
            var l = new List<Dev>();
            using (var q = new ManagementObjectSearcher("SELECT Name, PNPDeviceID, PNPClass FROM Win32_PnPEntity WHERE Present = TRUE AND PNPDeviceID LIKE 'PCI%'"))
                foreach (ManagementObject o in q.Get())
                {
                    string cls = Convert.ToString(o["PNPClass"]), name = Convert.ToString(o["Name"]), kind = null;
                    if (cls == "Display") kind = "Відеокарта";
                    else if (cls == "Net") kind = "Мережа";
                    else if (cls == "USB") kind = "USB: миша, клавіатура";
                    else if (cls == "MEDIA" || name.IndexOf("Audio", StringComparison.OrdinalIgnoreCase) >= 0) kind = "Звук";
                    if (kind == null) continue;
                    var d = new Dev { Id = Convert.ToString(o["PNPDeviceID"]), Name = name, Kind = kind };
                    d.Msi = Engine.Same(Engine.Read("HKLM", d.Base + "MessageSignaledInterruptProperties", "MSISupported"), 1);
                    d.High = Engine.Same(Engine.Read("HKLM", d.Base + "Affinity Policy", "DevicePriority"), 3);
                    var mask = Engine.Read("HKLM", d.Base + "Affinity Policy", "AssignmentSetOverride") as byte[];
                    if (mask != null && Engine.Same(Engine.Read("HKLM", d.Base + "Affinity Policy", "DevicePolicy"), 4))
                    {
                        int bit = -1;
                        for (int i = 0; i < mask.Length * 8 && bit < 0; i++) if ((mask[i / 8] & (1 << (i % 8))) != 0) bit = i;
                        if (bit >= 0 && bit / Hw.PerCore < Hw.Cores) d.Core = bit / Hw.PerCore;
                    }
                    d.NewCore = d.Core; d.NewHigh = d.High;
                    l.Add(d);
                }
            var order = new[] { "Відеокарта", "USB: миша, клавіатура", "Мережа", "Звук" };
            return l.OrderBy(x => Array.IndexOf(order, x.Kind)).ThenBy(x => x.Name).ToList();
        }
    }

    public static class Hw
    {
        public static int Cores = Environment.ProcessorCount, PerCore = 1;
        public static List<string[]> Facts = new List<string[]>();
        static string One(string cls, string prop)
        {
            using (var q = new ManagementObjectSearcher("SELECT " + prop + " FROM " + cls))
                return string.Join(", ", q.Get().Cast<ManagementObject>().Select(o => Convert.ToString(o[prop]).Trim()).Distinct());
        }
        public static void LoadCpu()
        {
            int c; if (int.TryParse(One("Win32_Processor", "NumberOfCores"), out c) && c > 0 && Environment.ProcessorCount % c == 0) { Cores = c; PerCore = Environment.ProcessorCount / c; }
        }
        public static void Load()
        {
            var f = new List<string[]>();
            f.Add(new[] { "Процесор", One("Win32_Processor", "Name") });
            using (var q = new ManagementObjectSearcher("SELECT Capacity, ConfiguredClockSpeed FROM Win32_PhysicalMemory"))
            {
                var m = q.Get().Cast<ManagementObject>().ToList();
                if (m.Count > 0) f.Add(new[] { "Пам'ять", (m.Sum(o => Convert.ToInt64(o["Capacity"])) >> 30) + " ГБ, " + m.Count + " пл., " + m[0]["ConfiguredClockSpeed"] + " МТ/с" });
            }
            using (var q = new ManagementObjectSearcher("SELECT Name, DriverVersion, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController"))
                foreach (ManagementObject o in q.Get())
                {
                    string name = Convert.ToString(o["Name"]);
                    f.Add(new[] { "Відеокарта", name.Contains("Basic Display") ? "Драйвер не встановлено (базовий драйвер Windows)" : name });
                    if (o["CurrentRefreshRate"] != null) f.Add(new[] { "Екран", o["CurrentHorizontalResolution"] + "×" + o["CurrentVerticalResolution"] + ", " + o["CurrentRefreshRate"] + " Гц" });
                }
            f.Add(new[] { "Таймер", Native.TimerMs().ToString("0.0##") + " мс" });
            f.Add(new[] { "Windows", One("Win32_OperatingSystem", "Caption") + ", збірка " + One("Win32_OperatingSystem", "BuildNumber") });
            Facts = f;
        }
    }
}
