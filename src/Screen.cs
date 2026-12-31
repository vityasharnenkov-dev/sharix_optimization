// Full-screen picture shown while the driver is installed before sign-in. It only reads the status file: no buttons, no input, no rights needed.
// Plain GDI drawing, because the graphics driver disappears and comes back while it is on the screen.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class SharixScreen
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
    [STAThread]
    static int Main(string[] a)
    {
        SetProcessDPIAware(); Application.EnableVisualStyles();
        if (a.Length == 5 && a[0] == "--shot") { using (var b = new Bitmap(int.Parse(a[3]), int.Parse(a[4]))) { using (var g = Graphics.FromImage(b)) Look.Draw(g, new Rectangle(0, 0, b.Width, b.Height), new Rectangle(0, 0, b.Width, b.Height), Status.Read(a[1]), 6); b.Save(a[2]); } return 0; }
        if (a.Length != 1) return 1; Application.Run(new Full(a[0])); return 0;
    }
}

class Status
{
    public DateTime At; public int Step, Percent; public string Text;
    public static Status Read(string file)
    {
        try
        {
            string s; using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f)) s = r.ReadToEnd();
            var p = s.Split(new[] { '|' }, 4); return p.Length < 4 ? null : new Status { At = new DateTime(long.Parse(p[0]), DateTimeKind.Utc), Step = int.Parse(p[1]), Percent = Math.Max(0, Math.Min(100, int.Parse(p[2]))), Text = p[3] };
        }
        catch (Exception) { return null; }
    }
}

static class Look
{
    public const int Steps = 4;
    public static void Draw(Graphics g, Rectangle all, Rectangle main, Status s, int turn)
    {
        g.Clear(Color.FromArgb(10, 9, 10)); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float u = main.Height / 1080f, cx = main.X + main.Width / 2f, y = main.Y + main.Height * 0.33f; if (s == null) s = new Status { Text = "Готую встановлення", Step = 1 };
        for (int i = 0; i < 8; i++)
        {
            double an = i * Math.PI / 4 - Math.PI / 2; int age = ((turn - i) % 8 + 8) % 8; float r = 34 * u, d = 9 * u;
            using (var b = new SolidBrush(Color.FromArgb(255 - age * 29, 235, 40, 52))) g.FillEllipse(b, cx + (float)Math.Cos(an) * r - d / 2, y + (float)Math.Sin(an) * r - d / 2, d, d);
        }
        y += 90 * u; Line(g, s.Text, 34, u, cx, ref y, Color.White, main.Width); y += 6 * u;
        Line(g, "Крок " + Math.Max(1, s.Step) + " з " + Steps + "  ·  " + s.Percent + "%", 22, u, cx, ref y, Color.FromArgb(200, 196, 196), main.Width); y += 22 * u;
        float w = 520 * u, h = 6 * u; using (var b = new SolidBrush(Color.FromArgb(48, 42, 43))) g.FillRectangle(b, cx - w / 2, y, w, h); using (var b = new SolidBrush(Color.FromArgb(235, 40, 52))) g.FillRectangle(b, cx - w / 2, y, w * s.Percent / 100f, h); y += 50 * u;
        Line(g, "Не вимикай ПК", 26, u, cx, ref y, Color.White, main.Width); y += 4 * u;
        Line(g, "Екран може кілька разів погаснути. ПК перезапуститься сам.", 18, u, cx, ref y, Color.FromArgb(160, 155, 156), main.Width);
        y = main.Bottom - 90 * u; Line(g, "Sharix Optimization", 16, u, cx, ref y, Color.FromArgb(120, 114, 116), main.Width);
    }
    static void Line(Graphics g, string t, float size, float u, float cx, ref float y, Color c, int width)
    {
        using (var f = new Font("Segoe UI", Math.Max(9, size * u), GraphicsUnit.Pixel)) using (var b = new SolidBrush(c)) using (var k = new StringFormat { Alignment = StringAlignment.Center })
        { var m = g.MeasureString(t, f, (int)(width * 0.9)); g.DrawString(t, f, b, new RectangleF(cx - width * 0.45f, y, width * 0.9f, m.Height + 2), k); y += m.Height; }
    }
}

class Full : Form
{
    readonly string file; readonly Timer tick = new Timer { Interval = 150 }; int turn; Status last; DateTime seen = DateTime.UtcNow;
    public Full(string file)
    {
        this.file = file; Text = "Sharix Optimization"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; TopMost = true; ShowInTaskbar = false; DoubleBuffered = true; BackColor = Color.FromArgb(10, 9, 10); Bounds = SystemInformation.VirtualScreen;
        SharixScreen.SetThreadExecutionState(0x80000003); Cursor.Hide();
        FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        tick.Tick += (s, e) =>
        {
            turn++; var v = SystemInformation.VirtualScreen; if (Bounds != v) Bounds = v;           // the resolution changes together with the driver
            if (turn % 4 == 0) { var n = Status.Read(file); if (n != null && (last == null || n.At != last.At)) { last = n; seen = DateTime.UtcNow; } }
            // the service is gone: never keep the sign-in screen covered
            if ((DateTime.UtcNow - seen).TotalSeconds > 45 || (DateTime.UtcNow - seen).TotalSeconds < -5) { tick.Stop(); Environment.Exit(0); }
            if (turn % 20 == 0) { TopMost = false; TopMost = true; } Invalidate();
        }; tick.Start();
    }
    protected override void OnPaint(PaintEventArgs e) { var m = Screen.PrimaryScreen.Bounds; m.Offset(-Bounds.X, -Bounds.Y); Look.Draw(e.Graphics, ClientRectangle, m, last, turn); }
}
