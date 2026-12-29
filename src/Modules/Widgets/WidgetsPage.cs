// Страница «Виджеты»: список, расстановка и окно настройки одного виджета.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BlazeButtons.Widgets
{
    class WidgetList : ScrollView
    {
        readonly WidgetsModule module;
        public WidgetList(WidgetsModule m) { module = m; }
        int Row { get { return Ui.Px(116); } }
        int Side { get { return Ui.Px(150); } }
        List<DeskWidget> All { get { return module.Settings.Widgets ?? new List<DeskWidget>(); } }
        bool Full { get { return All.Count >= WidgetsModule.Most; } }

        public override int Need(int width) { return All.Count * Row + (Full ? 0 : Ui.Px(64)); }

        // Новый виджет имеет номер Count.
        public int Part(Point p, out int n)
        {
            n = Math.Min(p.Y / Row, All.Count);
            return p.X >= Width - Side ? 2 : p.X >= Width - 2 * Side ? 1 : 0;
        }

        protected override void Draw(Graphics g)
        {
            int gap = Ui.Px(10), m = Ui.Px(16);
            for (int n = 0; n < All.Count; n++)
            {
                DeskWidget w = All[n];
                Rectangle r = new Rectangle(0, n * Row, Width, Row - gap);
                Ui.Fill(g, r, 14, Ui.Card, Color.Empty);
                Ui.Draw(g, w.Title, Ui.Font(17, true), new Rectangle(m, r.Y + Ui.Px(26), Ui.Px(220), Ui.Px(26)), w.Off ? Ui.Dim : Ui.Text, Ui.Left);
                Ui.Draw(g, w.Top ? "поверх окон" : "на рабочем столе", Ui.Font(14, false), new Rectangle(m, r.Y + Ui.Px(54), Ui.Px(220), Ui.Px(20)), Ui.Faint, Ui.Left);
                Sample(g, new Rectangle(Ui.Px(246), r.Y + Ui.Px(8), Width - 2 * Side - Ui.Px(258), r.Height - Ui.Px(16)), w, module.Feed.Rows(w));
                int h = Ui.Px(46), y = r.Y + (r.Height - h) / 2;
                Rectangle c = new Rectangle(Width - 2 * Side, y, Side - gap, h), e = new Rectangle(Width - Side, y, Side - m, h);
                Ui.Fill(g, c, 12, !w.Off ? Color.FromArgb(30, 62, 52) : Ui.Raised, Color.Empty);
                Ui.Draw(g, !w.Off ? "Включён" : "Выключен", Ui.Font(15, true), c, !w.Off ? Ui.Good : Ui.Dim, Ui.Center);
                Ui.Fill(g, e, 12, Ui.Accent, Color.Empty);
                Ui.Draw(g, "Изменить", Ui.Font(15, true), e, Color.White, Ui.Center);
            }
            if (Full) return;
            Rectangle a = new Rectangle(1, All.Count * Row, Width - 3, Ui.Px(52));
            using (GraphicsPath path = Ui.Round(a, Ui.Px(14))) using (Pen pen = new Pen(Ui.Line, Ui.Px(2))) { pen.DashStyle = DashStyle.Dash; g.DrawPath(pen, path); }
            Ui.Draw(g, "+  Новый виджет", Ui.Font(16, true), a, Ui.Dim, Ui.Center);
        }

        // Виджет на куске «обоев», уменьшенный, если не помещается.
        internal static void Sample(Graphics g, Rectangle r, DeskWidget w, List<Row> rows)
        {
            GraphicsState was = g.Save();
            using (GraphicsPath path = Ui.Round(r, Ui.Px(12)))
            using (LinearGradientBrush sky = new LinearGradientBrush(r, w.Color == 8 ? Color.FromArgb(214, 226, 240) : Color.FromArgb(70, 96, 134), w.Color == 8 ? Color.FromArgb(180, 200, 190) : Color.FromArgb(34, 40, 62), 25f)) g.FillPath(sky, path);
            Size s = Painter.Measure(w, rows);
            float m = Ui.Px(8), k = Math.Min(1, Math.Min((r.Width - 2 * m) / s.Width, (r.Height - 2 * m) / s.Height));
            g.TranslateTransform(r.X + (r.Width - s.Width * k) / 2, r.Y + (r.Height - s.Height * k) / 2); g.ScaleTransform(k, k);
            Painter.Paint(g, w, rows, s, false);
            g.Restore(was);
        }
    }

    class WidgetsPage : Page
    {
        readonly WidgetsModule module;
        readonly Card top = new Card();
        readonly Switch show = new Switch("Показывать виджеты", "они лежат на рабочем столе, под окнами");
        readonly Btn move;
        readonly WidgetList list;
        readonly ScrollBox box;
        readonly Timer timer = new Timer();
        bool filling;

        public WidgetsPage(WidgetsModule m) : base("Виджеты рабочего стола", "Виджеты")
        {
            module = m;
            show.Checked = !m.Settings.Hidden;
            show.Changed += delegate { if (!filling) m.Show(show.Checked); };
            m.Changed += delegate { filling = true; show.Checked = !m.Settings.Hidden; filling = false; };
            move = new Btn("Расставить", Look.Primary, delegate { if (m.Settings.Hidden) m.Show(true); m.Desk.Move(); });
            list = new WidgetList(m);
            box = new ScrollBox(list);
            box.Tapped += Tap;
            top.Controls.Add(show); top.Controls.Add(move);
            Controls.AddRange(new Control[] { top, box });
            Say("«Расставить» свернёт программу: перетащите виджеты и нажмите «Готово».");
            timer.Interval = 1000;
            timer.Tick += delegate { m.Desk.Looking = Open; if (Open) list.Invalidate(); };
            timer.Start();
        }

        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

        void Tap(Point p)
        {
            int n, part = list.Part(p, out n);
            List<DeskWidget> all = module.Settings.Widgets;
            if (n >= all.Count) { if (all.Count < WidgetsModule.Most) Create(); return; }
            if (part == 1) { all[n].Off = !all[n].Off; module.Save(); module.Desk.Fresh(); }
            else Edit(all[n]);
            box.Fit();
        }

        void Create()
        {
            int i = Sheet.Pick(FindForm(), "Новый виджет", DeskWidget.Titles, -1);
            if (i < 0) return;
            DeskWidget w = DeskWidget.New(DeskWidget.Kinds[i]);
            if (w.Kind == "data") { w.Items = new List<string> { "cpuload", "ram" }; w.Style = 1; }
            module.Add(w); module.Save(); box.Fit();
            Edit(w);
        }

        void Edit(DeskWidget w)
        {
            bool delete;
            using (WidgetEditor e = new WidgetEditor(module, w)) { e.ShowDialog(FindForm()); delete = e.Delete; }
            if (delete) module.Remove(w); else module.Save();
            box.Fit();
        }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), h = Ui.Px(74), m = Ui.Px(20);
            Put(top, 0, y, width, h);
            Put(move, width - m - move.Wide, Ui.Px(13), move.Wide, Ui.Px(48)); Put(show, m, Ui.Px(6), move.Left - 2 * m - m, h - Ui.Px(12));
            y += h + Ui.Px(Gap);
            Put(box, 0, y, width, height - y - Ui.Px(Foot));
        }
    }

    // Что показывать: касание добавляет в конец, повторное убирает.
    class PickList : ScrollView
    {
        public List<Row> Rows = new List<Row>();
        public List<string> On = new List<string>();
        int Row { get { return Ui.Px(48); } }
        public override int Need(int width) { return Rows.Count * Row; }
        public Row At(Point p) { int i = p.Y / Row; return i < Rows.Count ? Rows[i] : null; }

        protected override void Draw(Graphics g)
        {
            for (int i = 0; i < Rows.Count; i++)
            {
                int at = On.IndexOf(Rows[i].Id), d = Ui.Px(28), m = Ui.Px(14);
                Rectangle r = new Rectangle(0, i * Row, Width, Row - Ui.Px(4));
                Ui.Fill(g, r, 10, at >= 0 ? Ui.Raised : Ui.Card, Color.Empty);
                Rectangle n = new Rectangle(m, r.Y + (r.Height - d) / 2, d, d);
                Ui.Fill(g, n, 8, at >= 0 ? Ui.Accent : Ui.Back, at >= 0 ? Color.Empty : Ui.Line);
                if (at >= 0) Ui.Draw(g, (at + 1).ToString(), Ui.Font(14, true), n, Color.White, Ui.Center);
                string value = Rows[i].Lack ?? Rows[i].Value;
                int vw = Math.Min(Ui.Width(value, Ui.Font(14, false)), Width * 6 / 10), x = m + d + Ui.Px(12);
                Ui.Draw(g, Rows[i].Label, Ui.Font(15, at >= 0), new Rectangle(x, r.Y, Width - x - m - vw - Ui.Px(10), r.Height), at >= 0 ? Ui.Text : Ui.Dim, Ui.Left);
                Ui.Draw(g, value, Ui.Font(14, false), new Rectangle(Width - m - vw - 1, r.Y, vw + 1, r.Height), Rows[i].Lack != null ? Ui.Warn : Ui.Dim, Ui.Right);
            }
        }
    }

    class SampleView : Widget
    {
        readonly WidgetsModule module;
        readonly DeskWidget widget;
        public SampleView(WidgetsModule m, DeskWidget w) { module = m; widget = w; }
        protected override void Draw(Graphics g) { WidgetList.Sample(g, ClientRectangle, widget, module.Feed.Rows(widget)); }
    }

    class WidgetEditor : FullForm
    {
        public static readonly string[] Styles = { "Крупно, только числа", "С названиями", "С графиками" };
        readonly WidgetsModule module;
        readonly DeskWidget w;
        readonly Btn done, delete;
        readonly Choice name = new Choice(), color = new Choice(), style = new Choice();
        readonly Slider size, back;
        readonly Switch over = new Switch("Поверх окон", "кроме игр и видео на весь экран");
        readonly Caption what = new Caption("Что показывать, по порядку касаний", 17, true, Ui.Text, false);
        readonly PickList picks = new PickList();
        readonly ScrollBox box;
        readonly SampleView view;
        readonly Timer timer = new Timer();
        public bool Delete;

        public WidgetEditor(WidgetsModule m, DeskWidget widget)
        {
            module = m; w = widget;
            Head.Text = w.Title;
            done = new Btn("Готово", Look.Primary, Close);
            delete = new Btn("Удалить", Look.Quiet, delegate { if (Sheet.Pick(this, "Удалить виджет «" + w.Title + "»?", new string[] { "Удалить", "Оставить" }, 1) == 0) { Delete = true; Close(); } });
            size = new Slider("Размер", DeskWidget.MinSize, DeskWidget.MaxSize, w.Size, "%"); back = new Slider("Фон", 0, 100, w.Back, "%");
            size.Lead = back.Lead = 90; size.Color = Ui.Cool; back.Color = Ui.Cool;
            size.Changed += delegate { w.Size = size.Value; Changed(); };
            back.Changed += delegate { w.Back = back.Value; Changed(); };
            name.Click += delegate { string s = Sheet.Ask(this, "Заголовок, можно оставить пустым", w.Name, 40); if (s == null) return; w.Name = s; Changed(); };
            color.Click += delegate { int i = Sheet.Pick(this, "Цвет текста", Painter.ColorNames, w.Color); if (i < 0) return; w.Color = i; Changed(); };
            style.Click += delegate { int i = Sheet.Pick(this, "Вид показателей", Styles, w.Style); if (i < 0) return; w.Style = i; Changed(); };
            style.Visible = w.Kind == "data";
            over.Checked = w.Top; over.Changed += delegate { w.Top = over.Checked; Changed(); };
            view = new SampleView(m, w);
            box = new ScrollBox(picks);
            box.Tapped += Tap;
            Controls.AddRange(new Control[] { done, delete, name, color, style, size, back, over, view, what, box });
            timer.Interval = 1000; timer.Tick += delegate { Fill(); }; timer.Start();
            Names(); Fill();
            if (w.Kind == "actions") Tell("Нажатие на виджете выполняет действие, как кнопка консоли.", Ui.Dim);
            if (w.Kind == "modes") Tell("Windows применяет этот режим, только когда включён план «Сбалансированный».", Ui.Dim);
        }

        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

        void Names()
        {
            Head.Text = w.Title; Head.Invalidate();
            name.Text = string.IsNullOrEmpty(w.Name) ? "Без заголовка" : "Заголовок: " + w.Name;
            color.Text = "Цвет: " + Painter.ColorNames[w.Color]; style.Text = "Вид: " + Styles[w.Style];
            name.Invalidate(); color.Invalidate(); style.Invalidate();
        }

        void Changed() { Names(); view.Invalidate(); module.SaveSoon(); }

        void Fill()
        {
            int was = picks.Rows.Count;
            picks.Rows = module.Feed.Choices(w); picks.On = module.Feed.Shown(w);
            // Показатель выключенного модуля остаётся в списке, чтобы его можно было убрать.
            foreach (string id in picks.On)
                if (!picks.Rows.Exists(delegate(Row r) { return r.Id == id; })) { Row r = new Row(); r.Id = id; Metric m = w.Kind == "data" ? Metric.Find(id) : null; r.Label = m != null ? m.Title : "Сейчас недоступно"; r.Lack = w.Kind == "data" ? module.Feed.Lack(id) : null; picks.Rows.Add(r); }
            if (picks.Rows.Count != was) box.Fit(); else picks.Invalidate();
            view.Invalidate();
        }

        internal void Tap(Point p)
        {
            Row r = picks.At(p);
            if (r == null) return;
            List<string> now = new List<string>(module.Feed.Shown(w));
            if (!now.Remove(r.Id)) now.Add(r.Id);
            w.Items = now;
            Fill(); Changed();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (box == null || ClientSize.Width < 10) return;
            int m = Ui.Px(Side), y = Ui.Px(20), h = Ui.Px(52), gap = Ui.Px(12), left = (ClientSize.Width - 3 * m) * 48 / 100, x2 = 2 * m + left, right = ClientSize.Width - m - x2;
            Head.SetBounds(m, y, left, h);
            done.SetBounds(ClientSize.Width - m - done.Wide, y, done.Wide, h); delete.SetBounds(done.Left - gap - delete.Wide, y, delete.Wide, h);
            y += h + Ui.Px(16);
            int foot = ClientSize.Height - Ui.Px(52), top = y, half = (left - gap) / 2;
            name.SetBounds(m, y, half, h); color.SetBounds(m + half + gap, y, left - half - gap, h); y += h + gap;
            if (w.Kind == "data") { style.SetBounds(m, y, left, h); y += h + gap; }
            size.SetBounds(m, y, left, h); y += h + Ui.Px(4);
            back.SetBounds(m, y, left, h); y += h + Ui.Px(4);
            over.SetBounds(m, y, left, Ui.Px(58)); y += Ui.Px(58) + gap;
            view.SetBounds(m, y, left, Math.Max(10, foot - y));
            what.SetBounds(x2, top, right, Ui.Px(30));
            box.SetBounds(x2, top + Ui.Px(40), right, foot - top - Ui.Px(40));
            Status.SetBounds(m, foot + Ui.Px(12), ClientSize.Width - 2 * m, Ui.Px(28));
        }
    }
}
