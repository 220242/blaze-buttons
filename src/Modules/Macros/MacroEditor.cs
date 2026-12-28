// Редактор макроса из шагов.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BlazeButtons.Macros
{
    // Список шагов. За полоски слева шаг перетаскивают, остальное прокручивает список.
    class StepsView : ScrollView
    {
        public Macro Macro;
        public int Selected = -1;
        public event Action<int, int> Moved = delegate { };
        public Action<int> Nudge = delegate { };
        int grab = -1, over;
        int Row { get { return Ui.Px(58); } }
        int Grip { get { return Ui.Px(56); } }

        public override int Need(int width) { return Math.Max(1, Macro.Steps.Count) * Row; }
        public override bool Holds(Point p) { return p.X < Grip && p.Y / Row < Macro.Steps.Count; }
        public int RowTop(int n) { return n * Row; }
        public int At(Point p) { int n = p.Y / Row; return n < Macro.Steps.Count ? n : -1; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Holds(e.Location)) return;
            grab = over = At(e.Location);
            Selected = grab;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (grab < 0) return;
            int shown = e.Y + Top;   // место в видимой части
            if (shown < Row / 2) Nudge(-Ui.Px(12)); else if (shown > Parent.Height - Row / 2) Nudge(Ui.Px(12));
            over = Math.Max(0, Math.Min(Macro.Steps.Count - 1, e.Y / Row));
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (grab < 0) return;
            int from = grab;
            grab = -1;
            Invalidate();
            Moved(from, over);
        }

        public static Color Tint(string type)
        {
            return type == "wait" ? Ui.Dim : type == "mouse" ? Ui.Good : type == "text" ? Ui.Warn : type == "launch" || type == "do" ? Ui.Hot : Ui.Cool;
        }

        protected override void Draw(Graphics g)
        {
            if (Macro.Steps.Count == 0)
            {
                Ui.Draw(g, "Шагов пока нет. Добавьте их кнопками справа или запишите с подключённой клавиатуры.", Ui.Font(16, false), new Rectangle(Ui.Px(24), Ui.Px(24), Width - Ui.Px(48), Ui.Px(80)), Ui.Dim, Ui.Wrap);
                return;
            }
            for (int i = 0; i < Macro.Steps.Count; i++)
            {
                // Пока шаг тянут, список уже показан в новом порядке.
                int n = grab < 0 ? i : i == over ? grab : i < over ? (i < grab ? i : i + 1) : (i <= grab ? i - 1 : i);
                MacroStep s = Macro.Steps[n];
                RectangleF r = new RectangleF(0, i * Row, Width, Row - Ui.Px(6));
                bool on = n == Selected;
                Ui.Fill(g, r, 12, on ? Ui.Pressed : Ui.Card, on ? Ui.Accent : Color.Empty);
                float cy = r.Y + r.Height / 2;
                using (Pen p = new Pen(Ui.Faint, Ui.Px(2.4f))) for (int k = -1; k <= 1; k++) g.DrawLine(p, Ui.Px(18), cy + k * Ui.Px(6), Ui.Px(38), cy + k * Ui.Px(6));
                Rectangle t = Rectangle.Round(r);
                Ui.Draw(g, (i + 1).ToString(), Ui.Font(14, false), new Rectangle(Grip, t.Y, Ui.Px(30), t.Height), Ui.Faint, Ui.Left);
                Ui.Draw(g, s.Kind, Ui.Font(16, true), new Rectangle(Grip + Ui.Px(34), t.Y, Ui.Px(104), t.Height), Tint(s.Type), Ui.Left);
                Ui.Draw(g, s.Detail, Ui.Font(17, true), new Rectangle(Grip + Ui.Px(142), t.Y, Width - Grip - Ui.Px(156), t.Height), Ui.Text, Ui.Left);
            }
        }
    }

    sealed class MacroEditor : FullForm
    {
        static readonly int[] Pauses = { 20, 50, 100, 200, 300, 500, 1000, 2000, 5000 }, Counts = { 1, 2, 5, 10 };
        readonly Macro m;
        readonly MacrosModule host;
        readonly Action save;
        readonly Func<string> usedBy;
        readonly StepsView steps = new StepsView();
        readonly ScrollBox box;
        readonly Btn record, test, done;
        readonly Chip undo, rename, assign, remove, manual, loop;
        readonly Caption addTitle = Title("Добавить шаг"), stepTitle = Title("Выбранный шаг"), repeatTitle = Title("Сколько раз выполнить"), useTitle = Title("Кнопка консоли");
        readonly Caption use = new Caption("", 16, false, Ui.Text, false);
        readonly List<Chip> adds = new List<Chip>(), tools = new List<Chip>(), counts = new List<Chip>();
        readonly List<string> past = new List<string>();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        MacroRecorder rec;
        public Action Assign = delegate { };
        public bool Delete;   // закрыли кнопкой «Удалить макрос»

        static Caption Title(string s) { return new Caption(s, 15, true, Ui.Dim, false); }

        public MacroEditor(Macro macro, MacrosModule module, Action saveMacro, Func<string> used)
        {
            m = macro; host = module; save = saveMacro; usedBy = used;
            steps.Macro = m;
            box = new ScrollBox(steps);
            steps.Nudge = delegate(int by) { box.Nudge(by); };
            steps.Moved += delegate(int from, int to) { if (from != to) Do(delegate { Shift(from, to); }); else Fill(); };
            box.Tapped += delegate(Point p)
            {
                int n = steps.At(p);
                if (n >= 0 && n == steps.Selected) { Change(); return; }
                steps.Selected = n;
                Fill();
            };
            rename = new Chip("Название", delegate { string s = Sheet.Ask(this, "Название макроса", m.Name, 40); if (!string.IsNullOrEmpty(s)) Do(delegate { m.Name = s; }); });
            remove = new Chip("Удалить макрос", delegate { if (Sheet.Pick(this, "Удалить макрос «" + m.Name + "»?", new string[] { "Удалить", "Оставить" }, 1) == 0) { Delete = true; Close(); } });
            undo = new Chip("Отменить", Undo);
            test = new Btn("Проверить", Look.Normal, Test);
            done = new Btn("Готово", Look.Primary, Close);
            record = new Btn("Записать с клавиатуры", Look.Normal, ToggleRecord);
            foreach (string[] t in new string[][] { new string[] { "keys", "Нажать" }, new string[] { "down", "Зажать" }, new string[] { "up", "Отпустить" }, new string[] { "wait", "Пауза" },
                new string[] { "mouse", "Мышь" }, new string[] { "text", "Текст" }, new string[] { "launch", "Открыть" }, new string[] { "do", "Действие" } })
            {
                string type = t[0];
                adds.Add(new Chip(t[1], delegate { Insert(type); }));
            }
            Tool("Изменить", Change);
            Tool("Держать", Hold);
            Tool("Копия", delegate { MacroStep s = m.Steps[steps.Selected]; Do(delegate { m.Steps.Insert(++steps.Selected, new MacroStep(s.Type, s.Value, s.Ms)); }); });
            Tool("Удалить", delegate { Do(delegate { m.Steps.RemoveAt(steps.Selected); steps.Selected = Math.Min(steps.Selected, m.Steps.Count - 1); }); });
            Tool("Выше", delegate { Do(delegate { Shift(steps.Selected, steps.Selected - 1); }); });
            Tool("Ниже", delegate { Do(delegate { Shift(steps.Selected, steps.Selected + 1); }); });
            Tool("Все паузы…", AllPauses);
            foreach (int c in Counts) { int n = c; counts.Add(new Chip(c.ToString(), delegate { Do(delegate { m.Repeat = n; }); })); }
            manual = new Chip("Другое…", delegate
            {
                string s = Sheet.Ask(this, "Сколько раз, от 1 до " + Macro.MostRepeat, m.Repeat > 0 ? m.Repeat.ToString() : "", 3);
                int n;
                if (s == null) return;
                if (int.TryParse(s, out n) && n > 0) Do(delegate { m.Repeat = n; }); else Tell("Нужно число от 1 до " + Macro.MostRepeat + ".", Ui.Warn);
            });
            loop = new Chip("До второго нажатия", delegate { Do(delegate { m.Repeat = 0; }); });
            counts.Add(manual); counts.Add(loop);
            assign = new Chip("Назначить…", delegate { Assign(); Fill(); });
            Controls.AddRange(new Control[] { box, rename, remove, undo, test, done, record, addTitle, stepTitle, repeatTitle, useTitle, use, assign });
            Controls.AddRange(adds.ToArray()); Controls.AddRange(tools.ToArray()); Controls.AddRange(counts.ToArray());
            timer.Interval = 200;
            timer.Tick += delegate { if (rec != null) Tell("Запись: нажатий " + rec.Count + ". Печатайте на клавиатуре, затем коснитесь «Остановить запись».", Ui.Accent); };
            timer.Start();
            Fill();
            Hint();
        }

        void Tool(string text, Action a) { tools.Add(new Chip(text, a)); }

        void Hint() { Tell("За полоски слева шаги можно перетаскивать. Паузы и время нажатия записываются как были. В сетевых играх защита от читов может считать макросы нарушением.", Ui.Dim); }

        void Shift(int from, int to)
        {
            MacroStep s = m.Steps[from];
            m.Steps.RemoveAt(from); m.Steps.Insert(to, s);
            steps.Selected = to;
        }

        public void Do(Action change)
        {
            past.Add(m.Snapshot());
            if (past.Count > 50) past.RemoveAt(0);
            change();
            save();
            Fill();
        }

        void Undo()
        {
            if (past.Count == 0) return;
            m.Restore(past[past.Count - 1]);
            past.RemoveAt(past.Count - 1);
            steps.Selected = Math.Min(steps.Selected, m.Steps.Count - 1);
            save();
            Fill();
        }

        void Fill()
        {
            Head.Text = m.Name;
            int i = steps.Selected;
            bool any = i >= 0 && i < m.Steps.Count, idle = rec == null, room = m.Steps.Count < Macro.MostSteps;
            foreach (Chip c in adds) c.Enabled = idle && room;
            foreach (Chip c in tools) c.Enabled = idle && any;
            tools[1].Enabled = idle && any && m.Steps[i].Type == "keys";
            tools[2].Enabled = idle && any && room;
            tools[4].Enabled = idle && any && i > 0;
            tools[5].Enabled = idle && any && i < m.Steps.Count - 1;
            tools[6].Enabled = idle && m.Steps.Exists(delegate(MacroStep s) { return s.Type == "wait"; });
            for (int n = 0; n < Counts.Length; n++) counts[n].On = m.Repeat == Counts[n];
            manual.On = m.Repeat > 0 && Array.IndexOf(Counts, m.Repeat) < 0;
            manual.Text = manual.On ? m.Repeat + "…" : "Другое…";
            loop.On = m.Repeat == 0;
            undo.Enabled = idle && past.Count > 0;
            test.Enabled = done.Enabled = remove.Enabled = rename.Enabled = assign.Enabled = idle;
            if (idle) test.Enabled = m.Steps.Count > 0;
            record.Enabled = !idle || room;
            record.Text = idle ? "Записать с клавиатуры" : "Остановить запись";
            string used = usedBy();
            use.Text = used.Length == 0 ? "пока не назначен" : used;
            use.Color = used.Length == 0 ? Ui.Warn : Ui.Text;
            use.Invalidate();
            box.Fit();
        }

        int AskMs(string title, int now, int least)
        {
            List<string> names = new List<string>();
            List<int> values = new List<int>();
            foreach (int p in Pauses) if (p >= least) { values.Add(p); names.Add(MacroStep.Time(p)); }
            names.Add("Другое…");
            int i = Sheet.Pick(this, title, names, now > 0 && values.IndexOf(now) < 0 ? names.Count - 1 : values.IndexOf(now));
            if (i < 0) return 0;
            if (i < values.Count) return values[i];
            string s = Sheet.Ask(this, "Миллисекунды (1000 = 1 секунда)", now > 0 ? now.ToString() : "", 6);
            int ms;
            if (s == null) return 0;
            if (int.TryParse(s, out ms) && ms >= 1) return Math.Max(least, Math.Min(MacroStep.MostMs, ms));
            Tell("Нужно целое число миллисекунд.", Ui.Warn);
            return 0;
        }

        // Спрашивает содержимое шага. null, если передумали.
        MacroStep Ask(string type, MacroStep old)
        {
            string v = old == null ? "" : old.Value;
            if (type == "wait") { int ms = AskMs("Пауза", old == null ? 0 : old.Ms, 1); return ms == 0 ? null : new MacroStep(type, "", ms); }
            if (type == "mouse") { int n = Sheet.Pick(this, "Мышь, в том месте, где стоит указатель", MacroStep.MiceNames, Array.IndexOf(MacroStep.Mice, v)); return n < 0 ? null : new MacroStep(type, MacroStep.Mice[n], 0); }
            if (type == "do") { 
                List<string> names = new List<string>(), values = new List<string>();
                foreach (ActionItem a in host.Host.Actions()) { names.Add(a.Title); values.Add(a.Type); }
                int n = Sheet.Pick(this, "Действие программы", names, values.IndexOf(v));
                return n < 0 ? null : new MacroStep(type, values[n], 0);
            }
            if (type == "text") v = Sheet.Ask(this, "Текст (не пароль: он хранится открыто)", v, 300);
            else if (type == "launch") v = PickTarget("Что открыть", v);
            else v = KeyBoard.Ask(this, type == "down" ? "Какие клавиши зажать" : type == "up" ? "Какие клавиши отпустить" : "Какие клавиши нажать", v);
            return string.IsNullOrEmpty(v) ? null : new MacroStep(type, v, old == null ? 0 : old.Ms);
        }

        void Insert(string type)
        {
            MacroStep s = Ask(type, null);
            if (s == null) return;
            Do(delegate { Add(s); });
            if (type == "down") Tell("Клавиша останется зажатой до шага «Отпустить» или до конца макроса.", Ui.Dim);
        }

        void Add(MacroStep s)
        {
            int at = steps.Selected < 0 ? m.Steps.Count : steps.Selected + 1;
            m.Steps.Insert(at, s);
            steps.Selected = at;
            box.Fit();
            box.Reveal(steps.RowTop(at), steps.RowTop(at + 1));
        }

        void Change()
        {
            int i = steps.Selected;
            MacroStep s = Ask(m.Steps[i].Type, m.Steps[i]);
            if (s != null) Do(delegate { m.Steps[i] = s; });
        }

        void Hold()
        {
            int i = steps.Selected, ms = AskMs("Сколько держать", Math.Max(MacroStep.Tap, m.Steps[i].Ms), MacroStep.Tap);
            if (ms > 0) Do(delegate { m.Steps[i].Ms = ms; });
        }

        void AllPauses()
        {
            int ms = AskMs("Сделать все паузы одинаковыми", 0, 1);
            if (ms > 0) Do(delegate { foreach (MacroStep s in m.Steps) if (s.Type == "wait") s.Ms = ms; });
        }

        public void ToggleRecord()
        {
            if (rec == null)
            {
                rec = new MacroRecorder();
                host.Host.CaptureKeys(rec.OnKey);
                Fill();
                return;
            }
            List<MacroStep> got = rec.Steps();
            StopRecord();
            if (got.Count == 0) { Fill(); Tell("Нажатий не было. Для записи нужна клавиатура, подключённая по USB или Bluetooth.", Ui.Warn); return; }
            int room = Macro.MostSteps - m.Steps.Count;
            Do(delegate { foreach (MacroStep s in got) if (room-- > 0) Add(s); });
            Tell("Записано шагов: " + got.Count + (room < 0 ? ", лишние не поместились" : "") + ".", Ui.Good);
        }

        void StopRecord() { host.Host.CaptureKeys(null); rec = null; }

        // Для проверки хватает одного круга.
        public static Macro Once(Macro m)
        {
            Macro o = new Macro();
            o.Restore(m.Snapshot());
            o.Id = "test"; o.Repeat = 1;
            return o;
        }

        void Test()
        {
            Macro o = Once(m);
            TryOut(1500, delegate { host.Test(o); }, delegate { Tell(m.Repeat == 1 ? "Проверено." : "Проверен один круг.", Ui.Good); });
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Dispose();
            if (rec != null) StopRecord();
            base.OnFormClosed(e);
        }

        static int Flow(List<Chip> list, int from, int to, int x, int y, int w, int h, int per)
        {
            int gap = Ui.Px(8), one = (w - gap * (per - 1)) / per;
            for (int i = from; i < to; i++) list[i].SetBounds(x + (i - from) % per * (one + gap), y + (i - from) / per * (h + gap), one, h);
            return y + ((to - from + per - 1) / per) * (h + gap);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (assign == null) return;
            int side = Ui.Px(Side), y = Ui.Px(22), h = Ui.Px(48), x = ClientSize.Width - side, gap = Ui.Px(10);
            x -= done.Wide; done.SetBounds(x, y, done.Wide, h);
            x -= gap + test.Wide; test.SetBounds(x, y, test.Wide, h);
            foreach (Chip c in new Chip[] { undo, remove, rename }) { x -= gap + c.Wide; c.SetBounds(x, y, c.Wide, h); }
            Head.SetBounds(side, y, x - side - gap, h);
            y += h + Ui.Px(18);
            int foot = ClientSize.Height - Ui.Px(46), left = (ClientSize.Width - 2 * side) * 52 / 100;
            box.SetBounds(side, y, left, foot - y - Ui.Px(8));
            Status.SetBounds(side, foot, ClientSize.Width - 2 * side, Ui.Px(40));
            x = side + left + Ui.Px(28);
            int w = ClientSize.Width - side - x, t = Ui.Px(28), ch = Ui.Px(44), space = Ui.Px(14);
            addTitle.SetBounds(x, y, w, t); y += t;
            y = Flow(adds, 0, 8, x, y, w, ch, 4);
            record.SetBounds(x, y, w, ch); y += ch + space;
            stepTitle.SetBounds(x, y, w, t); y += t;
            y = Flow(tools, 0, 4, x, y, w, ch, 4);
            y = Flow(tools, 4, 7, x, y, w, ch, 3) + space;
            repeatTitle.SetBounds(x, y, w, t); y += t;
            y = Flow(counts, 0, 4, x, y, w, ch, 4);
            y = Flow(counts, 4, 6, x, y, w, ch, 2) + space;
            useTitle.SetBounds(x, y, w, t); y += t;
            assign.SetBounds(x + w - assign.Wide, y, assign.Wide, ch);
            use.SetBounds(x, y, w - assign.Wide - gap, ch);
        }
    }
}
