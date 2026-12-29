// Окно, где кнопке назначают действие и записывают её сигнал. Открывает модуль кнопок.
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
        readonly ButtonSetup setup;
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

        public ActionForm(ButtonBinding binding, ButtonSetup how, List<ButtonBinding> buttons, InputHub input, Action<string, string> setAction, Action signal, Action<bool> debug)
        {
            b = binding; setup = how ?? new ButtonSetup(); setup.Note = setup.Note ?? ""; all = buttons; hub = input; set = setAction; signalChanged = signal; setDebug = debug;
            Head.Text = b.Name;
            record = new Btn("Записать сигнал", Look.Quiet, ToggleLearn);
            record.Visible = !setup.Fixed;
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
            else Tell("Сейчас: " + ActionBook.Name(b.Action.Type, b.Action.Value) + (setup.Note == "" ? "" : ". " + setup.Note), Ui.Dim);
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
                Tiles(ActionBook.Items(k));
                if (k.Create != null) Add(k.CreateTitle ?? "Создать…", "создать и сразу назначить", false, delegate { Close(); k.Create(b); });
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
                if (setup.Complete != null) t = setup.Complete(t);
                string taken = null;
                foreach (ButtonBinding x in all) if (x != b && x.Trigger != null && x.Trigger.Describe() == t.Describe()) taken = x.Name;
                if (taken != null) { StopLearn("Этот сигнал уже записан для «" + taken + "».", Ui.Warn); return; }
                b.Trigger = t;
                signalChanged();
                StopLearn("Записано: " + t.Describe(), Ui.Good);
            }
            else if (DateTime.UtcNow > learnEnd) StopLearn("Сигнал от кнопки не найден. Подробности в журнале.", Ui.Warn);
            else if (hub.LearnReady()) Tell("Теперь нажмите и отпустите кнопку «" + b.Name + "».", Ui.Accent);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Dispose();
            if (learning) hub.EndLearn();
            base.OnFormClosed(e);
        }
    }
}
