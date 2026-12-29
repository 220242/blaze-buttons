// Пресеты оверлея: показатели, строки, места и вид. Без окон, чтобы проверять отдельно.
using System;
using System.Collections.Generic;

namespace BlazeButtons
{
    // Показатель в пресете. Порядок внутри строки такой же, как в списке.
    public class MonitorItem
    {
        public string Id { get; set; }
        public bool On { get; set; }
        public string Corner { get; set; }   // своё место на экране, null: вместе со всем оверлеем
        public int Row { get; set; }         // строка в этом месте, сверху вниз
        public int Color { get; set; }       // номер из MonitorLook.Paints, 0: как у всех
        public bool Bare { get; set; }       // без подписи
        public MonitorItem Copy() { return (MonitorItem)MemberwiseClone(); }
    }

    public class MonitorPreset
    {
        public string Name { get; set; }
        public bool InCycle { get; set; }    // участвует ли в переключении кнопкой
        public string Corner { get; set; }
        public List<MonitorItem> Items { get; set; }   // все показатели, и выключенные тоже
        public int Size { get; set; }        // размер в процентах
        public int? Back { get; set; }       // непрозрачность фона в процентах
        public int Colors { get; set; }      // номер из MonitorLook.Schemes
        public string Font { get; set; }     // одно из MonitorLook.Fonts
        public bool Compact { get; set; }
        public bool Deck { get; set; }       // числа ровными колонками, как на Steam Deck
        public bool FpsLabel { get; set; }   // подпись FPS слева, вместо неё DX12 или Vulkan
        public bool BigLabels { get; set; }  // подписи того же размера, что числа
        public bool English { get; set; }    // подписи и единицы по-английски
        public bool Lines { get; set; }      // черта между группами
        public bool Totals { get; set; }     // память «занято/всего»
        public bool Square { get; set; }     // чёрный прямоугольник вместо скруглённой карточки
        public int Format { get; set; }      // Now, или меньше у настроек прежних версий
        // Только для чтения настроек прежних версий.
        public int? Layout { get; set; }     // 3.6: 0 в одну строку, 1 с переносом, 2 столбиком
        public int Style { get; set; }       // до 3.6: 0 свой, 1-4 уровни Steam Deck, 5 их вид со своими показателями
        public bool Column { get; set; }
        public int? DeckBack { get; set; }

        const int Now = 4;
        public const int MinSize = 40, MaxSize = 200;
        public static readonly string[] Corners = { "top-left", "top", "top-right", "bottom-left", "bottom", "bottom-right" };
        public static readonly string[] CornerNames = { "Слева сверху", "По центру сверху", "Справа сверху", "Слева снизу", "По центру снизу", "Справа снизу" };

        public virtual void Repair()
        {
            int rows = -1;   // на сколько строк разложить, -1: уже разложено
            if (Format < Now) rows = Upgrade();
            if (string.IsNullOrEmpty(Name)) Name = TemplateNames[0];
            if (Array.IndexOf(Corners, Corner) < 0) Corner = "top-left";
            Size = Size == 0 ? 100 : Math.Max(MinSize, Math.Min(MaxSize, Size));
            Back = Math.Max(0, Math.Min(100, Back ?? 85));
            if (Array.IndexOf(MonitorLook.Fonts, Font) < 0) Font = MonitorLook.Fonts[0];
            if (Colors < 0 || Colors >= MonitorLook.Schemes.Length) Colors = 0;
            bool fresh = Items == null || Items.Count == 0;
            if (fresh) Items = new List<MonitorItem>();
            List<string> seen = new List<string>();
            Items.RemoveAll(delegate(MonitorItem i)
            {
                if (i == null || Metric.Find(i.Id) == null || seen.Contains(i.Id)) return true;
                seen.Add(i.Id);
                if (Array.IndexOf(Corners, i.Corner) < 0) i.Corner = null;
                if (i.Color < 0 || i.Color >= MonitorLook.Paints.Length) i.Color = 0;
                return false;
            });
            // Показатель из новой версии встаёт за своим соседом. Сам он включается только в новом пресете.
            int at = 0;
            foreach (Metric m in Metric.All)
            {
                if (!seen.Contains(m.Id)) { MonitorItem i = new MonitorItem(); i.Id = m.Id; i.On = m.Default && fresh; Items.Insert(at, i); }
                at = Items.FindIndex(delegate(MonitorItem i) { return i.Id == m.Id; }) + 1;
            }
            if (rows >= 0) Arrange(rows);
            Tidy();
        }

        // ---------- готовые наборы ----------

