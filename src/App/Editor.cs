// Редактор оверлея во весь экран: сверху сам оверлей, внизу всё, что в нём можно поменять.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BlazeButtons
{
    // Кнопка выбора под палец. On: выбрана. Swatch: цветной кружок. Arrow: стрелка вместо текста.
    public class Chip : Widget
    {
        bool on;
        public Font Face;
        public Color Swatch = Color.Empty;
        public char Arrow;   // l, r, u, d
        bool lacks;
        public bool Lacks { get { return lacks; } set { if (lacks != value) { lacks = value; Invalidate(); } } }   // точка в углу: данных не будет, пока нет модуля
        public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }
        public Chip(string text, Action click) { Text = text; Click += delegate { click(); }; }

        public int Wide { get { return Arrow != 0 ? Ui.Px(58) : Ui.Width(Text, Face ?? Ui.Font(15, true)) + Ui.Px(Swatch == Color.Empty ? 32 : 54); } }

        protected override void Draw(Graphics g)
        {
            Ui.Fill(g, ClientRectangle, 11, on ? Ui.Accent : Down ? Ui.Pressed : Ui.Raised, Color.Empty);
            Color c = !Enabled ? Ui.Faint : on ? Color.White : Ui.Text;
            if (lacks) { int q = Ui.Px(8); using (SolidBrush b = new SolidBrush(Ui.Warn)) g.FillEllipse(b, Width - q - Ui.Px(5), Ui.Px(5), q, q); }
            if (Arrow != 0)
            {
                float x = Width / 2f, y = Height / 2f, a = Ui.Px(6);
                PointF[] p = Arrow == 'l' ? new PointF[] { new PointF(x + a / 2, y - a), new PointF(x - a / 2, y), new PointF(x + a / 2, y + a) } :
                    Arrow == 'r' ? new PointF[] { new PointF(x - a / 2, y - a), new PointF(x + a / 2, y), new PointF(x - a / 2, y + a) } :
                    Arrow == 'u' ? new PointF[] { new PointF(x - a, y + a / 2), new PointF(x, y - a / 2), new PointF(x + a, y + a / 2) } :
                    new PointF[] { new PointF(x - a, y - a / 2), new PointF(x, y + a / 2), new PointF(x + a, y - a / 2) };
                using (Pen n = new Pen(c, Ui.Px(2.4f))) { n.StartCap = n.EndCap = LineCap.Round; g.DrawLines(n, p); }
                return;
            }
            Rectangle r = ClientRectangle;
            if (Swatch != Color.Empty)
            {
                int d = Ui.Px(14);
                using (SolidBrush b = new SolidBrush(Swatch)) g.FillEllipse(b, Ui.Px(14), (Height - d) / 2, d, d);
                r = new Rectangle(Ui.Px(24), 0, Width - Ui.Px(28), Height);
            }
            Ui.Draw(g, Text, Face ?? Ui.Font(15, true), r, c, Ui.Center);
        }
    }

    // Вкладка редактора: строки «название и кнопки».
    class Board : Panel
    {
        class Line { public Caption Title; public Control[] Parts; public int Height, PerRow; }
        readonly List<Line> lines = new List<Line>();
        const int Lead = 150, Gap = 8;

        public Board() { BackColor = Ui.Card; Visible = false; }

        // perRow = 0: кнопки по ширине текста, иначе поровну столько в ряд. title = null: на всю ширину.
        public void Add(string title, int height, int perRow, params Control[] parts)
        {
            Line l = new Line();
            l.Parts = parts; l.Height = height; l.PerRow = perRow;
            if (title != null) { l.Title = new Caption(title, 16, true, Ui.Dim, false); Controls.Add(l.Title); }
            lines.Add(l);
            Controls.AddRange(parts);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int y = 0, gap = Ui.Px(Gap);
            foreach (Line l in lines)
            {
                int h = Ui.Px(l.Height), x0 = l.Title == null ? 0 : Ui.Px(Lead), x = x0;
                if (l.Title != null) l.Title.SetBounds(0, y, Ui.Px(Lead) - gap, h);
                for (int i = 0; i < l.Parts.Length; i++)
                {
                    int w = l.PerRow > 0 ? (Width - x0 - (l.PerRow - 1) * gap) / l.PerRow : l.Parts[i] is Chip ? ((Chip)l.Parts[i]).Wide : l.Parts[i].Width;
                    if (l.PerRow > 0 && i > 0 && i % l.PerRow == 0) { x = x0; y += h + gap; }
                    l.Parts[i].SetBounds(x, y, w, l.Parts[i] is Chip ? Math.Min(h, Ui.Px(44)) : h);
                    x += w + gap;
                }
                y += h + gap;
            }
        }
    }

    // Экран игры с оверлеем. Показатель выбирают касанием и двигают пальцем.
    class Canvas : Widget
    {
        readonly MonitorSettings settings;
        public Sample Now = new Sample();
        public MonitorItem Selected;
        public event Action<MonitorItem> Picked = delegate { };
        public event Action Moving = delegate { }, Moved = delegate { };

        List<MonitorLook.Block> blocks = new List<MonitorLook.Block>();
        float k = 1;             // во сколько раз уменьшено, чтобы поместиться над панелью
        MonitorItem held;        // под пальцем
        Point from, at;
        bool drag;

        public Canvas(MonitorSettings s) { settings = s; }

        public int Percent { get { int p = settings.Size; foreach (MonitorLook.Block b in blocks) p = Math.Min(p, b.Percent); return p; } }

        int M { get { return Ui.Px(12); } }

        public void Lay()
        {
            Size screen = Screen.PrimaryScreen.Bounds.Size;
            blocks = MonitorLook.Blocks(settings, Now, "", Color.White, new Size(Math.Min(screen.Width, Width) - 2 * M, screen.Height - 2 * M));
            int top = 0, bottom = 0;
            foreach (MonitorLook.Block b in blocks) if (b.Corner.StartsWith("top")) top = Math.Max(top, b.Size.Height); else bottom = Math.Max(bottom, b.Size.Height);
            k = Math.Min(1, (Height - 3f * M) / Math.Max(1, top + bottom));
            Invalidate();
        }

        // Где блок стоит на холсте.
        RectangleF Box(MonitorLook.Block b)
        {
            float w = b.Size.Width * k, h = b.Size.Height * k;
            return new RectangleF(b.Corner.EndsWith("left") ? M : b.Corner.EndsWith("right") ? Width - M - w : (Width - w) / 2, b.Corner.StartsWith("top") ? M : Height - M - h, w, h);
        }

        RectangleF Box(MonitorLook.Block b, MonitorItem item)
        {
            RectangleF all = RectangleF.Empty;
            foreach (MonitorLook.Piece p in b.Pieces) if (p.Item == item) all = all.IsEmpty ? (RectangleF)p.Box : RectangleF.Union(all, p.Box);
            if (all.IsEmpty) return all;
            RectangleF o = Box(b);
            return new RectangleF(o.X + all.X * k, o.Y + all.Y * k, all.Width * k, all.Height * k);
        }

        // Ближайший показатель: палец толще строки, поэтому точного попадания не нужно.
        internal MonitorItem Hit(Point p)
        {
            MonitorItem best = null;
            float least = Ui.Px(26);
            foreach (MonitorLook.Block b in blocks)
                foreach (MonitorItem i in Items(b))
                {
                    RectangleF r = Box(b, i);
                    float d = Far(r, p);
                    if (d < least) { least = d; best = i; }
                }
            return best;
        }

        static float Far(RectangleF r, Point p)
        {
            float dx = Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right)), dy = Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom));
            return (float)Math.Sqrt(dx * dx + dy * dy * 4);   // промах мимо строки хуже промаха вдоль неё
        }

        static List<MonitorItem> Items(MonitorLook.Block b)
        {
            List<MonitorItem> l = new List<MonitorItem>();
            foreach (MonitorLook.Piece p in b.Pieces) if (p.Item != null && !l.Contains(p.Item)) l.Add(p.Item);
            return l;
        }

        // Куда встанет показатель, если отпустить палец здесь.
        class Spot { public string Corner; public int Row, Index; public bool Fresh, Out; public RectangleF Mark; }

        Spot Target(Point p)
        {
            Spot s = new Spot();
            if (p.Y > Height) { s.Out = true; return s; }
            MonitorLook.Block b = null;
            float least = Ui.Px(46);
            foreach (MonitorLook.Block o in blocks) { float d = Far(Box(o), p); if (d < least) { least = d; b = o; } }
            if (b == null || b.Rows.Count == 0)
            {
                int zone = Math.Max(0, Math.Min(2, p.X * 3 / Math.Max(1, Width))) + (p.Y * 2 < Height ? 0 : 3);
                s.Corner = MonitorPreset.Corners[zone]; s.Fresh = true;
                b = blocks.Find(delegate(MonitorLook.Block o) { return o.Corner == s.Corner && o.Rows.Count > 0; });
                if (b == null) { s.Mark = new RectangleF(zone % 3 * Width / 3f + M, zone < 3 ? M : Height / 2f + M, Width / 3f - 2 * M, Height / 2f - 2 * M); return s; }
            }
            RectangleF box = Box(b);
            s.Corner = b.Corner;
            float line = b.Rows[0].Height * k, y = (p.Y - box.Y - b.Rows[0].Y * k) / line;
            int row = Math.Max(0, Math.Min(b.Rows.Count - 1, (int)Math.Floor(y)));
            float part = y - row;
            if (part < 0.22f || part > 0.78f)
            {
                s.Fresh = true; s.Row = part < 0.5f ? row : row + 1;
                s.Mark = new RectangleF(box.X, box.Y + (b.Rows[0].Y + s.Row * b.Rows[0].Height) * k - Ui.Px(2), box.Width, Ui.Px(4));
                return s;
            }
            s.Row = row;
            float x = box.X + Ui.Px(4);
            foreach (MonitorItem i in settings.Rows(b.Corner)[Row(b, row)])
            {
                if (i == held) continue;
                RectangleF r = Box(b, i);
                if (r.IsEmpty) { s.Index++; continue; }
                if (p.X < r.X + r.Width / 2) { x = r.X - Ui.Px(4); break; }
                x = r.Right + Ui.Px(4);
                s.Index++;
            }
            s.Mark = new RectangleF(x - Ui.Px(2), box.Y + b.Rows[row].Y * k, Ui.Px(4), line);
            return s;
        }

        // Строка пресета для строки на экране: строка из одного неизвестного API не рисуется.
        int Row(MonitorLook.Block b, int shown)
        {
            List<List<MonitorItem>> rows = settings.Rows(b.Corner);
            for (int r = 0; r < rows.Count; r++)
                foreach (MonitorItem i in rows[r])
                    foreach (MonitorLook.Piece p in b.Pieces) if (p.Item == i && i.Id != "api" && p.Box.Y >= b.Rows[shown].Y && p.Box.Y < b.Rows[shown].Bottom) return r;
            return Math.Min(shown, rows.Count - 1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            held = Hit(e.Location); from = at = e.Location; drag = false;
            Selected = held;
            Picked(held);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (held == null) return;
            at = e.Location;
            if (!drag && Math.Abs(at.X - from.X) + Math.Abs(at.Y - from.Y) < Ui.Px(12)) return;
            drag = true;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            MonitorItem i = held;
            Spot s = drag && i != null ? Target(e.Location) : null;
            held = null; drag = false;
            if (s == null) return;
            Moving();
            if (s.Out) { settings.Toggle(i); Selected = null; }
            else
            {
                int row = s.Fresh ? s.Row : Row(blocks.Find(delegate(MonitorLook.Block b) { return b.Corner == s.Corner; }), s.Row);
                // Если показатель был в строке один, она исчезнет, и строки под ней поднимутся.
                List<List<MonitorItem>> rows = settings.Rows(s.Corner);
                int old = rows.FindIndex(delegate(List<MonitorItem> r) { return r.Count == 1 && r[0] == i; });
                if (old >= 0 && old < row) row--;
                if (!s.Fresh && old == row && rows[row].Count == 1) { Moved(); return; }
                settings.Put(i, s.Corner, row, s.Index, s.Fresh);
            }
            Moved();
        }

        protected override void Draw(Graphics g)
        {
            using (LinearGradientBrush sky = new LinearGradientBrush(ClientRectangle, Color.FromArgb(104, 124, 146), Color.FromArgb(44, 52, 44), 60f)) g.FillRectangle(sky, ClientRectangle);   // вместо игры
            Spot spot = drag && held != null ? Target(at) : null;
            if (blocks.Count == 0) Ui.Draw(g, "Добавьте показатели на вкладке внизу", Ui.Font(18, true), ClientRectangle, Color.White, Ui.Center);
            foreach (MonitorLook.Block b in blocks)
            {
                RectangleF box = Box(b);
                GraphicsState was = g.Save();
                g.TranslateTransform(box.X, box.Y); g.ScaleTransform(k, k);
                MonitorLook.Paint(g, b, Point.Empty, settings.Back.Value);
                g.Restore(was);
                if (Selected == null) continue;
                RectangleF r = Box(b, Selected);
                if (r.IsEmpty) continue;
                r.Inflate(Ui.Px(5), 0);
                using (GraphicsPath p = Ui.Round(r, Ui.Px(7)))
                using (SolidBrush f = new SolidBrush(Color.FromArgb(drag ? 90 : 45, Ui.Accent)))
                using (Pen n = new Pen(Ui.Accent, Ui.Px(2))) { g.FillPath(f, p); g.DrawPath(n, p); }
            }
            if (spot == null) return;
            if (!spot.Out)
                using (SolidBrush b = new SolidBrush(Color.FromArgb(spot.Mark.Width > Ui.Px(6) && spot.Mark.Height > Ui.Px(6) ? 70 : 255, Ui.Accent))) g.FillRectangle(b, spot.Mark);
            string s = spot.Out ? "Убрать" : Metric.Find(held.Id).Title;
            int w = Ui.Width(s, Ui.Font(15, true)) + Ui.Px(28), h = Ui.Px(36);
            Rectangle tip = new Rectangle(Math.Max(0, Math.Min(Width - w, at.X - w / 2)), Math.Max(0, Math.Min(Height - h, at.Y - h - Ui.Px(26))), w, h);   // над пальцем
            Ui.Fill(g, tip, 12, Ui.Accent, Color.Empty);
            Ui.Draw(g, s, Ui.Font(15, true), tip, Color.White, Ui.Center);
        }
    }

    sealed class OverlayEditor : Form
    {
        static readonly Dictionary<string, string> Brief = new Dictionary<string, string> {
            { "low", "Худшие 1%" }, { "api", "DirectX / Vulkan" }, { "graph", "График кадров" }, { "shared", "Общая видеопамять" }, { "vrammhz", "Частота видеопам." }, { "cores", "Ядра ЦП" },
            { "cpuw", "Мощность ЦП и ГПУ" }, { "fan", "Вентилятор" }, { "diskload", "Нагрузка диска" }, { "batteryw", "Ватты батареи" }, { "batrate", "Скорость зарядки" }, { "batv", "Напряжение" },
            { "left", "Время батареи" }, { "winmode", "Режим Windows" } };

        readonly MonitorSettings s;
        readonly Action save;
        readonly Func<Sample> read;
        readonly Canvas canvas;
        readonly Card panel = new Card();
        readonly TabStrip tabs = new TabStrip("Показатели", "Строки и место", "Текст", "Цвета", "Пресет");
        readonly List<Board> boards = new List<Board>();
        readonly Caption hint = new Caption("", 15, false, Ui.Dim, true);
        readonly List<Chip> tools = new List<Chip>();
        readonly Chip undo;
        readonly Btn done;
        readonly List<Action> refresh = new List<Action>();   // что отметить на вкладках после любой перемены
        readonly List<MonitorPreset> past = new List<MonitorPreset>();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        bool filling;
        readonly Needs needs;
        public bool Delete;   // закрыли кнопкой «Удалить пресет»

        public OverlayEditor(MonitorSettings settings, Func<Sample> sample, Action saveSettings, Needs modules)
        {
            needs = modules; s = settings; read = sample; save = saveSettings;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.None; KeyPreview = true;
            BackColor = Ui.Card; StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen.Bounds;
            canvas = new Canvas(s);
            canvas.Picked += delegate { Fill(); };
            canvas.Moving += Remember;
            canvas.Moved += Changed;
            undo = new Chip("Отменить", Undo);
            done = new Btn("Готово", Look.Primary, Close);
            tabs.Changed += delegate { Fill(); };

            Tool("", 'l', delegate(MonitorItem i) { return s.Step(i, -1, 0); });
            Tool("", 'r', delegate(MonitorItem i) { return s.Step(i, 1, 0); });
            Tool("", 'u', delegate(MonitorItem i) { return s.Step(i, 0, -1); });
            Tool("", 'd', delegate(MonitorItem i) { return s.Step(i, 0, 1); });
            Tool("Место", '\0', delegate(MonitorItem i)
            {
                int n = Sheet.Pick(this, "Где показывать: " + Title(i), MonitorPreset.CornerNames, Array.IndexOf(MonitorPreset.Corners, s.Where(i)));
                if (n < 0 || MonitorPreset.Corners[n] == s.Where(i)) return false;
                s.Put(i, MonitorPreset.Corners[n], 99, 99, true);
                return true;
            });
            Tool("Цвет", '\0', delegate(MonitorItem i)
            {
                int n = Sheet.Pick(this, "Цвет: " + Title(i), MonitorLook.PaintNames, i.Color);
                if (n < 0 || n == i.Color) return false;
                i.Color = n;
                return true;
            });
            Tool("Подпись", '\0', delegate(MonitorItem i)
            {
                // Подпись у группы общая, поэтому и убирается у всей группы.
                bool bare = !i.Bare; string g = Metric.Find(i.Id).Group;
                foreach (MonitorItem o in s.Items) if (Metric.Find(o.Id).Group == g) o.Bare = bare;
                return true;
            });
            Tool("Убрать", '\0', delegate(MonitorItem i) { s.Toggle(i); canvas.Selected = null; return true; });

            Board b = Add();
            List<Control> chips = new List<Control>();
            foreach (Metric m in Metric.All)
            {
                string id = m.Id, name;
                Chip c = new Chip(Brief.TryGetValue(id, out name) ? name : m.Title, delegate { });
                c.Click += delegate { Do(delegate { MonitorItem i = s.Item(id); s.Toggle(i); canvas.Selected = i.On ? i : null; }); };
                refresh.Add(delegate { c.On = s.Item(id).On; c.Lacks = Lack(id) != null; });
                chips.Add(c);
            }
            b.Add(null, 36, 6, chips.ToArray());

            b = Add();
            b.Add("Разложить", 44, 0, Set("В 1 строку", delegate { s.Arrange(1); }, Lines(1)), Set("В 2 строки", delegate { s.Arrange(2); }, Lines(2)), Set("В 3 строки", delegate { s.Arrange(3); }, Lines(3)),
                Set("В 4 строки", delegate { s.Arrange(4); }, Lines(4)), Set("Каждую группу на своей строке", delegate { s.Arrange(0); }, null));
            CornerPicker place = new CornerPicker(s.Corner);
            place.Width = Ui.Px(400);
            place.Changed += delegate(string c) { if (!filling) Do(delegate { s.Place(c); }); };
            refresh.Add(delegate { place.Value = s.Corner; });
            Chip gather = Set("Собрать всё в одно место", delegate { s.Gather(); }, null);
            refresh.Add(delegate { gather.Enabled = s.Scattered; });
            b.Add("Место", 104, 0, place, gather);
            b.Add("Числа", 44, 0, Set("Подряд", delegate { s.Deck = false; }, delegate { return !s.Deck; }), Set("Ровными колонками", delegate { s.Deck = true; }, delegate { return s.Deck; }));
            b.Add("Промежутки", 44, 0, Set("Просторно", delegate { s.Compact = false; }, delegate { return !s.Compact; }), Set("Компактно", delegate { s.Compact = true; }, delegate { return s.Compact; }),
                Set("Черта между группами", delegate { s.Lines = !s.Lines; }, delegate { return s.Lines; }));

            b = Add();
            b.Add(null, 48, 1, Slide("Размер", MonitorPreset.MinSize, MonitorPreset.MaxSize, delegate { return s.Size; }, delegate(int v) { s.Size = v; }));
            chips = new List<Control>();
            foreach (string f in MonitorLook.Fonts)
            {
                string font = f;
                Chip c = Set(MonitorLook.FontName(f), delegate { s.Font = font; }, delegate { return s.Font == font; });
                c.Face = new Font(f == "Segoe UI*" ? "Segoe UI Semibold" : f.TrimEnd('*'), 15 * Ui.K, f.EndsWith("*") && f != "Segoe UI*" ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                chips.Add(c);
            }
            b.Add("Шрифт", 44, 5, chips.ToArray());
            b.Add("Подписи", 44, 0, Set("Русские", delegate { s.English = false; }, delegate { return !s.English && !Lang.English; }), Set("Английские", delegate { s.English = true; }, delegate { return s.English || Lang.English; }),
                Set("Мелкие", delegate { s.BigLabels = false; }, delegate { return !s.BigLabels; }), Set("Как числа", delegate { s.BigLabels = true; }, delegate { return s.BigLabels; }));
            b.Add("FPS и память", 44, 0, Set("60 FPS", delegate { s.FpsLabel = false; }, delegate { return !s.FpsLabel; }), Set("DX12 60", delegate { s.FpsLabel = true; }, delegate { return s.FpsLabel; }),
                Set("Занято", delegate { s.Totals = false; }, delegate { return !s.Totals; }), Set("Занято/всего", delegate { s.Totals = true; }, delegate { return s.Totals; }));

            b = Add();
            chips = new List<Control>();
            for (int i = 0; i < MonitorLook.Schemes.Length; i++)
            {
                int n = i;
                Chip c = Set(MonitorLook.Schemes[i], delegate { s.Colors = n; }, delegate { return s.Colors == n; });
                if (i > 0 && i != MonitorLook.DeckScheme) c.Swatch = MonitorLook.SchemeColor(i);
                chips.Add(c);
            }
            b.Add("Цвета", 44, 4, chips.ToArray());
            b.Add(null, 48, 1, Slide("Непрозрачность фона", 0, 100, delegate { return s.Back.Value; }, delegate(int v) { s.Back = v; }));
            b.Add("Форма фона", 44, 0, Set("Скруглённая карточка", delegate { s.Square = false; }, delegate { return !s.Square; }), Set("Чёрный прямоугольник", delegate { s.Square = true; }, delegate { return s.Square; }));

            b = Add();
            Chip rename = new Chip("", delegate { string n = Sheet.Ask(this, "Название пресета", s.Name, 20); if (!string.IsNullOrEmpty(n)) Do(delegate { s.Name = n; }); });
            refresh.Add(delegate { rename.Text = s.Name; });
            b.Add("Название", 44, 3, rename);
            b.Add("Кнопка", 44, 0, Set("Листать этот пресет кнопкой", delegate { s.InCycle = !s.InCycle; }, delegate { return s.InCycle; }));
            chips = new List<Control>();
            for (int i = 0; i < MonitorPreset.Templates.Length; i++) { int n = i; chips.Add(Set(MonitorPreset.Templates[i], delegate { s.Fill(n); canvas.Selected = null; }, null)); }
            b.Add("Начать с набора", 44, 3, chips.ToArray());
            Chip remove = new Chip("Удалить пресет", delegate { if (Sheet.Pick(this, "Удалить пресет «" + s.Name + "»?", new string[] { "Удалить", "Оставить" }, 1) != 0) return; Delete = true; Close(); });
            refresh.Add(delegate { remove.Enabled = s.Presets.Count > 1; });
            b.Add("Удаление", 44, 0, remove);

            panel.Controls.Add(hint);
            panel.Controls.AddRange(tools.ToArray());
            panel.Controls.AddRange(new Control[] { tabs, undo, done });
            panel.Controls.AddRange(boards.ToArray());
            Controls.Add(canvas); Controls.Add(panel);
            timer.Interval = 1000;
            timer.Tick += delegate { Fresh(); };
            Shown += delegate { Fresh(); timer.Start(); };
            Fill();
        }

        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape) Close(); }

        static string Title(MonitorItem i) { return Metric.Find(i.Id).Title; }

        Board Add() { Board b = new Board(); boards.Add(b); return b; }

        void Tool(string text, char arrow, Func<MonitorItem, bool> act)
        {
            Chip c = new Chip(text, delegate
            {
                MonitorItem i = canvas.Selected;
                if (i == null) return;
                MonitorPreset was = s.Snapshot();
                if (!act(i)) return;
                Remember(was);
                Changed();
            });
            c.Arrow = arrow;
            tools.Add(c);
        }

        Func<bool> Lines(int n) { return delegate { return s.Rows(s.Corner).Count == n; }; }

        Chip Set(string text, Action change, Func<bool> on)
        {
            Chip c = new Chip(text, delegate { Do(change); });
            if (on != null) refresh.Add(delegate { c.On = on(); });
            return c;
        }

        // Пока палец ведёт ползунок, запоминается только начало.
        Slider Slide(string title, int lo, int hi, Func<int> get, Action<int> set)
        {
            Slider l = new Slider(title, lo, hi, get(), "%");
            l.Lead = 220;
            bool began = false;
            l.MouseDown += delegate { began = false; };
            l.Changed += delegate { if (filling) return; if (!began) { Remember(); began = true; } set(l.Value); Changed(); };
            refresh.Add(delegate { l.Value = get(); });
            return l;
        }

        void Do(Action change) { Remember(); change(); Changed(); }
        void Remember() { Remember(s.Snapshot()); }
        void Remember(MonitorPreset p) { past.Add(p); if (past.Count > 50) past.RemoveAt(0); }

        void Undo()
        {
            if (past.Count == 0) return;
            string id = canvas.Selected == null ? null : canvas.Selected.Id;
            past[past.Count - 1].CopyTo(s);
            past.RemoveAt(past.Count - 1);
            canvas.Selected = id == null || !s.Item(id).On ? null : s.Item(id);
            Changed();
        }

        void Changed() { save(); Fill(); Fresh(); }

        void Fresh() { canvas.Now = MonitorPage.Example(read(), needs); canvas.Lay(); Hint(); }

        void Fill()
        {
            filling = true;
            foreach (Action a in refresh) a();
            filling = false;
            for (int i = 0; i < boards.Count; i++) boards[i].Visible = i == tabs.Current;
            foreach (Chip c in tools) c.Visible = canvas.Selected != null;
            tools[6].On = canvas.Selected != null && !canvas.Selected.Bare;
            undo.Enabled = past.Count > 0; undo.Invalidate();
            Head();
            Hint();
            canvas.Invalidate();
        }

        Need Lack(string id) { return needs == null ? null : needs.Of(id, read()); }

        void Hint()
        {
            int p = canvas.Percent;
            Need lack = canvas.Selected == null ? null : Lack(canvas.Selected.Id);
            hint.Text = lack != null ? Title(canvas.Selected) + "\n" + lack.Text + "." : canvas.Selected != null ? Title(canvas.Selected) + (canvas.Selected.Id == "api" ? ". Античит: читает список библиотек игры" : "") : "Коснитесь показателя, чтобы выбрать, или тащите его пальцем: в другую строку, между строк или в другое место экрана. Вниз, на панель, значит убрать."
                + (canvas.Selected == null && tabs.Current == 0 && Array.Exists(Metric.All, delegate(Metric m) { return Lack(m.Id) != null; }) ? " Жёлтая точка: показателю нужен модуль." : "")
                + (p < s.Size ? " Чтобы поместиться, оверлей уменьшен до " + p + "%." : "");
        }

        // Название выбранного показателя стоит слева от его кнопок, а подсказка занимает всю строку.
        void Head()
        {
            int m = Ui.Px(24);
            bool picked = canvas.Selected != null;
            bool two = picked && Lack(canvas.Selected.Id) != null;   // название и чего не хватает
            hint.SetBounds(m, Ui.Px(two ? 4 : picked ? 23 : 12), (picked ? tools[0].Left : panel.Width - m) - m, Ui.Px(two ? 58 : picked ? 34 : 44));
            hint.Color = two ? Ui.Warn : picked ? Ui.Text : Ui.Dim;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (panel == null || boards.Count == 0 || ClientSize.Width == 0) return;
            int m = Ui.Px(24), gap = Ui.Px(8), h = Ui.Px(404), w = ClientSize.Width, bh = Ui.Px(44);
            canvas.SetBounds(0, 0, w, ClientSize.Height - h);
            panel.SetBounds(0, ClientSize.Height - h, w, h);
            int x = w - m;
            for (int i = tools.Count - 1; i >= 0; i--) { x -= tools[i].Wide; tools[i].SetBounds(x, Ui.Px(12), tools[i].Wide, bh); x -= gap; }
            Head();
            done.SetBounds(w - m - Ui.Px(120), Ui.Px(64), Ui.Px(120), bh);
            undo.SetBounds(w - m - Ui.Px(248), Ui.Px(64), Ui.Px(120), bh);
            tabs.SetBounds(m, Ui.Px(64), w - 2 * m - Ui.Px(264), bh);
            foreach (Board b in boards) b.SetBounds(m, Ui.Px(122), w - 2 * m, h - Ui.Px(126));
            canvas.Lay();
        }
    }
}
