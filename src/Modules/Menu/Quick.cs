// Быстрое меню поверх игры. Не забирает фокус, поэтому игра не сворачивается.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Быстрое меню")]
[assembly: AssemblyDescription("Окно поверх игры: пресеты мощности, яркость, громкость, частота экрана, переключатели модулей")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("5.4.0.0")]
[assembly: AssemblyFileVersion("5.4.0.0")]

namespace BlazeButtons.Menu
{
    // Яркость, громкость и частота экрана. Чтение возвращает -1, если значение недоступно.
    static class Hardware
    {
        public static int Brightness()
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
            using (ManagementObjectCollection c = s.Get())
                foreach (ManagementObject o in c) using (o) return Convert.ToInt32(o["CurrentBrightness"]);
            return -1;
        }

        public static void SetBrightness(int percent)
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
            using (ManagementObjectCollection c = s.Get())
                foreach (ManagementObject o in c) using (o) o.InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)percent });
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr n);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
            [PreserveSig] int GetChannelCount(out int n);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        }

        static T Volume<T>(Func<IAudioEndpointVolume, T> use)
        {
            object e = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))), v = null;
            IMMDevice d = null;
            try
            {
                Marshal.ThrowExceptionForHR(((IMMDeviceEnumerator)e).GetDefaultAudioEndpoint(0, 1, out d));
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                Marshal.ThrowExceptionForHR(d.Activate(ref iid, 23, IntPtr.Zero, out v));
                return use((IAudioEndpointVolume)v);
            }
            finally { foreach (object o in new object[] { v, d, e }) if (o != null) Marshal.ReleaseComObject(o); }
        }

        public static int Loudness()
        {
            return Volume(delegate(IAudioEndpointVolume v) { float f; Marshal.ThrowExceptionForHR(v.GetMasterVolumeLevelScalar(out f)); return (int)Math.Round(f * 100); });
        }

        public static void SetLoudness(int percent)
        {
            Volume(delegate(IAudioEndpointVolume v) { Guid none = Guid.Empty; Marshal.ThrowExceptionForHR(v.SetMasterVolumeLevelScalar(percent / 100f, ref none)); return 0; });
        }

        // DEVMODEW: 220 байт, частота со смещением 184.
        const int ModeSize = 220;
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, [In, Out] byte[] data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettings(byte[] data, uint flags);

        static byte[] Mode(int n)
        {
            byte[] b = new byte[ModeSize];
            b[68] = ModeSize;
            return EnumDisplaySettings(null, n, b) ? b : null;
        }

        public static int Rate() { byte[] m = Mode(-1); return m == null ? -1 : BitConverter.ToInt32(m, 184); }

        // Частоты, доступные при текущем разрешении.
        public static List<int> Rates()
        {
            List<int> l = new List<int>();
            byte[] now = Mode(-1), m;
            for (int i = 0; now != null && (m = Mode(i)) != null; i++)
            {
                int f = BitConverter.ToInt32(m, 184);
                if (BitConverter.ToInt64(m, 172) == BitConverter.ToInt64(now, 172) && BitConverter.ToInt32(m, 168) == BitConverter.ToInt32(now, 168) && f >= 40 && !l.Contains(f)) l.Add(f);
            }
            l.Sort();
            return l;
        }

        public static void SetRate(int hz)
        {
            byte[] m = Mode(-1);
            if (m == null) throw new InvalidOperationException("не читается режим экрана");
            BitConverter.GetBytes(hz).CopyTo(m, 184);
            BitConverter.GetBytes(0x180000 | 0x400000).CopyTo(m, 72);   // размер и частота
            int r = ChangeDisplaySettings(m, 1);                        // запомнить и после перезагрузки
            if (r != 0) throw new InvalidOperationException("Windows не сменила частоту, код " + r);
        }
    }

    // Пока идёт запись, помнит только последнее значение: ползунок не ставит команды в очередь.
    class Latest
    {
        readonly Action<int> write;
        readonly string name;
        int value;
        bool dirty, busy;
        readonly Action<string> complain;
        public Latest(string what, Action<int> w, Action<string> error) { name = what; write = w; complain = error; }

        public void Set(int v)
        {
            lock (this) { value = v; dirty = true; if (busy) return; busy = true; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                for (; ; )
                {
                    int x;
                    lock (this) { if (!dirty) { busy = false; return; } x = value; dirty = false; }
                    try { write(x); }
                    catch (Exception e) { complain(name + ": " + e.Message); }
                }
            });
        }
    }

    public class MenuModule : Module
    {
        QuickMenu menu;
        public override string Id { get { return "menu"; } }
        public override void Start(IHost host)
        {
            MenuSettings s = host.Load<MenuSettings>();
            menu = new QuickMenu(host, s);
            host.AddAction("menu", "Быстрое меню", menu.Toggle);
            host.AddPage(Glyph.Menu, new MenuPage(host, s, menu));
        }
        public override void Tick() { menu.Tick(); }
        public override void Stop() { menu.Dispose(); }
    }

    class QuickMenu : Form
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        const int IdleSeconds = 25, Row = 5;
        internal static Func<int> ReadBrightness = Hardware.Brightness, ReadLoudness = Hardware.Loudness, ReadRate = Hardware.Rate;   // заменяются при проверке без Windows
        internal static Func<List<int>> ReadRates = Hardware.Rates;
        readonly IHost host;
        readonly MenuSettings settings;
        readonly IPower power;        // null: модуль выключен
        readonly IAutoPower pilot;
        readonly List<PresetTile> tiles = new List<PresetTile>();
        readonly List<Chip> chips = new List<Chip>();       // переключатели других модулей
        readonly List<QuickItem> items = new List<QuickItem>();
        readonly Card back = new Card();
        readonly Caption title = new Caption("Быстрое меню", 22, true, Ui.Text, false);
        readonly Btn close, rate;
        readonly Switch auto = new Switch("Автомощность", "держать FPS наименьшими ваттами"), show = new Switch("Оверлей данных", "FPS, загрузка, частоты, память");
        readonly Slider target, bright = new Slider("Яркость", 1, 100, 50, "%"), loud = new Slider("Громкость", 0, 100, 50, "%");
        readonly Latest setBright, setLoud;
        List<int> rates = new List<int>();
        int hz = -1;
        bool filling;
        Point cursor;
        DateTime touched;
        readonly Pad pad = new Pad();
        readonly System.Windows.Forms.Timer padTimer = new System.Windows.Forms.Timer();   // Tick приходит пять раз в секунду, для нажатий это редко
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        readonly Caption keys = new Caption("Крестовина выбирает, A нажимает, B закрывает", 14, false, Ui.Dim, false);
        internal Control Chosen;      // что выбрано геймпадом; null: им ещё не пользовались
        bool hasPad, closing;
        IntPtr game;                  // окно, у которого забрали управление

        public QuickMenu(IHost h, MenuSettings s)
        {
            host = h; settings = s; power = h.Find<IPower>(); pilot = h.Find<IAutoPower>();
            setBright = new Latest("Яркость", Hardware.SetBrightness, h.Error); setLoud = new Latest("Громкость", Hardware.SetLoudness, h.Error);
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; BackColor = Ui.Line;
            back.BackColor = Ui.Back;
            close = new Btn("Закрыть", Look.Normal, Hide);
            rate = new Btn("", Look.Normal, NextRate);
            target = new Slider("Цель", pilot == null ? 20 : pilot.Least, pilot == null ? 120 : pilot.Most, pilot == null ? 40 : pilot.Target, "FPS");
            foreach (Slider each in new Slider[] { target, bright, loud }) each.Lead = 130;
            bright.Color = Ui.Warn; loud.Color = Ui.Cool; target.Color = Ui.Good;
            auto.Changed += delegate { if (!filling) pilot.On = auto.Checked; };
            show.Changed += delegate { if (!filling) host.Game.OverlayOn = show.Checked; };
            target.Changed += delegate { if (!filling) pilot.Target = target.Value; };
            bright.Changed += delegate { if (!filling) setBright.Set(bright.Value); };
            loud.Changed += delegate { if (!filling) setLoud.Set(loud.Value); };
            back.Controls.AddRange(new Control[] { title, close, rate, auto, show, target, bright, loud, keys });
            back.Paint += delegate(object o, PaintEventArgs e) { Ring(e.Graphics); };
            padTimer.Interval = 25; padTimer.Tick += delegate { Listen(); };
            Controls.Add(back);
            host.Game.Changed += delegate { if (Visible) Fill(); };
            if (pilot != null) pilot.Changed += delegate { if (Visible) Fill(); };
            if (power != null) power.PresetsChanged += delegate { if (Visible) Fill(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80 | 0x8 | 0x08000000; return p; } }   // TOOLWINDOW, TOPMOST, NOACTIVATE

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }   // WM_MOUSEACTIVATE: нажатие принять, фокус оставить игре
            base.WndProc(ref m);
        }

        public void Toggle()
        {
            if (Visible) { Hide(); return; }
            hasPad = settings.Pad && Pad.Read().Here;
            Chosen = null; closing = false; pad.Reset();
            Fill();
            if (settings.Extra) foreach (QuickItem q in items) q.Opened();
            touched = DateTime.UtcNow; cursor = Cursor.Position;
            Show();
            padTimer.Enabled = settings.Pad;
            if (hasPad && settings.Focus) Grab();
            host.Log("открыто" + (hasPad ? ", геймпад есть" + (game != IntPtr.Zero ? ", управление у меню" : "") : ""));
            ThreadPool.QueueUserWorkItem(delegate
            {
                int b = settings.Bright ? Read("Яркость", ReadBrightness) : -1, l = settings.Loud ? Read("Громкость", ReadLoudness) : -1, h = settings.Rate ? Read("Частота", ReadRate) : -1;
                List<int> all;
                try { all = settings.Rate ? ReadRates() : new List<int>(); } catch (Exception e) { host.Error("Частота: " + e.Message); all = new List<int>(); }
                try { BeginInvoke((MethodInvoker)delegate { Values(b, l, h, all); }); }
                catch (InvalidOperationException) { }   // окно закрывается
            });
        }

        // Пока активно окно меню, большинство игр не слушает геймпад. Закрыли меню: возвращаем как было.
        void Grab()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            IntPtr was = GetForegroundWindow();
            if (was == Handle || was == IntPtr.Zero) return;
            if (SetForegroundWindow(Handle) && GetForegroundWindow() == Handle) game = was; else host.Log("Windows не отдала управление, игра тоже видит нажатия");
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) return;
            padTimer.Enabled = false;
            if (game == IntPtr.Zero) return;
            IntPtr back = game;
            game = IntPtr.Zero;
            if (GetForegroundWindow() == Handle || GetForegroundWindow() == IntPtr.Zero) SetForegroundWindow(back);   // человек мог уже перейти в другое окно
        }

        void Listen()
        {
            PadState now = Pad.Read();
            foreach (PadMove m in pad.Feed(now, clock.ElapsedMilliseconds))
            {
                touched = DateTime.UtcNow;
                if (m == PadMove.Close) closing = true; else if (Visible && !closing) Steer(m);
            }
            if (closing && (now.Buttons & 0x2000) == 0) Hide();   // B отпустили: игра не примет её за своё нажатие
        }

        List<Control> Stops()
        {
            List<Control> l = new List<Control>();
            foreach (Control c in back.Controls) if (c.Visible && c.Enabled && c != title && c != keys) l.Add(c);
            return l;
        }

        internal void Steer(PadMove m)
        {
            List<Control> all = Stops();
            if (all.Count == 0) return;
            Slider s = Chosen as Slider;
            if (Chosen == null || !all.Contains(Chosen))
            {
                // Первое нажатие только показывает, где мы. Начинаем с включённого пресета.
                PresetTile on = tiles.Find(delegate(PresetTile t) { return t.Active && t.Visible; });
                Choose(on ?? all.Find(delegate(Control c) { return c != close && c != rate; }) ?? all[0]);
            }
            else if (m == PadMove.Press) ((Widget)Chosen).Press();
            else if (s != null && (m == PadMove.Left || m == PadMove.Right)) s.Value += m == PadMove.Left ? -5 : 5;
            else
            {
                int n = Pad.Go(all.ConvertAll<Rectangle>(delegate(Control c) { return c.Bounds; }), all.IndexOf(Chosen), m);
                if (n >= 0) Choose(all[n]);
            }
        }

        void Choose(Control c) { Chosen = c; back.Invalidate(); }

        void Ring(Graphics g)
        {
            if (Chosen == null || !Chosen.Visible) return;
            Rectangle r = Chosen.Bounds;
            r.Inflate(Ui.Px(Chosen is Switch || Chosen is Slider ? 10 : 4), Ui.Px(4));   // у этих строк нет своих полей
            using (GraphicsPath p = Ui.Round(r, Ui.Px(16))) using (Pen n = new Pen(Ui.Text, Ui.Px(2.4f))) g.DrawPath(n, p);
        }

        int Read(string what, Func<int> read)
        {
            try { return read(); }
            catch (Exception e) { host.Error(what + ": " + e.Message); return -1; }
        }

        void Values(int b, int l, int h, List<int> all)
        {
            filling = true;
            bright.Enabled = b >= 0; if (b >= 0) bright.Value = b;
            loud.Enabled = l >= 0; if (l >= 0) loud.Value = l;
            filling = false;
            rates = all; hz = h;
            rate.Text = h > 0 ? "Экран: " + h + " Гц" : "Экран";
            rate.Enabled = all.Count > 1;
        }

        void NextRate()
        {
            int next = rates[(rates.IndexOf(hz) + 1) % rates.Count];
            try { Hardware.SetRate(next); hz = next; rate.Text = "Экран: " + next + " Гц"; host.Log("Экран " + next + " Гц"); }
            catch (Exception e) { host.Error("Частота: " + e.Message); rate.Text = "Не вышло"; }
        }

        // Настройки поменяли, пока меню открыто: собираем его заново.
        public void Rebuild() { if (Visible) { Hide(); Toggle(); } }

        void Fill()
        {
            filling = true;
            show.Checked = host.Game.OverlayOn;
            if (pilot != null) { auto.Checked = pilot.On; target.Value = pilot.Target; }
            filling = false;
            IList<PowerPreset> list = power == null || !settings.Presets ? new List<PowerPreset>() : power.Presets;
            if (tiles.Count != list.Count)
            {
                foreach (PresetTile t in tiles) { back.Controls.Remove(t); t.Dispose(); }
                tiles.Clear();
                for (int i = 0; i < list.Count; i++)
                {
                    int n = i;
                    PresetTile t = new PresetTile();
                    t.Click += delegate { power.Choose(n); };
                    tiles.Add(t); back.Controls.Add(t);
                }
            }
            for (int i = 0; i < tiles.Count; i++) { tiles[i].Preset = list[i]; tiles[i].Active = i == power.Active; tiles[i].Invalidate(); }
            Extras();
            Arrange();
        }

        // Модули могли запуститься позже меню, поэтому список смотрим при каждом открытии.
        void Extras()
        {
            IList<QuickItem> all = settings.Extra ? host.Quick : new List<QuickItem>();
            for (int i = items.Count; i < all.Count; i++)
            {
                QuickItem q = all[i];
                Chip c = new Chip(q.Title, delegate { q.Toggle(); });
                q.Changed += Marks;
                items.Add(q); chips.Add(c); back.Controls.Add(c);
            }
            Marks();
        }

        void Marks()
        {
            if (IsDisposed) return;
            for (int i = 0; i < chips.Count; i++) { chips[i].Visible = settings.Extra; chips[i].Enabled = items[i].Can(); chips[i].On = items[i].On(); chips[i].Invalidate(); }
        }

        void Arrange()
        {
            int m = Ui.Px(22), gap = Ui.Px(10), w = Ui.Px(640), iw = w - 2 * m, y = Ui.Px(16), th = Ui.Px(96), b = Ui.Px(1);
            title.SetBounds(m, y, Ui.Px(220), Ui.Px(44));
            close.SetBounds(w - m - close.Wide, y, close.Wide, Ui.Px(44));
            rate.Visible = settings.Rate;
            rate.SetBounds(close.Left - gap - Ui.Px(170), y, Ui.Px(170), Ui.Px(44));
            y += Ui.Px(58);
            int cols = tiles.Count <= 4 ? Math.Max(3, tiles.Count) : 4;
            for (int i = 0; i < tiles.Count; i++) tiles[i].SetBounds(m + i % cols * (iw + gap) / cols, y + i / cols * (th + gap), (iw + gap) / cols - gap, th);
            y += (tiles.Count + cols - 1) / cols * (th + gap) + Ui.Px(4);
            foreach (Control c in new Control[] { auto, target, show, bright, loud })
            {
                bool on = c == show ? settings.Overlay : c == bright ? settings.Bright : c == loud ? settings.Loud : settings.Auto && pilot != null;
                c.Visible = on;
                if (!on) continue;
                int h = Ui.Px(58);
                c.SetBounds(m, y + Ui.Px(4), iw, h - Ui.Px(8));   // между рядами видна рамка выбора
                y += h;
            }
            if (settings.Extra && chips.Count > 0)
            {
                int per = Math.Min(Row, chips.Count), ch = Ui.Px(48);
                y += Ui.Px(8);
                for (int i = 0; i < chips.Count; i++) chips[i].SetBounds(m + i % per * (iw + gap) / per, y + i / per * (ch + gap), (iw + gap) / per - gap, ch);
                y += (chips.Count + per - 1) / per * (ch + gap) - gap;
            }
            keys.Visible = hasPad;
            if (hasPad) { keys.SetBounds(m, y + Ui.Px(10), iw, Ui.Px(24)); y += Ui.Px(30); }
            y += Ui.Px(14);
            Rectangle a = Screen.PrimaryScreen.Bounds;
            Size s = new Size(w + 2 * b, Math.Min(y + 2 * b, a.Height));
            back.SetBounds(b, b, w, s.Height - 2 * b);
            if (Size != s)
            {
                Size = s;
                Region old = Region;
                using (GraphicsPath p = Ui.Round(new RectangleF(0, 0, s.Width, s.Height), Ui.Px(18))) Region = new Region(p);
                if (old != null) old.Dispose();
            }
            Location = new Point(settings.Left ? a.Left + Ui.Px(16) : a.Right - Width - Ui.Px(16), a.Top + (a.Height - Height) / 2);
        }

        protected override void Dispose(bool disposing) { if (disposing) padTimer.Dispose(); base.Dispose(disposing); }

        public void Tick()
        {
            if (!Visible) return;
            if (Cursor.Position != cursor || MouseButtons != MouseButtons.None) { cursor = Cursor.Position; touched = DateTime.UtcNow; }
            if ((DateTime.UtcNow - touched).TotalSeconds > IdleSeconds) { Hide(); return; }
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
        }
    }
}
