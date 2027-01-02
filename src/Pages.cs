// Pages: NVIDIA driver, core reservation, latency tests, internet.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public partial class Shell
    {
        // ---------------------------------------------------------------- full-screen scaling
        async Task ScalePart(StackPanel p)
        {
            List<Scale.Screen> sc = null; string vf = null, vt = null;
            await Task.Run(() => { try { if (Nv.Available()) sc = Scale.Read(); } catch (Exception e) { Engine.Log("scaling: " + e.Message); } vf = Scale.VideoFile(); if (vf != null) vt = File.ReadAllText(vf); });
            Func<string, bool, Action, RadioButton> chip = (s, on, act) => { var r = new RadioButton { Content = s, IsChecked = on, Style = (Style)root.FindResource("Chip") }; r.Click += (a, b) => act(); return r; };
            if (vt != null)
            {
                int w, h; int.TryParse(Scale.Value(vt, "defaultres"), out w); int.TryParse(Scale.Value(vt, "defaultresheight"), out h); bool full = Scale.Value(vt, "fullscreen") == "1"; var box = new WrapPanel();
                foreach (var x in new[] { new[] { 1280, 960 }, new[] { 1440, 1080 }, new[] { 1920, 1080 } })
                {
                    var m = x; var c = chip(m[0] + "x" + m[1], full && w == m[0] && h == m[1], async () =>
                    {
                        if (Process.GetProcessesByName("cs2").Length > 0) { await Go("Ігри"); Say("Спершу закрий CS2, а потім зміни роздільність."); return; }
                        bool ok = await Work("Записую…", () => Scale.SaveMode(m[0], m[1]), ""); await Go("Ігри"); if (ok) Say("CS2 запуститься в " + m[0] + "x" + m[1] + " на весь екран.");
                    }); c.GroupName = "cs2res"; box.Children.Add(c);
                }
                var t = Two("Роздільність CS2: " + w + "x" + h + (full ? ", на весь екран" : ", у вікні"), "Вибір одразу вмикає справжній режим «На весь екран». У вікні масштабування відеокарти не діє."); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, box));
                if (Scale.NeedTab(vt, Scale.Desktop()))
                {
                    var sw = new CheckBox { IsChecked = Scale.TabOn(vt) }; System.Windows.Automation.AutomationProperties.SetName(sw, "Згортати CS2 при Alt+Tab"); sw.Click += async (a, b) =>
                    {
                        bool on = sw.IsChecked == true, ok = await Work("Записую…", () => Scale.SaveTab(on), on ? "CS2 згортатиметься при Alt+Tab." : "CS2 не згортатиметься при Alt+Tab."); var said = status.Text; await Go("Ігри"); Say(said);
                    }; p.Children.Add(Row(sw, Two("Згортати CS2 при Alt+Tab", "Без цього картинка " + w + "x" + h + " може лишатись у кутку екрана, коли відкриваєш інше вікно"), null));
                    FastPart(p, w, h);
                }
            }
            await ResPart(p, vt != null);
            if (sc != null && sc.Count > 0)
            {
                int now = sc[0].Scaling; var box = new WrapPanel();
                foreach (var x in new[] { Scale.FullGpu, Scale.AspectGpu, Scale.CenterGpu })
                {
                    int m = x; var c = chip(m == Scale.FullGpu ? "На весь екран" : m == Scale.AspectGpu ? "Чорні смуги" : "По центру", now == m, async () =>
                    {
                        bool ok = await Work("Змінюю масштабування, екран може блимнути…", () => Scale.Set(m), ""); await Go("Ігри"); if (ok) Say("Масштабування: " + Scale.Name(m) + ".");
                    }); c.GroupName = "scaling"; box.Children.Add(c);
                }
                var t = Two("Масштабування: " + Scale.Name(now), "«На весь екран» розтягує 1280x960 без смуг, а робочий стіл лишається 1920x1080. Відеокарта тримає рідні " + sc[0].Hz.ToString("0") + " Гц монітора."); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, box));
            }
        }

        // ---------------------------------------------------------------- driver
        readonly Drv.Parts parts = new Drv.Parts();
        bool studio, drvWindow, drvTweaks = true, drvAll;
        volatile string job = ""; double jobPart = -1; CancellationTokenSource jobStop; public bool Installing;

        async Task DriverJob(string what, Action act, string done)
        {
            if (job != "") { Say("Зачекай, поки закінчиться поточна дія."); return; }
            job = what; jobPart = -1; await Go("Драйвер");
            string end = done;
            try { await Task.Run(act); }
            catch (OperationCanceledException) { end = "Завантаження зупинено. Наступного разу воно продовжиться з того ж місця."; }
            catch (Exception e) { end = "Не вийшло: " + e.Message; Engine.Log("ERROR driver " + e); }
            finally { job = ""; jobStop = null; Installing = false; }
            if (nav["Драйвер"].IsChecked == true) await Go("Драйвер");
            Say(end);
        }
        async Task InstallDriver(string version, string file, DrvItem d)
        {
            if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2."); return; }
            var list = new List<string> { "драйвер" }; if (parts.Panel) list.Add("панель керування"); if (parts.Audio) list.Add("звук через HDMI"); if (parts.PhysX) list.Add("PhysX"); if (parts.App) list.Add("NVIDIA App");
            if (Msg.Show(this, "Встановити " + version + "?\n\nЧастини: " + string.Join(", ", list) + ".\nЦе звичайне чисте встановлення NVIDIA, воно скине налаштування панелі NVIDIA" + (drvTweaks ? ", після нього програма ввімкне свої твіки NVIDIA" : "") + ". Повне очищення залишків є лише у встановленні до входу.\nЕкран може кілька разів погаснути. Закрий ігри й збережи роботу.\n\nПродовжуючи, ти приймаєш ліцензію NVIDIA.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            await DriverJob("Готую…", () =>
            {
                if (d != null && !File.Exists(file))
                {
                    jobStop = new CancellationTokenSource(); var w = Stopwatch.StartNew(); long first = -1;
                    Drv.Download(d.Url, file, jobStop.Token, (h, t) => { if (first < 0) first = h; jobPart = (double)h / t; job = "Завантажую " + version + ": " + Mb(h) + " з " + Mb(t) + ", " + ((h - first) / 1048576.0 / Math.Max(0.5, w.Elapsed.TotalSeconds)).ToString("0") + " МБ/с"; });
                    jobStop = null; jobPart = -1;
                }
                Installing = true; Drv.Install(file, parts, drvWindow, drvTweaks, s => job = s);
                Dispatcher.Invoke(new Action(NeedReboot));
            }, "Готово, драйвер " + version + " встановлено. Перезавантаж ПК.");
        }

        async Task<UIElement> DriverNvidia()
        {
            string gpu = null, ver = null; await Task.Run(() => { gpu = Drv.Gpu(); ver = Drv.Installed(); });
            var p = Head("Драйвер", "Офіційні драйвери NVIDIA з їхнього сайту. Перед встановленням програма перевіряє підпис і ставить лише вибрані частини.");
            DrvTabs(p); if (gpu == null) { p.Children.Add(Text("Відеокарти NVIDIA не знайдено.", 15, "Muted")); return p; }
            var cur = Two("NVIDIA " + gpu, "Встановлений драйвер"); cur.Margin = new Thickness(0); p.Children.Add(Row(null, cur, Text(ver ?? "немає", 19, ver == null ? "Warn" : "Ink")));

            var bar = new ProgressBar { Height = 8, Maximum = 1, Foreground = B("Accent"), Background = B("Bg2"), BorderThickness = new Thickness(0), Margin = new Thickness(0, 10, 0, 0) }; var msg = Text("", 15, "Ink");
            if (job != "")
            {
                var box = new StackPanel { Margin = new Thickness(0, 12, 0, 12) }; box.Children.Add(msg); box.Children.Add(bar);
                var stop = Btn("Зупинити", false, () => { var s = jobStop; if (s != null) s.Cancel(); return Task.FromResult(0); }); stop.Margin = new Thickness(0, 12, 0, 0); box.Children.Add(stop);
                Action show = () => { msg.Text = job; bar.IsIndeterminate = jobPart < 0; if (jobPart >= 0) bar.Value = jobPart; stop.Visibility = jobStop == null ? Visibility.Collapsed : Visibility.Visible; };
                show(); p.Tag = show; var c = Card(box); c.Margin = new Thickness(0, 14, 0, 0); p.Children.Add(c); return p;
            }

            await SetupPart(p);
            await ClockPart(p);
            p.Children.Add(H("Що встановити"));
            Action<string, string, bool, Action<bool>> opt = (t, s, on, set) =>
            {
                var sw = new CheckBox { IsChecked = on }; sw.Click += (a, b) => set(sw.IsChecked == true); System.Windows.Automation.AutomationProperties.SetName(sw, t); p.Children.Add(Row(sw, Two(t, s), null));
            };
            opt("Панель керування NVIDIA", "Налаштування екрана й ігор", parts.Panel, v => parts.Panel = v);
            opt("Звук через HDMI і DisplayPort", "Потрібен, лише якщо звук іде через монітор", parts.Audio, v => parts.Audio = v);
            opt("PhysX", "Потрібен деяким старим іграм", parts.PhysX, v => parts.PhysX = v);
            opt("NVIDIA App", "Оверлей, запис і фонові служби. Для FPS не потрібна", parts.App, v => parts.App = v);
            opt("Увімкнути твіки після встановлення", "Профіль CS2, MSI, прив'язка до ядра, без телеметрії, без заміни драйвера через Windows Update", drvTweaks, v => drvTweaks = v);
            OrdinaryPart(p, opt);

            p.Children.Add(H("Версії"));
            var line = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; var list = new StackPanel(); Func<Task> load = null;
            foreach (var x in new[] { false, true })
            {
                var st = x; var r = new RadioButton { Content = st ? "Studio" : "Game Ready", GroupName = "drv", Style = (Style)root.FindResource("Chip"), IsChecked = studio == st };
                r.Click += async (a, b) => { studio = st; await load(); }; line.Children.Add(r);
            }
            var pick = Btn("Вибрати файл…", false, async () =>
            {
                var d = new OpenFileDialog { Filter = "Драйвер NVIDIA (*.exe)|*.exe" }; if (d.ShowDialog(this) != true) return;
                await DriverStart(Path.GetFileNameWithoutExtension(d.FileName), d.FileName, null);
            });
            pick.Margin = new Thickness(14, 0, 0, 0); line.Children.Add(pick); p.Children.Add(line); p.Children.Add(list);
            Action<List<DrvItem>> fill = null;
            fill = items =>
            {
                list.Children.Clear();
                foreach (var x in items.Take(drvAll ? items.Count : 15))
                {
                    var d = x; var file = Drv.FileFor(d); bool have = File.Exists(file); var right = new WrapPanel();
                    if (have)
                    {
                        var del = Btn("Видалити файл", false, async () => { if (await Work("Видаляю…", () => File.Delete(file), "Завантажений файл " + d.Version + " видалено.")) fill(items); }); del.Margin = new Thickness(0, 0, 10, 0); right.Children.Add(del);
                    }
                    right.Children.Add(Btn(d.Version == ver ? "Перевстановити" : "Встановити", d == items[0], () => DriverStart(d.Version, file, d)));
                    var two = Two(d.Version + (d == items[0] ? ", найновіший" : ""), d.Date + ", " + d.Size.Replace("GB", "ГБ").Replace("MB", "МБ") + (d.Version == ver ? ", стоїть зараз" : "") + (have ? ", завантажено" : "")); two.Margin = new Thickness(0); list.Children.Add(Row(null, two, right));
                }
                Rated(list, items);
                Cards(list);
                if (!drvAll && items.Count > 15) { var m = Btn("Показати всі (" + items.Count + ")", false, () => { drvAll = true; fill(items); return Task.FromResult(0); }); m.Margin = new Thickness(0, 14, 0, 0); list.Children.Add(m); }
            };
            load = async () =>
            {
                bool st = studio; var got = Drv.Cached(st);
                if (got != null) fill(got); else { list.Children.Clear(); list.Children.Add(Text("Завантажую список із сайту NVIDIA, до 10 секунд…", 15, "Muted")); }
                if (!Drv.Stale(st)) return;
                try
                {
                    if (got == null) { got = await Task.Run(() => Drv.Fetch(gpu, st, 20)); if (st == studio) fill(got); }
                    var all = await Task.Run(() => Drv.Fetch(gpu, st, 100)); if (st == studio) fill(all);
                }
                catch (Exception e) { Engine.Log("driver list: " + e.Message); if (got == null && st == studio) { list.Children.Clear(); list.Children.Add(Text("Список не завантажився: " + e.Message, 15, "Warn")); } }
            };
            var bg = load(); return p;
        }

        // ---------------------------------------------------------------- cores
        async Task<UIElement> CoresPage()
        {
            int now = 0; List<string> games = null;
            await Task.Run(() =>
            {
                now = Cores.GameOnly ? 0 : Cores.Background();
                using (var k = Registry.LocalMachine.OpenSubKey(Ifeo)) games = k.GetSubKeyNames().Where(n => Engine.Same(Engine.Read("HKLM", Ifeo + "\\" + n + @"\PerfOptions", "CpuPriorityClass"), 3)).ToList();
            });
            if (!games.Contains("cs2.exe", StringComparer.OrdinalIgnoreCase)) games.Insert(0, "cs2.exe");
            var p = Head("Резерв ядер", "Поки йде гра, Windows і всі інші програми працюють лише на перших ядрах, а гра має всі. Коли гра закривається, резерв знімається сам.");
            if (!Cores.Possible) { p.Children.Add(Text("Потрібен процесор щонайменше на 6 ядер.", 15, "Muted")); return p; }
            var chips = new WrapPanel();
            foreach (var x in new[] { 0, 2, 3, 4, 6 }.Where(v => v < Hw.Cores))
            {
                int n = x; var r = new RadioButton { Content = n == 0 ? "Вимкнено" : n.ToString(), GroupName = "cores", Style = (Style)root.FindResource("Chip"), IsChecked = now == n };
                r.Click += async (a, b) =>
                {
                    bool ok = await Work("Змінюю…", () => { if (n == 0) { Safety.Before("резерв ядер"); Cores.Off(); } else Cores.On(n, games); Journal.Add("Ядра", "Резерв ядер", (now == 0 ? "вимкнено" : "фон на " + now + " ядрах") + " → " + (n == 0 ? "вимкнено" : "фон на " + n + " ядрах"), 2, null); }, ""); await Go("Ядра");
                    if (ok) Say(n == 0 ? "Резерв вимкнено." : "Для фону лишаються ядра 0-" + (n - 1) + ". Діє під час гри, перезавантаження не треба.");
                };
                chips.Children.Add(r);
            }
            var t = Two("Скільки ядер лишити для фону", "Почни з 4. Замало ядер для фону дасть ривки звуку, Discord і запису."); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, chips));
            var live = Text("", 15, "Ink"); var lt = Two("Стан зараз", null); lt.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, lt, live));
            var gt = Two("Для яких ігор", string.Join(", ", now > 0 ? Cores.Games() : games) + "\nСписок береться з розділу «Ігри». Якщо зміниш його, вибери кількість ядер ще раз."); gt.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, gt, null));
            Action show = () => { ulong m = CpuSets.Reserved(); var l = Enumerable.Range(0, Hw.Cores).Where(c => (m >> (c * Hw.PerCore) & 1) != 0).ToList(); live.Text = l.Count > 0 ? "для гри тримаються ядра " + l.First() + "-" + l.Last() : now > 0 ? "чекає на гру" : "вимкнено"; };
            show(); p.Tag = show; await GameCorePart(p);
            var note = Text("Допомагає, якщо під час гри працюють браузер, Discord чи запис. На чистій системі різниці може не бути, тому порівняй у бенчмарку. Якщо античит не дозволить доступ до гри, резерв просто не ввімкнеться.", 14, "Muted"); note.Margin = new Thickness(2, 14, 0, 0); note.MaxWidth = 820; note.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(note);
            return p;
        }

        // ---------------------------------------------------------------- latency
        Task<UIElement> Latency()
        {
            var p = Head("Тести затримки", "Триває близько 30 секунд. Закрий ігри й рухай мишкою під час тесту. Для порівняння запускай його в однакових умовах до і після змін.");
            var res = new StackPanel();
            var b = Btn("Запустити тести", true, async () =>
            {
                page.IsEnabled = false; res.Children.Clear(); var old = Lat.Last(); var r = new LatResult { At = DateTime.Now.ToString("dd.MM HH:mm") };
                Func<double, double, string, string> was = (v, o, unit) => old == null || o <= 0 ? "" : ". Минулого разу (" + old.At + "): " + o.ToString("0.0") + unit;
                Action<string, string, string, string> add = (t, s, v, col) => { var two = Two(t, s); two.Margin = new Thickness(0, 0, 16, 0); res.Children.Add(Row(null, two, Text(v, 19, col))); };
                try
                {
                    Say("Записую затримки драйверів, 15 секунд. Рухай мишкою…"); var d = await Task.Run(() => Lat.Drivers(15)); r.DpcMax = d[0].Max; r.DpcWorst = d[0].Name;
                    Say("Шукаю паузи на кожному ядрі…"); var st = await Task.Run(() => Lat.Stalls(1000)); r.Stall = st.Max();
                    Say("Точність таймера й пам'ять…"); await Task.Run(() => { var s = Lat.Sleep1(800); r.SleepAvg = s[0]; r.SleepMax = s[1]; r.Ram = Lat.Memory(128 << 20); r.L3 = Lat.Memory(8 << 20); });
                    res.Children.Add(H("Підсумок"));
                    add("Найдовша затримка драйвера", r.DpcWorst + ". До 200 мкс добре, понад 500 вже можливі ривки" + was(r.DpcMax, old == null ? 0 : old.DpcMax, " мкс"), r.DpcMax.ToString("0") + " мкс", r.DpcMax < 200 ? "Good" : r.DpcMax < 500 ? "Ink" : "Warn");
                    add("Найдовша пауза ядра", "Скільки програма чекала, поки ядро займалось іншим" + was(r.Stall, old == null ? 0 : old.Stall, " мкс"), r.Stall.ToString("0") + " мкс", "Ink");
                    add("Точність таймера", "Пауза на 1 мс триває насправді стільки. Найгірше " + r.SleepMax.ToString("0.00") + " мс" + was(r.SleepAvg, old == null ? 0 : old.SleepAvg, " мс"), r.SleepAvg.ToString("0.00") + " мс", r.SleepAvg < 2.1 ? "Good" : "Warn");
                    add("Затримка пам'яті", "Менше краще. Показує, чи дали щось таймінги й частота RAM" + was(r.Ram, old == null ? 0 : old.Ram, " нс"), r.Ram.ToString("0.0") + " нс", "Ink");
                    add("Затримка кешу L3", "Залежить від частоти процесора" + was(r.L3, old == null ? 0 : old.L3, " нс"), r.L3.ToString("0.0") + " нс", "Ink");
                    res.Children.Add(H("Драйвери"));
                    foreach (var x in d.Take(8)) add(x.Name, x.Count + " викликів, у середньому " + (x.Sum / x.Count).ToString("0.0") + " мкс, навантаження одного ядра " + (x.Sum / 15e6 * 100).ToString("0.00") + "%", x.Max.ToString("0") + " мкс", x.Max < 500 ? "Ink" : "Warn");
                    res.Children.Add(H("Паузи ядер"));
                    for (int c = 0; c < st.Length; c++) add("Ядро " + c, null, st[c].ToString("0") + " мкс", "Ink");
                    Cards(res); Lat.Save(r); History.Add(FromLatency(r)); Say("Тести завершено.");
                }
                catch (Exception e) { Say("Не вийшло: " + e.Message); Engine.Log("latency " + e); }
                finally { page.IsEnabled = true; }
            });
            b.Margin = new Thickness(0, 4, 0, 0); p.Children.Add(b); p.Children.Add(res); return Task.FromResult<UIElement>(p);
        }

        // ---------------------------------------------------------------- internet
        Task<UIElement> NetTests()
        {
            var p = Head("Мережа", "Перевіряє шлях до роутера й інтернету, швидкість, пінг під навантаженням, сервери CS2 і DNS. Триває близько 25 секунд і на швидкому каналі може витратити кілька сотень мегабайтів.");
            NetTabs(p); var res = new StackPanel(); Action<string, string, string, string> add = (t, s, v, col) => { var two = Two(t, s); two.Margin = new Thickness(0, 0, 16, 0); res.Children.Add(Row(null, two, Text(v, 19, col))); };
            Func<PingStat, string> det = x => x.Ok ? "коливання " + x.Jitter.ToString("0.0") + " мс, найгірший " + x.Max + " мс, втрати " + x.Loss.ToString("0.#") + "%" : "сервер не відповідає";
            Func<PingStat, string> ms = x => x.Ok ? x.Avg.ToString("0.0") + " мс" : "немає";
            PingStat idle = null;
            Func<Task> ping = async () =>
            {
                Say("Перевіряю шлях до роутера й інтернету…"); var gw = await Task.Run(() => Net.Gateway()); var nic = Net.MainNic();
                var g = gw == null ? Task.FromResult(new PingStat()) : Net.Ping(gw, 60, 60, null); var c = Net.Ping("1.1.1.1", 60, 60, null); var q = Net.Ping("8.8.8.8", 60, 60, null); await Task.WhenAll(g, c, q); idle = c.Result;
                res.Children.Add(H("Якість з'єднання"));
                if (nic != null) add(nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Кабель", nic.Description, (nic.Speed / 1e6).ToString("0") + " Мбіт/с", nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Warn" : "Ink");
                add("Роутер", det(g.Result), ms(g.Result), g.Result.Ok && g.Result.Avg < 2 && g.Result.Loss == 0 ? "Good" : "Warn"); add("Cloudflare", det(c.Result), ms(c.Result), c.Result.Loss == 0 ? "Ink" : "Warn"); add("Google", det(q.Result), ms(q.Result), q.Result.Loss == 0 ? "Ink" : "Warn");
            };
            Func<Task> speed = async () =>
            {
                if (idle == null) idle = await Net.Ping("1.1.1.1", 20, 60, null);
                Say("Міряю швидкість завантаження…"); var d = await Net.Load(false, 4); Say("Міряю швидкість віддачі…"); var up = await Net.Load(true, 4); History.Add(new BenchRec { Kind = "Інтернет", Sec = 10, M = new List<Metric> { new Metric { N = "Пінг під навантаженням", V = Math.Max(d.Loaded.Avg, up.Loaded.Avg), U = "мс", B = -1, T = "До Cloudflare, коли канал зайнятий" }, new Metric { N = "Пінг у спокої", V = idle.Avg, U = "мс", B = -1, T = "До Cloudflare" }, new Metric { N = "Завантаження", V = d.Mbps, U = "Мбіт/с", B = 1, T = "Швидкість завантаження" }, new Metric { N = "Віддача", V = up.Mbps, U = "Мбіт/с", B = 1, T = "Швидкість віддачі" } } });
                res.Children.Add(H("Швидкість")); add("Завантаження", "Пінг під навантаженням: " + ms(d.Loaded), d.Mbps.ToString("0") + " Мбіт/с", "Ink"); add("Віддача", "Пінг під навантаженням: " + ms(up.Loaded), up.Mbps.ToString("0") + " Мбіт/с", "Ink");
                bool both = idle.Ok && d.Loaded.Ok && up.Loaded.Ok; double ex = both ? Math.Max(0, Math.Max(d.Loaded.Avg, up.Loaded.Avg) - idle.Avg) : 0; var gr = both ? Net.Grade(ex) : "немає даних";
                add("Пінг, коли інтернет зайнятий", both ? "Росте на " + ex.ToString("0") + " мс. Якщо оцінка C або D, увімкни в роутері QoS або SQM: тоді чуже завантаження не псуватиме гру" : "Сервер не відповів під навантаженням", gr, !both || gr == "C" || gr == "D" ? "Warn" : "Good");
            };
            Func<Task> cs = async () =>
            {
                Say("Перевіряю сервери CS2…"); var l = await Net.Cs2Regions(); res.Children.Add(H("Сервери CS2"));
                foreach (var x in l.Take(8)) add(x.Name, det(x.P), ms(x.P), x.P.Avg < 50 && x.P.Loss == 0 ? "Good" : x.P.Loss > 0 ? "Warn" : "Ink"); if (l.Count == 0) res.Children.Add(Text("Сервери Valve не відповіли.", 15, "Warn"));
            };
            Func<Task> dns = async () =>
            {
                Say("Порівнюю DNS…"); var sys = Net.SystemDns(); res.Children.Add(H("DNS"));
                foreach (var x in new[] { new[] { "Твій зараз", sys }, new[] { "Cloudflare", "1.1.1.1" }, new[] { "Google", "8.8.8.8" }, new[] { "Quad9", "9.9.9.9" } })
                { if (x[1] == null) continue; double v = await Task.Run(() => Net.Dns(x[1])); add(x[0], x[1], v < 0 ? "немає" : v.ToString("0.0") + " мс", "Ink"); }
                var n = Text("DNS впливає на відкриття сайтів, а на пінг у грі ні.", 14, "Muted"); n.Margin = new Thickness(2, 10, 0, 0); res.Children.Add(n);
            };
            Func<Func<Task>[], Task> run = async fs =>
            {
                page.IsEnabled = false; res.Children.Clear(); idle = null; var bad = new List<string>();
                foreach (var f in fs) try { await f(); } catch (Exception e) { bad.Add(e.Message); Engine.Log("network " + e); }
                Cards(res); page.IsEnabled = true; Say(bad.Count == 0 ? "Перевірку завершено." : "Частина тестів не вийшла: " + string.Join("; ", bad));
            };
            var w = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            w.Children.Add(Btn("Перевірити все", true, () => run(new[] { ping, speed, cs, dns }))); w.Children.Add(Btn("Якість", false, () => run(new[] { ping }))); w.Children.Add(Btn("Швидкість", false, () => run(new[] { speed }))); w.Children.Add(Btn("Сервери CS2", false, () => run(new[] { cs }))); w.Children.Add(Btn("DNS", false, () => run(new[] { dns })));
            foreach (Button x in w.Children) x.Margin = new Thickness(0, 0, 10, 0);
            p.Children.Add(w); p.Children.Add(res); return Task.FromResult<UIElement>(p);
        }
    }
}