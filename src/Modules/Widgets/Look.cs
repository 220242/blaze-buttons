// Что написано на виджете и как он нарисован. Без окон, чтобы проверять отдельно.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Text;

namespace BlazeButtons.Widgets
{
    class Row
    {
        public string Id, Label = "", Value = "", Unit = "";
        public bool Hot, On, Press;
        public double[] Graph;         // линия, а если Bars, столбики от 0 до 100
        public double Top = double.NaN;   // верх графика, если он известен
        public bool Bars;
        public double Fill = double.NaN;  // полоска от 0 до 1
        public Rectangle Box;          // где нарисована, для нажатия
        public string Lack;            // чего не хватает, чтобы вместо прочерка было число

        public string Mark()
        {
            StringBuilder b = new StringBuilder(Label + "|" + Value + "|" + Unit + "|" + Hot + On + Press + Fill);
            if (Graph != null) foreach (double v in Graph) b.Append(v.ToString("0.0")).Append(';');
            return b.ToString();
        }
    }

    // Какие данные даёт только другой модуль. Программа модулям этого не сообщает, поэтому список свой.
    static class Lacks
    {
        const string Power = "Нужен модуль «Мощность» для Blaze 7";

        // null: всё на месте или модуль тут ни при чём. value: что показатель пишет сейчас, null: показателя нет.
        public static string Of(string id, string value, IPower power, bool modes)
        {
            if (value == null) return id.StartsWith("rog.") ? "Нужен модуль «ROG Strix»" : id.StartsWith("battery.") ? "Нужен модуль «Батарея»" : "Нужен модуль, который сейчас не работает";
            if (value != "–") return null;
            if (id == "conmode") return modes ? null : "Нужен модуль «Кнопки» или «ROG Strix»";   // модуль есть: режим станет известен, когда его переключат
            if (id != "cputemp" && id != "cpuw" && id != "limit") return null;
            if (power == null) return Power;
            try { return power.Problem(); }
            catch (Exception) { return null; }   // ошибку чужого модуля покажет его страница
        }
    }

    // Собирает строки виджета из датчиков и Windows.
    class Feed
    {
        public const int Long = 90;    // точек графика, по одной в секунду
        readonly IHost host;
        readonly ISensors sensors;
        readonly Dictionary<string, List<double>> past = new Dictionary<string, List<double>>();
        internal static Func<DateTime> Clock = delegate { return DateTime.Now; };

        public Feed(IHost h) { host = h; sensors = h.Find<ISensors>(); }

        public IList<Metric> Metrics() { return sensors.All; }

        // Раз в секунду: датчики включены, только пока их кто-то показывает.
        public void Want(List<string> ids)
        {
            sensors.Need(this, ids.ToArray());
            List<string> old = new List<string>(past.Keys);
            foreach (string k in old) if (!ids.Contains(k)) past.Remove(k);
            Sample s = sensors.Now;
            foreach (string id in ids)
            {
                Metric m = Metric.Find(id);
                if (m == null || m.Drawn) continue;
                List<double> l;
                if (!past.TryGetValue(id, out l)) past[id] = l = new List<double>();
                double total, v = Number(m.Text(s).Value, out total);
                if (double.IsNaN(v)) continue;
                l.Add(v);
                if (l.Count > Long) l.RemoveAt(0);
            }
        }

        // «12.4» или «3.1/8». NaN: числа нет. total: сколько всего, если написано.
        public static double Number(string s, out double total)
        {
            total = double.NaN;
            if (s == null) return double.NaN;
            int i = s.IndexOf('/');
            double v;
            if (i > 0 && double.TryParse(s.Substring(i + 1), NumberStyles.Float, CultureInfo.CurrentCulture, out v)) total = v;
            return double.TryParse(i > 0 ? s.Substring(0, i) : s, NumberStyles.Float, CultureInfo.CurrentCulture, out v) ? v : double.NaN;
        }

        public static string[] Split(string id) { int i = id.IndexOf('|'); return i < 0 ? new string[] { id, "" } : new string[] { id.Substring(0, i), id.Substring(i + 1) }; }