        public static readonly string[] Templates = { "Свой набор", "Одна строка", "Steam Deck 1: FPS", "Steam Deck 2: строка", "Steam Deck 3: подробно", "Steam Deck 4: всё" };
        static readonly string[] TemplateNames = { "Свой", "Строка", "Deck 1", "Deck 2", "Deck 3", "Deck 4" };
        const int FirstDeck = 2;
        static readonly string[][] Sets = { null,
            new string[] { "fps", "gpuload", "gputemp", "cpuload", "cputemp", "cpuw", "vram", "ram", "battery", "left", "clock" },
            new string[] { "fps" },
            new string[] { "gpuload", "gpuw", "cpuload", "cpuw", "vram", "ram", "battery", "batteryw", "left", "fps", "graph" },
            new string[] { "gpuload", "gputemp", "gpumhz", "gpuw", "cpuload", "cputemp", "cpumhz", "cpuw", "vram", "vrammhz", "ram", "battery", "batteryw", "left", "fps", "api", "frame", "graph" },
            new string[] { "gpuload", "gputemp", "gpumhz", "gpuw", "cpuload", "cputemp", "cpumhz", "cpuw", "cores", "vram", "vrammhz", "shared", "ram", "fan", "diskload", "diskmb", "netdown", "netup", "battery", "batteryw", "left", "clock", "fps", "api", "frame", "low", "graph" } };
        static readonly int[] SetRows = { 2, 1, 1, 1, 0, 0 };   // 0: каждая группа на своей строке

        // Заменяет всё, кроме имени и участия в цикле кнопки.
        public void Fill(int template)
        {
            bool deck = template >= FirstDeck;
            Corner = Font = null; Compact = false; Size = 100; Colors = 0; Back = deck ? 50 : 85;
            Items = null;
            if (Sets[template] != null) Pick(Sets[template]);
            Look(deck);
            Format = Now;
            Repair();
            Arrange(SetRows[template]);
        }

        public static MonitorPreset From(int template)
        {
            MonitorPreset p = new MonitorPreset();
            p.InCycle = true; p.Name = TemplateNames[template];
            p.Fill(template);
            return p;
        }

        void Look(bool deck)
        {
            Deck = FpsLabel = BigLabels = English = Lines = Square = deck;
            Totals = !deck;
            if (deck && Colors == 0) Colors = MonitorLook.DeckScheme;
        }

        void Pick(string[] ids)
        {
            Items = new List<MonitorItem>();
            foreach (string id in ids) { MonitorItem i = new MonitorItem(); i.Id = id; i.On = true; Items.Add(i); }
            foreach (Metric m in Metric.All) if (Array.IndexOf(ids, m.Id) < 0) { MonitorItem i = new MonitorItem(); i.Id = m.Id; Items.Add(i); }
        }

        // Настройки прежних версий. Возвращает, на сколько строк разложить показатели.
        int Upgrade()
        {
            int rows;
            if (Layout == null)
            {
                bool level = Style > 0 && Style < 5;
                if (string.IsNullOrEmpty(Name)) Name = TemplateNames[level ? Style + 1 : 0];
                if (level) Pick(Sets[Style + 1]);
                rows = level ? SetRows[Style + 1] : Column ? 0 : 2;
                if (Style > 0) Back = DeckBack ?? 50;
                Look(Style > 0);
            }
            else { rows = Layout == 0 ? 1 : Layout == 1 ? 2 : 0; FpsLabel = Deck; if (rows == 1 && Items != null) foreach (MonitorItem i in Items) if (i != null) i.Corner = null; }
            Layout = null; Style = 0; Column = false; DeckBack = null;
            Format = Now;
            return rows;
        }

        // ---------- строки и места ----------

        public string Where(MonitorItem i) { return i.Corner ?? Corner; }
        public bool Shows(params string[] ids) { return Items.Exists(delegate(MonitorItem i) { return i.On && Array.IndexOf(ids, i.Id) >= 0; }); }
        // Модуль может добавить показатель, когда настройки уже прочитаны, поэтому запись для него заводится при первом обращении.
        public MonitorItem Item(string id)
        {
            MonitorItem found = Items.Find(delegate(MonitorItem i) { return i.Id == id; });
            if (found == null) { found = new MonitorItem(); found.Id = id; Items.Add(found); }
            return found;
        }

        // Включённые показатели этого места по строкам.
        public List<List<MonitorItem>> Rows(string corner)
        {
            SortedDictionary<int, List<MonitorItem>> rows = new SortedDictionary<int, List<MonitorItem>>();
            foreach (MonitorItem i in Items)
            {
                if (!i.On || Where(i) != corner) continue;
                List<MonitorItem> r;
                if (!rows.TryGetValue(i.Row, out r)) rows[i.Row] = r = new List<MonitorItem>();
                r.Add(i);
            }
            return new List<List<MonitorItem>>(rows.Values);
        }

