// Every window of the program in its own design: no standard Windows message boxes, title bars or white tooltips.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Sharix
{
    public static class Theme
    {
        static Grid res; public static Grid Res { get { if (res == null) using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml")) res = (Grid)XamlReader.Load(s); return res; } }
        public static Brush B(string k) { return (Brush)Res.FindResource(k); }
        // tooltips live outside the window, so their look is set for the whole program
        public static void Apply(Application app) { app.Resources[typeof(ToolTip)] = Res.FindResource("Tip"); }
        public static TextBlock T(string s, double size, string brush) { return new TextBlock { Text = s, FontSize = size, Foreground = B(brush), TextWrapping = TextWrapping.Wrap }; }
        public static Button Btn(string s, bool main) { return new Button { Content = s, Style = (Style)Res.FindResource(main ? "Primary" : "Plain"), Margin = new Thickness(0, 0, 10, 0), FontSize = 15, Padding = new Thickness(20, 11, 20, 11), MinWidth = 104 }; }

        // rounded dark window with the logo, a drag area and its own close button
        public static void Frame(Window w, UIElement content, string title, Action close)
        {
            w.WindowStyle = WindowStyle.None; w.AllowsTransparency = true; w.Background = Brushes.Transparent; w.ResizeMode = ResizeMode.NoResize; w.FontFamily = new FontFamily("Segoe UI"); w.SizeToContent = SizeToContent.Height; w.ShowInTaskbar = w.Owner == null; w.UseLayoutRounding = true; TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
            var bar = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(22, 16, 14, 0) }; bar.MouseLeftButtonDown += (s, e) => { try { w.DragMove(); } catch (InvalidOperationException) { } };
            if (close != null) { var x = new Button { Content = "\uE8BB", Style = (Style)Res.FindResource("Win"), ToolTip = "Закрити" }; System.Windows.Automation.AutomationProperties.SetName(x, "Закрити"); x.Click += (s, e) => close(); DockPanel.SetDock(x, Dock.Right); bar.Children.Add(x); }
            var logo = new Viewbox { Width = 34, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Child = Logo() }; DockPanel.SetDock(logo, Dock.Left); bar.Children.Add(logo); var name = T(title, 14, "Muted"); name.VerticalAlignment = VerticalAlignment.Center; bar.Children.Add(name);
            var all = new StackPanel(); all.Children.Add(bar); all.Children.Add(content); var glow = new RadialGradientBrush { Center = new Point(0.9, 0), GradientOrigin = new Point(0.9, 0), RadiusX = 0.8, RadiusY = 0.9 }; glow.GradientStops.Add(new GradientStop(Color.FromRgb(0x3A, 0x05, 0x0A), 0)); glow.GradientStops.Add(new GradientStop(Color.FromRgb(0x0E, 0x0C, 0x0D), 1));
            w.Content = new Border { Margin = new Thickness(18), CornerRadius = new CornerRadius(16), Background = glow, BorderBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x12, 0x18)), BorderThickness = new Thickness(1), Child = all, Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.7, Color = Colors.Black } };
            System.Windows.Documents.TextElement.SetForeground((DependencyObject)w.Content, B("Ink"));
        }
        static Canvas Logo() { var c = new Canvas { Width = 129, Height = 100 }; foreach (var p in ((Canvas)((Viewbox)((Border)Res.FindName("LogoBox")).Child).Child).Children.OfType<Path>()) c.Children.Add(new Path { Data = p.Data, Fill = p.Fill }); return c; }
    }

    // same call as the standard message box, so no place in the program can fall back to it
    public static class Msg
    {
        public static MessageBoxResult Show(string text, string title) { return Show(Application.Current == null || Application.Current.MainWindow == null || !Application.Current.MainWindow.IsLoaded ? null : Application.Current.MainWindow, text, title, MessageBoxButton.OK, MessageBoxImage.Warning); }
        public static MessageBoxResult Show(Window owner, string text, string title, MessageBoxButton b, MessageBoxImage i) { return Show(owner, text, title, b, i, MessageBoxResult.None); }
        public static MessageBoxResult Show(Window owner, string text, string title, MessageBoxButton b, MessageBoxImage i, MessageBoxResult def) { return Show(owner, text, title, b, i, def, null); }
        public static MessageBoxResult Show(Window owner, string text, string title, MessageBoxButton b, MessageBoxImage i, MessageBoxResult def, UIElement more)
        {
            double was = 1; UIElement back = owner == null ? null : owner.Content as UIElement; if (back != null) { was = back.Opacity; back.Opacity = 0.35; } try { var w = new DialogWindow(owner, text, title, b, i, def, more); w.ShowDialog(); return w.Result; } finally { if (back != null) back.Opacity = was; }
        }
        // the button says what will happen: the verb of the last question, otherwise of the first sentence
        public static string Verb(string text)
        {
            var ask = Regex.Matches(text, @"([^.?!\n]+)\?"); var q = ask.Count == 0 ? "" : ask[ask.Count - 1].Groups[1].Value.Trim(); foreach (var s in new[] { q, text }) { var m = Regex.Match(s, @"^[«\s]*(?<v>\p{Lu}[\p{Ll}'’]+ти(ся)?)\b"); if (m.Success) return m.Groups["v"].Value; } return "Так";
        }
    }
    public class DialogWindow : Window
    {
        public MessageBoxResult Result = MessageBoxResult.No;
        public DialogWindow(Window owner, string text, string title, MessageBoxButton b, MessageBoxImage i, MessageBoxResult def) : this(owner, text, title, b, i, def, null) { }
        // more = a list to choose from, under the text
        public DialogWindow(Window owner, string text, string title, MessageBoxButton b, MessageBoxImage i, MessageBoxResult def, UIElement more)
        {
            if (owner != null) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; } else WindowStartupLocation = WindowStartupLocation.CenterScreen; Title = title; Width = more == null ? 596 : 780; bool ask = b != MessageBoxButton.OK, warn = i == MessageBoxImage.Warning; if (!ask) Result = MessageBoxResult.OK; var verb = Msg.Verb(text); bool kill = Regex.IsMatch(verb, "^(Видалити|Завершити)");
            // the first paragraph is the question, the rest explains it
            var parts = Regex.Split(text.Trim().Replace("\r", ""), @"\n\s*\n"); var body = new StackPanel(); for (int k = 0; k < parts.Length; k++)
            {
                if (Regex.IsMatch(parts[k].Trim(), @"^(Продовжити|Почати|Застосувати|Запустити все одно)\?$") && parts.Length > 1) continue; if (k == 0) { var h = Theme.T(parts[k], parts[k].Length < 160 ? 18 : 15, "Ink"); h.FontWeight = parts[k].Length < 160 ? FontWeights.SemiBold : FontWeights.Normal; body.Children.Add(h); continue; }
                var block = new StackPanel { Margin = new Thickness(0, 12, 0, 0) }; foreach (var line in parts[k].Split('\n')) { var s = line.Trim(); if (s == "") continue; bool dot = s.StartsWith("•"); var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) }; if (dot) { var d = Theme.T("•", 15, "Accent"); d.Width = 18; DockPanel.SetDock(d, Dock.Left); row.Children.Add(d); s = s.Substring(1).Trim(); } row.Children.Add(Theme.T(s, 14.5, dot ? "Ink" : "Muted")); block.Children.Add(row); } body.Children.Add(block);
            }
            if (more != null) body.Children.Add(more);
            var icon = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(warn ? Color.FromRgb(0x2E, 0x24, 0x05) : Color.FromRgb(0x30, 0x08, 0x0C)), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 18, 0), Child = new TextBlock { Text = kill ? "\uE74D" : warn ? "\uE7BA" : ask ? "\uE9CE" : "\uE946", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 21, Foreground = Theme.B(warn ? "Warn" : "Accent"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var top = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); top.Children.Add(icon); top.Children.Add(new ScrollViewer { Content = body, MaxHeight = 430, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Resources = Theme.Res.Resources });
            var row2 = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, -10, 0) }; Action<string, bool, MessageBoxResult> add = (s, main, r) => { var x = Theme.Btn(s, main); x.Click += (o, e) => { Result = r; Close(); }; if (ask ? r == MessageBoxResult.No : true) x.IsCancel = true; if (def == MessageBoxResult.No ? r == MessageBoxResult.No : r != MessageBoxResult.No) { x.IsDefault = true; Loaded += (o, e) => x.Focus(); } row2.Children.Add(x); };
            if (ask) { add(verb == "Так" ? "Ні" : "Скасувати", false, MessageBoxResult.No); add(verb, true, MessageBoxResult.Yes); } else add("Зрозуміло", true, MessageBoxResult.OK); var p = new StackPanel { Margin = new Thickness(26, 16, 26, 26) }; p.Children.Add(top); p.Children.Add(row2); Theme.Frame(this, p, title, Close);
        }
    }

    public partial class Shell
    {
        // one switch for the whole list; it follows the single switches too
        UIElement AllRow(List<CheckBox> boxes, Action changed)
        {
            var sw = new CheckBox(); System.Windows.Automation.AutomationProperties.SetName(sw, "Вибрати все"); var t = Two("", null); var cap = (TextBlock)t.Children[0]; cap.FontWeight = FontWeights.SemiBold; Action sync = () => { int n = boxes.Count(b => b.IsChecked == true); sw.IsChecked = n == 0 ? false : n == boxes.Count ? (bool?)true : null; cap.Text = n == boxes.Count ? "Зняти все" : "Вибрати все"; if (n > 0 && n < boxes.Count) cap.Text += " (вибрано " + n + " з " + boxes.Count + ")"; };
            sw.Click += (s, e) => { bool on = boxes.Any(b => b.IsChecked != true); foreach (var b in boxes) if ((b.IsChecked == true) != on) { b.IsChecked = on; b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); } sync(); if (changed != null) changed(); }; foreach (var b in boxes) b.Click += (s, e) => sync(); sync(); return Row(sw, t, null);
        }
    }

    public partial class Shell { public void ShowLefts() { leaving = new AppItem { Name = "Приклад", Hive = "HKCU", Key = "none" }; lefts = new List<Left> { new Left { Kind = "dir", Path = @"C:\Program Files\Example", Note = "папка програми", Check = true }, new Left { Kind = "reg", Hive = "HKCU", Path = @"Software\Example", Note = "налаштування, збіг за назвою" }, new Left { Kind = "file", Path = @"C:\Users\Public\Desktop\Example.lnk", Note = "ярлик", Check = true } }; } }

    public static class DialogTest
    {
        // pictures of the windows for checking by eye; nothing is answered or changed
        public static async Task Shots(Shell main, string dir, Action<FrameworkElement, string> snap)
        {
            var l = new List<Window> { new DialogWindow(null, Shell.SetupAsk("621.47", "617.14", "драйвер, панель керування, PhysX", true, "Sharix Optimization: встановлення драйвера NVIDIA до входу", true), "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No), new DialogWindow(null, Shell.CoreAsk(2880), "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No), new DialogWindow(null, "Видалити «Display Driver Uninstaller»?", "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.None), new DialogWindow(null, "Буде ввімкнено:\n\n• План живлення для гри\n• Профіль NVIDIA для CS2\n• Без раптових завдань Windows\n\nСтарі значення збережуться. Продовжити?", "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.None), new DialogWindow(null, "Програма по черзі поставить відеокарту й мишку на кожне ядро і двічі заміряє затримки.\n\nТриває близько 5 хвилин. Весь цей час екран блиматиме, а мишка й клавіатура ненадовго відключатимуться.\n\nЗакрий ігри, браузер, запис і стрім, збережи роботу.\n\nEsc зупиняє підбір і повертає як було. Почати?", "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.None), new DialogWindow(null, "Не вдалося прочитати файл.", "Sharix Optimization", MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.None), new SetupWindow(false), new SetupWindow(true) };
            l.Add(new DialogWindow(null, Shell.ClockAsk(new List<ClockRun> { new ClockRun(), new ClockRun { Mode = 1, Mhz = 1665 }, new ClockRun { Mode = 2, Mhz = 1890 } }, 9, 30), "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No));
            l.Add(new DialogWindow(null, Batch.Ask, "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.None, main.BatchList(Batch.Offer(Catalog.Build(), x => 0), new HashSet<Tweak>())));
            l.Add(new DialogWindow(null, Batch.Ask, "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.None, main.BatchList(Batch.Offer(Catalog.Build(), x => Batch.Default(x) || x.Risk == "" ? 2 : 0), new HashSet<Tweak>())));
            l.Add(new DialogWindow(null, FastAlt.Ask("1280x960", "1920x1080"), "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.None));
            l.Add(new DialogWindow(null, Cs2Set.Ask("Як зараз: без ліміту FPS, Reflex увімкнено", Cs2SetTest.Sample()), "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No));
            l.Add(new DialogWindow(null, Shell.SetupAsk("621.47", "617.14", "драйвер, панель керування, PhysX", true, "Sharix Optimization: встановлення драйвера NVIDIA до входу", false, true), "Sharix Optimization", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, main.CleanBox(Cleaner.List(DrvCleanTest.Sample(), null), 200)));
            l.Add(new DialogWindow(null, Shell.CleanText(DrvCleanTest.Sample()), "Sharix Optimization", MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, main.CleanBox(Cleaner.List(DrvCleanTest.Sample(), new string[0]), 300)));
            var done = DrvCleanTest.SampleDone(); l.Add(new DialogWindow(null, Shell.ResultText(done), "Sharix Optimization", MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, main.CleanBox(Shell.Result(done), 300)));
            int i = 0; foreach (var w in l) { w.Left = -3000; w.WindowStartupLocation = WindowStartupLocation.Manual; w.ShowActivated = false; w.Show(); await Task.Delay(250); snap((FrameworkElement)VisualTreeHelper.GetChild(w, 0), System.IO.Path.Combine(dir, "w" + (++i) + ".png")); w.Close(); }
            main.Start(); main.ShowLefts(); await main.Go("Програми"); await Task.Delay(400); snap((FrameworkElement)main.Content, System.IO.Path.Combine(dir, "w" + (++i) + ".png"));
        }
        public static void Run(Action<string, bool> ck)
        {
            foreach (var x in new[] { "Видалити «Display Driver Uninstaller»?=Видалити", "Закрити: Chrome?\n\nСпершу збережи роботу в них.=Закрити", "Буде ввімкнено:\n\n• a\n\nСтарі значення збережуться. Продовжити?=Продовжити", "ПК буде навантажений. Почати?=Почати", "ПК не готовий\n\nЗапустити все одно?=Запустити", "Перезавантажити ПК зараз? Збережи відкриті файли.=Перезавантажити", "Щось сталося=Так", "Точку не створено.\n\nЗробити зміну без точки?=Зробити" }) { var p = x.Split('='); ck("button text: " + p[1], Msg.Verb(p[0]) == p[1]); }
        }
    }
}