        // Всё, что можно показать на таком виджете. Для выбора и для Items = null.
        public List<Row> Choices(DeskWidget w)
        {
            List<Row> l = new List<Row>();
            if (w.Kind == "data") foreach (Metric m in Metrics()) { MetricText t = m.Text(sensors.Now); Row r = One(m.Id, m.Title, t.Value + " " + Ui.T(t.Unit)); r.Lack = Lack(m.Id); l.Add(r); }
            else if (w.Kind == "plans") foreach (PowerPlan p in Plans.List()) l.Add(One(p.Id, p.Name, ""));
            else if (w.Kind == "modes") foreach (PowerPlan p in WindowsModes.All) l.Add(One(p.Id, p.Name, ""));
            else if (w.Kind == "clock") { l.Add(One("time", "Время", "")); l.Add(One("seconds", "Секунды", "")); l.Add(One("week", "День недели", "")); l.Add(One("date", "Дата", "")); }
            else if (w.Kind == "disks") foreach (Drive d in Drives.Now()) l.Add(One(d.Name, d.Name, ""));
            else foreach (ActionItem a in host.Actions()) if (a.Type != "plan") l.Add(One(a.Type + "|" + a.Value, a.Title, ""));
            return l;
        }

        public string Lack(string id)
        {
            Metric m = Array.Find(Metric.All, delegate(Metric x) { return x.Id == id; });   // Find даёт заглушку, если модуль выключен
            return Lacks.Of(id, m == null ? null : m.Text(sensors.Now).Value, host.Find<IPower>(), host.Buttons.Count > 0 || Array.Exists(Metric.All, delegate(Metric x) { return x.Id.StartsWith("rog."); }));
        }

        static Row One(string id, string label, string value) { Row r = new Row(); r.Id = id; r.Label = label; r.Value = value; return r; }

        public List<string> Shown(DeskWidget w)
        {
            if (w.Items != null) return w.Items;
            if (w.Kind == "clock") return new List<string> { "time", "week", "date" };
            return w.Kind == "data" || w.Kind == "actions" ? new List<string>() : Choices(w).ConvertAll<string>(delegate(Row r) { return r.Id; });
        }

        public List<Row> Rows(DeskWidget w)
        {
            List<Row> l = new List<Row>();
            List<string> ids = Shown(w);
            if (w.Kind == "data")
            {
                foreach (string id in ids) { Metric m = Metric.Find(id); if (m != null) l.Add(Data(m, w.Style)); }
                // Причина прочерка строкой внизу, одна на все показатели, которым нужен тот же модуль.
                List<string> why = new List<string>();
                foreach (string id in ids) { string t = Lack(id); if (t != null && !why.Contains(t)) why.Add(t); }
                foreach (string t in why) l.Add(One("", t, ""));
            }
            else if (w.Kind == "clock") Time(l, ids);
            else if (w.Kind == "disks")
            {
                foreach (Drive d in Drives.Now())
                {
                    if (!ids.Contains(d.Name)) continue;
                    Row r = One(d.Name, d.Name, Space(d.Free));
                    r.Unit = "свободно из " + Space(d.Total); r.Fill = 1 - d.Free / d.Total; r.Hot = d.Free < d.Total * 0.05;
                    l.Add(r);
                }
            }
            else
            {
                string on = w.Kind == "plans" ? Plans.Active() : w.Kind == "modes" ? WindowsModes.Read() : null;
                List<Row> all = w.Kind == "actions" ? null : Choices(w);
                foreach (string id in ids)
                {
                    Row r = all == null ? null : all.Find(delegate(Row x) { return x.Id == id; });
                    if (all != null && r == null) continue;   // план удалили
                    if (r == null) { string[] a = Split(id); r = One(id, host.ActionName(a[0], a[1]), ""); }
                    r.Press = true; r.On = on != null && id == on;
                    l.Add(r);
                }
                string held = w.Kind == "modes" ? WindowsModes.Held() : null;
                if (held != null) l.Add(One("", "Сейчас действует: " + held, ""));
            }
            if (l.Count == 0) l.Add(One("", w.Kind == "disks" && w.Items == null ? "Читаю диски…" : "Ничего не выбрано", ""));
            return l;
        }

        static string Space(double gb) { return gb >= 1000 ? (gb / 1024).ToString("0.0") + " ТБ" : gb.ToString("0") + " ГБ"; }

