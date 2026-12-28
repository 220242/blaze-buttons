// Как выглядит оверлей данных: стили, шрифты, раскладка и рисование.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text;

namespace BlazeButtons
{
    // Раскладка показателей. Одна и та же для окон поверх игры и для образца в настройках.
    static class MonitorLook
    {
        public class Piece { public Rectangle Box; public string Text; public Font Font; public Color Color; public double[] Graph; public bool Bars, Solid; public MonitorItem Item; }
        public class Block
        {
            public string Corner; public Size Size; public bool Square;
            public int Percent;          // размер, в котором блок поместился
            public List<Piece> Pieces = new List<Piece>();
            public List<Rectangle> Rows = new List<Rectangle>();
        }

        static readonly string[] Groups = { "ГПУ", "ВИДЕО", "ЦП", "ПАМЯТЬ", "ВЕНТ", "ДИСК", "СЕТЬ", "БАТАРЕЯ", "НПУ", "ПИТАНИЕ" };
        static readonly Color[] GroupColors = { Ui.Good, Ui.Good, Ui.Cool, Ui.Warn, Ui.Dim, Color.FromArgb(196, 160, 255), Color.FromArgb(110, 220, 230), Ui.Hot, Color.FromArgb(255, 150, 210), Color.FromArgb(245, 225, 120) };
        public static readonly string[] Schemes = { "По группам", "Белые", "Зелёные", "Янтарные", "Голубые", "Красные", "Как на Steam Deck" };
        public const int DeckScheme = 6;
        static readonly Color[] SchemeColors = { Color.White, Color.White, Color.FromArgb(120, 255, 150), Color.FromArgb(255, 205, 100), Color.FromArgb(130, 215, 255), Color.FromArgb(255, 130, 130), Color.White };
        // Свой цвет одного показателя. Первый означает «как у всех».
        public static readonly Color[] Paints = { Color.Empty, Color.White, Color.FromArgb(120, 255, 150), Color.FromArgb(255, 205, 100), Color.FromArgb(130, 215, 255), Color.FromArgb(255, 130, 130), Color.FromArgb(205, 165, 255), Color.FromArgb(150, 160, 178) };
        public static readonly string[] PaintNames = { "Как у всех", "Белый", "Зелёный", "Янтарный", "Голубой", "Красный", "Сиреневый", "Серый" };

        // Шрифты, которые есть в Windows 11. «*» означает жирное начертание.
        public static readonly string[] Fonts = { "Segoe UI*", "Segoe UI", "Bahnschrift", "Arial*", "Arial", "Tahoma", "Verdana", "Consolas*", "Consolas", "Cascadia Mono" };
        static readonly Dictionary<string, Font> faces = new Dictionary<string, Font>();

        public static string FontName(string f) { return f.EndsWith("*") ? f.TrimEnd('*') + ", жирный" : f; }

