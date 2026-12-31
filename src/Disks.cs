// Disk health (NVMe health log and SATA SMART, read only) and step-by-step instructions for every kind of error.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32.SafeHandles;

namespace Sharix
{
    public class DiskFact { public string Name, Value, Text; public int Bad; }                  // Bad: 0 fine, 1 watch, 2 danger
    public class DiskInfo
    {
        public int Number; public string Model, Serial, Firmware, Bus, Pnp, Letters = ""; public long Size, Free = -1; public int? Temp, Life; public bool Read, Ssd = true; public List<DiskFact> Facts = new List<DiskFact>(); public List<string> Help = new List<string>(); public Dictionary<string, long> Errors = new Dictionary<string, long>();
        public int State { get { return Facts.Count == 0 ? 0 : Facts.Max(x => x.Bad); } }
        public void Add(string n, string v, string t, int bad, string help) { Facts.Add(new DiskFact { Name = n, Value = v, Text = t, Bad = bad }); if (bad > 0 && help != null && !Help.Contains(help)) Help.Add(help); }
    }

    public static class Disks
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint access, int share, IntPtr s, int mode, int flags, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] i, int il, byte[] o, int ol, out int got, IntPtr ov);
        static string N(double v) { return v.ToString("#,##0.#", CultureInfo.GetCultureInfo("uk-UA")); }

        // the standard 512-byte health log every NVMe disk keeps
        static byte[] NvmeLog(int disk)
        {
            using (var h = CreateFileW(@"\\.\PhysicalDrive" + disk, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null; var b = new byte[8 + 40 + 512]; Action<int, int> put = (at, v) => BitConverter.GetBytes(v).CopyTo(b, at); put(0, 50); put(4, 0); put(8, 3); put(12, 2); put(16, 2); put(20, 0); put(24, 40); put(28, 512); int got; if (!DeviceIoControl(h, 0x2D1400, b, b.Length, b, b.Length, out got, IntPtr.Zero) || got < b.Length) return null; int from = 8 + BitConverter.ToInt32(b, 24); return from + 512 > b.Length ? null : b.Skip(from).Take(512).ToArray();
            }
        }
        static double Big(byte[] b, int at) { double v = 0; for (int i = 15; i >= 0; i--) v = v * 256 + b[at + i]; return v; }
        public const string HCopy = "Одразу скопіюй важливе: документи, фото, збереження ігор. Спершу копія, потім усе інше.", HSwap = "Заміни диск. Поки він працює, перенеси систему програмою виробника або встанови Windows на новий.", HHot = "Охолоди диск: постав радіатор на M.2, прибери пил, перевір потік повітря в корпусі. Гарячий диск сам гальмує, і гра смикається.", HCable = "Вимкни ПК і заміни SATA-кабель або встав його в інший порт. Лічильник не обнулиться, але має перестати рости.", HCheck = "Відкрий «Виправлення» і запусти «Перевірити диск». Потім через тиждень подивись, чи число не виросло.", HSpace = "Звільни місце: розділи «Очищення» і «Програми». SSD працює швидше, коли вільно хоча б 10-15%.", HFull = "Диск перейшов у режим лише для читання. Скопіюй дані й заміни його, записати на нього вже не вийде.";

        public static void Nvme(DiskInfo d, byte[] b)
        {
            int warn = b[0], t = BitConverter.ToUInt16(b, 1) - 273, spare = b[3], limit = b[4], used = b[5]; double media = Big(b, 160), hours = Big(b, 128); d.Read = true; d.Temp = t; d.Life = Math.Max(0, 100 - used);
            d.Add("Залишок ресурсу", d.Life + "%", "Скільки запису диск ще витримає за оцінкою виробника", used >= 100 ? 2 : used >= 80 ? 1 : 0, used >= 100 ? HSwap : "Ресурс закінчується. Тримай копію важливого й плануй заміну диска."); d.Add("Температура", t + "°C", "Під навантаженням нормально до 70°C", t >= 80 ? 2 : t >= 70 ? 1 : 0, HHot);
            d.Add("Резервні блоки", spare + "%", "Ними диск замінює зношені. Межа виробника " + limit + "%", spare < limit || (warn & 1) != 0 ? 2 : spare < limit + 10 && limit > 0 && spare < 100 ? 1 : 0, HCopy); d.Add("Пошкоджені дані", N(media), "Скільки разів диск не зміг прочитати чи зберегти дані правильно", media > 0 ? 2 : 0, HCopy); if (media > 0) d.Help.Add(HCheck);
            if ((warn & 4) != 0) d.Add("Надійність", "знижена", "Диск сам повідомляє про несправність", 2, HCopy); if ((warn & 8) != 0) d.Add("Режим", "лише читання", "Диск заборонив запис, щоб зберегти дані", 2, HFull); if ((warn & 7) != 0 && !d.Help.Contains(HSwap) && ((warn & 5) != 0)) d.Help.Add(HSwap);
            double hot = BitConverter.ToUInt32(b, 192), crit = BitConverter.ToUInt32(b, 196); d.Add("Час перегріву", N(hot + crit) + " хв", "Скільки диск пропрацював надто гарячим за все життя", crit > 0 ? 1 : 0, HHot); d.Add("Записано", N(Big(b, 48) * 512000 / 1e12) + " ТБ", "За весь час", 0, null); d.Add("Прочитано", N(Big(b, 32) * 512000 / 1e12) + " ТБ", "За весь час", 0, null); d.Add("Напрацювання", N(hours) + " год", "Приблизно " + N(hours / 24) + " діб", 0, null); d.Add("Увімкнень", N(Big(b, 112)), "Скільки разів вмикали", 0, null);
            d.Add("Раптових вимкнень", N(Big(b, 144)), "Живлення зникло без завершення роботи. Багато: зависання, перезавантаження або блок живлення", 0, null); d.Add("Записів у журналі диска", N(Big(b, 176)), "Часто росте і в здорових дисків, це не поломка", 0, null); d.Errors["media"] = (long)Math.Min(media, long.MaxValue / 2);
        }
        class A { public string Name, Text, Help; public int Bad; }
        static readonly Dictionary<int, A> Ata = new Dictionary<int, A> {
            { 5, new A { Name = "Замінені сектори", Text = "Диск знайшов погані місця й замінив їх запасними. Небезпечно, якщо число росте", Bad = 1, Help = HCopy } }, { 10, new A { Name = "Невдалі розкрутки", Text = "Диску важко розкрутитися", Bad = 1, Help = HCopy } }, { 184, new A { Name = "Помилки передачі всередині диска", Text = "Дані псуються на шляху до пам'яті диска", Bad = 2, Help = HCopy } }, { 187, new A { Name = "Невиправні помилки", Text = "Дані, які диск не зміг прочитати", Bad = 2, Help = HCopy } },
            { 196, new A { Name = "Спроби заміни секторів", Text = "Скільки разів диск намагався замінити погане місце", Bad = 1, Help = HCopy } }, { 197, new A { Name = "Нестабільні сектори", Text = "Чекають на перевірку, дані там можуть зникнути", Bad = 2, Help = HCopy } }, { 198, new A { Name = "Зіпсовані сектори", Text = "Прочитати їх уже не вийшло", Bad = 2, Help = HCopy } }, { 199, new A { Name = "Помилки кабелю (CRC)", Text = "Дані псуються між диском і платою. Майже завжди це кабель, а не диск", Bad = 1, Help = HCable } },
            { 9, new A { Name = "Напрацювання", Text = "Години" } }, { 12, new A { Name = "Увімкнень", Text = "Скільки разів вмикали" } }, { 194, new A { Name = "Температура", Text = "" } }, { 190, new A { Name = "Температура", Text = "" } } };
        public static void Sata(DiskInfo d, byte[] v, bool failing)
        {
            d.Read = true; if (failing) d.Add("Прогноз диска", "скоро вийде з ладу", "Диск сам попереджає про поломку", 2, HCopy); if (failing) d.Help.Add(HSwap);
            for (int i = 2; i + 12 <= Math.Min(v.Length, 362); i += 12)
            {
                int id = v[i]; if (id == 0) continue; long raw = 0; for (int k = 5; k >= 0; k--) raw = raw * 256 + v[i + 5 + k]; A a; if (!Ata.TryGetValue(id, out a)) continue;
                if (id == 194 || id == 190) { int t = (int)(raw & 0xFF); if (d.Temp != null || t < 1 || t > 110) continue; d.Temp = t; int warm = d.Ssd ? 65 : 50; d.Add("Температура", t + "°C", d.Ssd ? "Для SATA SSD нормально до 65°C" : "Для жорсткого диска нормально до 50°C", t >= warm + 10 ? 2 : t >= warm ? 1 : 0, HHot); continue; }
                if (id == 9) { long h = raw & 0xFFFFFFFF; if (h < 400000) d.Add(a.Name, N(h) + " год", "Приблизно " + N(h / 24.0) + " діб", 0, null); continue; } if (id == 12) { d.Add(a.Name, N(raw), a.Text, 0, null); continue; }
                if (id == 187 || id == 184) raw &= 0xFFFFFFFF; d.Add(a.Name, N(raw), a.Text, raw > 0 ? a.Bad : 0, a.Help); d.Errors[id.ToString()] = raw; if (raw > 0 && id != 199) { if (!d.Help.Contains(HCheck)) d.Help.Add(HCheck); if (a.Bad == 2 && !d.Help.Contains(HSwap)) d.Help.Add(HSwap); }
            }
        }

        public static List<DiskInfo> All()
        {
            var l = new List<DiskInfo>(); Func<ManagementObject, string, string> s = (o, p) => { try { return (Convert.ToString(o[p]) ?? "").Trim(); } catch (Exception) { return ""; } };
            using (var q = new ManagementObjectSearcher("SELECT * FROM Win32_DiskDrive")) foreach (ManagementObject o in q.Get()) { long z; long.TryParse(s(o, "Size"), out z); if (z == 0) continue; l.Add(new DiskInfo { Number = Convert.ToInt32(o["Index"]), Model = s(o, "Model"), Serial = s(o, "SerialNumber"), Firmware = s(o, "FirmwareRevision"), Pnp = s(o, "PNPDeviceID"), Size = z, Bus = s(o, "InterfaceType") }); }
            try { using (var q = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, BusType, MediaType, HealthStatus FROM MSFT_PhysicalDisk")) foreach (ManagementObject o in q.Get()) { var d = l.FirstOrDefault(x => x.Number.ToString() == s(o, "DeviceId")); if (d == null) continue; int b = Convert.ToInt32(o["BusType"]), m = Convert.ToInt32(o["MediaType"]), h = Convert.ToInt32(o["HealthStatus"]); d.Bus = b == 17 ? "NVMe" : b == 11 ? "SATA" : b == 7 ? "USB" : b == 8 ? "RAID" : d.Bus; d.Ssd = m != 3; if (h == 1 || h == 2) d.Add("Оцінка Windows", h == 1 ? "потребує уваги" : "несправний", "Windows вважає диск ненадійним", h, HCopy); } } catch (Exception e) { Engine.Log("disks: " + e.Message); }
            var fail = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); var data = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase); Func<string, string> cut = x => Regex.Replace(x, @"_\d+$", ""); try { using (var q = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM MSStorageDriver_FailurePredictStatus")) foreach (ManagementObject o in q.Get()) fail[cut(s(o, "InstanceName"))] = Equals(o["PredictFailure"], true); using (var q = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM MSStorageDriver_FailurePredictData")) foreach (ManagementObject o in q.Get()) data[cut(s(o, "InstanceName"))] = o["VendorSpecific"] as byte[]; } catch (ManagementException) { }           // PCs with NVMe disks only
            foreach (var d in l) { try { byte[] v; bool f; fail.TryGetValue(d.Pnp, out f); var n = d.Bus == "SATA" ? null : NvmeLog(d.Number); if (n != null && n.Any(x => x != 0)) Nvme(d, n); else if (data.TryGetValue(d.Pnp, out v) && v != null) Sata(d, v, f); } catch (Exception e) { Engine.Log("disk " + d.Number + ": " + e.Message); } }
            foreach (var v in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady)) try { using (var h = CreateFileW(@"\\.\" + v.Name.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { var o = new byte[12]; int got; if (h.IsInvalid || !DeviceIoControl(h, 0x2D1080, null, 0, o, 12, out got, IntPtr.Zero)) continue; var d = l.FirstOrDefault(x => x.Number == BitConverter.ToInt32(o, 4)); if (d == null) continue; d.Letters += (d.Letters == "" ? "" : ", ") + v.Name.Substring(0, 2) + " вільно " + N(v.AvailableFreeSpace / 1073741824.0) + " ГБ"; d.Free = Math.Max(d.Free, 0) + v.AvailableFreeSpace; double part = 100.0 * v.AvailableFreeSpace / v.TotalSize; if (part < 10 && v.TotalSize > 20L << 30) d.Add("Вільне місце " + v.Name.Substring(0, 2), part.ToString("0") + "%", "Майже повний диск сповільнює запис і завантаження ігор", 1, HSpace); } } catch (Exception) { }
            Compare(l); return l.OrderBy(x => x.Number).ToList();
        }
        // remembers the error counters: a growing number is worse than an old one
        static void Compare(List<DiskInfo> l)
        {
            var f = Path.Combine(Path.GetDirectoryName(Engine.LogFile), "disks.json"); var js = new JavaScriptSerializer(); var old = new Dictionary<string, Dictionary<string, long>>(); try { if (File.Exists(f)) old = js.Deserialize<Dictionary<string, Dictionary<string, long>>>(File.ReadAllText(f)); } catch (Exception) { }
            foreach (var d in l.Where(x => x.Errors.Count > 0)) { var k = d.Model + "|" + d.Serial; Dictionary<string, long> was; if (old.TryGetValue(k, out was)) foreach (var e in Grown(was, d.Errors)) d.Add("Помилок стало більше", "+" + N(e.Value), "З минулої перевірки. Диск псується зараз" + (e.Key == "199" ? " або кабель відходить" : ""), 2, e.Key == "199" ? HCable : HCopy); old[k] = d.Errors; } try { Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, js.Serialize(old)); } catch (Exception) { }
        }
        public static Dictionary<string, long> Grown(Dictionary<string, long> was, Dictionary<string, long> now) { long w; return now.Where(x => was.TryGetValue(x.Key, out w) && x.Value > w).ToDictionary(x => x.Key, x => x.Value - was[x.Key]); }
    }

    // ---------------------------------------------------------------- what to do about an error
    public static class Help
    {
        static readonly Dictionary<string, string[]> Steps = new Dictionary<string, string[]> {
            { "whea18", new[] { "У BIOS підніми Curve Optimizer саме для цього ядра: з від'ємного до 0, а якщо вже 0, то +5.", "Запусти «Стрес-тест → Ядра по черзі» для цього ядра, 20 хвилин.", "Якщо помилка повториться, вимкни PBO на кілька днів. Зникла: винен розгін. Лишилась: перевір охолодження й блок живлення." } },
            { "whea19", new[] { "Процесор не тримає частоту FCLK. Знизь пам'ять і FCLK на крок, наприклад 3800/1900 до 3600/1800.", "Перевір, що FCLK дорівнює половині швидкості пам'яті.", "Подивись сюди ще раз через день гри." } },
            { "whea17", new[] { "Помилка лінії PCI Express. Вимкни ПК і перевстав відеокарту та M.2 диск.", "Якщо відеокарта стоїть через подовжувач (riser), спробуй без нього.", "У BIOS постав для слота PCIe Gen3 замість Auto." } },
            { "whea", new[] { "Поверни стандартні налаштування BIOS і подивись, чи помилка зникне.", "Зникла: повертай розгін по одному параметру й щоразу перевіряй у «Стрес-тесті»." } },
            { "reboot", new[] { "Глянь, чи поруч за часом є помилка WHEA. Якщо так, почни з неї.", "Якщо ПК вимикається від удару по столу: перевір, чи плата не торкається корпусу, і чи до кінця вставлені кабелі живлення.", "Якщо вимикається під навантаженням: перевір температури в HWiNFO і запусти «Стрес-тест» для відеокарти. Збій саме там вказує на блок живлення.", "Поки не знайдеш причину, збережи точку відновлення й копію важливого." } },
            { "gpu", new[] { "Прибери розгін відеокарти в Afterburner, зокрема криву напруги.", "Відкрий «Драйвер» і перевстанови драйвер начисто або постав попередню версію.", "Запусти «Стрес-тест → Ядро відеокарти» і «Відеопам'ять». Є помилки: карта нестабільна або перегрівається." } },
            { "app", new[] { "Одиничний виліт програми не страшний. Насторожують повтори або різні програми в один день.", "Для гри: перевір її файли в Steam (Властивості → Встановлені файли → Перевірити).", "Якщо падають різні програми, перевір пам'ять: «Стрес-тест → Оперативна пам'ять» або TestMem5.", "Модуль nvwgf2umx чи nvlddmkm: перевстанови драйвер відеокарти. Модуль ntdll чи ucrtbase часто означає нестабільну пам'ять." } },
            { "disk7", new[] { "Погане місце на диску. Одразу скопіюй важливе.", "Відкрий «Диски» і подивись, який диск має помилки.", "Запусти «Виправлення → Перевірити диск». Якщо помилки повторюються, заміни диск." } },
            { "disklink", new[] { "Диск не відповів вчасно або передача зірвалась. Вимкни ПК і перевстав диск; для SATA заміни кабель.", "Перевір температуру в розділі «Диски».", "Онови драйвер чіпсета в розділі «Драйвер» і прошивку диска з сайту виробника.", "Якщо повторюється, скопіюй важливе: диск може виходити з ладу." } },
            { "ntfs", new[] { "Пошкоджена файлова система, часто після раптового вимкнення.", "Запусти «Виправлення → Перевірити диск», потім «Перевірити системні файли».", "Якщо повертається, відкрий «Диски» і перевір стан диска." } } };
        public static string[] For(string key) { string[] s; return Steps.TryGetValue(key, out s) ? s : null; }
        public static string Whea(int id) { return id == 18 || id == 1 || id == 20 ? "whea18" : id == 19 ? "whea19" : id == 17 ? "whea17" : "whea"; }
        public static string Disk(string source, int id) { return source.IndexOf("ntfs", StringComparison.OrdinalIgnoreCase) >= 0 ? "ntfs" : source.Equals("disk", StringComparison.OrdinalIgnoreCase) && id == 7 ? "disk7" : "disklink"; }
        // a short advice after a failed action of this program
        public static string Hint(string m)
        {
            m = m ?? ""; Func<string, bool> h = p => Regex.IsMatch(m, p, RegexOptions.IgnoreCase); if (h("unauthorized|access.*denied|відмовлено в доступі|не дозволя")) return "Що робити: цей параметр захищає Windows або античит. Закрий ігри, перезавантаж ПК і спробуй ще раз."; if (h("used by another process|використовується іншим|зайнят")) return "Що робити: закрий програму, яка тримає цей файл, або перезавантаж ПК."; if (h("not enough space|замало місця|вільного місця")) return "Що робити: звільни місце в розділі «Очищення».";
            if (h("remote name|timed out|unable to connect|connection|зв'язок|зв'язку|429")) return "Що робити: перевір інтернет у розділі «Мережа» і спробуй за кілька хвилин."; if (h("підпис")) return "Що робити: не запускай цей файл. Видали його й завантаж ще раз."; if (h("точку відновлення|відновлення системи")) return "Що робити: відкрий «Виправлення → Точки відновлення» і натисни «Створити зараз», щоб побачити причину."; return "";
        }
    }

    public partial class Shell
    {
        int? diskOpen;
        StackPanel StepsCard(string[] steps) { var how = new StackPanel { Margin = new Thickness(0, 12, 0, 12) }; for (int i = 0; i < steps.Length; i++) { var g = new DockPanel { Margin = new Thickness(0, i == 0 ? 0 : 7, 0, 0) }; var n = Text((i + 1).ToString(), 15, "Accent"); n.Width = 26; DockPanel.SetDock(n, Dock.Left); g.Children.Add(n); g.Children.Add(Text(steps[i], 14, "Ink")); how.Children.Add(g); } return how; }
        void HelpFor(StackPanel p, string title, string[] steps) { if (steps == null) return; p.Children.Add(H(title)); p.Children.Add(Card(StepsCard(steps))); }
        public void WatchDisks() { DiskWatch(); }
        async void DiskWatch() { try { await Task.Delay(6000); var l = await Task.Run(() => Disks.All()); int bad = l.Count(x => x.State > 0); Badge("Диски", bad == 0 ? "" : bad.ToString(), "Warn"); var w = l.FirstOrDefault(x => x.State == 2); if (w != null) Say("Увага: диск " + w.Model + " має небезпечні помилки. Відкрий розділ «Диски»."); } catch (Exception e) { Engine.Log("disk watch: " + e.Message); } }
        async Task<UIElement> DisksPage()
        {
            List<DiskInfo> l = null; List<Ev> ev = null; var keys = new HashSet<string>(); await Task.Run(() => { l = Disks.All(); ev = Events("System", "((Provider[@Name='disk'] and (EventID=7 or EventID=11 or EventID=51 or EventID=52 or EventID=153)) or ((Provider[@Name='storahci'] or Provider[@Name='stornvme']) and (EventID=11 or EventID=129)) or ((Provider[@Name='Ntfs'] or Provider[@Name='Microsoft-Windows-Ntfs']) and (EventID=55 or EventID=98 or EventID=140) and (Level=1 or Level=2 or Level=3)))", e => { keys.Add(Help.Disk(e.ProviderName, e.Id)); return e.ProviderName + ", подія " + e.Id; }); });
            int worst = l.Count == 0 ? 0 : l.Max(x => x.State); Badge("Диски", worst == 0 ? "" : l.Count(x => x.State > 0).ToString(), "Warn"); var p = Head("Диски", worst == 0 ? "Стан дисків за їхніми власними датчиками. Усі диски здорові." : worst == 1 ? "Є на що звернути увагу. Інструкція під диском." : "Є небезпечні помилки. Спершу зроби копію важливого.");
            foreach (var x in l)
            {
                var d = x; bool open = diskOpen == d.Number || d.State > 0; string size = d.Size >= 1000L * 1000 * 1000 * 1000 ? (d.Size / 1e12).ToString("0.#") + " ТБ" : (d.Size / 1e9).ToString("0") + " ГБ"; var two = Two(d.Model, string.Join(", ", new[] { d.Bus, size, d.Letters, d.Temp == null ? null : d.Temp + "°C", d.Life == null ? null : "ресурс " + d.Life + "%" }.Where(s => !string.IsNullOrEmpty(s)))); two.Margin = new Thickness(0, 0, 16, 0); var r = new StackPanel { Orientation = Orientation.Horizontal }; var st = Text(!d.Read ? "немає даних" : d.State == 0 ? "здоровий" : d.State == 1 ? "увага" : "небезпека", 17, !d.Read ? "Muted" : d.State == 0 ? "Good" : "Warn"); st.VerticalAlignment = VerticalAlignment.Center; st.Margin = new Thickness(0, 0, 16, 0); r.Children.Add(st); if (d.State == 0 && d.Facts.Count > 0) r.Children.Add(Btn(open ? "Сховати" : "Докладно", false, async () => { diskOpen = open ? (int?)null : d.Number; await Go("Диски"); })); p.Children.Add(Row(null, two, r));
                if (d.Help.Count > 0) { p.Children.Add(new Border { Height = 10 }); p.Children.Add(Card(StepsCard(d.Help.OrderBy(h => h == Disks.HCopy ? 0 : h == Disks.HSwap ? 2 : 1).ToArray()))); p.Children.Add(new Border { Height = 10 }); }
                if (open) { foreach (var f in d.Facts.OrderByDescending(f => f.Bad)) { var q = Two(f.Name, f.Text); q.Margin = new Thickness(22, 0, 16, 0); p.Children.Add(Row(null, q, Text(f.Value, 16, f.Bad > 0 ? "Warn" : "Ink"))); } var fw = Two("Прошивка", "Оновлюй лише з сайту виробника й після копії даних"); fw.Margin = new Thickness(22, 0, 16, 0); p.Children.Add(Row(null, fw, Text(d.Firmware == "" ? "?" : d.Firmware, 15, "Ink"))); p.Children.Add(new Border { Height = 14 }); }
                else if (!d.Read) { var no = Text("Цей диск або його перехідник USB не віддає дані про здоров'я.", 14, "Muted"); no.Margin = new Thickness(2, 8, 0, 8); p.Children.Add(no); }
            }
            p.Children.Add(H("Помилки дисків за 14 днів")); var et = Two("Журнал Windows", ev.Count == 0 ? "Помилок читання, запису й файлової системи немає" : string.Join("\n", ev.Take(6).Select(e => e.At.ToString("dd.MM HH:mm") + "  " + e.What))); et.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, et, Text(ev.Count == 0 ? "немає" : ev.Count.ToString(), 19, ev.Count == 0 ? "Good" : "Warn"))); foreach (var k in keys) HelpFor(p, k == "ntfs" ? "Файлова система" : k == "disk7" ? "Погане місце на диску" : "Диск не відповідав", Help.For(k));
            var again = Btn("Перевірити ще раз", false, () => Go("Диски")); again.Margin = new Thickness(0, 18, 0, 0); p.Children.Add(again); return p;
        }
    }

    public static class DiskTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            Func<Action<byte[]>, DiskInfo> nv = f => { var b = new byte[512]; BitConverter.GetBytes((ushort)313).CopyTo(b, 1); b[3] = 100; b[4] = 10; b[5] = 3; BitConverter.GetBytes(2000000L).CopyTo(b, 48); BitConverter.GetBytes(500L).CopyTo(b, 128); f(b); var d = new DiskInfo(); Disks.Nvme(d, b); return d; };
            var ok = nv(b => { }); ck("healthy NVMe: 40 degrees, 97 percent, 1 TB written", ok.State == 0 && ok.Temp == 40 && ok.Life == 97 && ok.Help.Count == 0 && ok.Facts.First(x => x.Name == "Записано").Value == "1 ТБ"); ck("NVMe media errors are danger", nv(b => b[160] = 2).State == 2); ck("NVMe hot = watch", nv(b => BitConverter.GetBytes((ushort)345).CopyTo(b, 1)).State == 1); ck("NVMe worn = replace", nv(b => b[5] = 101).Help.Contains(Disks.HSwap)); ck("NVMe spare below limit is danger", nv(b => b[3] = 5).State == 2); ck("NVMe read-only is danger", nv(b => b[0] = 8).Help.Contains(Disks.HFull)); ck("unsafe shutdowns alone are not a fault", nv(b => b[144] = 200).State == 0);
            Func<int, long, DiskInfo> sa = (id, raw) => { var v = new byte[512]; Action<int, int, long> put = (n, i, r) => { v[2 + n * 12] = (byte)i; for (int k = 0; k < 6; k++) v[2 + n * 12 + 5 + k] = (byte)(r >> (8 * k)); }; put(0, 9, 7974); put(1, 194, 48); put(2, id, raw); var d = new DiskInfo(); Disks.Sata(d, v, false); return d; };
            ck("healthy SATA", sa(5, 0).State == 0 && sa(5, 0).Temp == 48); ck("pending sectors are danger", sa(197, 3).State == 2 && sa(197, 3).Help.Contains(Disks.HCopy)); ck("cable errors advise the cable, not a new disk", sa(199, 12).State == 1 && sa(199, 12).Help.Contains(Disks.HCable) && !sa(199, 12).Help.Contains(Disks.HSwap)); ck("growth noticed", Disks.Grown(new Dictionary<string, long> { { "5", 2 }, { "197", 0 } }, new Dictionary<string, long> { { "5", 6 }, { "197", 0 }, { "199", 9 } }).Count == 1);
            foreach (var k in new[] { "whea18", "whea19", "whea17", "whea", "reboot", "gpu", "app", "disk7", "disklink", "ntfs" }) ck("instruction exists: " + k, Help.For(k) != null && Help.For(k).Length >= 2); ck("right instruction for an event", Help.Whea(18) == "whea18" && Help.Whea(19) == "whea19" && Help.Disk("disk", 7) == "disk7" && Help.Disk("stornvme", 129) == "disklink" && Help.Disk("Ntfs", 55) == "ntfs"); ck("hint after an error", Help.Hint("Attempted to perform an unauthorized operation.") != "" && Help.Hint("щось інше") == "");
            var l = Disks.All(); ck("disks of this PC read", l.Count > 0 && l.All(x => x.Bus == "USB" || x.Read)); foreach (var d in l) { o.AppendLine("     " + d.Number + " " + d.Model + " " + d.Bus + " " + d.Letters + " state " + d.State); foreach (var f in d.Facts) o.AppendLine("        " + (f.Bad > 0 ? "! " : "") + f.Name + ": " + f.Value); }
        }
    }
}
