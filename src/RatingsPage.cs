// What other people report about each NVIDIA driver, shown in the list of versions on "Драйвер". The table itself is in Ratings.cs. Nothing is chosen or installed because of a rating.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Sharix
{
    public enum Mark { Unknown, Good, Bad }
    public class Rating
    {
        public string Version, Reason, Checked; public Mark Mark; public string[] Links;
        public string Name { get { return Mark == Mark.Good ? "Stable" : Mark == Mark.Bad ? "Unstable" : "Мало даних"; } }
        // a sign beside the word, so the colour is never the only difference
        public string Sign { get { return Mark == Mark.Good ? "✓" : Mark == Mark.Bad ? "!" : "?"; } }
        public string Brush { get { return Mark == Mark.Good ? "Good" : Mark == Mark.Bad ? "Warn" : "Muted"; } }
    }

    public static partial class Ratings
    {
        static readonly Rating none = new Rating { Reason = "", Checked = "", Links = new string[0] };
        static readonly Dictionary<string, Rating> all = Table().ToDictionary(x => x.Version);
        // the reports were collected for Game Ready packages only; a Studio package is never given their verdict
        public static Rating For(string version, bool studio) { Rating r; return !studio && version != null && all.TryGetValue(version.Trim(), out r) ? r : none; }
        static Rating R(string version, Mark mark, string day, string reason, params string[] links) { return new Rating { Version = version, Mark = mark, Checked = day, Reason = reason, Links = links }; }
        public static IEnumerable<Rating> All { get { return all.Values; } }
    }

    public partial class Shell
    {
        // the first rows of the list belong to the first items, in the same order
        void Rated(StackPanel list, List<DrvItem> items)
        {
            var rows = list.Children.Cast<Border>().ToList();
            for (int i = 0; i < rows.Count; i++)
            {
                var two = ((Grid)rows[i].Child).Children.OfType<StackPanel>().First(); two.Children.Add(RatingLine(Ratings.For(items[i].Version, studio)));
            }
            var note = Text(studio ? "Відгуки зібрано лише про Game Ready, тому для Studio оцінок немає." : "Оцінки біля версій підсумовують чужі відгуки з форумів і преси. Це не гарантія: на твоєму ПК може бути інакше. Unstable: серйозні проблеми в багатьох людей або підтверджені NVIDIA. «Мало даних»: відгуків замало, вони різні або скарги лише на окремі ігри, карти чи дрібниці. Програма нічого не вибирає і не встановлює через оцінку.", 14, "Muted");
            note.Margin = new Thickness(2, 0, 0, 12); note.MaxWidth = 760; note.HorizontalAlignment = HorizontalAlignment.Left; list.Children.Insert(0, note);
        }
        UIElement RatingLine(Rating r)
        {
            var p = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; var t = Text("", 14, "Ink"); t.MaxWidth = 700; t.HorizontalAlignment = HorizontalAlignment.Left;
            t.Inlines.Add(new Run(r.Sign + "  " + r.Name) { Foreground = B(r.Brush), FontWeight = FontWeights.SemiBold }); p.Children.Add(t);
            if (r.Mark == Mark.Unknown && r.Links.Length == 0) return p;
            t.Inlines.Add(new Run(". " + r.Reason));
            var src = Text("Перевірено " + r.Checked + ". Джерела: ", 13, "Muted"); src.Margin = new Thickness(0, 4, 0, 0);
            for (int i = 0; i < r.Links.Length; i++)
            {
                var url = r.Links[i]; if (i > 0) src.Inlines.Add(new Run(", "));
                var h = new Hyperlink(new Run(Site(url))) { Foreground = B("Ink"), ToolTip = url, Focusable = true }; AutomationProperties.SetName(h, "Джерело про " + r.Version + ": " + Site(url));
                h.Click += (a, b) => { try { PeriScan.Open(url, ""); Say("Відкрив " + Site(url) + " у браузері."); } catch (Exception e) { Engine.Log("rating link: " + e.Message); Say("Не вдалося відкрити сторінку."); } };
                src.Inlines.Add(h);
            }
            p.Children.Add(src); return p;
        }
        public static string Site(string url)
        {
            var u = new Uri(url); var h = Regex.Replace(u.Host, @"^(www|old|forums?)\.", ""); return h == "nvidia.com" && u.AbsolutePath.Contains("/forums/") ? "форум NVIDIA" : h == "nvidia.custhelp.com" ? "підтримка NVIDIA" : h;
        }
    }

    public static class RatingsTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            var l = Ratings.All.ToList();
            ck("ratings: table filled", l.Count > 0); ck("ratings: version numbers", l.All(x => Regex.IsMatch(x.Version, @"^\d{3}\.\d{2}$")));
            ck("ratings: each version finds its own row", l.All(x => Ratings.For(x.Version, false).Version == x.Version));
            ck("ratings: reason, date, sources", l.All(x => x.Reason.EndsWith(".") && Regex.IsMatch(x.Checked, @"^\d\d\.\d\d\.\d{4}$") && x.Links.Length > 0 && x.Links.All(PeriScan.Safe) && x.Links.Distinct().Count() == x.Links.Length));
            ck("ratings: unknown versions", new[] { "999.99", "", null, "621.4", "621.470" }.All(v => Ratings.For(v, false).Mark == Mark.Unknown && Ratings.For(v, false).Name == "Мало даних"));
            ck("ratings: Studio gets no Game Ready verdict", l.All(x => Ratings.For(x.Version, true).Mark == Mark.Unknown));
            ck("ratings: words", l.All(x => x.Name == (x.Mark == Mark.Good ? "Stable" : x.Mark == Mark.Bad ? "Unstable" : "Мало даних")) && Ratings.For("617.42", false).Name == "Stable" && Ratings.For("621.47", false).Name == "Unstable" && Ratings.For("617.14", false).Name == "Мало даних");
            var c = Drv.Cached(false); if (c != null) { ck("ratings: all rows exist in the NVIDIA list", l.All(x => c.Any(d => d.Version == x.Version))); o.AppendLine("     of " + c.Count + ": " + string.Join(", ", c.GroupBy(d => Ratings.For(d.Version, false).Name).Select(g => g.Key + " " + g.Count()))); }
        }
    }
}
