// "Apply everything" on the tweaks page: the user sees the list first, one restore point, and an undo of exactly this batch.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    // Had = this tweak already had a backup of its own before the batch; Was = the values right before the batch
    public class BatchItem { public string Id, Title; public bool Had; public List<Saved> Was = new List<Saved>(); }
    public class BatchRec { public string At; public List<BatchItem> Items = new List<BatchItem>(); }
    public class BatchBad { public string Title, Why; }

    public static class Batch
    {
        public static string Key = @"SOFTWARE\SharixOptimization\Batch"; static JavaScriptSerializer Js { get { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; } }
        // things some people use every day: never chosen for them, even if one becomes recommended
        static readonly Dictionary<string, string> Used = new Dictionary<string, string> { { "xbox", "вимикає служби Xbox" }, { "print", "вимикає друк" }, { "toasts", "вимикає сповіщення" }, { "search", "сповільнює пошук" }, { "bgapps", "без сповіщень програм" }, { "wudrivers", "драйвери вручну" }, { "widgets", "прибирає віджети" } };
        static readonly HashSet<string> Weak = new HashSet<string> { "hvci", "mitig", "vbs" }, Never = new HashSet<string> { "vbs" };      // Never: not even offered in the list
        public static bool Weakens(Tweak t) { return t.Risk == "care" || Weak.Contains(t.Id); }
        public static bool Default(Tweak t) { return t.Recommended && t.Risk == "" && !Weakens(t) && !Used.ContainsKey(t.Id); }
        public static string Tag(Tweak t) { string s; return Weakens(t) ? "послаблює захист" : Default(t) ? "рекомендовано" : Used.TryGetValue(t.Id, out s) ? s : t.Risk == "test" ? "допомагає не всім" : "за бажанням"; }
        // recommended first, then the optional ones, the dangerous ones last; enabled and unsuitable ones are not offered
        public static List<Tweak> Offer(IEnumerable<Tweak> all, Func<Tweak, int> state) { return all.Where(t => !Never.Contains(t.Id)).Where(t => { int s = state(t); return s == 0 || s == 1; }).OrderBy(t => Default(t) ? 0 : Weakens(t) ? 2 : 1).ToList(); }

        static void Save(BatchRec b) { using (var k = Registry.LocalMachine.CreateSubKey(Key)) if (b == null || b.Items.Count == 0) k.DeleteValue("Last", false); else k.SetValue("Last", Js.Serialize(b)); }
        public static BatchRec Last() { try { var s = Engine.Read("HKLM", Key, "Last") as string; return s == null ? null : Js.Deserialize<BatchRec>(s); } catch (Exception e) { Engine.Log("batch: " + e.Message); return null; } }

        public static List<BatchBad> Apply(IList<Tweak> list, Action<int, Tweak> step)
        {
            var bad = new List<BatchBad>(); var b = new BatchRec { At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
            using (Safety.Once("усі вибрані твіки")) for (int i = 0; i < list.Count; i++)
            {
                var t = list[i]; step(i, t); BatchItem item = null; bool had = Engine.HasBackup(t.Id);
                // written down before the change itself, so an interrupted batch can be undone too
                try { Engine.Apply(t, was => { if (item == null) { item = new BatchItem { Id = t.Id, Title = t.Title, Had = had }; b.Items.Add(item); } item.Was = was; Save(b); }); }
                catch (Exception e) { bad.Add(new BatchBad { Title = t.Title, Why = e.Message.Trim().TrimEnd('.') }); Engine.Log("ERROR " + t.Id + " " + e); }
            }
            return bad;
        }
        public static List<BatchBad> Undo(IEnumerable<Tweak> all, Action<int, BatchItem> step)
        {
            var bad = new List<BatchBad>(); var b = Last(); if (b == null) return bad; var left = new List<BatchItem>(); int n = 0;
            using (Safety.Once("скасувати вибрані твіки")) foreach (var x in Enumerable.Reverse(b.Items).ToList())
            {
                step(n++, x); var t = all.FirstOrDefault(y => y.Id == x.Id);
                // switched off by hand since then: nothing of the batch is left there
                try { if (t == null) throw new Exception("цього твіка вже немає в програмі"); if (Engine.State(t) > 0) Engine.UndoTo(t, x.Was, !x.Had); } catch (Exception e) { left.Insert(0, x); bad.Add(new BatchBad { Title = x.Title, Why = e.Message.Trim().TrimEnd('.') }); Engine.Log("ERROR undo " + x.Id + " " + e); }
            }
            b.Items = left; Save(b); return bad;
        }
        public static string Summary(int all, List<BatchBad> bad, bool reboot, bool on)
        {
            return (bad.Count == 0 ? "Готово. " : bad.Count == all ? "Не вийшло. " : "Готово, але не все. ") + (on ? "Увімкнено: " : "Повернуто як було: ") + (all - bad.Count) + " з " + all + "." + (bad.Count == 0 ? "" : "\n\nНе вдалося:\n• " + string.Join("\n• ", bad.Select(x => x.Title + ": " + x.Why))) + (reboot && bad.Count < all ? "\n\nЧастина змін запрацює після перезавантаження ПК." : "");
        }
        public const string Ask = "Що ввімкнути\n\nПозначено те, що радимо всім. Решту додавай сам, якщо згоден із попередженням. Уже ввімкнене програма не чіпає, а старі значення збереже.\n\nЗастосувати?";
    }

    public partial class Shell
    {
        void BatchPart(StackPanel p, Dictionary<Tweak, int> st)
        {
            int n = Batch.Offer(tweaks, t => st[t]).Count(Batch.Default); var two = Two(n == 0 ? "Усе рекомендоване вже ввімкнено" : "Рекомендованих твіків ще не ввімкнено: " + n, "Спершу покаже список, і ти вибереш, що вмикати. Перед змінами створить точку відновлення"); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, Btn("Застосувати все автоматично", true, () => RunBatch())));
            var last = Batch.Last(); if (last == null || last.Items.Count == 0) return; var u = Two("Застосовано разом: " + last.Items.Count, When(last.At) + ". " + string.Join("; ", last.Items.Take(4).Select(x => x.Title)) + (last.Items.Count > 4 ? " та інші" : "")); u.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, u, Btn("Скасувати ці зміни", false, () => UndoBatch(last))));
        }
        // the list inside the question; the ticks go into the given set
        public UIElement BatchList(List<Tweak> offer, HashSet<Tweak> chosen)
        {
            var p = new StackPanel { Margin = new Thickness(0, 12, 10, 0) }; var boxes = new List<CheckBox>(); bool more = false; foreach (var x in offer)
            {
                var t = x; if (!Batch.Default(t) && !more) { more = true; var c = Text("За бажанням", 15, "Warn"); c.Margin = new Thickness(0, 18, 0, 4); p.Children.Add(c); } var sw = new CheckBox { IsChecked = Batch.Default(t) }; if (Batch.Default(t)) chosen.Add(t); System.Windows.Automation.AutomationProperties.SetName(sw, t.Title); sw.Click += (s, e) => { if (sw.IsChecked == true) chosen.Add(t); else chosen.Remove(t); };
                boxes.Add(sw); var tag = Text(Batch.Tag(t), 13, Batch.Weakens(t) ? "Warn" : "Muted"); tag.MaxWidth = 130; tag.TextAlignment = TextAlignment.Right; p.Children.Add(Row(sw, Two(t.Title, t.Text), tag));
            }
            if (boxes.Count > 1) p.Children.Insert(0, AllRow(boxes, null)); return p;
        }
        async Task RunBatch()
        {
            if (benchBusy || stressBusy || job != "") { Say("Зачекай, поки закінчиться поточна дія."); return; } var offer = await Task.Run(() => Batch.Offer(tweaks, Engine.State)); if (offer.Count == 0) { Say("Усі твіки вже ввімкнено."); return; }
            var chosen = new HashSet<Tweak>(); if (Msg.Show(this, Batch.Ask, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.None, BatchList(offer, chosen)) != MessageBoxResult.Yes) return; var list = offer.Where(chosen.Contains).ToList(); if (list.Count == 0) { Say("Нічого не вибрано."); return; }
            var weak = list.Where(Batch.Weakens).ToList(); if (weak.Count > 0 && Msg.Show(this, "Ти вибрав твіки, що послаблюють захист ПК\n\n• " + string.Join("\n• ", weak.Select(t => t.Title + ". " + t.Text)) + "\n\nЗастосувати?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            List<BatchBad> bad = null; if (!await Work("Застосовую…", () => bad = Batch.Apply(list, (i, t) => Dispatcher.BeginInvoke(new Action(() => Say("Твік " + (i + 1) + " з " + list.Count + ": " + t.Title)))), "Готово.")) return;
            bool reboot = list.Any(t => t.Reboot && !bad.Any(x => x.Title == t.Title)); if (reboot) NeedReboot(); await Go("Твіки"); BatchDone(Batch.Summary(list.Count, bad, reboot, true), bad);
        }
        async Task UndoBatch(BatchRec last)
        {
            if (Msg.Show(this, "Повернути як було до спільного застосування?\n\n• " + string.Join("\n• ", last.Items.Select(x => x.Title)) + "\n\nІнші твіки не зміняться.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return; int all = last.Items.Count;
            List<BatchBad> bad = null; if (!await Work("Повертаю…", () => bad = Batch.Undo(tweaks, (i, x) => Dispatcher.BeginInvoke(new Action(() => Say("Повертаю " + (i + 1) + " з " + all + ": " + x.Title)))), "Готово.")) return;
            bool reboot = tweaks.Any(t => t.Reboot && last.Items.Any(x => x.Id == t.Id)); if (reboot) NeedReboot(); await Go("Твіки"); BatchDone(Batch.Summary(all, bad, reboot, false), bad);
        }
        void BatchDone(string text, List<BatchBad> bad) { Say(text.Split('\n')[0]); Msg.Show(this, text, Title, MessageBoxButton.OK, bad.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information); }
    }

    // works on private test keys only; the real tweaks are looked at, never applied
    public static class BatchTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            var real = Catalog.Build(); var def = real.Where(Batch.Default).ToList(); ck("default choice weakens nothing", def.Count > 5 && !def.Any(Batch.Weakens) && !def.Any(t => t.Risk != "" || !t.Recommended)); ck("security tweaks known by name", new[] { "hvci", "mitig", "vbs" }.All(id => real.Where(t => t.Id == id).All(Batch.Weakens)));
            ck("even a recommended one is not chosen", !Batch.Default(new Tweak { Id = "x", Recommended = true, Risk = "care" }) && !Batch.Default(new Tweak { Id = "hvci", Recommended = true }) && !Batch.Default(new Tweak { Id = "mitig", Recommended = true })); ck("used features are not chosen", new[] { "xbox", "print", "toasts", "search" }.All(id => real.Any(t => t.Id == id) && !Batch.Default(new Tweak { Id = id, Recommended = true })));
            var off = Batch.Offer(real, t => 0); ck("dangerous ones are last, with a warning", Batch.Default(off[0]) && Batch.Weakens(off.Last()) && Batch.Tag(off.Last()) == "послаблює захист"); ck("enabled and unsuitable ones are not offered", Batch.Offer(real, t => t.Id == "timer" ? 2 : t.Id == "mouse" ? -1 : 1).Count == real.Count - 3); o.AppendLine("     by default: " + string.Join(", ", def.Select(t => t.Id)));

            const string T = @"Software\SharixBatchTest"; string store = Engine.Store, key = Batch.Key; Engine.Store = @"SOFTWARE\SharixOptimization\BatchSelfTest"; Batch.Key = @"SOFTWARE\SharixOptimization\BatchSelfTest2";
            Func<string, int, Op> op = (n, v) => new Op { Hive = "HKCU", Path = T, Name = n, Kind = RegistryValueKind.DWord, Value = v, Default = 77 }; Func<string, Op[], Tweak> tw = (id, ops) => new Tweak { Id = id, Title = id, Ops = ops.ToList() }; Func<string, object> get = n => Engine.Read("HKCU", T, n);
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(T)) { k.SetValue("a1", 5); k.SetValue("b1", 1); k.SetValue("b2", 6); k.SetValue("other", 3); k.SetValue("d1", 9); }
                string cust = "old"; var a = tw("a", new[] { op("a1", 1) }); var half = tw("half", new[] { op("b1", 1), op("b2", 1) }); var c = tw("c", new[] { op("c1", 1) }); c.CustomState = () => cust == "new"; c.CustomApply = () => { var w = cust; cust = "new"; return w; }; c.CustomUndo = d => cust = d; var fail = tw("fail", new[] { op("f1", 1) }); fail.CustomState = () => false; fail.CustomApply = () => { throw new Exception("навмисна помилка."); }; var other = tw("other", new[] { op("other", 1) }); var manual = tw("manual", new[] { op("d1", 1) }); var all = new[] { a, half, fail, c, other, manual };
                Engine.Apply(other); var steps = new List<string>(); var bad = Batch.Apply(new[] { a, half, fail, c, manual }, (i, t) => steps.Add(i + t.Id)); ck("one failure does not stop the rest", bad.Count == 1 && bad[0].Title == "fail" && bad[0].Why == "навмисна помилка" && Engine.State(a) == 2 && Engine.State(half) == 2 && Engine.State(c) == 2 && steps.Count == 5);
                ck("batch remembered", Batch.Last() != null && Batch.Last().Items.Count == 5); ck("summary names the failure", Batch.Summary(5, bad, true, true).Contains("4 з 5") && Batch.Summary(5, bad, true, true).Contains("fail: навмисна помилка") && Batch.Summary(5, bad, true, true).Contains("перезавантаження")); Engine.Undo(manual); using (var k = Registry.CurrentUser.CreateSubKey(T)) k.SetValue("d1", 42);
                bad = Batch.Undo(all, (i, x) => { }); ck("undo returns the values from before", bad.Count == 0 && Engine.Same(get("a1"), 5) && get("c1") == null && get("f1") == null && cust == "old"); ck("a half-enabled tweak is half-enabled again", Engine.Same(get("b1"), 1) && Engine.Same(get("b2"), 6)); ck("a tweak outside the batch stays on", Engine.State(other) == 2 && Engine.HasBackup("other")); ck("a tweak changed by hand is not touched", Engine.Same(get("d1"), 42)); ck("nothing left to undo", Batch.Last() == null && !Engine.HasBackup("a"));
                // a tweak with an older backup: the batch goes back to its own start, the older backup stays
                Engine.Apply(a); using (var k = Registry.CurrentUser.CreateSubKey(T)) k.SetValue("a1", 8); Batch.Apply(new[] { a }, (i, t) => { }); Batch.Undo(all, (i, x) => { }); ck("older backup kept", Engine.Same(get("a1"), 8) && Engine.HasBackup("a")); Engine.Undo(a); ck("and still works", Engine.Same(get("a1"), 5));
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(T, false); Registry.LocalMachine.DeleteSubKeyTree(Engine.Store, false); Registry.LocalMachine.DeleteSubKeyTree(Batch.Key, false); Engine.Store = store; Batch.Key = key; }
        }
    }
}
