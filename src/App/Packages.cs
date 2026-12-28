// Страница «Модули»: одна таблица установленного и доступного по репозиториям. Действия сначала намечают,
// потом применяют все разом с перезапуском программы. Так же устроены пакеты в RouterOS от MikroTik.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace BlazeButtons
{
    enum Plan { None, Get, On, Off, Remove }

    // Модуль в таблице: стоит на диске, есть в репозитории или и то и другое.
    class ModuleRow
    {
        public ModuleFile File;      // null: не скачан
        public CatalogItem Item;     // null: в репозиториях его нет, например свой файл из папки
        public string Can = "";      // ответ ModuleLoader.Can
        public Plan Plan;
        public bool Picked, Skipped;

        public string Name { get { return File != null ? File.Name : Item.name; } }
        public string About { get { return File != null && !Gets ? File.About : Item.about; } }
        public string Device { get { return File != null ? File.Device : Item.device; } }
        public string Id { get { return (Item == null || Item.Source == null ? "" : Item.Source) + "|" + (File != null ? File.File : Item.file).ToLowerInvariant(); } }
        public string Risk { get { return AntiCheat.Of(About); } }

        public bool Gets { get { return Item != null && (Can == "Установить" || Can == "Обновить"); } }
        public bool Newer { get { return Can == "Обновить"; } }
        bool Works { get { return File != null && !File.Gone && File.Hash != null; } }
        bool WillWork { get { return Plan == Plan.On || Plan == Plan.Get || (Plan != Plan.Off && Works && File.Want); } }
        public bool May(Plan p)
        {
            return p == Plan.Get ? Gets && Plan != Plan.Get : p == Plan.On ? Works && !WillWork : p == Plan.Off ? Works && WillWork
                : p == Plan.Remove ? File != null && !File.Gone && Plan != Plan.Remove : Plan != Plan.None;
        }

        // Выключить намеченное к включению значит просто ничего не делать.
        public void Set(Plan p) { Plan = (p == Plan.On && File.Want) || (p == Plan.Off && !File.Want) ? Plan.None : p; }

        public string State(out Color c)
        {
            c = Ui.Warn;
            if (Plan == Plan.Get) return Newer ? "намечено: обновить" : "намечено: скачать";
            if (Plan == Plan.On) return "намечено: включить";
            if (Plan == Plan.Off) return "намечено: выключить";
            if (Plan == Plan.Remove) return "намечено: удалить";
            if (File != null)
            {
                if (File.Gone) return "удалён, ждёт перезапуска";
                if (File.Problem != "") return "не работает";
                if (File.Changed) return "файл изменился, выключен";
                if (File.Want != File.Running || (File.Fresh && File.Want)) return "ждёт перезапуска";
            }
            c = Ui.Dim;
            if (Can == "Не подходит") return "нужна новая программа";
            if (Can == "Имя занято") return "имя занято";
            if (File == null) return "доступен";
            if (Newer && !Skipped) { c = Ui.Good; return "есть новая версия"; }
            if (!File.Want) return "выключен";
            c = Ui.Text;
            return Newer ? "работает, версия пропущена" : "работает";
        }
    }

    class ModuleGroup { public string Title, Sub; public List<ModuleRow> Rows = new List<ModuleRow>(); }

    // Все модули по репозиториям и намеченные действия, без окон.
    class ModuleBook
    {
        public readonly ModuleLoader Loader;
        public readonly List<string> Sources;
        public List<CatalogItem> Others = new List<CatalogItem>();   // сторонние, после проверки
        public List<ModuleGroup> Groups = new List<ModuleGroup>();

        public ModuleBook(ModuleLoader l, List<string> sources) { Loader = l; Sources = sources; Fill(); }

        public List<ModuleRow> Rows { get { List<ModuleRow> r = new List<ModuleRow>(); foreach (ModuleGroup g in Groups) r.AddRange(g.Rows); return r; } }
        public List<ModuleRow> Picked { get { return Rows.FindAll(delegate(ModuleRow r) { return r.Picked; }); } }
        public List<ModuleRow> Planned { get { return Rows.FindAll(delegate(ModuleRow r) { return r.Plan != Plan.None; }); } }
        public int Newer { get { return Rows.FindAll(delegate(ModuleRow r) { return r.Newer && !r.Skipped; }).Count; } }
        public int Free { get { return Rows.FindAll(delegate(ModuleRow r) { return r.Can == "Установить"; }).Count; } }
        public bool Waits { get { return Loader.Files.Exists(delegate(ModuleFile f) { return f.Gone || (f.Problem == "" && (f.Want != f.Running || (f.Fresh && f.Want))); }); } }

        // Отмеченное и намеченное переживает новый список.
        public void Fill()
        {
            List<ModuleRow> was = Rows;
            List<ModuleFile> left = new List<ModuleFile>(Loader.Files);
            Groups = new List<ModuleGroup>();
            List<CatalogItem> own = Loader.Latest.Count > 0 ? Loader.Latest : ModuleLoader.OwnItems();
            Add(Updates.Repo, "репозиторий программы", own, left, true);
            Add("Сторонние модули", "из каталога программы", Others.FindAll(delegate(CatalogItem i) { return i.Source == null; }), left, false);
            foreach (string s in Sources) { string repo = s; Add(repo, "сторонний репозиторий", Others.FindAll(delegate(CatalogItem i) { return i.Source == repo; }), left, true); }
            ModuleGroup mine = new ModuleGroup();
            mine.Title = "Из папки modules"; mine.Sub = "в репозиториях не найдены";
            foreach (ModuleFile f in left) { ModuleRow r = new ModuleRow(); r.File = f; mine.Rows.Add(r); }
            if (mine.Rows.Count > 0) Groups.Add(mine);
            foreach (ModuleRow r in Rows)
            {
                ModuleRow old = was.Find(delegate(ModuleRow o) { return o.Id == r.Id; });
                if (old == null) continue;
                r.Picked = old.Picked;
                if (old.Plan != Plan.None && r.May(old.Plan)) r.Plan = old.Plan;
            }
        }

        void Add(string title, string sub, List<CatalogItem> items, List<ModuleFile> left, bool always)
        {
            ModuleGroup g = new ModuleGroup();
            g.Title = title; g.Sub = sub;
            foreach (CatalogItem i in items)
            {
                string can = Loader.Can(i);
                if (can == "Встроен") continue;
                ModuleRow r = new ModuleRow();
                r.Item = i; r.Can = can; r.Skipped = Loader.Skips(i);
                if (can != "Имя занято") r.File = left.Find(delegate(ModuleFile f) { return string.Equals(f.File, i.file, StringComparison.OrdinalIgnoreCase); });
                if (r.File != null) left.Remove(r.File);
                g.Rows.Add(r);
            }
            if (g.Rows.Count == 0 && !always) return;
            if (g.Rows.Count == 0) g.Sub += ", нажмите «Проверить обновления»";
            Groups.Add(g);
        }

        // Скачиваем всё намеченное до первого изменения: если что-то не скачалось, не меняется ничего.
        public Dictionary<ModuleRow, byte[]> Load(List<ModuleRow> plan)
        {
            Dictionary<ModuleRow, byte[]> got = new Dictionary<ModuleRow, byte[]>();
            foreach (ModuleRow r in plan)
                if (r.Plan == Plan.Get)
                    try { got[r] = Updates.Module(r.Item); }
                    catch (UserException e) { throw new UserException("«" + r.Name + "»: " + e.Message); }
            return got;
        }

        // Возвращает, что не вышло.
        public List<string> Apply(List<ModuleRow> plan, Dictionary<ModuleRow, byte[]> got)
        {
            List<string> bad = new List<string>();
            foreach (ModuleRow r in plan)
                try
                {
                    if (r.Plan == Plan.Get) Loader.Install(r.Item, got[r]);
                    else if (r.Plan == Plan.Remove) Loader.Remove(r.File.File);
                    else Loader.Choose(r.File, r.Plan == Plan.On);
                    r.Plan = Plan.None;
                }
                catch (Exception e)
                {
                    if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                    bad.Add("«" + r.Name + "»: " + e.Message);
                }
            return bad;
        }
    }

    class ModulesView : ScrollView
    {
        public ModuleBook Book;
        static readonly float[] Parts = { 0.46f, 0.12f, 0.14f, 0.28f };
        static readonly string[] Heads = { "Модуль", "Стоит", "Доступна", "Состояние" };
        const int Head = 34, Title = 46;
        static int High(ModuleRow r) { return Ui.Px(r.Risk == "" ? 60 : 82); }

        public override int Need(int width)
        {
            int y = Ui.Px(Head);
            foreach (ModuleGroup g in Book.Groups) { y += Ui.Px(Title); foreach (ModuleRow r in g.Rows) y += High(r); }
            return y;
        }

        public ModuleRow At(Point p)
        {
            int y = Ui.Px(Head);
            foreach (ModuleGroup g in Book.Groups)
            {
                y += Ui.Px(Title);
                foreach (ModuleRow r in g.Rows) { if (p.Y >= y && p.Y < y + High(r)) return r; y += High(r); }
            }
            return null;
        }

        protected override void Draw(Graphics g)
        {
            int left = Ui.Px(64), y = Ui.Px(Head), all = Width - left;
            float x = left;
            for (int i = 0; i < Heads.Length; i++) { Ui.Draw(g, Heads[i], Ui.Font(14, false), new Rectangle((int)x, 0, (int)(Parts[i] * all), y), Ui.Dim, Ui.Left); x += Parts[i] * all; }
            foreach (ModuleGroup k in Book.Groups)
            {
                int w = Ui.Width(k.Title, Ui.Font(16, true)) + Ui.Px(12);
                Ui.Draw(g, k.Title, Ui.Font(16, true), new Rectangle(Ui.Px(4), y + Ui.Px(8), w, Ui.Px(34)), Ui.Text, Ui.Left);
                Ui.Draw(g, k.Sub, Ui.Font(14, false), new Rectangle(Ui.Px(4) + w, y + Ui.Px(9), Width - w - Ui.Px(8), Ui.Px(34)), Ui.Dim, Ui.Left);
                y += Ui.Px(Title);
                foreach (ModuleRow r in k.Rows) { Row(g, r, y, High(r), left, all); y += High(r); }
            }
        }

        void Row(Graphics g, ModuleRow r, int y, int high, int left, int all)
        {
            int h = high - Ui.Px(6), box = Ui.Px(28);
            Ui.Fill(g, new RectangleF(0, y, Width, h), 12, r.Picked ? Ui.Raised : Ui.Card, Color.Empty);
            Rectangle b = new Rectangle(Ui.Px(18), y + (h - box) / 2, box, box);
            Ui.Fill(g, b, 8, r.Picked ? Ui.Accent : Ui.Back, r.Picked ? Color.Empty : Ui.Faint);
            if (r.Picked)
                using (Pen p = new Pen(Color.White, Ui.Px(3)))
                {
                    p.StartCap = p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[] { new PointF(b.X + box * 0.27f, b.Y + box * 0.52f), new PointF(b.X + box * 0.43f, b.Y + box * 0.68f), new PointF(b.X + box * 0.74f, b.Y + box * 0.34f) });
                }
            Color c;
            string state = r.State(out c);
            bool here = r.File != null && !r.File.Gone;
            int x = left, w = (int)(Parts[0] * all), top = y + Ui.Px(6);
            Ui.Draw(g, r.Name, Ui.Font(17, true), new Rectangle(x, top, w - Ui.Px(12), Ui.Px(24)), here && r.File.Want ? Ui.Text : Ui.Dim, Ui.Left);
            Ui.Draw(g, r.File != null && r.File.Problem != "" ? r.File.Problem : Machine.About(r.Device, AntiCheat.Rest(r.About)), Ui.Font(13, false), new Rectangle(x, top + Ui.Px(22), w - Ui.Px(12), Ui.Px(20)), r.File != null && r.File.Problem != "" ? Ui.Warn : Ui.Dim, Ui.Left);
            if (r.Risk != "") AntiCheat.Draw(g, r.About, x, top + Ui.Px(43), Width - x - Ui.Px(16));
            int line = Ui.Px(r.Risk == "" ? 54 : 48);
            x += w; w = (int)(Parts[1] * all);
            Ui.Draw(g, here ? r.File.Version : "–", Ui.Font(15, false), new Rectangle(x, y, w, line), here ? Ui.Text : Ui.Faint, Ui.Left);
            x += w; w = (int)(Parts[2] * all);
            Ui.Draw(g, r.Item == null || !r.Gets && here ? "–" : r.Item.version, Ui.Font(15, false), new Rectangle(x, y, w, line), r.Newer && !r.Skipped ? Ui.Good : r.Gets ? Ui.Text : Ui.Faint, Ui.Left);
            x += w;
            Ui.Draw(g, state, Ui.Font(15, false), new Rectangle(x, y, Width - x - Ui.Px(12), line), c, Ui.Left);
        }
    }

    class ModulesPage : Page
    {
        const string Tip = "Отметьте модули и выберите действие внизу. Меняется всё разом, кнопкой «Применить».";
        readonly ModuleBook book;
        readonly ModuleLoader loader;
        readonly ModulesView view = new ModulesView();
        readonly ScrollBox box;
        readonly Btn check, repos, apply, get, on, off, remove, undo, more;
        readonly Action save, start;
        readonly Func<bool> online;
        bool busy, asked;

        public ModulesPage(ModuleLoader l, List<string> sources, Action saved, Action restart, Func<bool> auto) : base("Модули")
        {
            loader = l; save = saved; start = restart; online = auto;
            view.Book = book = new ModuleBook(l, sources);
            box = new ScrollBox(view);
            box.Tapped += delegate(Point p) { ModuleRow r = view.At(p); if (r != null && !busy) { r.Picked = !r.Picked; Fresh(); } };
            check = new Btn("Проверить обновления", Look.Normal, Check);
            repos = new Btn("Репозитории", Look.Normal, Repos);
            apply = new Btn("Применить", Look.Primary, Apply);
            get = new Btn("Скачать", Look.Normal, delegate { Mark(Plan.Get); });
            on = new Btn("Включить", Look.Normal, delegate { Mark(Plan.On); });
            off = new Btn("Выключить", Look.Normal, delegate { Mark(Plan.Off); });
            remove = new Btn("Удалить", Look.Normal, delegate { Mark(Plan.Remove); });
            undo = new Btn("Отменить", Look.Normal, delegate { Mark(Plan.None); });
            more = new Btn("Подробнее", Look.Quiet, More);
            Controls.AddRange(new Control[] { box, check, repos, apply, get, on, off, remove, undo, more });
            Fresh();
            Say(Tip, Ui.Dim);
        }

        // Список изменился: что-то поставили, намечено другое или пришли новые версии.
        public void Fresh()
        {
            book.Fill();
            List<ModuleRow> picked = book.Picked;
            Func<Plan, bool> any = delegate(Plan p) { return !busy && picked.Exists(delegate(ModuleRow r) { return r.May(p); }); };
            get.Enabled = any(Plan.Get); on.Enabled = any(Plan.On); off.Enabled = any(Plan.Off); remove.Enabled = any(Plan.Remove); undo.Enabled = any(Plan.None);
            more.Enabled = !busy && picked.Count == 1;
            get.Text = picked.Exists(delegate(ModuleRow r) { return r.Newer; }) && !picked.Exists(delegate(ModuleRow r) { return r.Can == "Установить"; }) ? "Обновить" : "Скачать";
            int n = book.Planned.Count;
            apply.Text = n > 0 ? "Применить: " + n : book.Waits ? "Перезапустить" : "Применить";
            apply.Enabled = !busy && (n > 0 || book.Waits);
            check.Enabled = repos.Enabled = !busy;
            foreach (Btn b in new Btn[] { get, apply }) b.Invalidate();
            box.Fit(); PerformLayout();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && !asked && online()) Check();   // один раз за запуск, если проверка не выключена
        }

        Form Main { get { return FindForm(); } }

        // Что спросить до загрузки или включения: чужой автор, чужое устройство, античиты.
        bool Agree(ModuleRow r, Plan p)
        {
            bool own = p == Plan.Get ? r.Item.Official : r.File.Own;
            if (!own && !(p == Plan.Get && r.File != null && r.File.Want)
                && Sheet.Pick(Main, "«" + r.Name + "» не из этой программы. Он сможет всё, что и она." + (r.Item == null ? "" : " Автор: " + (string.IsNullOrEmpty(r.Item.author) ? "не указан" : r.Item.author) + (r.Item.Source == null ? "" : ", репозиторий " + r.Item.Source) + "."), new string[] { "Доверяю", "Отмена" }, 1) != 0) return false;
            string about = p == Plan.Get ? r.Item.about : r.File.About;
            return Machine.Agree(Main, r.Name, r.Device) && (AntiCheat.Of(about) == loader.Known(r.Item != null ? r.Item.file : r.File.File) || AntiCheat.Agree(Main, r.Name, about));
        }

        void Mark(Plan p)
        {
            foreach (ModuleRow r in book.Picked)
            {
                if (!r.May(p)) continue;
                if ((p == Plan.Get || (p == Plan.On && !r.File.Want)) && !Agree(r, p)) continue;
                r.Set(p); r.Picked = false;
            }
            Fresh();
            int n = book.Planned.Count;
            Say(n == 0 ? Tip : "Намечено действий: " + n + ". Пока ничего не изменилось, нажмите «Применить».", n == 0 ? Ui.Dim : Ui.Warn);
        }

        static string Words(List<ModuleRow> plan)
        {
            List<string> parts = new List<string>();
            string[] verbs = { "обновить", "скачать", "включить", "выключить", "удалить" };
            for (int v = 0; v < verbs.Length; v++)
            {
                List<ModuleRow> l = plan.FindAll(delegate(ModuleRow r) { return v == (r.Plan == Plan.Get ? (r.Newer ? 0 : 1) : (int)r.Plan); });
                if (l.Count > 0) parts.Add(verbs[v] + " " + string.Join(", ", l.ConvertAll(delegate(ModuleRow r) { return "«" + r.Name + "»"; }).ToArray()));
            }
            return string.Join("; ", parts.ToArray());
        }

        void Apply()
        {
            List<ModuleRow> plan = book.Planned;
            if (plan.Count == 0) { start(); return; }
            string s = Words(plan);
            if (Sheet.Pick(Main, char.ToUpper(s[0]) + s.Substring(1) + "? Программа перезапустится, настройки модулей останутся.", new string[] { "Применить", "Не сейчас" }, 0) != 0) return;
            Say("Загружаю…", Ui.Warn);
            Work(delegate
            {
                Dictionary<ModuleRow, byte[]> got = book.Load(plan);
                return delegate
                {
                    List<string> bad = book.Apply(plan, got);
                    save(); Fresh();
                    if (bad.Count == 0) { start(); return; }
                    Log.Write("ОШИБКА", "Модули: " + string.Join("; ", bad.ToArray()));
                    Say("Применилось не всё. " + string.Join("; ", bad.ToArray()), Ui.Warn);
                };
            }, "Ничего не изменилось");
        }

        // Сбой одного репозитория не мешает остальным.
        void Check()
        {
            asked = true;
            string[] from = book.Sources.ToArray();
            Say("Проверяю обновления…", Ui.Warn);
            Work(delegate
            {
                List<CatalogItem> got = new List<CatalogItem>(), own = null;
                List<string> bad = new List<string>();
                try { own = Updates.Modules(); }
                catch (UserException e) { bad.Add(Updates.Repo + ": " + e.Message); }
                for (int n = -1; n < from.Length; n++)
                    try { got.AddRange(Updates.Catalog(n < 0 ? null : from[n])); }
                    catch (UserException e) { bad.Add((n < 0 ? "сторонние модули" : from[n]) + ": " + e.Message); }
                return delegate
                {
                    if (own != null) loader.Latest = own;
                    book.Others = got;
                    Fresh();
                    if (bad.Count == 0) Say("Проверено в " + DateTime.Now.ToString("HH:mm") + ". " + (book.Newer == 0 ? "Новых версий нет" : "Новых версий: " + book.Newer) + (book.Free == 0 ? "" : ", можно скачать: " + book.Free) + ".", book.Newer > 0 ? Ui.Good : Ui.Dim);
                    else { Log.Write("ОШИБКА", "Репозитории: " + string.Join("; ", bad.ToArray())); Say("Проверено не всё. " + string.Join("; ", bad.ToArray()) + ".", Ui.Warn); }
                };
            }, "Не получилось");
        }

        void More()
        {
            ModuleRow r = book.Picked[0];
            List<string> names = new List<string>();
            if (r.Item != null) names.Add(r.Item.Official ? "История изменений" : "Открыть страницу модуля");
            if (r.Newer) names.Add(r.Skipped ? "Снова предлагать эту версию" : "Пропустить эту версию");
            string title = "«" + r.Name + "»" + (r.File == null ? "" : ", стоит " + r.File.Version) + (r.Gets ? ", доступна " + r.Item.version : "") + "\n" + AntiCheat.Rest(r.About)
                + (r.Risk == "" ? "" : "\nАнтичит: " + r.Risk) + (r.Item == null || string.IsNullOrEmpty(r.Item.changes) ? "" : "\nВ версии " + r.Item.version + ":\n" + r.Item.changes);
            if (names.Count == 0) names.Add("Открыть папку modules");
            int n = Sheet.Pick(Main, title, names, -1);
            if (n < 0) return;
            if (r.Item == null) Folder();
            else if (n == 1) { loader.Skip(r.Item, !r.Skipped); save(); Fresh(); Say(r.Skipped ? "Версия снова предлагается." : "О версии " + r.Item.version + " больше не напомню, следующую предложу.", Ui.Good); }
            else if (Updates.Trusted(r.Item.page)) using (Process.Start(r.Item.page)) { }
            else Say("У модуля нет своей страницы.", Ui.Warn);
        }

        void Folder() { Directory.CreateDirectory(loader.Folder); using (Process.Start(loader.Folder)) { } }

        void Repos()
        {
            List<string> sources = book.Sources, names = new List<string>(sources);
            names.Insert(0, Updates.Repo + " (программа)");
            names.Add("Добавить репозиторий…");
            names.Add("Открыть папку modules");
            int n = Sheet.Pick(Main, "Репозитории модулей", names, -1) - 1;
            if (n < -1) return;
            if (n == -1) { using (Process.Start("https://github.com/" + Updates.Repo + "/tree/modules")) { } return; }
            if (n == sources.Count + 1) { Folder(); return; }
            if (n < sources.Count)
            {
                string r = sources[n];
                int k = Sheet.Pick(Main, r, new string[] { "Открыть страницу", "Убрать из списка" }, -1);
                if (k == 0) using (Process.Start("https://github.com/" + r)) { }
                if (k != 1) return;
                sources.Remove(r); save(); Fresh();
                Say(r + " убран. Скачанные из него модули остались, удалить их можно здесь же.", Ui.Dim);
                return;
            }
            string s = Sheet.Ask(Main, "Репозиторий: владелец/проект", "", 200);
            if (string.IsNullOrEmpty(s)) return;
            string repo = Updates.RepoName(s);
            if (repo == null) { Say("Это не похоже на репозиторий GitHub. Пример: имя/проект.", Ui.Warn); return; }
            if (string.Equals(repo, Updates.Repo, StringComparison.OrdinalIgnoreCase) || sources.Exists(delegate(string x) { return string.Equals(x, repo, StringComparison.OrdinalIgnoreCase); })) { Say(repo + " уже в списке.", Ui.Dim); return; }
            if (Sheet.Pick(Main, "Модули из " + repo + " смогут всё, что и сама программа", new string[] { "Доверяю, добавить", "Отмена" }, 1) != 0) return;
            Say("Загружаю список " + repo + "…", Ui.Warn);
            Work(delegate
            {
                List<CatalogItem> l;
                try { l = Updates.Catalog(repo); }
                catch (UserException e) { throw new UserException(repo + ": " + (e.Message.Contains("ничего не выложено") ? "нет файла catalog.json" : e.Message)); }
                return delegate { sources.Add(repo); book.Others.AddRange(l); save(); Fresh(); Say(repo + " добавлен, модулей в нём: " + l.Count + ".", Ui.Good); };
            }, "Не получилось");
        }

        // Загрузка в своём потоке, итог в потоке окна.
        void Work(Func<Action> load, string failed)
        {
            if (busy) return;
            busy = true; Fresh();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Action then;
                try { then = load(); }
                catch (Exception e)
                {
                    Log.Write("ОШИБКА", "Модули: " + (e is UserException ? e.Message : e.ToString()));
                    then = delegate { Say(failed + ". " + e.Message + ".", Ui.Warn); };
                }
                try { BeginInvoke((MethodInvoker)delegate { busy = false; Fresh(); then(); }); }
                catch (InvalidOperationException) { }   // программу закрыли
            });
        }

        protected override void Arrange(int width, int height)
        {
            int x = width, y = Ui.Px(12), h = Ui.Px(46), gap = Ui.Px(10);
            foreach (Btn b in new Btn[] { apply, check, repos }) { x -= b.Wide; Put(b, x, y, b.Wide, h); x -= gap; }
            int bar = height - Ui.Px(Foot) - Ui.Px(54);
            Put(box, 0, Ui.Px(Top0), width, bar - Ui.Px(Top0) - gap);
            Btn[] acts = { get, on, off, remove, undo, more };
            int w = (width - gap * (acts.Length - 1)) / acts.Length;
            for (int i = 0; i < acts.Length; i++) Put(acts[i], i * (w + gap), bar, w, h);
        }
    }
}
