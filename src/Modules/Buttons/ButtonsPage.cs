// Модуль «Кнопки» для Acer Nitro Blaze 7: что делает каждая кнопка консоли, удержания, сочетание, смена режима.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Кнопки")]
[assembly: AssemblyDescription("Свои действия на дополнительных кнопках: нажатия, удержания, сочетание")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyTrademark("Acer Nitro Blaze 7")]
[assembly: AssemblyVersion("5.1.0.0")]
[assembly: AssemblyFileVersion("5.1.0.0")]

namespace BlazeButtons.Blaze7
{
    public class ButtonsModule : Module
    {
        readonly object gate = new object();
        readonly ComboEngine combo = new ComboEngine();
        readonly PadMode pad = new PadMode();
        readonly Stopwatch clock = Stopwatch.StartNew();
        IHost host;
        IInput input;
        ButtonsPage page;
        public override string Id { get { return "buttons"; } }

        public override void Start(IHost h)
        {
            host = h; input = h.Find<IInput>();
            Blaze.Repair(input.List);
            page = new ButtonsPage(host, input);
            host.AddPage(Glyph.Buttons, page);
            IConsole console = host.Find<IConsole>();
            input.Wmi += delegate(string cls, IDictionary<string, string> props)
            {
                int mode = Blaze.Mode(cls, props);
                if (mode != 0) host.Ui(delegate { console.SetMode(mode); });
            };
            input.Report += delegate(string device, byte[] report) { if (pad.OnReport(device, report, clock.ElapsedMilliseconds)) PadLater(console); };
            input.Start(Blaze.Wmi, OnButton);
        }

        public override void Tick() { page.Tick(); }

        // Бит режима меняется чуть позже нажатия.
        void PadLater(IConsole console)
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 300;
            t.Tick += delegate
            {
                t.Dispose();
                host.Log("Стики: " + (pad.Mouse ? "мышь" : "геймпад") + ", байты режима:" + pad.TakeTrace());
                console.SetPad(pad.Mouse);
            };
            t.Start();
        }

        void Fire(ButtonBinding b) { page.Flash(b); input.Run(b); }

        ButtonBinding Find(string id) { return Blaze.Find(input.List, id); }

        bool ComboOn()
        {
            ButtonBinding c = Find("combo"), m = Find("more"), k = Find("keyboard");
            return c != null && c.Action.Type != "none" && m != null && m.Trigger != null && k != null && k.Trigger != null;
        }

        // Без отпускания удержание не отличить, а его видно только у кнопок контроллера.
        bool HoldOn()
        {
            ButtonBinding h = Find("morehold"), m = Find("more");
            return h != null && h.Action.Type != "none" && m != null && m.Trigger != null && m.Trigger.Type == "hid";
        }

        // «Три точки» и «Клавиатура» проходят через ComboEngine, если назначено сочетание или удержание. Остальные срабатывают сразу.
        void OnButton(ButtonBinding b, bool down)
        {
            bool dots = b.Id == "more", both = ComboOn(), hold = HoldOn();
            string id;
            if (!down)
            {
                if (!dots) return;
                lock (gate) id = combo.Dots(false, clock.ElapsedMilliseconds);
                if (!both && !hold) return;
                FireId(id);
                Later(ComboEngine.WaitMs + 20);
                return;
            }
            bool slow = b.Trigger.Type == "hid" || b.Trigger.Type == "wmi";
            if (!slow || (!(dots && (both || hold)) && !(b.Id == "keyboard" && both))) { Fire(b); return; }
            lock (gate)
            {
                long now = clock.ElapsedMilliseconds;
                combo.Combo = both; combo.Hold = hold;
                id = dots ? combo.Dots(true, now) : combo.Keyboard(now);
                // Отпускание видно только у кнопок контроллера.
                if (dots && b.Trigger.Type != "hid") combo.Dots(false, now);
            }
            host.Log(b.Name + (id == null ? ": жду продолжения" : id == "combo" ? ": вместе" : ""));
            FireId(id);
            Later(ComboEngine.WaitMs + 20);
            if (dots && hold) Later(ComboEngine.HoldMs + 20);
        }

        void FireId(string id)
        {
            ButtonBinding b = id == null ? null : Find(id);
            if (b != null) Fire(b);
        }

