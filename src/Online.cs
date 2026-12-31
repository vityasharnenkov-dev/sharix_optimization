// Google sign-in through Supabase (PKCE, the answer comes back to this PC), a nickname of the player's own choice and the public FPS rating.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Sharix
{
    public class Mine1 { public double Avg, Low; public string From, At; }
    public static class Mine
    {
        // the newest result measured in the game itself; the in-app test has other numbers and never goes to the rating
        public static Mine1 Last(string game, List<BenchRec> history, List<Entry1> journal)
        {
            bool cs = game == "Counter-Strike 2"; var r = history.Where(x => x.Kind != null && x.M != null && (x.Kind == game || cs && x.Kind.StartsWith("CS2, ")) && History.Get(x, "Середній FPS") > 0 && History.Get(x, "P1") > 0).OrderBy(x => x.At, StringComparer.Ordinal).LastOrDefault();
            if (r != null) return new Mine1 { Avg = History.Get(r, "Середній FPS"), Low = History.Get(r, "P1"), From = r.Kind, At = r.At };
            var e = cs ? journal.LastOrDefault(x => x.What == "Бенчмарк" && x.Avg > 0) : null; return e == null ? null : new Mine1 { Avg = e.Avg, Low = e.Low, From = "записано вручну в журналі", At = e.At };
        }
    }

    public class Score1 { public string Nick, User, Game, Cpu, Gpu, Ram, Res; public double Avg, Low; public DateTime At; }

    public static class Online
    {
        // both values are public; the database rules in online/schema.sql protect the data
        public static string Url = "https://aguhtkmnzofukblzrzcn.supabase.co", Key = "sb_publishable_lkFqoT1B2iw3agEEakQ1Vg_hJ5jLibq";
        public const int Port = 53682;
        public static bool Ready { get { return Url != "" && Key != ""; } }
        public static string Nick, UserId; static string access; static DateTime until;
        public static string Store = Path.Combine(Path.GetDirectoryName(Engine.LogFile), "session.bin");
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 8 << 20 };

        static string B64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        static byte[] Rnd(int n) { var b = new byte[n]; using (var r = new RNGCryptoServiceProvider()) r.GetBytes(b); return b; }

        static string Send(string method, string path, object body, bool signed)
        {
            var r = (HttpWebRequest)WebRequest.Create(Url.TrimEnd('/') + path); r.Method = method; r.Timeout = r.ReadWriteTimeout = 20000; r.AllowAutoRedirect = false; r.Accept = "application/json"; r.Headers["apikey"] = Key;
            if (signed) r.Headers["Authorization"] = "Bearer " + access;
            if (path.StartsWith("/rest/") && method != "GET") r.Headers["Prefer"] = "return=minimal";
            if (body != null) { var b = Encoding.UTF8.GetBytes(js.Serialize(body)); r.ContentType = "application/json"; r.ContentLength = b.Length; using (var s = r.GetRequestStream()) s.Write(b, 0, b.Length); }
            try { using (var a = r.GetResponse()) using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd(); }
            catch (WebException e)
            {
                var a = e.Response as HttpWebResponse; if (a == null) throw new Exception("сервер рейтингу не відповідає"); string t; using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) t = s.ReadToEnd();
                Engine.Log("online " + (int)a.StatusCode + " " + path.Split('?')[0] + ": " + Regex.Match(t, "\"(?:message|msg|error_description|error_code)\"\\s*:\\s*\"([^\"]*)\"").Groups[1].Value);
                if (t.Contains("daily limit")) throw new Exception("за добу можна додати не більше 20 результатів"); if (t.Contains("nick taken")) throw new Exception("цей нік уже зайнятий"); if (t.Contains("nick first")) throw new Exception("спершу вибери нік"); if ((int)a.StatusCode == 401) throw new UnauthorizedAccessException("увійди ще раз"); throw new Exception("сервер рейтингу відмовив (код " + (int)a.StatusCode + ")");
            }
        }

        // ---- session: the refresh token is encrypted for this Windows user
        static void Take(string json)
        {
            var d = js.Deserialize<Dictionary<string, object>>(json); var u = (Dictionary<string, object>)d["user"]; 
            access = Convert.ToString(d["access_token"]); until = DateTime.UtcNow.AddSeconds(Convert.ToInt32(d["expires_in"]) - 60); UserId = Convert.ToString(u["id"]);
            Directory.CreateDirectory(Path.GetDirectoryName(Store)); File.WriteAllBytes(Store, ProtectedData.Protect(Encoding.UTF8.GetBytes(Convert.ToString(d["refresh_token"])), null, DataProtectionScope.CurrentUser));
        }
        // "" = not chosen yet, null = could not be read. The name in the Google account is never used
        static void LoadNick() { try { var l = js.Deserialize<List<Dictionary<string, object>>>(Send("GET", "/rest/v1/players?select=nick&user_id=eq." + UserId, null, true)); Nick = l.Count == 0 ? "" : Convert.ToString(l[0]["nick"]); } catch (Exception e) { Nick = null; Engine.Log("nick: " + e.Message); } }
        public static bool GoodNick(string s) { return s != null && s.Length >= 2 && s.Length <= 20 && !Regex.IsMatch(s, @"[\p{C}<>@]"); }
        public static void SetNick(string s) { s = Regex.Replace(s ?? "", @"\s+", " ").Trim(); if (!GoodNick(s)) throw new Exception("нік має бути від 2 до 20 символів, без < > @"); if (!Resume()) throw new Exception("спершу увійди через Google"); Send("POST", "/rest/v1/rpc/set_nick", new Dictionary<string, object> { { "new_nick", s } }, true); Nick = s; Engine.Log("rating: nick set"); }
        // true = signed in; renews the short-lived token when needed
        public static bool Resume()
        {
            if (!Ready) return false; if (access != null && DateTime.UtcNow < until) { if (Nick == null) LoadNick(); return true; } if (!File.Exists(Store)) return false;
            string token; try { token = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Store), null, DataProtectionScope.CurrentUser)); } catch (Exception) { Forget(); return false; }
            try { Take(Send("POST", "/auth/v1/token?grant_type=refresh_token", new Dictionary<string, object> { { "refresh_token", token } }, false)); if (string.IsNullOrEmpty(Nick)) LoadNick(); return true; }
            catch (Exception e) { if (!e.Message.Contains("не відповідає")) Forget(); return false; }
        }
        static void Forget() { access = null; Nick = UserId = null; try { File.Delete(Store); } catch (IOException) { } }
        public static void SignOut() { try { if (access != null) Send("POST", "/auth/v1/logout?scope=local", null, true); } catch (Exception) { } Forget(); }

        // ---- sign-in: the browser returns a one-time code that is useless without the secret kept here
        public static void SignIn(Action<string> open, CancellationToken stop)
        {
            string secret = B64(Rnd(48)), hash; using (var s = SHA256.Create()) hash = B64(s.ComputeHash(Encoding.ASCII.GetBytes(secret))); string code = null, error = null;
            var l = new TcpListener(IPAddress.Loopback, Port); try { l.Start(); } catch (SocketException) { throw new Exception("порт " + Port + " зайнятий, перезапусти програму"); }
            try
            {
                open(Url.TrimEnd('/') + "/auth/v1/authorize?provider=google&redirect_to=" + Uri.EscapeDataString("http://localhost:" + Port + "/callback") + "&code_challenge=" + hash + "&code_challenge_method=s256"); var w = Stopwatch.StartNew();
                while (code == null && error == null)
                {
                    stop.ThrowIfCancellationRequested(); if (w.Elapsed.TotalMinutes > 3) throw new Exception("час на вхід вийшов"); if (!l.Pending()) { Thread.Sleep(100); continue; }
                    using (var c = l.AcceptTcpClient())
                        try
                        {
                            c.ReceiveTimeout = c.SendTimeout = 3000; var n = c.GetStream(); var b = new byte[8192]; int got = n.Read(b, 0, b.Length); var line = Encoding.ASCII.GetString(b, 0, got).Split('\r')[0]; var m = Regex.Match(line, @"^GET /callback\?(\S*) HTTP"); string text = "Not found", status = "404 Not Found";
                            if (m.Success)
                            {
                                var q = m.Groups[1].Value.Split('&').Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2).GroupBy(x => x[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1].Replace('+', ' '))); string v; if (q.TryGetValue("code", out v) && Regex.IsMatch(v, @"^[\w\-.~]{8,200}$")) code = v; else if (q.TryGetValue("error_description", out v) || q.TryGetValue("error", out v)) error = v;
                                status = "200 OK"; text = code != null ? "Вхід виконано. Повернись у Sharix Optimization." : "Вхід не вдався. Повернись у Sharix Optimization і спробуй ще раз.";
                            }
                            var html = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Sharix Optimization</title><body style='background:#070707;color:#f4f1f1;font:20px Segoe UI;display:grid;place-items:center;height:90vh'>" + text); var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + html.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"); n.Write(head, 0, head.Length); n.Write(html, 0, html.Length);
                        }
                        catch (IOException) { }
                }
            }
            finally { l.Stop(); }
            if (error != null) { Engine.Log("sign-in: " + error); throw new Exception("Google не підтвердив вхід"); }
            Take(Send("POST", "/auth/v1/token?grant_type=pkce", new Dictionary<string, object> { { "auth_code", code }, { "code_verifier", secret } }, false)); LoadNick(); Engine.Log("signed in");
        }

        // ---- rating
        static double Num(object o) { return Convert.ToDouble(o, CultureInfo.InvariantCulture); }
        public static List<Score1> Top(string game, string gpu, string res)
        {
            var q = "/rest/v1/leaderboard?select=*&game=eq." + Uri.EscapeDataString(game) + (gpu == null ? "" : "&gpu=eq." + Uri.EscapeDataString(gpu)) + (res == null ? "" : "&resolution=eq." + Uri.EscapeDataString(res)) + "&order=low_fps.desc,avg_fps.desc&limit=100";
            return js.Deserialize<List<Dictionary<string, object>>>(Send("GET", q, null, false)).Select(d => new Score1 { Nick = Convert.ToString(d["nick"]), User = Convert.ToString(d["user_id"]), Game = Convert.ToString(d["game"]), Avg = Num(d["avg_fps"]), Low = Num(d["low_fps"]), Cpu = Convert.ToString(d["cpu"]), Gpu = Convert.ToString(d["gpu"]), Ram = Convert.ToString(d["ram"]), Res = Convert.ToString(d["resolution"]), At = DateTime.Parse(Convert.ToString(d["created_at"]), CultureInfo.InvariantCulture) }).ToList();
        }
        public static void Add(Score1 s)
        {
            if (!Resume()) throw new Exception("спершу увійди через Google");
            Send("POST", "/rest/v1/results", new Dictionary<string, object> { { "game", s.Game }, { "avg_fps", s.Avg }, { "low_fps", s.Low }, { "cpu", s.Cpu }, { "gpu", s.Gpu }, { "ram", s.Ram }, { "resolution", s.Res } }, true); Engine.Log("rating: result sent");
        }
        public static void DeleteMine() { if (!Resume()) throw new Exception("спершу увійди через Google"); Send("DELETE", "/rest/v1/results?user_id=eq." + UserId, null, true); Send("DELETE", "/rest/v1/players?user_id=eq." + UserId, null, true); Nick = ""; Engine.Log("rating: own results and nick deleted"); }

        public static Score1 ThisPc()
        {
            Hw.Load(); Func<string, string> f = k => { var x = Hw.Facts.FirstOrDefault(y => y[0] == k); var v = x == null ? "" : x[1]; return v.Length > 80 ? v.Substring(0, 80) : v; }; var s = new Score1 { Cpu = Regex.Replace(f("Процесор"), @"\s+\d+-Core Processor|\(R\)|\(TM\)", ""), Gpu = f("Відеокарта").Replace("NVIDIA ", ""), Ram = f("Пам'ять"), Res = "" };
            var v0 = Scale.VideoFile(); if (v0 != null) { var t = File.ReadAllText(v0); s.Res = Scale.Value(t, "defaultres") + "x" + Scale.Value(t, "defaultresheight"); } return s;
        }
    }

    public partial class Shell
    {
        static readonly string[] rated = { "Counter-Strike 2", "Valorant", "Fortnite", "Dota 2", "PUBG", "Apex Legends", "League of Legends" };
        string rateGame = "Counter-Strike 2"; bool rateGpu, rateRes, editNick; CancellationTokenSource signStop;
        async Task<UIElement> RatingPage()
        {
            var p = Head("Рейтинг", "Результати всіх гравців за 1% low. Увійди через Google, щоб додати свій.");
            if (!Online.Ready) { p.Children.Add(Text("Рейтинг ще не під'єднано до сервера. Він запрацює в наступній версії.", 15, "Muted")); return p; }
            bool on = false; Score1 pc = null; List<Score1> top = null; string err = null;
            await Task.Run(() => { on = Online.Resume(); pc = Online.ThisPc(); try { top = Online.Top(rateGame, rateGpu ? pc.Gpu : null, rateRes ? pc.Res : null); } catch (Exception e) { err = e.Message; } });
            if (!on)
            {
                var b = Btn(signStop == null ? "Увійти через Google" : "Скасувати вхід", true, async () =>
                {
                    if (signStop != null) { signStop.Cancel(); return; } signStop = new CancellationTokenSource(); var c = signStop.Token; await Go("Рейтинг"); Say("Підтвердь вхід у браузері…"); string end;
                    try { await Task.Run(() => Online.SignIn(u => Process.Start("explorer.exe", "\"" + u + "\""), c)); end = string.IsNullOrEmpty(Online.Nick) ? "Вхід виконано. Вибери нік." : "Вхід виконано: " + Online.Nick + "."; } catch (OperationCanceledException) { end = "Вхід скасовано."; } catch (Exception e) { end = "Не вийшло увійти: " + e.Message; Engine.Log("sign-in failed: " + e.Message); }
                    signStop = null; await Go("Рейтинг"); Say(end); Activate();
                });
                var t = Two("Ти ще не увійшов", "Пароль вводиться на сайті Google, програма його не бачить. У рейтингу буде нік, який ти вибереш, а не ім'я чи пошта."); t.Margin = new Thickness(0, 0, 16, 0); p.Children.Add(Row(null, t, b));
            }
            else
            {
                bool pick = Online.Nick == "" || editNick; var t = Two(Online.Nick == "" ? "Вибери нік" : Online.Nick ?? "Нік не завантажився", Online.Nick == "" ? "Його побачать усі в рейтингу. Від 2 до 20 символів" : "Ти увійшов через Google"); t.Margin = new Thickness(0, 0, 16, 0); var r = new StackPanel { Orientation = Orientation.Horizontal };
                if (pick) { var nb = new TextBox { Width = 170, MaxLength = 20, Margin = new Thickness(0, 0, 10, 0), Text = Online.Nick ?? "", VerticalAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(nb, "Нік"); r.Children.Add(nb); var sv = Btn("Зберегти нік", true, async () => { var v = nb.Text; bool ok = await Work("Зберігаю нік…", () => Online.SetNick(v), ""); if (ok) { editNick = false; await Go("Рейтинг"); Say("Твій нік: " + Online.Nick + "."); } }); sv.Margin = new Thickness(0, 0, 10, 0); r.Children.Add(sv); } else { var ch = Btn("Змінити нік", false, async () => { editNick = true; await Go("Рейтинг"); }); ch.Margin = new Thickness(0, 0, 10, 0); r.Children.Add(ch); }
                if (Online.Nick != "") { var del = Btn("Видалити мої дані", false, async () => { if (Msg.Show(this, "Видалити з рейтингу всі твої результати й нік? Повернути їх не можна.", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return; bool ok = await Work("Видаляю…", Online.DeleteMine, ""); if (ok) { await Go("Рейтинг"); editNick = false; Say("Твої результати й нік видалено."); } }); del.Margin = new Thickness(0, 0, 10, 0); r.Children.Add(del); }
                r.Children.Add(Btn("Вийти", false, async () => { await Work("Виходжу…", Online.SignOut, ""); await Go("Рейтинг"); Say("Ти вийшов."); })); p.Children.Add(Row(null, t, r));
                if (!string.IsNullOrEmpty(Online.Nick)) { p.Children.Add(H("Додати свій результат")); var last = await Task.Run(() => Mine.Last(rateGame, History.Read(), Journal.Read())); var line = new StackPanel { Orientation = Orientation.Horizontal }; Func<string, double, TextBox> box = (s, v) => { var l = Text(s, 14, "Muted"); l.VerticalAlignment = VerticalAlignment.Center; l.Margin = new Thickness(0, 0, 8, 0); line.Children.Add(l); var b = new TextBox { Width = 80, Margin = new Thickness(0, 0, 14, 0), Text = v > 0 ? v.ToString("0.#") : "" }; System.Windows.Automation.AutomationProperties.SetName(b, s); line.Children.Add(b); return b; };
                var av = box("Середній FPS", last == null ? 0 : last.Avg); var lo = box("1% low", last == null ? 0 : last.Low);
                line.Children.Add(Btn("Надіслати", true, async () =>
                {
                    double a, l; if (!double.TryParse(av.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out a) || !double.TryParse(lo.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out l) || a < 10 || l < 5 || a > 2000 || l > a) { Say("Введи обидва числа, наприклад 420 і 210."); return; }
                    var s = new Score1 { Game = rateGame, Avg = Math.Round(a, 1), Low = Math.Round(l, 1), Cpu = pc.Cpu, Gpu = pc.Gpu, Ram = pc.Ram, Res = rateGame == "Counter-Strike 2" ? pc.Res : "" };
                    if (Msg.Show(this, "Додати в рейтинг? Це побачать усі.\n\n" + Online.Nick + ", " + s.Game + "\nСередній " + s.Avg + ", 1% low " + s.Low + "\n" + s.Cpu + "\n" + s.Gpu + "\n" + s.Ram + (s.Res == "" ? "" : "\n" + s.Res), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    bool ok = await Work("Надсилаю…", () => Online.Add(s), ""); if (ok) { await Go("Рейтинг"); Say("Результат додано."); }
                })); var it = Two(rateGame, pc.Cpu + ", " + pc.Gpu + (rateGame == "Counter-Strike 2" && pc.Res != "" ? ", " + pc.Res : "")); it.Margin = new Thickness(0, 0, 16, 0); var from = Text(last == null ? "Заміряй гру на сторінці «Бенчмарк» або впиши числа сам" : "Звідки числа: " + last.From + ", " + When(last.At) + ". Можна змінити", 13, "Muted"); from.Margin = new Thickness(0, 8, 0, 0); var fields = new StackPanel(); fields.Children.Add(line); fields.Children.Add(from); p.Children.Add(Row(null, it, fields)); }
            }
            p.Children.Add(H("Найкращі")); var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; Action<string, string, bool, Action> chip = (g, s, sel, act) => { var c = new RadioButton { Content = s, GroupName = g, Style = (Style)root.FindResource("Chip"), IsChecked = sel, Margin = new Thickness(0, 0, 0, 6) }; c.Click += async (q, e) => { act(); await Go("Рейтинг"); }; chips.Children.Add(c); };
            foreach (var x in rated) { var g = x; chip("rg", g, g == rateGame, () => { rateGame = g; if (g != "Counter-Strike 2") rateRes = false; }); } p.Children.Add(chips);
            var f1 = new CheckBox { Content = "Лише моя відеокарта", IsChecked = rateGpu, Margin = new Thickness(0, 0, 20, 0) }; f1.Click += async (s, e) => { rateGpu = f1.IsChecked == true; await Go("Рейтинг"); }; var f2 = new CheckBox { Content = "Лише моя роздільність", IsChecked = rateRes, IsEnabled = rateGame == "Counter-Strike 2" }; f2.Click += async (s, e) => { rateRes = f2.IsChecked == true; await Go("Рейтинг"); }; var fl = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) }; fl.Children.Add(f1); fl.Children.Add(f2); p.Children.Add(fl);
            if (err != null) { p.Children.Add(Text("Рейтинг не завантажився: " + err + ".", 15, "Warn")); return p; } int i = 0;
            foreach (var x in top)
            {
                bool me = x.User == Online.UserId; var n = Text((++i).ToString(), 19, i <= 3 ? "Accent" : "Muted"); n.Width = 40; var two = Two(x.Nick + (me ? " (ти)" : ""), string.Join(", ", new[] { x.Cpu, x.Gpu, x.Ram, x.Res }.Where(s => s != "")) + ". " + x.At.ToLocalTime().ToString("dd.MM.yyyy")); two.Margin = new Thickness(0, 0, 16, 0);
                var r = new StackPanel(); var a = Text(x.Low.ToString("0.#"), 19, me ? "Good" : "Ink"); a.HorizontalAlignment = HorizontalAlignment.Right; r.Children.Add(a); var b = Text("середній " + x.Avg.ToString("0.#"), 13, "Muted"); b.HorizontalAlignment = HorizontalAlignment.Right; r.Children.Add(b); p.Children.Add(Row(n, two, r));
            }
            if (top.Count == 0) p.Children.Add(Text("Тут ще немає результатів. Будь першим.", 15, "Muted"));
            p.Children.Add(new TextBlock { Text = "FPS гравці вводять самі, програма його не перевіряє.", Foreground = B("Muted"), Margin = new Thickness(2, 14, 0, 0) }); return p;
        }
    }

    // a pretend Supabase on this PC: checks the whole sign-in and rating exchange without the internet
    public static class OnlineTest
    {
        public class Mock : IDisposable
        {
            readonly TcpListener l = new TcpListener(IPAddress.Loopback, 0); public readonly List<string> Seen = new List<string>(); public string Nick1 = "", Challenge = "", Rows = "[]"; volatile bool stop; public string Url;
            public Mock()
            {
                l.Start(); Url = "http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port;
                new Thread(() => { while (!stop) try { using (var c = l.AcceptTcpClient()) Serve(c); } catch (Exception) { } }) { IsBackground = true }.Start();
            }
            void Serve(TcpClient c)
            {
                c.ReceiveTimeout = 3000; var n = c.GetStream(); var all = new MemoryStream(); var b = new byte[4096]; string t; int len, at;
                while (true) { int k = n.Read(b, 0, b.Length); if (k <= 0) return; all.Write(b, 0, k); t = Encoding.UTF8.GetString(all.ToArray()); at = t.IndexOf("\r\n\r\n"); if (at < 0) continue; var m = Regex.Match(t, @"(?i)content-length: (\d+)"); len = m.Success ? int.Parse(m.Groups[1].Value) : 0; if (all.Length >= at + 4 + len) break; if (Regex.IsMatch(t, "(?i)expect: 100")) { var g = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); n.Write(g, 0, g.Length); } }
                var line = t.Split('\r')[0]; var body = t.Substring(at + 4); lock (Seen) Seen.Add(line + " | " + body + " | " + Regex.Match(t, @"(?im)^authorization: (.*?)\r").Groups[1].Value + " | " + Regex.Match(t, @"(?im)^apikey: (.*?)\r").Groups[1].Value); string code = "200 OK", ans = "";
                const string user = "\"user\":{\"id\":\"u-1\",\"user_metadata\":{\"full_name\":\"plain\",\"email\":\"private@example.com\"}}";
                if (line.Contains("grant_type=pkce")) { var v = Regex.Match(body, "\"code_verifier\":\"([^\"]+)\"").Groups[1].Value; string h; using (var s = SHA256.Create()) h = Convert.ToBase64String(s.ComputeHash(Encoding.ASCII.GetBytes(v))).TrimEnd('=').Replace('+', '-').Replace('/', '_'); if (h == Challenge && body.Contains("good-code-1")) ans = "{\"access_token\":\"A1\",\"refresh_token\":\"R1\",\"expires_in\":30," + user + "}"; else { code = "400 Bad Request"; ans = "{\"msg\":\"bad verifier\"}"; } }
                else if (line.Contains("grant_type=refresh_token")) { if (body.Contains("R1")) ans = "{\"access_token\":\"A2\",\"refresh_token\":\"R2\",\"expires_in\":3600," + user + "}"; else { code = "400 Bad Request"; ans = "{}"; } }
                else if (line.StartsWith("GET /rest/v1/players")) ans = Nick1 == "" ? "[]" : "[{\"nick\":\"" + Nick1 + "\"}]"; else if (line.StartsWith("POST /rest/v1/rpc/set_nick")) { if (body.Contains("Taken")) { code = "400 Bad Request"; ans = "{\"message\":\"nick taken\"}"; } else { Nick1 = Regex.Match(body, "\"new_nick\":\"([^\"]*)\"").Groups[1].Value; code = "204 No Content"; } } else if (line.StartsWith("GET /rest/v1/leaderboard")) ans = Rows; else if (line.StartsWith("POST /rest/v1/results")) code = "201 Created"; else if (line.StartsWith("DELETE") || line.Contains("logout")) code = "204 No Content"; else code = "404 Not Found";
                var o = Encoding.UTF8.GetBytes(ans); var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + "\r\nContent-Type: application/json\r\nContent-Length: " + o.Length + "\r\nConnection: close\r\n\r\n"); n.Write(head, 0, head.Length); n.Write(o, 0, o.Length);
            }
            public void Dispose() { stop = true; l.Stop(); }
        }
        // plays the part of the browser after Google said yes
        public static void Browser(Mock m, string url, string query) { m.Challenge = Regex.Match(url, "code_challenge=([^&]+)").Groups[1].Value; Task.Run(() => { try { using (var w = new WebClient()) { try { w.DownloadString("http://localhost:" + Online.Port + "/favicon.ico"); } catch (WebException) { } w.DownloadString("http://localhost:" + Online.Port + "/callback?" + query); } } catch (Exception) { } }); }
        public static string Fill = "[{\"nick\":\"Тест\",\"user_id\":\"u-1\",\"game\":\"Counter-Strike 2\",\"avg_fps\":412.5,\"low_fps\":214.3,\"cpu\":\"AMD Ryzen 7 5800X\",\"gpu\":\"GeForce RTX 3060 Ti\",\"ram\":\"16 GB\",\"resolution\":\"1440x1080\",\"created_at\":\"2026-12-31T16:00:00.123456+00:00\"},{\"nick\":\"Player2\",\"user_id\":\"u-2\",\"game\":\"Counter-Strike 2\",\"avg_fps\":398,\"low_fps\":190,\"cpu\":\"Intel Core i5-13600K\",\"gpu\":\"GeForce RTX 4070\",\"ram\":\"32 GB\",\"resolution\":\"1280x960\",\"created_at\":\"2026-12-30T10:00:00+00:00\"}]";
        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            Func<string, string, double, double, BenchRec> rec = (kind, at, a, l) => new BenchRec { Kind = kind, At = at, M = new List<Metric> { new Metric { N = "Середній FPS", V = a }, new Metric { N = "P1", V = l } } };
            var hs = new List<BenchRec> { rec("CS2, мапа-бенчмарк", "2026-12-30 10:00:00", 600, 200), rec("CS2, мапа-бенчмарк", "2026-12-31 19:52:18", 681, 217.7), rec("Ігровий тест 3", "2026-12-31 20:00:00", 838, 308), rec("Dota 2", "2026-12-31 21:00:00", 300, 150) };
            var js1 = new List<Entry1> { new Entry1 { What = "Бенчмарк", At = "2026-12-29 10:00:00", Avg = 500, Low = 180 }, new Entry1 { What = "Ігровий тест 3", At = "2026-12-31 20:00:00", Avg = 838, Low = 308 } };
            var mi = Mine.Last("Counter-Strike 2", hs, js1); ck("rating takes the newest result from CS2 itself", mi != null && mi.Avg == 681 && mi.Low == 217.7 && mi.From == "CS2, мапа-бенчмарк" && mi.At == "2026-12-31 19:52:18");
            mi = Mine.Last("Counter-Strike 2", hs.Skip(2).ToList(), js1); ck("without it the journal is used, never the in-app test", mi != null && mi.Avg == 500 && mi.Low == 180);
            ck("other games get only their own numbers", Mine.Last("Dota 2", hs, js1).Avg == 300 && Mine.Last("Valorant", hs, js1) == null); ck("one name for 1% low", Frames.Shown("P1") == "1% low" && Frames.Shown("Оцінка") == "Оцінка");
            string u = Online.Url, k = Online.Key, st = Online.Store; Online.Store = Path.Combine(Path.GetTempPath(), "sharix-session-test.bin");
            using (var m = new Mock()) try
                {
                    Online.Url = m.Url; Online.Key = "pub"; string opened = null; ck("signed out at start", !Online.Resume());
                    Online.SignIn(x => { opened = x; Browser(m, x, "code=good-code-1"); }, CancellationToken.None); ck("sign-in with PKCE, the Google name is not used", Online.Nick == "" && Online.UserId == "u-1"); string ne = null; try { Online.SetNick("Taken"); } catch (Exception e) { ne = e.Message; } ck("taken nick refused", ne == "цей нік уже зайнятий" && Online.Nick == ""); Online.SetNick("  Test   One "); ck("own nick saved", Online.Nick == "Test One" && m.Nick1 == "Test One"); ck("bad nicks refused", !Online.GoodNick("a") && !Online.GoodNick("a@b.c") && !Online.GoodNick(new string('x', 21)) && Online.GoodNick("Гравець_1")); ck("google and local return address requested", opened.Contains("provider=google") && opened.Contains("redirect_to=http%3A%2F%2Flocalhost%3A53682%2Fcallback") && opened.Contains("code_challenge_method=s256"));
                    ck("token stored encrypted", !Encoding.UTF8.GetString(File.ReadAllBytes(Online.Store)).Contains("R1")); ck("expired token renewed", Online.Resume() && m.Seen.Any(x => x.Contains("grant_type=refresh_token")));
                    Online.Add(new Score1 { Game = "Counter-Strike 2", Avg = 412.5, Low = 214.3, Cpu = "c", Gpu = "g", Ram = "r", Res = "1440x1080" }); var sent = m.Seen.Last(); ck("result sent as the signed-in player", sent.Contains("\"low_fps\":214.3") && sent.Contains("Bearer A2") && sent.EndsWith("| pub") && !sent.Contains("nick") && !sent.Contains("user_id"));
                    m.Rows = Fill; var top = Online.Top("Counter-Strike 2", "GeForce RTX 3060 Ti", null); ck("rating read", top.Count == 2 && top[0].Low == 214.3 && top[0].At.Year == 2026 && m.Seen.Last().Contains("gpu=eq.GeForce%20RTX%203060%20Ti")); Online.DeleteMine(); ck("only own rows deleted", m.Seen.Any(x => x.StartsWith("DELETE /rest/v1/results?user_id=eq.u-1 ")) && m.Seen.Last().StartsWith("DELETE /rest/v1/players?user_id=eq.u-1 "));
                    Online.SignOut(); ck("sign-out clears everything", !Online.Resume() && !File.Exists(Online.Store)); string er = null; try { Online.SignIn(x => Browser(m, x, "error=access_denied&error_description=User+said+no"), CancellationToken.None); } catch (Exception e) { er = e.Message; } ck("refusal in Google reported", er == "Google не підтвердив вхід");
                    er = null; try { Online.SignIn(x => { Browser(m, x, "code=good-code-1"); m.Challenge = "other"; }, CancellationToken.None); } catch (Exception e) { er = e.Message; } ck("stolen code is useless", er != null && Online.Nick == null); var cs = new CancellationTokenSource(300); bool c = false; try { Online.SignIn(x => { }, cs.Token); } catch (OperationCanceledException) { c = true; } ck("sign-in can be cancelled", c);
                    var pc = Online.ThisPc(); ck("hardware read", pc.Cpu != "" && pc.Gpu != ""); o.AppendLine("     " + pc.Cpu + " | " + pc.Gpu + " | " + pc.Ram + " | " + pc.Res);
                }
                finally { File.Delete(Online.Store); Online.Url = u; Online.Key = k; Online.Store = st; }
        }
    }
}
