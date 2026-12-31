// System repair, game profiles, custom resolutions.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Sharix
{
    public class Fix { public string Group, Title, Text, Warn, Busy = "Виправляю…"; public bool Reboot, Long; public Action Act; }
    public static class Fixes
    {
        static void Ps(string cmd) { Engine.Run(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -Command \"$ErrorActionPreference='Stop'; " + cmd + "\"", true); }
        static void Stop(params string[] n) { foreach (var s in n) try { using (var c = new ServiceController(s)) if (c.Status != ServiceControllerStatus.Stopped) { c.Stop(); c.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(25)); } } catch (Exception e) { Engine.Log("stop " + s + ": " + e.Message); } }
        static void Start(params string[] n) { foreach (var s in n) try { using (var c = new ServiceController(s)) if (c.Status == ServiceControllerStatus.Stopped) c.Start(); } catch (Exception e) { Engine.Log("start " + s + ": " + e.Message); } }
        // "name=start type"; missing services are skipped
        static void Restore(params string[] list)
        {
            foreach (var x in list) { var p = x.Split('='); if (!Apps.KeyExists("HKLM", @"SYSTEM\CurrentControlSet\Services\" + p[0])) continue; Engine.Run("sc.exe", "config " + p[0] + " start= " + (p[1] == "2" ? "auto" : "demand"), true); if (p[1] == "2") Start(p[0]); }
        }
        static void Allow(string what)
        {
            foreach (var hive in new[] { "HKLM", "HKCU" }) using (var r = RegistryKey.OpenBaseKey(hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64)) foreach (var s in new[] { "", @"\NonPackaged" })
                        using (var k = r.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + what + s, true)) if (k != null) k.SetValue("Value", "Allow");
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", true)) if (k != null) k.DeleteValue(what == "webcam" ? "LetAppsAccessCamera" : "LetAppsAccessMicrophone", false);
        }
        static void Aside(string dir) { if (Directory.Exists(dir)) Directory.Move(dir, dir + ".sharix-" + DateTime.Now.ToString("yyyyMMddHHmmss")); }

        public static List<Fix> All()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), loc = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); const string a = "Windows", b = "Мережа", c = "Пристрої", d = "Ігри";
            return new List<Fix> {
                new Fix { Group = a, Title = "Створити точку відновлення", Text = "Зроби перед великими змінами, щоб можна було повернути Windows назад", Busy = "Створюю точку відновлення…", Act = () => Ps("Enable-ComputerRestore -Drive '" + win.Substring(0, 3) + "'; Checkpoint-Computer -Description 'Sharix Optimization' -RestorePointType MODIFY_SETTINGS -WarningAction Stop") },
                new Fix { Group = a, Title = "Відновити образ Windows (DISM)", Text = "Завантажує пошкоджені компоненти з Microsoft. Від 5 до 30 хвилин. Запускай перед перевіркою SFC", Long = true, Busy = "DISM відновлює образ Windows, це надовго…", Act = () => Engine.Run("Dism.exe", "/Online /Cleanup-Image /RestoreHealth /Quiet /NoRestart", true) },
                new Fix { Group = a, Title = "Перевірити системні файли (SFC)", Text = "Знаходить і замінює пошкоджені файли Windows. Від 3 до 15 хвилин", Long = true, Busy = "SFC перевіряє системні файли, це надовго…", Act = () => Engine.Run("sfc.exe", "/scannow", true) },
                new Fix { Group = a, Title = "Перевірити диск", Text = "Шукає помилки файлової системи без перезавантаження", Long = true, Busy = "Перевіряю диск…", Act = () => Engine.Run("chkdsk.exe", win.Substring(0, 2) + " /scan", true) },
                new Fix { Group = a, Title = "Полагодити Windows Update", Text = "Скидає кеш оновлень. Історія оновлень у параметрах очиститься", Reboot = true, Act = () => { Stop("wuauserv", "bits", "dosvc", "cryptsvc"); try { Aside(Path.Combine(win, "SoftwareDistribution")); Aside(Path.Combine(win, @"System32\catroot2")); } finally { Restore("wuauserv=3", "bits=3", "cryptsvc=2", "UsoSvc=2"); } } },
                new Fix { Group = a, Title = "Полагодити Microsoft Store", Text = "Очищає кеш магазину. Програми лишаються", Act = () => { using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsreset.exe"), "-i") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(90000); } },
                new Fix { Group = a, Title = "Оновити іконки й мініатюри", Text = "Коли іконки порожні або не ті. Панель завдань на мить зникне", Act = () => { foreach (var p in Process.GetProcessesByName("explorer")) using (p) { p.Kill(); p.WaitForExit(4000); } foreach (var f in Directory.GetFiles(Path.Combine(loc, @"Microsoft\Windows\Explorer"), "*cache_*.db")) try { File.Delete(f); } catch (Exception) { } System.Threading.Thread.Sleep(1500); if (Process.GetProcessesByName("explorer").Length == 0) Process.Start(Path.Combine(win, "explorer.exe")); } },
                new Fix { Group = a, Title = "Полагодити пошук", Text = "Вмикає службу пошуку й перебудовує індекс", Act = () => { Stop("WSearch"); using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Search", true)) if (k != null) k.SetValue("SetupCompletedSuccessfully", 0, RegistryValueKind.DWord); Restore("WSearch=2"); } },
                new Fix { Group = b, Title = "Очистити кеш DNS", Text = "Коли окремі сайти не відкриваються", Act = () => Engine.Run("ipconfig.exe", "/flushdns", true) },
                new Fix { Group = b, Title = "Скинути мережу", Text = "Winsock і TCP/IP до стандартних. Власна IP-адреса чи DNS теж скинуться", Warn = "Якщо ти вручну задавав IP або DNS, їх треба буде ввести знову.", Reboot = true, Act = () => { Engine.Run("netsh.exe", "winsock reset", true); Engine.Run("netsh.exe", "int ip reset", false); Engine.Run("ipconfig.exe", "/flushdns", false); } },
                new Fix { Group = b, Title = "Повернути служби мережі", Text = "Коли значок мережі показує «немає інтернету», а він є", Act = () => Restore("Dhcp=2", "Dnscache=2", "NlaSvc=3", "netprofm=3", "nsi=2", "WlanSvc=2") },
                new Fix { Group = c, Title = "Перезапустити звук", Text = "Коли звук зник або тріщить", Act = () => { Stop("Audiosrv", "AudioEndpointBuilder"); Restore("AudioEndpointBuilder=2", "Audiosrv=2"); } },
                new Fix { Group = c, Title = "Полагодити вебкамеру", Text = "Повертає службу камери й дозвіл програмам нею користуватися", Act = () => { Allow("webcam"); Restore("FrameServer=3", "FrameServerMonitor=3", "camsvc=3"); } },
                new Fix { Group = c, Title = "Полагодити мікрофон", Text = "Дозволяє програмам користуватися мікрофоном", Act = () => { Allow("microphone"); Restore("camsvc=3"); } },
                new Fix { Group = c, Title = "Повернути Bluetooth", Text = "Вмикає служби Bluetooth", Act = () => Restore("bthserv=3", "BTAGService=3", "BthAvctpSvc=3") },
                new Fix { Group = c, Title = "Повернути друк", Text = "Вмикає службу друку й очищає чергу", Act = () => { Stop("Spooler"); var q = Path.Combine(win, @"System32\spool\PRINTERS"); if (Directory.Exists(q)) foreach (var f in Directory.GetFiles(q)) try { File.Delete(f); } catch (Exception) { } Restore("Spooler=2"); } },
                new Fix { Group = d, Title = "GTA V і Rockstar", Text = "Повертає служби, без яких лаунчер Rockstar не запускається", Act = () => Restore("PcaSvc=2", "DPS=2", "DiagTrack=2", "SysMain=2") },
                new Fix { Group = d, Title = "Xbox і Game Pass", Text = "Повертає служби Xbox, якщо ігри з магазину не запускаються", Act = () => Restore("XblAuthManager=3", "XblGameSave=3", "XboxGipSvc=3", "XboxNetApiSvc=3", "GamingServices=2") } };
        }
    }

    // ---------------------------------------------------------------- game profiles
    public class GameDef { public string Name, Exe, Config; public bool Valve; public Dictionary<string, string[]> Keys = new Dictionary<string, string[]>(); public bool Installed { get { return Exe != null; } } }
    public static class GameProfiles
    {
        public static readonly string[] Levels = { "Максимум FPS", "Баланс", "Якість" }; const string Bak = ".sharix-profile.bak";
        static string Steam(string rel)
        {
            var s = Cs2.SteamDir(); if (s == null) return null; var libs = new List<string> { s }; var v = Path.Combine(s, @"steamapps\libraryfolders.vdf");
            if (File.Exists(v)) foreach (Match m in Regex.Matches(File.ReadAllText(v), "\"path\"\\s+\"(.+?)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            return libs.Select(l => Path.Combine(l, @"steamapps\common", rel)).FirstOrDefault(File.Exists);
        }
        static string Epic(string app, string rel)
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests"); if (!Directory.Exists(d)) return null;
            foreach (var f in Directory.GetFiles(d, "*.item")) try { var j = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); if (Convert.ToString(j["AppName"]) == app) { var e = Path.Combine(Convert.ToString(j["InstallLocation"]), rel); if (File.Exists(e)) return e; } } catch (Exception) { }
            return null;
        }
        static string Riot(string rel) { return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => Path.Combine(d.Name, "Riot Games", rel)).FirstOrDefault(File.Exists); }
        static string Newest(string dir) { return Directory.Exists(dir) ? Directory.GetFiles(dir, "GameUserSettings.ini", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTime).FirstOrDefault() : null; }
        static string Has(string f) { return f != null && File.Exists(f) ? f : null; }
        static void Unreal(GameDef g)
        {
            foreach (var k in new[] { "ShadowQuality", "PostProcessQuality", "EffectsQuality", "FoliageQuality", "ShadingQuality", "GlobalIlluminationQuality", "ReflectionQuality" }) g.Keys["sg." + k] = new[] { "0", "1", "3" };
            g.Keys["sg.ViewDistanceQuality"] = new[] { "1", "2", "3" }; g.Keys["sg.AntiAliasingQuality"] = new[] { "0", "2", "3" }; g.Keys["sg.TextureQuality"] = new[] { "1", "2", "3" };
            foreach (var k in new[] { "bUseVSync", "bMotionBlur" }) g.Keys[k] = new[] { "False", "False", "False" };
        }
        static void Put(GameDef g, string low, string mid, string high, params string[] keys) { foreach (var k in keys) g.Keys[k] = new[] { low, mid, high }; }

        public static List<GameDef> All()
        {
            string loc = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); var l = new List<GameDef>();
            var cs = new GameDef { Name = "Counter-Strike 2", Exe = Cs2.Exe(), Config = Scale.VideoFile(), Valve = true }; Put(cs, "0", "0", "1", "shaderquality"); Put(cs, "0", "2", "5", "r_texturefilteringquality"); Put(cs, "0", "2", "4", "msaa_samples"); Put(cs, "0", "1", "2", "videocfg_shadow_quality", "videocfg_texture_detail"); Put(cs, "0", "0", "2", "videocfg_particle_detail", "videocfg_ao_detail"); Put(cs, "1", "1", "1", "videocfg_dynamic_shadows", "r_low_latency"); Put(cs, "0", "0", "0", "mat_vsync", "videocfg_fsr_detail"); l.Add(cs);
            var v = new GameDef { Name = "Valorant", Exe = Riot(@"VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"), Config = Newest(Path.Combine(loc, @"VALORANT\Saved\Config")) }; Unreal(v); l.Add(v);
            var f = new GameDef { Name = "Fortnite", Exe = Epic("Fortnite", @"FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe"), Config = Newest(Path.Combine(loc, @"FortniteGame\Saved\Config")) }; Unreal(f); Put(f, "False", "False", "True", "bShowGrass"); l.Add(f);
            var d = new GameDef { Name = "Dota 2", Exe = Steam(@"dota 2 beta\game\bin\win64\dota2.exe"), Valve = true }; if (d.Exe != null) d.Config = Has(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(d.Exe), "..", "..", "dota", "cfg", "video.txt"))); Put(d, "0", "1", "1", "r_deferred_height_fog", "r_ssao", "r_deferred_additive_pass", "dota_ambient_cloth", "r_dota_normal_maps", "dota_portrait_animate", "r_dota_bloom_compute_shader"); Put(d, "0", "0", "1", "dota_ambient_creatures", "r_dota_allow_wind_on_trees", "r_dota_allow_parallax_mapping"); Put(d, "1", "0", "0", "dota_cheap_water"); Put(d, "0", "0", "0", "mat_vsync"); l.Add(d);
            var p = new GameDef { Name = "PUBG: Battlegrounds", Exe = Steam(@"PUBG\TslGame\Binaries\Win64\TslGame.exe"), Config = Newest(Path.Combine(loc, @"TslGame\Saved\Config")) }; Unreal(p); l.Add(p);
            var a = new GameDef { Name = "Apex Legends", Exe = Steam(@"Apex Legends\r5apex_dx12.exe") ?? Steam(@"Apex Legends\r5apex.exe"), Config = Has(Path.Combine(user, @"Saved Games\Respawn\Apex\local\videoconfig.txt")), Valve = true }; Put(a, "0", "1", "1", "csm_enabled", "shadow_enable", "ssao_enabled", "volumetric_lighting"); Put(a, "0", "1", "2", "csm_coverage", "particle_cpu_level"); Put(a, "0", "2", "4", "cl_ragdoll_maxcount"); Put(a, "0", "0", "0", "mat_vsync_mode", "dvs_enable"); l.Add(a);
            var h = new GameDef { Name = "Hogwarts Legacy", Exe = Steam(@"Hogwarts Legacy\Phoenix\Binaries\Win64\HogwartsLegacy.exe"), Config = Newest(Path.Combine(loc, @"Hogwarts Legacy\Saved\Config")) }; Unreal(h); Put(h, "False", "False", "False", "bEnableRaytracingShadows", "bEnableRaytracingReflections", "bEnableRaytracingAO"); Put(h, "DLSS_Performance", "DLSS_Balanced", "DLSS_Quality", "UpscaleMode"); l.Add(h);
            l.Add(new GameDef { Name = "League of Legends", Exe = Riot(@"League of Legends\Game\League of Legends.exe") }); return l;
        }
        static Regex Rx(GameDef g, string key) { return g.Valve ? new Regex("(\"setting\\." + Regex.Escape(key) + "\"\\s+\")([^\"]*)(\")", RegexOptions.IgnoreCase) : new Regex(@"^(" + Regex.Escape(key) + @"=)([^\r\n]*)()", RegexOptions.Multiline | RegexOptions.IgnoreCase); }
        // changes only the keys the game already has in its file
        public static string Edit(GameDef g, string text, int level, List<string> diff)
        {
            foreach (var k in g.Keys)
            {
                var r = Rx(g, k.Key); var m = r.Match(text); if (!m.Success) continue; string old = m.Groups[2].Value, v = k.Value[level]; if (string.Equals(old, v, StringComparison.OrdinalIgnoreCase)) continue;
                if (k.Key == "UpscaleMode" && !old.StartsWith("DLSS")) continue;                     // another upscaler or none: the player's choice stays
                text = r.Replace(text, x => x.Groups[1].Value + v + x.Groups[3].Value, 1); if (diff != null) diff.Add(k.Key.Replace("videocfg_", "") + ": " + old + " → " + v);
            }
            return text;
        }
        static string Load(string f, out Encoding e) { using (var r = new StreamReader(f, new UTF8Encoding(false), true)) { var t = r.ReadToEnd(); e = r.CurrentEncoding; return t; } }
        public static int Level(GameDef g) { if (g.Config == null) return -1; Encoding e; var t = Load(g.Config, out e); if (!g.Keys.Keys.Any(k => Rx(g, k).IsMatch(t))) return -2; for (int i = 0; i < 3; i++) if (Edit(g, t, i, null) == t) return i; return -1; }
        public static bool HasBackup(GameDef g) { return g.Config != null && File.Exists(g.Config + Bak); }
        static void Closed(GameDef g) { if (g.Exe != null && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(g.Exe)).Length > 0) throw new Exception("спершу закрий гру " + g.Name); }
        public static void Set(GameDef g, int level)
        {
            Closed(g); Encoding e; var t = Load(g.Config, out e); var d = new List<string>(); var n = Edit(g, t, level, d); if (d.Count == 0) return; if (!File.Exists(g.Config + Bak)) File.Copy(g.Config, g.Config + Bak); File.WriteAllText(g.Config, n, e);
            Engine.Log("game profile " + g.Name + " " + Levels[level]); Journal.Add("Профілі", g.Name + ": " + Levels[level], string.Join("; ", d.Take(8)) + (d.Count > 8 ? " та ще " + (d.Count - 8) : ""), 2, null);
        }
        public static void Undo(GameDef g) { Closed(g); File.Copy(g.Config + Bak, g.Config, true); File.Delete(g.Config + Bak); Journal.Add("Профілі", g.Name + ": повернуто початкові налаштування", null, 2, null); }
        // how Windows starts the game: high priority and the fast video card
        public static Tweak Launch(GameDef g)
        {
            var exe = Path.GetFileName(g.Exe); var t = Catalog.GamePriority(exe); t.Title = g.Name + ": запуск із високим пріоритетом"; var u = new Tweak { Id = t.Id, Title = t.Title }; u.Ops.AddRange(t.Ops);
            u.Ops.Add(new Op { Hive = "HKCU", Path = @"Software\Microsoft\DirectX\UserGpuPreferences", Name = g.Exe, Kind = RegistryValueKind.String, Value = "GpuPreference=2;" }); return u;
        }
    }

    // ---------------------------------------------------------------- custom resolutions (NVIDIA)
    public static class CustomRes
    {
        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface")] static extern IntPtr Query(uint id);
        delegate int F0(); delegate int FTiming(uint d, IntPtr i, IntPtr o); delegate int FTry(uint[] d, int n, IntPtr c); delegate int FSave(uint[] d, int n, int o, int m); delegate int FRevert(uint[] d, int n); delegate int FEnum(uint d, int i, IntPtr c);
        static T Fn<T>(uint id) where T : class { var p = Query(id); if (p == IntPtr.Zero) throw new Exception("драйвер NVIDIA не має потрібної функції"); return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T)); }
        static void Ok(int r, string s) { if (r != 0) throw new Exception(s + " (код NVIDIA " + r + ")"); }
        const int Size = 144, InSize = 32, TimingSize = 96;
        public class Item { public int W, H; public double Hz; public byte[] Raw; }
        static IntPtr Mem(int n) { var p = Marshal.AllocHGlobal(n); Marshal.Copy(new byte[n], 0, p, n); return p; }

        // reduced-blanking timing for the size, calculated by the driver
        public static byte[] Make(uint display, int w, int h, double hz)
        {
            Ok(Fn<F0>(0x0150E828)(), "запуск"); var i = Mem(InSize); var o = Mem(TimingSize);
            try
            {
                Marshal.WriteInt32(i, InSize | 0x10000); Marshal.WriteInt32(i, 4, w); Marshal.WriteInt32(i, 8, h); Marshal.Copy(BitConverter.GetBytes((float)hz), 0, IntPtr.Add(i, 12), 4); Marshal.WriteInt32(i, 28, 6); Ok(Fn<FTiming>(0x175167E9)(display, i, o), "драйвер не розрахував режим " + w + "x" + h);
                var c = new byte[Size]; Action<int, byte[]> put = (at, b) => b.CopyTo(c, at); put(0, BitConverter.GetBytes(Size | 0x10000)); put(4, BitConverter.GetBytes(w)); put(8, BitConverter.GetBytes(h)); put(12, BitConverter.GetBytes(32)); put(28, BitConverter.GetBytes(1f)); put(32, BitConverter.GetBytes(1f)); put(36, BitConverter.GetBytes(1f)); put(40, BitConverter.GetBytes(1f));
                Marshal.Copy(o, c, 44, TimingSize); if (BitConverter.ToUInt16(c, 44) != w) throw new Exception("драйвер повернув інший режим"); return c;
            }
            finally { Marshal.FreeHGlobal(i); Marshal.FreeHGlobal(o); }
        }
        static void With(byte[] c, Action<IntPtr> a) { var p = Marshal.AllocHGlobal(Size); try { Marshal.Copy(c, 0, p, Size); a(p); } finally { Marshal.FreeHGlobal(p); } }
        public static void Try(uint d, byte[] c) { With(c, p => Ok(Fn<FTry>(0x1F7DB630)(new[] { d }, 1, p), "монітор не прийняв режим")); }
        public static void Save(uint d) { Ok(Fn<FSave>(0x49882876)(new[] { d }, 1, 1, 1), "режим не зберігся"); }
        public static void Revert(uint d) { Fn<FRevert>(0xCBBD40F0)(new[] { d }, 1); }
        public static List<Item> List(uint d)
        {
            Ok(Fn<F0>(0x0150E828)(), "запуск"); var l = new List<Item>(); var f = Fn<FEnum>(0xA2072D59);
            for (int i = 0; i < 64; i++) { var p = Mem(Size); try { Marshal.WriteInt32(p, Size | 0x10000); if (f(d, i, p) != 0) break; var b = new byte[Size]; Marshal.Copy(p, b, 0, Size); l.Add(new Item { W = BitConverter.ToInt32(b, 4), H = BitConverter.ToInt32(b, 8), Hz = BitConverter.ToUInt32(b, 44 + 40) / 1000.0, Raw = b }); } finally { Marshal.FreeHGlobal(p); } }
            return l;
        }
        public static void Delete(uint d, Item i) { With(i.Raw, p => Ok(Fn<FTry>(0x552E5B9B)(new[] { d }, 1, p), "режим не видалився")); }
    }

    public partial class Shell
    {
        async Task<UIElement> RepairPage()
        {
            var p = Head("Виправлення", "Лагодить типові проблеми Windows. Запускай лише те, що справді зламалось."); var log = await Task.Run(() => Journal.Read());
            foreach (var g in Fixes.All().GroupBy(x => x.Group))
            {
                p.Children.Add(H(g.Key));
                foreach (var x in g)
                {
                    var f = x; var last = log.LastOrDefault(e => e.Page == "Виправлення" && e.What == f.Title); var two = Two(f.Title, f.Text + (last == null ? "" : ". Останній раз: " + last.At.Substring(0, 16))); two.Margin = new Thickness(0, 0, 16, 0);
                    p.Children.Add(Row(null, two, Btn("Запустити", false, async () =>
                    {
                        if ((f.Warn != null || f.Long) && MessageBox.Show(this, f.Title + "\n\n" + (f.Warn ?? f.Text + ". Не закривай програму, поки не закінчиться.") + "\n\nПродовжити?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                        Installing = true; bool ok; try { ok = await Work(f.Busy, () => { Engine.Log("repair " + f.Title); f.Act(); Journal.Add("Виправлення", f.Title, "виконано", 0, null); }, ""); } finally { Installing = false; }
                        if (ok) { if (f.Reboot) NeedReboot(); await Go("Виправлення"); Say(f.Title + ": готово." + (f.Reboot ? " Перезавантаж ПК." : "")); }
                    })));
                }
            }
            return p;
        }

        async Task<UIElement> ProfilesPage()
        {
            var l = await Task.Run(() => GameProfiles.All().Select(g => new { G = g, L = GameProfiles.Level(g), S = g.Exe == null ? -1 : Engine.State(GameProfiles.Launch(g)) }).OrderByDescending(x => x.G.Installed).ToList());
            var p = Head("Профілі ігор", "Готові налаштування графіки й запуску. Змінюється лише якість: роздільність, чутливість і керування лишаються твоїми. Початковий файл зберігається.");
            foreach (var part in l.GroupBy(x => x.G.Installed))
            {
                p.Children.Add(H(part.Key ? "Встановлені" : "Не знайдено на цьому ПК"));
                foreach (var x in part)
                {
                    var g = x.G; var right = new StackPanel { Orientation = Orientation.Horizontal }; string sub;
                    if (!g.Installed) sub = "Профіль з'явиться після встановлення гри";
                    else
                    {
                        sub = x.L == -2 || g.Config == null ? (g.Keys.Count == 0 ? "Графіку краще змінити в самій грі, тут лише запуск" : "Запусти гру один раз, щоб вона створила файл налаштувань") : x.L < 0 ? "Зараз свої налаштування" : "Зараз: " + GameProfiles.Levels[x.L];
                        if (g.Config != null && x.L != -2) for (int i = 0; i < 3; i++) { int n = i; var c = new RadioButton { Content = GameProfiles.Levels[n], GroupName = "gp" + g.Name, Style = (Style)root.FindResource("Chip"), IsChecked = x.L == n }; c.Click += async (s, e) => { bool ok = await Work("Записую…", () => GameProfiles.Set(g, n), ""); await Go("Профілі"); if (ok) Say(g.Name + ": " + GameProfiles.Levels[n] + ". Діє з наступного запуску гри."); }; right.Children.Add(c); }
                        if (GameProfiles.HasBackup(g)) { var u = Btn("Як було", false, async () => { bool ok = await Work("Повертаю…", () => GameProfiles.Undo(g), ""); await Go("Профілі"); if (ok) Say(g.Name + ": повернуто твої налаштування."); }); u.Margin = new Thickness(8, 0, 0, 0); right.Children.Add(u); }
                        var sw = new CheckBox { Content = "Швидкий запуск", IsChecked = x.S == 1 ? (bool?)null : x.S == 2, ToolTip = "Високий пріоритет і швидша відеокарта", Margin = new Thickness(16, 0, 0, 0) }; sw.Click += async (s, e) => { bool on = x.S != 2, ok = await Work("Змінюю…", () => { var t = GameProfiles.Launch(g); if (on) Engine.Apply(t); else Engine.Undo(t); }, ""); await Go("Профілі"); if (ok) Say(g.Name + (on ? ": високий пріоритет увімкнено." : ": звичайний запуск.")); }; right.Children.Add(sw);
                    }
                    var two = Two(g.Name, sub); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, right));
                }
            }
            var note = Text("Іншу гру можна додати в розділі «Ігри»: вона теж отримає високий пріоритет і потрапить у резерв ядер.", 14, "Muted"); note.Margin = new Thickness(2, 14, 0, 0); p.Children.Add(note); return p;
        }

        // asks "keep this mode?" and answers "no" by itself, because the picture may be gone
        bool Keep(string mode)
        {
            int left = 15; var w = new Window { Title = Title, Owner = this, Width = 420, Height = 190, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, Background = root.Background }; var t = Text("", 15, "Ink"); var s = new StackPanel { Margin = new Thickness(22) }; s.Children.Add(t);
            var yes = new Button { Content = "Залишити", Style = (Style)root.FindResource("Primary"), Margin = new Thickness(0, 0, 10, 0) }; var no = new Button { Content = "Скасувати", Style = (Style)root.FindResource("Pill") }; var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) }; line.Children.Add(yes); line.Children.Add(no); s.Children.Add(line); w.Content = s; bool ok = false; yes.Click += (a, b) => { ok = true; w.Close(); }; no.Click += (a, b) => w.Close();
            Action show = () => t.Text = "Картинка " + mode + " нормальна? Якщо не відповісти, режим скасується через " + left + " с."; show(); var tm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; tm.Tick += (a, b) => { if (--left <= 0) w.Close(); else show(); }; tm.Start(); w.ShowDialog(); tm.Stop(); return ok;
        }
        async Task AddRes(uint display, int w, int h, double hz)
        {
            if (MessageBox.Show(this, "Додати режим " + w + "x" + h + ", " + hz.ToString("0") + " Гц?\n\nЕкран на кілька секунд згасне. Якщо картинки не буде, нічого не натискай: за 15 секунд усе повернеться.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            bool tried = false; if (!await Work("Пробую режим…", () => { var c = CustomRes.Make(display, w, h, hz); CustomRes.Try(display, c); tried = true; }, "")) return;
            bool keep = false; try { keep = Keep(w + "x" + h); } catch (Exception e) { Engine.Log("keep: " + e.Message); }
            if (keep) await Work("Зберігаю…", () => { CustomRes.Save(display); Journal.Add("Ігри", "Додано роздільність", w + "x" + h + " " + hz.ToString("0") + " Гц", 0, null); }, "");
            if (tried) await Work("Повертаю звичайний режим…", () => CustomRes.Revert(display), "");
            await Go("Ігри"); Say(keep ? "Режим " + w + "x" + h + " додано. Тепер його можна вибрати для CS2." : "Режим не збережено.");
        }
        async Task ResPart(StackPanel p, bool cs2)
        {
            List<Scale.Screen> sc = null; List<CustomRes.Item> own = null; List<int[]> modes = null;
            await Task.Run(() => { modes = Scale.Modes(); try { if (Nv.Available()) { sc = Scale.Read(); own = CustomRes.List(sc[0].Id); } } catch (Exception e) { Engine.Log("resolutions: " + e.Message); } });
            Func<int, int, Task> use = async (w, h) =>
            {
                if (!cs2) return; if (Process.GetProcessesByName("cs2").Length > 0) { await Go("Ігри"); Say("Спершу закрий CS2, а потім зміни роздільність."); return; }
                bool ok = await Work("Записую…", () => Scale.SaveMode(w, h), ""); await Go("Ігри"); if (ok) Say("CS2 запуститься в " + w + "x" + h + " на весь екран.");
            };
            var wb = new TextBox { Width = 70 }; var hb = new TextBox { Width = 70, Margin = new Thickness(6, 0, 10, 0) }; System.Windows.Automation.AutomationProperties.SetName(wb, "Ширина"); System.Windows.Automation.AutomationProperties.SetName(hb, "Висота"); var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(wb); var mul = Text("×", 15, "Muted"); mul.VerticalAlignment = VerticalAlignment.Center; mul.Margin = new Thickness(6, 0, 0, 0); line.Children.Add(mul); line.Children.Add(hb);
            line.Children.Add(Btn("Додати", true, async () =>
            {
                int w, h; if (!int.TryParse(wb.Text.Trim(), out w) || !int.TryParse(hb.Text.Trim(), out h) || w < 640 || h < 480 || w > 7680 || h > 4320 || w % 8 != 0) { Say("Введи розмір, наприклад 1568 і 1080. Ширина має ділитися на 8."); return; }
                if (modes.Any(m => m[0] == w && m[1] == h)) { await use(w, h); return; } if (sc == null || sc.Count == 0) { Say("Монітор не має цього режиму, а додати його можна лише з відеокартою NVIDIA."); return; }
                await AddRes(sc[0].Id, w, h, sc[0].Hz);
            }));
            var t = Two("Інша роздільність", "Якщо монітор уже має цей режим, він одразу ввімкнеться в CS2. Якщо ні, програма створить його в драйвері NVIDIA."); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, line));
            if (cs2) { var chips = new WrapPanel { MaxWidth = 560 }; foreach (var x in modes.Where(m => m[0] >= 1024 && !(m[0] == 1280 && m[1] == 960) && !(m[0] == 1440 && m[1] == 1080) && !(m[0] == 1920 && m[1] == 1080))) { var m = x; var b = new RadioButton { Content = m[0] + "x" + m[1], Style = (Style)root.FindResource("Chip"), GroupName = "moreres", Margin = new Thickness(0, 0, 0, 5) }; b.Click += async (s, e) => await use(m[0], m[1]); chips.Children.Add(b); } var ct = Two("Усі режими монітора", "Натисни, щоб увімкнути в CS2"); ct.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, ct, chips)); }
            foreach (var x in own ?? new List<CustomRes.Item>()) { var i = x; var two = Two("Додано: " + i.W + "x" + i.H, i.Hz.ToString("0") + " Гц, створено в драйвері NVIDIA"); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, Btn("Видалити", false, async () => { if (MessageBox.Show(this, "Видалити режим " + i.W + "x" + i.H + "?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; bool ok = await Work("Видаляю…", () => { CustomRes.Delete(sc[0].Id, i); Journal.Add("Ігри", "Видалено роздільність", i.W + "x" + i.H, 0, null); }, ""); await Go("Ігри"); if (ok) Say("Режим видалено."); }))); }
        }
    }

    public static class ManageTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            // power plans: create, edit, export, import, delete; the active plan never changes
            string act = Power.Active(), dir = Path.Combine(Path.GetTempPath(), "SharixPlanTest"), old = Apps.BackupDir, id = null, id2 = null; Apps.BackupDir = dir; Directory.CreateDirectory(dir);
            try
            {
                id = Plans.Create("Sharix тест", act); ck("plan created with its name", Plans.List().Any(x => x.Id == id && x.Name == "Sharix тест")); foreach (var s in Plans.All) { var was = Plans.Get(id, s); if (was == null) { o.AppendLine("     no setting " + s.Title); continue; } int v = s.Values.First(k => k != was); Plans.Set(id, s, v); ck("plan setting: " + s.Title, Plans.Get(id, s) == v); }
                var f = Path.Combine(dir, "x.pow"); Plans.Export(id, f); id2 = Plans.Import(f); ck("plan imported", Plans.Name(id2) == "Sharix тест" && Plans.Get(id2, Plans.All[1]) == Plans.Get(id, Plans.All[1])); Plans.Rename(id2, "Інша назва"); ck("plan renamed", Plans.Name(id2) == "Інша назва");
                var kept = Plans.Delete(Plans.List().First(x => x.Id == id)); ck("plan deleted, copy kept", File.Exists(kept) && Plans.List().All(x => x.Id != id)); bool threw = false; try { Plans.Delete(Plans.List().First(x => x.Active)); } catch (Exception) { threw = true; } ck("active plan cannot be deleted", threw && Power.Active() == act);
            }
            finally { foreach (var x in new[] { id, id2 }) if (x != null && Plans.List().Any(y => y.Id == x)) Engine.Run("powercfg.exe", "/delete " + x, false); Apps.BackupDir = old; Directory.Delete(dir, true); }
            // processes
            Procs.Scan(); System.Threading.Thread.Sleep(700); var pr = Procs.Scan(); ck("processes listed with load", pr.Count > 30 && pr.Any(x => x.Cpu > 0) && pr.Sum(x => x.Cpu) < 130); ck("system processes protected", new[] { "csrss", "lsass", "dwm", "svchost" }.All(n => pr.Any(x => x.Name.ToLower() == n && x.System1)));
            bool no = false; try { Procs.Kill(pr.First(x => x.Name.ToLower() == "csrss")); } catch (Exception) { no = true; } ck("critical process refused", no);
            using (var ping = Process.Start(new ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })) { var row = new ProcRow { Name = "PING" }; row.Ids.Add(ping.Id); Procs.Priority(row, ProcessPriorityClass.BelowNormal); ping.Refresh(); ck("priority lowered", ping.PriorityClass == ProcessPriorityClass.BelowNormal); ck("process ended", Procs.Kill(row) == 0 && ping.HasExited); }
            // journal in a private file
            string jf = Journal.File1; bool off = Journal.Off; Journal.File1 = Path.Combine(Path.GetTempPath(), "sharix-journal-test.jsonl"); Journal.Off = false;
            try { File.WriteAllText(Journal.File1, ""); var tw = new Tweak { Id = "game:sharixtest", Title = "тест", Group = "x" }; tw.Ops.Add(new Op { Hive = "HKCU", Path = @"Software\SharixJournalTest", Name = "v", Kind = RegistryValueKind.DWord, Value = 5 }); Engine.Apply(tw); var bk = Journal.Read(); Engine.Undo(tw); Journal.Bench(400, 200); var j = Journal.Read(); ck("journal: old and new value", bk.Count == 1 && bk[0].Detail == "увімкнено. v: не задано → 5" && bk[0].Fps == 2); ck("journal: undo and benchmark", j.Count == 3 && j[1].Detail == "вимкнено. v: 5 → не задано" && j[2].Low == 200); }
            finally { File.Delete(Journal.File1); Journal.File1 = jf; Journal.Off = off; Registry.CurrentUser.DeleteSubKeyTree(@"Software\SharixJournalTest", false); }
            // game profiles on made-up files
            var g = new GameDef { Keys = { { "sg.ShadowQuality", new[] { "0", "1", "3" } }, { "missing", new[] { "1", "1", "1" } } } }; ck("profile edits only known existing keys", GameProfiles.Edit(g, "a=1\r\nsg.ShadowQuality=3\r\nb=2", 0, null) == "a=1\r\nsg.ShadowQuality=0\r\nb=2"); g.Valve = true; ck("profile, Valve format", GameProfiles.Edit(g, "\"setting.sg.ShadowQuality\"\t\"3\"\n", 1, null) == "\"setting.sg.ShadowQuality\"\t\"1\"\n");
            foreach (var x in GameProfiles.All()) o.AppendLine("     game " + x.Name + " | " + (x.Exe ?? "-") + " | config " + (x.Config != null) + " level " + GameProfiles.Level(x)); ck("CS2 profile available", GameProfiles.All()[0].Exe == null || GameProfiles.Level(GameProfiles.All()[0]) > -2);
            // resolutions: calculation and list only, the screen is not touched
            var ms = Scale.Modes(); ck("monitor modes", ms.Count > 3 && ms.Any(m => m[0] == 1920 && m[1] == 1080)); o.AppendLine("     modes " + string.Join(" ", ms.Select(m => m[0] + "x" + m[1])));
            if (Nv.Available()) { var sc = Scale.Read()[0]; var c = CustomRes.Make(sc.Id, 1568, 1080, sc.Hz); ck("custom timing calculated", BitConverter.ToUInt16(c, 44) == 1568 && BitConverter.ToUInt16(c, 44 + 12) == 1080 && Math.Abs(BitConverter.ToUInt32(c, 84) / 1000.0 - sc.Hz) < 2); o.AppendLine("     timing total " + BitConverter.ToUInt16(c, 52) + "x" + BitConverter.ToUInt16(c, 64) + " clock " + BitConverter.ToUInt32(c, 72) + " rr " + BitConverter.ToUInt32(c, 84) + "; custom modes " + CustomRes.List(sc.Id).Count); }
            ck("repair list", Fixes.All().Count == 18 && Fixes.All().All(x => x.Act != null));
        }
    }
}
