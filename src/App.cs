// Sharix Optimization - window and pages.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("Sharix Optimization")]
[assembly: AssemblyProduct("Sharix Optimization")]
[assembly: AssemblyVersion("1.13.0.0")]

namespace Sharix
{
    public partial class Shell : Window
    {
        readonly Grid root;
        readonly ContentControl page;
        readonly TextBlock status;
        readonly Button reboot;
        readonly List<Tweak> tweaks = Catalog.Build();
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly Dictionary<string, Func<Task<UIElement>>> pages = new Dictionary<string, Func<Task<UIElement>>>();
        readonly Dictionary<string, RadioButton> nav = new Dictionary<string, RadioButton>();
        readonly Dictionary<string, Border> badge = new Dictionary<string, Border>();
        readonly List<string> icons = new List<string>();
        Action onTick;
        int navSeq; bool navQuiet;

        public Shell()
        {
            Title = "Sharix Optimization"; Width = 1320; Height = 860; MinWidth = 1080; MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml")) root = (Grid)XamlReader.Load(s);
            SafetySetup(); Content = root; Background = root.Background;
            page = (ContentControl)root.FindName("Page"); status = (TextBlock)root.FindName("Status"); reboot = (Button)root.FindName("Reboot");
            ((Button)root.FindName("Renew")).Click += (a, b) => Restart();
            reboot.Click += (a, b) =>
            {
                if (Msg.Show(this, "Перезавантажити ПК зараз? Збережи відкриті файли.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    Engine.Run("shutdown.exe", "/r /t 3", false);
            };
            Action<string, string, Func<Task<UIElement>>> add = (n, icon, f) => { pages[n] = f; icons.Add(icon); };
            add("Огляд", "\uE80F", Overview); add("Твіки", "\uE90F", Tweaks); add("Профілі", "\uE7FC", ProfilesPage); add("Ігри", "\uE768", Games); add(VideoPage, "\uE790", VideoView); add(AdvicePage, "\uE82F", AdviceView); add("Драйвер", "\uE7F4", Driver); add("Живлення", "\uE945", PowerPage);
            add("Ядра", "\uE9E9", CoresPage); add("Пристрої", "\uE950", Devices); add(PeriPage, "\uE962", PeriView); add("Процеси", "\uE9F9", ProcessPage); add("Бенчмарк", "\uE9D9", BenchPage); add("Тести", "\uE916", Latency); add("Стрес-тест", "\uEC4A", StressPage); add("Мережа", "\uE774", Network); add("Автозапуск", "\uE7E8", Startup);
            add("Програми", "\uE71D", Programs); add("Очищення", "\uE74D", Clean); add("Виправлення", "\uE777", RepairPage); add("FACEIT", "\uEA18", FaceitPage); add("Диски", "\uEDA2", DisksPage); add("Стабільність", "\uE95E", Stability); add("Журнал", "\uE81C", JournalView); add("Рейтинг", "\uE734", RatingPage);
            var bar = (StackPanel)root.FindName("Nav");
            foreach (var name in pages.Keys)
            {
                var n = name;
                var line = new DockPanel();
                badge[n] = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Bold } };
                DockPanel.SetDock(badge[n], Dock.Right); line.Children.Add(badge[n]);
                line.Children.Add(new TextBlock { Text = n });
                var r = new RadioButton { Content = line, Tag = icons[nav.Count], ToolTip = n, GroupName = "nav", Style = (Style)root.FindResource("Nav") };
                System.Windows.Automation.AutomationProperties.SetName(r, n);
                r.Checked += async (a, b) => { if (!navQuiet) await Go(n); };
                nav[n] = r; bar.Children.Add(r);
            }
            var side = (Border)root.FindName("Side");
            ((Button)root.FindName("Fold")).Click += (a, b) =>
            {
                bool shut = side.Width > 100; side.Width = shut ? 63 : 226;
                ((TextBlock)root.FindName("FoldText")).Text = shut ? "" : "Згорнути меню";
            };
            ((ContentControl)root.FindName("Brand")).Content = new Mech("Sharix Optimization", 19, Brushes.White, B("Accent"), 7);
            ((TextBlock)root.FindName("Sub")).Text = Environment.MachineName + ", " + Environment.UserName;
            var full = (Button)root.FindName("Full");
            // no Windows title bar: the header is the drag area, the buttons are part of the design
            var chrome = new System.Windows.Shell.WindowChrome { CaptionHeight = 74, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false };
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);
            var max = (Button)root.FindName("Max"); var min = (Button)root.FindName("Min"); var quit = (Button)root.FindName("Quit");
            foreach (var x in new[] { full, min, max, quit, (Button)root.FindName("Fold") })
            {
                System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(x, true);
                if (x.Name != "Fold") System.Windows.Automation.AutomationProperties.SetName(x, (string)x.ToolTip);
            }
            min.Click += (a, b) => WindowState = WindowState.Minimized; quit.Click += (a, b) => Close();
            max.Click += (a, b) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            StateChanged += (a, b) =>
            {
                bool big = WindowState == WindowState.Maximized; max.Content = big ? "\uE923" : "\uE922"; max.ToolTip = big ? "Відновити розмір" : "Розгорнути";
                // a maximized window sticks out past the screen by its resize border
                root.Margin = big && WindowStyle != WindowStyle.None ? new Thickness(8) : new Thickness(0);
            };
            Action<bool> screen = on =>
            {
                System.Windows.Shell.WindowChrome.SetWindowChrome(this, on ? null : chrome); max.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                WindowState = WindowState.Normal; WindowStyle = on ? WindowStyle.None : WindowStyle.SingleBorderWindow; ResizeMode = on ? ResizeMode.NoResize : ResizeMode.CanResize;
                if (on) WindowState = WindowState.Maximized;
                full.Content = on ? "\uE73F" : "\uE740"; full.ToolTip = on ? "Вийти з повного екрана" : "На весь екран";
            };
            full.Click += (a, b) => screen(WindowStyle != WindowStyle.None);
            KeyDown += (a, b) => { if (b.Key == System.Windows.Input.Key.Escape && tuning) tuneStop = true; else if (b.Key == System.Windows.Input.Key.Escape && WindowStyle == WindowStyle.None) screen(false); };
            tick.Tick += (a, b) => { if (onTick != null && WindowState != WindowState.Minimized) onTick(); };
            SourceInitialized += (a, b) => { int on = 1; Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, 4); };
            Closing += (a, b) => { if (Installing) { b.Cancel = true; Say("Зачекай, поки закінчиться поточна дія, а потім закривай програму."); } else { ClockClosing(); SetClosing(); CoreTest.Quit(); FastAlt.Quit(); } };
            Say("Кожна зміна зберігає старе значення, тож її можна вимкнути назад.");
        }

        public void Start() { tick.Start(); nav["Огляд"].IsChecked = true; Recover(); }
        async void Recover()
        {
            try { await Task.Run(() => Journal.Read()); if (await Task.Run(() => Tune.Recover())) { NeedReboot(); Say("Минулий автопідбір ядер перервався. Початкове ядро повернуто, перезавантаж ПК."); } if (await Task.Run(() => Clock.Recover())) Say("Минуле порівняння частот перервалось. Частоту відеокарти повернуто."); int cs = await Task.Run(() => Cs2Guard.Recover()); if (cs > 0) Say(cs == 1 ? "Минулий автотест CS2 перервався. Налаштування повернуто, як були." : "Минулий автотест CS2 перервався. Закрий CS2 і відкрий «Бенчмарк», щоб повернути ліміт FPS."); }
            catch (Exception e) { Engine.Log("recover: " + e.Message); }
            try { await CoreRecover(); } catch (Exception e) { Engine.Log("core recover: " + e); }
            try { await SetupRecover(); } catch (Exception e) { Engine.Log("driver setup recover: " + e); }
        }
        public IEnumerable<string> PageNames { get { return pages.Keys; } }

        public async Task Go(string name)
        {
            int seq = ++navSeq;
            onTick = null;
            navQuiet = true; nav[name].IsChecked = true; navQuiet = false;
            page.Content = Text("Читаю стан системи…", 15, "Muted");
            UIElement el;
            try { el = await pages[name](); }
            catch (Exception e) { el = Text("Не вдалося відкрити розділ: " + e.Message, 15, "Warn"); Engine.Log("page " + name + ": " + e); }
            if (seq != navSeq) return;
            var sp = el as StackPanel; if (sp != null) { if (name != "Журнал" && job == "") { var jl = JournalLink(name); if (jl != null) sp.Children.Add(jl); } Cards(sp); }
            page.Content = el;
            onTick = ((FrameworkElement)el).Tag as Action;        // only the page that is really shown may tick
            ((ScrollViewer)root.FindName("Scroll")).ScrollToTop();
        }

        // ---------------------------------------------------------------- helpers
        Brush B(string key) { return (Brush)root.FindResource(key); }
        void Say(string s) { status.Text = s; }
        TextBlock Text(string s, double size, string brush)
        { return new TextBlock { Text = s, FontSize = size, Foreground = B(brush), TextWrapping = TextWrapping.Wrap }; }
        UIElement H(string s) { return new Mech(s, 17, B("Ink")) { Margin = new Thickness(2, 24, 0, 8) }; }
        void Badge(string name, string s, string brush)
        {
            var b = badge[name]; var t = (TextBlock)b.Child; b.Visibility = string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible;
            t.Text = s; t.Foreground = B(brush); b.Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x0F, 0x10));
        }
        Border Card(UIElement child)
        { return new Border { Child = child, Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x14, 0x13, 0x14)), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 6, 20, 6) }; }
        // puts every run of list rows into one rounded card
        void Cards(StackPanel p)
        {
            var all = p.Children.Cast<UIElement>().ToList(); p.Children.Clear();
            StackPanel run = null;
            foreach (var x in all)
            {
                var row = x as Border;
                if (row == null || !Equals(row.Tag, "row")) { run = null; p.Children.Add(x); continue; }
                if (run == null) { run = new StackPanel(); p.Children.Add(Card(run)); }
                else ((Border)run.Children[run.Children.Count - 1]).BorderThickness = new Thickness(0, 0, 0, 1);
                row.BorderThickness = new Thickness(0); run.Children.Add(row);
            }
        }
        Button Btn(string s, bool primary, Func<Task> act)
        {
            var b = new Button { Content = s, HorizontalAlignment = HorizontalAlignment.Left };
            if (primary) b.Style = (Style)root.FindResource("Primary");
            b.Click += async (a, e) => await act();
            return b;
        }
        StackPanel Head(string title, string text)
        {
            var p = new StackPanel();
            p.Children.Add(new Mech(title, 28, B("Ink")));
            var d = Text(text, 15, "Muted"); d.Margin = new Thickness(0, 6, 0, 10); d.MaxWidth = 760; d.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(d);
            return p;
        }
        Border Row(UIElement left, UIElement mid, UIElement right)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var all = new[] { left, mid, right };
            for (int i = 0; i < 3; i++)
                if (all[i] != null)
                {
                    Grid.SetColumn(all[i], i); g.Children.Add(all[i]);
                    ((FrameworkElement)all[i]).VerticalAlignment = VerticalAlignment.Center;
                }
            return new Border { Child = g, BorderBrush = B("Line"), Tag = "row", Padding = new Thickness(0, 12, 0, 12) };
        }
        StackPanel Two(string title, string sub)
        {
            var p = new StackPanel { Margin = new Thickness(16, 0, 16, 0) };
            p.Children.Add(Text(title, 15, "Ink"));
            if (!string.IsNullOrEmpty(sub)) { var s = Text(sub, 13, "Muted"); s.Margin = new Thickness(0, 3, 0, 0); p.Children.Add(s); }
            return p;
        }
        void NeedReboot() { reboot.Visibility = Visibility.Visible; }

        async Task<bool> Work(string msg, Action act, string done)
        {
            page.IsEnabled = false; Say(msg);
            try { await Task.Run(act); Say(done); return true; }
            catch (Exception e) { var hint = Help.Hint(e.Message); Say("Не вийшло: " + e.Message.TrimEnd('.') + "." + (hint == "" ? "" : " " + hint)); Engine.Log("ERROR " + e); return false; }
            finally { page.IsEnabled = true; }
        }

        // ---------------------------------------------------------------- overview
        async Task<UIElement> Overview()
        {
            List<Tweak> rec = null, todo = null; List<Dev> devs = null;
            await Task.Run(() =>
            {
                Hw.Load();
                rec = tweaks.Where(t => t.Recommended && Engine.State(t) >= 0).ToList();
                todo = rec.Where(t => Engine.State(t) != 2).ToList();
                devs = Dev.Scan();
            });
            var p = new StackPanel();
            p.Children.Add(new Mech("Огляд", 28, B("Ink")) { Margin = new Thickness(0, 0, 0, 8) });
            double part = rec.Count == 0 ? 1 : (double)(rec.Count - todo.Count) / rec.Count;
            Badge("Твіки", todo.Count == 0 ? "" : (part * 100).ToString("0") + "%", "Warn");
            var top = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 16) };
            var ring = new Grid { Width = 178, Height = 178, HorizontalAlignment = HorizontalAlignment.Center };
            ring.Children.Add(new Ring(part));
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var pct = new Mech((part * 100).ToString("0") + "%", 30, B("Ink")) { HorizontalAlignment = HorizontalAlignment.Center }; mid.Children.Add(pct);
            var cap = Text("увімкнено", 13, "Muted"); cap.HorizontalAlignment = HorizontalAlignment.Center; mid.Children.Add(cap);
            ring.Children.Add(mid); top.Children.Add(ring);
            var sum = Text(todo.Count == 0 ? "Усі рекомендовані твіки ввімкнено" : (rec.Count - todo.Count) + " з " + rec.Count + " рекомендованих твіків увімкнено", 16, "Ink");
            sum.HorizontalAlignment = HorizontalAlignment.Center; sum.Margin = new Thickness(0, 14, 0, 0); top.Children.Add(sum);
            if (todo.Count > 0)
            {
                var left = Text("Лишилось: " + string.Join("; ", todo.Take(4).Select(t => t.Title)) + (todo.Count > 4 ? " та інші" : ""), 14, "Muted");
                left.TextAlignment = TextAlignment.Center; left.MaxWidth = 640; left.Margin = new Thickness(0, 6, 0, 0); top.Children.Add(left);
            }
            if (todo.Count > 0)
            {
                var b = Btn("Оптимізувати", true, async () =>
                {
                    if (Msg.Show(this, "Буде ввімкнено:\n\n• " + string.Join("\n• ", todo.Select(t => t.Title)) + "\n\nСтарі значення збережуться. Продовжити?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    var bad = new List<string>();
                    bool ran = await Work("Застосовую…", () => { using (Safety.Once("оптимізація")) foreach (var t in todo) try { Engine.Apply(t); } catch (Exception e) { bad.Add(t.Title + " (" + e.Message + ")"); Engine.Log("ERROR " + t.Id + " " + e); } }, "");
                    if (!ran) return; if (todo.Any(t => t.Reboot)) NeedReboot();
                    await Go("Огляд");
                    Say(bad.Count == 0 ? "Готово. Частина змін запрацює після перезавантаження." : "Не вдалося: " + string.Join("; ", bad));
                });
                b.FontSize = 17; b.Padding = new Thickness(26, 14, 26, 14); b.HorizontalAlignment = HorizontalAlignment.Center; b.Margin = new Thickness(0, 16, 0, 0);
                top.Children.Add(b);
            }
            p.Children.Add(Card(top));

            // live core map: load, interrupt time, pinned devices
            p.Children.Add(H("Ядра процесора зараз"));
            var map = new UniformGrid { Rows = Hw.Cores > 12 ? 2 : 1 };
            var load = new Border[Hw.Cores]; var irq = new Border[Hw.Cores]; var lab = new TextBlock[Hw.Cores];
            const double H0 = 120;
            for (int c = 0; c < Hw.Cores; c++)
            {
                var col = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
                var box = new Grid { Height = H0 }; box.Children.Add(new Border { Background = B("Bg2"), CornerRadius = new CornerRadius(8) });
                load[c] = new Border { Background = new LinearGradientBrush(Color.FromRgb(0xFF, 0x2B, 0x36), Color.FromRgb(0x7A, 0x03, 0x0B), 90), CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Bottom, Height = 0 };
                irq[c] = new Border { Background = B("Warn"), CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Bottom, Height = 0 };
                lab[c] = Text("", 13, "Ink"); lab[c].Margin = new Thickness(8, 6, 0, 0);
                box.Children.Add(load[c]); box.Children.Add(irq[c]); box.Children.Add(lab[c]);
                col.Children.Add(box);
                var n = Text("Ядро " + c, 13, "Muted"); n.Margin = new Thickness(0, 6, 0, 0); col.Children.Add(n);
                foreach (var d in devs.Where(x => x.Core == c).GroupBy(x => x.Kind)) col.Children.Add(Text(d.Key.Split(':')[0], 13, "Warn"));
                map.Children.Add(col);
            }
            var mapBox = new StackPanel { Margin = new Thickness(0, 12, -8, 10) }; mapBox.Children.Add(map); p.Children.Add(Card(mapBox));
            var leg = Text("Червоне: навантаження. Жовте: переривання пристроїв (мишка, відео, мережа). Підпис під ядром показує, що до нього прив'язано.", 13, "Muted");
            leg.Margin = new Thickness(0, 10, 0, 0); mapBox.Children.Add(leg);
            var prev = Native.CpuTimes();
            Action live = () =>
            {
                var now = Native.CpuTimes(); if (now == null || prev == null) return;
                for (int c = 0; c < Hw.Cores; c++)
                {
                    double tot = 0, idle = 0, dpc = 0;
                    for (int i = c * Hw.PerCore; i < (c + 1) * Hw.PerCore; i++) { idle += now[i][0] - prev[i][0]; tot += now[i][1] - prev[i][1]; dpc += now[i][2] - prev[i][2]; }
                    if (tot <= 0) continue;
                    double u = Math.Max(0, Math.Min(1, 1 - idle / tot)), q = Math.Max(0, Math.Min(1, dpc / tot));
                    load[c].Height = u * H0; irq[c].Height = q * H0; lab[c].Text = (u * 100).ToString("0") + "%";
                }
                prev = now;
            };

            p.Tag = live;

            InstallPart(p); await UpdatePart(p); p.Children.Add(H("Цей ПК"));
            foreach (var f in Hw.Facts)
            {
                var k = Text(f[0], 14, "Muted"); k.Width = 130;
                p.Children.Add(Row(k, Text(f[1], 14, "Ink"), null));
            }
            return p;
        }

        // ---------------------------------------------------------------- tweaks
        async Task<UIElement> Tweaks()
        {
            var st = await Task.Run(() => tweaks.ToDictionary(t => t, t => Engine.State(t)));
            var p = Head("Твіки", "Вимикач показує справжній стан Windows, навіть якщо твік увімкнув хтось інший. Вимкнення повертає попереднє значення або стандартне для Windows.");
            BatchPart(p, st);
            foreach (var g in tweaks.GroupBy(t => t.Group))
            {
                p.Children.Add(H(g.Key));
                foreach (var x in g)
                {
                    var t = x;
                    var sw = new CheckBox { IsChecked = st[t] == 1 ? (bool?)null : st[t] == 2, IsEnabled = st[t] >= 0 };
                    System.Windows.Automation.AutomationProperties.SetName(sw, t.Title);
                    sw.Click += async (a, b) =>
                    {
                        bool on = st[t] != 2;
                        if (on && t.Risk == "care" && Msg.Show(this, t.Title + "\n\n" + t.Text + "\n\nПродовжити?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                        { sw.IsChecked = st[t] == 1 ? (bool?)null : false; return; }
                        bool ok = await Work(on ? "Вмикаю: " + t.Title : "Вимикаю: " + t.Title, () => { if (on) Engine.Apply(t); else Engine.Undo(t); },
                            t.Title + (on ? ": увімкнено." : ": вимкнено.") + (t.Reboot ? " Запрацює після перезавантаження." : ""));
                        st[t] = await Task.Run(() => Engine.State(t));
                        sw.IsChecked = st[t] == 1 ? (bool?)null : st[t] == 2;
                        if (ok && t.Reboot) NeedReboot();
                    };
                    string tag = st[t] < 0 ? "немає на цьому ПК" : st[t] == 1 ? "увімкнено частково" : t.Risk == "care" ? "послаблює захист" : t.Recommended ? "рекомендовано" : "";
                    p.Children.Add(Row(sw, Two(t.Title, t.Text), Text(tag, 13, st[t] == 1 || t.Risk == "care" ? "Warn" : "Muted")));
                }
            }
            await VbsPart(p); return p;
        }

        // ---------------------------------------------------------------- devices
        async Task<UIElement> Devices()
        {
            var devs = await Task.Run(() => Dev.Scan());
            var p = Head("Переривання пристроїв", "Окреме ядро кожному пристрою не потрібне. Сенс є розвести відеокарту й USB із мишкою, а мережу і звук лишити на «Авто». Результат перевіряй у бенчмарку: на частині ПК «Авто» всюди швидше.");
            var refresh = new List<Action>();
            Button save = null;
            Action upd = () => { save.IsEnabled = devs.Any(d => d.Changed); };
            foreach (var x in devs)
            {
                var d = x;
                var chips = new WrapPanel();
                var list = new List<RadioButton>();
                for (int c = -1; c < Hw.Cores; c++)
                {
                    int cc = c;
                    var r = new RadioButton { Content = c < 0 ? "Авто" : c.ToString(), GroupName = d.Id, Style = (Style)root.FindResource("Chip"), IsChecked = d.NewCore == c };
                    r.Click += (a, b) => { d.NewCore = cc; upd(); };
                    list.Add(r); chips.Children.Add(r);
                }
                var hi = new CheckBox { Content = "Високий пріоритет", IsChecked = d.NewHigh, Margin = new Thickness(18, 0, 0, 0) };
                hi.Click += (a, b) => { d.NewHigh = hi.IsChecked == true; upd(); };
                refresh.Add(() => { list[d.NewCore + 1].IsChecked = true; hi.IsChecked = d.NewHigh; });
                var right = new StackPanel { Orientation = Orientation.Horizontal }; right.Children.Add(chips); right.Children.Add(hi);
                var name = Two(d.Kind, d.Name + (d.Msi ? ", MSI" : "")); name.Margin = new Thickness(0, 0, 16, 0);
                p.Children.Add(Row(null, name, right));
            }
            var btns = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) };
            save = Btn("Зберегти", true, async () =>
            {
                var ch = devs.Where(d => d.Changed).ToList();
                if (await Work("Записую…", () => { using (Safety.Once("прив'язка пристроїв")) foreach (var d in ch) Engine.Apply(d.ToTweak()); }, "Збережено. Запрацює після перезавантаження.")) NeedReboot();
                await Go("Пристрої");
            });
            var auto = Btn("Швидка розкладка", false, () =>
            {
                // GPU on core 1, USB controllers on the following cores; network and sound are too light to matter
                int next = 1;
                foreach (var d in devs)
                {
                    bool pin = Hw.Cores >= 6 && (d.Kind == "Відеокарта" || d.Kind.StartsWith("USB"));
                    d.NewCore = pin ? next : -1; if (pin) next = next + 1 >= Hw.Cores ? 1 : next + 1;
                    d.NewHigh = d.Kind == "Відеокарта";
                }
                foreach (var r in refresh) r();
                upd(); Say("Розкладку підібрано, але ще не збережено.");
                return Task.FromResult(0);
            });
            var undo = Btn("Повернути як було", false, async () =>
            {
                if (await Work("Повертаю…", () => { using (Safety.Once("прив'язка пристроїв")) foreach (var d in devs) { var t = d.ToTweak(); if (Engine.HasBackup(t.Id)) Engine.Undo(t); } }, "Повернуто початкові налаштування. Запрацює після перезавантаження.")) NeedReboot();
                await Go("Пристрої");
            });
            undo.IsEnabled = devs.Any(d => Engine.HasBackup(d.ToTweak().Id));
            save.Margin = auto.Margin = new Thickness(0, 0, 10, 0);
            var tune = Btn("Підібрати за затримками", false, () => AutoTune(devs)); tune.Margin = new Thickness(0, 0, 10, 0); tune.IsEnabled = Hw.Cores >= 4;
            btns.Children.Add(save); btns.Children.Add(tune); btns.Children.Add(auto); btns.Children.Add(undo);
            p.Children.Add(btns); upd(); if (tuneShown != null) p.Children.Add(tuneShown());
            return p;
        }

        // ---------------------------------------------------------------- games
        const string Ifeo = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
        static readonly string[] Never = { "csrss.exe", "lsass.exe", "winlogon.exe", "services.exe", "smss.exe", "wininit.exe", "svchost.exe", "dwm.exe", "explorer.exe" };
        async Task Cs2Part(StackPanel p)
        {
            string file = null, launch = null, text = null;
            await Task.Run(() => { file = Cs2.Autoexec(); if (file == null) return; launch = Cs2.LaunchOptions(); text = File.Exists(file) ? File.ReadAllText(file) : ""; });
            p.Children.Add(H("Налаштування CS2"));
            if (file == null) { p.Children.Add(Text("CS2 на цьому ПК не знайдено.", 15, "Muted")); return; }
            int cap = Cs2.GetCap(text);
            var chips = new WrapPanel();
            var box = new TextBox { Width = 90, Text = cap > 0 ? cap.ToString() : "", Margin = new Thickness(0, 0, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(box, "Ліміт FPS");
            chips.Children.Add(box);
            Func<int, Task> set = async v =>
            {
                if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2, а потім зміни ліміт."); return; }
                await Work("Записую…", () => Cs2.SaveCap(v), ""); await Go("Ігри");
                Say(v == 0 ? "Ліміт FPS знято. Діє з наступного запуску CS2." : "Ліміт " + v + " FPS записано. Діє з наступного запуску CS2.");
            };
            var ok = Btn("Записати", true, async () => { int v; if (int.TryParse(box.Text.Trim(), out v) && v >= 60 && v <= 1000) await set(v); else Say("Введи число від 60 до 1000."); });
            ok.Margin = new Thickness(0, 0, 10, 0); chips.Children.Add(ok); chips.Children.Add(Btn("Без ліміту", false, () => set(0)));
            var t = Two(cap > 0 ? "Зараз: " + cap + " FPS" : cap == 0 ? "Зараз: без ліміту" : "Зараз: ліміт не задано",
                "Візьми свій 1% low з бенчмарку й додай 10-20%. Середній FPS стане меншим, зате кадри йтимуть рівно. Порівняй з варіантом без ліміту.");
            t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, chips));
            SleepRow(p, text); await ScalePart(p);
            var bad = new List<string>();
            if (launch != null && launch.Contains("-allow_third_party_software")) bad.Add("Прибери -allow_third_party_software: він знижує Trust Factor і не додає FPS.");
            if (bad.Count > 0)
            {
                var w = Two("Параметри запуску CS2 у Steam", string.Join("\n", bad) + "\nРядок без нього: " + (Autoexec.Trust(launch) == "" ? "порожній" : Autoexec.Trust(launch))); w.Margin = new Thickness(0, 0, 16, 0);
                p.Children.Add(Row(null, w, Btn(Autoexec.Trust(launch) == "" ? "Як прибрати" : "Скопіювати рядок", false, () => { if (Autoexec.Trust(launch) == "") { Say("Очисти рядок у Steam: CS2, Властивості, Параметри запуску."); return Task.FromResult(0); } Clipboard.SetText(Autoexec.Trust(launch)); Say("Скопійовано. Встав у Steam: CS2, Властивості, Параметри запуску."); return Task.FromResult(0); })));
            }
        }

        async Task BgPart(StackPanel p)
        {
            var apps = await Task.Run(() => BgApp.Scan());
            p.Children.Add(H("Закрити перед грою"));
            var d = Text("Програми, які зараз займають пам'ять і процесор. Браузер із відео забирає 1% low найпомітніше.", 14, "Muted"); d.Margin = new Thickness(0, 0, 0, 10); p.Children.Add(d);
            if (apps.Count == 0) { p.Children.Add(Text("Нічого важкого не працює.", 15, "Muted")); return; }
            var boxes = new List<CheckBox>(); int first = p.Children.Count; foreach (var x in apps.Take(12))
            {
                var a = x; var sw = new CheckBox(); boxes.Add(sw); sw.Click += (s, e) => a.Check = sw.IsChecked == true;
                System.Windows.Automation.AutomationProperties.SetName(sw, a.Title);
                p.Children.Add(Row(sw, Two(a.Title, a.Name + ".exe"), Text(Mb(a.Bytes) + ", CPU " + a.Cpu.ToString("0.0") + "%", 14, "Ink")));
            }
            p.Children.Insert(first, AllRow(boxes, null)); var b = Btn("Закрити вибране", false, async () =>
            {
                var sel = apps.Where(a => a.Check).ToList();
                if (sel.Count == 0) { Say("Спершу вибери, що закрити."); return; }
                if (Msg.Show(this, "Закрити: " + string.Join(", ", sel.Select(a => a.Title)) + "?\n\nСпершу збережи роботу в них.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                var left = new List<string>();
                await Work("Закриваю…", () => { foreach (var a in sel) if (!a.Close()) left.Add(a.Title); }, "");
                await Go("Ігри");
                Say(left.Count == 0 ? "Закрито." : "Не закрились самі (є незбережене або згорнулись у трей): " + string.Join(", ", left) + ".");
            });
            b.Margin = new Thickness(0, 14, 0, 0); p.Children.Add(b);
        }

        async Task<UIElement> Games()
        {
            var list = await Task.Run(() =>
            {
                using (var k = Registry.LocalMachine.OpenSubKey(Ifeo))
                    return k.GetSubKeyNames().Where(n => Engine.Same(Engine.Read("HKLM", Ifeo + "\\" + n + @"\PerfOptions", "CpuPriorityClass"), 3)).ToList();
            });
            var p = Head("Ігри", "Що зробити перед грою, щоб час кадру був рівнішим.");
            await Cs2Part(p);
            await BgPart(p); await OverlayPart(p);
            p.Children.Add(H("Високий пріоритет"));
            var ht = Text("Windows запускатиме ці ігри з пріоритетом High. Допомагає, коли у фоні працює щось важке.", 14, "Muted"); ht.Margin = new Thickness(0, 0, 0, 10); p.Children.Add(ht);
            foreach (var x in list)
            {
                var n = x;
                var t = Two(n, null); t.Margin = new Thickness(0);
                p.Children.Add(Row(null, t, Btn("Прибрати", false, async () =>
                {
                    await Work("Прибираю…", () => Engine.Undo(Catalog.GamePriority(n)), n + ": звичайний пріоритет."); await Go("Ігри");
                })));
            }
            if (list.Count == 0) p.Children.Add(Text("Список порожній. Додай гру нижче.", 15, "Muted"));
            p.Children.Add(H("Додати гру"));
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var box = new TextBox { Width = 300, Margin = new Thickness(0, 0, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(box, "Назва exe-файлу гри");
            line.Children.Add(box);
            var pick = Btn("Вибрати файл…", false, () =>
            {
                var d = new OpenFileDialog { Filter = "Програми (*.exe)|*.exe" };
                if (d.ShowDialog(this) == true) box.Text = Path.GetFileName(d.FileName);
                return Task.FromResult(0);
            });
            pick.Margin = new Thickness(0, 0, 10, 0); line.Children.Add(pick);
            line.Children.Add(Btn("Додати", true, async () =>
            {
                var n = box.Text.Trim();
                if (!Regex.IsMatch(n, @"^[^\\/:*?""<>|]+\.exe$", RegexOptions.IgnoreCase)) { Say("Введи назву файлу гри, наприклад cs2.exe."); return; }
                if (Never.Contains(n.ToLowerInvariant())) { Say("Це системний процес Windows, його пріоритет міняти не можна."); return; }
                await Work("Додаю…", () => Engine.Apply(Catalog.GamePriority(n)), n + ": високий пріоритет з наступного запуску."); await Go("Ігри");
            }));
            p.Children.Add(line);
            return p;
        }

        // ---------------------------------------------------------------- startup
        class Entry { public string Name, Cmd, Hive, Key; public bool On; }
        static List<Entry> Entries()
        {
            const string cv = @"SOFTWARE\Microsoft\Windows\CurrentVersion\", ap = cv + @"Explorer\StartupApproved\";
            var l = new List<Entry>();
            foreach (var s in new[] { new[] { "HKCU", cv + "Run", "Run" }, new[] { "HKLM", cv + "Run", "Run" }, new[] { "HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32" } })
                using (var r = RegistryKey.OpenBaseKey(s[0] == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = r.OpenSubKey(s[1]))
                    if (k != null) foreach (var n in k.GetValueNames().Where(n => n != "")) l.Add(new Entry { Name = n, Cmd = Convert.ToString(k.GetValue(n)), Hive = s[0], Key = ap + s[2] });
            foreach (var f in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
            {
                var dir = Environment.GetFolderPath(f);
                if (Directory.Exists(dir)) foreach (var x in Directory.GetFiles(dir).Where(x => !x.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                        l.Add(new Entry { Name = Path.GetFileName(x), Cmd = x, Hive = f == Environment.SpecialFolder.Startup ? "HKCU" : "HKLM", Key = ap + "StartupFolder" });
            }
            foreach (var e in l) { var b = Engine.Read(e.Hive, e.Key, e.Name) as byte[]; e.On = b == null || b.Length == 0 || (b[0] & 1) == 0; }
            return l;
        }
        static void SetEntry(Entry e, bool on)
        {
            Safety.Before("автозапуск " + e.Name); var b = new byte[12]; b[0] = (byte)(on ? 2 : 3);
            if (!on) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(b, 4);
            using (var r = RegistryKey.OpenBaseKey(e.Hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = r.CreateSubKey(e.Key)) k.SetValue(e.Name, b, RegistryValueKind.Binary);
            Journal.Add("Автозапуск", e.Name, on ? "увімкнено" : "вимкнено", 1, null); Engine.Log("startup " + e.Name + " " + (on ? "on" : "off"));
        }
        async Task<UIElement> Startup()
        {
            var list = await Task.Run(() => Entries());
            var p = Head("Автозапуск", "Програми, які стартують разом із Windows. Вимкнення нічого не видаляє і працює так само, як у Диспетчері завдань.");
            foreach (var x in list)
            {
                var e = x;
                var sw = new CheckBox { IsChecked = e.On };
                System.Windows.Automation.AutomationProperties.SetName(sw, e.Name);
                sw.Click += async (a, b) =>
                {
                    bool on = sw.IsChecked == true;
                    if (await Work("Змінюю…", () => SetEntry(e, on), e.Name + (on ? ": запускатиметься з Windows." : ": більше не запускатиметься з Windows."))) e.On = on; else sw.IsChecked = e.On;
                };
                p.Children.Add(Row(sw, Two(e.Name, e.Cmd), null));
            }
            if (list.Count == 0) p.Children.Add(Text("В автозапуску нічого немає.", 15, "Muted"));
            await AutoPart(p);
            return p;
        }

        // ---------------------------------------------------------------- clean
        static string Mb(long b) { return b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " ГБ" : (b / 1048576.0).ToString("0") + " МБ"; }
        // ---------------------------------------------------------------- stability
        class Ev { public DateTime At; public string What; }
        static List<Ev> Events(string log, string filter, Func<EventRecord, string> show)
        {
            var l = new List<Ev>();
            var q = new EventLogQuery(log, PathType.LogName, "*[System[" + filter + " and TimeCreated[timediff(@SystemTime) <= 1209600000]]]") { ReverseDirection = true };
            using (var r = new EventLogReader(q))
                for (var e = r.ReadEvent(); e != null; e = r.ReadEvent()) using (e) { var s = show(e); if (s != null) l.Add(new Ev { At = e.TimeCreated ?? DateTime.MinValue, What = s }); }
            return l;
        }
        async Task<UIElement> Stability()
        {
            List<Ev> whea = null, reb = null, gpu = null, app = null;
            await Task.Run(() =>
            {
                whea = Events("System", "Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2 or Level=3)", e =>
                {
                    var m = Regex.Match(e.ToXml(), @"Name='ApicId'>(\d+)<");
                    return "Подія " + e.Id + (m.Success ? ", ядро " + int.Parse(m.Groups[1].Value) / Hw.PerCore : "");
                });
                reb = Events("System", "Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41", e => "ПК вимкнувся без завершення роботи");
                gpu = Events("System", "(Provider[@Name='Display'] and EventID=4101) or (Provider[@Name='nvlddmkm'] and Level=2)", e => "Збій відеодрайвера, подія " + e.Id);
                app = Events("Application", "Provider[@Name='Application Error'] and EventID=1000", e => e.Properties.Count > 3 ? e.Properties[0].Value + ", модуль " + e.Properties[3].Value : null);
            });
            var p = Head(whea.Count + reb.Count + gpu.Count == 0 ? "За 14 днів збоїв заліза немає" : "За 14 днів були збої", "Журнал Windows. Якщо збої з'явились після розгону, спершу послаб розгін, а вже потім шукай причину у твіках.");
            int faults = whea.Count + reb.Count + gpu.Count; Badge("Стабільність", faults == 0 ? "" : faults.ToString(), "Warn");
            Action<string, string, List<Ev>> add = (t, s, l) =>
            {
                var sub = s + (l.Count == 0 ? "" : (s == "" ? "" : "\n") + string.Join("\n", l.Take(5).Select(e => e.At.ToString("dd.MM HH:mm") + "  " + e.What)));
                var two = Two(t, sub); two.Margin = new Thickness(0, 0, 16, 0);
                p.Children.Add(Row(null, two, Text(l.Count == 0 ? "немає" : l.Count.ToString(), 19, l.Count == 0 ? "Good" : "Warn")));
            };
            add("Помилки процесора і шини (WHEA)", "Подія 18 вказує на занизьку криву ядра, 19 на FCLK. Помилок пам'яті без ECC тут не видно.", whea);
            add("Раптові перезавантаження", "Розгін, блок живлення або контакт у корпусі.", reb);
            add("Збої відеодрайвера", "Під час встановлення драйвера одиничні записи нормальні.", gpu);
            add("Вильоти програм", "", app);
            var wids = whea.Select(x => { var m = Regex.Match(x.What, @"\d+"); return m.Success ? Help.Whea(int.Parse(m.Value)) : "whea"; }).Distinct(); foreach (var k in wids) HelpFor(p, k == "whea18" ? "Помилка ядра процесора: що робити" : k == "whea19" ? "Помилка шини FCLK: що робити" : k == "whea17" ? "Помилка PCI Express: що робити" : "Апаратна помилка: що робити", Help.For(k));
            if (reb.Count > 0) HelpFor(p, "Раптові перезавантаження: що робити", Help.For("reboot")); if (gpu.Count > 0) HelpFor(p, "Збій відеодрайвера: що робити", Help.For("gpu")); if (app.Count > 0) HelpFor(p, "Вильоти програм: що робити", Help.For("app"));
            var b = Btn("Відкрити журнал змін", false, () => { if (File.Exists(Engine.LogFile)) Process.Start("notepad.exe", "\"" + Engine.LogFile + "\""); else Say("Журнал порожній: програма ще нічого не змінювала."); return Task.FromResult(0); });
            b.Margin = new Thickness(0, 20, 0, 0); p.Children.Add(b);
            return p;
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] a)
        {
            if (a.Length == 1 && a[0] == "--driver-service") return SetupPc.Service();
            Hw.LoadCpu(); System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12; System.Net.ServicePointManager.DefaultConnectionLimit = 16; System.Net.ServicePointManager.Expect100Continue = false;
            if (Installer.Wanted(a) || a.Contains("--uninstall")) return Installer.Start(a);
            if (a.Length == 2 && a[0] == "--cs2bench") return Cs2Bench.Headless(a[1]);
            if (a.Length == 2 && a[0] == "--cleanlook") return DrvCleanTest.Look(a[1]);
            if (a.Length == 2 && a[0] == "--selftest") return SelfTest(a[1]);
            if (a.Length >= 2 && a[0] == "--selftest2") return SelfTest2.Run(a[1], a.Length > 2 ? a[2] : null, a.Skip(3).ToArray());
            var app = new Application(); Theme.Apply(app);
            app.DispatcherUnhandledException += (s, e) => { Engine.Log("CRASH " + e.Exception); Msg.Show(e.Exception.Message, "Sharix Optimization"); e.Handled = true; };
            var w = new Shell();
            if (a.Length > 0 && (a[0] == "--dialogs" || a[0] == "--shots")) { w.ShowActivated = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; }      // pictures never take the focus from a game
            if (a.Length == 2 && a[0] == "--dialogs") w.Loaded += async (s, e) => { try { await DialogTest.Shots(w, a[1], (x, f) => Snap(x, f)); } catch (Exception x) { Engine.Log("dialogs: " + x); } app.Shutdown(); };
            else if (a.Length == 2 && (a[0] == "--benchtest" || a[0] == "--benchfull")) w.Loaded += async (s, e) => { var o = new StringBuilder(); int bad = 0; try { await BenchTest.Live((n, ok) => { o.AppendLine((ok ? "PASS " : "FAIL ") + n); if (!ok) bad++; }, o, a[0] == "--benchfull"); } catch (Exception x) { o.AppendLine("FAIL " + x); bad++; } File.WriteAllText(a[1], o.ToString(), Encoding.UTF8); app.Shutdown(bad); };
            else if (a.Length >= 2 && a[0] == "--shots") w.Loaded += async (s, e) => { if (a.Length > 2) await ShotRun(w, a[1], a[2]); else await Shots(w, a[1]); app.Shutdown(); };
            else w.Loaded += (s, e) => { w.Start(); w.Updates(); w.WatchDisks(); w.WatchAlt(); };
            return app.Run(w);
        }

        // renders every page to PNG; changes nothing
        static async Task Shots(Shell w, string dir)
        {
            w.Start(); int i = 0; ((TextBlock)((Grid)w.Content).FindName("Sub")).Text = "Windows 10 і 11";
            foreach (var n in w.PageNames)
            {
                await w.Go(n); await Task.Delay(n == "Огляд" ? 2500 : n == "Драйвер" ? 9000 : 500);
                Snap((FrameworkElement)w.Content, Path.Combine(dir, (++i) + ".png"));
            }
        }
        static void Snap(FrameworkElement r, string file)
        {
            var bmp = new RenderTargetBitmap((int)r.ActualWidth, (int)r.ActualHeight, 96, 96, PixelFormats.Pbgra32); bmp.Render(r);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp)); using (var f = File.Create(file)) enc.Save(f);
        }
        // saves a whole page; on "Тести" and "Мережа" presses the main button first, because they change nothing
        static async Task ShotRun(Shell w, string file, string name)
        {
            bool press = name == "Тести" || name == "Мережа";
            OnlineTest.Mock mock = null; if (name == "Рейтинг") { mock = new OnlineTest.Mock { Rows = OnlineTest.Fill, Nick1 = "Player1" }; Online.Url = mock.Url; Online.Key = "test"; Online.Store = Path.Combine(Path.GetTempPath(), "sharix-shot-session.bin"); await Task.Run(() => Online.SignIn(x => OnlineTest.Browser(mock, x, "code=good-code-1"), System.Threading.CancellationToken.None)); }
            if (name == "Історія") { w.ShowBench("Історія"); name = "Бенчмарк"; } else if (name == "Бенчмарк") w.ShowBench("Тест");
            if (name == "Стрес-тест") { CoreTest.File1 = Path.Combine(Path.GetTempPath(), "sharix-core-shot.json"); CoreTest.Save(CoreCheck.Demo()); } if (name == "Драйвер: стан") { w.SetupDemo(); name = "Драйвер"; } if (name == "Автотест") { Cs2SetTest.Fake(); name = "Бенчмарк"; } if (name == "Графіка CS2") Cs2SetTest.FakeVideo(); if (name == "Частота") { ClockTest.Fake(); name = "Драйвер"; } if (name == "Карта") { w.ShowNic(); name = "Мережа"; press = false; }
            if (name == "Чіпсет") { w.ShowChipset(); name = "Драйвер"; await w.Go(name); await Task.Delay(9000); } else await w.Go(name); await Task.Delay(500); var pg = (ContentControl)((Grid)w.Content).FindName("Page"); var body = (StackPanel)pg.Content;
            Func<DependencyObject, Button> find = null; find = d => { if (d is Button) return (Button)d; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var x = find(VisualTreeHelper.GetChild(d, i)); if (x != null) return x; } return null; };
            if (press) find(body).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Task.Delay(1000);
            for (int i = 0; i < 90 && !pg.IsEnabled; i++) await Task.Delay(500);
            await Task.Delay(500); body.Background = Brushes.Black; Snap(body, file);
            Engine.Log("shot " + name + ": " + ((TextBlock)((Grid)w.Content).FindName("Status")).Text);
        }

        // checks backup / apply / undo on a private test key only, then lists the real state read-only
        static int SelfTest(string file)
        {
            Journal.Off = true; Safety.Off = true; var o = new StringBuilder(); int bad = 0;
            Action<string, bool> ck = (n, ok) => { o.AppendLine((ok ? "PASS " : "FAIL ") + n); if (!ok) bad++; };
            const string T = @"Software\SharixSelfTest"; string store = Engine.Store; Engine.Store = @"SOFTWARE\SharixOptimization\SelfTest";
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(T)) { k.SetValue("d", 7); k.SetValue("s", "old"); k.SetValue("b", new byte[] { 1, 2 }, RegistryValueKind.Binary); k.SetValue("x", "%TEMP%", RegistryValueKind.ExpandString); k.SetValue("same", 1); }
                Func<string, string, RegistryValueKind, object, object, Op> op = (p, n, k, v, d) => new Op { Hive = "HKCU", Path = p, Name = n, Kind = k, Value = v, Default = d };
                var t = new Tweak { Id = "t", Title = "test" };
                t.Ops.Add(op(T, "d", RegistryValueKind.DWord, unchecked((int)0xFFFFFFFF), 5)); t.Ops.Add(op(T, "s", RegistryValueKind.String, "new", null));
                t.Ops.Add(op(T, "b", RegistryValueKind.Binary, null, null)); t.Ops.Add(op(T, "x", RegistryValueKind.String, "q", null));
                t.Ops.Add(op(T, "none", RegistryValueKind.DWord, 1, null)); t.Ops.Add(op(T + @"\n1\n2", "", RegistryValueKind.String, "", null));
                ck("off before", Engine.State(t) == 0);
                Engine.Apply(t); ck("on after apply", Engine.State(t) == 2); ck("backup stored", Engine.HasBackup("t"));
                Engine.Apply(t); Engine.Undo(t);
                using (var k = Registry.CurrentUser.OpenSubKey(T))
                {
                    ck("dword restored", Equals(k.GetValue("d"), 7)); ck("string restored", Equals(k.GetValue("s"), "old"));
                    ck("binary restored", Engine.Same(k.GetValue("b"), new byte[] { 1, 2 })); ck("expand kind restored", k.GetValueKind("x") == RegistryValueKind.ExpandString);
                    ck("new value removed", k.GetValue("none") == null); ck("new keys removed", k.OpenSubKey("n1") == null);
                }
                ck("backup cleared", !Engine.HasBackup("t"));
                var s = new Tweak { Id = "s", Title = "was on" }; s.Ops.Add(op(T, "same", RegistryValueKind.DWord, 1, 3));
                Engine.Apply(s); Engine.Undo(s); ck("already-on tweak goes to default", Equals(Engine.Read("HKCU", T, "same"), 3));
                var ex = new Tweak { Id = "e", Title = "exact", ExactUndo = true }; ex.Ops.Add(op(T, "same", RegistryValueKind.DWord, 3, null));
                Engine.Apply(ex); Engine.Undo(ex); ck("exact undo keeps the saved value", Equals(Engine.Read("HKCU", T, "same"), 3));
                var ab = new Tweak { Id = "a", Title = "absent" }; ab.Ops.Add(op(T, "gm", RegistryValueKind.DWord, 1, 0)); ab.Ops[0].AbsentIsOn = true;
                ck("absent counts as on", Engine.State(ab) == 2); Engine.Undo(ab); ck("absent tweak can be turned off", Engine.State(ab) == 0);
                var d2 = new Tweak { Id = "z", Title = "no backup" }; d2.Ops.Add(op(T + @"\r\InprocServer32", "", RegistryValueKind.String, "", null)); d2.Ops[0].RemoveRoot = T + @"\r";
                using (var k = Registry.CurrentUser.CreateSubKey(T + @"\r\InprocServer32")) k.SetValue("", "");
                Engine.Undo(d2); ck("undo without backup removes key tree", Registry.CurrentUser.OpenSubKey(T + @"\r") == null && Registry.CurrentUser.OpenSubKey(T) != null);
                var miss = new Tweak { Id = "m" }; miss.Ops.Add(new Op { Hive = "HKLM", Path = @"SYSTEM\CurrentControlSet\Services\NoSuchSvc", Name = "Start", Value = 4, Service = "NoSuchSvc" });
                ck("missing service = not available", Engine.State(miss) == -1);
                // real round trips that end where they started
                string plan = Power.Active(); var pw = Catalog.Build().First(x => x.Id == "power"); pw.Id = "power-test"; pw.CustomState = () => false;
                Engine.Apply(pw); ck("power plan switched", Power.IsOn()); Engine.Undo(pw); ck("power plan restored", Power.Active() == plan);
                string pk = Power.Pack, ow = Power.Own; Power.Pack = "11111111-0000-4000-8000-000000000001"; Power.Own = "5a415249-5800-4000-8000-00000000000f";
                try
                {
                    string was0 = Power.On(); ck("own plan created and active", Power.Active() == Power.Own);
                    var q = Engine.Run("powercfg.exe", "/query " + Power.Own + " 501a4d13-42af-4429-9fd1-a8218c268e20", false); ck("PCIe power saving off in own plan", Regex.IsMatch(q, @"0x00000000\s+[^\r\n]*0x0000000\d\s*$"));
                    Power.Undo(was0); ck("own plan undone", Power.Active() == plan);
                }
                finally { Engine.Run("powercfg.exe", "/setactive " + plan, false); Engine.Run("powercfg.exe", "/delete " + Power.Own, false); Power.Pack = pk; Power.Own = ow; }
                if (Nv.Available())
                {
                    string nv0 = Nv.Snapshot(); bool was = Nv.IsOn(); var data = Nv.On(); ck("nvidia profile on", Nv.IsOn()); Nv.Undo(data);
                    ck("nvidia profile restored", Nv.Snapshot() == nv0 && Nv.IsOn() == was); o.AppendLine("     nv before: " + nv0 + " / after: " + Nv.Snapshot());
                }
                else o.AppendLine("     nvidia profile not available");
                RatingsTest.Run(ck, o);
                BenchTest.Math1(ck); DialogTest.Run(ck); Cs2BenchTest.Run(ck); ck("fps cap replaced", Cs2.WithCap("a\r\nfps_max \"0\"  // x\r\n// fps_max \"400\"\r\nfps_max_ui \"120\"", 330) == "a\r\nfps_max \"330\"  // x\r\n// fps_max \"400\"\r\nfps_max_ui \"120\"");
                ck("fps cap added", Cs2.GetCap(Cs2.WithCap("echo hi", 300)) == 300); ck("commented cap ignored", Cs2.GetCap("// fps_max \"400\"") == -1);
                string v0 = "\"setting.defaultres\"\t\t\"1440\"\n\"setting.defaultresheight\"\t\t\"1080\"\n\"setting.fullscreen\"\t\t\"0\"\n\"setting.coop_fullscreen\"\t\t\"1\"\n\"setting.aspectratiomode\"\t\t\"1\"\n\"setting.mat_vsync\"\t\t\"0\"", v1 = Scale.WithMode(v0, 1280, 960, 240);
                ck("cs2 mode edited, the rest kept", Scale.Value(v1, "defaultres") == "1280" && Scale.Value(v1, "defaultresheight") == "960" && Scale.Value(v1, "fullscreen") == "1" && Scale.Value(v1, "coop_fullscreen") == "0" && Scale.Value(v1, "aspectratiomode") == "0" && Scale.Value(v1, "mat_vsync") == "0" && v1.Length == v0.Length - 1); ScaleTest.Run(ck); FastAltTest.Run(ck); DrvSetupTest.Run(ck, o); DrvCleanTest.Run(ck, o); Cs2SetTest.Run(ck, o); VbsTest.Run(ck, o); AdviceTest.Run(ck, o); ck("screen modes", Scale.MaxHz(1920, 1080) >= 60 && Scale.MaxHz(1, 1) == 0);
                if (Nv.Available()) { var sc = Scale.Read(); ck("scaling read", sc.Count > 0 && sc[0].Width >= 640 && sc[0].Hz > 20); foreach (var x in sc) o.AppendLine("     screen " + x.Width + "x" + x.Height + " " + x.Hz + " Hz scaling " + x.Scaling + " " + Scale.Name(x.Scaling));}
                var vf = Scale.VideoFile(); if (vf != null) { var vt = File.ReadAllText(vf); o.AppendLine("     cs2 mode " + Scale.Value(vt, "defaultres") + "x" + Scale.Value(vt, "defaultresheight") + " full=" + Scale.Value(vt, "fullscreen") + " aspect=" + Scale.Value(vt, "aspectratiomode")); }
                o.AppendLine("     cs2: " + Cs2.Exe() + " | launch: " + Cs2.LaunchOptions());
                string pack = TimerTask.PackTask, own = TimerTask.OwnTask; TimerTask.PackTask = "SharixNoSuchTask"; TimerTask.OwnTask = "SharixSelfTest";
                try { TimerTask.On(); System.Threading.Thread.Sleep(1500); ck("timer task created", TimerTask.IsOn()); ck("timer process runs", Process.GetProcessesByName("SharixTimer").Length == 1); }
                finally { TimerTask.Undo(null); TimerTask.PackTask = pack; TimerTask.OwnTask = own; }
                System.Threading.Thread.Sleep(500); ck("timer process stopped", Process.GetProcessesByName("SharixTimer").Length == 0);
                foreach (var s2 in new Shell().PageNames.Concat(Catalog.Build().Select(x => x.Group)).Concat(new[] { "Sharix Optimization", "100%", "Переривання пристроїв", "Що встановити", "Версії", "Встановлення до входу", "Частота відеокарти", "Порівняння частот", "Налаштування графіки", "Автотест налаштувань CS2", "Результат автотесту", "Стан VBS", "Залізо на повну", "Що ще допомагає", "Популярні поради без користі", "Ядра для самої гри", "Оверлеї поверх гри", "Резерв ядер", "Тести затримки", "Видалення", "Залишки", "Вбудовані тести", "Ядра по черзі", "Точки відновлення", "Останній результат", "Звірка з грою", "Встановлення", "Помилки дисків за 14 днів", "Файлова система", "Погане місце на диску", "Диск не відповідав", "Помилка ядра процесора: що робити", "Помилка шини FCLK: що робити", "Помилка PCI Express: що робити", "Апаратна помилка: що робити", "Раптові перезавантаження: що робити", "Збій відеодрайвера: що робити", "Вильоти програм: що робити", "Як зробити однаковий тест", "Готовність ПК", "Підключено", "Який порт кращий", "Закрити перед тестом", "Оновлення", Nic.GSleep, Nic.GLag, Nic.GWifi, Nic.GCpu, Nic.GSpeed, Nic.GWake, Nic.GOther, "Налаштування Radeon", "TestMem5", "Рейтинг", "Додати свій результат", "Найкращі", "Налаштування плану", "Додати план", "Встановлені", "Не знайдено на цьому ПК", "Профілі ігор", "Додати результат бенчмарку", "Зміни", "Windows", "Відеокарта", "Служби програм", "Завдання при вході", "Підсумок", "Драйвери", "Паузи ядер", "Підбір ядер", "Результат підбору", "Якість з'єднання", "Швидкість", "Сервери CS2", "DNS", "Налаштування CS2", "Закрити перед грою", "Високий пріоритет", "Ядра процесора зараз", "Цей ПК", "Додати гру", "За 14 днів збоїв заліза немає", "За 14 днів були збої" })) ck("font covers: " + s2, Mech.Covers(s2));
                var list = Catalog.Build(); ck("unique ids", list.Select(x => x.Id).Distinct().Count() == list.Count);
            }
            catch (Exception e) { ck("exception: " + e, false); }
            finally { Registry.CurrentUser.DeleteSubKeyTree(T, false); Registry.LocalMachine.DeleteSubKeyTree(Engine.Store, false); Engine.Store = store; }
            o.AppendLine("--- real state (read only)");
            foreach (var t in Catalog.Build()) o.AppendLine(Engine.State(t).ToString().PadLeft(2) + (t.Recommended ? " * " : "   ") + t.Id + " | " + t.Title);
            foreach (var d in Dev.Scan()) o.AppendLine("dev " + d.Kind + " | " + d.Name + " | core " + d.Core + " high " + d.High + " msi " + d.Msi);
            File.WriteAllText(file, o.ToString(), Encoding.UTF8);
            return bad;
        }
    }
}
