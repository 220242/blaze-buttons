// Редактор скрипта. Язык описан в docs/scripts.md.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace BlazeButtons.Macros
{
    sealed class ScriptEditor : FullForm
    {
        // Первый скрипт ничего не нажимает: его можно спокойно проверить.
        public const string Example = "// Строки с // программа пропускает.\r\nset #n 3\r\nwhile #n > 0\r\n    msg Осталось #n\r\n    wait 1s\r\n    set #n #n - 1\r\nend_while\r\nmsg Готово\r\nwait 1s\r\n";
        static readonly string[,] Parts = {
            { "Нажать", "send {F1}" }, { "Сочетание", "send Ctrl+S" }, { "Зажать", "send_down {W}\nwait 1000\nsend_up {W}" }, { "Пауза", "wait 500" },
            { "Клик", "left" }, { "Текст", "text Привет" }, { "Сообщение", "msg Текст на экране" }, { "Открыть", "exec notepad.exe" },
            { "Повторить", "repeat 10\n    \nend_repeat" }, { "Пока", "while 1 = 1\n    wait 100\nend_while" }, { "Если", "if #a > 5\n    \nelse\n    \nend_if" }, { "Число", "set #a 1" } };
        readonly Macro m;
        readonly MacrosModule host;
        readonly Action save;
        readonly Func<string> usedBy;
        readonly TextBox text = new TextBox();
        readonly Panel frame = new Panel();
        readonly Btn test, done, pick;
        readonly Chip rename, remove, open, keys, help, once, loop, assign;
        readonly List<Chip> parts = new List<Chip>();
        readonly Caption addTitle = Title("Вставить"), screenTitle = Title("Точка и цвет"), repeatTitle = Title("Сколько раз выполнить"), useTitle = Title("Кнопка консоли"), use = new Caption("", 16, false, Ui.Text, false);
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        DateTime check = DateTime.MinValue;
        int wrong;   // строка с ошибкой
        public Action Assign = delegate { };
        public bool Delete;

        static Caption Title(string s) { return new Caption(s, 15, true, Ui.Dim, false); }

        public ScriptEditor(Macro macro, MacrosModule module, Action saveMacro, Func<string> used)
        {
            m = macro; host = module; save = saveMacro; usedBy = used;
            text.Multiline = true; text.AcceptsReturn = text.AcceptsTab = true; text.WordWrap = false; text.ScrollBars = ScrollBars.Both; text.BorderStyle = BorderStyle.None; text.MaxLength = 200000;
            text.BackColor = Ui.Card; text.ForeColor = Ui.Text; text.Font = new Font("Consolas", 19 * Ui.K, FontStyle.Regular, GraphicsUnit.Pixel);
            Ui.DarkScroll(text);
            text.Text = Lines(m.Script);
            text.Select(0, 0);
            text.TextChanged += delegate { check = DateTime.UtcNow.AddMilliseconds(600); };
            frame.BackColor = Ui.Card; frame.Controls.Add(text);
            rename = new Chip("Название", delegate { string s = Sheet.Ask(this, "Название скрипта", m.Name, 40); if (!string.IsNullOrEmpty(s)) { m.Name = s; save(); Fill(); } });
            remove = new Chip("Удалить", delegate { if (Sheet.Pick(this, "Удалить скрипт «" + m.Name + "»?", new string[] { "Удалить", "Оставить" }, 1) == 0) { Delete = true; Close(); } });
            open = new Chip("Из файла…", FromFile);
            keys = new Chip("Клавиатура", delegate { text.Focus(); host.Host.Do("osk", ""); });
            help = new Chip("Справка", Help);
            test = new Btn("Проверить", Look.Normal, Test);
            done = new Btn("Готово", Look.Primary, Close);
            pick = new Btn("Взять с экрана", Look.Normal, FromScreen);
            for (int i = 0; i < Parts.GetLength(0); i++) { string s = Parts[i, 1]; parts.Add(new Chip(Parts[i, 0], delegate { Insert(Ui.T(s)); })); }
            once = new Chip("Один раз", delegate { m.Repeat = 1; save(); Fill(); });
            loop = new Chip("До второго нажатия", delegate { m.Repeat = 0; save(); Fill(); });
            assign = new Chip("Назначить…", delegate { Assign(); Fill(); });
            Controls.AddRange(new Control[] { frame, rename, remove, open, keys, help, test, done, pick, once, loop, assign, addTitle, screenTitle, repeatTitle, useTitle, use });
            Controls.AddRange(parts.ToArray());
            timer.Interval = 200;
            timer.Tick += delegate { if (check != DateTime.MinValue && DateTime.UtcNow > check) Keep(); };
            timer.Start();
            Fill();
            Keep();
        }

        static string Lines(string s) { return s.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n"); }

        // Сохраняет текст и говорит, что в нём не так.
        void Keep()
        {
            check = DateTime.MinValue;
            if (m.Script != text.Text) { m.Script = text.Text; save(); }
            wrong = 0;
            try { Script.Parse(m.Script); Tell("Ошибок в записи нет. Список команд есть в «Справке».", Ui.Dim); }
            catch (ScriptException e) { wrong = e.Line; Tell(e.Message, Ui.Warn); }
            test.Enabled = wrong == 0;
        }

        void Fill()
        {
            Head.Text = m.Name;
            once.On = m.Repeat == 1; loop.On = m.Repeat != 1;
            once.Invalidate(); loop.Invalidate();
            string used = usedBy();
            use.Text = used.Length == 0 ? "пока не назначен" : used;
            use.Color = used.Length == 0 ? Ui.Warn : Ui.Text;
            use.Invalidate();
        }

        // Вставка всегда с новой строки и с отступом той строки, где стоит курсор.
        public void Insert(string part)
        {
            int at = text.SelectionStart, start = at == 0 ? 0 : text.Text.LastIndexOf('\n', at - 1) + 1, end = text.Text.IndexOf('\r', at);
            if (end < 0) end = text.TextLength;
            string line = text.Text.Substring(start, end - start), pad = line.Substring(0, line.Length - line.TrimStart().Length);
            bool empty = line.Trim().Length == 0;
            string add = Lines(part.Replace("\n", "\n" + pad));
            text.Select(empty ? start : end, empty ? end - start : 0);
            text.SelectedText = (empty ? pad : "\r\n" + pad) + add;
            text.ScrollToCaret();
            text.Focus();
        }

        void FromFile()
        {
            string path;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = Ui.T("Скрипты и тексты|*.txt;*.uop|Все файлы|*.*");
                if (d.ShowDialog(this) != DialogResult.OK) return;
                path = d.FileName;
            }
            try
            {
                if (new FileInfo(path).Length > 200000) throw new IOException("файл больше 200 КБ");
                text.Text = Lines(Read(File.ReadAllBytes(path)));
                Keep();
                if (wrong == 0) Tell("Открыт " + Path.GetFileName(path) + ". Прочитайте чужой скрипт, прежде чем запускать.", Ui.Good);
            }
            catch (Exception e) { Tell("Файл не открылся: " + e.Message, Ui.Warn); }
        }

        // UOPilot сохраняет скрипты в кодировке Windows, новые редакторы в UTF-8.
        public static string Read(byte[] b)
        {
            try { return new UTF8Encoding(false, true).GetString(b).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(1251).GetString(b); }
        }

        void Help()
        {
            string file = Path.Combine(Path.Combine(host.Host.Home, "docs"), "scripts.md");
            if (!File.Exists(file)) { Tell("Справки нет рядом с программой: файл docs\\scripts.md.", Ui.Warn); return; }
            try { using (System.Diagnostics.Process.Start("notepad.exe", "\"" + file + "\"")) { } }
            catch (Exception e) { Tell("Справка не открылась: " + e.Message, Ui.Warn); }
        }

        void Test()
        {
            Keep();
            if (wrong > 0) return;
            Macro o = MacroEditor.Once(m);
            TryOut(1500, delegate { host.Test(o); }, delegate { Tell("Проверено.", Ui.Good); });
        }

        void FromScreen()
        {
            Bitmap shot = null;
            TryOut(3000, delegate { shot = Shot.Take(Screen.PrimaryScreen.Bounds); }, delegate
            {
                if (shot == null) return;
                using (shot) using (PointForm f = new PointForm(shot))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                    Point p = f.At;
                    string at = p.X + " " + p.Y;
                    int i = Sheet.Pick(this, "Точка " + at + ", цвет " + f.Color, new string[] { "Клик в этой точке", "Если здесь этот цвет", "Ждать, пока здесь появится этот цвет", "Только числа" }, -1);
                    if (i == 0) Insert("left " + at);
                    else if (i == 1) Insert("if " + at + " " + f.Color + "\n    \nend_if");
                    else if (i == 2) Insert("while_not " + at + " " + f.Color + "\n    wait 100\nend_while");
                    else if (i == 3) Insert(Ui.T("// точка ") + at + ", цвет " + f.Color);
                }
            });
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Dispose();
            if (!Delete) Keep();
            base.OnFormClosed(e);
        }

        static int Flow(List<Chip> list, int x, int y, int w, int h, int per)
        {
            int gap = Ui.Px(8), one = (w - gap * (per - 1)) / per;
            for (int i = 0; i < list.Count; i++) list[i].SetBounds(x + i % per * (one + gap), y + i / per * (h + gap), one, h);
            return y + (list.Count + per - 1) / per * (h + gap);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (assign == null || useTitle.Parent == null) return;
            int side = Ui.Px(Side), y = Ui.Px(22), h = Ui.Px(48), x = ClientSize.Width - side, gap = Ui.Px(10);
            x -= done.Wide; done.SetBounds(x, y, done.Wide, h);
            x -= gap + test.Wide; test.SetBounds(x, y, test.Wide, h);
            foreach (Chip c in new Chip[] { help, keys, open, remove, rename }) { x -= gap + c.Wide; c.SetBounds(x, y, c.Wide, h); }
            Head.SetBounds(side, y, x - side - gap, h);
            y += h + Ui.Px(18);
            int foot = ClientSize.Height - Ui.Px(46), left = (ClientSize.Width - 2 * side) * 60 / 100, pad = Ui.Px(16);
            frame.SetBounds(side, y, left, foot - y - Ui.Px(8));
            text.SetBounds(pad, pad, frame.Width - pad - Ui.Px(4), frame.Height - pad - Ui.Px(4));
            Status.SetBounds(side, foot, ClientSize.Width - 2 * side, Ui.Px(40));
            x = side + left + Ui.Px(28);
            int w = ClientSize.Width - side - x, t = Ui.Px(28), ch = Ui.Px(44), space = Ui.Px(14);
            addTitle.SetBounds(x, y, w, t); y += t;
            y = Flow(parts, x, y, w, ch, 3) + space;
            screenTitle.SetBounds(x, y, w, t); y += t;
            pick.SetBounds(x, y, w, ch); y += ch + space;
            repeatTitle.SetBounds(x, y, w, t); y += t;
            int half = (w - Ui.Px(8)) * 2 / 5;
            once.SetBounds(x, y, half, ch); loop.SetBounds(x + half + Ui.Px(8), y, w - half - Ui.Px(8), ch); y += ch + space;
            useTitle.SetBounds(x, y, w, t); y += t;
            assign.SetBounds(x + w - assign.Wide, y, assign.Wide, ch);
            use.SetBounds(x, y, w - assign.Wide - gap, ch);
        }
    }

    // Снимок экрана с лупой: касание ставит точку, стрелки двигают её по одному пикселю.
    sealed class PointForm : Form
    {
        readonly Bitmap shot;
        readonly Btn ok, no;
        readonly Panel bar = new Panel();
        readonly Caption info = new Caption("Коснитесь нужного места. Точнее можно стрелками на клавиатуре.", 17, true, Ui.Text, false);
        const int Lens = 220, Zoom = 11;
        public Point At = new Point(-1, -1);
        public int Color { get { System.Drawing.Color c = shot.GetPixel(At.X, At.Y); return c.R | c.G << 8 | c.B << 16; } }

        public PointForm(Bitmap b)
        {
            shot = b;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.None; KeyPreview = true; DoubleBuffered = true;
            StartPosition = FormStartPosition.Manual; Bounds = new Rectangle(Screen.PrimaryScreen.Bounds.Location, b.Size);
            ok = new Btn("Взять", Look.Primary, delegate { DialogResult = DialogResult.OK; });
            no = new Btn("Отмена", Look.Quiet, delegate { DialogResult = DialogResult.Cancel; });
            ok.Enabled = false;
            bar.BackColor = Ui.Side;
            bar.Controls.AddRange(new Control[] { info, ok, no });
            int h = Ui.Px(76), g = Ui.Px(14);
            bar.SetBounds(0, b.Height - h, b.Width, h);
            ok.SetBounds(b.Width - g - ok.Wide, g, ok.Wide, h - 2 * g);
            no.SetBounds(ok.Left - g - no.Wide, g, no.Wide, h - 2 * g);
            info.SetBounds(2 * g, g, no.Left - 3 * g, h - 2 * g);
            Controls.Add(bar);
        }

        public void Set(Point p)
        {
            At = new Point(Math.Max(0, Math.Min(shot.Width - 1, p.X)), Math.Max(0, Math.Min(shot.Height - 1, p.Y)));
            // Точка может оказаться под полосой с кнопками: тогда полоса уходит наверх.
            bar.Top = At.Y > shot.Height * 2 / 3 ? 0 : shot.Height - bar.Height;
            ok.Enabled = true;
            info.Text = "Точка " + At.X + ", " + At.Y + "   цвет " + Color;
            info.Invalidate(); Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Set(e.Location); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (e.Button != MouseButtons.None) Set(e.Location); }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            int dx = k == Keys.Left ? -1 : k == Keys.Right ? 1 : 0, dy = k == Keys.Up ? -1 : k == Keys.Down ? 1 : 0;
            if (k == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
            if ((dx == 0 && dy == 0) || At.X < 0) return base.ProcessCmdKey(ref msg, k);
            Set(new Point(At.X + dx, At.Y + dy));
            return true;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(shot, 0, 0);
            if (At.X < 0) return;
            int side = Ui.Px(Lens) / Zoom * Zoom, cell = side / Zoom, half = Zoom / 2, off = Ui.Px(40);
            int x = At.X + off + side < shot.Width ? At.X + off : At.X - off - side, y = At.Y - off - side > 0 ? At.Y - off - side : At.Y + off;
            for (int j = 0; j < Zoom; j++)
                for (int i = 0; i < Zoom; i++)
                {
                    int px = At.X + i - half, py = At.Y + j - half;
                    System.Drawing.Color c = px < 0 || py < 0 || px >= shot.Width || py >= shot.Height ? System.Drawing.Color.Black : shot.GetPixel(px, py);
                    using (SolidBrush b = new SolidBrush(System.Drawing.Color.FromArgb(255, c))) g.FillRectangle(b, x + i * cell, y + j * cell, cell, cell);
                }
            using (Pen p = new Pen(Ui.Accent, Ui.Px(3))) { g.DrawRectangle(p, x, y, side, side); g.DrawRectangle(p, x + half * cell, y + half * cell, cell, cell); }
            using (Pen p = new Pen(Ui.Accent, 1)) { g.DrawLine(p, At.X - off, At.Y, At.X - 4, At.Y); g.DrawLine(p, At.X + 4, At.Y, At.X + off, At.Y); g.DrawLine(p, At.X, At.Y - off, At.X, At.Y - 4); g.DrawLine(p, At.X, At.Y + 4, At.X, At.Y + off); }
        }
    }
}