        // Строки нумеруются подряд, пустых не бывает.
        void Tidy()
        {
            foreach (string c in Corners)
            {
                List<List<MonitorItem>> rows = Rows(c);
                for (int r = 0; r < rows.Count; r++) foreach (MonitorItem i in rows[r]) i.Row = r;
            }
        }

        // Раскладывает общее место на столько строк; 0: каждая группа на своей.
        public void Arrange(int count)
        {
            List<List<MonitorItem>> runs = new List<List<MonitorItem>>();
            string group = null;
            double total = 0;
            foreach (List<MonitorItem> row in Rows(Corner))
                foreach (MonitorItem i in row)
                {
                    Metric m = Metric.Find(i.Id);
                    string g = m.Drawn ? m.Id : m.Group;   // графику в столбике нужна своя строка
                    if (count > 0) g = m.Group;
                    if (g != group || (count == 0 && runs[runs.Count - 1].Count == 5)) runs.Add(new List<MonitorItem>());
                    group = g;
                    runs[runs.Count - 1].Add(i);
                    total += m.Weight;
                }
            double before = 0;
            for (int r = 0; r < runs.Count; r++)
            {
                double w = 0;
                foreach (MonitorItem i in runs[r]) w += Metric.Find(i.Id).Weight;
                int row = count == 0 ? r : Math.Min(count - 1, (int)((before + w / 2) / total * count));
                before += w;
                foreach (MonitorItem i in runs[r]) i.Row = row;
            }
            Tidy();
        }

        // Ставит показатель в строку row на место index; fresh: в новую строку перед row.
        public void Put(MonitorItem item, string corner, int row, int index, bool fresh)
        {
            item.On = false;   // чтобы не считать его самого
            List<List<MonitorItem>> rows = Rows(corner);
            row = Math.Max(0, Math.Min(row, fresh ? rows.Count : rows.Count - 1));
            item.On = true;
            item.Corner = corner == Corner ? null : corner;
            if (fresh || rows.Count == 0)
            {
                for (int r = 0; r < rows.Count; r++) foreach (MonitorItem i in rows[r]) i.Row = r < row ? r : r + 1;
                item.Row = Math.Max(0, row);
            }
            else
            {
                List<MonitorItem> to = rows[row];
                Items.Remove(item);
                item.Row = to[0].Row;
                if (index < to.Count) Items.Insert(Items.IndexOf(to[Math.Max(0, index)]), item);
                else Items.Insert(Items.IndexOf(to[to.Count - 1]) + 1, item);
            }
            Tidy();
        }

        // Включённый встаёт к своей группе, а если её нет, то в конец. Если у каждой группы своя строка, получает новую.
        public void Toggle(MonitorItem item)
        {
            if (item.On) { item.On = false; Tidy(); return; }
            string g = Metric.Find(item.Id).Group;
            List<List<MonitorItem>> rows = Rows(Corner);
            for (int r = 0; r < rows.Count; r++)
            {
                int last = rows[r].FindLastIndex(delegate(MonitorItem i) { return Metric.Find(i.Id).Group == g; });
                if (last >= 0) { Put(item, Corner, r, last + 1, false); return; }
            }
            bool own = rows.Count > 1 && rows.TrueForAll(delegate(List<MonitorItem> r) { return r.TrueForAll(delegate(MonitorItem i) { return Metric.Find(i.Id).Group == Metric.Find(r[0].Id).Group; }); });
            Put(item, Corner, own ? rows.Count : rows.Count - 1, 999, own || rows.Count == 0);
        }

        // Шаг стрелкой. false: дальше некуда.
        public bool Step(MonitorItem item, int dx, int dy)
        {
            string c = Where(item);
            List<List<MonitorItem>> rows = Rows(c);
            int r = rows.FindIndex(delegate(List<MonitorItem> l) { return l.Contains(item); });
            if (r < 0) return false;
            int at = rows[r].IndexOf(item);
            if (dx != 0)
            {
                if (at + dx < 0 || at + dx >= rows[r].Count) return false;
                Put(item, c, r, at + dx, false);
                return true;
            }
            int to = r + dy;
            bool alone = rows[r].Count == 1;
            if (to >= 0 && to < rows.Count)
            {
                int index = Math.Min(at, rows[to].Count);
                // Когда показатель в строке один, строка исчезает, и номера ниже неё сдвигаются.
                Put(item, c, alone && dy > 0 ? to - 1 : to, index, false);
                return true;
            }
            if (alone) return false;
            Put(item, c, dy < 0 ? 0 : rows.Count, 0, true);
            return true;
        }

