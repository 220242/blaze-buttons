// Модуль «Батарея»: кривая заряда, износ, расход по играм и во сне, время до нужного процента.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Батарея")]
[assembly: AssemblyDescription("Кривая заряда с историей, износ, расход по играм и во сне, время до нужного процента, предупреждение о слабой зарядке")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace BlazeButtons.Battery
{
    public class BatterySettings
    {
        public int Target { get; set; }
        public bool Warn { get; set; }
        public int Period { get; set; }
        public BatterySettings() { Target = 80; Warn = true; Period = 1; }
    }

    public class BatteryModule : Module
    {
        // Заменяются в проверках.
        internal static Func<Reading> Read = Reading.Now;
        internal static Func<string, string> Windows = Report.Run;
        internal static Func<string> Front = Foreground.Game;

        internal IHost Host;
        internal BatterySettings Settings;
        internal Reading Last;
        internal SpanFile Own, Past;
        internal Recorder Recorder;
        internal List<Wear> Wear = new List<Wear>();
        internal string Problem = "";          // почему нет истории Windows
        internal readonly Forecast Forecast = new Forecast();
        internal readonly WeakCharger Weak = new WeakCharger();
        internal event Action Fresh = delegate { };
        BatteryPage page;
        long read, report, front, saveAt;
        string game = "";
        bool open, busy, broken;

        public override string Id { get { return "battery"; } }

        public override void Start(IHost host)
        {
            Host = host;
            Settings = host.Load<BatterySettings>();
            Settings.Target = Math.Max(20, Math.Min(100, Settings.Target)); Settings.Period = Math.Max(0, Math.Min(3, Settings.Period));
            long now = Clock.Now();
            Own = new SpanFile(Path.Combine(host.Folder, "charge.csv"), now);
            Past = new SpanFile(Path.Combine(host.Folder, "windows.csv"), now);
            foreach (Span s in Own.All) Forecast.Learn(s);
            Recorder = new Recorder(delegate(Span s) { Forecast.Learn(s); Store(Own, s); });
            page = new BatteryPage(this);
            host.AddPage(Glyph.Chart, page);
            host.AddMetric("target", "Время до нужного процента", "БАТАРЕЯ", "ч", delegate
            {
                bool sure;
                double t = Forecast.To(Last, Settings.Target, out sure);
                return double.IsNaN(t) ? "–" : BatteryWatch.Clock(t / 60).TrimStart('+');
            });
            report = now - 86400 + 120;   // историю Windows хранит две недели: забираем её раз в сутки, даже если страницу не открывают
        }

        void Store(SpanFile file, params Span[] s)
        {
            try { file.Add(s); broken = false; }
            catch (Exception e) { if (!broken) Host.Error("история батареи не сохранилась: " + e.Message); broken = true; }
        }

        public override void Tick()
        {
            long now = Clock.Now();
            if (now != read)
            {
                read = now;
                Last = Read();
                if (now - front >= 3 || now < front) { front = now; game = Last != null && !Last.Ac ? Front() : ""; }
                Recorder.Feed(Last, game, now);
                Forecast.Feed(Last, now);
                if (Weak.Feed(Last, now))
                {
                    string w = (-Last.Rate / 1000).ToString("0.0") + " Вт";
                    Host.Log("разряжается от сети, не хватает " + w);
                    if (Settings.Warn) Host.Note("Зарядка слабая, батарея теряет " + w, Ui.Warn);
                }
                if (page.Open) page.Now();
            }
            if (page.Open && !open) { if (now - report >= 1800 || report > now || Wear.Count == 0) Ask(now); else Fresh(); }
            else if (now - report >= 86400) Ask(now);
            open = page.Open;
            if (saveAt != 0 && now >= saveAt) { saveAt = 0; Host.Save(Settings); }
        }

        internal void SaveSoon() { saveAt = Clock.Now() + 2; }

        void Ask(long now)
        {
            if (busy) return;
            busy = true; report = now;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Report r = null;
                string why = "";
                try { r = Report.Parse(Windows(Host.Folder)); }
                catch (Exception e) { why = e.Message; }
                Host.Ui(delegate { Got(r, why); });
            });
        }

        void Got(Report r, string why)
        {
            busy = false;
            Problem = why;
            if (r == null) Host.Log("история Windows не прочитана: " + why);
            else
            {
                Wear = r.History;
                // Последний отрезок Windows ещё продолжается, его возьмём в следующий раз уже целиком.
                long have = Past.All.Count == 0 ? 0 : Past.All[Past.All.Count - 1].From;
                List<Span> add = new List<Span>();
                for (int i = 0; i < r.Usage.Count - 1; i++) if (r.Usage[i].From > have) add.Add(r.Usage[i]);
                Store(Past, add.ToArray());
                Host.Log("история Windows: новых отрезков " + add.Count + ", записей о ёмкости " + Wear.Count);
            }
            Fresh();
        }

        // Записанное и ещё не законченный отрезок.
        internal List<Span> Record()
        {
            List<Span> l = new List<Span>(Own.All);
            if (Recorder.Current != null && Recorder.Current.Seconds > 0) l.Add(Recorder.Current);
            return l;
        }

        public override void Stop()
        {
            Recorder.Cut();
            if (saveAt != 0) Host.Save(Settings);
        }
    }

    // Имя программы, открытой на весь экран. Её процесс не открываем: имя Windows сообщает и так.
    static class Foreground
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out int pid);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out RECT r);
        static readonly string[] Shell = { "explorer", "LockApp", "LogonUI", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost", "ApplicationFrameHost" };
        static int lastPid;
        static string lastName = "";

        public static string Game()
        {
            IntPtr w = GetForegroundWindow();
            RECT r;
            int pid;
            if (w == IntPtr.Zero || GetWindowThreadProcessId(w, out pid) == 0 || pid == Process.GetCurrentProcess().Id || !GetWindowRect(w, out r)) return "";
            Rectangle s = Screen.FromHandle(w).Bounds;
            if (r.L > s.Left || r.T > s.Top || r.R < s.Right || r.B < s.Bottom) return "";
            if (pid != lastPid)
            {
                lastPid = pid;
                try { using (Process p = Process.GetProcessById(pid)) lastName = p.ProcessName; }
                catch (ArgumentException) { lastName = ""; }          // уже закрылась
                catch (InvalidOperationException) { lastName = ""; }
                if (Array.Exists(Shell, delegate(string x) { return string.Equals(x, lastName, StringComparison.OrdinalIgnoreCase); })) lastName = "";
            }
            return lastName;
        }
    }

    class BatteryPage : Page
    {
        static readonly long[] Periods = { 6 * 3600, 86400, 7 * 86400, 30 * 86400 };
        readonly BatteryModule m;
        readonly Card top = new Card(), body = new Card();
        readonly Facts facts = new Facts();
        readonly Slider target;
        readonly Switch warn;
        readonly TabStrip tabs = new TabStrip("Заряд", "Износ", "Расход", "Сон"), period = new TabStrip("6 часов", "Сутки", "Неделя", "Месяц");
        readonly Caption head = new Caption("", 16, false, Ui.Dim, true);
        readonly Curve curve = new Curve();
        readonly WearChart wear = new WearChart();
        readonly Table table = new Table();
        readonly ScrollBox box;
        long drawn;

        public BatteryPage(BatteryModule module) : base("Батарея")
        {
            m = module;
            target = new Slider("Нужный процент", 20, 100, m.Settings.Target, "%");
            target.Lead = 160; target.Color = Ui.Good;
            target.Changed += delegate { m.Settings.Target = target.Value; m.SaveSoon(); Now(); };
            warn = new Switch("Слабая зарядка", "предупреждать поверх игры");
            warn.Checked = m.Settings.Warn;
            warn.Changed += delegate { m.Settings.Warn = warn.Checked; m.SaveSoon(); };
            period.Current = m.Settings.Period;
            period.Changed += delegate { m.Settings.Period = period.Current; m.SaveSoon(); curve.Forget(); Fill(); };
            tabs.Changed += delegate { Arrange(Width, Height); Fill(); };
            box = new ScrollBox(table);
            box.BackColor = Ui.Card;
            top.Controls.AddRange(new Control[] { facts, target, warn });
            body.Controls.AddRange(new Control[] { head, period, curve, wear, box });
            Controls.AddRange(new Control[] { top, tabs, body });
            m.Fresh += Fill;
        }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), gap = Ui.Px(Gap), p = Ui.Px(22), row = Ui.Px(56);
            Put(top, 0, y, width, Ui.Px(158));
            Put(facts, p, Ui.Px(12), width - 2 * p, Ui.Px(76));
            int w = Ui.Px(300);
            Put(target, p, Ui.Px(94), width - 3 * p - w, row);
            Put(warn, width - p - w, Ui.Px(94), w, row);
            y += top.Height + gap;
            Put(tabs, 0, y, width, Ui.Px(46));
            y += tabs.Height + gap;
            Put(body, 0, y, width, Math.Max(Ui.Px(120), height - Ui.Px(Foot) - y));
            int t = tabs.Current, bw = width - 2 * p, hw = t == 0 ? bw - Ui.Px(420) : bw, by = Ui.Px(62);
            Put(head, p, Ui.Px(12), hw, Ui.Px(46));
            Put(period, width - p - Ui.Px(400), Ui.Px(12), Ui.Px(400), Ui.Px(42));
            foreach (Control c in new Control[] { curve, wear, box }) Put(c, p, by, bw, body.Height - by - Ui.Px(12));
            period.Visible = curve.Visible = t == 0; wear.Visible = t == 1; box.Visible = t >= 2;
        }

        // Раз в секунду, пока страница открыта.
        public void Now()
        {
            Reading r = m.Last;
            if (r == null) { facts.Set("Батареи нет", "", "", "", "", "", Ui.Dim); Say("Windows не видит батарею в этом устройстве.", Ui.Warn); return; }
            bool sure, still = Math.Abs(r.Rate) < 500;
            double w = r.Rate / 1000, all = m.Forecast.To(r, r.Rate < 0 ? 0 : 100, out sure);
            string source = still ? (r.Ac ? "от сети, не заряжается" : "от батареи") : (r.Ac && r.Rate < 0 ? "от сети, но теряет " : r.Rate > 0 ? "заряжается, " : "от батареи, ") + Math.Abs(w).ToString("0.0") + " Вт";
            string toEnd = Time(all, sure);
            double t = m.Forecast.To(r, m.Settings.Target, out sure);
            string toTarget = Time(t, sure), title = "До " + m.Settings.Target + "%";
            if (toTarget == "–" && !still) toTarget = r.Rate > 0 == m.Settings.Target <= r.Percent ? (r.Rate > 0 ? "уже больше" : "уже меньше") : "считаю";
            if (toEnd == "–" && !still && r.Percent < 100) toEnd = "считаю";
            facts.Set(Math.Floor(r.Percent) + "%", source, r.Rate < 0 ? "До разряда" : "До полного", toEnd, title, toTarget, m.Weak.Active ? Ui.Warn : Ui.Dim);
            if (m.Weak.Active) Say("Зарядка не покрывает расход. Помогут зарядка помощнее или меньшая мощность процессора.", Ui.Warn);
            else if (m.Problem != "") Say("Истории Windows нет: " + m.Problem, Ui.Warn);
            else Say("В батарее " + (r.Left / 1000).ToString("0.0") + " из " + (r.Full / 1000).ToString("0.0") + " Вт·ч.", Ui.Dim);
            if (tabs.Current == 0 && Math.Abs(Clock.Now() - drawn) >= 30) Fill();
        }

        static string Time(double s, bool sure) { return double.IsNaN(s) ? "–" : (sure ? "" : "не меньше ") + Clock.Text(s); }

        void Fill()
        {
            long now = drawn = Clock.Now();
            if (tabs.Current == 0)
            {
                long from = now - Periods[period.Current];
                curve.Set(Stats.Curve(m.Record(), m.Past.All, from, now), from, now);
                Head("Коснитесь графика, чтобы увидеть значение.");
            }
            else if (tabs.Current == 1)
            {
                wear.Set(m.Wear);
                if (m.Wear.Count == 0) { Head(m.Problem == "" ? "Спрашиваю Windows…" : "Windows не отдала историю ёмкости."); return; }
                Wear last = m.Wear[m.Wear.Count - 1];
                double[] line = Stats.Smooth(m.Wear);
                Head("Обычно держит " + line[line.Length - 1].ToString("0") + "% заводской ёмкости, последняя оценка " + (last.Full / 1000).ToString("0.0") + " из " + (last.Design / 1000).ToString("0.0") + " Вт·ч."
                    + (last.Cycles > 0 ? " Циклов: " + last.Cycles + "." : "") + " Точки скачут на несколько процентов, это обычная погрешность: смотрите на линию.");
            }
            else if (tabs.Current == 2)
            {
                List<string[]> rows = new List<string[]>();
                foreach (GameUse g in Stats.Games(m.Record(), now - 30 * 86400L))
                    rows.Add(new string[] { g.Name == "" ? "Остальное (не на весь экран)" : g.Name, Clock.Text(g.Seconds), g.Watts.ToString("0.0") + " Вт", g.PerHour.ToString("0") + "% в час", Clock.Text(g.Hours * 3600) });
                table.Set(new string[] { "Игра", "Играли", "Расход", "Заряд", "Хватит на" }, new float[] { 0.36f, 0.16f, 0.14f, 0.16f, 0.18f }, rows, "Пока пусто. Поиграйте от батареи хотя бы пять минут.");
                box.Fit();
                Head("Только от батареи, за последние 30 дней. Считаю программы, открытые на весь экран. «Хватит на»: время от 100% до нуля.");
            }
            else
            {
                List<SleepRun> runs = Stats.Sleeps(m.Past.All);
                List<string[]> rows = new List<string[]>();
                foreach (SleepRun r in runs)
                    rows.Add(new string[] { Clock.Local(r.From).ToString("dd.MM HH:mm"), Clock.Text(r.To - r.From), r.Percent.ToString("0.0") + "%", r.PerHour.ToString("0.0") + "% в час", r.Deep ? "гибернация или выключена" : "сон" });
                table.Set(new string[] { "Начало", "Длилось", "Ушло", "Скорость", "Что это было" }, new float[] { 0.18f, 0.2f, 0.13f, 0.18f, 0.31f }, rows, "Пока пусто. Здесь будут сны от батареи длиннее десяти минут.");
                box.Fit();
                double rate = Stats.SleepRate(runs);
                Head(double.IsNaN(rate) ? "Только от батареи, по записям Windows." : "В обычном сне уходит в среднем " + rate.ToString("0.0") + "% в час, за ночь (8 часов) около " + (rate * 8).ToString("0") + "%. Только от батареи, по записям Windows.");
            }
        }

        void Head(string s) { head.Text = s; }
    }

    // Три крупных числа в ряд.
    class Facts : Widget
    {
        string[] s = { "", "", "", "", "", "" };
        Color color;

        public void Set(string big, string under, string titleA, string a, string titleB, string b, Color c)
        {
            string[] n = { big, under, titleA, a, titleB, b };
            if (string.Join("|", n) == string.Join("|", s) && c == color) return;
            s = n; color = c; Invalidate();
        }

        protected override void Draw(Graphics g)
        {
            int third = Width / 3, a = Ui.Px(46), b = Height - a;
            Ui.Draw(g, s[0], Ui.Font(38, true), new Rectangle(0, 0, third, a), Ui.Text, Ui.Left);
            Ui.Draw(g, s[1], Ui.Font(15, false), new Rectangle(0, a, third - Ui.Px(10), b), color, Ui.Left);
            for (int i = 1; i < 3; i++)
            {
                Ui.Draw(g, s[i * 2 + 1], Ui.Font(26, true), new Rectangle(third * i, 0, third - Ui.Px(10), a), Ui.Text, Ui.Left);
                Ui.Draw(g, s[i * 2], Ui.Font(15, false), new Rectangle(third * i, a, third - Ui.Px(10), b), Ui.Dim, Ui.Left);
            }
        }
    }

    // Общее для графиков: поля, сетка, метка под пальцем.
    abstract class Chart : Widget
    {
        protected int Touch = -1;                 // x последнего касания
        bool hold;
        protected Rectangle Plot { get { return new Rectangle(Ui.Px(48), Ui.Px(8), Math.Max(1, Width - Ui.Px(60)), Math.Max(1, Height - Ui.Px(68))); } }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); hold = true; Touch = e.X; Invalidate(); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (hold && e.X != Touch) { Touch = e.X; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); hold = false; }

        protected static void Line(Graphics g, Color c, float width, float x0, float y0, float x1, float y1) { using (Pen p = new Pen(c, width)) g.DrawLine(p, x0, y0, x1, y1); }

        protected void Level(Graphics g, int y, string text)
        {
            Rectangle r = Plot;
            Line(g, Ui.Line, 1, r.Left, y, r.Right, y);
            Ui.Draw(g, text, Ui.Font(13, false), new Rectangle(0, y - Ui.Px(10), r.Left - Ui.Px(8), Ui.Px(20)), Ui.Dim, Ui.Right);
        }

        protected void Under(Graphics g, int x, string text)
        {
            Rectangle r = Plot;
            int w = Ui.Width(text, Ui.Font(13, false)) + 2;
            if (x - w / 2 < r.Left - Ui.Px(20) || x + w / 2 > Width) return;
            Ui.Draw(g, text, Ui.Font(13, false), new Rectangle(x - w / 2, r.Bottom + Ui.Px(5), w, Ui.Px(20)), Ui.Dim, Ui.Center);
        }

        protected void Bubble(Graphics g, int x, int y, Color c, string a, string b)
        {
            Rectangle r = Plot;
            Line(g, Ui.Faint, 1, x, r.Top, x, r.Bottom);
            int d = Ui.Px(10), ring = Ui.Px(2);
            using (SolidBrush k = new SolidBrush(Ui.Card)) g.FillEllipse(k, x - d / 2 - ring, y - d / 2 - ring, d + 2 * ring, d + 2 * ring);
            using (SolidBrush k = new SolidBrush(c)) g.FillEllipse(k, x - d / 2, y - d / 2, d, d);
            int w = Math.Max(Ui.Width(a, Ui.Font(16, true)), Ui.Width(b, Ui.Font(13, false))) + Ui.Px(26), h = Ui.Px(54);
            int left = x + Ui.Px(14) + w > r.Right ? x - Ui.Px(14) - w : x + Ui.Px(14), top = y > r.Top + r.Height / 2 ? r.Top + Ui.Px(4) : r.Bottom - h - Ui.Px(4);
            Ui.Fill(g, new RectangleF(left, top, w, h), 10, Ui.Raised, Ui.Line);
            Ui.Draw(g, a, Ui.Font(16, true), new Rectangle(left + Ui.Px(12), top + Ui.Px(6), w, Ui.Px(22)), Ui.Text, Ui.Left);
            Ui.Draw(g, b, Ui.Font(13, false), new Rectangle(left + Ui.Px(12), top + Ui.Px(28), w, Ui.Px(20)), Ui.Dim, Ui.Left);
        }

        protected int Legend(Graphics g, int x, Color c, bool dash, string text)
        {
            int y = Height - Ui.Px(14), w = Ui.Width(text, Ui.Font(14, false));
            if (c == Ui.Faint) using (SolidBrush k = new SolidBrush(c)) g.FillEllipse(k, x + Ui.Px(7), y - Ui.Px(4), Ui.Px(8), Ui.Px(8));   // отдельные точки
            else using (Pen p = new Pen(c, Ui.Px(3))) { if (dash) p.DashPattern = new float[] { 2, 1.4f }; g.DrawLine(p, x, y, x + Ui.Px(22), y); }
            Ui.Draw(g, text, Ui.Font(14, false), new Rectangle(x + Ui.Px(30), y - Ui.Px(12), w + 2, Ui.Px(24)), Ui.Dim, Ui.Left);
            return x + Ui.Px(54) + w;
        }
    }

    class Curve : Chart
    {
        // Проверены на различимость при дальтонизме на этом фоне.
        internal static readonly Color Mains = Color.FromArgb(62, 155, 232), Drain = Color.FromArgb(217, 119, 31);
        List<Span> spans = new List<Span>();
        long from, to = 1;

        public void Set(List<Span> s, long a, long b) { spans = s; from = a; to = b; Invalidate(); }
        public void Forget() { Touch = -1; }

        int X(long t) { Rectangle r = Plot; return r.Left + (int)((double)(t - from) * r.Width / (to - from)); }
        float Y(double p) { Rectangle r = Plot; return r.Bottom - (float)(p * r.Height / 100); }
        static Color Of(Span s) { return s.Sleep ? Ui.Dim : s.Ac ? Mains : Drain; }

        protected override void Draw(Graphics g)
        {
            Rectangle r = Plot;
            for (int p = 0; p <= 100; p += 25) Level(g, (int)Y(p), p + "%");
            Marks(g);
            if (spans.Count == 0) { Ui.Draw(g, "Записей за это время пока нет", Ui.Font(17, false), r, Ui.Dim, Ui.Center); }
            // Подряд идущие отрезки одного вида рисуем одной линией, точки чаще пикселя не нужны.
            List<PointF> line = new List<PointF>();
            for (int i = 0; i < spans.Count; i++)
            {
                Span s = spans[i];
                if (line.Count == 0) line.Add(new PointF(X(s.From), Y(s.P0)));
                bool last = i == spans.Count - 1 || Of(spans[i + 1]) != Of(s);
                float x = X(s.To);
                if (last || x - line[line.Count - 1].X >= 1) line.Add(new PointF(x, Y(s.P1)));
                if (!last) continue;
                using (Pen p = new Pen(Of(s), Ui.Px(2.4f)))
                {
                    p.LineJoin = LineJoin.Round;
                    if (s.Sleep) p.DashPattern = new float[] { 2, 1.6f }; else p.StartCap = p.EndCap = LineCap.Round;
                    g.DrawLines(p, line.ToArray());
                }
                line.Clear();
            }
            int at = Legend(g, r.Left, Drain, false, "от батареи");
            at = Legend(g, at, Mains, false, "от сети");
            Legend(g, at, Ui.Dim, true, "сон или нет записей");
            Point(g);
        }

        void Marks(Graphics g)
        {
            Rectangle r = Plot;
            long span = to - from;
            bool days = span > 2 * 86400;
            int step = span <= 6 * 3600 ? 1 : days ? (span > 8 * 86400 ? 5 : 1) : 4;
            DateTime t = Clock.Local(from).Date, end = Clock.Local(to);
            for (int i = 0; i < 200 && t <= end; i++, t = days ? t.AddDays(step) : t.AddHours(step))
            {
                int x = X(Clock.Unix(t.ToUniversalTime()));
                if (x < r.Left) continue;
                Line(g, Ui.Line, 1, x, r.Bottom, x, r.Bottom + Ui.Px(5));
                Under(g, x, days ? t.ToString("dd.MM") : t.ToString("HH:mm"));
            }
        }

        void Point(Graphics g)
        {
            if (Touch < 0 || spans.Count == 0) return;
            Rectangle r = Plot;
            long t = from + (long)((double)Math.Max(0, Math.Min(r.Width, Touch - r.Left)) * (to - from) / r.Width);
            Span s = spans[0];
            foreach (Span x in spans) if (x.From <= t) s = x;
            t = Math.Max(s.From, Math.Min(s.To, t));
            double p = s.P0 + (s.P1 - s.P0) * (t - s.From) / Math.Max(1, s.Seconds);
            string what = s.Sleep ? "сон или нет записей" : s.Ac ? (s.Rate > 500 ? "заряжалась, " + (s.Rate / 1000).ToString("0") + " Вт" : "от сети") : "от батареи, " + (Math.Max(0, -s.Rate) / 1000).ToString("0") + " Вт";
            Bubble(g, X(t), (int)Y(p), Of(s), p.ToString("0") + "%", Clock.Local(t).ToString("dd.MM HH:mm") + ", " + what);
        }
    }

    class WearChart : Chart
    {
        IList<Wear> all = new List<Wear>();
        double[] smooth = { };

        public void Set(IList<Wear> w) { all = w; smooth = Stats.Smooth(w); Invalidate(); }

        protected override void Draw(Graphics g)
        {
            if (all.Count == 0) return;
            Rectangle r = Plot;
            double low = 100;
            foreach (Wear w in all) low = Math.Min(low, 100 * w.Full / w.Design);
            low = Math.Max(0, Math.Floor((low - 5) / 10) * 10);
            double high = 100;
            foreach (Wear w in all) high = Math.Max(high, 100 * w.Full / w.Design);
            high = Math.Ceiling(high / 5) * 5;
            int step = high - low > 40 ? 20 : high - low > 20 ? 10 : 5;
            DateTime a = all[0].Day, b = all[all.Count - 1].Day;
            double days = Math.Max(1, (b - a).TotalDays);
            Func<double, float> y = delegate(double p) { return r.Bottom - (float)((p - low) * r.Height / (high - low)); };
            Func<DateTime, int> x = delegate(DateTime d) { return r.Left + Ui.Px(8) + (int)((d - a).TotalDays * (r.Width - Ui.Px(16)) / days); };
            for (double p = low; p <= high; p += step) Level(g, (int)y(p), p + "%");
            Line(g, Ui.Faint, Ui.Px(1.5f), r.Left, y(100), r.Right, y(100));

            int ticks = Math.Min(6, (int)days);
            for (int i = 0; i <= ticks; i++) { DateTime d = a.AddDays(days * i / Math.Max(1, ticks)); Under(g, x(d), d.ToString(days > 300 ? "MM.yy" : "dd.MM")); }
            PointF[] line = new PointF[all.Count];
            for (int i = 0; i < line.Length; i++)
            {
                line[i] = new PointF(x(all[i].Day), y(smooth[i]));
                float d = Ui.Px(8), py = y(100 * all[i].Full / all[i].Design);
                using (SolidBrush k = new SolidBrush(Ui.Faint)) g.FillEllipse(k, line[i].X - d / 2, py - d / 2, d, d);
            }
            if (line.Length > 1) using (Pen p = new Pen(Curve.Mains, Ui.Px(2.4f))) { p.LineJoin = LineJoin.Round; g.DrawLines(p, line); }
            int at = Legend(g, r.Left, Curve.Mains, false, "ёмкость от заводской");
            Legend(g, at, Ui.Faint, false, "отдельные оценки контроллера");

            if (Touch < 0) return;
            int near = 0;
            for (int i = 1; i < line.Length; i++) if (Math.Abs(line[i].X - Touch) < Math.Abs(line[near].X - Touch)) near = i;
            Bubble(g, (int)line[near].X, (int)line[near].Y, Curve.Mains, smooth[near].ToString("0") + "%", all[near].Day.ToString("dd.MM.yy") + ", оценка " + (all[near].Full / 1000).ToString("0.0") + " Вт·ч");
        }
    }

    // Таблица с крупными строками.
    class Table : ScrollView
    {
        string[] titles = { };
        float[] parts = { };
        List<string[]> rows = new List<string[]>();
        string empty = "";

        public void Set(string[] t, float[] p, List<string[]> r, string none) { titles = t; parts = p; rows = r; empty = none; Invalidate(); }
        public override int Need(int width) { return Ui.Px(34) + rows.Count * Ui.Px(44); }

        protected override void Draw(Graphics g)
        {
            if (rows.Count == 0) { Ui.Draw(g, empty, Ui.Font(17, false), ClientRectangle, Ui.Dim, Ui.Center); return; }
            Row(g, titles, 0, Ui.Px(34), Ui.Font(14, false), Ui.Dim);
            for (int i = 0; i < rows.Count; i++)
            {
                int y = Ui.Px(34) + i * Ui.Px(44);
                using (Pen p = new Pen(Ui.Line, 1)) g.DrawLine(p, 0, y, Width, y);
                Row(g, rows[i], y, Ui.Px(44), Ui.Font(16, false), Ui.Text);
            }
        }

        void Row(Graphics g, string[] cells, int y, int h, Font f, Color c)
        {
            float x = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                float w = parts[i] * Width;
                Ui.Draw(g, cells[i], f, new Rectangle((int)x, y, (int)w - Ui.Px(10), h), c, Ui.Left);
                x += w;
            }
        }
    }
}
