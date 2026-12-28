// «Кнопки»: что делает каждая кнопка консоли.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace BlazeButtons
{
    // Что делает одна кнопка.
    sealed class ActionForm : FullForm
    {
        readonly ButtonBinding b;
        readonly List<ButtonBinding> all;
        readonly InputHub hub;
        readonly Action<string, string> set;
        readonly Action signalChanged;
        readonly Action<bool> setDebug;
        readonly TabStrip tabs;
        readonly List<string> names = new List<string> { "Эта программа", "Открыть", "Клавиши" };   // затем вкладки модулей
        readonly List<Tile> tiles = new List<Tile>();
        readonly Btn record, test, done;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        bool learning;
        DateTime learnEnd;

        public ActionForm(ButtonBinding binding, List<ButtonBinding> buttons, InputHub input, Action<string, string> setAction, Action signal, Action<bool> debug)
        {
            b = binding; all = buttons; hub = input; set = setAction; signalChanged = signal; setDebug = debug;
            Head.Text = b.Name;
            record = new Btn("Записать сигнал", Look.Quiet, ToggleLearn);
            record.Visible = b.Id != "combo" && b.Id != "morehold";   // они складываются из уже записанных кнопок
            test = new Btn("Проверить", Look.Normal, Test);
            done = new Btn("Назад", Look.Normal, Close);
            foreach (ActionKind k in ActionBook.Kinds) if (k.Tab != null && !names.Contains(k.Tab)) names.Add(k.Tab);
            tabs = new TabStrip(names.ToArray());
            Controls.AddRange(new Control[] { tabs, record, test, done });
            ActionKind now = ActionBook.Find(b.Action.Type);
            tabs.Current = b.Action.Type == "launch" ? 1 : b.Action.Type == "keys" ? 2 : now != null && now.Tab != null ? names.IndexOf(now.Tab) : 0;
            tabs.Changed += Fill;
            Signal();
            Fill();
            timer.Interval = 200;
            timer.Tick += delegate { Learn(); };
            timer.Start();
        }

        void Signal()
        {
            Trigger t = b.Trigger;
            if (t == null) Tell("Сигнал этой кнопки не записан. Нажмите «Записать сигнал».", Ui.Warn);
            else Tell("Сейчас: " + ActionBook.Name(b.Action.Type, b.Action.Value) + (b.Id == "mode" ? ". Режим консоли кнопка переключит в любом случае." : ""), Ui.Dim);
        }

        void Add(string title, string sub, bool on, Action click) { Tile t = new Tile(title, sub, on, click); tiles.Add(t); Controls.Add(t); }

        void Tiles(IList<ActionItem> list) { foreach (ActionItem i in list) { ActionItem q = i; Add(i.Title, i.Sub, i.Is(b.Action), delegate { Choose(q.Type, q.Value); }); } }

        void Choose(string type, string value) { set(type, value); Close(); }

        void Fill()
        {
            foreach (Tile t in tiles) { Controls.Remove(t); t.Dispose(); }
            tiles.Clear();
            bool known = false;
            foreach (ActionItem p in ActionBook.Open) if (p.Is(b.Action)) known = true;
            foreach (ActionItem p in ActionBook.Keys) if (p.Is(b.Action)) known = true;
            if (tabs.Current == 0) Tiles(ActionBook.Program());
            else if (tabs.Current == 1) Tiles(ActionBook.Open);
            else if (tabs.Current == 2) Tiles(ActionBook.Keys);
            ButtonAction a = b.Action;
            if (tabs.Current == 1)
            {
                bool own = a.Type == "launch" && !known;
                Add("Своя программа…", own ? a.Value : "выбрать файл или ярлык", own && !a.Value.Contains("://"), delegate { string s = AskFile(); if (s != null) Choose("launch", s); });
                Add("Ссылка…", own && a.Value.Contains("://") ? a.Value : "сайт или steam://", own && a.Value.Contains("://"), delegate { string s = AskLink(a.Value); if (s != null) Choose("launch", s); });
            }
            if (tabs.Current == 2)
                Add("Своё сочетание…", a.Type == "keys" && !known ? a.Value : "собрать на экранной клавиатуре", a.Type == "keys" && !known, delegate
                {
                    string s = KeyBoard.Ask(this, "Сочетание клавиш", a.Type == "keys" ? a.Value : "");
                    if (s != null) Choose("keys", s);
                });
            foreach (ActionKind kind in ActionBook.Kinds)
            {
                ActionKind k = kind;
                if (k.Tab == null || k.Tab != names[tabs.Current]) continue;
                Tiles(k.Items());
                if (k.Create != null) Add(k.CreateTitle, "создать и сразу назначить", false, delegate { Close(); k.Create(b); });
            }
            PerformLayout();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (done == null) return;
            int m = Ui.Px(Side), y = Ui.Px(24), h = Ui.Px(50), x = ClientSize.Width - m, w = ClientSize.Width - 2 * m;
            foreach (Btn c in new Btn[] { done, test, record }) { x -= c.Wide; c.SetBounds(x, y, c.Wide, h); x -= Ui.Px(10); }
            Head.SetBounds(m, y, x - m, h);
            Status.SetBounds(m, y + h + Ui.Px(8), w, Ui.Px(24));
            tabs.SetBounds(m, y + h + Ui.Px(44), w, h);
            y += 2 * h + Ui.Px(64);
            int gap = Ui.Px(12), tw = (w - 2 * gap) / 3, rows = Math.Max(1, (tiles.Count + 2) / 3), th = Math.Min(Ui.Px(76), (ClientSize.Height - y - m) / rows - gap);
            for (int i = 0; i < tiles.Count; i++) tiles[i].SetBounds(m + i % 3 * (tw + gap), y + i / 3 * (th + gap), tw, th);
        }

        void Test()
        {
            string t = b.Action.Type;
            ActionKind kind = ActionBook.Find(t);
            if (t == "none") Tell("Этой кнопке пока ничего не назначено.", Ui.Warn);
            else if (t == "keys" || (kind != null && kind.Try != null)) TryOut(1500, delegate
            {
                if (kind != null) kind.Try(b.Action.Value); else Actions.Do(t, b.Action.Value, hub);
                Thread.Sleep(1000);
            }, delegate { Tell("Проверено.", Ui.Good); });
            else Actions.Run(b, hub);
        }

        void ToggleLearn()
        {
            if (learning) { StopLearn("Запись отменена.", Ui.Warn); return; }
            setDebug(true);
            learning = true;
            learnEnd = DateTime.UtcNow.AddSeconds(12);
            record.Text = "Отмена"; PerformLayout();
            Log.Write("ЗАПИСЬ", "===== " + b.Name + ": начало =====");
            hub.BeginLearn();
            Tell("Подождите секунду, ничего не трогайте…", Ui.Warn);
        }

        void StopLearn(string message, Color c)
        {
            Log.Write("ЗАПИСЬ", "===== " + b.Name + ": " + message + " =====");
            hub.EndLearn();
            learning = false;
            record.Text = "Записать сигнал"; PerformLayout();
            Tell(message, c);
        }

        void Learn()
        {
            if (!learning) return;
            Trigger t = hub.LearnResult();
            if (t != null)
            {
                t = Config.Complete(t);
                string taken = null;
                foreach (ButtonBinding x in all) if (x != b && x.Trigger != null && x.Trigger.Describe() == t.Describe()) taken = x.Name;
                if (taken != null) { StopLearn("Этот сигнал уже записан для «" + taken + "».", Ui.Warn); return; }
                b.Trigger = t;
                signalChanged();
                StopLearn("Записано: " + t.Describe(), Ui.Good);
            }
            else if (DateTime.UtcNow > learnEnd) StopLearn("Сигнал от кнопки не найден. Подробности в журнале.", Ui.Warn);
            else if (hub.LearnReady()) Tell("Теперь нажмите и отпустите кнопку «" + b.Name + "» на консоли.", Ui.Accent);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Dispose();
            if (learning) hub.EndLearn();
            base.OnFormClosed(e);
        }
    }

    // Одна кнопка консоли: название и все её нажатия. Строка нажимается целиком.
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
        readonly List<ButtonBinding> buttons;
        readonly InputHub hub;
        readonly Action save;
        readonly Action<bool> setDebug;
        readonly ButtonCard[] cards;
        volatile ButtonBinding pressed;
        DateTime litUntil;
        ButtonBinding lit;
        public event Action Changed = delegate { };

        public ButtonsPage(List<ButtonBinding> list, InputHub h, Action saveConfig, Action<bool> debug) : base("Кнопки")
        {
            buttons = list; hub = h; save = saveConfig; setDebug = debug;
            cards = new ButtonCard[] { Card("Game Space", "game", "Нажатие", "gamehold", "Удержание"), Card("Три точки", "more", "Нажатие", "morehold", "Удержание", "combo", "Вместе с «Клавиатурой»"),
                Card("Клавиатура", "keyboard", "Нажатие"), Card("Режим", "mode", "Нажатие, вместе со сменой режима") };
        }

        ButtonCard Card(string title, params string[] presses)
        {
            List<ButtonBinding> found = new List<ButtonBinding>();
            List<string> ways = new List<string>();
            for (int i = 0; i < presses.Length; i += 2)
            {
                ButtonBinding b = buttons.Find(delegate(ButtonBinding x) { return x.Id == presses[i]; });
                if (b != null) { found.Add(b); ways.Add(presses[i + 1]); }
            }
            ButtonCard c = new ButtonCard(title, ways.ToArray());
            c.Presses.AddRange(found);
            c.ActionName = delegate(ButtonBinding b) { return ActionBook.Name(b.Action.Type, b.Action.Value); };
            c.Lit = delegate(ButtonBinding b) { return b == lit; };
            c.Picked += Choose;
            Controls.Add(c);
            return c;
        }

        public void Greet() { Say(Tip); }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), gap = Ui.Px(Gap), w = (width - gap) / 2;
            int area = height - y - Ui.Px(Foot), low = Math.Min(Ui.Px(150), area * 3 / 10), high = Math.Min(Ui.Px(370), area - low - gap);
            Put(cards[0], 0, y, w, high); Put(cards[1], w + gap, y, width - w - gap, high);
            Put(cards[2], 0, y + high + gap, w, low); Put(cards[3], w + gap, y + high + gap, width - w - gap, low);
        }

        public void Redraw() { foreach (ButtonCard c in cards) c.Invalidate(); }

        public void SetAction(ButtonBinding b, string type, string value)
        {
            b.Action.Type = type; b.Action.Value = value;
            Say(b.Name + ": сохранено."
                + (type != "none" && b.Trigger != null && b.Trigger.Type == "guide" ? " Windows тоже откроет Game Bar, это отключается в Параметры → Игры." : ""));
            save();
            Redraw();
            Changed();
        }

        public ActionForm Chooser(ButtonBinding b)
        {
            return new ActionForm(b, buttons, hub, delegate(string type, string value) { SetAction(b, type, value); }, delegate { save(); Redraw(); }, setDebug);
        }

        void Choose(ButtonBinding b) { Chooser(b).Show(FindForm()); }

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
