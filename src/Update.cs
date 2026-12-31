// Self-update: checks a signed description of the newest version, downloads it, verifies it and swaps the program file.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sharix
{
    public class NewVersion { public string version { get; set; } public string url { get; set; } public string sha256 { get; set; } public long size { get; set; } public string notes { get; set; } public string signature { get; set; } }

    public static class Updater
    {
        // the matching private key never leaves the author's PC, so a stolen GitHub account cannot push a program here
        public static string PublicKey = "<RSAKeyValue><Modulus>19gSd91DElslcinqAV0PS/K1vA+8F0yJrpVbdjX/Koo7GzxxdEMFIM0bgUt5UJQXBxSJzWF4BAgmBX1xPjFKdL3i+/ZhEohYCPfId3wTPd8TsZNP+PTQe7nKvAmXMj4nJ2HEIsLAZNLX1SqDJESmQQBizyCYoov2gEm9wuObIDQR6T8NvDBqDd2qQTbjoHzhyj+xcSh/WmG5ckVgeBX9ElkExmN0steQO3EDuttTd5hs7vqey4y2UZAKFkSxHCk+vjpdg83EyqXmB2YtmC/Vz5iC99CQhCx6HSOIDyoqTYfuWmZHGArxpF+IzJlJmUJ4hvYF3DngZ1cT1PgWlfLaqZZfQgg6GVRRCU0F6+/jEL0XWzWwUMHiB2LxiaB5EcxSgxJId0avFGHIJj5BhGK/K/OGw5Zf4fxiXeMD+vKhXh2d8H+RzLL6P17ACTy7/OeR9KorST7RIzAYlleLSKCvn/+CZevUThWyaifjKbDhaumYnGeFFDKBpQzzLeYJqaaB</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        public static string Feed = "https://raw.githubusercontent.com/vityasharnenkov-dev/sharix_optimization/main/update.json", Allowed = "https://raw.githubusercontent.com/vityasharnenkov-dev/sharix_optimization/refs/tags/v";
        const string Reg = @"SOFTWARE\SharixOptimization"; public static string Exe = Assembly.GetExecutingAssembly().Location, Stage = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sharix Optimization", "Update");
        public static Version Current = Assembly.GetExecutingAssembly().GetName().Version;
        public static string Show(Version v) { return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build); }
        public static bool Auto
        {
            get { return !Engine.Same(Engine.Read("HKLM", Reg, "AutoUpdate"), 0); }
            set { using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(Reg)) k.SetValue("AutoUpdate", value ? 1 : 0, RegistryValueKind.DWord); }
        }
        public static byte[] Signed(NewVersion n) { return Encoding.UTF8.GetBytes(n.version + "\n" + n.url + "\n" + n.sha256 + "\n" + n.size + "\n" + n.notes); }
        public static bool Genuine(NewVersion n)
        {
            try { using (var r = new RSACryptoServiceProvider(new CspParameters(24))) { r.PersistKeyInCsp = false; r.FromXmlString(PublicKey); return r.VerifyData(Signed(n), "SHA256", Convert.FromBase64String(n.signature)); } } catch (Exception e) { Engine.Log("update signature: " + e.Message); return false; }
        }
        static HttpWebRequest Ask(string url) { var r = (HttpWebRequest)WebRequest.Create(url); r.Timeout = r.ReadWriteTimeout = 20000; r.UserAgent = "SharixOptimization"; r.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore); return r; }

        // null = nothing newer
        public static NewVersion Check()
        {
            string t; using (var a = Ask(Feed + "?t=" + DateTime.UtcNow.Ticks / 600000000).GetResponse()) using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) t = s.ReadToEnd(); if (t.Length > 65536) throw new Exception("опис оновлення завеликий");
            var n = new JavaScriptSerializer().Deserialize<NewVersion>(t); Version v; if (n == null || !Version.TryParse(n.version, out v)) throw new Exception("опис оновлення пошкоджений"); if (v <= new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build))) return null;
            if (!Genuine(n)) throw new Exception("підпис оновлення не збігається, його відхилено"); if (!n.url.StartsWith(Allowed, StringComparison.Ordinal) || n.size < 1 || n.size > 200L << 20) throw new Exception("адреса оновлення не з офіційного сховища"); return n;
        }
        public static void Install(NewVersion n)
        {
            Directory.CreateDirectory(Stage); var part = Path.Combine(Stage, "new.exe");
            try
            {
                using (var a = Ask(n.url).GetResponse()) using (var s = a.GetResponseStream()) using (var f = File.Create(part)) { var b = new byte[81920]; int c; long all = 0; while ((c = s.Read(b, 0, b.Length)) > 0) { all += c; if (all > n.size) throw new Exception("файл оновлення більший, ніж заявлено"); f.Write(b, 0, c); } }
                using (var h = SHA256.Create()) using (var f = File.OpenRead(part)) if (f.Length != n.size || !string.Equals(BitConverter.ToString(h.ComputeHash(f)).Replace("-", ""), n.sha256, StringComparison.OrdinalIgnoreCase)) throw new Exception("файл оновлення пошкоджений");
                // Windows lets a running program be renamed, so the new file takes its place and starts next time
                var old = Exe + ".old"; if (File.Exists(old)) try { File.Delete(old); } catch (Exception) { old = Exe + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".old"; }
                File.Move(Exe, old); try { File.Copy(part, Exe); } catch (Exception) { try { if (File.Exists(Exe)) File.Delete(Exe); } catch (Exception) { } File.Move(old, Exe); throw; }
                Engine.Log("updated " + Show(Current) + " -> " + n.version); Journal.Add("Оновлення", "Оновлення програми", Show(Current) + " → " + n.version + (string.IsNullOrEmpty(n.notes) ? "" : ". " + n.notes), 0, null);
            }
            finally { try { if (File.Exists(part)) File.Delete(part); } catch (Exception) { } }
        }
        // removes the previous file and renews the small helpers that work without the window
        public static void AfterStart()
        {
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Exe), Path.GetFileName(Exe) + "*.old")) try { File.Delete(f); } catch (Exception) { }
            var last = Engine.Read("HKLM", Reg, "HelpersFrom") as string; if (last == Current.ToString()) return;
            try { if (TimerTask.Xml(TimerTask.OwnTask) != "") TimerTask.Install("SharixTimer.exe", TimerTask.OwnTask, "", false); int b = Cores.Background(); if (b > 0) Cores.Renew(b); } catch (Exception e) { Engine.Log("helpers: " + e.Message); }
            if (Installer.Here && Installer.Installed) Installer.Register();
            using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = r.CreateSubKey(Reg)) k.SetValue("HelpersFrom", Current.ToString());
        }
    }

    public partial class Shell
    {
        string updReady; bool updBusy;
        public void Updates() { UpdateLoop(); }
        async void UpdateLoop()
        {
            try { await Task.Run(() => Updater.AfterStart()); } catch (Exception e) { Engine.Log("after start: " + e.Message); }
            while (updReady == null) { if (await Task.Run(() => Updater.Auto)) await UpdateNow(false); await Task.Delay(TimeSpan.FromHours(3)); }
        }
        async Task UpdateNow(bool asked)
        {
            if (updBusy || updReady != null) return; updBusy = true; string said = null;
            try { var n = await Task.Run(() => Updater.Check()); if (n == null) said = "У тебе найновіша версія " + Updater.Show(Updater.Current) + "."; else { if (asked) Say("Завантажую версію " + n.version + "…"); await Task.Run(() => Updater.Install(n)); updReady = n.version; said = "Програму оновлено до " + n.version + ". Нова версія відкриється після перезапуску."; ShowRestart(); } }
            catch (WebException e) { Engine.Log("update: " + e.Message); said = "Не вдалося перевірити оновлення: немає зв'язку з GitHub."; } catch (Exception e) { Engine.Log("ERROR update: " + e.Message); said = "Оновлення не встановлено: " + e.Message + "."; }
            updBusy = false; if (asked || updReady != null) Say(said); if (updReady != null && nav["Огляд"].IsChecked == true && !stressBusy && job == "") { await Go("Огляд"); Say(said); }
        }
        void ShowRestart() { var b = (Button)root.FindName("Renew"); b.Content = "Перезапустити з версією " + updReady; b.Visibility = Visibility.Visible; }
        void Restart()
        {
            if (Installing || stressBusy || tuning || job != "") { Say("Зачекай, поки закінчиться поточна дія."); return; } Process.Start(new ProcessStartInfo(Updater.Exe) { UseShellExecute = true }); Application.Current.Shutdown();
        }
        async Task UpdatePart(StackPanel p)
        {
            bool on = await Task.Run(() => Updater.Auto); p.Children.Add(H("Оновлення")); var sw = new CheckBox { IsChecked = on }; System.Windows.Automation.AutomationProperties.SetName(sw, "Автоматичне оновлення"); sw.Click += async (s, e) => { bool v = sw.IsChecked == true; if (await Work("Зберігаю…", () => Updater.Auto = v, v ? "Програма оновлюватиметься сама." : "Автоматичне оновлення вимкнено.") && v) await UpdateNow(false); };
            p.Children.Add(Row(sw, Two("Оновлювати програму самостійно", "Версія " + Updater.Show(Updater.Current) + (updReady == null ? ". Перевіряє GitHub під час запуску й кожні 3 години" : ". Версію " + updReady + " вже встановлено, перезапусти програму")), updReady == null ? Btn("Перевірити зараз", false, () => UpdateNow(true)) : Btn("Перезапустити", true, () => { Restart(); return Task.FromResult(0); })));
        }
    }

    public static class UpdateTest
    {
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            string dir = Path.Combine(Path.GetTempPath(), "SharixUpdateTest"), key = Updater.PublicKey, feed = Updater.Feed, ok = Updater.Allowed, exe = Updater.Exe, st = Updater.Stage; var cur = Updater.Current; if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir); var body = new byte[300000]; new Random(5).NextBytes(body); string json = ""; byte[] served = body;
            var l = new HttpListener(); l.Prefixes.Add("http://localhost:53691/"); l.Start(); var th = new Thread(() => { try { while (true) { var c = l.GetContext(); var b = c.Request.Url.AbsolutePath == "/update.json" ? Encoding.UTF8.GetBytes(json) : served; c.Response.ContentLength64 = b.Length; try { c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } catch (Exception) { } } } catch (Exception) { } }) { IsBackground = true }; th.Start();
            try
            {
                using (var rsa = new RSACryptoServiceProvider(2048, new CspParameters(24))) using (var sha = SHA256.Create())
                {
                    rsa.PersistKeyInCsp = false; Updater.PublicKey = rsa.ToXmlString(false); Updater.Feed = "http://localhost:53691/update.json"; Updater.Allowed = "http://localhost:53691/v"; Updater.Exe = Path.Combine(dir, "Program One.exe"); Updater.Stage = Path.Combine(dir, "stage"); Updater.Current = new Version(1, 2, 0, 0); File.WriteAllText(Updater.Exe, "old");
                    Func<string, string, NewVersion> make = (v, url) => { var n = new NewVersion { version = v, url = url, size = body.Length, sha256 = BitConverter.ToString(sha.ComputeHash(body)).Replace("-", ""), notes = "тест" }; n.signature = Convert.ToBase64String(rsa.SignData(Updater.Signed(n), "SHA256")); return n; }; Action<NewVersion> put = n => json = new JavaScriptSerializer().Serialize(n); Func<Action, bool> bad = a => { try { a(); return false; } catch (Exception) { return true; } }; const string u = "http://localhost:53691/v1.3.0/p.exe";
                    put(make("1.2.0", u)); ck("same version: nothing to do", Updater.Check() == null); put(make("1.1.9", u)); ck("older version ignored", Updater.Check() == null); put(make("1.10.0", u)); ck("1.10 is newer than 1.2", Updater.Check() != null);
                    var f = make("1.3.0", u); f.sha256 = new string('0', 64); put(f); ck("changed description refused", bad(() => Updater.Check())); put(make("1.3.0", "http://localhost:53691/other/p.exe")); ck("foreign address refused", bad(() => Updater.Check()));
                    using (var other = new RSACryptoServiceProvider(2048, new CspParameters(24))) { other.PersistKeyInCsp = false; var x = make("1.3.0", u); x.signature = Convert.ToBase64String(other.SignData(Updater.Signed(x), "SHA256")); put(x); ck("someone else's key refused", bad(() => Updater.Check())); }
                    put(make("1.3.0", u)); var good = Updater.Check(); served = body.Take(1000).Concat(new byte[299000]).ToArray(); ck("changed file refused, old program stays", bad(() => Updater.Install(good)) && File.ReadAllText(Updater.Exe) == "old"); served = body.Concat(new byte[10]).ToArray(); ck("too long file refused", bad(() => Updater.Install(good)) && File.ReadAllText(Updater.Exe) == "old");
                    served = body; using (var hold = new FileStream(Updater.Exe, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) Updater.Install(good); ck("file replaced while in use", File.ReadAllBytes(Updater.Exe).SequenceEqual(body)); ck("previous file kept until next start", File.ReadAllText(Updater.Exe + ".old") == "old"); ck("nothing left in the work folder", Directory.GetFiles(Updater.Stage).Length == 0);
                }
            }
            finally { l.Stop(); Updater.PublicKey = key; Updater.Feed = feed; Updater.Allowed = ok; Updater.Exe = exe; Updater.Stage = st; Updater.Current = cur; Directory.Delete(dir, true); }
            using (var r = new RSACryptoServiceProvider(new CspParameters(24))) { r.PersistKeyInCsp = false; r.FromXmlString(Updater.PublicKey); ck("built-in key is public and strong", r.PublicOnly && r.KeySize >= 3072); }
        }
    }
}