        Row Data(Metric m, int style)
        {
            Sample s = sensors.Now;
            MetricText t = m.Text(s);
            Row r = One(m.Id, m.Title, t.Value);
            r.Unit = t.Unit; r.Hot = t.Hot;
            if (m.Id == "left") { r.Unit = ""; r.Value = Left(s.Minutes, style == 0); }
            if (m.Drawn) { r.Graph = t.Graph; r.Bars = t.Bars; }
            else if (style == 2)
            {
                double total;
                Number(t.Value, out total);
                List<double> l;
                r.Graph = past.TryGetValue(m.Id, out l) ? l.ToArray() : new double[0];
                r.Top = t.Unit == "%" ? 100 : total;
            }
            return r;
        }

        // Без названия рядом («крупно») срок пишем словами, иначе непонятно, до чего он.
        internal static string Left(double m, bool alone)
        {
            if (double.IsNaN(m) || Math.Abs(m) >= 6000) return "–";
            int n = (int)Math.Abs(m);
            string t = (n < 60 ? "" : n / 60 + " ч ") + n % 60 + " мин";
            return !alone ? t : m < 0 ? "Осталось " + t : "До полной " + t;
        }

        static void Time(List<Row> l, List<string> ids)
        {
            DateTime now = Clock();
            string lang = Ui.T("Даты на языке ru-RU");   // перевод кончается на en-US
            CultureInfo c = new CultureInfo(lang.Substring(lang.Length - 5));
            bool sec = ids.Contains("seconds");
            if (ids.Contains("time") || sec) l.Add(One("time", now.ToString(sec ? "HH:mm:ss" : "HH:mm"), ""));
            List<string> day = new List<string>();
            if (ids.Contains("week")) day.Add(now.ToString("dddd", c));
            if (ids.Contains("date")) day.Add(now.ToString(c.Name == "ru-RU" ? "d MMMM" : "MMMM d", c));
            if (day.Count > 0) l.Add(One("date", string.Join(", ", day.ToArray()), ""));
        }
    }

    static class Painter
    {
        public static readonly Color[] Colors = { Color.White, Color.FromArgb(176, 186, 204), Ui.Cool, Ui.Good, Color.FromArgb(178, 235, 80), Ui.Warn, Ui.Accent, Color.FromArgb(205, 165, 255), Color.FromArgb(20, 22, 28) };
        public static readonly string[] ColorNames = { "Белый", "Серый", "Голубой", "Зелёный", "Салатовый", "Жёлтый", "Красный", "Фиолетовый", "Чёрный, для светлых обоев" };
        const int Dark = 8;
        static readonly Bitmap blank = new Bitmap(1, 1);

        public static Size Measure(DeskWidget w, List<Row> rows)
        {
            using (Graphics g = Graphics.FromImage(blank)) return Lay(g, w, rows, 0, false);
        }

        // width: общая ширина не меньше этой, чтобы виджет не дрожал вместе с числами. Рисует от точки 0, 0 и запоминает Row.Box.
        public static Size Paint(Graphics g, DeskWidget w, List<Row> rows, Size size, bool frame)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;   // ClearType на прозрачном фоне даёт цветную кайму
            // Нажатие проходит сквозь полностью прозрачные точки, поэтому у нажимаемых виджетов фон есть всегда.
            int a = Math.Max(w.Back * 255 / 100, w.Clicks || frame ? 2 : 0);
            Ui.Fill(g, new RectangleF(0, 0, size.Width, size.Height), 14, Color.FromArgb(a, w.Color == Dark ? Color.White : Ui.Back), frame ? Ui.Accent : Color.Empty);
            return Lay(g, w, rows, size.Width, true);
        }