        static Font Face(string name, bool main, float size)
        {
            bool bold = main && name.EndsWith("*");
            string family = name.TrimEnd('*');
            size = Math.Max(6, size) * Ui.K;
            string key = family + bold + size;
            Font f;
            if (faces.TryGetValue(key, out f)) return f;
            bool semi = bold && family == "Segoe UI";
            return faces[key] = new Font(semi ? "Segoe UI Semibold" : family, size, bold && !semi ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        // Как на Steam Deck: английские подписи и цвета MangoHud, на котором там сделан оверлей.
        static readonly string[] DeckGroups = { "GPU", "VRAM", "CPU", "RAM", "FAN", "DISK", "NET", "BATT", "NPU", "PWR" };
        static readonly Color[] DeckColors = { Color.FromArgb(46, 151, 98), Color.FromArgb(173, 100, 193), Color.FromArgb(46, 151, 203), Color.FromArgb(194, 102, 147), Color.FromArgb(200, 200, 200), Color.FromArgb(164, 145, 211), Color.FromArgb(224, 123, 133), Color.FromArgb(255, 144, 120), Color.FromArgb(235, 130, 190), Color.FromArgb(225, 200, 90) };
        static readonly Color DeckFps = Color.FromArgb(235, 91, 91), DeckBar = Color.FromArgb(173, 100, 193), DeckLine = Color.FromArgb(0, 255, 0), DeckFill = Color.FromArgb(2, 2, 2);
        static readonly string[,] DeckUnits = { { "МГц", "MHz" }, { "Вт", "W" }, { "ч", "h" }, { "ГБ", "GB" }, { "ГБ общей", "GB sh" }, { "мс", "ms" }, { "об/мин", "RPM" }, { "МБ/с", "MB/s" }, { "Мбит/с ↓", "Mb↓" }, { "Мбит/с ↑", "Mb↑" }, { "FPS", "" }, { "FPS 1%", "1%" }, { "%/ч", "%/h" }, { "В", "V" }, { "в Windows", "Win" }, { "Вт предел", "W max" } };
        static readonly string[] ShortGroups = { "ГПУ", "ВП", "ЦП", "ОЗУ", "ВЕНТ", "ДИСК", "СЕТЬ", "БАТ", "НПУ", "ПИТ" };
        static readonly string[,] ShortUnits = { { "ГБ", "" }, { "ГБ общей", "общ." }, { "об/мин", "" }, { "Мбит/с ↓", "↓" }, { "Мбит/с ↑", "↑" }, { "°C", "°" }, { "в Windows", "Win" }, { "Вт предел", "Вт макс" } };

        static string Swap(string s, string[,] table)
        {
            for (int i = 0; i < table.GetLength(0); i++) if (table[i, 0] == s) return table[i, 1];
            return s;
        }

        public static Color SchemeColor(int scheme) { return SchemeColors[scheme]; }
        static Color Faded(int scheme) { Color c = SchemeColors[scheme]; return Color.FromArgb(c.R * 3 / 4, c.G * 3 / 4, c.B * 3 / 4); }
        static Color Label(string group, int scheme)
        {
            int g = Array.IndexOf(Groups, group);
            return scheme == DeckScheme ? g < 0 ? DeckFps : DeckColors[g] : scheme != 0 ? Faded(scheme) : g < 0 ? Ui.Accent : GroupColors[g];
        }
        static Color Drawn(bool bars, int scheme) { return scheme == DeckScheme ? bars ? DeckColors[2] : DeckLine : scheme != 0 ? SchemeColors[scheme] : bars ? Ui.Cool : Ui.Good; }
        static Color Divider(int scheme) { return scheme == DeckScheme ? DeckBar : scheme == 0 ? Ui.Faint : Faded(scheme); }

        static string Name(string group, MonitorPreset s) 
        {
            int g = Array.IndexOf(Groups, group);
            return g < 0 ? group : (s.English || Lang.English ? DeckGroups : s.Compact ? ShortGroups : Groups)[g];   // группу модуля пишем как есть
        }
        static string Unit(MetricText p, MonitorPreset s) { return s.English || Lang.English ? Swap(p.Unit, DeckUnits) : s.Compact ? Swap(p.Unit, ShortUnits) : p.Unit; }
        static string Value(MetricText p, MonitorPreset s) { return Part(s.English || Lang.English ? p.Latin : p.Value, s); }
        static string Part(string v, MonitorPreset s) { return s.Totals ? v : v.Split('/')[0]; }

        class Cell { public MonitorItem Item, Api; public MetricText T; public string Label, Value, Unit; }

        // Показатели одного места по строкам: что подписать, какие единицы, что спрятать.
        static List<List<Cell>> Cells(MonitorPreset s, string corner, Sample now)
        {
            List<List<Cell>> rows = new List<List<Cell>>();
            List<List<MonitorItem>> items = s.Rows(corner);
            // Как в MangoHud: графический API стоит вместо подписи FPS.
            MonitorItem api = null, fps = null;
            int count = 0;
            foreach (List<MonitorItem> r in items) foreach (MonitorItem i in r) { count++; if (i.Id == "api") api = i; if (i.Id == "fps") fps = i; }
            string engine = "FPS";
            bool merged = s.FpsLabel && api != null && fps != null && !fps.Bare;
            if (merged && now.Api != null) engine = now.Api;
            foreach (List<MonitorItem> r in items)
            {
                List<Cell> row = new List<Cell>();
                string before = null;
                foreach (MonitorItem i in r)
                {
                    if (i == api && (merged || now.Api == null)) continue;   // null: API ещё неизвестен
                    Cell c = new Cell();
                    c.Item = i; c.T = Metric.Find(i.Id).Text(now);
                    bool frames = c.T.Unit.StartsWith("FPS");
                    string key = c.T.Group != "" ? c.T.Group : s.FpsLabel && (frames || c.T.Unit == "мс") ? "fps" : c.T.Drawn ? before : null;
                    if (key != null && key != before && !i.Bare && !(count == 1 && key == "fps"))
                    {
                        c.Label = key == "fps" ? engine : Name(key, s);
                        if (key == "fps" && merged) c.Api = api;
                    }
                    before = key;
                    c.Value = Value(c.T, s);
                    c.Unit = !frames ? Unit(c.T, s) : i.Bare ? "" : s.FpsLabel ? Swap(c.T.Unit, DeckUnits) : c.T.Unit;
                    row.Add(c);
                }
                if (row.Count > 0) rows.Add(row);
            }
            return rows;
        }

        // По блоку на каждое занятое место. note стоит в общем месте. screen: сколько места есть на экране.
        public static List<Block> Blocks(MonitorPreset s, Sample now, string note, Color noteColor, Size screen)
        {
            List<Block> l = new List<Block>();
            Dictionary<Block, List<List<Cell>>> cells = new Dictionary<Block, List<List<Cell>>>();
            foreach (string corner in MonitorPreset.Corners)
            {
                Block b = new Block();
                b.Corner = corner; b.Square = s.Square; b.Percent = s.Size;
                List<List<Cell>> rows = cells[b] = now == null ? new List<List<Cell>>() : Cells(s, corner, now);
                string n = corner == s.Corner ? note : "";
                if (rows.Count == 0 && n.Length == 0) continue;
                Lay(b, rows, n, noteColor, s);
                l.Add(b);
            }
            foreach (Block b in l) Fit(b, cells[b], b.Corner == s.Corner ? note : "", noteColor, s, new Size(Room(b, l, screen.Width), screen.Height));
            return l;
        }

        // Ширина для блока, чтобы соседи по верхнему или нижнему краю не наехали друг на друга.
        static int Room(Block b, List<Block> all, int width)
        {
            string edge = b.Corner.Split('-')[0];
            List<Block> near = all.FindAll(delegate(Block o) { return o.Corner.Split('-')[0] == edge; });
            Block middle = near.Find(delegate(Block o) { return o.Corner == edge; });
            int total = 0, side = 0;
            foreach (Block o in near) { total += o.Size.Width; if (o != middle) side = Math.Max(side, o.Size.Width); }
            if (near.Count < 2 || (middle == null ? total : middle.Size.Width + 2 * side) <= width) return width;
            return width / (middle != null ? 3 : near.Count);
        }

        // Строки не переносятся: если не помещаются, весь блок мельчает.
        static void Fit(Block b, List<List<Cell>> rows, string note, Color noteColor, MonitorPreset s, Size room)
        {
            while ((b.Size.Width > room.Width || b.Size.Height > room.Height) && b.Percent > 20)
            {
                double k = Math.Min((double)room.Width / b.Size.Width, (double)room.Height / b.Size.Height);
                b.Percent = Math.Max(20, Math.Min(b.Percent - 2, (int)(b.Percent * k / 2) * 2));
                Lay(b, rows, note, noteColor, s);
            }
        }

        static void Lay(Block b, List<List<Cell>> rows, string note, Color noteColor, MonitorPreset s)
        {
            List<Piece> pieces = b.Pieces;
            pieces.Clear(); b.Rows.Clear();
            int percent = b.Percent, scheme = s.Colors;
            Func<float, int> px = delegate(float n) { return Ui.Px(n * percent / 100f); };
            bool tight = s.Compact;
            Font big = Face(s.Font, true, 20 * percent / 100f), small = Face(s.Font, false, 13 * percent / 100f), tag = s.BigLabels ? big : Face(s.Font, true, 13 * percent / 100f);
            int pad = px(tight ? 7 : 12), line = px(tight ? 23 : 29), top = px(tight ? 2 : 4), after = px(tight ? 5 : 9), near = px(tight ? 2 : 3), gap = px(tight ? 7 : 13);
            Func<Cell, int> label = delegate(Cell c) { return c.Label == null ? 0 : Ui.Width(c.Label, tag) + after; };
            Func<Cell, int> unit = delegate(Cell c) { return c.Unit == "" || c.T.Drawn ? 0 : near + Ui.Width(c.Unit, small); };
            // Запас под длинные числа, чтобы соседи не дёргались.
            Func<Cell, int> room = delegate(Cell c)
            {
                if (c.T.Drawn) return px(c.T.Bars ? (tight ? 5 : 7) * Math.Max(4, c.T.Graph == null ? 16 : c.T.Graph.Length) : tight ? 110 : 165);
                return Math.Max(Ui.Width(Part(c.T.Widest, s), big), Ui.Width(c.Value, big));
            };
            int labels = 0;
            List<int> widths = new List<int>();
            Func<List<Cell>, bool> solo = delegate(List<Cell> r) { return r.Count == 1 && r[0].T.Drawn; };   // график на всю ширину
            if (rows.Count > 1) foreach (List<Cell> r in rows) if (!solo(r) || r[0].Label != null) labels = Math.Max(labels, label(r[0]));
            if (s.Deck)
                foreach (List<Cell> r in rows)
                    for (int i = 0; i < r.Count && !solo(r); i++)
                    {
                        if (widths.Count == i) widths.Add(0);
                        widths[i] = Math.Max(widths[i], (i == 0 ? 0 : label(r[i])) + room(r[i]) + unit(r[i]));
                    }
            int y = top, x = pad, wide = 0;
            foreach (List<Cell> r in rows)
            {
                if (y > top || pieces.Count > 0) y += line;
                x = pad;
                for (int i = 0; i < r.Count; i++)
                {
                    Cell c = r[i];
                    int lead = label(c), w = room(c), u = unit(c);
                    if (i > 0)
                    {
                        x += gap;
                        if (s.Lines && c.Label != null) { Add(pieces, x - gap / 2, y + px(5), Math.Max(1, px(1.5f)), line - px(10), "", small, Divider(scheme)).Solid = true; x += gap / 2; }
                    }
                    if (c.Label != null) Add(pieces, x, y, lead, line, c.Label, tag, Label(c.T.Group, scheme)).Item = c.Api ?? c.Item;
                    int cell = s.Deck && !solo(r) ? widths[i] : (i == 0 ? 0 : lead) + w + u;
                    if (i == 0) { x += solo(r) && c.Label == null ? 0 : rows.Count > 1 ? labels : lead; lead = 0; }
                    Color own = MonitorLook.Paints[c.Item.Color];
                    if (c.T.Drawn)
                    {
                        Piece d = Add(pieces, x + lead, y + px(4), cell - lead, line - px(8), "", small, own != Color.Empty ? own : Drawn(c.T.Bars, scheme));
                        d.Graph = c.T.Graph ?? new double[0]; d.Bars = c.T.Bars; d.Item = c.Item;
                    }
                    else
                    {
                        int v = Ui.Width(c.Value, big), at = s.Deck ? x + cell - u - v : x + lead;   // в колонках числа прижаты вправо
                        Add(pieces, at, y, v, line, c.Value, big, c.T.Hot ? Ui.Hot : own != Color.Empty ? own : SchemeColors[scheme]).Item = c.Item;
                        if (u > 0) Add(pieces, at + v + near, y + px(2), u - near, line, c.Unit, small, scheme == 0 ? Color.FromArgb(178, 186, 202) : SchemeColors[scheme]).Item = c.Item;
                    }
                    x += cell;
                    wide = Math.Max(wide, x);
                }
                b.Rows.Add(new Rectangle(0, y, 0, line));
            }
            if (note.Length > 0)
            {
                Font f = Face(s.Font, true, 16 * percent / 100f);
                int w = Ui.Width(note, f) + px(2);
                if (rows.Count > 0) x += gap;
                Add(pieces, x, y, w, line, note, f, noteColor);
                wide = Math.Max(wide, x + w);
            }
            foreach (Piece p in pieces) if (p.Graph != null && rows.Exists(delegate(List<Cell> r) { return solo(r) && r[0].Item == p.Item; })) p.Box.Width = Math.Max(p.Box.Width, wide - p.Box.X);
            b.Size = new Size(wide + pad, y + line + top);
            for (int i = 0; i < b.Rows.Count; i++) b.Rows[i] = new Rectangle(0, b.Rows[i].Y, b.Size.Width, line);
        }

        // Те же показатели для RTSS: он понимает цвет и размер, но не графики и не кириллицу.
        public static string Tagged(MonitorPreset s, Sample now, string note)
        {
            StringBuilder t = new StringBuilder();
            if (s.Size != 100) t.Append("<S=" + s.Size + ">");
            Func<Color, string> color = delegate(Color c) { return "<C=" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2") + ">"; };
            bool any = false;
            foreach (string corner in MonitorPreset.Corners)
                foreach (List<MonitorItem> row in s.Rows(corner))
                {
                    string before = null;
                    foreach (MonitorItem i in row)
                    {
                        MetricText p = Metric.Find(i.Id).Text(now);
                        if (p.Drawn || (i.Id == "api" && now.Api == null)) continue;
                        int g = Array.IndexOf(Groups, p.Group);
                        string name = g >= 0 ? DeckGroups[g] : i.Id == "api" ? "API" : i.Id == "clock" ? "TIME" : "FPS";
                        if (name != before)
                        {
                            t.Append(before != null ? "   " : any ? "\n" : "");
                            t.Append(color(Label(p.Group, s.Colors)) + name);
                        }
                        before = name; any = true;
                        string unit = Swap(p.Unit, DeckUnits).Replace("°C", "C").Replace("↓", " down").Replace("↑", " up");
                        t.Append(color(p.Hot ? Ui.Hot : Paints[i.Color] != Color.Empty ? Paints[i.Color] : SchemeColors[s.Colors]) + " " + Part(p.Latin, s).Replace("–", "-") + (unit == "Win" ? " " : "") + unit);
                    }
                }
            if (note != "") t.Append((any ? "   " : "") + "<C=FFFFFF>" + note);
            return t.Append("<C>" + (s.Size != 100 ? "<S>" : "")).ToString();
        }

        static Piece Add(List<Piece> l, int x, int y, int w, int h, string s, Font f, Color c)
        {
            Piece p = new Piece();
            p.Box = new Rectangle(x, y, w, h); p.Text = s; p.Font = f; p.Color = c;
            l.Add(p);
            return p;
        }

        // Рисуем через GDI+, потому что обычный вывод текста Windows не знает о прозрачности.
        public static void Paint(Graphics g, Block b, Point at, int back)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            Ui.Fill(g, new RectangleF(at.X, at.Y, b.Size.Width, b.Size.Height), b.Square ? 0 : 14, Color.FromArgb(back * 255 / 100, b.Square ? DeckFill : Ui.Card), Color.Empty);
            using (StringFormat f = new StringFormat(StringFormat.GenericTypographic))
            {
                f.FormatFlags &= ~StringFormatFlags.LineLimit;   // иначе строка выше своей клетки не рисуется совсем
                f.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                f.LineAlignment = StringAlignment.Center;
                foreach (Piece p in b.Pieces)
                {
                    Rectangle r = p.Box;
                    r.Offset(at);
                    int d = Math.Max(1, Ui.Px(1));
                    // На прозрачном фоне светлый текст теряется в игре, поэтому добавляем тень.
                    if (back < 75 && !p.Solid) { Rectangle dark = r; dark.Offset(d, d); One(g, p, dark, Color.FromArgb(200, 0, 0, 0), f); }
                    One(g, p, r, p.Color, f);
                }
            }
        }

        static void One(Graphics g, Piece p, Rectangle r, Color c, StringFormat f)
        {
            if (p.Solid) { using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r); return; }
            if (p.Graph == null) { using (SolidBrush b = new SolidBrush(c)) g.DrawString(Ui.T(p.Text), p.Font, b, r, f); return; }
            int n = p.Graph.Length;
            if (p.Bars)
            {
                float w = (float)r.Width / Math.Max(4, n);
                using (SolidBrush b = new SolidBrush(c)) using (SolidBrush empty = new SolidBrush(Color.FromArgb(c.A / 5, c)))
                    for (int i = 0; i < n; i++)
                    {
                        float h = Math.Max(1, (float)(r.Height * p.Graph[i] / 100));
                        g.FillRectangle(empty, r.X + i * w, r.Y, w * 0.7f, r.Height);
                        g.FillRectangle(b, r.X + i * w, r.Bottom - h, w * 0.7f, h);
                    }
                return;
            }
            using (Pen line = new Pen(Color.FromArgb(c.A / 4, c))) g.DrawLine(line, r.X, r.Bottom, r.Right, r.Bottom);
            if (n < 2) return;
            // Ровная линия означает плавность, пик означает рывок. Верх: втрое дольше обычного кадра.
            double[] sorted = (double[])p.Graph.Clone();
            Array.Sort(sorted);
            double top = Math.Max(1, sorted[n / 2] * 3);
            PointF[] l = new PointF[n];
            for (int i = 0; i < n; i++) l[i] = new PointF(r.X + (float)i * r.Width / (n - 1), r.Bottom - (float)(r.Height * Math.Min(1, p.Graph[i] / top)));
            using (Pen pen = new Pen(c, Math.Max(1, Ui.K * 1.2f))) { pen.LineJoin = LineJoin.Round; g.DrawLines(pen, l); }
        }
    }
}
