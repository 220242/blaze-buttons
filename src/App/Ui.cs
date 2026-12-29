// Внешний вид: цвета, шрифты и свои элементы под палец. Стандартные элементы Windows здесь не используются.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BlazeButtons
{
    public static class Ui
    {
        public static readonly Color Back = Color.FromArgb(14, 16, 21), Side = Color.FromArgb(19, 22, 29), Card = Color.FromArgb(25, 29, 38),
            Raised = Color.FromArgb(37, 43, 56), Pressed = Color.FromArgb(50, 58, 75), Line = Color.FromArgb(44, 51, 66),
            Text = Color.FromArgb(240, 243, 248), Dim = Color.FromArgb(146, 156, 175), Faint = Color.FromArgb(92, 101, 120),
            Accent = Color.FromArgb(255, 77, 87), AccentDown = Color.FromArgb(214, 54, 64),
            Cool = Color.FromArgb(86, 180, 255), Good = Color.FromArgb(74, 211, 145), Hot = Color.FromArgb(255, 154, 61), Warn = Color.FromArgb(255, 190, 84);

        public static float K = 1;
        static readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();

        // Масштаб Windows, но не крупнее, чем помещается: экран бывает маленький, а окно не должно прокручиваться.
        public static void Setup(float dpi, Size area)
        {
            K = Math.Max(0.6f, Math.Min(dpi / 96f, Math.Min(area.Width / 1180f, area.Height / 660f)));
            fonts.Clear();
        }

        public static int Px(float n) { return (int)Math.Round(n * K); }

        public static Font Font(int size, bool bold)
        {
            Font f;
            int key = bold ? -size : size;
            if (!fonts.TryGetValue(key, out f)) fonts[key] = f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size * K, FontStyle.Regular, GraphicsUnit.Pixel);
            return f;
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color fill, Color border)
        {
            r = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            using (GraphicsPath p = Round(r, Px(radius)))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border != Color.Empty) using (Pen n = new Pen(border, Math.Max(1, K))) g.DrawPath(n, p);
            }
        }

        const TextFormatFlags Base = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        public const TextFormatFlags Left = Base | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine,
            Center = Left | TextFormatFlags.HorizontalCenter, Right = Left | TextFormatFlags.Right, Wrap = Base | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;

        public static void Draw(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags flags) { TextRenderer.DrawText(g, T(s), f, r, c, flags); }
        public static int Width(string s, Font f) { return TextRenderer.MeasureText(T(s), f, new Size(100000, 1000), Base | TextFormatFlags.SingleLine).Width; }
        public static int Height(string s, Font f, int width) { return TextRenderer.MeasureText(T(s), f, new Size(width, 100000), Wrap).Height; }

        // Текст на языке интерфейса. Draw, Width и Height переводят сами: метод нужен для полей ввода и окон Windows.
        public static string T(string s) { return Lang.T(s); }

        public static Color Watts(int w) { return w <= 14 ? Cool : w <= 24 ? Good : Hot; }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);

        static bool Windows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }

        public static void DarkTitle(Form f)
        {
            if (!Windows) return;
            int on = 1, back = Side.B << 16 | Side.G << 8 | Side.R;
            DwmSetWindowAttribute(f.Handle, 20, ref on, 4);     // тёмный заголовок
            DwmSetWindowAttribute(f.Handle, 35, ref back, 4);   // его цвет, Windows 11
        }

        public static void DarkScroll(Control c) { if (Windows) c.HandleCreated += delegate { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); }; }
    }

    // Общая основа: рисует всё сама, без мерцания, и не теряет второе быстрое касание.
    public abstract class Widget : Control
    {
        protected bool Down;

        protected Widget()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardDoubleClick | ControlStyles.Selectable, false);
        }

        protected abstract void Draw(Graphics g);

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent == null ? Ui.Back : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Draw(g);
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { Down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Down = false; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (Down) { Down = false; Invalidate(); } }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Down = false; Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        public void Press() { if (Enabled) OnClick(EventArgs.Empty); }
    }

    public enum Look { Normal, Primary, Quiet }

    public class Btn : Widget
    {
        public Look Look { get; set; }
        public Btn(string text, Look l, Action click) { Text = text; Look = l; Click += delegate { click(); }; }

        public int Wide { get { return Ui.Width(Text, Ui.Font(16, true)) + Ui.Px(40); } }

        protected override void Draw(Graphics g)
        {
            Color fill = Look == Look.Primary ? (Down ? Ui.AccentDown : Ui.Accent) : Down ? Ui.Pressed : Look == Look.Quiet ? Parent.BackColor : Ui.Raised;
            Color text = Look == Look.Primary ? Color.White : Look == Look.Quiet ? Ui.Dim : Ui.Text;
            if (!Enabled) { fill = Look == Look.Quiet ? Parent.BackColor : Ui.Raised; text = Ui.Faint; }
            Ui.Fill(g, ClientRectangle, 12, fill, Look == Look.Quiet ? Ui.Line : Color.Empty);
            Ui.Draw(g, Text, Ui.Font(16, true), ClientRectangle, text, Ui.Center);
        }
    }

    // Строка с переключателем. Нажимается целиком.
    public class Switch : Widget
    {
        bool on;
        public string Sub = "";
        public event Action Changed;
        public Switch(string title, string sub) { Text = title; Sub = sub; }
        public bool Checked { get { return on; } set { if (on == value) return; on = value; Invalidate(); if (Changed != null) Changed(); } }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Checked = !Checked; }

        protected override void Draw(Graphics g)
        {
            int w = Ui.Px(56), h = Ui.Px(32), x = Width - w, y = (Height - h) / 2, m = Ui.Px(4), d = h - 2 * m, text = x - Ui.Px(16);
            Ui.Fill(g, new RectangleF(x, y, w, h), 16, !Enabled ? Ui.Raised : on ? Ui.Accent : Ui.Pressed, Color.Empty);
            using (SolidBrush b = new SolidBrush(Enabled ? Color.White : Ui.Faint)) g.FillEllipse(b, on ? x + w - m - d : x + m, y + m, d, d);
            int half = Height / 2;
            if (Sub.Length == 0) { Ui.Draw(g, Text, Ui.Font(17, true), new Rectangle(0, 0, text, Height), Enabled ? Ui.Text : Ui.Faint, Ui.Left); return; }
            Ui.Draw(g, Text, Ui.Font(17, true), new Rectangle(0, half - Ui.Px(24), text, Ui.Px(24)), Enabled ? Ui.Text : Ui.Faint, Ui.Left);
            Ui.Draw(g, Sub, Ui.Font(14, false), new Rectangle(0, half + Ui.Px(1), text, Ui.Px(20)), Ui.Dim, Ui.Left);
        }
    }

    // Строка настройки: название, − дорожка + и крупное значение.
    public class Slider : Widget
    {
        readonly int min, max;
        readonly string unit;
        int value;
        bool drag;
        public Color Color = Ui.Accent;
        public string Sub = "";
        public event Action Changed;

        public Slider(string title, int lo, int hi, int v, string u) { Text = title; min = lo; max = hi; unit = u; value = Math.Max(lo, Math.Min(hi, v)); }

        public int Maximum { get { return max; } }
        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(min, Math.Min(max, value));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                if (Changed != null) Changed();
            }
        }

        public void Note(string s) { if (Sub != s) { Sub = s; Invalidate(); } }

        int Btn { get { return Ui.Px(44); } }
        public int Lead = 270;                                           // место под название
        int X0 { get { return Ui.Px(Lead); } }                            // кнопка «−»
        int X1 { get { return Width - Ui.Px(120) - Btn; } }              // кнопка «+»
        int A { get { return X0 + Btn + Ui.Px(26); } }                   // дорожка
        int Span { get { return Math.Max(1, X1 - Ui.Px(26) - A); } }

        int At(int x) { return min + (int)Math.Round((double)Math.Max(0, Math.Min(Span, x - A)) * (max - min) / Span); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.X >= X0 && e.X < X0 + Btn) Value--;
            else if (e.X >= X1 && e.X < X1 + Btn) Value++;
            else if (e.X >= A - Ui.Px(20) && e.X <= A + Span + Ui.Px(20)) { drag = true; Value = At(e.X); }
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag) Value = At(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) drag = false; }

        protected override void Draw(Graphics g)
        {
            int mid = Height / 2;
            Color main = Enabled ? Color : Ui.Faint;
            bool two = Sub.Length > 0;
            Ui.Draw(g, Text, Ui.Font(17, true), new Rectangle(0, two ? mid - Ui.Px(22) : 0, X0 - Ui.Px(12), two ? Ui.Px(23) : Height), Enabled ? Ui.Text : Ui.Dim, Ui.Left);
            if (two) Ui.Draw(g, Sub, Ui.Font(13, false), new Rectangle(0, mid + Ui.Px(2), X0 - Ui.Px(12), Ui.Px(18)), Ui.Dim, Ui.Left);

            float t = Ui.Px(8), x = A + (float)Span * (value - min) / (max - min);
            Ui.Fill(g, new RectangleF(A - t / 2, mid - t / 2, Span + t, t), 4, Ui.Raised, Color.Empty);
            if (value > min) Ui.Fill(g, new RectangleF(A - t / 2, mid - t / 2, x - A + t, t), 4, main, Color.Empty);
            float d = Ui.Px(drag ? 34 : 28);
            using (SolidBrush b = new SolidBrush(Enabled ? Color.White : Ui.Dim)) g.FillEllipse(b, x - d / 2, mid - d / 2, d, d);
            float i = d * 0.42f;
            using (SolidBrush b = new SolidBrush(main)) g.FillEllipse(b, x - i / 2, mid - i / 2, i, i);

            Step(g, X0, false, Enabled && value > min);
            Step(g, X1, true, Enabled && value < max);
            string v = (unit == "" && value > 0 ? "−" : "") + value;
            int uw = unit == "" ? 0 : Ui.Width(unit, Ui.Font(15, false)) + Ui.Px(5);
            Ui.Draw(g, v, Ui.Font(26, true), new Rectangle(X1 + Btn, 0, Width - X1 - Btn - uw, Height), Enabled ? Ui.Text : Ui.Dim, Ui.Right);
            if (uw > 0) Ui.Draw(g, unit, Ui.Font(15, false), new Rectangle(Width - uw, Ui.Px(4), uw, Height), Ui.Dim, Ui.Right);
        }

        void Step(Graphics g, int x, bool plus, bool on)
        {
            Ui.Fill(g, new RectangleF(x, (Height - Btn) / 2, Btn, Btn), 12, Ui.Raised, Color.Empty);
            float cx = x + Btn / 2f, cy = Height / 2f, a = Ui.Px(7);
            using (Pen p = new Pen(on ? Ui.Text : Ui.Faint, Ui.Px(2.4f)))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - a, cy, cx + a, cy);
                if (plus) g.DrawLine(p, cx, cy - a, cx, cy + a);
            }
        }
    }

    // Крупная плитка пресета: касание сразу его включает.
    public class PresetTile : Widget
    {
        public PowerPreset Preset;   // null: плитка «добавить»
        public bool Active, Selected;

        protected override void Draw(Graphics g)
        {
            int p = Ui.Px(16);
            if (Preset == null)
            {
                using (GraphicsPath path = Ui.Round(new RectangleF(1, 1, Width - 3, Height - 3), Ui.Px(16)))
                using (Pen pen = new Pen(Down ? Ui.Dim : Ui.Line, Ui.Px(2))) { pen.DashStyle = DashStyle.Dash; g.DrawPath(pen, path); }
                float cx = Width / 2f, cy = Height / 2f - Ui.Px(12), a = Ui.Px(11);
                using (Pen pen = new Pen(Ui.Dim, Ui.Px(2.6f))) { pen.StartCap = pen.EndCap = LineCap.Round; g.DrawLine(pen, cx - a, cy, cx + a, cy); g.DrawLine(pen, cx, cy - a, cx, cy + a); }
                Ui.Draw(g, "Новый", Ui.Font(15, false), new Rectangle(0, Height / 2 + Ui.Px(8), Width, Ui.Px(22)), Ui.Dim, Ui.Center);
                return;
            }
            Color c = Ui.Watts(Preset.SustainedW);
            Color fill = Active ? Color.FromArgb((Ui.Card.R * 4 + c.R) / 5, (Ui.Card.G * 4 + c.G) / 5, (Ui.Card.B * 4 + c.B) / 5) : Down ? Ui.Raised : Ui.Card;
            Ui.Fill(g, ClientRectangle, 16, fill, Color.Empty);
            if (Active || Selected)
                using (GraphicsPath path = Ui.Round(new RectangleF(1.5f, 1.5f, Width - 3, Height - 3), Ui.Px(15)))
                using (Pen pen = new Pen(Active ? c : Ui.Faint, Ui.Px(2))) g.DrawPath(pen, path);
            int d = Ui.Px(10);
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, p, p + Ui.Px(6), d, d);
            Ui.Draw(g, Preset.Name, Ui.Font(16, true), new Rectangle(p + d + Ui.Px(8), p, Width - 2 * p - d - Ui.Px(8), Ui.Px(22)), Ui.Text, Ui.Left);
            string w = Preset.SustainedW.ToString();
            int y = p + Ui.Px(24), ww = Ui.Width(w, Ui.Font(38, true));
            Ui.Draw(g, w, Ui.Font(38, true), new Rectangle(p, y, ww + Ui.Px(4), Ui.Px(48)), Ui.Text, Ui.Left);
            Ui.Draw(g, "Вт", Ui.Font(17, false), new Rectangle(p + ww + Ui.Px(7), y + Ui.Px(9), Ui.Px(40), Ui.Px(36)), Ui.Dim, Ui.Left);
            string sub = Active ? "включён" : "пик " + Preset.PeakW + " Вт";
            int sx = p + ww + Ui.Px(44);
            if (Width - p - sx > Ui.Width(sub, Ui.Font(14, false))) Ui.Draw(g, sub, Ui.Font(14, false), new Rectangle(sx, y + Ui.Px(9), Width - p - sx, Ui.Px(36)), Active ? c : Ui.Dim, Ui.Right);
        }
    }

    // Поле выбора. Список открывается крупным окном, а не выпадает тонкими строчками.
    public class Choice : Widget
    {
        protected override void Draw(Graphics g)
        {
            Ui.Fill(g, ClientRectangle, 12, Down ? Ui.Pressed : Ui.Raised, Color.Empty);
            int m = Ui.Px(16), a = Ui.Px(5);
            Ui.Draw(g, Text, Ui.Font(16, false), new Rectangle(m, 0, Width - 2 * m - Ui.Px(20), Height), Ui.Text, Ui.Left);
            float cx = Width - m - a, cy = Height / 2f;
            using (Pen p = new Pen(Ui.Dim, Ui.Px(2))) { p.StartCap = p.EndCap = LineCap.Round; g.DrawLines(p, new PointF[] { new PointF(cx - a, cy - a / 2f), new PointF(cx, cy + a / 2f), new PointF(cx + a, cy - a / 2f) }); }
        }
    }

    public class Card : Panel
    {
        public Card() { BackColor = Ui.Card; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true); }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Ui.Back : Parent.BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Ui.Fill(e.Graphics, ClientRectangle, 16, BackColor, Color.Empty);
        }
    }

    // Надпись одного вида. Высоту и место задаёт страница.
    public class Caption : Widget
    {
        readonly int size; readonly bool bold, wrap;
        public Color Color;
        public Caption(string s, int px, bool b, Color c, bool w) { Text = s; size = px; bold = b; Color = c; wrap = w; }
        public int Need(int width) { return Ui.Height(Text, Ui.Font(size, bold), width) + Ui.Px(2); }
        protected override void Draw(Graphics g) { Ui.Draw(g, Text, Ui.Font(size, bold), ClientRectangle, Color, wrap ? Ui.Wrap : Ui.Left); }
    }

    // Место оверлея на маленьком экране.
    public class CornerPicker : Widget
    {
        static readonly string[] Keys = { "top-left", "top", "top-right", "bottom-left", "bottom", "bottom-right" };
        string value;
        public event Action<string> Changed;
        public CornerPicker(string v) { value = v; }
        public string Value { set { if (this.value != value) { this.value = value; Invalidate(); } } }

        Rectangle Cell(int i)
        {
            int m = Ui.Px(Height < Ui.Px(120) ? 8 : 12), w = (Width - 4 * m) / 3, h = Math.Min(Ui.Px(44), (Height - 3 * m) / 2);
            return new Rectangle(m + i % 3 * (w + m), i < 3 ? m : Height - m - h, w, h);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            for (int i = 0; i < 6; i++)
                if (Cell(i).Contains(e.Location) && Keys[i] != value) { value = Keys[i]; Invalidate(); if (Changed != null) Changed(value); }
        }

        protected override void Draw(Graphics g)
        {
            Ui.Fill(g, ClientRectangle, 14, Ui.Back, Ui.Line);
            for (int i = 0; i < 6; i++)
            {
                bool on = Keys[i] == value;
                Rectangle r = Cell(i);
                Ui.Fill(g, r, 12, on ? Ui.Accent : Ui.Card, Color.Empty);
                Ui.Draw(g, on ? "Здесь" : "", Ui.Font(15, true), r, Color.White, Ui.Center);
            }
        }
    }

    public enum Glyph { Power, Game, Chart, Buttons, Screen, Modes, Device, Settings, Modules, Macro, Menu, Card, Widgets }

    public class NavItem : Widget
    {
        readonly Glyph icon;
        public bool On, Minor;   // Minor: вкладка модуля, помельче
        public NavItem(string text, Glyph i, Action click) { Text = text; icon = i; Click += delegate { click(); }; }

        protected override void Draw(Graphics g)
        {
            if (On || Down) Ui.Fill(g, ClientRectangle, 14, On ? Ui.Raised : Ui.Card, Color.Empty);
            if (On) Ui.Fill(g, new RectangleF(0, Height / 2f - Ui.Px(11), Ui.Px(4), Ui.Px(22)), 2, Ui.Accent, Color.Empty);
            Color c = On ? Ui.Text : Ui.Dim;
            GraphicsState s = g.Save();
            g.TranslateTransform(Ui.Px(18), Height / 2f - Ui.Px(12));
            g.ScaleTransform(Ui.K, Ui.K);
            using (Pen p = new Pen(On ? Ui.Accent : Ui.Dim, 2f)) { p.LineJoin = LineJoin.Round; p.StartCap = p.EndCap = LineCap.Round; DrawGlyph(g, p); }
            g.Restore(s);
            Ui.Draw(g, Text, Ui.Font(Minor ? 15 : 17, !Minor), new Rectangle(Ui.Px(56), 0, Width - Ui.Px(60), Height), c, Ui.Left);
        }

        // Значки 24x24 нарисованы линиями, чтобы не зависеть от шрифтов со значками.
        void DrawGlyph(Graphics g, Pen p)
        {
            if (icon == Glyph.Power) g.DrawPolygon(p, new PointF[] { new PointF(13, 2), new PointF(5, 13.5f), new PointF(11, 13.5f), new PointF(10, 22), new PointF(19, 9.5f), new PointF(12.5f, 9.5f) });
            else if (icon == Glyph.Game)
            {
                g.DrawArc(p, 2, 4, 20, 20, 160, 220); g.DrawLine(p, 12, 14, 16.5f, 8.5f);
            }
            else if (icon == Glyph.Chart) { g.DrawLines(p, new PointF[] { new PointF(2, 16), new PointF(8, 9), new PointF(13, 14), new PointF(22, 4) }); g.DrawLine(p, 2, 21, 22, 21); }
            else if (icon == Glyph.Buttons)
            {
                using (GraphicsPath r = Ui.Round(new RectangleF(1, 6, 22, 13), 6.5f)) g.DrawPath(p, r);
                g.DrawLine(p, 5, 12.5f, 9, 12.5f); g.DrawLine(p, 7, 10.5f, 7, 14.5f);
                g.DrawEllipse(p, 15.5f, 12.5f, 1, 1); g.DrawEllipse(p, 18, 10, 1, 1);
            }
            else if (icon == Glyph.Screen)
            {
                using (GraphicsPath r = Ui.Round(new RectangleF(2, 4, 20, 16), 3)) g.DrawPath(p, r);
                g.DrawLine(p, 13, 8.5f, 18, 8.5f);
            }
            else if (icon == Glyph.Modules)
            {
                for (int i = 0; i < 3; i++) g.DrawRectangle(p, i == 1 ? 14 : 3, i == 2 ? 14 : 3, 7, 7);
                g.DrawLine(p, 17.5f, 13.5f, 17.5f, 21.5f); g.DrawLine(p, 13.5f, 17.5f, 21.5f, 17.5f);
            }
            else if (icon == Glyph.Macro) { g.DrawEllipse(p, 2, 2, 20, 20); g.DrawPolygon(p, new PointF[] { new PointF(9.5f, 7.5f), new PointF(16.5f, 12), new PointF(9.5f, 16.5f) }); }
            else if (icon == Glyph.Menu)
            {
                using (GraphicsPath r = Ui.Round(new RectangleF(2, 4, 20, 16), 3)) g.DrawPath(p, r);
                g.DrawLine(p, 13, 4, 13, 20); g.DrawLine(p, 16, 9, 19, 9); g.DrawLine(p, 16, 13, 19, 13);
            }
            else if (icon == Glyph.Card)
            {
                using (GraphicsPath r = Ui.Round(new RectangleF(3, 5, 20, 12), 2.5f)) g.DrawPath(p, r);
                g.DrawEllipse(p, 11.5f, 8, 6, 6); g.DrawLine(p, 3, 3, 3, 21); g.DrawLine(p, 7, 17, 7, 20.5f); g.DrawLine(p, 7, 20.5f, 13, 20.5f); g.DrawLine(p, 13, 20.5f, 13, 17);
            }
            else if (icon == Glyph.Widgets)
            {
                using (GraphicsPath r = Ui.Round(new RectangleF(2, 3, 20, 14), 3)) g.DrawPath(p, r);
                g.DrawRectangle(p, 13.5f, 6.5f, 5, 5); g.DrawLine(p, 6, 8, 9, 8); g.DrawLine(p, 8, 21, 16, 21);
            }
            else if (icon == Glyph.Modes) for (int i = 0; i < 3; i++) g.DrawLine(p, 5 + 7 * i, 20, 5 + 7 * i, 15 - 5 * i);
            else if (icon == Glyph.Device)
            {
                using (GraphicsPath r = Ui.Round(new RectangleF(6, 6, 12, 12), 2)) g.DrawPath(p, r);
                for (int i = 0; i < 2; i++)
                {
                    float a = 9.5f + 5 * i;
                    g.DrawLine(p, a, 2, a, 6); g.DrawLine(p, a, 18, a, 22); g.DrawLine(p, 2, a, 6, a); g.DrawLine(p, 18, a, 22, a);
                }
            }
            else
                for (int i = 0; i < 3; i++)
                {
                    float y = 5 + 7 * i, x = i == 1 ? 15 : 8;
                    g.DrawLine(p, 2, y, x - 2.5f, y); g.DrawLine(p, x + 2.5f, y, 22, y); g.DrawEllipse(p, x - 2.5f, y - 2.5f, 5, 5);
                }
        }
    }

    // Страница: заголовок, показатели справа и строка состояния внизу.
    public abstract class Page : Panel
    {
        readonly string title;
        string message = "", chipA = "", chipB = "";
        Color messageColor = Ui.Good;
        protected const int Top0 = 72, Foot = 44, Gap = 14;

        public string Title { get; private set; }   // название в меню слева
        public bool Open { get; internal set; }      // страница сейчас на экране

        protected Page(string t) : this(t, t) { }

        protected Page(string t, string menu)
        {
            title = t ?? menu ?? ""; Title = menu ?? title; BackColor = Ui.Back;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected abstract void Arrange(int width, int height);

        // До добавления в окно страница ещё собирается, раскладывать рано.
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Parent == null || Width <= 0 || Height <= 0) return;
            // Раскладку страницы вызывает окно вместе с раскладкой остальных: ошибка одной не должна их остановить.
            try { Arrange(Width, Height); }
            catch (Exception x) { Safe.Tell("страница " + Title, x); Say("Страница показана не полностью из-за ошибки: " + x.Message, Ui.Warn); }
        }

        public string Message { get { return message; } }
        public void Say(string s, Color c) { if (s == message && c == messageColor) return; message = s; messageColor = c; Invalidate(new Rectangle(0, Height - Ui.Px(Foot), Width, Ui.Px(Foot))); }
        public void Say(string s) { Say(s, Ui.Good); }
        protected void Chips(string a, string b) { if (a == chipA && b == chipB) return; chipA = a; chipB = b; Invalidate(new Rectangle(0, 0, Width, Ui.Px(Top0))); }

        protected static void Put(Control c, int x, int y, int w, int h) { c.SetBounds(x, y, w, h); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Ui.Draw(g, title, Ui.Font(30, true), new Rectangle(0, Ui.Px(12), Width, Ui.Px(44)), Ui.Text, Ui.Left);
            int x = Width;
            foreach (string s in new string[] { chipB, chipA })
            {
                if (s.Length == 0) continue;
                int w = Ui.Width(s, Ui.Font(17, true)) + Ui.Px(32);
                x -= w;
                Rectangle r = new Rectangle(x, Ui.Px(16), w, Ui.Px(38));
                Ui.Fill(g, r, 19, Ui.Card, Color.Empty);
                Ui.Draw(g, s, Ui.Font(17, true), r, Ui.Text, Ui.Center);
                x -= Ui.Px(10);
            }
            if (message.Length == 0) return;
            int y = Height - Ui.Px(Foot), d = Ui.Px(8);
            using (SolidBrush b = new SolidBrush(messageColor)) g.FillEllipse(b, 0, y + (Ui.Px(Foot) - d) / 2, d, d);
            Ui.Draw(g, message, Ui.Font(15, false), new Rectangle(d + Ui.Px(10), y, Width - d - Ui.Px(10), Ui.Px(Foot)), Ui.Text, Ui.Left);
        }
    }

    // Тёмное окно поверх главного: выбор из списка или ввод текста.
    public class Sheet : Form
    {
        public Sheet(string title, int w, int h)
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.Line; KeyPreview = true; AutoScaleMode = AutoScaleMode.None;
            Body = new Card();
            Body.SetBounds(Ui.Px(1), Ui.Px(1), w - 2 * Ui.Px(1), h - 2 * Ui.Px(1));
            Controls.Add(Body);
            ClientSize = new Size(w, h);
            using (GraphicsPath p = Ui.Round(new RectangleF(0, 0, w, h), Ui.Px(16))) Region = new Region(p);
            int th = TitleHeight(title, w);
            Caption t = new Caption(title, 22, true, Ui.Text, th > Ui.Px(36));
            t.SetBounds(Ui.Px(24), Ui.Px(18), w - Ui.Px(48), th);
            Body.Controls.Add(t);
        }

        // Длинный заголовок переносится на следующую строку.
        static int TitleHeight(string title, int w) { return Math.Max(Ui.Px(36), Ui.Height(title, Ui.Font(22, true), w - Ui.Px(48)) + Ui.Px(2)); }

        public readonly Card Body;
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; }

        class Item : Widget
        {
            public bool On;
            protected override void Draw(Graphics g)
            {
                Ui.Fill(g, ClientRectangle, 12, On ? Ui.Accent : Down ? Ui.Pressed : Ui.Raised, Color.Empty);
                Ui.Draw(g, Text, Ui.Font(16, On), new Rectangle(Ui.Px(16), 0, Width - Ui.Px(24), Height), On ? Color.White : Ui.Text, Ui.Left);
            }
        }

        // -1, если закрыли без выбора.
        public static int Pick(IWin32Window owner, string title, IList<string> items, int current)
        {
            int m = Ui.Px(24), rows = (items.Count + 1) / 2, gap = Ui.Px(rows > 8 ? 8 : 10), iw = Ui.Px(330), ih = Ui.Px(rows > 8 ? 44 : 50), result = -1;
            int w = 2 * m + 2 * iw + gap, y0 = Ui.Px(30) + TitleHeight(title, w), h = y0 + rows * (ih + gap) + Ui.Px(48) + m;
            using (Sheet f = new Sheet(title, w, h))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    int n = i;
                    Item b = new Item();
                    b.Text = items[i]; b.On = i == current;
                    b.SetBounds(m + i / rows * (iw + gap), y0 + i % rows * (ih + gap), iw, ih);
                    b.Click += delegate { result = n; f.DialogResult = DialogResult.OK; };
                    f.Body.Controls.Add(b);
                }
                Btn close = new Btn("Закрыть", Look.Quiet, delegate { f.DialogResult = DialogResult.Cancel; });
                close.SetBounds(w - m - Ui.Px(130), h - m - Ui.Px(44), Ui.Px(130), Ui.Px(44));
                f.Body.Controls.Add(close);
                f.ShowDialog(owner);
            }
            return result;
        }

        // null, если отменили.
        public static string Ask(IWin32Window owner, string title, string value, int limit)
        {
            int w = Ui.Px(560), h = Ui.Px(212), m = Ui.Px(24);
            using (Sheet f = new Sheet(title, w, h))
            {
                Card field = new Card();
                field.BackColor = Ui.Back; field.SetBounds(m, Ui.Px(66), w - 2 * m, Ui.Px(54));
                TextBox t = new TextBox();
                t.BorderStyle = BorderStyle.None; t.BackColor = Ui.Back; t.ForeColor = Ui.Text; t.Font = Ui.Font(22, false); t.Text = Ui.T(value); t.MaxLength = limit;
                t.SetBounds(Ui.Px(16), (Ui.Px(54) - t.PreferredHeight) / 2, w - 2 * m - Ui.Px(32), t.PreferredHeight);
                field.Controls.Add(t); f.Body.Controls.Add(field);
                Btn ok = new Btn("Готово", Look.Primary, delegate { f.DialogResult = DialogResult.OK; }), no = new Btn("Отмена", Look.Quiet, delegate { f.DialogResult = DialogResult.Cancel; });
                ok.SetBounds(w - m - Ui.Px(140), h - m - Ui.Px(46), Ui.Px(140), Ui.Px(46));
                no.SetBounds(w - m - Ui.Px(292), h - m - Ui.Px(46), Ui.Px(140), Ui.Px(46));
                f.Body.Controls.Add(ok); f.Body.Controls.Add(no);
                t.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.OK; } };
                f.Shown += delegate { t.Focus(); t.SelectAll(); };
                return f.ShowDialog(owner) == DialogResult.OK ? t.Text.Trim() : null;
            }
        }
    }
}
