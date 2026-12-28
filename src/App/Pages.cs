using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BlazeButtons
{
    // Содержимое, которое можно листать: сообщает, какая высота ему нужна.
    public abstract class ScrollView : Widget
    {
        public abstract int Need(int width);
        public virtual bool Holds(Point p) { return false; }   // true: за это место тянут сам элемент, а не список
    }

    // Сведения карточками в две колонки.
    class InfoView : ScrollView
    {
        public List<InfoRow> Rows = new List<InfoRow>();
        class Block { public string Title; public List<InfoRow> Rows = new List<InfoRow>(); }

        public override int Need(int width) { return Lay(null, width); }
        protected override void Draw(Graphics g) { Lay(g, Width); }

        int Lay(Graphics g, int width)
        {
            List<Block> blocks = new List<Block>();
            foreach (InfoRow r in Rows)
            {
                if (blocks.Count == 0 || blocks[blocks.Count - 1].Title != r.Group) { Block b = new Block(); b.Title = r.Group; blocks.Add(b); }
                blocks[blocks.Count - 1].Rows.Add(r);
            }
            int gap = Ui.Px(14), w = (width - gap) / 2, m = Ui.Px(22), left = Ui.Px(150);
            int[] y = { 0, 0 };
            foreach (Block b in blocks)
            {
                int h = Ui.Px(56);
                foreach (InfoRow r in b.Rows) h += RowHeight(r, w - 2 * m - left);
                h += Ui.Px(12);
                int c = y[0] <= y[1] ? 0 : 1, x = c * (w + gap), at = y[c];
                y[c] += h + gap;
                if (g == null) continue;
                Ui.Fill(g, new RectangleF(x, at, w, h), 16, Ui.Card, Color.Empty);
                Ui.Draw(g, b.Title, Ui.Font(18, true), new Rectangle(x + m, at + Ui.Px(16), w - 2 * m, Ui.Px(28)), Ui.Text, Ui.Left);
                int ry = at + Ui.Px(56);
                foreach (InfoRow r in b.Rows)
                {
                    int rh = RowHeight(r, w - 2 * m - left);
                    Ui.Draw(g, r.Name.Trim(), Ui.Font(15, false), new Rectangle(x + m, ry, left - Ui.Px(10), rh), Ui.Dim, Ui.Wrap);
                    Ui.Draw(g, r.Value, Ui.Font(15, false), new Rectangle(x + m + left, ry, w - 2 * m - left, rh), r.Warn ? Ui.Warn : Ui.Text, Ui.Wrap);
                    ry += rh;
                }
            }
            return Math.Max(y[0], y[1]);
        }

        static int RowHeight(InfoRow r, int width)
        {
            return Math.Max(Ui.Height(r.Value, Ui.Font(15, false), width), Ui.Height(r.Name.Trim(), Ui.Font(15, false), Ui.Px(140))) + Ui.Px(9);
        }
    }

    // Прокрутка пальцем или колесом. Высоту содержимого сообщает сам список.
    public class ScrollBox : Panel
    {
        readonly ScrollView View;
        int offset, from, moved;
        bool drag;
        public event Action<Point> Tapped;   // касание без прокрутки, место внутри содержимого

        public ScrollBox(ScrollView view)
        {
            View = view;
            BackColor = Ui.Back;
            Controls.Add(View);
            View.MouseDown += delegate(object o, MouseEventArgs e) { if (View.Holds(e.Location)) return; drag = true; moved = offset; from = View.PointToScreen(e.Location).Y + offset; };
            View.MouseMove += delegate(object o, MouseEventArgs e) { if (drag) Move(from - View.PointToScreen(e.Location).Y); };
            View.MouseUp += delegate(object o, MouseEventArgs e)
            {
                bool tap = drag && Math.Abs(offset - moved) < Ui.Px(8);
                drag = false;
                if (tap && Tapped != null) BeginInvoke((MethodInvoker)delegate { Tapped(e.Location); });   // окно выбора откроется после отпускания
            };
            View.MouseWheel += delegate(object o, MouseEventArgs e) { Move(offset - e.Delta); };
            MouseWheel += delegate(object o, MouseEventArgs e) { Move(offset - e.Delta); };
        }

        public void Nudge(int by) { Move(offset + by); }
        public void Reveal(int top, int bottom) { if (top < offset) Move(top); else if (bottom > offset + Height) Move(bottom - Height); }

        new void Move(int to)
        {
            offset = Math.Max(0, Math.Min(to, View.Height - Height));
            View.Top = -offset;
        }

        public void Fit()
        {
            if (Width <= 0) return;
            View.SetBounds(0, -offset, Width, Math.Max(Height, View.Need(Width)));
            Move(offset);
            View.Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Fit(); }
    }

    class DevicePage : Page
    {
        readonly InfoView info = new InfoView();
        readonly ScrollBox box;
        readonly Btn refresh, file, ssd;

        public DevicePage(Action reload, Action open, Action admin) : base("Устройство")
        {
            box = new ScrollBox(info);
            refresh = new Btn("Прочитать заново", Look.Normal, reload);
            file = new Btn("Подробный файл", Look.Quiet, open);
            ssd = new Btn("Показать износ SSD", Look.Quiet, admin);
            ssd.Visible = admin != null;
            Controls.AddRange(new Control[] { box, refresh, file, ssd });
            Say("Собираю сведения…", Ui.Warn);
        }

        protected override void Arrange(int width, int height)
        {
            int x = width, y = Ui.Px(12), h = Ui.Px(46);
            foreach (Btn b in new Btn[] { refresh, file, ssd }) { x -= b.Wide; Put(b, x, y, b.Wide, h); x -= Ui.Px(10); }
            Put(box, 0, Ui.Px(Top0), width, height - Ui.Px(Top0) - Ui.Px(Foot));
        }

        public void ShowInfo(List<InfoRow> rows) { info.Rows = rows; box.Fit(); Say("Обновлено в " + DateTime.Now.ToString("HH:mm") + ". Список можно листать."); }

        // Меняем только значения, чтобы список не прыгал при прокрутке.
        public void UpdateInfo(List<InfoRow> rows)
        {
            bool changed = false;
            foreach (InfoRow r in rows)
                foreach (InfoRow i in info.Rows)
                    if (i.Group == r.Group && i.Name == r.Name && (i.Value != r.Value || i.Warn != r.Warn)) { i.Value = r.Value; i.Warn = r.Warn; changed = true; }
            if (changed) info.Invalidate();
        }
    }

    class SettingsPage : Page
    {
        readonly Card main = new Card(), logCard = new Card();
        readonly Caption logTitle = new Caption("Журнал", 18, true, Ui.Text, false);
        readonly TextBox log = new TextBox();
        readonly Btn folder, exit;
        public readonly Switch Auto = new Switch("Запускать вместе с Windows", "программа откроется в значке у часов"),
            Admin = new Switch("С правами администратора", "нужно, чтобы пресеты работали сразу после включения"),
            Debug = new Switch("Подробный журнал", "на 15 минут, если что-то не работает");
        readonly Caption outTitle = new Caption("Вывод оверлея данных", 17, true, Ui.Text, false), outHint = new Caption("если какая-то игра его закрывает", 14, false, Ui.Dim, false);
        readonly Caption lowTitle = new Caption("Предупреждать о низком заряде", 17, true, Ui.Text, false), lowHint = new Caption("поверх игры, затем ещё раз на 10% и 5%", 14, false, Ui.Dim, false);
        readonly Caption newTitle = new Caption("Обновления", 17, true, Ui.Text, false);
        public readonly Caption NewHint = new Caption("", 14, false, Ui.Dim, false);
        public readonly Choice Output = new Choice(), Low = new Choice(), News = new Choice();
        public readonly Btn Check, Language;

        public SettingsPage(Action openLogs, Action close, Action check) : base("Настройки")
        {
            folder = new Btn("Открыть папку", Look.Quiet, openLogs);
            exit = new Btn("Закрыть программу", Look.Quiet, close);
            Check = new Btn("Проверить обновления", Look.Normal, check);
            Language = new Btn("", Look.Normal, delegate { });
            log.Multiline = true; log.ReadOnly = true; log.WordWrap = false; log.ScrollBars = ScrollBars.Vertical; log.BorderStyle = BorderStyle.None;
            log.BackColor = Ui.Card; log.ForeColor = Ui.Dim; log.Font = new Font("Consolas", 13 * Ui.K, FontStyle.Regular, GraphicsUnit.Pixel);
            Ui.DarkScroll(log);
            main.Controls.AddRange(new Control[] { Auto, Admin, Debug, outTitle, outHint, Output, lowTitle, lowHint, Low, newTitle, NewHint, News });
            logCard.Controls.AddRange(new Control[] { logTitle, folder, log });
            Controls.AddRange(new Control[] { main, logCard, exit, Check, Language });
        }

        protected override void Arrange(int width, int height)
        {
            int m = Ui.Px(24), y = Ui.Px(Top0), h = Ui.Px(62);
            Put(Check, width - exit.Wide - Ui.Px(10) - Check.Wide, Ui.Px(12), Check.Wide, Ui.Px(46));
            Language.Text = Lang.Other;
            Put(Language, Check.Left - Ui.Px(10) - Language.Wide, Ui.Px(12), Language.Wide, Ui.Px(46));
            Put(exit, width - exit.Wide, Ui.Px(12), exit.Wide, Ui.Px(46));
            int w = Ui.Px(260), oy = Ui.Px(10) + 3 * h;
            Row(outTitle, outHint, Output, oy, width, m, w); Row(lowTitle, lowHint, Low, oy + h, width, m, w); Row(newTitle, NewHint, News, oy + 2 * h, width, m, w);
            Put(main, 0, y, width, 6 * h + Ui.Px(20));
            Put(Auto, m, Ui.Px(10), width - 2 * m, h); Put(Admin, m, Ui.Px(10) + h, width - 2 * m, h); Put(Debug, m, Ui.Px(10) + 2 * h, width - 2 * m, h);
            y += main.Height + Ui.Px(Gap);
            Put(logCard, 0, y, width, height - y - Ui.Px(Foot));
            Put(logTitle, m, Ui.Px(16), Ui.Px(300), Ui.Px(40));
            Put(folder, width - m - folder.Wide, Ui.Px(14), folder.Wide, Ui.Px(44));
            Put(log, m, Ui.Px(70), width - 2 * m, logCard.Height - Ui.Px(86));
        }

        static void Row(Control title, Control hint, Control choice, int y, int width, int m, int w)
        {
            Put(title, m, y + Ui.Px(5), width - 3 * m - w, Ui.Px(28)); Put(hint, m, y + Ui.Px(33), width - 3 * m - w, Ui.Px(22)); Put(choice, width - m - w, y + Ui.Px(6), w, Ui.Px(48));
        }

        public void AddLine(string s)
        {
            if (log.TextLength > 60000) log.Text = log.Text.Substring(30000);
            log.AppendText(s + Environment.NewLine);
        }
    }
}
