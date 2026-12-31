// Network card settings: everything the driver offers, with explanations, presets and an automatic way back when the link does not return.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class NicParam
    {
        public string Key, Title, Text, Group, Default, Now, Game; public int Min, Max; public bool Power, Number; public List<KeyValuePair<string, string>> Options = new List<KeyValuePair<string, string>>(); public RegistryValueKind Kind = RegistryValueKind.String;
        public string Label(string v) { var o = Options.FirstOrDefault(x => x.Key == v); return o.Key == null ? v : o.Value; }
    }
    public class NicCard { public string Reg, Name, Device, Guid, Link; public bool Up; public List<NicParam> Params = new List<NicParam>(); }

    public static class Nic
    {
        const string Cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}"; public const string Sleep = "PnPCapabilities";
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string s, StringBuilder o, int n, IntPtr r);
        static string Str(object v) { var s = (Convert.ToString(v) ?? "").Trim(); if (!s.StartsWith("@")) return s; var b = new StringBuilder(512); if (SHLoadIndirectString(s, b, 512, IntPtr.Zero) == 0 && b.Length > 0) return b.ToString(); int i = s.LastIndexOf(';'); return i > 0 ? s.Substring(i + 1) : s; }

        public const string GSleep = "Щоб не засинала", GLag = "Затримка", GCpu = "Розвантаження процесора", GSpeed = "Швидкість і буфери", GWake = "Увімкнення ПК через мережу", GWifi = "Wi-Fi", GOther = "Інше";
        class Info { public string Group, Title, Text, Game; public bool Power; }
        static readonly Dictionary<string, Info> Known = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
        static void K(string keys, string group, string title, string text, string game) { foreach (var k in keys.Split(' ')) Known[k] = new Info { Group = group, Title = title, Text = text, Game = game, Power = group == GSleep }; }
        static Nic()
        {
            K("*EEE EEELinkAdvertisement EEE", GSleep, "Energy-Efficient Ethernet", "Присипляє лінію між пакетами. Прокидання додає мікрозатримку, а на деяких роутерах дає обриви", "0");
            K("AdvancedEEE", GSleep, "Розширений EEE", "Те саме, що EEE, але засинає ще охочіше", "0");
            K("EnableGreenEthernet GreenEthernet", GSleep, "Green Ethernet", "Знижує потужність сигналу на короткому кабелі. Економить менше вата, може псувати зв'язок", "0");
            K("PowerSavingMode", GSleep, "Режим економії карти", "Карта переходить у слабший режим, коли даних мало. У грі даних якраз мало", "0");
            K("GigaLite", GSleep, "Gigabit Lite", "Спрощений гігабіт для економії. Без нього карта тримає повноцінний гігабіт", "0");
            K("AutoDisableGigabit ReduceSpeedOnPowerDown", GSleep, "Зниження швидкості для економії", "Карта сама падає з 1 Гбіт на 100 Мбіт. Під час гри це обрив на кілька секунд", "0");
            K("ULPMode EnableULP SipsEnabled *SelectiveSuspend EnableSavePowerNow EnableDynamicPowerGating EnableConnectedPowerGating *NicAutoPowerSaver DMACoalescing EnablePowerManagement", GSleep, null, "Глибокий сон або економія карти. Вимкнено: карта завжди готова", "0");
            K("*DeviceSleepOnDisconnect", GSleep, "Сон без кабелю", "Карта засинає, коли кабель витягнуто. На гру не впливає", "0");
            K("MIMOPowerSaveMode", GSleep, "Економія антен Wi-Fi", "Вимикає частину антен заради економії. На настільному ПК краще без економії", "3");
            K("*InterruptModeration", GLag, "Об'єднання переривань", "Карта збирає кілька пакетів і будить процесор раз. Вимкнено: пакет обробляється одразу, але процесор навантажений трохи більше. На слабкому процесорі лиши ввімкненим", "0");
            K("ITR InterruptModerationRate", GLag, "Частота переривань", "Наскільки довго карта чекає перед перериванням. Діє, лише коли об'єднання ввімкнене", null);
            K("*RscIPv4 *RscIPv6", GLag, "Склеювання прийнятих пакетів (RSC)", "Корисно для великих завантажень, але тримає пакети довше. CS2 шле дрібні пакети UDP, їй це не потрібно", "0");
            K("*UdpRsc", GLag, "Склеювання пакетів UDP", "CS2 працює саме через UDP. Вимкнено: пакети гри не чекають одне на одного", "0");
            K("*PacketCoalescing", GLag, "Затримка фонових пакетів", "Збирає широкомовні пакети, щоб рідше будити ПК", "0");
            K("*FlowControl", GLag, "Керування потоком", "Дозволяє роутеру попросити карту зачекати. Увімкнено рятує від втрат на перевантаженій мережі, вимкнено прибирає паузи. Міняй, лише якщо бачиш стрибки пінгу", null);
            K("*LsoV2IPv4 *LsoV2IPv6 *LsoV1IPv4", GLag, "Відправлення великими блоками (LSO)", "Карта сама ріже великі дані TCP. На частині карт Realtek дає стрибки пінгу під час віддачі", "0");
            K("*UsoIPv4 *UsoIPv6", GLag, "Відправлення великими блоками UDP (USO)", "Те саме для UDP. Для дрібних пакетів гри користі немає", "0");
            K("*RSS", GCpu, "Розподіл прийому по ядрах (RSS)", "Прийом ділиться між ядрами замість одного. Лиши ввімкненим", "1");
            K("*NumRssQueues *MaxRssProcessors", GCpu, "Кількість черг RSS", "Скільки ядер може приймати дані. Для гри вистачає 2-4", null);
            K("*IPChecksumOffloadIPv4 *TCPChecksumOffloadIPv4 *TCPChecksumOffloadIPv6 *UDPChecksumOffloadIPv4 *UDPChecksumOffloadIPv6", GCpu, null, "Карта сама рахує контрольну суму замість процесора. Вимикай, лише якщо підозрюєш помилки драйвера", null);
            K("*SpeedDuplex", GSpeed, "Швидкість лінії", "Лиши автоматично. Невдалий вибір обірве зв'язок або зменшить швидкість у 10 разів", "0");
            K("*ReceiveBuffers", GSpeed, "Буфери прийому", "Більше: менше втрат при великому навантаженні. Замало: втрати пакетів", null);
            K("*TransmitBuffers", GSpeed, "Буфери відправлення", "Більше: стабільніша віддача. На пінг у грі майже не впливає", null);
            K("*JumboPacket", GSpeed, "Великі кадри (Jumbo)", "Лише для локальної мережі, де всі пристрої їх підтримують. Для інтернету має бути вимкнено", "1514");
            K("*WakeOnMagicPacket *ModernStandbyWoLMagicPacket EnablePME", GWake, null, "Потрібно, лише якщо вмикаєш ПК з телефона чи іншого пристрою", "0");
            K("*WakeOnPattern", GWake, "Пробудження від мережевої активності", "ПК може сам прокидатися вночі від звичайних пакетів", "0");
            K("S5WakeOnLan", GWake, "Увімкнення вимкненого ПК через мережу", "Карта лишається під напругою після вимкнення ПК", "0");
            K("WolShutdownLinkSpeed", GWake, "Швидкість лінії у вимкненому ПК", "Важливо лише для ввімкнення через мережу", null);
            K("*PMARPOffload *PMNSOffload *PMWiFiRekeyOffload", GWake, null, "Карта відповідає за сплячий ПК, щоб він лишався видимим у мережі. На гру не впливає", null);
            K("*PriorityVLANTag", GOther, "Пріоритет і VLAN", "Мітки для керованих мереж. Удома не впливає", null); K("RegVlanid VlanID", GOther, "Номер VLAN", "Лиши 0, якщо не знаєш, що це", null);
            K("RoamAggressiveness RoamingAggressiveness", GWifi, "Пошук іншої точки доступу", "Чим вище, тим частіше карта шукає кращий сигнал, і тоді пінг стрибає. Для ПК на одному місці найнижче", null);
            K("RoamingPreferredBandType PreferredBand", GWifi, "Бажаний діапазон", "5 або 6 ГГц дають менший пінг і менше завад, 2,4 ГГц дістає далі", null);
            K("ThroughputBoosterEnabled", GWifi, "Прискорення передачі", "Карта довше займає ефір заради швидкості. Іншим пристроям і грі може зашкодити", "0"); K("uAPSDSupport", GWifi, "Сон між пакетами (U-APSD)", "Економить батарею ноутбука, додає затримку", "0");
            K("ChannelWidth24 ChannelWidth52 ChannelWidth6", GWifi, "Ширина каналу", "Ширше: швидше, але чутливіше до завад. Автоматично зазвичай найкраще", null); K("IbssTxPower TxPower", GWifi, "Потужність передавача", "Найвища дає стабільніший зв'язок далеко від роутера", null);
        }

        public static List<NicCard> Cards()
        {
            var l = new List<NicCard>(); var all = NetworkInterface.GetAllNetworkInterfaces();
            using (var c = Registry.LocalMachine.OpenSubKey(Cls)) foreach (var n in c == null ? new string[0] : c.GetSubKeyNames().Where(x => Regex.IsMatch(x, @"^\d{4}$")))
                {
                    string reg = Cls + "\\" + n, dev = Convert.ToString(Engine.Read("HKLM", reg, "DeviceInstanceID")); if (!Regex.IsMatch(dev, @"^(PCI|USB)\\", RegexOptions.IgnoreCase)) continue;
                    var k = new NicCard { Reg = reg, Device = dev, Name = Convert.ToString(Engine.Read("HKLM", reg, "DriverDesc")), Guid = Convert.ToString(Engine.Read("HKLM", reg, "NetCfgInstanceId")) }; var i = all.FirstOrDefault(x => string.Equals(x.Id, k.Guid, StringComparison.OrdinalIgnoreCase)); if (i == null) continue;      // unplugged or disabled
                    k.Up = i.OperationalStatus == OperationalStatus.Up; k.Link = k.Up ? (i.Speed / 1e6).ToString("0") + " Мбіт/с" : "не під'єднано"; k.Params = Read(reg); l.Add(k);
                }
            return l.OrderByDescending(x => x.Up).ToList();
        }
        static List<NicParam> Read(string reg)
        {
            var l = new List<NicParam>(); object caps = Engine.Read("HKLM", reg, Sleep); int v; int.TryParse(Convert.ToString(caps), out v);
            l.Add(new NicParam { Key = Sleep, Group = GSleep, Power = true, Kind = RegistryValueKind.DWord, Title = "Windows може вимикати карту", Text = "Те саме, що галочка «Дозволити вимикати цей пристрій для економії» у властивостях карти", Default = "", Now = caps == null ? "" : (v & 0x18) == 0x18 ? "24" : caps.ToString(), Game = "24", Options = { new KeyValuePair<string, string>("", "Може"), new KeyValuePair<string, string>("24", "Заборонено") } });
            using (var p = Registry.LocalMachine.OpenSubKey(reg + @"\Ndi\Params")) foreach (var key in p == null ? new string[0] : p.GetSubKeyNames())
                    using (var q = p.OpenSubKey(key))
                    {
                        string type = Convert.ToString(q.GetValue("type")).ToLowerInvariant(), desc = Str(q.GetValue("ParamDesc")); if (desc == "" || key.Equals("NetworkAddress", StringComparison.OrdinalIgnoreCase) || (type != "enum" && type != "int" && type != "dword")) continue;
                        Info i; Known.TryGetValue(key, out i); var x = new NicParam { Key = key, Default = Convert.ToString(q.GetValue("default")), Number = type != "enum", Group = i == null ? GOther : i.Group, Title = i == null || i.Title == null ? desc : i.Title + (key.EndsWith("IPv4") ? ", IPv4" : key.EndsWith("IPv6") ? ", IPv6" : ""), Text = i == null ? "Особливий параметр цього драйвера. Лиши як є, якщо не знаєш, що він робить" : i.Text, Game = i == null ? null : i.Game, Power = i != null && i.Power };
                        x.Now = Convert.ToString(Engine.Read("HKLM", reg, key) ?? x.Default); int.TryParse(Convert.ToString(q.GetValue("min")), out x.Min); int.TryParse(Convert.ToString(q.GetValue("max")), out x.Max);
                        if (!x.Number) using (var e = q.OpenSubKey("enum")) { if (e == null) continue; foreach (var o in e.GetValueNames().OrderBy(s => { int d; return int.TryParse(s, out d) ? d : 9999; })) x.Options.Add(new KeyValuePair<string, string>(o, Str(e.GetValue(o)))); if (x.Options.Count < 2) continue; }
                        if (x.Game != null && !x.Number && x.Options.All(o => o.Key != x.Game)) x.Game = null;                      // this driver spells its values in another way: no advice
                        l.Add(x);
                    }
            return l;
        }
        public static bool Valid(NicParam p, string v) { int n; return p.Number ? int.TryParse(v, out n) && n >= p.Min && n <= p.Max : p.Options.Any(o => o.Key == v); }
        // 0 = never sleep, 1 = lowest latency, 2 = driver defaults
        public static Dictionary<string, string> Preset(NicCard c, int kind)
        {
            var d = new Dictionary<string, string>(); foreach (var p in c.Params) { string v = kind == 2 ? p.Default : p.Game != null && (p.Power || (kind == 1 && (p.Group == GLag || p.Group == GWake || p.Key == "*RSS" || p.Group == GWifi))) ? p.Game : null; if (v != null && v != p.Now && Valid(p, v)) d[p.Key] = v; } return d;
        }
        static string Id(NicCard c, NicParam p) { return "net:" + c.Guid + ":" + p.Key; }
        static Tweak Make(NicCard c, NicParam p, string v) { var t = new Tweak { Id = Id(c, p), Title = "Мережева карта: " + p.Title, ExactUndo = true }; t.Ops.Add(new Op { Hive = "HKLM", Path = c.Reg, Name = p.Key, Kind = p.Kind, Value = v == "" ? null : p.Kind == RegistryValueKind.DWord ? (object)int.Parse(v) : v }); return t; }
        public static bool HasBackup(NicCard c) { return c.Params.Any(p => Engine.HasBackup(Id(c, p))); }

        // writes, restarts the card and waits for the link; without a link everything goes back
        public static void Apply(NicCard c, Dictionary<string, string> want, Action<string> restart, Func<bool> up)
        {
            using (Safety.Once("налаштування мережевої карти"))
            {
                var old = c.Params.Where(p => want.ContainsKey(p.Key)).ToDictionary(p => p, p => p.Now); foreach (var p in old.Keys) if (!Valid(p, want[p.Key])) throw new Exception("недопустиме значення: " + p.Title);
                foreach (var p in old.Keys) Engine.Apply(Make(c, p, want[p.Key])); string why = null;
                try { restart(c.Device); if (c.Up && !up()) why = "зв'язок не відновився"; } catch (Exception e) { why = e.Message; }
                if (why == null) return; Engine.Log("network card: " + why + ", going back"); foreach (var p in old) Engine.Apply(Make(c, p.Key, p.Value)); try { restart(c.Device); up(); } catch (Exception e) { Engine.Log("network card restart: " + e.Message); throw new Exception(why + ". Старі значення повернуто, перезавантаж ПК"); } throw new Exception(why + ". Старі значення повернуто");
            }
        }
        public static void Undo(NicCard c) { using (Safety.Once("налаштування мережевої карти")) { foreach (var p in c.Params) if (Engine.HasBackup(Id(c, p))) Engine.Undo(Make(c, p, p.Now)); Restart(c.Device); if (c.Up) WaitUp(c.Guid); } }
        public static void Restart(string id) { Tune.Restart(id); }
        public static bool WaitUp(string guid)
        {
            for (int i = 0; i < 30; i++) { var n = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => string.Equals(x.Id, guid, StringComparison.OrdinalIgnoreCase)); if (n != null && n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254"))) return true; Thread.Sleep(1000); }
            return false;
        }
    }

    public partial class Shell
    {
        bool netCard; string nicId; readonly Dictionary<string, string> nicWant = new Dictionary<string, string>(); public void ShowNic() { netCard = true; }
        void NetTabs(StackPanel p) { var w = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) }; foreach (var x in new[] { false, true }) { bool v = x; var r = new RadioButton { Content = v ? "Мережева карта" : "Перевірка", GroupName = "nettab", Style = (Style)root.FindResource("Chip"), IsChecked = netCard == v }; r.Click += async (s, e) => { netCard = v; await Go("Мережа"); }; w.Children.Add(r); } p.Children.Add(w); }
        Task<UIElement> Network() { return netCard ? NicPage() : NetTests(); }
        async Task<UIElement> NicPage()
        {
            var p = Head("Мережа", "Усі параметри, які дає драйвер твоєї мережевої карти. Вибери потрібне й натисни «Застосувати»: карта перезапуститься, інтернет зникне на 5-15 секунд."); NetTabs(p); var all = await Task.Run(() => Nic.Cards()); if (all.Count == 0) { p.Children.Add(Text("Мережевих карт не знайдено.", 15, "Muted")); return p; }
            var c = all.FirstOrDefault(x => x.Guid == nicId) ?? all[0]; if (nicId != c.Guid) { nicId = c.Guid; nicWant.Clear(); }
            foreach (var k in nicWant.Keys.ToList()) { var q = c.Params.FirstOrDefault(x => x.Key == k); if (q == null || q.Now == nicWant[k]) nicWant.Remove(k); }
            if (all.Count > 1) { var w = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; foreach (var x in all) { var k = x; var r = new RadioButton { Content = k.Name, GroupName = "nic", Style = (Style)root.FindResource("Chip"), IsChecked = k == c, Margin = new Thickness(0, 0, 0, 6) }; r.Click += async (s, e) => { nicId = k.Guid; nicWant.Clear(); await Go("Мережа"); }; w.Children.Add(r); } p.Children.Add(w); }
            int awake = c.Params.Count(x => x.Power && x.Game != null && x.Now != x.Game); var ht = Two(c.Name, awake == 0 ? "Економія енергії вимкнена, карта не засинає" : "Увімкнено економій: " + awake + ". Карта може засинати"); ht.Margin = new Thickness(0); p.Children.Add(Row(null, ht, Text(c.Link, 19, c.Up ? "Ink" : "Warn")));
            Button go = null; Action count = () => { go.IsEnabled = nicWant.Count > 0; go.Content = nicWant.Count == 0 ? "Застосувати" : "Застосувати (" + nicWant.Count + ")"; }; Func<int, string, Task> preset = async (kind, name) => { nicWant.Clear(); foreach (var x in Nic.Preset(c, kind)) nicWant[x.Key] = x.Value; await Go("Мережа"); Say(nicWant.Count == 0 ? name + ": усе вже так і налаштовано." : name + ": вибрано змін " + nicWant.Count + ". Перевір і натисни «Застосувати»."); };
            var pr = new StackPanel { Orientation = Orientation.Horizontal }; var b0 = Btn("Не засинати", false, () => preset(0, "Не засинати")); var b1 = Btn("Найменша затримка", false, () => preset(1, "Найменша затримка")); var b2 = Btn("Як у драйвера", false, () => preset(2, "Як у драйвера")); b0.Margin = b1.Margin = new Thickness(0, 0, 8, 0); foreach (var x in new[] { b0, b1, b2 }) pr.Children.Add(x);
            var pt = Two("Готові набори", "«Не засинати» вимикає лише економію. «Найменша затримка» ще й прибирає об'єднання пакетів. «Як у драйвера» повертає заводські значення"); pt.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, pt, pr));
            go = Btn("Застосувати", true, async () =>
            {
                if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2: зв'язок перерветься."); return; } var ch = c.Params.Where(x => nicWant.ContainsKey(x.Key)).Select(x => "• " + x.Title + ": " + x.Label(x.Now) + " → " + x.Label(nicWant[x.Key])).ToList();
                if (MessageBox.Show(this, "Застосувати?\n\n" + string.Join("\n", ch.Take(20)) + (ch.Count > 20 ? "\n…" : "") + "\n\nІнтернет зникне на 5-15 секунд. Якщо зв'язок не повернеться, програма сама відновить старі значення.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; Installing = true; bool ok;
                try { ok = await Work("Застосовую й перезапускаю карту…", () => Nic.Apply(c, new Dictionary<string, string>(nicWant), Nic.Restart, () => Nic.WaitUp(c.Guid)), ""); } finally { Installing = false; } var said = status.Text; nicWant.Clear(); await Go("Мережа"); Say(ok ? "Готово, карта працює з новими налаштуваннями. Перевір пінг у вкладці «Перевірка»." : said);
            }); go.Margin = new Thickness(0, 0, 10, 0); var undo = Btn("Повернути як було", false, async () => { bool ok = await Work("Повертаю…", () => Nic.Undo(c), ""); var said = status.Text; nicWant.Clear(); await Go("Мережа"); Say(ok ? "Повернуто початкові налаштування карти." : said); }); undo.IsEnabled = Nic.HasBackup(c); var bs = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) }; bs.Children.Add(go); bs.Children.Add(undo); p.Children.Add(bs); count();
            foreach (var g in new[] { Nic.GSleep, Nic.GLag, Nic.GWifi, Nic.GCpu, Nic.GSpeed, Nic.GWake, Nic.GOther })
            {
                var list = c.Params.Where(x => x.Group == g).ToList(); if (list.Count == 0) continue; p.Children.Add(H(g));
                foreach (var x in list)
                {
                    var q = x; string cur = nicWant.ContainsKey(q.Key) ? nicWant[q.Key] : q.Now; UIElement right;
                    if (q.Number) { var t = new TextBox { Width = 80, Text = cur }; System.Windows.Automation.AutomationProperties.SetName(t, q.Title); t.TextChanged += (s, e) => { var v = t.Text.Trim(); if (!Nic.Valid(q, v) || v == q.Now) nicWant.Remove(q.Key); else nicWant[q.Key] = v; t.Foreground = B(Nic.Valid(q, v) ? "Ink" : "Warn"); count(); }; right = t; }
                    else { var w = new WrapPanel { MaxWidth = 470 }; foreach (var o in q.Options) { var v = o.Key; var r = new RadioButton { Content = o.Value + (v == q.Game ? " ✓" : ""), GroupName = "nic" + q.Key, Style = (Style)root.FindResource("Chip"), IsChecked = cur == v, Margin = new Thickness(0, 2, 0, 2), ToolTip = v == q.Default ? "Заводське значення" : null }; r.Click += (s, e) => { if (v == q.Now) nicWant.Remove(q.Key); else nicWant[q.Key] = v; count(); }; w.Children.Add(r); } right = w; }
                    var two = Two(q.Title, q.Text + (q.Number ? ". Від " + q.Min + " до " + q.Max + ", заводське " + q.Default : "")); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, right));
                }
            }
            var n = Text("✓ позначає значення, яке радимо для ігор. Різниця зазвичай менша за мілісекунду: стрибки пінгу частіше робить роутер, Wi-Fi або провайдер. Перевір у вкладці «Перевірка» до і після.", 14, "Muted"); n.Margin = new Thickness(2, 14, 0, 0); p.Children.Add(n); return p;
        }
    }

    public static class NicTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            var all = Nic.Cards(); ck("cards found", all.Count > 0); var c = all[0]; ck("parameters read", c.Params.Count > 5 && c.Params.All(p => p.Title != "" && p.Text != "" && p.Group != null)); ck("current values are valid", c.Params.All(p => p.Key == Nic.Sleep || Nic.Valid(p, p.Now)));
            foreach (var k in new[] { 0, 1, 2 }) { var d = Nic.Preset(c, k); ck("preset " + k + " offers only allowed values", d.All(x => Nic.Valid(c.Params.First(p => p.Key == x.Key), x.Value))); o.AppendLine("     preset " + k + ": " + string.Join(", ", d.Select(x => x.Key + " " + c.Params.First(p => p.Key == x.Key).Now + "->" + x.Value))); } ck("sleep preset never touches the speed", !Nic.Preset(c, 0).ContainsKey("*SpeedDuplex")); foreach (var p in c.Params) o.AppendLine("     [" + p.Group + "] " + p.Title + " = " + p.Label(p.Now) + (p.Game != null && p.Game != p.Now ? "  advice " + p.Label(p.Game) : ""));
            // the write and the way back, on a made-up card in the registry; the real card is not restarted
            const string reg = @"SOFTWARE\SharixNicTest"; try
            {
                using (var k = Registry.LocalMachine.CreateSubKey(reg)) k.SetValue("A", "1"); Func<NicCard> make = () => new NicCard { Reg = reg, Guid = "{test}", Device = "X", Up = true, Params = { new NicParam { Key = "A", Title = "a", Now = "1", Default = "1", Options = { new KeyValuePair<string, string>("0", "off"), new KeyValuePair<string, string>("1", "on") } }, new NicParam { Key = Nic.Sleep, Title = "s", Now = "", Default = "", Kind = RegistryValueKind.DWord, Options = { new KeyValuePair<string, string>("", "may"), new KeyValuePair<string, string>("24", "no") } } } }; int restarts = 0; var want = new Dictionary<string, string> { { "A", "0" }, { Nic.Sleep, "24" } };
                bool threw = false; try { Nic.Apply(make(), want, d => restarts++, () => restarts > 1); } catch (Exception) { threw = true; } ck("no link: old values come back", threw && restarts == 2 && Engine.Same(Engine.Read("HKLM", reg, "A"), "1") && Engine.Read("HKLM", reg, Nic.Sleep) == null);
                Nic.Apply(make(), want, d => restarts++, () => true); ck("link is fine: new values stay", Engine.Same(Engine.Read("HKLM", reg, "A"), "0") && Engine.Same(Engine.Read("HKLM", reg, Nic.Sleep), 24)); var m = make(); ck("backup kept", Nic.HasBackup(m)); foreach (var p in m.Params) { var t = new Tweak { Id = "net:{test}:" + p.Key, Title = "t", ExactUndo = true }; t.Ops.Add(new Op { Hive = "HKLM", Path = reg, Name = p.Key, Kind = p.Kind, Value = "x" }); Engine.Undo(t); } ck("undo restores the first state", Engine.Same(Engine.Read("HKLM", reg, "A"), "1") && Engine.Read("HKLM", reg, Nic.Sleep) == null && !Nic.HasBackup(m));
                threw = false; try { Nic.Apply(make(), new Dictionary<string, string> { { "A", "7" } }, d => { }, () => true); } catch (Exception) { threw = true; } ck("value outside the driver's list refused", threw && Engine.Same(Engine.Read("HKLM", reg, "A"), "1"));
            }
            finally { Registry.LocalMachine.DeleteSubKeyTree(reg, false); }
        }
    }
}
