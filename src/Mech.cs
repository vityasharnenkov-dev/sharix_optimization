// Heading lettering drawn for this app: heavy strokes, cut corners, stencil gaps. Ukrainian, Latin, digits.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace Sharix
{
    public class Mech : FrameworkElement
    {
        class G { public double W; public string D; public G(double w, string d) { W = w; D = d; } }
        static readonly Dictionary<char, G> Map = new Dictionary<char, G>();
        static void A(string chars, double w, string d) { foreach (var c in chars) Map[c] = new G(w, d); }
        static Mech()
        {
            A("АA", 4, "M0,6 L0,1 L1,0 L3,0 L4,1 L4,6 M1.3,3.7 L4,3.7");
            A("Б", 4, "M3.8,0 L0,0 L0,6 L3,6 L4,5 L4,3.7 L3,2.7 L1.3,2.7");
            A("ВB8", 4, "M1,0 L3,0 L4,1 L4,2.1 L3.2,2.95 L4,3.8 L4,5 L3,6 L0,6 L0,0 Z M1.3,2.95 L3.2,2.95");
            A("Г", 3.6, "M0,6 L0,0 L3.6,0"); A("Ґ", 3.6, "M0,6 L0,0 L3.6,0 L3.6,-1.5");
            A("Д", 4.6, "M0,7.3 L0,5.4 L4.6,5.4 L4.6,7.3 M0.9,5.4 L0.9,1 L1.9,0 L3.8,0 L3.8,5.4");
            A("ЕE", 3.8, "M3.8,0 L1,0 L0,1 L0,5 L1,6 L3.8,6 M1.3,3 L3.4,3");
            A("Є", 4, "M4,1.8 L4,1 L3,0 L1,0 L0,1 L0,5 L1,6 L3,6 L4,5 L4,4.2 M1.3,3 L3.2,3");
            A("Ж", 5.4, "M2.7,0 L2.7,6 M0,0 L0,1.7 L1.2,3 L0,4.3 L0,6 M5.4,0 L5.4,1.7 L4.2,3 L5.4,4.3 L5.4,6 M1.2,3 L4.2,3");
            A("З3", 4, "M0,0 L3,0 L4,1 L4,2.1 L3.2,2.95 L4,3.8 L4,5 L3,6 L0,6 M1.3,2.95 L3.2,2.95");
            A("И", 4.2, "M0,0 L0,6 M0,5.2 L4.2,0.8 M4.2,0 L4.2,6"); A("Й", 4.2, "M0,0 L0,6 M0,5.2 L4.2,0.8 M4.2,0 L4.2,6 M1,-1.6 L3.2,-1.6");
            A("ІI", 0, "M0,0 L0,6"); A("Ї", 2, "M1,1 L1,6 M0,-1.7 L0,-0.5 M2,-1.7 L2,-0.5");
            A("КK", 4, "M0,0 L0,6 M4,0 L4,1.5 L2.5,3 L4,4.5 L4,6 M1.3,3 L2.5,3");
            A("Л", 4, "M0,6 L0,1 L1,0 L4,0 L4,6"); A("МM", 5.2, "M0,6 L0,0 L1,0 L2.6,2.6 L4.2,0 L5.2,0 L5.2,6");
            A("НH", 4, "M0,0 L0,6 M4,0 L4,6 M0,3 L4,3"); A("ОO0", 4, "M1,0 L3,0 L4,1 L4,5 L3,6 L1,6 L0,5 L0,1 Z");
            A("П", 4, "M0,6 L0,0 L3,0 L4,1 L4,6"); A("РP", 4, "M0,6 L0,0 L3,0 L4,1 L4,3 L3,4 L1.3,4");
            A("СC", 4, "M4,1.8 L4,1 L3,0 L1,0 L0,1 L0,5 L1,6 L3,6 L4,5 L4,4.2"); A("ТT", 4.4, "M-0.3,0 L4.7,0 M2.2,1.2 L2.2,6");
            A("УY", 4, "M0,0 L0,2.6 L1,3.6 L4,3.6 M4,0 L4,5 L3,6 L0.4,6");
            A("Ф", 5.2, "M2.6,-0.8 L2.6,6.8 M1,1 L4.2,1 L5.2,2 L5.2,4 L4.2,5 L1,5 L0,4 L0,2 Z");
            A("ХX", 4.2, "M0,0 L0,1.4 L4.2,4.6 L4.2,6 M4.2,0 L4.2,1.4 L0,4.6 L0,6");
            A("Ц", 4.8, "M0,0 L0,6 L4.8,6 L4.8,7.5 M3.9,0 L3.9,6"); A("Ч", 4, "M0,0 L0,2.4 L1,3.4 L4,3.4 M4,0 L4,6");
            A("Ш", 5.4, "M0,0 L0,6 L5.4,6 L5.4,0 M2.7,0 L2.7,6"); A("Щ", 6.2, "M0,0 L0,6 L6.2,6 L6.2,7.5 M5.3,0 L5.3,6 M2.65,0 L2.65,6");
            A("Ь", 4, "M0,0 L0,6 L3,6 L4,5 L4,3.7 L3,2.7 L1.3,2.7");
            A("Ю", 5.8, "M0,0 L0,6 M0,3 L2.2,3 M3.2,0 L4.8,0 L5.8,1 L5.8,5 L4.8,6 L3.2,6 L2.2,5 L2.2,1 Z");
            A("Я", 4, "M4,6 L4,0 L1,0 L0,1 L0,2.7 L1,3.7 L2.7,3.7 M1.3,3.7 L0,5 L0,6");
            A("SЅ", 4, "M4,0 L1,0 L0,1 L0,2 L1,3 L3,3 L4,4 L4,5 L3,6 L0,6"); A("R", 4, "M0,6 L0,0 L3,0 L4,1 L4,2.7 L3,3.7 L1.3,3.7 M2.7,3.7 L4,5 L4,6");
            A("N", 4.2, "M0,6 L0,0 M0,0.8 L4.2,5.2 M4.2,0 L4.2,6"); A("Z", 4, "M0,0 L4,0 L4,1.2 L0,4.8 L0,6 L4,6");
            A("D", 4, "M0,0 L3,0 L4,1 L4,5 L3,6 L0,6 Z"); A("U", 4, "M0,0 L0,5 L1,6 L3,6 L4,5 L4,0"); A("L", 3.6, "M0,0 L0,6 L3.6,6");
            A("F", 3.8, "M3.8,0 L0,0 L0,6 M1.3,3 L3.4,3"); A("G", 4, "M4,0 L1,0 L0,1 L0,5 L1,6 L4,6 L4,3 L2.4,3");
            A("V", 4.2, "M0,0 L0,3.4 L2.1,6 L4.2,3.4 L4.2,0"); A("W", 5.4, "M0,0 L0,5 L1,6 L4.4,6 L5.4,5 L5.4,0 M2.7,1.4 L2.7,6");
            A("1", 1.6, "M0,0 L1.6,0 L1.6,6"); A("2", 4, "M0,0 L3,0 L4,1 L4,2 L3,3 L1,3 L0,4 L0,6 L4,6"); A("4", 4, "M0,0 L0,3.6 L4,3.6 M4,0 L4,6");
            A("5", 4, "M4,0 L0,0 L0,2.6 L3,2.6 L4,3.6 L4,5 L3,6 L0,6"); A("6", 4, "M3.8,0 L1,0 L0,1 L0,5 L1,6 L3,6 L4,5 L4,3.7 L3,2.7 L1.3,2.7");
            A("7", 4, "M0,0 L4,0 L4,1.6 L2,3.8 L2,6"); A("9", 4, "M0.2,6 L3,6 L4,5 L4,1 L3,0 L1,0 L0,1 L0,2.3 L1,3.3 L2.7,3.3");
            A("%", 5, "M4.6,-0.4 L0.4,6.4 M0,0 L1.2,0 L1.2,1.4 L0,1.4 Z M3.8,4.6 L5,4.6 L5,6 L3.8,6 Z");
            A("-—–", 2.4, "M0,3.2 L2.4,3.2"); A("'’", 0, "M0,-0.6 L0,1"); A(".", 0, "M0,5.4 L0,6.6"); A(",", 0, "M0,5.4 L0,7.4"); A(":", 0, "M0,1 L0,2.2 M0,4.6 L0,5.8");
        }

        readonly string text; readonly double size; readonly Brush[] brushes; readonly int split;
        Geometry first, second; double w; const double T = 1.36, Gap = 1.0;

        // size = cap height in pixels; the first `split` characters use the first brush, the rest the second
        public Mech(string s, double size, Brush a, Brush b = null, int split = int.MaxValue)
        {
            text = s; this.size = size; brushes = new[] { a, b ?? a }; this.split = split;
            HorizontalAlignment = HorizontalAlignment.Left; SnapsToDevicePixels = false;
            Build();
        }

        void Build()
        {
            var g = new[] { new GeometryGroup { FillRule = FillRule.Nonzero }, new GeometryGroup { FillRule = FillRule.Nonzero } };
            double k = size / (6 + T), x = T / 2; int i = 0;
            var pen = new Pen(Brushes.Black, T) { LineJoin = PenLineJoin.Miter, MiterLimit = 3 };
            foreach (var c in text.ToUpper(new CultureInfo("uk-UA")))
            {
                G e;
                if (Map.TryGetValue(c, out e))
                {
                    var p = Geometry.Parse(e.D).Clone();
                    p.Transform = new TranslateTransform(x, 0);
                    var o = p.GetWidenedPathGeometry(pen, 0.01, ToleranceType.Absolute);
                    o.Transform = new ScaleTransform(k, k);
                    g[i < split ? 0 : 1].Children.Add(o);
                    x += e.W + T + Gap;
                }
                else x += 3.2;
                i++;
            }
            w = Math.Max(0, (x - Gap - T / 2) * k); first = g[0]; second = g[1]; first.Freeze(); second.Freeze();
        }

        double Fit(double avail) { return w > avail && avail > 0 ? avail / w : 1; }
        // room above and below for accents and descenders
        double Top { get { return size * 0.3; } }
        protected override Size MeasureOverride(Size a) { double f = Fit(a.Width); return new Size(w * f, size * 1.5 * f); }
        protected override void OnRender(DrawingContext d)
        {
            double f = Fit(ActualWidth + 0.5);
            d.PushTransform(new ScaleTransform(f, f)); d.PushTransform(new TranslateTransform(0, Top + size * T / 2 / (6 + T)));
            d.DrawGeometry(brushes[0], null, first); d.DrawGeometry(brushes[1], null, second);
            d.Pop(); d.Pop();
        }
        protected override AutomationPeer OnCreateAutomationPeer() { System.Windows.Automation.AutomationProperties.SetName(this, text); return new FrameworkElementAutomationPeer(this); }
        public static bool Covers(string s) { return s.ToUpper(new CultureInfo("uk-UA")).All(c => c == ' ' || Map.ContainsKey(c)); }
    }

    // glowing progress ring
    public class Ring : FrameworkElement
    {
        readonly double part;
        public Ring(double part) { this.part = Math.Max(0, Math.Min(1, part)); Width = Height = 178; }
        static Point At(double r, double t) { double a = t * 2 * Math.PI - Math.PI / 2; return new Point(89 + r * Math.Cos(a), 89 + r * Math.Sin(a)); }
        protected override void OnRender(DrawingContext d)
        {
            var c = new Point(89, 89); const double R = 72;
            d.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(0x4A, 0x44, 0x44)), 1), c, R + 13, R + 13);
            d.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(0x22, 0x1C, 0x1C)), 18), c, R, R);
            if (part <= 0) return;
            Geometry arc;
            if (part >= 0.999) arc = new EllipseGeometry(c, R, R);
            else
            {
                var f = new PathFigure { StartPoint = At(R, 0) };
                f.Segments.Add(new ArcSegment(At(R, part), new Size(R, R), 0, part > 0.5, SweepDirection.Clockwise, true));
                arc = new PathGeometry(new[] { f });
            }
            Func<byte, byte, byte, byte, double, Pen> pen = (a, r, g, b, t) => new Pen(new SolidColorBrush(Color.FromArgb(a, r, g, b)), t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            d.DrawGeometry(null, pen(0x40, 0xE3, 0x06, 0x13, 27), arc);
            d.DrawGeometry(null, pen(0xFF, 0xD9, 0x06, 0x13, 18), arc);
            d.DrawGeometry(null, pen(0x70, 0xFF, 0x6A, 0x70, 7), arc);
        }
    }
}
