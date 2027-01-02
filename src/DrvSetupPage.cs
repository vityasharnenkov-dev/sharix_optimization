// The driver page: the installation before sign-in is the standard way, the ordinary one is the way out when that is not possible.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Sharix
{
    public partial class Shell
    {
        bool drvOrdinary, drvFailed; SetupState setupShot; string setupWhy;

        // what the user reads before the restart
        public static string SetupAsk(string version, string old, string parts, bool tweaks, string point, bool errors, bool full = false, bool app = false, bool physx = true)
        {
            return "Перезапустити ПК і встановити драйвер " + version + "?\n\n"
                + (errors ? "Увага: за останні 7 днів були апаратні помилки, ПК може вимкнутися посеред роботи. Краще спершу усунь їх.\n\n" : "")
                + "• 2 перезапуски: зараз і в кінці. Орієнтовно 10-15 хвилин, найбільше 45.\n• До входу у Windows: прибрати старий драйвер" + (old == null ? "" : " " + old) + ", поставити новий (" + parts + ")" + (tweaks ? ", повернути налаштування" : "") + ".\n• Екран може погаснути або стати розмитим. Не вводь пароль і не вимикай ПК.\n\n"
                + (full ? "Повне очищення. Зі старим драйвером зникнуть і його залишки, повний перелік унизу цього вікна. Скинуться налаштування панелі NVIDIA, профілі ігор, власні роздільності, яскравість і насиченість кольору. NVIDIA App і GeForce Experience " + (app ? "приберуться, NVIDIA App стане наново" : "теж приберуться, якщо стоять") + "." + (physx ? "" : " PhysX лишиться як є.") + " Якщо новий драйвер не стане, повернеться старий драйвер, але не ці налаштування й програми.\n\n" : "")
                + "Якщо зависло (сфотографуй це):\n• Зачекай 45 хвилин, ПК перезапуститься сам.\n• Ні? Тримай кнопку живлення 10 секунд і ввімкни знову. Встановлення не повториться. Тут, у «Драйвер», натисни «Повернути попередній».\n• Екран чорний? Тричі вимкни ПК під час запуску Windows, далі «Усунення несправностей», «Додаткові параметри», «Відновлення системи», точка «" + point + "».\n\n"
                + "Це чистіше встановлення, а не більше FPS само по собі. Спосіб новий, на різних ПК ще не перевірений. Збережи роботу. Продовжуючи, ти приймаєш ліцензію NVIDIA.\n\nПерезапустити?";
        }

        // the main button
        async Task DriverStart(string version, string file, DrvItem d)
        {
            if (drvOrdinary) { await InstallDriver(version, file, d); return; }
            if (job != "") { Say("Зачекай, поки закінчиться поточна дія."); return; }
            var io = new SetupPc(); var was = await Task.Run(() => DrvSetup.Load(io)); if (was != null && (was.Phase == "armed" || was.Phase == "running")) { Say("Встановлення вже заплановане або триває."); return; }
            string why = null; try { why = await Task.Run(() => DrvSetup.Why(io.Facts(), false)); } catch (Exception e) { why = "перевірка ПК не вдалася: " + e.Message; }
            if (why != null) { await Ordinary(why, version, file, d); return; }

            SetupState s = null; string fail = null; bool errors = false, stopped = false; string point = ""; var chosen = parts; bool tw = drvTweaks, full = true; List<CleanItem> gone = null;
            await DriverJob("Готую…", () =>
            {
                try
                {
                    if (d != null && !File.Exists(file))
                    {
                        jobStop = new CancellationTokenSource(); var w = Stopwatch.StartNew(); long first = -1;
                        Drv.Download(d.Url, file, jobStop.Token, (h, t) => { if (first < 0) first = h; jobPart = (double)h / t; job = "Завантажую " + version + ": " + Mb(h) + " з " + Mb(t) + ", " + ((h - first) / 1048576.0 / Math.Max(0.5, w.Elapsed.TotalSeconds)).ToString("0") + " МБ/с"; });
                        jobStop = null; jobPart = -1;
                    }
                    Installing = true; s = io.Prepare(file, chosen, tw, full, x => job = x); if (full) { job = "Складаю перелік залишків…"; gone = io.Look(s); gone.AddRange(new Cleaner().LookUser()); }
                    try { errors = Stress.Whea(DateTime.UtcNow.AddDays(-7)).Count > 0; } catch (Exception e) { Engine.Log("whea: " + e.Message); }
                    var pt = Safety.Lister().FirstOrDefault(x => x.Name.StartsWith(Safety.Prefix)); if (pt != null) point = pt.Name;
                }
                catch (OperationCanceledException) { stopped = true; throw; }
                catch (Exception e) { fail = e.Message; throw; }
            }, "Усе готово до перезапуску.");
            if (stopped) return; if (s == null) { await Ordinary(fail ?? "підготовка не вдалася", version, file, d); return; }

            var l = new List<string> { "драйвер" }; if (chosen.Panel) l.Add("панель керування"); if (chosen.Audio) l.Add("звук через HDMI"); if (chosen.PhysX) l.Add("PhysX"); if (chosen.App) l.Add("NVIDIA App");
            if (Msg.Show(this, SetupAsk(s.Version, s.Old, string.Join(", ", l), tw, point, errors, full, chosen.App, chosen.PhysX), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, full ? CleanBox(Cleaner.List(gone, null), 200) : null) != MessageBoxResult.Yes)
            { await Work("Прибираю підготовлені файли…", SetupPc.Clean, "Скасовано. ПК не змінено, завантажений драйвер лишився."); return; }
            string bad = null; await Work("Перезапускаю ПК…", () =>
            {
                try { DrvSetup.Arm(io, s); Engine.Log("driver setup armed: " + s.Version); if (io.Run("shutdown.exe", "/r /t 5 /d p:2:4", 1) != 0) { DrvSetup.Cancel(io); throw new Exception("Windows не дозволила перезапуск"); } } catch (Exception e) { bad = e.Message; throw; }
            }, "ПК перезапускається. Не вимикай його.");
            if (bad != null) { await Task.Run(() => { try { SetupPc.Clean(); } catch (Exception e) { Engine.Log("setup folder: " + e.Message); } }); await Ordinary(bad, version, file, d); }
        }
        async Task Rehearse()
        {
            if (job != "") { Say("Зачекай, поки закінчиться поточна дія."); return; } if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2."); return; }
            if (Msg.Show(this, RehearsalAsk, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var io = new SetupPc(); await Work("Готую репетицію…", () =>
            {
                var was = DrvSetup.Load(io); if (was != null && (was.Phase == "armed" || was.Phase == "running")) throw new Exception("встановлення вже заплановане");
                var s = io.PrepareRehearsal(x => { });
                DrvSetup.Arm(io, s); Engine.Log("driver setup rehearsal armed"); if (io.Run("shutdown.exe", "/r /t 5 /d p:2:4", 1) != 0) { DrvSetup.Cancel(io); SetupPc.Clean(); throw new Exception("Windows не дозволила перезапуск"); }
            }, "ПК перезапускається на репетицію.");
        }
        public const string RehearsalAsk = "Перезапустити ПК на репетицію?\n\nДрайвер не чіпаємо: нічого не завантажується, не видаляється й не ставиться.\n\n• ПК перезапуститься 2 рази, разом кілька хвилин.\n• До входу 1-2 хвилини має бути чорний екран із кроками й «Не вимикай ПК». Не вводь пароль.\n• Потім увійди й відкрий цю саму програму: вона покаже результат.\n\nЯкщо екрана з кроками нема, просто зачекай 3 хвилини: ПК перезапуститься сам. Не перезапустився за 45 хвилин: тримай кнопку живлення 10 секунд і ввімкни знову, репетиція не повториться.\n\nЗбережи роботу й закрий програми. Перезапустити?";
        // offered with the reason, never started by itself
        async Task Ordinary(string why, string version, string file, DrvItem d)
        {
            Engine.Log("driver setup refused: " + why);
            if (why.Contains("CS2") || why.Contains("не знайдено")) { Say("Не вийшло: " + why + "."); return; }
            if (Msg.Show(this, "Поставити драйвер звичайним способом?\n\nДо входу у Windows зараз не можна: " + why.TrimEnd('.') + ".\n\nЗвичайний спосіб ставить драйвер просто у Windows і не прибирає всіх залишків старого. Краще скасувати, усунути причину й спробувати знову.", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes) await InstallDriver(version, file, d);
        }
        // ---- full cleanup
        public UIElement CleanBox(string text, double height)
        {
            var t = new TextBlock { Text = text, FontSize = 13.5, Foreground = B("Ink"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 10, 14, 10) };
            return new Border { Background = B("Bg2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 12, 0, 0), Child = new ScrollViewer { MaxHeight = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = t } };
        }
        public const string CleanSub = "Завжди, перед кожним встановленням: програма прибирає старий драйвер із залишками, потім ставить новий начисто. Зникають старі копії, служби, NVIDIA App, кеш шейдерів, записи реєстру. Скидаються налаштування панелі NVIDIA, профілі ігор і власні роздільності";
        public static string CleanText(IEnumerable<CleanItem> l) { return "Що прибере повне очищення\n\nЗараз нічого не змінено, це лише перегляд. Скинуться налаштування панелі NVIDIA, профілі ігор, власні роздільності, яскравість і насиченість кольору. Разом рядків: " + l.Count(i => i.Group != null) + ", " + Cleaner.Mb(l.Sum(i => i.Bytes)) + "."; }
        async Task CleanShow()
        {
            List<CleanItem> l = null; List<string> kept = null; var c = new CleanOptions { KeepPhysX = !parts.PhysX };
            await Work("Шукаю залишки драйвера…", () => { var x = new Cleaner { Log = Engine.Log }; l = x.Look(c); l.AddRange(x.LookUser()); kept = x.Kept(c); if (x.HasUsbC()) kept.Add("Драйвер USB-C відеокарти, якщо в новому пакеті його немає"); }, "Нічого не змінено.");
            if (l != null) Msg.Show(this, CleanText(l), Title, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, CleanBox(Cleaner.List(l, kept), 300));
        }
        public static string Result(SetupState s)
        {
            var o = new System.Text.StringBuilder(); if (s.Kept != null && s.Kept.Count > 0) { o.AppendLine("Лишилось, " + s.Kept.Count); foreach (var x in s.Kept) o.AppendLine("   " + x); o.AppendLine(); } if (s.Gone != null) { o.AppendLine("Прибрано, " + s.Gone.Count); foreach (var x in s.Gone) o.AppendLine("   " + x); } return o.ToString().TrimEnd();
        }
        public static string ResultText(SetupState s) { return "Результат повного очищення\n\nПрибрано: " + s.Gone.Count + ". Лишилось: " + (s.Kept == null ? 0 : s.Kept.Count) + (s.Kept != null && s.Kept.Count > 0 ? ". Причина стоїть біля кожного рядка." : "."); }
        void OrdinaryPart(StackPanel p, Action<string, string, bool, Action<bool>> opt)
        {
            if (!drvOrdinary) { var t = Two("Повне очищення (як DDU)", CleanSub); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, Btn("Що буде прибрано…", false, CleanShow))); }
            if (!drvOrdinary && !drvFailed) return;                                  // the way out is shown only after the standard way has failed
            opt("Звичайне встановлення, без перезапуску на початку", "Запасний спосіб: звичайне чисте встановлення самої NVIDIA просто у Windows. Повного очищення в ньому немає, воно працює лише до входу", drvOrdinary, async v => { drvOrdinary = v; if (!v) drvWindow = false; await Go("Драйвер"); });
            if (drvOrdinary) opt("Показати вікно інсталятора NVIDIA", "Якщо тихе встановлення не спрацювало", drvWindow, v => drvWindow = v);
        }

        // ---- result of the last attempt and the way back
        public void SetupDemo() { setupShot = new SetupState { Phase = "restored", Version = "617.14", Old = "610.47", Message = "інсталятор NVIDIA повернув код 5", Full = true, Gone = new List<string> { "a", "b" }, Kept = new List<string>() }; setupWhy = "диск Windows захищений BitLocker"; }
        async Task SetupPart(StackPanel p)
        {
            var io = new SetupPc(); SetupState s = setupShot; string now = null, why = setupWhy; bool runs = false, copy = setupShot != null;
            if (setupShot == null) await Task.Run(() => { runs = SetupPc.ServiceRuns(); s = DrvSetup.Load(io); now = io.Card(); copy = io.HasOld; try { why = DrvSetup.Why(io.Facts(), false); } catch (Exception e) { why = "перевірка ПК не вдалася: " + e.Message; } }); else now = setupShot.Old;
            drvFailed = DrvSetup.Bad(s) && !s.Rehearsal;
            if (s != null)
            {
                p.Children.Add(H("Встановлення до входу")); bool wait = s.Phase == "armed", live = runs || s.Phase == "running"; var b = new WrapPanel(); if (setupShot == null && why == null && !wait && !live) { var again = Btn("Репетиція…", false, Rehearse); again.Margin = new Thickness(0, 0, 10, 0); b.Children.Add(again); }
                if (wait && !live) b.Children.Add(Btn("Скасувати", false, async () => { await Work("Скасовую…", () => { io.Run("shutdown.exe", "/a", 1); DrvSetup.Cancel(io); SetupPc.Clean(); }, "Скасовано. ПК не змінено."); await Go("Драйвер"); }));
                else if (!live)
                {
                    if (copy && s.Old != null && now != s.Old) { var back = Btn("Повернути попередній", DrvSetup.Bad(s), () => SetupBack(s)); back.Margin = new Thickness(0, 0, 10, 0); b.Children.Add(back); }
                    if (s.Gone != null) { var what = Btn("Що прибрано…", false, () => { Msg.Show(this, ResultText(s), Title, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, CleanBox(Result(s), 300)); return Task.FromResult(0); }); what.Margin = new Thickness(0, 0, 10, 0); b.Children.Add(what); }
                    b.Children.Add(Btn("Прибрати запис", false, async () => { if (Msg.Show(this, "Видалити запис про встановлення?\n\nРазом із ним зникне копія попереднього драйвера" + (s.Old == null ? "" : " " + s.Old) + ". Поточний драйвер лишиться.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; await Work("Прибираю…", () => { DrvSetup.Cancel(io); SetupPc.Clean(); }, "Запис і копію прибрано."); await Go("Драйвер"); }));
                }
                var t = Two(live ? "Встановлення ще триває. Не вимикай ПК." : wait ? (s.Rehearsal ? "Репетиція почнеться під час наступного перезапуску" : "Драйвер " + s.Version + " стане під час наступного перезапуску") : DrvSetup.Report(s, now), live ? null : wait ? "Якщо перезапуск не почався, перезапусти ПК сам протягом години або скасуй" : "Журнал: Drivers\\setup\\log.txt у папці програми"); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, b));
            }
            else if (why == null) { p.Children.Add(H("Встановлення до входу")); var t = Two("Репетиція без драйвера", "Два перезапуски й екран до входу, як під час справжнього встановлення. Драйвер лишається як є"); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, Btn("Репетиція…", false, Rehearse))); }
            if (why != null) { var t = Two("Встановлення до входу зараз недоступне", char.ToUpper(why[0]) + why.Substring(1).TrimEnd('.') + ". Усунь причину: без цього способу повного очищення не буде."); t.Margin = new Thickness(0); ((TextBlock)t.Children[0]).Foreground = B("Warn"); p.Children.Add(Row(null, t, null)); }
        }
        async Task SetupBack(SetupState s)
        {
            if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2."); return; }
            if (Msg.Show(this, "Повернути драйвер " + s.Old + "?\n\nПрограма прибере поточний драйвер і поставить збережену копію попереднього. Екран може кілька разів погаснути. Збережи роботу.\n\nПовертається сам драйвер. " + (s.Full ? "Налаштування панелі, профілі ігор, NVIDIA App і PhysX, прибрані повним очищенням, не повернуться." : "Панель керування й PhysX лишаються як є."), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            await DriverJob("Повертаю попередній драйвер…", () =>
            {
                Installing = true; var io = new SetupPc(); Safety.Before("повернення попереднього драйвера NVIDIA"); var was = io.Card(); DrvSetup.Back(io, s, 60);
                Journal.Add("Драйвер", "Повернення попереднього драйвера NVIDIA", "Було " + (was ?? "немає") + ", стало " + s.Old, 2, null); Dispatcher.Invoke(new Action(NeedReboot));
            }, "Драйвер " + s.Old + " повернуто. Перезавантаж ПК.");
        }
        // first start of the program after the attempt
        async Task SetupRecover()
        {
            SetupState s = null; string now = null; var io = new SetupPc();
            await Task.Run(() => { s = DrvSetup.Load(io); if (s == null) return; s = DrvSetup.Recover(io, SetupPc.ServiceRuns()); now = io.Card(); });
            if (s == null || s.Phase == "armed" || s.Phase == "running" || s.Reported) return;
            string text = DrvSetup.Report(s, now); bool ok = s.Phase == "done" && now == s.Version;
            await Task.Run(() =>
            {
                Engine.Log("driver setup result: " + s.Phase + ", " + text); if (s.Phase != "refused" && !s.Rehearsal) Journal.Add("Драйвер", "Встановлення драйвера NVIDIA до входу", "Було " + (s.Old ?? "немає") + ", стало " + (now ?? "базовий драйвер Windows"), 2, null);
                // settings of this person: before the sign-in nobody's registry is loaded
                if (ok && s.Full) { var x = new Cleaner { Log = Engine.Log }; foreach (var i in x.LookUser()) { string bad; try { bad = x.Erase(i, new CleanOptions(), 1); } catch (Exception e) { bad = e.Message; } (bad == null ? s.Gone : s.Kept).Add(i.Group + ": " + i.Shown + (bad == null ? "" : " (" + bad + ")")); } text = DrvSetup.Report(s, now); }
                // the NVIDIA profile needs a signed-in user on some PCs; everything already set is skipped
                if (ok && s.Tweaks) try { using (Safety.Once("налаштування після драйвера NVIDIA")) Drv.After(new List<Dev>(), s.HadP0); } catch (Exception e) { Engine.Log("after driver: " + e.Message); }
                try { if (Directory.Exists(io.New)) Directory.Delete(io.New, true); } catch (Exception e) { Engine.Log("setup folder: " + e.Message); }
                s.Reported = true; DrvSetup.Save(io, s);
            });
            await Go("Драйвер"); Say(text); if (s.Rehearsal) { Msg.Show(this, text + "\n\nЧи був до входу екран із кроками, знаєш лише ти. Якщо його не було, напиши про це.", Title, MessageBoxButton.OK, s.Phase == "rehearsed" ? MessageBoxImage.Information : MessageBoxImage.Warning); return; }
            Msg.Show(this, text + (ok ? "\n\nКопія попереднього драйвера збережена. Якщо щось не так, натисни «Повернути попередній» у розділі «Драйвер»." : "\n\nУ розділі «Драйвер» можна " + (io.HasOld && s.Old != null && now != s.Old ? "повернути попередній драйвер або " : "") + "спробувати ще раз. Там з'явився і запасний звичайний спосіб, без повного очищення."), Title, MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning, MessageBoxResult.OK, s.Gone == null ? null : CleanBox(Result(s), 220));
            if (!ok) await Go("Драйвер");
        }
    }
}
