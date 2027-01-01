// Overlays drawn over the game: what can be read reliably, and how to switch each one off by hand.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Sharix
{
    // On: true, false or null = cannot be read
    public class OverlayInfo { public string Name, State, How; public bool? On; public bool Gone; }

    public static class Overlay
    {
        // value at a path of nested blocks in a Steam settings file; null = not there
        public static string Vdf(string text, params string[] path)
        {
            var at = new List<string>(); string key = null; foreach (Match m in Regex.Matches(text ?? "", "\"((?:[^\"\\\\]|\\\\.)*)\"|[{}]"))
            {
                if (m.Value == "{") { at.Add(key ?? ""); key = null; continue; } if (m.Value == "}") { if (at.Count > 0) at.RemoveAt(at.Count - 1); key = null; continue; } if (key == null) { key = m.Groups[1].Value; continue; }
                // the first block is the name of the file itself
                if (at.Count == path.Length && string.Equals(key, path[path.Length - 1], StringComparison.OrdinalIgnoreCase) && at.Skip(1).SequenceEqual(path.Take(path.Length - 1), StringComparer.OrdinalIgnoreCase)) return m.Groups[1].Value; key = null;
            }
            return null;
        }
        // Steam writes the values only after they were changed once; until then both are on
        public static OverlayInfo Steam(string text)
        {
            var i = new OverlayInfo { Name = "Оверлей Steam", How = "Вимкнути: Steam, Бібліотека, правий клік на CS2, Властивості, Загальні, «Увімкнути оверлей Steam»" }; if (string.IsNullOrEmpty(text) || !text.Contains("{")) { i.State = "Файл налаштувань Steam не прочитано"; return i; }
            string all = Vdf(text, "system", "EnableGameOverlay"), one = Vdf(text, "apps", "730", "OverlayAppEnable") ?? Vdf(text, "Software", "Valve", "Steam", "apps", "730", "OverlayAppEnable"); i.On = all != "0" && one != "0"; i.State = all == "0" ? "Вимкнено для всіх ігор" : one == "0" ? "Вимкнено для CS2" : all == null && one == null ? "Увімкнено: у Steam так стоїть, поки його не вимкнули" : "Увімкнено"; return i;
        }
        static bool Runs(string name) { var l = Process.GetProcessesByName(name); foreach (var p in l) p.Dispose(); return l.Length > 0; }
        public static OverlayInfo Discord(bool there, bool runs)
        {
            if (!there) return new OverlayInfo { Name = "Оверлей Discord", On = false, Gone = true, State = "Discord не знайдено" }; return new OverlayInfo { Name = "Оверлей Discord", State = "Стан прочитати не можна: Discord не показує його іншим програмам. " + (runs ? "Discord зараз працює" : "Discord зараз не працює, тож і оверлею немає"), On = runs ? (bool?)null : false, How = "Перевірити й вимкнути: Discord, Налаштування користувача, Ігровий оверлей" };
        }
        public static OverlayInfo Nvidia(bool there, bool runs)
        {
            if (!there) return new OverlayInfo { Name = "Оверлей NVIDIA", On = false, Gone = true, State = "NVIDIA App і GeForce Experience не встановлено, тож оверлею немає" }; return new OverlayInfo { Name = "Оверлей NVIDIA", On = runs ? (bool?)true : null, State = runs ? "Процес оверлею зараз працює" : "Процес оверлею зараз не працює, але сам перемикач прочитати не можна", How = "Вимкнути: NVIDIA App, Налаштування, Функції, Оверлей. Якщо він потрібен, вимкни в ньому хоча б ігрові фільтри" };
        }
        public static List<OverlayInfo> Read()
        {
            string t = null; try { var v = Scale.VideoFile(); if (v != null) t = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(v), @"..\..\..\config\localconfig.vdf"))); } catch (Exception e) { Engine.Log("overlay steam: " + e.Message); }
            string loc = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86); bool d = Runs("Discord"), n = Runs("NVIDIA Overlay") || Runs("NVIDIA Share");
            return new List<OverlayInfo> { Steam(t), Discord(d || Directory.Exists(Path.Combine(loc, "Discord")), d), Nvidia(n || Directory.Exists(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA app")) || Directory.Exists(Path.Combine(x86, @"NVIDIA Corporation\NVIDIA GeForce Experience")) || Directory.Exists(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA GeForce Experience")), n) };
        }
    }

    public partial class Shell
    {
        async Task OverlayPart(StackPanel p)
        {
            var l = await Task.Run(() => Overlay.Read()); p.Children.Add(H("Оверлеї поверх гри")); var d = Text("Замірів, скільки FPS вони забирають у CS2, ми не знайшли. Відоме лише сповільнення деяких ігор через ігрові фільтри NVIDIA App. Програма оверлеї не перемикає: безпечного способу зробити це ззовні немає.", 14, "Muted"); d.Margin = new Thickness(0, 0, 0, 10); p.Children.Add(d);
            foreach (var x in l) { var t = Two(x.Name, x.State + (x.On != false && x.How != null ? "\n" + x.How : "")); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, Text(x.Gone ? "немає" : x.On == null ? "невідомо" : x.On == true ? "увімкнено" : "вимкнено", 15, x.On == null ? "Warn" : x.On == true ? "Ink" : "Good"))); }
        }
    }
}
