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
        bool drvOrdinary; SetupState setupShot; string setupWhy;

        // what the user reads before the restart
        public static string SetupAsk(string version, string old, string parts, bool tweaks, string point, bool errors)
        {
            return "Перезапустити ПК і встановити драйвер " + version + "?\n\n"
                + "Усе вже завантажено, підпис NVIDIA перевірено, точку відновлення створено." + (errors ? "\nУвага: за останні 7 днів Windows записала апаратні помилки. ПК може вимкнутися посеред роботи. Краще спершу усунь їх." : "") + "\n\n"
                + "Що буде:\n• ПК перезапуститься 2 рази: зараз і в кінці.\n• До входу у Windows програма прибере старий драйвер" + (old == null ? "" : " " + old) + ", поставить новий (" + parts + ")" + (tweaks ? " і поверне твої налаштування" : "") + ".\n• Орієнтовно 10-15 хвилин, найбільше 45. Екран може погаснути на хвилину або стати розмитим.\n• Пароль не вводь і ПК не вимикай, доки він не перезапуститься сам.\n\n"
                + "Якщо щось зависло:\n• Зачекай 45 хвилин: програма сама перезапустить ПК.\n• Не допомогло: тримай кнопку живлення 10 секунд і ввімкни ПК знову. Встановлення вдруге не почнеться, Windows запуститься звичайно. Відкрий цю програму, розділ «Драйвер», «Повернути попередній».\n• Екран лишився чорним: тричі вимкни ПК кнопкою під час запуску Windows, далі «Усунення несправностей», «Додаткові параметри», «Відновлення системи», точка «" + point + "».\n• Сфотографуй ці кроки телефоном.\n\n"
                + "Це дає чистіше встановлення, а не більше FPS само по собі. Спосіб новий, на різних ПК ще не перевірений. Збережи роботу. Продовжуючи, ти приймаєш ліцензію NVIDIA.\n\nПерезапустити?";
        }

        // the main button
        async Task DriverStart(string version, string file, DrvItem d)
        {
            if (drvOrdinary) { await InstallDriver(version, file, d); return; }
            if (job != "") { Say("Зачекай, поки закінчиться поточна дія."); return; }
            var io = new SetupPc(); var was = await Task.Run(() => DrvSetup.Load(io)); if (was != null && (was.Phase == "armed" || was.Phase == "running")) { Say("Встановлення вже заплановане або триває."); return; }
            string why = null; try { why = await Task.Run(() => DrvSetup.Why(io.Facts(), false)); } catch (Exception e) { why = "перевірка ПК не вдалася: " + e.Message; }
            if (why != null) { await Ordinary(why, version, file, d); return; }

            SetupState s = null; string fail = null; bool errors = false, stopped = false; string point = ""; var chosen = parts; bool tw = drvTweaks;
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
                    Installing = true; s = io.Prepare(file, chosen, tw, x => job = x);
                    try { errors = Stress.Whea(DateTime.UtcNow.AddDays(-7)).Count > 0; } catch (Exception e) { Engine.Log("whea: " + e.Message); }
                    var pt = Safety.Lister().FirstOrDefault(x => x.Name.StartsWith(Safety.Prefix)); if (pt != null) point = pt.Name;
                }
                catch (OperationCanceledException) { stopped = true; throw; }
                catch (Exception e) { fail = e.Message; throw; }
            }, "Усе готово до перезапуску.");
            if (stopped) return; if (s == null) { await Ordinary(fail ?? "підготовка не вдалася", version, file, d); return; }

            var l = new List<string> { "драйвер" }; if (chosen.Panel) l.Add("панель керування"); if (chosen.Audio) l.Add("звук через HDMI"); if (chosen.PhysX) l.Add("PhysX"); if (chosen.App) l.Add("NVIDIA App");
            if (Msg.Show(this, SetupAsk(s.Version, s.Old, string.Join(", ", l), tw, point, errors), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            { await Work("Прибираю підготовлені файли…", SetupPc.Clean, "Скасовано. ПК не змінено, завантажений драйвер лишився."); return; }
            string bad = null; await Work("Перезапускаю ПК…", () =>
            {
                try { DrvSetup.Arm(io, s); Engine.Log("driver setup armed: " + s.Version); if (io.Run("shutdown.exe", "/r /t 5 /d p:2:4", 1) != 0) { DrvSetup.Cancel(io); throw new Exception("Windows не дозволила перезапуск"); } } catch (Exception e) { bad = e.Message; throw; }
            }, "ПК перезапускається. Не вимикай його.");
            if (bad != null) { await Task.Run(() => { try { SetupPc.Clean(); } catch (Exception e) { Engine.Log("setup folder: " + e.Message); } }); await Ordinary(bad, version, file, d); }
        }
        // offered with the reason, never started by itself
        async Task Ordinary(string why, string version, string file, DrvItem d)
        {
            Engine.Log("driver setup refused: " + why);
            if (why.Contains("CS2") || why.Contains("не знайдено")) { Say("Не вийшло: " + why + "."); return; }
            if (Msg.Show(this, "Поставити драйвер звичайним способом?\n\nДо входу у Windows зараз не можна: " + why.TrimEnd('.') + ".\n\nЗвичайний спосіб ставить драйвер просто у Windows, без перезапуску на початку. Можна також скасувати, усунути причину й спробувати знову.", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes) await InstallDriver(version, file, d);
        }
        void OrdinaryPart(StackPanel p, Action<string, string, bool, Action<bool>> opt)
        {
            opt("Звичайне встановлення, без перезапуску на початку", "Запасний спосіб: драйвер ставиться просто у Windows. Стандартний спосіб робить це до входу, коли відеокартою ніхто не користується", drvOrdinary, async v => { drvOrdinary = v; if (!v) drvWindow = false; await Go("Драйвер"); });
            if (drvOrdinary) opt("Показати вікно інсталятора NVIDIA", "Якщо тихе встановлення не спрацювало", drvWindow, v => drvWindow = v);
        }

        // ---- result of the last attempt and the way back
        public void SetupDemo() { setupShot = new SetupState { Phase = "restored", Version = "617.14", Old = "610.47", Message = "інсталятор NVIDIA повернув код 5" }; setupWhy = "диск Windows захищений BitLocker"; }
        async Task SetupPart(StackPanel p)
        {
            var io = new SetupPc(); SetupState s = setupShot; string now = null, why = setupWhy; bool runs = false, copy = setupShot != null;
            if (setupShot == null) await Task.Run(() => { runs = SetupPc.ServiceRuns(); s = DrvSetup.Load(io); now = io.Card(); copy = io.HasOld; try { why = DrvSetup.Why(io.Facts(), false); } catch (Exception e) { why = "перевірка ПК не вдалася: " + e.Message; } }); else now = setupShot.Old;
            if (s != null)
            {
                p.Children.Add(H("Встановлення до входу")); bool wait = s.Phase == "armed", live = runs || s.Phase == "running"; var b = new WrapPanel();
                if (wait && !live) b.Children.Add(Btn("Скасувати", false, async () => { await Work("Скасовую…", () => { io.Run("shutdown.exe", "/a", 1); DrvSetup.Cancel(io); SetupPc.Clean(); }, "Скасовано. ПК не змінено."); await Go("Драйвер"); }));
                else if (!live)
                {
                    if (copy && s.Old != null && now != s.Old) { var back = Btn("Повернути попередній", DrvSetup.Bad(s), () => SetupBack(s)); back.Margin = new Thickness(0, 0, 10, 0); b.Children.Add(back); }
                    b.Children.Add(Btn("Прибрати запис", false, async () => { if (Msg.Show(this, "Видалити запис про встановлення?\n\nРазом із ним зникне копія попереднього драйвера" + (s.Old == null ? "" : " " + s.Old) + ". Поточний драйвер лишиться.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; await Work("Прибираю…", () => { DrvSetup.Cancel(io); SetupPc.Clean(); }, "Запис і копію прибрано."); await Go("Драйвер"); }));
                }
                var t = Two(live ? "Встановлення ще триває. Не вимикай ПК." : wait ? "Драйвер " + s.Version + " стане під час наступного перезапуску" : DrvSetup.Report(s, now), live ? null : wait ? "Якщо перезапуск не почався, перезапусти ПК сам протягом години або скасуй" : "Журнал: Drivers\\setup\\log.txt у папці програми"); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, b));
            }
            if (why != null) { var t = Two("Встановлення до входу зараз недоступне", char.ToUpper(why[0]) + why.Substring(1).TrimEnd('.') + ". Програма запропонує звичайне встановлення."); t.Margin = new Thickness(0); ((TextBlock)t.Children[0]).Foreground = B("Warn"); p.Children.Add(Row(null, t, null)); }
        }
        async Task SetupBack(SetupState s)
        {
            if (Process.GetProcessesByName("cs2").Length > 0) { Say("Спершу закрий CS2."); return; }
            if (Msg.Show(this, "Повернути драйвер " + s.Old + "?\n\nПрограма прибере поточний драйвер і поставить збережену копію попереднього. Екран може кілька разів погаснути. Збережи роботу.\n\nПовертається сам драйвер. Панель керування й PhysX лишаються як є.", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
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
                Engine.Log("driver setup result: " + s.Phase + ", " + text); if (s.Phase != "refused") Journal.Add("Драйвер", "Встановлення драйвера NVIDIA до входу", "Було " + (s.Old ?? "немає") + ", стало " + (now ?? "базовий драйвер Windows"), 2, null);
                // the NVIDIA profile needs a signed-in user on some PCs; everything already set is skipped
                if (ok && s.Tweaks) try { using (Safety.Once("налаштування після драйвера NVIDIA")) Drv.After(new List<Dev>(), s.HadP0); } catch (Exception e) { Engine.Log("after driver: " + e.Message); }
                try { if (Directory.Exists(io.New)) Directory.Delete(io.New, true); } catch (Exception e) { Engine.Log("setup folder: " + e.Message); }
                s.Reported = true; DrvSetup.Save(io, s);
            });
            await Go("Драйвер"); Say(text);
            Msg.Show(this, text + (ok ? "\n\nКопія попереднього драйвера збережена. Якщо щось не так, натисни «Повернути попередній» у розділі «Драйвер»." : "\n\nУ розділі «Драйвер» можна " + (io.HasOld && s.Old != null && now != s.Old ? "повернути попередній драйвер або " : "") + "поставити драйвер звичайним способом."), Title, MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            if (!ok) { drvOrdinary = true; await Go("Драйвер"); }
        }
    }
}
