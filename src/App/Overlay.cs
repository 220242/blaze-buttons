// Надписи поверх остальных окон. Нажатия проходят сквозь них.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace BlazeButtons
{
    // Общая основа: форма капсулы, место в углу и показ без перехвата ввода.
    abstract class Floating : Form
    {
        // Где стоит монитор, чтобы надпись режима вставала рядом, а не поверх него.
        protected static readonly System.Collections.Generic.Dictionary<string, int> Taken = new System.Collections.Generic.Dictionary<string, int>();

        protected Floating()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            BackColor = Ui.Card;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x20 | 0x80 | 0x8 | 0x80000 | 0x08000000;   // TRANSPARENT, TOOLWINDOW, TOPMOST, LAYERED, NOACTIVATE
                return p;
            }
        }

        // radius = 0: форму окна не трогаем.
        protected void Place(string corner, Size size, int shift, int radius)
        {
            if (Size != size)
            {
                Size = size;
                if (radius > 0)
                using (GraphicsPath p = new GraphicsPath())
                {
                    int d = Math.Min(Height - 1, 2 * radius), r = Width - 1 - d, b = Height - 1 - d;
                    p.AddArc(0, 0, d, d, 180, 90); p.AddArc(r, 0, d, d, 270, 90); p.AddArc(r, b, d, d, 0, 90); p.AddArc(0, b, d, d, 90, 90); p.CloseFigure();
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            Rectangle a = Screen.PrimaryScreen.Bounds;
            int m = Ui.Px(12);
            int x = corner.EndsWith("left") ? a.Left + m : corner.EndsWith("right") ? a.Right - Width - m : a.Left + (a.Width - Width) / 2;
            int y = corner.StartsWith("top") ? a.Top + m + shift : Screen.PrimaryScreen.WorkingArea.Bottom - Height - m - shift;
            Location = new Point(x, y);
        }

        // Игры и другие окна «поверх всех» могут перекрыть надпись, поэтому поднимаем её снова.
        protected void Raise() { if (Environment.OSVersion.Platform == PlatformID.Win32NT) Native.KeepOnTop(Handle); }
    }

    // Надпись программы: сообщение на пару секунд, иначе постоянная надпись модуля, иначе режим устройства.
    class Overlay : Floating
    {
        static readonly Color[] Colors = { Ui.Cool, Ui.Good, Ui.Hot };
        readonly OverlaySettings settings;
        readonly Timer timer = new Timer();
        class Sticky { public object Owner; public string Text; public Color Color; }
        readonly List<Sticky> sticky = new List<Sticky>();
        string text = "", noteText = "", statusText = "";
        Color color = Color.White, noteColor, statusColor = Color.White;
        DateTime noteUntil, statusUntil;
        public bool Modes;   // модуль режимов включён: название режима показываем по его настройкам

        public Overlay(OverlaySettings settings)
        {
            this.settings = settings;
            Font = Ui.Font(19, true);
            timer.Interval = 250;
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        // code = 0, если режим ещё неизвестен. sure = false, если он мог смениться без нас.
        public void Display(int code, bool sure, bool flash)
        {
            int i = PerfMode.Index(code);
            settings.Repair();
            Status(i < 0 ? "Режим: нажмите кнопку" : settings.Names[i] + (sure ? "" : " ?"), i < 0 ? Color.White : Colors[i], flash);
        }

        // Пресет мощности показываем вместо названия режима, пока режим не сменят.
        public void Status(string title, Color c) { Status(title, c, true); }

        void Status(string title, Color c, bool flash)
        {
            statusText = title ?? ""; statusColor = c;
            if (flash) { statusUntil = DateTime.UtcNow.AddSeconds(2.5); noteUntil = DateTime.MinValue; }
            Tick();
        }

        // Короткое сообщение, после которого возвращается прежняя надпись.
        public void Note(string message, Color c) { Note(message, c, 2.5); }

        // Важное предупреждение висит дольше обычного.
        public void Alert(string message, Color c) { Note(message, c, 7); }

        void Note(string message, Color c, double seconds) { noteText = message ?? ""; noteColor = c; noteUntil = DateTime.UtcNow.AddSeconds(seconds); Tick(); }

        // Надпись держится, пока владелец её не уберёт (null). Видна последняя.
        public void Stick(object owner, string message, Color c)
        {
            Sticky s = sticky.Find(delegate(Sticky x) { return x.Owner == owner; });
            if (message == null) { if (s != null) sticky.Remove(s); }
            else { if (s == null) { s = new Sticky(); s.Owner = owner; sticky.Add(s); } s.Text = message; s.Color = c; }
            Tick();
        }

        void Place()
        {
            settings.Repair();   // их меняют и модули
            Size t = TextRenderer.MeasureText(Ui.T(text), Font);
            int taken;
            Place(settings.Corner, new Size(t.Width + t.Height * 2, t.Height * 3 / 2), Taken.TryGetValue(settings.Corner, out taken) ? taken + Ui.Px(8) : 0, t.Height);
        }

        void Tick()
        {
            DateTime now = DateTime.UtcNow;
            bool fresh = now < statusUntil && settings.Show != "off", status = statusText != "" && (fresh || (Modes && settings.Show == "always"));
            string s = null; Color c = Color.White; double light = 0.95;
            if (now < noteUntil && noteText != "") { s = noteText; c = noteColor; }
            else if (fresh && status) { s = statusText; c = statusColor; }
            else if (sticky.Count > 0) { s = sticky[sticky.Count - 1].Text; c = sticky[sticky.Count - 1].Color; }
            else if (status) { s = statusText; c = statusColor; light = 0.65; }
            if (s == null) { if (Visible) Hide(); return; }
            if (s != text || c != color) { text = s; color = c; Place(); Invalidate(); }
            Opacity = light;
            if (!Visible) { Place(); Show(); }
            Raise();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            int dot = Height / 3;
            using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, Height / 3, (Height - dot) / 2, dot, dot);
            TextRenderer.DrawText(g, Ui.T(text), Font, new Rectangle(Height * 4 / 5, 0, Width - Height * 4 / 5, Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
