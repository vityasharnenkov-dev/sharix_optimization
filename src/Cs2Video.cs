// The CS2 graphics page: reads cs2_video.txt, explains every setting, changes only the chosen ones.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Sharix
{
    // the game's own files: every byte the program does not mean to change stays the same
    public static class Cs2File
    {
        static readonly Encoding Raw = Encoding.GetEncoding(28591);
        public static Func<bool> Playing = () => { var p = Process.GetProcessesByName("cs2"); foreach (var x in p) x.Dispose(); return p.Length > 0; };      // replaced in self-tests
        public static void Closed() { if (Playing()) throw new Exception("спершу закрий CS2"); }
        public static string Read(string f) { return File.ReadAllText(f, Raw); }
        // the new text is complete on the disk before it takes the place of the old one
        public static void Write(string f, string text)
        {
            var tmp = f + ".sharix.tmp"; try { using (var s = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { var b = Raw.GetBytes(text); s.Write(b, 0, b.Length); s.Flush(true); } if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); } finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    public class VideoOpt { public string Name, Cost; public Dictionary<string, string> Set = new Dictionary<string, string>(); }
    public class VideoItem { public string Id, Title, Text; public List<VideoOpt> Opts = new List<VideoOpt>(); public int[] Preset; }

    public static class Cs2Video
    {
        public const string Bak = ".sharix-graphics.bak"; public static readonly string[] Presets = { "Максимум FPS", "Баланс", "Якість" };
        // "key=value;key=value|name|cost"
        static VideoItem I(string id, string title, string text, int[] preset, params string[] opts)
        {
            var i = new VideoItem { Id = id, Title = title, Text = text, Preset = preset }; foreach (var o in opts) { var p = o.Split('|'); var v = new VideoOpt { Name = p[1], Cost = p.Length > 2 ? p[2] : null }; foreach (var kv in p[0].Split(';')) { var q = kv.Split('='); v.Set[q[0]] = q[1]; } i.Opts.Add(v); } return i;
        }
        // values and names: the game's own menu layout and its four video_defaults files (video version 17)
        // costs: github.com/9Erza/CS2-Optimization-Guide, average FPS against everything on the lowest level (979.5), 7800X3D + RX 9070 XT, 1280x960, benchmark map, 3 runs, April 2026
        public static List<VideoItem> All()
        {
            return new List<VideoItem> {
                I("shadow", "Загальна якість тіней", "Чіткість тіней на землі й стінах", new[] { 0, 1, 2 }, "videocfg_shadow_quality=0|Низько", "videocfg_shadow_quality=1|Середньо|−1,9%", "videocfg_shadow_quality=2|Високо|−4,8%", "videocfg_shadow_quality=3|Дуже високо|−10%"),
                I("dynamic", "Динамічні тіні", "Чи видно тіні гравців від ламп у приміщенні. Лишай «Усі»: тінь видає суперника за рогом", new[] { 1, 1, 1 }, "videocfg_dynamic_shadows=0|Лише сонце", "videocfg_dynamic_shadows=1|Усі|−0,6%"),
                I("particle", "Деталізація часток", "Іскри, дим, вибухи, вогонь. Від «Високо» сильніше просідають найважчі моменти", new[] { 0, 0, 2 }, "videocfg_particle_detail=0|Низько", "videocfg_particle_detail=1|Середньо|−3,9%", "videocfg_particle_detail=2|Високо|−4%", "videocfg_particle_detail=3|Дуже високо|−9,6%"),
                I("aa", "Згладжування країв", "Прибирає сходинки на краях предметів", new[] { 0, 2, 3 }, "msaa_samples=0;r_csgo_cmaa_enable=0|Вимкнено", "msaa_samples=0;r_csgo_cmaa_enable=1|CMAA2|−1%", "msaa_samples=2;r_csgo_cmaa_enable=0|2x MSAA|−4%", "msaa_samples=4;r_csgo_cmaa_enable=0|4x MSAA|−6%", "msaa_samples=8;r_csgo_cmaa_enable=0|8x MSAA|−12%"),
                I("texture", "Моделі й текстури", "Чіткість поверхонь, зброї та гравців. Займає відеопам'ять", new[] { 0, 1, 2 }, "videocfg_texture_detail=0|Низько", "videocfg_texture_detail=1|Середньо|−3%", "videocfg_texture_detail=2|Високо|−5,5%"),
                I("filter", "Фільтрування текстур", "Чіткість підлоги й стін під кутом", new[] { 0, 2, 5 }, "r_texturefilteringquality=0|Білінійне", "r_texturefilteringquality=1|Трилінійне|−2,7%", "r_texturefilteringquality=2|2X|−0,4%", "r_texturefilteringquality=3|4X|−1,5%", "r_texturefilteringquality=4|8X|−0,8%", "r_texturefilteringquality=5|16X|−1%"),
                I("shader", "Деталізація шейдерів", "Відблиски й складне світло на поверхнях", new[] { 0, 0, 1 }, "shaderquality=0|Низько", "shaderquality=1|Високо|−1,5%"),
                I("ao", "Затінення в кутах (AO)", "М'які тіні там, де сходяться стіни й предмети", new[] { 0, 0, 1 }, "videocfg_ao_detail=0|Вимкнено", "videocfg_ao_detail=2|Середньо|−0,9%", "videocfg_ao_detail=3|Високо|−0,8%"),
                I("hdr", "Високий динамічний діапазон", "Точність світлих і темних місць. «Швидкодія» дає трохи зерна", new[] { 0, 0, 1 }, "videocfg_hdr_detail=3|Швидкодія", "videocfg_hdr_detail=-1|Якість|−1,2%"),
                I("parallax", "Глибина поверхонь (Parallax)", "Об'єм снігу й деяких поверхонь. Замірів ціни немає", new[] { 0, 0, 1 }, "videocfg_parallax_detail=0|Вимкнено", "videocfg_parallax_detail=1|Увімкнено"),
                I("fsr", "FidelityFX Super Resolution", "Малює меншу картинку й розтягує її. Додає FPS, лише якщо гальмує відеокарта, а картинка мутніша", new[] { 0, 0, 0 }, "videocfg_fsr_detail=0|Вимкнено", "videocfg_fsr_detail=1|Ультраякість", "videocfg_fsr_detail=2|Якість", "videocfg_fsr_detail=3|Баланс", "videocfg_fsr_detail=4|Швидкодія") };
        }
        // -1 = a value this program does not know, -2 = the game does not have this setting in its file
        public static int Now(VideoItem i, string t)
        {
            if (i.Opts[0].Set.Keys.Any(k => Scale.Value(t, k) == null)) return -2; return i.Opts.FindIndex(o => o.Set.All(k => Scale.Value(t, k.Key) == k.Value));
        }
        // want: setting id -> number of the option; missing settings are never added
        public static string Edit(string t, IDictionary<string, int> want, List<string> diff)
        {
            foreach (var i in All()) { int n, now = Now(i, t); if (now == -2 || !want.TryGetValue(i.Id, out n) || n < 0 || n >= i.Opts.Count || n == now) continue; foreach (var k in i.Opts[n].Set) t = Scale.With(t, k.Key, k.Value); if (diff != null) diff.Add(i.Title + ": " + (now < 0 ? "інше" : i.Opts[now].Name) + " → " + i.Opts[n].Name); } return t;
        }
        public static Dictionary<string, int> Preset(int level) { return All().ToDictionary(i => i.Id, i => i.Preset[level]); }
        public static int Level(string t) { for (int i = 0; i < Presets.Length; i++) if (Edit(t, Preset(i), null) == t) return i; return -1; }
        // only the graphics return from the copy: a resolution changed later stays
        public static string Back(string now, string copy) { foreach (var k in All().SelectMany(i => i.Opts[0].Set.Keys)) { var v = Scale.Value(copy, k); if (v != null) now = Scale.With(now, k, v); } return now; }

        public static List<string> Save(string f, IDictionary<string, int> want)
        {
            Cs2File.Closed(); var t = Cs2File.Read(f); var d = new List<string>(); var n = Edit(t, want, d); if (n == t) return d; Safety.Before("графіка CS2"); Cs2File.Closed(); if (!File.Exists(f + Bak)) File.Copy(f, f + Bak); Cs2File.Write(f, n); Journal.Add("Графіка CS2", "Змінено налаштувань: " + d.Count, string.Join("; ", d), 2, null); Engine.Log("CS2 graphics: " + d.Count + " changed"); return d;
        }
        public static void Undo(string f) { Cs2File.Closed(); Safety.Before("графіка CS2"); Cs2File.Write(f, Back(Cs2File.Read(f), Cs2File.Read(f + Bak))); File.Delete(f + Bak); Journal.Add("Графіка CS2", "Повернуто графіку, як була", null, 2, null); Engine.Log("CS2 graphics: back"); }
    }

    public partial class Shell
    {
        const string VideoPage = "Графіка CS2"; public static string VideoDemo;      // a sample file for pictures
        async Task<UIElement> VideoView()
        {
            string f = null, t = null; bool back = false, on = false; await Task.Run(() => { f = VideoDemo ?? Scale.VideoFile(); if (f == null) return; t = Cs2File.Read(f); back = File.Exists(f + Cs2Video.Bak); on = Cs2File.Playing(); });
            var p = Head(VideoPage, "Вибери потрібне й натисни «Записати». Роздільність, частота монітора й решта файлу не змінюються."); if (t == null) { p.Children.Add(Text("Файл налаштувань CS2 не знайдено. Запусти гру один раз і відкрий цей розділ знову.", 15, "Muted")); return p; }
            var want = new Dictionary<string, int>(); var sets = new List<Action<int>>(); Button save = null; var items = Cs2Video.All().Where(i => Cs2Video.Now(i, t) != -2).ToList(); Action upd = () => save.IsEnabled = Cs2Video.Edit(t, want, null) != t; int lv = Cs2Video.Level(t);
            Func<Func<List<string>>, string, Task> run = async (act, done) => { List<string> d = null; bool ok = await Work("Записую…", () => d = act(), ""); var said = status.Text; if (!ok) { Say(said); return; } await Go(VideoPage); Say(done.Replace("#", d.Count.ToString())); };
            var pick = new WrapPanel(); for (int k = 0; k < 3; k++) { int n = k; var c = new RadioButton { Content = Cs2Video.Presets[n], GroupName = "vpreset", Style = (Style)root.FindResource("Chip"), IsChecked = lv == n }; c.Click += (a, b) => { foreach (var kv in Cs2Video.Preset(n)) want[kv.Key] = kv.Value; for (int q = 0; q < items.Count; q++) sets[q](items[q].Preset[n]); upd(); Say("Вибрано «" + Cs2Video.Presets[n] + "». Ще не записано."); }; pick.Children.Add(c); }
            var pt = Two(lv < 0 ? "Зараз свої налаштування" : "Зараз: " + Cs2Video.Presets[lv], "Готовий набір лише позначає варіанти нижче. Їх можна поправити перед записом"); pt.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, pt, pick));
            var bs = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) }; save = Btn("Записати", true, () => run(() => Cs2Video.Save(f, want), "Записано змін: #. Діють з наступного запуску CS2.")); save.Margin = new Thickness(0, 0, 10, 0); bs.Children.Add(save);
            if (back) bs.Children.Add(Btn("Як було", false, async () => { if (Msg.Show(this, "Повернути графіку, яка була до першої зміни тут?\n\nРоздільність і частота монітора лишаться теперішні.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) await run(() => { Cs2Video.Undo(f); return new List<string>(); }, "Графіку повернуто, як була."); })); p.Children.Add(bs);
            if (on) { var w = Text("CS2 зараз запущена. Закрий її перед записом: гра перезаписує цей файл, коли закривається.", 14, "Warn"); w.Margin = new Thickness(2, 12, 0, 0); p.Children.Add(w); }
            p.Children.Add(H("Налаштування графіки")); foreach (var x in items)
            {
                var i = x; int now = Cs2Video.Now(i, t); var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 560 }; var all = new List<RadioButton>();
                for (int k = 0; k < i.Opts.Count; k++) { int n = k; var o = i.Opts[k]; var c = new RadioButton { Content = o.Name + (o.Cost == null ? "" : "  " + o.Cost), GroupName = "v" + i.Id, Style = (Style)root.FindResource("Chip"), IsChecked = k == now }; c.Click += (a, b) => { want[i.Id] = n; foreach (RadioButton q in pick.Children) q.IsChecked = false; upd(); }; all.Add(c); chips.Children.Add(c); }
                sets.Add(z => all[z].IsChecked = true);
                var two = Two(i.Title, i.Text + (now == -1 ? ". Зараз значення, якого програма не знає" : "")); two.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, two, chips));
            }
            upd(); var note = Text("Відсотки: приблизна ціна в FPS. Порівняно з найнижчим рівнем у 1280x960. Це чужий замір на іншому ПК (Ryzen 7 7800X3D і RX 9070 XT, по 3 прогони, квітень 2026), у тебе буде інакше. Різниці до 3% можуть бути похибкою. Де цифри немає, заміру ми не знайшли. Якщо FPS обмежує процесор, легша графіка майже нічого не дасть.", 14, "Muted"); note.Margin = new Thickness(2, 16, 0, 0); p.Children.Add(note); return p;
        }
    }
}