        public bool Scattered { get { return Items.Exists(delegate(MonitorItem i) { return i.On && i.Corner != null && i.Corner != Corner; }); } }

        // Собирает показатели со своих мест в общее, новыми строками снизу.
        public void Gather()
        {
            foreach (string c in Corners)
            {
                if (c == Corner) continue;
                int n = Rows(Corner).Count;
                foreach (List<MonitorItem> row in Rows(c)) { foreach (MonitorItem i in row) { i.Corner = null; i.Row = n; } n++; }
            }
            foreach (MonitorItem i in Items) i.Corner = null;
            Tidy();
        }

        // Переносит общее место. Те, кто уже стоит там отдельно, присоединяются снизу.
        public void Place(string corner)
        {
            int n = Rows(Corner).Count;
            foreach (List<MonitorItem> row in Rows(corner)) { if (corner == Corner) return; foreach (MonitorItem i in row) { i.Corner = null; i.Row = n; } n++; }
            Corner = corner;
            foreach (MonitorItem i in Items) if (i.Corner == corner) i.Corner = null;
            Tidy();
        }

        public void CopyTo(MonitorPreset p)
        {
            p.Name = Name; p.InCycle = InCycle; p.Corner = Corner; p.Items = Items; p.Size = Size; p.Back = Back; p.Colors = Colors; p.Font = Font;
            p.Compact = Compact; p.Deck = Deck; p.FpsLabel = FpsLabel; p.BigLabels = BigLabels; p.English = English; p.Lines = Lines; p.Totals = Totals; p.Square = Square;
            p.Format = Format; p.Layout = Layout; p.Style = Style; p.Column = Column; p.DeckBack = DeckBack;
        }

        // Отдельная копия, у которой и список показателей свой.
        public MonitorPreset Snapshot()
        {
            MonitorPreset p = new MonitorPreset();
            CopyTo(p);
            p.Items = Items.ConvertAll(delegate(MonitorItem i) { return i.Copy(); });
            return p;
        }
    }

    // Свои поля наследника это действующий пресет, остальные ждут в списке. Запись о действующем в списке обновляется при переключении.
    public class MonitorSettings : MonitorPreset
    {
        public const int Most = 10;
        public bool On { get; set; }
        public int Output { get; set; }      // номер из Outputs, общий для всех пресетов
        public static readonly string[] Outputs = { "Сам выбирает", "Окно поверх игры", "Через RTSS" };
        public int Current { get; set; }
        public List<MonitorPreset> Presets { get; set; }

        public override void Repair()
        {
            base.Repair();
            if (Output < 0 || Output >= Outputs.Length) Output = 0;
            if (Presets != null) Presets.RemoveAll(delegate(MonitorPreset p) { return p == null; });
            if (Presets == null || Presets.Count == 0)
            {
                // Первый пресет: то, что было настроено раньше.
                Presets = new List<MonitorPreset>();
                Current = 0; InCycle = true;
                Presets.Add(new MonitorPreset());
                for (int i = 1; i < Templates.Length; i++) { MonitorPreset p = From(i); p.InCycle = i < Templates.Length - 1; Presets.Add(p); }
            }
            if (Current < 0 || Current >= Presets.Count) Current = 0;
            CopyTo(Presets[Current]);
            foreach (MonitorPreset p in Presets) p.Repair();
            Presets[Current].CopyTo(this);
        }

        public void Select(int n)
        {
            CopyTo(Presets[Current]);
            Current = n;
            Presets[n].CopyTo(this);
        }

        public MonitorPreset Preset(int n) { return n == Current ? this : Presets[n]; }

        // Новый пресет сразу становится действующим.
        public void Add(MonitorPreset p) { Presets.Add(p); Select(Presets.Count - 1); }

        public void Remove(int n)
        {
            if (Presets.Count < 2) return;
            int stay = n == Current ? n == 0 ? 1 : n - 1 : Current;
            Select(stay);
            Presets.RemoveAt(n);
            Current = stay > n ? stay - 1 : stay;
        }

        // Один цикл на кнопке: показать первый пресет, перебрать остальные, убрать.
        public void Step()
        {
            for (int n = On ? Current + 1 : 0; n < Presets.Count; n++)
                if (Preset(n).InCycle) { Select(n); On = true; return; }
            On = !On;   // пресеты кончились или ни один не отмечен
        }
    }
}
