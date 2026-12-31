// Mouse and keyboard: what is connected, which USB controller it hangs on, and the maker's settings page. Reads only, changes nothing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public enum UsbPort { Unknown, Cpu, Chipset, Bluetooth }
    public class UsbNode { public string Id = "", Name = "", Compat = ""; }
    // one Windows mouse or keyboard entry: its class and the devices from it up to the PCI root
    public class HidChain { public bool Mouse; public List<UsbNode> Up = new List<UsbNode>(); }
    public class Maker { public string Vid, Pids, Name, Title, Url, Role; public bool Web; }
    public class Peri { public string Key, Name, Kind, Vid = "", Pid = ""; public UsbPort Port; public bool Hub; public Maker Site; }

    public static class PeriScan
    {
        // Vid + Pids = exact models, Vid + Name = the vendor id is shared by several makers, Vid alone = the id belongs to this maker only.
        // Every address was opened and checked by hand. Web = settings right in the browser, otherwise the page of the maker's program.
        public static readonly Maker[] Makers =
        {
            new Maker { Vid = "379A", Pids = "0CF0", Title = "HATOR Web SyncHUB", Url = "https://hator.io/", Web = true, Role = "приймач" },
            new Maker { Vid = "379A", Pids = "0CEF", Title = "HATOR Web SyncHUB", Url = "https://hator.io/", Web = true, Role = "кабель" },
            new Maker { Vid = "379A", Name = "hator|quasar|pulsar", Title = "HATOR Web SyncHUB", Url = "https://hator.io/", Web = true },
            new Maker { Vid = "2E3C", Pids = "C365", Title = "AULA HUB", Url = "https://hub.aulacn.com/", Web = true },
            new Maker { Name = @"\baula\b|\bwin ?6[08]\b|\bhero ?(68|75|84|99)\b", Title = "AULA Web Drive: вибери там свою модель", Url = "https://www.aulastar.com/web-drive/", Web = true },
            new Maker { Vid = "3434", Title = "Keychron Launcher", Url = "https://launcher.keychron.com/", Web = true },
            new Maker { Vid = "31E3", Title = "Wootility", Url = "https://wootility.io/", Web = true },
            new Maker { Name = @"\blamzu\b", Title = "LAMZU Aurora", Url = "https://www.lamzu.net/", Web = true },
            new Maker { Name = @"\b(atk|vxe)\b", Title = "ATK HUB", Url = "https://hub.atk.pro/", Web = true },
            new Maker { Vid = "046D", Title = "Logitech G HUB", Url = "https://www.logitechg.com/en-us/software/ghub" },
            new Maker { Vid = "1532", Title = "Razer Synapse", Url = "https://www.razer.com/synapse-4" },
            new Maker { Vid = "1B1C", Title = "CORSAIR iCUE", Url = "https://www.corsair.com/us/en/s/downloads" },
            new Maker { Vid = "0B05", Title = "ASUS Armoury Crate", Url = "https://www.asus.com/supportonly/armoury%20crate/helpdesk_download/" },
        };
        public static Maker Find(string vid, string pid, string name)
        {
            return Makers.FirstOrDefault(m => (m.Vid == null || m.Vid == vid) && (m.Pids == null || m.Pids == pid) && (m.Name == null || Regex.IsMatch(name ?? "", m.Name, RegexOptions.IgnoreCase)));
        }
        public static string SearchUrl(string name) { return "https://www.google.com/search?q=" + Uri.EscapeDataString(name + " software settings"); }

        // ---- USB controllers, by the public PCI ID list
        const string AmdCpu = " 1118 111C 111E 1128 1135 1138 1139 113A 13ED 13EE 145C 145F 148C 149C 151A 151B 151E 151F 1587 1588 1589 158B 15B6 15B7 15B8 15BB 15C2 15C3 15D6 15D7 15E0 15E1 15E5 161A 161B 161C 161D 161E 161F 1639 ";
        const string AmdChip = " 43B9 43BA 43BB 43BC 43D5 43EC 43EE 43F7 43F9 43FA 43FC 43FD ";
        // bridges inside an AMD chipset: whatever hangs behind them goes through the chipset, even the X570 controller that has the processor's id
        const string AmdBridge = " 43B0 43B1 43B4 43C6 43C7 43E9 43EA 43F4 43F5 57A3 57A4 57AD ";
        const string IntelCpu = " 8A13 9A13 9A17 461E 464E A71E ";
        const string IntelChip = " 1E31 8C31 8CB1 8D31 9C31 9CB1 9D2F 9DED A12F A1AF A22F A2AF A36D A3AF 02ED 06ED 34ED 43ED A0ED 51ED 54ED 7AE0 7A60 7F6E ";
        static bool In(string list, string dev) { return dev != "" && list.Contains(" " + dev + " "); }
        static string Part(string id, string key) { var m = Regex.Match(id, key + "_([0-9A-F]{4})", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value.ToUpperInvariant() : ""; }
        static bool IsPci(string id) { return id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase); }
        // chain = ids from the device up; anything not known for sure stays Unknown
        public static UsbPort Port(IEnumerable<string> chain)
        {
            var ids = chain.ToList(); if (ids.Any(x => Regex.IsMatch(x, @"^BTH", RegexOptions.IgnoreCase))) return UsbPort.Bluetooth;
            var pci = ids.Where(IsPci).ToList(); if (pci.Count == 0) return UsbPort.Unknown; string ven = Part(pci[0], "VEN"), dev = Part(pci[0], "DEV"); var up = pci.Skip(1).ToList();
            if (up.Any(x => Part(x, "VEN") == "1022" && In(AmdBridge, Part(x, "DEV")))) return UsbPort.Chipset;
            if (ven == "1022") return In(AmdChip, dev) ? UsbPort.Chipset : In(AmdCpu, dev) && up.Count <= 1 ? UsbPort.Cpu : UsbPort.Unknown;
            if (ven == "8086") return In(IntelChip, dev) ? UsbPort.Chipset : In(IntelCpu, dev) && up.Count == 0 ? UsbPort.Cpu : UsbPort.Unknown;
            return UsbPort.Unknown;
        }
        // an AMD processor has ordinary USB sockets of its own; Intel ones have at most Type-C, so there is nowhere to move the mouse
        public static bool HasCpuPorts(IEnumerable<IEnumerable<string>> controllers) { return controllers.Any(c => { var l = c.ToList(); return Port(l) == UsbPort.Cpu && Part(l.First(IsPci), "VEN") == "1022"; }); }
        static bool IsUsbDevice(string id) { return Regex.IsMatch(id, @"^USB\\VID_", RegexOptions.IgnoreCase) && id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0; }
        static bool IsBtDevice(string id) { return Regex.IsMatch(id, @"^(BTHLE\\DEV_|BTHENUM\\|BTHLEDEVICE\\)", RegexOptions.IgnoreCase); }

        // ---- several Windows entries of one physical device become one line
        public static List<Peri> Group(IEnumerable<HidChain> all)
        {
            var res = new List<Peri>();
            var keyed = all.Select(c => new { C = c, Dev = c.Up.FirstOrDefault(n => IsUsbDevice(n.Id)), Bt = c.Up.LastOrDefault(n => IsBtDevice(n.Id)) }).Where(x => x.Dev != null || x.Bt != null);
            foreach (var g in keyed.GroupBy(x => (x.Bt ?? x.Dev).Id.ToUpperInvariant()))
            {
                var one = g.First(); var d = one.Bt ?? one.Dev; var ids = one.C.Up.Select(n => n.Id).ToList(); var p = new Peri { Key = g.Key, Port = Port(ids) };
                if (one.Bt == null) { p.Vid = Part(d.Id, "VID"); p.Pid = Part(d.Id, "PID"); p.Hub = ids.Count(IsUsbDevice) > 1; }
                else { var m = Regex.Match(one.C.Up[0].Id, @"VID&[0-9A-F]{2}([0-9A-F]{4})_PID&([0-9A-F]{4})", RegexOptions.IgnoreCase); if (m.Success) { p.Vid = m.Groups[1].Value.ToUpperInvariant(); p.Pid = m.Groups[2].Value.ToUpperInvariant(); } }
                p.Name = (d.Name ?? "").Trim(); if (p.Name == "") p.Name = g.SelectMany(x => x.C.Up).Where(n => n.Id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) > 0).Select(n => (n.Name ?? "").Trim()).FirstOrDefault(n => n != "") ?? "";
                p.Site = Find(p.Vid, p.Pid, p.Name); var compat = string.Join(";", g.SelectMany(x => x.C.Up).Select(n => n.Compat)); p.Kind = Kind(p.Name, compat, g.Any(x => x.C.Mouse), g.Any(x => !x.C.Mouse), one.Bt != null);
                if (p.Name == "") p.Name = p.Kind + " без назви"; res.Add(p);
            }
            return res.OrderBy(x => x.Kind == Mouse ? 0 : x.Kind == Keys ? 1 : 2).ThenBy(x => x.Name).ThenBy(x => x.Pid).ToList();
        }
        public const string Mouse = "Миша", Keys = "Клавіатура", Other = "Пристрій із кнопками", Receiver = "Приймач";
        // gaming mice carry a boot keyboard for macros, keyboards almost never carry a boot mouse
        static string Kind(string name, string compat, bool mouse, bool keys, bool bt)
        {
            if (Regex.IsMatch(name, "keyboard|клавіатура", RegexOptions.IgnoreCase)) return Keys; if (Regex.IsMatch(name, @"\bmouse\b|миша", RegexOptions.IgnoreCase)) return Mouse;
            if (Regex.IsMatch(name, "receiver|dongle", RegexOptions.IgnoreCase)) return Receiver; if (Regex.IsMatch(name, "headset|headphone|audio|microphone|webcam|camera", RegexOptions.IgnoreCase)) return Other;
            if (compat.IndexOf("SubClass_01&Prot_02", StringComparison.OrdinalIgnoreCase) >= 0) return Mouse; if (compat.IndexOf("SubClass_01&Prot_01", StringComparison.OrdinalIgnoreCase) >= 0) return Keys;
            if (mouse && !keys) return Mouse; return bt && keys && !mouse ? Keys : Other;
        }

        public static string PortName(Peri p) { return p.Port == UsbPort.Cpu ? "прямо в процесор" : p.Port == UsbPort.Chipset ? "через чіпсет" : p.Port == UsbPort.Bluetooth ? "Bluetooth" : "не визначено"; }
        // null = nothing to advise
        public static string Advice(Peri p, bool cpuPorts)
        {
            if (p.Port == UsbPort.Bluetooth) return null; bool chip = p.Port == UsbPort.Chipset && cpuPorts;
            if (p.Hub) return "Між пристроєм і ПК є USB-хаб. Спробуй " + (chip ? "інший порт" : "порт") + " на самій платі, ззаду."; return chip ? "Спробуй інший порт, краще ззаду." : null;
        }

        // ---- reading this PC
        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid G; public uint Id; public PropKey(string g, uint id) { G = new Guid(g); Id = id; } }
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int len, string filter, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, char[] b, int len, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out int node, string id, int f);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out int parent, int node, int f);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(int node, StringBuilder s, int len, int f);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_PropertyW(int node, ref PropKey key, out int type, byte[] b, ref int size, int f);
        const string MouseClass = "{4d36e96f-e325-11ce-bfc1-08002be10318}", KeysClass = "{4d36e96b-e325-11ce-bfc1-08002be10318}", UsbClass = "{36fc9e60-c465-11cf-8056-444553540000}";
        static string[] Present(string cls)
        {
            const int flags = 0x200 | 0x100; int n; if (CM_Get_Device_ID_List_SizeW(out n, cls, flags) != 0 || n < 2) return new string[0];
            var b = new char[n + 512]; return CM_Get_Device_ID_ListW(cls, b, b.Length, flags) != 0 ? new string[0] : new string(b).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        }
        static string Prop(int node, PropKey k)
        {
            int type, size = 4096; var b = new byte[size]; if (CM_Get_DevNode_PropertyW(node, ref k, out type, b, ref size, 0) != 0) return "";
            return Encoding.Unicode.GetString(b, 0, size).TrimEnd('\0').Replace('\0', ';');
        }
        static List<UsbNode> Chain(string id)
        {
            var l = new List<UsbNode>(); int n; if (CM_Locate_DevNodeW(out n, id, 0) != 0) return l;
            for (int i = 0; i < 24; i++)
            {
                var s = new StringBuilder(260); if (CM_Get_Device_IDW(n, s, 260, 0) != 0) break; var x = new UsbNode { Id = s.ToString() };
                x.Name = Prop(n, new PropKey("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4)); if (x.Name == "" && IsBtDevice(x.Id)) x.Name = Prop(n, new PropKey("a45c254e-df1c-4efd-8020-67d146a850e0", 14));
                x.Compat = Prop(n, new PropKey("a45c254e-df1c-4efd-8020-67d146a850e0", 4)); l.Add(x); int up; if (CM_Get_Parent(out up, n, 0) != 0) break; n = up;
            }
            return l;
        }
        // cheap: only the list of what is plugged in; changes when something is replugged
        public static string Stamp() { return string.Join("|", Present(MouseClass).Concat(Present(KeysClass)).OrderBy(x => x)); }
        public static List<Peri> Now() { return Group(Present(MouseClass).Select(x => new HidChain { Mouse = true, Up = Chain(x) }).Concat(Present(KeysClass).Select(x => new HidChain { Up = Chain(x) }))); }
        public static bool CpuPorts() { return HasCpuPorts(Present(UsbClass).Where(IsPci).Select(x => Chain(x).Select(n => n.Id))); }

        // ---- browsers that can talk to a mouse or keyboard (WebHID)
        public static bool Chromium(string progId) { return Regex.IsMatch(progId ?? "", "^(Chrome|MSEdge|Opera)", RegexOptions.IgnoreCase); }
        // "" = the default browser fits, null = none installed
        public static string Browser()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice")) if (k != null && Chromium(Convert.ToString(k.GetValue("ProgId")))) return "";
            var found = new List<string>();
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine }) using (var k = root.OpenSubKey(@"Software\Clients\StartMenuInternet")) if (k != null) foreach (var n in k.GetSubKeyNames())
                using (var c = k.OpenSubKey(n + @"\shell\open\command")) { var f = c == null ? "" : Convert.ToString(c.GetValue(null)).Trim().Trim('"'); if (File.Exists(f) && Regex.IsMatch(n, "^(Google Chrome|Microsoft Edge|Opera)", RegexOptions.IgnoreCase)) found.Add(f); }
            return found.OrderBy(f => f.EndsWith("chrome.exe", StringComparison.OrdinalIgnoreCase) ? 0 : f.EndsWith("msedge.exe", StringComparison.OrdinalIgnoreCase) ? 1 : 2).FirstOrDefault();
        }
        // through Explorer, so the browser does not inherit administrator rights; a chosen browser needs a shortcut because Explorer passes no arguments
        public static void Open(string url, string browser)
        {
            if (!Safe(url)) throw new ArgumentException("address"); if (string.IsNullOrEmpty(browser)) { Process.Start("explorer.exe", "\"" + url + "\""); return; }
            var f = Path.Combine(Path.GetTempPath(), "sharix-open.lnk"); var t = Type.GetTypeFromProgID("WScript.Shell"); var sh = Activator.CreateInstance(t); var l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { f });
            l.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, l, new object[] { browser }); l.GetType().InvokeMember("Arguments", BindingFlags.SetProperty, null, l, new object[] { "\"" + url + "\"" }); l.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
            Process.Start("explorer.exe", "\"" + f + "\"");
        }
        public static bool Safe(string url) { Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https" && url.IndexOfAny(new[] { '"', ' ' }) < 0; }
    }

    public partial class Shell
    {
        const string PeriPage = "Миша і клавіатура";
        async Task<UIElement> PeriView()
        {
            string stamp = null; List<Peri> l = null; bool cpu = false; await Task.Run(() => { stamp = PeriScan.Stamp(); l = PeriScan.Now(); cpu = PeriScan.CpuPorts(); });
            var p = Head(PeriPage, "Що підключено, у який USB, і де це налаштувати. Герци, DPI та підсвітку змінюють на сторінці виробника. Коли переставиш у інший порт, статус тут оновиться сам."); p.Children.Add(H("Підключено"));
            if (l.Count == 0) p.Children.Add(Text("USB-мишу чи клавіатуру не знайдено.", 15, "Muted"));
            foreach (var x in l)
            {
                var d = x; var tip = PeriScan.Advice(d, cpu); var lines = new List<string> { d.Kind + (d.Site != null && d.Site.Role != null ? ", " + d.Site.Role : "") + (d.Vid == "" ? "" : ", код " + d.Vid + ":" + d.Pid) };
                lines.Add(d.Site == null ? "Сторінки виробника в програмі немає, можна пошукати" : d.Site.Title + (d.Site.Web ? ", працює у браузері" : ", програма виробника")); if (tip != null) lines.Add(tip);
                var two = Two(d.Name, string.Join("\n", lines)); two.Margin = new Thickness(0, 0, 16, 0); var r = new StackPanel { Orientation = Orientation.Horizontal };
                var st = Text(PeriScan.PortName(d) + (d.Hub ? ", через хаб" : ""), 15, tip != null ? "Warn" : d.Port == UsbPort.Cpu ? "Good" : "Muted"); st.VerticalAlignment = VerticalAlignment.Center; st.Margin = new Thickness(0, 0, 18, 0); r.Children.Add(st);
                var b = Btn(d.Site == null ? "Пошук в інтернеті" : "Відкрити налаштування", false, () => { PeriOpen(d); return Task.FromResult(0); }); b.MinWidth = 210; r.Children.Add(b); p.Children.Add(Row(null, two, r));
            }
            p.Children.Add(H("Який порт кращий"));
            var why = Text((cpu ? "Порт прямо в процесор має коротший шлях, ніж через чіпсет. Виграш зазвичай дуже малий, у грі його можна й не відчути. Найчастіше це деякі із задніх портів, а які саме, пише інструкція до материнської плати."
                : "Звичайних портів прямо в процесор на цьому ПК не знайдено. На Intel це нормально: майже всі порти йдуть через чіпсет, переставляти нічого не треба.") + " «Не визначено» означає, що програма не знає цей контролер і не вгадує.", 14, "Muted");
            why.Margin = new Thickness(2, 0, 0, 0); why.MaxWidth = 760; why.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(why);
            // every 2 seconds: something was plugged in or out, read again
            int n = 0; bool busy = false; Action look = null; look = async () =>
            {
                if (busy || ++n % 2 != 0) return; busy = true; string now = stamp; try { now = await Task.Run(() => PeriScan.Stamp()); } catch (Exception e) { Engine.Log("peri: " + e.Message); }
                if (now != stamp && onTick == look) { await Task.Delay(700); if (onTick == look) { await Go(PeriPage); Say("Підключення змінилось, статус оновлено."); } } busy = false;
            };
            p.Tag = look; return p;
        }
        void PeriOpen(Peri d)
        {
            try
            {
                if (d.Site == null) { PeriScan.Open(PeriScan.SearchUrl(d.Name), ""); Say("Відкрив пошук «" + d.Name + "». Бери програму лише з сайту виробника."); return; }
                if (!d.Site.Web) { PeriScan.Open(d.Site.Url, ""); Say("Відкрив сторінку: " + d.Site.Title + "."); return; }
                var b = PeriScan.Browser(); if (b == null) { Msg.Show(this, "Ця сторінка працює лише в Chrome, Edge або Opera, а жодного з них на ПК не знайдено. Встанови один із них і спробуй ще раз.", Title, MessageBoxButton.OK, MessageBoxImage.Information); return; }
                PeriScan.Open(d.Site.Url, b); Say("Відкрив " + d.Site.Title + ". Натисни там кнопку підключення і вибери «" + d.Name + "».");
            }
            catch (Exception e) { Engine.Log("peri open: " + e); Say("Не вдалося відкрити сторінку: " + e.Message); }
        }
    }

    public static class PeriTest
    {
        static HidChain C(bool mouse, string compat, string name, params string[] ids)
        {
            var c = new HidChain { Mouse = mouse }; foreach (var i in ids) c.Up.Add(new UsbNode { Id = i, Name = i.StartsWith(@"USB\VID") ? name : "", Compat = i.Contains("&MI_") ? compat : "" }); return c;
        }
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            const string bootKeys = @"USB\Class_03&SubClass_01&Prot_01", bootMouse = @"USB\Class_03&SubClass_01&Prot_02", plain = @"USB\Class_03&SubClass_00&Prot_00";
            // recorded on a Ryzen 7 5800X with a B450 board
            string[] cpu = { @"USB\ROOT_HUB30\5&1", @"PCI\VEN_1022&DEV_149C&SUBSYS_7C021462&REV_00\4&3", @"PCI\VEN_1022&DEV_1484&SUBSYS_14627C02&REV_00\3&1", @"ACPI\PNP0A08\0" }, chip = { @"USB\ROOT_HUB30\5&4", @"PCI\VEN_1022&DEV_43D5&SUBSYS_11421B21&REV_01\4&2", @"PCI\VEN_1022&DEV_1483&SUBSYS_12341022&REV_00\3&1", @"ACPI\PNP0A08\0" };
            Func<string[], string[], string[]> join = (a, b) => a.Concat(b).ToArray();
            string q = @"USB\VID_379A&PID_0CF0", k = @"USB\VID_2E3C&PID_C365";
            var all = new List<HidChain> {
                C(true, bootMouse, "Quasar 3WL", join(new[] { @"HID\VID_379A&PID_0CF0&MI_02\8&2", q + @"&MI_02\7&2", q + @"\6&9" }, cpu)), C(false, bootKeys, "Quasar 3WL", join(new[] { @"HID\VID_379A&PID_0CF0&MI_00\8&1", q + @"&MI_00\7&2", q + @"\6&9" }, cpu)),
                C(true, plain, "WIN 60 HE", join(new[] { @"HID\VID_2E3C&PID_C365&MI_01&COL01\8&1", k + @"&MI_01\7&d", k + @"\6&3" }, chip)), C(false, bootKeys, "WIN 60 HE", join(new[] { @"HID\VID_2E3C&PID_C365&MI_00\8&3", k + @"&MI_00\7&d", k + @"\6&3" }, chip)), C(false, plain, "WIN 60 HE", join(new[] { @"HID\VID_2E3C&PID_C365&MI_01&COL04\8&1", k + @"&MI_01\7&d", k + @"\6&3" }, chip)) };
            var g = PeriScan.Group(all); ck("five entries are two devices", g.Count == 2); if (g.Count == 2)
            {
                ck("mouse with a keyboard part is a mouse", g[0].Name == "Quasar 3WL" && g[0].Kind == PeriScan.Mouse); ck("keyboard with a mouse part is a keyboard", g[1].Name == "WIN 60 HE" && g[1].Kind == PeriScan.Keys);
                ck("ports: processor and chipset", g[0].Port == UsbPort.Cpu && g[1].Port == UsbPort.Chipset && !g[0].Hub && !g[1].Hub); ck("sites", g[0].Site != null && g[0].Site.Url == "https://hator.io/" && g[0].Site.Role == "приймач" && g[1].Site != null && g[1].Site.Url == "https://hub.aulacn.com/");
                ck("advice only for the chipset one", PeriScan.Advice(g[0], true) == null && PeriScan.Advice(g[1], true) != null && PeriScan.Advice(g[1], false) == null);
            }
            all.Add(C(true, bootMouse, "Quasar 3WL", join(new[] { @"HID\VID_379A&PID_0CEF&MI_01\8&5", @"USB\VID_379A&PID_0CEF&MI_01\7&5", @"USB\VID_379A&PID_0CEF\6&5" }, chip))); g = PeriScan.Group(all); ck("receiver and cable are two lines", g.Count == 3 && g.Count(x => x.Site != null && x.Site.Role == "кабель") == 1);
            var hub = PeriScan.Group(new[] { C(true, bootMouse, "X", join(new[] { @"HID\VID_1111&PID_2222\8&5", @"USB\VID_1111&PID_2222\6&5", @"USB\VID_05E3&PID_0610\5&5" }, cpu)) }); ck("hub noticed", hub.Count == 1 && hub[0].Hub && PeriScan.Advice(hub[0], false) != null && hub[0].Site == null);
            var bt = PeriScan.Group(new[] { C(true, "", "", @"HID\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&02046D_PID&B023_REV&0011_AA\9&1", @"BTHLEDEVICE\{00001812}_AA\8&1", @"BTHLE\DEV_AA\7&1", @"BTH\MS_BTHLE\6&1", @"USB\VID_8087&PID_0029\5&1", @"USB\ROOT_HUB30\5&1", @"PCI\VEN_1022&DEV_149C\4&3") }); ck("bluetooth mouse", bt.Count == 1 && bt[0].Port == UsbPort.Bluetooth && bt[0].Vid == "046D" && bt[0].Kind == PeriScan.Mouse && !bt[0].Hub);
            ck("virtual and PS/2 entries skipped", PeriScan.Group(new[] { C(false, "", "", @"ACPI\PNP0303\4&1", @"ACPI\PNP0A08\0"), C(true, "", "", @"HID\VID_1532&PID_0001\1", @"RZVIRTUAL\VID_1532\1", @"ROOT\RZ\0") }).Count == 0);
            Func<string, string[], UsbPort> at = (dev, up) => PeriScan.Port(new[] { @"USB\ROOT_HUB30\1", @"PCI\" + dev + @"&SUBSYS_00000000\1" }.Concat(up.Select(u => @"PCI\" + u + @"&SUBSYS_00000000\1")).Concat(new[] { @"ACPI\PNP0A08\0" })); var no = new string[0];
            ck("X570: the same controller behind the chipset", at("VEN_1022&DEV_149C", new[] { "VEN_1022&DEV_57A4", "VEN_1022&DEV_57AD", "VEN_1022&DEV_1483" }) == UsbPort.Chipset); ck("extra chip behind an AMD chipset", at("VEN_1B21&DEV_2142", new[] { "VEN_1022&DEV_43C7", "VEN_1022&DEV_43C6", "VEN_1022&DEV_1483" }) == UsbPort.Chipset);
            ck("AM5 processor and chipset", at("VEN_1022&DEV_15B6", new[] { "VEN_1022&DEV_14DD" }) == UsbPort.Cpu && at("VEN_1022&DEV_43F7", new[] { "VEN_1022&DEV_43F5", "VEN_1022&DEV_43F4", "VEN_1022&DEV_14DB" }) == UsbPort.Chipset); ck("processor id in an odd place is unknown", at("VEN_1022&DEV_149C", new[] { "VEN_1234&DEV_0001", "VEN_1022&DEV_1483" }) == UsbPort.Unknown);
            ck("Intel chipset and processor", at("VEN_8086&DEV_7AE0", no) == UsbPort.Chipset && at("VEN_8086&DEV_9A13", no) == UsbPort.Cpu); ck("unknown stays unknown", at("VEN_1B21&DEV_2142", new[] { "VEN_1022&DEV_1483" }) == UsbPort.Unknown && at("VEN_8086&DEV_FFFF", no) == UsbPort.Unknown && at("VEN_8086&DEV_15B6", no) == UsbPort.Unknown && PeriScan.Port(new[] { @"ROOT\X\0" }) == UsbPort.Unknown);
            ck("sockets of the processor: AMD yes, Intel Type-C no", PeriScan.HasCpuPorts(new[] { cpu, chip }) && !PeriScan.HasCpuPorts(new[] { chip }) && !PeriScan.HasCpuPorts(new[] { new[] { @"PCI\VEN_8086&DEV_9A13\1", @"ACPI\PNP0A08\0" } }));
            ck("a shared vendor id is not enough", PeriScan.Find("379A", "6303", "PHOENIX 2") == null && PeriScan.Find("2E3C", "0001", "Something") == null && PeriScan.Find("046D", "C08B", "G502") != null && PeriScan.Find("373B", "1", "ATK A9") != null);
            ck("only https addresses", PeriScan.Makers.All(m => PeriScan.Safe(m.Url) && (m.Vid != null || m.Name != null)) && PeriScan.Safe(PeriScan.SearchUrl("Миша \"X\" & Y")) && !PeriScan.Safe("http://hator.io/") && !PeriScan.Safe("https://a.b/\" x") && !PeriScan.Safe("calc.exe"));
            ck("browsers", PeriScan.Chromium("ChromeHTML") && PeriScan.Chromium("MSEdgeHTM") && PeriScan.Chromium("OperaStable") && !PeriScan.Chromium("FirefoxURL-1") && !PeriScan.Chromium(null)); var br = PeriScan.Browser(); ck("browser path exists", string.IsNullOrEmpty(br) || File.Exists(br));
            var now = PeriScan.Now(); ck("this PC is read", PeriScan.Stamp() == PeriScan.Stamp() && now.All(x => x.Name != "")); o.AppendLine("     browser " + (br == null ? "none" : br == "" ? "default" : br) + ", processor sockets " + PeriScan.CpuPorts());
            foreach (var x in now) o.AppendLine("     " + x.Kind + " | " + x.Name + " | " + x.Vid + ":" + x.Pid + " | " + PeriScan.PortName(x) + (x.Hub ? " hub" : "") + " | " + (x.Site == null ? "search" : x.Site.Url));
        }
    }
}