        void Later(int ms)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(ms);
                string id;
                lock (gate) id = combo.Tick(clock.ElapsedMilliseconds);
                if (id == "morehold") host.Log("Три точки: удержание");
                FireId(id);
            });
        }
    }

    // Одна кнопка: название и все её нажатия. Строка нажимается целиком.
    class ButtonCard : Widget
    {
        public readonly List<ButtonBinding> Presses = new List<ButtonBinding>();
        readonly string[] ways;
        public Func<ButtonBinding, string> ActionName;
        public Func<ButtonBinding, bool> Lit;
        public event Action<ButtonBinding> Picked = delegate { };
        int down = -1;

        public ButtonCard(string title, params string[] w) { Text = title; ways = w; }

        Rectangle Row(int i)
        {
            int top = Ui.Px(50), gap = Ui.Px(8), m = Ui.Px(12), h = (Height - top - m - gap * (Presses.Count - 1)) / Presses.Count;
            return new Rectangle(m, top + i * (h + gap), Width - 2 * m, h);
        }

        int At(Point p) { for (int i = 0; i < Presses.Count; i++) if (Row(i).Contains(p)) return i; return -1; }

        protected override void OnMouseDown(MouseEventArgs e) { down = At(e.Location); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = At(e.Location);
            if (i >= 0 && i == down) BeginInvoke((MethodInvoker)delegate { Picked(Presses[i]); });
            down = -1;
        }

        protected override void Draw(Graphics g)
        {
            Ui.Fill(g, ClientRectangle, 16, Ui.Card, Color.Empty);
            Ui.Draw(g, Text, Ui.Font(19, true), new Rectangle(Ui.Px(24), Ui.Px(10), Width - Ui.Px(48), Ui.Px(34)), Ui.Text, Ui.Left);
            for (int i = 0; i < Presses.Count; i++)
            {
                ButtonBinding b = Presses[i];
                Rectangle r = Row(i);
                bool lit = Lit(b), none = b.Action.Type == "none";
                Ui.Fill(g, r, 12, lit ? Ui.Accent : Down && down == i ? Ui.Pressed : Ui.Raised, Color.Empty);
                int m = Ui.Px(14), mid = r.Y + r.Height / 2, w = r.Width - 2 * m - Ui.Px(20);
                Ui.Draw(g, ways[i] + (b.Trigger == null ? ": сигнал не записан" : ""), Ui.Font(13, false), new Rectangle(r.X + m, mid - Ui.Px(23), w, Ui.Px(19)), lit ? Color.White : b.Trigger == null ? Ui.Warn : Ui.Dim, Ui.Left);
                Ui.Draw(g, ActionName(b), Ui.Font(16, true), new Rectangle(r.X + m, mid - Ui.Px(4), w, Ui.Px(26)), lit ? Color.White : none ? Ui.Faint : Ui.Text, Ui.Left);
                float x = r.Right - Ui.Px(18), a = Ui.Px(5);
                using (Pen p = new Pen(lit ? Color.White : Ui.Dim, Ui.Px(2.2f))) { p.StartCap = p.EndCap = LineCap.Round; g.DrawLines(p, new PointF[] { new PointF(x - a, mid - a), new PointF(x, mid), new PointF(x - a, mid + a) }); }
            }
        }
    }

    class ButtonsPage : Page
    {
        const string Tip = "Нажмите кнопку на консоли, и её строка подсветится. Коснитесь строки, чтобы сменить действие.";
        readonly IHost host;
        readonly IInput input;
        readonly ButtonCard[] cards;
        volatile ButtonBinding pressed;
        DateTime litUntil;
        ButtonBinding lit;

        public ButtonsPage(IHost h, IInput i) : base("Кнопки")
        {
            host = h; input = i;
            cards = new ButtonCard[] { Card("Game Space", "game", "Нажатие", "gamehold", "Удержание"), Card("Три точки", "more", "Нажатие", "morehold", "Удержание", "combo", "Вместе с «Клавиатурой»"),
                Card("Клавиатура", "keyboard", "Нажатие"), Card("Режим", "mode", "Нажатие, вместе со сменой режима") };
            host.ButtonsChanged += Redraw;
            Say(Tip);
        }

        ButtonCard Card(string title, params string[] presses)
        {
            List<ButtonBinding> found = new List<ButtonBinding>();
            List<string> ways = new List<string>();
            for (int i = 0; i < presses.Length; i += 2)
            {
                ButtonBinding b = Blaze.Find(input.List, presses[i]);
                if (b != null) { found.Add(b); ways.Add(presses[i + 1]); }
            }
            ButtonCard c = new ButtonCard(title, ways.ToArray());
            c.Presses.AddRange(found);
            c.ActionName = delegate(ButtonBinding b) { return host.ActionName(b.Action.Type, b.Action.Value); };
            c.Lit = delegate(ButtonBinding b) { return b == lit; };
            c.Picked += Choose;
            Controls.Add(c);
            return c;
        }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), gap = Ui.Px(Gap), w = (width - gap) / 2;
            int area = height - y - Ui.Px(Foot), low = Math.Min(Ui.Px(150), area * 3 / 10), high = Math.Min(Ui.Px(370), area - low - gap);
            Put(cards[0], 0, y, w, high); Put(cards[1], w + gap, y, width - w - gap, high);
            Put(cards[2], 0, y + high + gap, w, low); Put(cards[3], w + gap, y + high + gap, width - w - gap, low);
        }

        public void Redraw() { foreach (ButtonCard c in cards) c.Invalidate(); }

        void Choose(ButtonBinding b)
        {
            ButtonSetup s = new ButtonSetup();
            s.Fixed = b.Id == "combo" || b.Id == "morehold";   // они складываются из уже записанных кнопок
            s.Complete = Blaze.Complete;
            if (b.Id == "mode") s.Note = "Режим консоли кнопка переключит в любом случае.";
            if (b.Trigger != null && b.Trigger.Type == "guide") s.Note = "Windows тоже откроет Game Bar, это отключается в Параметры → Игры.";
            input.Choose(b, s);
        }

        // Вызывается из потоков, где поймали нажатие.
        public void Flash(ButtonBinding b) { pressed = b; }

        public void Tick()
        {
            ButtonBinding b = pressed;
            if (b != null) { pressed = null; lit = b; litUntil = DateTime.UtcNow.AddSeconds(1); Redraw(); }
            else if (lit != null && DateTime.UtcNow > litUntil) { lit = null; Redraw(); }
        }
    }
}
