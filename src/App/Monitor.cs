// Оверлей данных и замеры: окно поверх игры, вкладки и всё, что их кормит.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BlazeButtons
{
    // Один блок показателей. На Windows прозрачен только фон, текст остаётся ярким.
    class MonitorWindow : Floating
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

        static readonly bool windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
        MonitorLook.Block block;
        int back;
        bool complained;

        public void Display(MonitorLook.Block b, int backPercent)
        {
            block = b; back = backPercent;
            Place(b.Corner, b.Size, 0, windows ? 0 : Ui.Px(14));
            Taken[b.Corner] = b.Size.Height;
            if (!Visible) Show();
            if (windows) Layered(); else Invalidate();
            Raise();
        }

        public void Away(string corner) { Taken.Remove(corner); if (Visible) Hide(); }

        void Layered()
        {
            using (Bitmap bmp = new Bitmap(block.Size.Width, block.Size.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp)) MonitorLook.Paint(g, block, Point.Empty, back);
                IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(dc, hb);
                try
                {
                    Pair at = new Pair(Left, Top), size = new Pair(bmp.Width, bmp.Height), from = new Pair(0, 0);
                    Blend f = new Blend();
                    f.Alpha = 255; f.Format = 1;   // AC_SRC_ALPHA
                    if (!UpdateLayeredWindow(Handle, screen, ref at, ref size, dc, ref from, 0, ref f, 2) && !complained)
                    {
                        complained = true;
                        Log.Write("ОШИБКА", "Оверлей не нарисован, код " + Marshal.GetLastWin32Error());
                    }
                }
                finally { SelectObject(dc, old); DeleteObject(hb); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
            }
        }

        protected override void OnPaint(PaintEventArgs e) { if (!windows && block != null) MonitorLook.Paint(e.Graphics, block, Point.Empty, 100); }
    }

    // Окна по местам экрана: до шести.
    sealed class MonitorWindows : IDisposable
    {
        readonly Dictionary<string, MonitorWindow> all = new Dictionary<string, MonitorWindow>();

        public void Display(MonitorSettings s, Sample now, string note, Color noteColor)
        {
            List<MonitorLook.Block> blocks = MonitorLook.Blocks(s, now, note, noteColor, Screen.PrimaryScreen.Bounds.Size - new Size(Ui.Px(24), Ui.Px(24)));
            foreach (KeyValuePair<string, MonitorWindow> w in all)
                if (!blocks.Exists(delegate(MonitorLook.Block b) { return b.Corner == w.Key; })) w.Value.Away(w.Key);
            foreach (MonitorLook.Block b in blocks)
            {
                MonitorWindow w;
                if (!all.TryGetValue(b.Corner, out w)) all[b.Corner] = w = new MonitorWindow();
                w.Display(b, s.Back.Value);
            }
        }

        public void Away() { foreach (KeyValuePair<string, MonitorWindow> w in all) w.Value.Away(w.Key); }
        public void Dispose() { foreach (MonitorWindow w in all.Values) w.Dispose(); }
    }

    // Оверлей данных. Считает кадры, только пока он включён или они нужны какому-нибудь модулю.
    sealed class Monitoring : IGameWatch, ISensors, IDisposable
    {
        readonly MonitorSettings settings;
        readonly Sensors sensors;
        readonly Action save;
        readonly FrameLog frames = new FrameLog();
        readonly MonitorWindows window = new MonitorWindows();
        readonly int self = Process.GetCurrentProcess().Id;
        readonly HashSet<object> needs = new HashSet<object>();
        readonly List<Func<GameNote>> notes = new List<Func<GameNote>>();
        public readonly BatteryWatch Battery = new BatteryWatch();
        public event Action Changed = delegate { };
        public event Action<string> Failed = delegate { };
        public Action<string, Color> Say = delegate { };   // строка состояния страницы «Оверлей»
        public Func<int> ConsoleMode = delegate { return 0; };   // код режима устройства, 0: кнопку режима ещё не нажимали
        public Func<string[]> ModeNames;
        public bool Watched;   // открыта вкладка, где показатели видны без игры
        public Sample Now = new Sample();
        FpsMeter meter;
        IPower power;
        int pid;
        bool own;            // открыто наше окно: монитор его только загораживал бы
        string game = "", flash = "", complaint = "";
        Color flashColor;
        DateTime flashUntil, retry, nextDraw, nextNote, powerAt, saveAt = DateTime.MaxValue;
        PowerReading reading;

        internal static Func<int> Foreground = Native.ForegroundGame;   // заменяется при проверке без Windows
        internal static Func<FrameLog, FpsMeter> OpenMeter = delegate(FrameLog f) { return new FpsMeter(f); };
        internal static Func<bool> FullScreen = Native.ForegroundFills;
        internal static Func<Sensors, Sample> ReadSensors = delegate(Sensors x) { x.On = true; return x.Last; };

        public Monitoring(MonitorSettings s, Action saveConfig)
        {
            settings = s; save = saveConfig;
            sensors = new Sensors(Application.ExecutablePath);
        }

        // Ватты и температуру процессора даёт модуль «Мощность», если он включён.
        public IPower Power { set { power = value; if (power != null && !Safe.Run("мощность", delegate { power.Reading += delegate(PowerReading r) { if (r == null) return; reading = r; powerAt = DateTime.UtcNow; }; })) power = null; } }

        public bool OverlayOn { get { return On; } set { On = value; } }
        public int Pid { get { return pid; } }
        public string Name { get { return game; } }
        public double Fps { get { return pid == 0 || meter == null ? 0 : frames.Fps(pid, DateTime.UtcNow.ToFileTimeUtc()); } }
        bool IGameWatch.FullScreen { get { return FullScreen(); } }
        public FrameLog Frames { get { return frames; } }
        public void Need(object who, bool on) { if (on ? needs.Add(who) : needs.Remove(who)) { retry = nextDraw = DateTime.MinValue; } }
        // Показатели для модулей, например для виджетов. Игровых здесь нет: без оверлея кадры не считаются.
        static readonly string[] OfGame = { "fps", "low", "frame", "api", "graph" };
        readonly Dictionary<object, string[]> asked = new Dictionary<object, string[]>();
        IList<Metric> ISensors.All { get { return Array.FindAll(Metric.All, delegate(Metric m) { return Array.IndexOf(OfGame, m.Id) < 0; }); } }
        Sample ISensors.Now { get { return Now; } }
        void ISensors.Need(object who, params string[] ids)
        {
            lock (asked)
            if (ids == null || ids.Length == 0) asked.Remove(who);
            else { if (!asked.ContainsKey(who)) nextDraw = DateTime.MinValue; asked[who] = ids; }
        }

        // Нужен ли показатель оверлею, открытой странице или модулю.
        bool Wanted(bool data, params string[] ids)
        {
            if (data && settings.Shows(ids)) return true;
            lock (asked) foreach (string[] l in asked.Values) foreach (string id in l) if (Array.IndexOf(ids, id) >= 0) return true;
            return false;
        }

        public void AddNote(Func<GameNote> note) { notes.Add(note); }
        public void Flash(string text, Color c, int seconds) { flash = text ?? ""; flashColor = c; flashUntil = DateTime.UtcNow.AddSeconds(seconds); nextDraw = DateTime.MinValue; }

        GameNote Note()
        {
            GameNote first = null;
            foreach (Func<GameNote> f in notes.ToArray())
            {
                GameNote n = null;
                try { n = f(); }
                catch (Exception e) { notes.Remove(f); Log.Write("ОШИБКА", "Подпись модуля: " + e); }
                if (n == null) continue;
                n.Text = n.Text ?? ""; n.Latin = n.Latin ?? "";
                if (n.Force) return n;
                if (first == null) first = n;
            }
            return first;
        }

        public bool On
        {
            get { return settings.On; }
            set { if (settings.On == value) return; settings.On = value; Log.Write("FPS", "Оверлей данных " + (value ? "включён" : "выключен")); retry = DateTime.MinValue; save(); Safe.Raise("смена оверлея", Changed); }
        }

        // Назначенная кнопка: показать, следующий пресет, убрать.
        public void Step()
        {
            settings.Step();
            Log.Write("FPS", settings.On ? "Оверлей данных: пресет " + (settings.Current + 1) + ", " + settings.Name : "Оверлей данных выключен");
            retry = nextDraw = DateTime.MinValue;
            saveAt = DateTime.UtcNow.AddMilliseconds(700);
            Safe.Raise("смена оверлея", Changed);
        }

        // Ползунок меняет настройку много раз подряд, файл пишем один раз.
        public void SaveSoon() { saveAt = DateTime.UtcNow.AddMilliseconds(700); nextDraw = DateTime.MinValue; }

        public void Tick()
        {
            DateTime now = DateTime.UtcNow;
            long t = now.ToFileTimeUtc();
            if (now >= saveAt) { saveAt = DateTime.MaxValue; save(); }
            bool need = settings.On || needs.Count > 0;
            bool shown = settings.On || Watched, data = shown || asked.Count > 0;
            if (power != null)
            {
                bool watts = Wanted(shown, "cputemp", "cpuw", "limit");
                if (!Safe.Run("мощность", delegate { power.Watch(this, watts); })) power = null;   // оверлей работает и без неё
            }
            sensors.Voltage = Watched || Wanted(true, "batv");
            if (need && meter == null && now >= retry) Open(now);
            else if (!need && meter != null) { meter.Dispose(); meter = null; Log.Write("FPS", "Счётчик кадров остановлен"); }
            if (need)
            {
                int p = Foreground();
                own = p == self;
                if (own) p = 0;
                if (p != pid) { pid = p; game = p == 0 ? "" : Native.ProcessName(p); }
            }
            if (now < nextDraw) return;
            nextDraw = now.AddMilliseconds(500);
            bool flashing = now < flashUntil;
            double fps = !need || pid == 0 ? 0 : frames.Fps(pid, t);
            Sample s = null;
            if (data)
            {
                s = ReadSensors(sensors).Copy();
                if ((now - powerAt).TotalSeconds <= 6) { s.CpuTemp = reading.Temp; s.CpuW = reading.Watts; s.LimitW = reading.LimitW; }
                s.ConsoleMode = PerfMode.Index(ConsoleMode()); if (s.ConsoleMode >= 0) s.ConsoleName = ModeNames()[s.ConsoleMode];
                s.Fps = fps; s.Minutes = Battery.Minutes;
                if (pid != 0 && settings.Shows("api")) s.Api = GameApi.Of(pid, frames.Source(pid, t));
                if (pid != 0 && settings.Shows("low")) s.Low = frames.Low(pid, t);
                if (pid != 0 && settings.Shows("graph")) s.Frames = frames.Recent(pid, t, 120);
                Now = s;
            }
            else sensors.On = false;
            GameNote note = Note();
            bool force = note != null && note.Force;
            if (!force && !flashing && (!settings.On || own)) { window.Away(); Rtss.Clear(); return; }
            bool said = flashing && !force;
            if (OnRtss(s, note == null ? "" : note.Latin)) window.Away();
            else window.Display(settings, settings.On && !own ? s : null, said ? flash : note == null ? "" : note.Text, said ? flashColor : note == null ? Ui.Dim : note.Color);
            if (need && now >= nextNote)
            {
                nextNote = now.AddSeconds(30);
                Log.Write("FPS", (pid == 0 ? "игры нет" : game + ": " + fps.ToString("0.0")) + ", событий DXGI " + frames.Dxgi + ", ядра " + frames.Kernel + (pid != 0 && fps <= 0 ? frames.About(pid, t) : ""));
            }
        }

        int hiddenFor;        // игра, для которой уже сказали, что окно не видно
        bool viaRtss;
        internal static Func<bool> Exclusive = GameApi.Exclusive;

        // Окно поверх монопольного полного экрана не видно, тогда выручает RTSS, если он запущен.
        bool OnRtss(Sample s, string note)
        {
            bool covered = settings.Output != 1 && pid != 0 && Exclusive();
            bool ok = (settings.Output == 2 || covered) && s != null && settings.On && !own && Rtss.Show(MonitorLook.Tagged(settings, s, note));
            if (ok != viaRtss) { viaRtss = ok; Log.Write("ВЫВОД", ok ? "Через RTSS" : "Окном"); }
            if (!ok) Rtss.Clear();
            if (!ok && pid != 0 && hiddenFor != pid && (covered || settings.Output == 2))
            {
                hiddenFor = pid;
                string why = covered ? game + " занимает экран монопольно, окно поверх неё не видно. Выберите в игре «без рамки» или запустите RTSS." : "RTSS не запущен, поэтому оверлей выводится окном.";
                Log.Write("ВЫВОД", why); Say(why, Ui.Warn);
            }
            return ok;
        }

        public void OutputChanged() { hiddenFor = 0; nextDraw = DateTime.MinValue; }

        void Open(DateTime now)
        {
            retry = now.AddSeconds(30);
            try
            {
                meter = OpenMeter(frames);
                nextNote = now.AddSeconds(5);
                Log.Write("FPS", "Счётчик кадров запущен");
                complaint = "";
            }
            catch (Exception e)
            {
                if (complaint != e.Message) Log.Write("ОШИБКА", "FPS: " + (e is UserException ? e.Message : e.ToString()));
                complaint = e.Message;
                Say(e.Message, Ui.Warn);
                Safe.Raise("сбой счётчика кадров", Failed, e.Message);
            }
        }

        public void Dispose()
        {
            sensors.On = false;
            if (meter != null) meter.Dispose();
            window.Dispose();
            Rtss.Clear();
        }
    }

    // Вкладки в один ряд.
    public class TabStrip : Widget
    {
        readonly string[] names;
        public int Current;
        public event Action Changed = delegate { };
        public TabStrip(params string[] n) { names = n; }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = Math.Max(0, Math.Min(names.Length - 1, e.X * names.Length / Math.Max(1, Width)));
            if (i == Current) return;
            Current = i; Invalidate(); Changed();
        }

        protected override void Draw(Graphics g)
        {
            Ui.Fill(g, ClientRectangle, 12, Ui.Raised, Color.Empty);
            int w = Width / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                Rectangle r = new Rectangle(i * w, 0, w, Height);
                if (i == Current) Ui.Fill(g, r, 12, Ui.Accent, Color.Empty);
                Ui.Draw(g, names[i], Ui.Font(16, true), r, i == Current ? Color.White : Ui.Dim, Ui.Center);
            }
        }
    }

    // Все пресеты: название, как выглядит, участие в цикле и правка.
    class PresetsView : ScrollView
    {
        public MonitorSettings Settings;
        public Sample Now = new Sample();
        int Row { get { return Ui.Px(104); } }
        int Side { get { return Ui.Px(150); } }
        bool Full { get { return Settings.Presets.Count >= MonitorSettings.Most; } }

        public override int Need(int width) { return Settings.Presets.Count * Row + (Full ? 0 : Ui.Px(64)); }

        // Что под пальцем: номер пресета и часть строки. Новый пресет имеет номер Count.
        public int Part(Point p, out int n)
        {
            n = Math.Min(p.Y / Row, Settings.Presets.Count);
            if (p.X >= Width - Side) return 2;
            return p.X >= Width - 2 * Side ? 1 : 0;
        }

        protected override void Draw(Graphics g)
        {
            int gap = Ui.Px(10), m = Ui.Px(16);
            for (int n = 0; n < Settings.Presets.Count; n++)
            {
                MonitorPreset p = Settings.Preset(n);
                bool on = n == Settings.Current;
                Rectangle r = new Rectangle(0, n * Row, Width, Row - gap);
                Ui.Fill(g, r, 14, Ui.Card, on ? Ui.Accent : Color.Empty);
                Ui.Draw(g, p.Name, Ui.Font(17, true), new Rectangle(m, r.Y + Ui.Px(20), Ui.Px(150), Ui.Px(26)), Ui.Text, Ui.Left);
                Ui.Draw(g, on ? "выбран" : "коснитесь", Ui.Font(14, false), new Rectangle(m, r.Y + Ui.Px(48), Ui.Px(150), Ui.Px(20)), on ? Ui.Accent : Ui.Faint, Ui.Left);
                Preview(g, p, new Rectangle(Ui.Px(176), r.Y + Ui.Px(8), Width - 2 * Side - Ui.Px(188), r.Height - Ui.Px(16)));
                int h = Ui.Px(46), y = r.Y + (r.Height - h) / 2;
                Rectangle c = new Rectangle(Width - 2 * Side, y, Side - gap, h), e = new Rectangle(Width - Side, y, Side - m, h);
                Ui.Fill(g, c, 12, p.InCycle ? Color.FromArgb(30, 62, 52) : Ui.Raised, Color.Empty);
                Ui.Draw(g, p.InCycle ? "Листать: да" : "Листать: нет", Ui.Font(15, true), c, p.InCycle ? Ui.Good : Ui.Dim, Ui.Center);
                Ui.Fill(g, e, 12, Ui.Accent, Color.Empty);
                Ui.Draw(g, "Изменить", Ui.Font(15, true), e, Color.White, Ui.Center);
            }
            if (Full) return;
            Rectangle a = new Rectangle(1, Settings.Presets.Count * Row, Width - 3, Ui.Px(52));
            using (GraphicsPath path = Ui.Round(a, Ui.Px(14))) using (Pen pen = new Pen(Ui.Line, Ui.Px(2))) { pen.DashStyle = DashStyle.Dash; g.DrawPath(pen, path); }
            Ui.Draw(g, "+  Новый пресет", Ui.Font(16, true), a, Ui.Dim, Ui.Center);
        }

        // Блоки рядом, уменьшенные до размера карточки.
        void Preview(Graphics g, MonitorPreset p, Rectangle r)
        {
            using (GraphicsPath path = Ui.Round(r, Ui.Px(10)))
            using (LinearGradientBrush sky = new LinearGradientBrush(r, Color.FromArgb(104, 124, 146), Color.FromArgb(44, 52, 44), 20f)) g.FillPath(sky, path);
            List<MonitorLook.Block> l = MonitorLook.Blocks(p, Now, "", Color.White, Screen.PrimaryScreen.Bounds.Size - new Size(Ui.Px(24), Ui.Px(24)));
            int w = 0, h = 1, gap = Ui.Px(12), m = Ui.Px(6);
            foreach (MonitorLook.Block b in l) { w += b.Size.Width + (w > 0 ? gap : 0); h = Math.Max(h, b.Size.Height); }
            if (w == 0) { Ui.Draw(g, "пусто", Ui.Font(14, false), r, Color.White, Ui.Center); return; }
            float k = Math.Min(1, Math.Min((r.Width - 2f * m) / w, (r.Height - 2f * m) / h)), x = r.X + m;
            foreach (MonitorLook.Block b in l)
            {
                GraphicsState was = g.Save();
                g.TranslateTransform(x, r.Y + (r.Height - b.Size.Height * k) / 2); g.ScaleTransform(k, k);
                MonitorLook.Paint(g, b, Point.Empty, p.Back.Value);
                g.Restore(was);
                x += (b.Size.Width + gap) * k;
            }
        }
    }

    // «Оверлей»: включить, выбрать пресет, открыть редактор.
    class MonitorPage : Page
    {
        const string Hint = "Назначенная кнопка показывает оверлей, листает пресеты с отметкой «Листать: да» и убирает его.";
        readonly Card top = new Card();
        readonly Switch show = new Switch("Показывать поверх игры", "в самой программе он скрыт");
        readonly MonitorSettings settings;
        readonly PresetsView view = new PresetsView();
        readonly ScrollBox box;
        readonly Monitoring monitor;
        readonly Action save;
        DateTime next;
        public Needs Needs;                               // null: о модулях ничего не известно
        public Action<string> OpenPage = delegate { };
        readonly Card lack = new Card();                  // чего не хватает выбранному пресету
        readonly Caption lackText = new Caption("", 15, false, Ui.Warn, true);
        readonly Btn lackOpen;
        Need need;

        public MonitorPage(MonitorSettings s, Monitoring m, Action saveSettings) : base("Оверлей данных", "Оверлей")
        {
            monitor = m; settings = s; save = saveSettings;
            show.Checked = m.On;
            show.Changed += delegate { m.On = show.Checked; };
            m.Changed += delegate { show.Checked = m.On; view.Invalidate(); };
            view.Settings = s;
            box = new ScrollBox(view);
            box.Tapped += Tap;
            m.Say = Say;
            top.Controls.Add(show);
            lackOpen = new Btn("", Look.Normal, delegate { if (need != null && need.Page != null) OpenPage(need.Page); });
            lack.Controls.Add(lackText); lack.Controls.Add(lackOpen); lack.Visible = false;
            Controls.AddRange(new Control[] { top, lack, box });
            Tip();
        }

        void Tap(Point p)
        {
            int n, part = view.Part(p, out n);
            if (n >= settings.Presets.Count) { if (settings.Presets.Count < MonitorSettings.Most) Create(); return; }
            if (part == 1) settings.Preset(n).InCycle = !settings.Preset(n).InCycle;
            else if (n != settings.Current) settings.Select(n);
            Saved();
            if (part == 2) Edit();
        }

        void Saved() { save(); monitor.SaveSoon(); Lacks(); box.Fit(); Tip(); }

        // Каких данных не будет и куда за ними идти.
        void Lacks()
        {
            Need n = Needs == null ? null : Needs.Of(settings, monitor.Now);
            string was = need == null ? "" : need.Text + need.Page, now = n == null ? "" : n.Text + n.Page;
            if (was == now) return;
            need = n;
            lackText.Text = n == null ? "" : n.Text;
            lackOpen.Text = n == null || n.Page == null ? "" : "Открыть «" + n.Page + "»";
            PerformLayout();
        }

        // Узнать DirectX или Vulkan можно, только открыв процесс игры на чтение, как это делают и читы.
        void Tip()
        {
            if (settings.Shows("api")) Say("Античит: показатель «DirectX / Vulkan» читает список библиотек игры. Для сетевых игр его лучше убрать из пресета.", Ui.Warn);
            else Say(Hint);
        }

        void Create()
        {
            List<string> names = new List<string>(MonitorPreset.Templates);
            names.Add("Копия выбранного: " + settings.Name);
            int i = Sheet.Pick(FindForm(), "Новый пресет", names, -1);
            if (i < 0) return;
            MonitorPreset p = i < MonitorPreset.Templates.Length ? MonitorPreset.From(i) : settings.Snapshot();
            if (i == MonitorPreset.Templates.Length) p.Name = "Копия";
            settings.Add(p);
            Saved(); Edit();
        }

        public OverlayEditor Editor() { return new OverlayEditor(settings, delegate { return monitor.Now; }, monitor.SaveSoon, Needs); }

        void Edit()
        {
            bool delete;
            using (OverlayEditor e = Editor()) { e.ShowDialog(FindForm()); delete = e.Delete; }
            if (delete) settings.Remove(settings.Current);
            Saved();
        }

        // Без игры и прав администратора части данных нет. Для образца подставляем правдоподобные.
        // Чего не будет без модуля, остаётся прочерком: иначе образец обещал бы лишнее.
        public static Sample Example(Sample now, Needs needs)
        {
            Predicate<string> no = delegate(string id) { return needs != null && needs.Of(id, now) != null; };
            Sample s = now.Copy();
            if (!(s.Fps > 0))
            {
                s.Fps = 60; s.Low = 48; s.Api = "DX12"; s.Frames = new double[90];
                for (int i = 0; i < 90; i++) s.Frames[i] = 16.7 + 1.5 * Math.Sin(i * 0.7) + (i % 37 == 20 ? 9 : 0);
            }
            if (s.Api == null) s.Api = "DX12";
            if (double.IsNaN(s.Low)) s.Low = s.Fps * 0.8;
            if (s.Frames == null) s.Frames = new double[] { 16, 17, 16, 18, 16 };
            if (double.IsNaN(s.CpuTemp) && !no("cputemp")) s.CpuTemp = 68;
            if (double.IsNaN(s.CpuW) && !no("cpuw")) s.CpuW = 20;
            if (double.IsNaN(s.LimitW) && !no("limit")) s.LimitW = 20;
            if (double.IsNaN(s.Minutes)) s.Minutes = -95;
            if (s.ConsoleMode < 0 && !no("conmode")) { s.ConsoleMode = 1; s.ConsoleName = "Сбалансированный"; }
            return s;
        }

        public void Tick()
        {
            if (DateTime.UtcNow < next) return;
            next = DateTime.UtcNow.AddSeconds(1);
            view.Now = Example(monitor.Now, Needs);
            Lacks();
            view.Invalidate();
        }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), h = Ui.Px(70), m = Ui.Px(20);
            Put(top, 0, y, width, h); Put(show, m, Ui.Px(6), width - 2 * m, h - Ui.Px(12));
            y += h + Ui.Px(Gap);
            lack.Visible = need != null;
            if (need != null)
            {
                lackOpen.Visible = need.Page != null;
                int b = need.Page == null ? 0 : lackOpen.Wide + m, w = width - 2 * m - b, lh = Math.Max(lackText.Need(w), need.Page == null ? 0 : Ui.Px(44)) + Ui.Px(24);
                Put(lack, 0, y, width, lh);
                int th = lackText.Need(w);
                Put(lackText, m, (lh - th) / 2, w, th);
                if (need.Page != null) Put(lackOpen, width - m - lackOpen.Wide, (lh - Ui.Px(44)) / 2, lackOpen.Wide, Ui.Px(44));
                y += lh + Ui.Px(Gap);
            }
            Put(box, 0, y, width, height - y - Ui.Px(Foot));
        }
    }
}
