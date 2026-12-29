// Окна виджетов: лежат на рабочем столе под остальными окнами, не забирают фокус и не видны в Alt+Tab.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace BlazeButtons.Widgets
{
    // Low: под всеми окнами. Raised: Windows показывает рабочий стол (Win+D), и он сам поднялся над окнами. High: поверх окон.
    enum Level { Low, Raised, High }

    class DeskForm : Form
    {
        [StructLayout(LayoutKind.Sequential)] struct Pair { public int X, Y; public Pair(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Pair at, ref Pair size, IntPtr src, ref Pair from, int key, ref Blend blend, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);

        public readonly DeskWidget Widget;
        readonly Desk desk;
        List<Row> rows = new List<Row>();
        Level level = Level.Low;
        string mark = "";
        int least;               // виджет не сужается, пока его не поменяли, иначе он дрожал бы вместе с числами
        bool moving, through, complained;
        Point grip;
        bool drag;
        Row down;

        public DeskForm(Desk d, DeskWidget w)
        {
            desk = d; Widget = w;
            through = !w.Clicks;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            BackColor = Ui.Card; Text = "Blaze Buttons";
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x80 | 0x80000 | 0x08000000 | (through ? 0x20 : 0);   // TOOLWINDOW, LAYERED, NOACTIVATE, TRANSPARENT: значки под виджетом нажимаются
                return p;
            }
        }

        // Место среди окон. Повторять безопасно.
        public void Order(Level l)
        {
            bool same = l == level;
            level = l;
            if (!Desk.Windows || !IsHandleCreated || (same && l == Level.Low)) return;
            const uint keep = 0x1 | 0x2 | 0x10;   // NOSIZE, NOMOVE, NOACTIVATE
            if (l != Level.Low) { SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, keep); return; }
            SetWindowPos(Handle, new IntPtr(-2), 0, 0, 0, 0, keep);
            SetWindowPos(Handle, new IntPtr(1), 0, 0, 0, 0, keep);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }   // WM_MOUSEACTIVATE: нажатие принять, фокус не забирать
            if (m.Msg == 0x46 && level == Level.Low && m.LParam != IntPtr.Zero)   // WM_WINDOWPOSCHANGING: нижний виджет остаётся внизу
            {
                Marshal.WriteIntPtr(m.LParam, 8, new IntPtr(1));
                Marshal.WriteInt32(m.LParam, 32, Marshal.ReadInt32(m.LParam, 32) & ~0x4);
            }
            base.WndProc(ref m);
        }

        // Режим расстановки: виджет в рамке, поверх окон, и его можно тащить.
        public void Unlock(bool on)
        {
            moving = on; drag = false; mark = "";
            bool t = !on && !Widget.Clicks;
            if (t == through) return;
            through = t;
            if (IsHandleCreated) UpdateStyles();
        }

        public void Changed() { mark = ""; least = 0; }

        public void Display(List<Row> now)
        {
            StringBuilder b = new StringBuilder();
            foreach (Row r in now) b.Append(r.Mark()).Append('\n');
            Size size = Painter.Measure(Widget, now);
            least = size.Width = Math.Max(least, size.Width);
            Point at = drag ? Location : Widget.Place(desk.Area(Widget), size);
            string next = b.ToString() + size + at + Ui.T("Время");
            if (next == mark && Visible) return;
            mark = next; rows = now;
            Bounds = new Rectangle(at, size);
            if (!Visible) { Show(); Level l = level; level = Level.High; Order(l); }
            if (Desk.Windows) Layered(); else { using (Bitmap bmp = Draw()) { } Invalidate(); }
        }

        internal Bitmap Draw()
        {
            Bitmap bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp)) Painter.Paint(g, Widget, rows, Size, moving);
            return bmp;
        }

        void Layered()
        {
            using (Bitmap bmp = Draw())
            {
                IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(dc, hb);
                try
                {
                    Pair at = new Pair(Left, Top), size = new Pair(bmp.Width, bmp.Height), from = new Pair(0, 0);
                    Blend f = new Blend();
                    f.Alpha = 255; f.Format = 1;   // AC_SRC_ALPHA
                    if (!UpdateLayeredWindow(Handle, screen, ref at, ref size, dc, ref from, 0, ref f, 2) && !complained) { complained = true; desk.Complain("виджет не нарисован, код " + Marshal.GetLastWin32Error()); }
                }
                finally { SelectObject(dc, old); DeleteObject(hb); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
            }
        }

        protected override void OnPaint(PaintEventArgs e) { if (!Desk.Windows) using (Bitmap b = Draw()) e.Graphics.DrawImageUnscaled(b, 0, 0); }

        Row Hit(Point p) { return rows.Find(delegate(Row r) { return r.Press && r.Box.Contains(p); }); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (moving) { drag = true; grip = e.Location; Capture = true; } else down = Hit(e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag) Location = desk.Snap(this, new Point(Left + e.X - grip.X, Top + e.Y - grip.Y));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (drag) { drag = false; desk.Dropped(this); return; }
            Row r = down;
            down = null;
            if (r != null && Hit(e.Location) != null && Hit(e.Location).Id == r.Id) desk.Press(this, r.Id);
        }
    }

    // Полоска с кнопкой «Готово», пока виджеты расставляют.
    class DoneBar : Form
    {
        public DoneBar(Action done)
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            BackColor = Ui.Line;
            Card back = new Card();
            Caption text = new Caption("Перетащите виджеты. У краёв и рядом друг с другом они выравниваются.", 16, false, Ui.Text, false);
            Btn ok = new Btn("Готово", Look.Primary, done);
            int m = Ui.Px(20), h = Ui.Px(76), tw = Ui.Width(text.Text, Ui.Font(16, false)) + Ui.Px(4), w = 3 * m + tw + ok.Wide;
            ClientSize = new Size(w, h);
            back.SetBounds(1, 1, w - 2, h - 2);
            text.SetBounds(m, 0, tw, h - 2); ok.SetBounds(w - m - ok.Wide, Ui.Px(14), ok.Wide, Ui.Px(48));
            back.Controls.Add(text); back.Controls.Add(ok); Controls.Add(back);
            Rectangle a = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(a.Left + (a.Width - w) / 2, a.Top + (a.Height - h) / 2);
        }
        protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80; return p; } }
    }

    // Все окна вместе: когда обновлять, прятать и поднимать.
    class Desk : IDisposable
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint what);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, [Out] int[] rect);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);

        internal static readonly bool Windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
        const int Patience = 20;      // секунд под чужим окном, после которых датчики отдыхают

        readonly WidgetsModule module;
        readonly List<DeskForm> forms = new List<DeskForm>();
        DoneBar bar;
        bool raised, complained;
        DateTime next, coveredAt = DateTime.MaxValue;
        public bool Paused { get; private set; }
        public bool Looking;          // открыта страница виджетов: ей нужны живые числа

        public Desk(WidgetsModule m) { module = m; }

        public List<DeskForm> Forms { get { return forms; } }
        public bool Moving { get { return bar != null; } }
        public void Complain(string s) { if (complained) return; complained = true; module.Host.Error(s); }
        public Size Measure(DeskWidget w) { return Painter.Measure(w, module.Feed.Rows(w)); }

        // Настройки поменялись: перерисовать сейчас же.
        public void Fresh() { next = DateTime.MinValue; foreach (DeskForm f in forms) f.Changed(); }

        public Rectangle Area(DeskWidget w)
        {
            foreach (Screen s in Screen.AllScreens) if (s.DeviceName == w.Screen) return s.WorkingArea;
            return Screen.PrimaryScreen.WorkingArea;   // монитор отключили
        }

        // Что сейчас на переднем плане.
        internal struct Front { public bool Shell, Full, Big, Raised; public Rectangle Screen; }
        internal static Func<Desk, Front> Look = delegate(Desk d) { return d.Read(); };   // заменяется в проверках

        static string ClassOf(IntPtr h) { StringBuilder b = new StringBuilder(64); GetClassName(h, b, 64); return b.ToString(); }

        Front Read()
        {
            Front f = new Front();
            f.Screen = Screen.PrimaryScreen.Bounds;
            if (!Windows) return f;
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) { f.Shell = true; f.Raised = raised; return f; }
            string c = ClassOf(h);
            if (c == "Progman" || c == "WorkerW")
            {
                f.Shell = true; f.Raised = raised;
                // Обычно стол лежит ниже всех. Если виджет оказался под ним, значит, стол подняли над окнами.
                if (!raised) { IntPtr n = h; for (int i = 0; i < 1000 && (n = GetWindow(n, 2)) != IntPtr.Zero; i++) if (forms.Exists(delegate(DeskForm x) { return x.IsHandleCreated && x.Handle == n; })) { f.Raised = true; break; } }
                return f;
            }
            if (c == "Shell_TrayWnd") { f.Shell = true; f.Raised = raised; return f; }
            f.Screen = Screen.FromHandle(h).Bounds;
            int[] r = new int[4];
            f.Full = GetWindowRect(h, r) && r[0] <= f.Screen.Left && r[1] <= f.Screen.Top && r[2] >= f.Screen.Right && r[3] >= f.Screen.Bottom && !IsZoomed(h);
            f.Big = f.Full || IsZoomed(h);
            return f;
        }

        public void Tick()
        {
            DateTime now = DateTime.UtcNow;
            DeskSettings s = module.Settings;
            List<DeskWidget> want = s.Hidden && !Moving ? new List<DeskWidget>() : s.Widgets.FindAll(delegate(DeskWidget w) { return !w.Off; });
            for (int i = forms.Count - 1; i >= 0; i--) if (!want.Contains(forms[i].Widget)) { forms[i].Dispose(); forms.RemoveAt(i); }
            foreach (DeskWidget w in want) if (!forms.Exists(delegate(DeskForm f) { return f.Widget == w; })) { DeskForm f = new DeskForm(this, w); f.Unlock(Moving); forms.Add(f); next = DateTime.MinValue; }

            Front front = Look(this);
            raised = front.Raised;
            // Под развёрнутым окном виджеты не видны: незачем опрашивать датчики и тратить батарею.
            bool covered = !Moving && front.Big && (front.Full || !want.Exists(delegate(DeskWidget w) { return w.Top; })) && Screen.AllScreens.Length == 1;
            if (!covered) { coveredAt = DateTime.MaxValue; if (Paused) { Paused = false; next = DateTime.MinValue; } }
            else if (coveredAt == DateTime.MaxValue) coveredAt = now;
            else if (now > coveredAt.AddSeconds(Patience)) Paused = true;

            foreach (DeskForm f in forms)
            {
                // Поверх игры и видео на весь экран виджеты не показываем.
                bool away = front.Full && f.Widget.Top && !Moving && front.Screen.Contains(Area(f.Widget));
                if (away && f.Visible) f.Hide();
                f.Order(Moving || f.Widget.Top ? Level.High : raised ? Level.Raised : Level.Low);
                if (!away && !f.Visible) next = DateTime.MinValue;
            }
            if (now < next) return;
            next = now.AddSeconds(1);
            if (Paused && !Looking) { module.Feed.Want(new List<string>()); return; }
            List<string> ids = new List<string>();
            foreach (DeskWidget w in Looking ? s.Widgets : want) if (w.Kind == "data") foreach (string id in module.Feed.Shown(w)) if (!ids.Contains(id)) ids.Add(id);
            module.Feed.Want(ids);
            foreach (DeskForm f in forms)
                if (!(front.Full && f.Widget.Top && !Moving && front.Screen.Contains(Area(f.Widget))))
                    try { f.Display(module.Feed.Rows(f.Widget)); }
                    catch (Exception e) { Complain("виджет «" + f.Widget.Title + "»: " + e); }
        }

        // ---------- расстановка ----------

        public void Move()
        {
            if (Moving) return;
            Form main = module.Host.Window;
            if (Windows) main.WindowState = FormWindowState.Minimized;
            bar = new DoneBar(Done);
            foreach (DeskForm f in forms) f.Unlock(true);
            bar.Show();
            Fresh();
        }

        public void Done()
        {
            if (!Moving) return;
            DoneBar b = bar;
            bar = null;
            b.Hide(); b.BeginInvoke((MethodInvoker)b.Dispose);   // нас вызвала его же кнопка
            foreach (DeskForm f in forms) f.Unlock(false);
            module.Save();
            Fresh();
            Form main = module.Host.Window;
            if (Windows) { main.Show(); main.WindowState = FormWindowState.Maximized; main.Activate(); }
        }

        public void Dropped(DeskForm f)
        {
            Screen s = Screen.FromRectangle(f.Bounds);
            f.Widget.Screen = s.Primary ? null : s.DeviceName;
            f.Widget.Moved(s.WorkingArea, f.Bounds);
            module.SaveSoon();
        }

        // Прилипание к полям экрана и к краям соседей.
        public Point Snap(DeskForm f, Point p)
        {
            Rectangle a = Screen.FromPoint(new Point(p.X + f.Width / 2, p.Y + f.Height / 2)).WorkingArea;
            int m = Ui.Px(24), gap = Ui.Px(12);
            List<int> x = new List<int> { a.Left + m, a.Right - m - f.Width }, y = new List<int> { a.Top + m, a.Bottom - m - f.Height };
            foreach (DeskForm o in forms)
            {
                if (o == f || !o.Visible) continue;
                x.AddRange(new int[] { o.Left, o.Right - f.Width, o.Right + gap, o.Left - gap - f.Width });
                y.AddRange(new int[] { o.Top, o.Bottom - f.Height, o.Bottom + gap, o.Top - gap - f.Height });
            }
            return new Point(Near(p.X, x), Near(p.Y, y));
        }

        internal static int Near(int v, List<int> to)
        {
            int best = v, far = Ui.Px(10) + 1;
            foreach (int t in to) if (Math.Abs(t - v) < far) { far = Math.Abs(t - v); best = t; }
            return best;
        }

        public void Press(DeskForm f, string id) { module.Press(f.Widget, id); }

        public void Dispose()
        {
            foreach (DeskForm f in forms) f.Dispose();
            forms.Clear();
            if (bar != null) { bar.Dispose(); bar = null; }
        }
    }
}