        sealed class Pens : IDisposable
        {
            public readonly Graphics G;
            public readonly StringFormat F = new StringFormat(StringFormat.GenericTypographic);
            readonly float k;
            readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();
            readonly bool shadow;
            public Pens(Graphics g, float scale, bool s)
            {
                G = g; k = scale; shadow = s;
                F.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces;
                F.LineAlignment = StringAlignment.Center;
            }
            public Font Font(int size, bool bold)
            {
                Font f;
                int key = bold ? -size : size;
                if (!fonts.TryGetValue(key, out f)) fonts[key] = f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size * k, FontStyle.Regular, GraphicsUnit.Pixel);
                return f;
            }
            public float Wide(string s, int size, bool bold) { return s == "" ? 0 : G.MeasureString(Ui.T(s), Font(size, bold), 100000, F).Width; }
            public void Text(string s, int size, bool bold, Color c, float x, float y, float h)
            {
                if (s == "") return;
                RectangleF r = new RectangleF(x, y, 10000, h);
                if (shadow) { RectangleF d = r; d.Offset(Math.Max(1, k), Math.Max(1, k)); using (SolidBrush b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) G.DrawString(Ui.T(s), Font(size, bold), b, d, F); }
                using (SolidBrush b = new SolidBrush(c)) G.DrawString(Ui.T(s), Font(size, bold), b, r, F);
            }
            public void Dispose() { foreach (Font f in fonts.Values) f.Dispose(); F.Dispose(); }
        }

        static Size Lay(Graphics g, DeskWidget w, List<Row> rows, int width, bool draw)
        {
            float k = Ui.K * w.Size / 100f, pad = 14 * k, y = pad, need = 0;
            Color main = Colors[w.Color], dim = Color.FromArgb(180, main);
            using (Pens p = new Pens(g, k, w.Back < 60 && w.Color != Dark))
            {
                float right = width - pad, inner = right - pad;
                if (!string.IsNullOrEmpty(w.Name))
                {
                    if (draw) p.Text(w.Name, 13, true, dim, pad, y, 20 * k);
                    need = p.Wide(w.Name, 13, true); y += 26 * k;
                }
                foreach (Row r in rows)
                {
                    Color c = r.Hot ? Ui.Hot : main;
                    float top = y, wide;
                    if (r.Id == "") { wide = p.Wide(r.Label, 14, false); if (draw) p.Text(r.Label, 14, false, dim, pad, y, 24 * k); y += 24 * k; }
                    else if (w.Kind == "clock")
                    {
                        int size = r.Id == "time" ? 46 : 16;
                        wide = p.Wide(r.Label, size, r.Id == "time");
                        if (draw) p.Text(r.Label, size, r.Id == "time", r.Id == "time" ? main : dim, pad, y, size * 1.25f * k);
                        y += size * 1.35f * k;
                    }
                    else if (r.Press)
                    {
                        float h = 44 * k, dot = 9 * k;
                        wide = p.Wide(r.Label, 16, true) + 46 * k;
                        if (draw)
                        {
                            RectangleF box = new RectangleF(pad, y, inner, h - 4 * k);
                            Color fill = r.On ? Color.FromArgb(70, Ui.Good) : Color.FromArgb(w.Kind == "actions" ? 34 : 12, main);
                            using (GraphicsPath path = Ui.Round(box, 10 * k)) using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                            Color mark = r.On ? Ui.Good : dim;
                            float dy = y + (h - 4 * k - dot) / 2, dx = pad + 12 * k;
                            if (r.On || w.Kind == "actions") using (SolidBrush b = new SolidBrush(mark)) g.FillEllipse(b, dx, dy, dot, dot);
                            else using (Pen n = new Pen(mark, 1.5f * k)) g.DrawEllipse(n, dx, dy, dot, dot);
                            p.Text(r.Label, 16, true, main, pad + 32 * k, y, h - 4 * k);
                        }
                        y += h;
                    }
                    else if (w.Kind == "disks")
                    {
                        string tail = " " + r.Unit;
                        wide = p.Wide(r.Label, 16, true) + 24 * k + p.Wide(r.Value, 16, true) + p.Wide(Ui.T(tail), 14, false);
                        if (draw)
                        {
                            float tw = p.Wide(tail, 14, false);
                            p.Text(r.Label, 16, true, main, pad, y, 24 * k);
                            p.Text(r.Value, 16, true, c, right - tw - p.Wide(r.Value, 16, true), y, 24 * k); p.Text(tail, 14, false, dim, right - tw, y, 24 * k);
                            Bar(g, new RectangleF(pad, y + 28 * k, inner, 6 * k), r.Fill, r.Hot ? Ui.Hot : Ui.Cool, main);
                        }
                        y += 44 * k;
                    }
                    else if (w.Style == 0)
                    {
                        if (r.Bars) { wide = 170 * k; if (draw) Bars(g, new RectangleF(pad, y + 3 * k, inner, 26 * k), r.Graph, c); y += 34 * k; }
                        else
                        {
                            bool words = r.Unit == "" && r.Value.Length > 8;
                            int size = words ? 19 : 28;
                            float vw = p.Wide(r.Value + (r.Unit == "" ? "" : " "), size, false);
                            wide = vw + p.Wide(r.Unit, size, false);
                            if (draw) { p.Text(r.Value, size, false, c, pad, y, size * 1.25f * k); p.Text(r.Unit, size, false, c, pad + vw, y, size * 1.25f * k); }
                            y += size * 1.3f * k;
                        }
                    }
                    else
                    {
                        string tail = r.Unit == "" ? "" : " " + Ui.T(r.Unit);
                        float tw = p.Wide(tail, 14, false), vw = r.Bars ? 0 : p.Wide(r.Value, 17, true);
                        wide = p.Wide(r.Label, 14, false) + 24 * k + vw + tw;
                        if (draw) { p.Text(r.Label, 14, false, dim, pad, y, 26 * k); if (!r.Bars) p.Text(r.Value, 17, true, c, right - tw - vw, y, 26 * k); p.Text(r.Bars ? "" : tail, 14, false, dim, right - tw, y, 26 * k); }
                        y += 27 * k;
                        if (r.Bars) { if (draw) Bars(g, new RectangleF(pad, y, inner, 26 * k), r.Graph, c); y += 34 * k; }
                        else if (w.Style == 2) { if (draw) Line(g, new RectangleF(pad, y, inner, 30 * k), r.Graph, r.Top, r.Hot ? Ui.Hot : Ui.Cool, main, k); y += 40 * k; }
                    }
                    need = Math.Max(need, wide);
                    r.Box = Rectangle.Round(new RectangleF(pad, top, Math.Max(inner, wide), y - top));
                }
            }
            return new Size((int)Math.Ceiling(need + 2 * pad), (int)Math.Ceiling(y + pad - 4 * k));
        }

        static void Bar(Graphics g, RectangleF r, double part, Color c, Color main)
        {
            using (GraphicsPath p = Ui.Round(r, r.Height / 2)) using (SolidBrush b = new SolidBrush(Color.FromArgb(50, main))) g.FillPath(b, p);
            float w = (float)(r.Width * Math.Max(0, Math.Min(1, part)));
            if (w > r.Height) using (GraphicsPath p = Ui.Round(new RectangleF(r.X, r.Y, w, r.Height), r.Height / 2)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        static void Bars(Graphics g, RectangleF r, double[] v, Color c)
        {
            if (v == null || v.Length == 0) return;
            float w = r.Width / v.Length;
            using (SolidBrush b = new SolidBrush(c)) using (SolidBrush empty = new SolidBrush(Color.FromArgb(45, c)))
                for (int i = 0; i < v.Length; i++)
                {
                    float h = Math.Max(1, (float)(r.Height * Math.Min(100, v[i]) / 100));
                    g.FillRectangle(empty, r.X + i * w, r.Y, w * 0.72f, r.Height);
                    g.FillRectangle(b, r.X + i * w, r.Bottom - h, w * 0.72f, h);
                }
        }

        // Новые точки справа. Пределы: от 0 до известного верха, иначе по самим числам.
        internal static double[] Range(double[] v, double top)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (double x in v) { lo = Math.Min(lo, x); hi = Math.Max(hi, x); }
            if (!double.IsNaN(top)) return new double[] { 0, Math.Max(top, hi) };
            double room = Math.Max(Math.Max(1, Math.Abs(hi) * 0.1), hi - lo) * 0.15;
            return new double[] { lo - room, hi + room };
        }

        static void Line(Graphics g, RectangleF r, double[] v, double top, Color c, Color main, float k)
        {
            using (Pen n = new Pen(Color.FromArgb(50, main), Math.Max(1, k))) g.DrawLine(n, r.X, r.Bottom, r.Right, r.Bottom);
            if (v == null || v.Length < 2) return;
            double[] range = Range(v, top);
            PointF[] l = new PointF[v.Length + 2];
            for (int i = 0; i < v.Length; i++) l[i] = new PointF(r.Right - (v.Length - 1 - i) * r.Width / (Feed.Long - 1), r.Bottom - (float)((v[i] - range[0]) / (range[1] - range[0])) * r.Height);
            l[v.Length] = new PointF(r.Right, r.Bottom); l[v.Length + 1] = new PointF(l[0].X, r.Bottom);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(50, c))) g.FillPolygon(b, l);
            Array.Resize(ref l, v.Length);
            using (Pen n = new Pen(c, 1.8f * k)) { n.LineJoin = LineJoin.Round; g.DrawLines(n, l); }
        }
    }
}
