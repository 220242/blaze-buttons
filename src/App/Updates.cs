// Обновления программы и каталог модулей. Источник один: репозиторий программы на GitHub.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace BlazeButtons
{
    class Release
    {
        public Version Version;
        public string Url, Page, Hash;   // архив, страница выпуска, SHA-256 архива
    }

    class CatalogItem
    {
        public string file { get; set; }      // имена как в catalog.json
        public string name { get; set; }
        public string about { get; set; }
        public string author { get; set; }
        public string version { get; set; }
        public int api { get; set; }
        public string url { get; set; }
        public string sha256 { get; set; }
        public string page { get; set; }
        public string device { get; set; }    // для какого устройства; пусто: для любого
        public string changes { get; set; }   // что нового в этой версии
        internal bool Official;               // из списка модулей самой программы
        internal string Source;               // сторонний репозиторий; null: основной каталог
    }

    static class Updates
    {
        public const string Repo = "220242/blaze-buttons";   // в своей копии проекта замените на свой репозиторий
        public static readonly string[] Modes = { "Сообщать о новых", "Ставить при запуске", "Не проверять" };
        const string Archive = "BlazeButtons.zip";
        const int MostZip = 60 << 20, MostModule = 10 << 20, MostText = 2 << 20;

        // Загрузка. Заменяется в проверках.
        public static Func<string, int, byte[]> Get = Download;

        public static Version Current { get { return Short(Assembly.GetExecutingAssembly().GetName().Version); } }
        static Version Short(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        public static bool TryVersion(string s, out Version v)
        {
            v = null;
            Match m = Regex.Match(s ?? "", @"^v?(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?(?:\.\d{1,5})?$");
            if (!m.Success) return false;
            v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
            return true;
        }

        // Скачиваем только с GitHub и только по https.
        public static bool Trusted(string url)
        {
            Uri u;
            return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == ""
                && Array.IndexOf(new string[] { "github.com", "api.github.com", "raw.githubusercontent.com" }, u.Host) >= 0;
        }

        // Без этого .NET Framework соединяется по старым SSL 3 и TLS 1.0, а GitHub их не принимает.
        static Updates() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }

        static byte[] Download(string url, int most)
        {
            if (!Trusted(url)) throw new UserException("адрес не на GitHub");
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "BlazeButtons"; r.Timeout = 15000; r.ReadWriteTimeout = 20000;
            try
            {
                using (WebResponse a = r.GetResponse())
                using (Stream s = a.GetResponseStream())
                using (MemoryStream m = new MemoryStream())
                {
                    if (a.ResponseUri.Scheme != "https") throw new UserException("соединение не защищено");
                    byte[] b = new byte[65536];
                    for (int n; (n = s.Read(b, 0, b.Length)) > 0; ) { m.Write(b, 0, n); if (m.Length > most) throw new UserException("файл слишком большой"); }
                    return m.ToArray();
                }
            }
            catch (WebException e)
            {
                HttpWebResponse a = e.Response as HttpWebResponse;
                int code = a == null ? 0 : (int)a.StatusCode;
                if (a != null) a.Close();
                Log.Write("ОШИБКА", "Сеть: " + e.Status + ", " + e.Message + (e.InnerException == null ? "" : " (" + e.InnerException.Message + ")"));
                throw new UserException(code == 404 ? "на GitHub пока ничего не выложено" : code == 403 || code == 429 ? "GitHub просит подождать, попробуйте через час" : code > 0 ? "GitHub ответил ошибкой " + code : "нет связи с GitHub");
            }
        }

        static T Json<T>(byte[] b) where T : class
        {
            T r = null;
            try { r = new JavaScriptSerializer().Deserialize<T>(new UTF8Encoding(false).GetString(b).TrimStart('\uFEFF')); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (r == null) throw new UserException("ответ GitHub не разобран");
            return r;
        }

        // Последний выпуск, даже если он не новее.
        public static Release Latest()
        {
            Dictionary<string, object> d = Json<Dictionary<string, object>>(Get("https://api.github.com/repos/" + Repo + "/releases/latest", MostText));
            Release r = new Release();
            if (!TryVersion(Text(d, "tag_name"), out r.Version)) throw new UserException("у выпуска непонятный номер");
            r.Page = Text(d, "html_url");
            object list;
            System.Collections.ArrayList files = d.TryGetValue("assets", out list) ? list as System.Collections.ArrayList : null;
            if (files != null)
                foreach (object o in files)
                {
                    Dictionary<string, object> f = o as Dictionary<string, object>;
                    if (f == null || Text(f, "name") != Archive) continue;
                    r.Url = Text(f, "browser_download_url");
                    string h = Text(f, "digest") ?? "";
                    r.Hash = h.StartsWith("sha256:") ? h.Substring(7).ToLowerInvariant() : "";
                }
            if (r.Url == null) throw new UserException("в выпуске " + r.Version + " нет архива " + Archive);
            if (!Trusted(r.Url) || !Regex.IsMatch(r.Hash, "^[0-9a-f]{64}$")) throw new UserException("у архива выпуска нет контрольной суммы");
            return r;
        }

        static string Text(Dictionary<string, object> d, string key) { object o; return d.TryGetValue(key, out o) ? o as string : null; }

        public static string Ready(string home) { return Path.Combine(Path.Combine(home, "data"), "update.zip"); }

        // Скачивает, сверяет контрольную сумму и кладёт рядом. Файлы программы пока не трогает.
        public static void Fetch(Release r, string home)
        {
            byte[] b = Get(r.Url, MostZip);
            if (ModuleLoader.HashOf(b) != r.Hash) throw new UserException("архив скачался с ошибкой: контрольная сумма не совпала");
            Files(b);
            string path = Ready(home);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path + ".tmp", b);
            File.Delete(path);
            File.Move(path + ".tmp", path);
            File.WriteAllText(path + ".txt", r.Hash);
        }

        // Содержимое архива: имя внутри папки BlazeButtons и байты. Лишнего в нём быть не должно.
        public static Dictionary<string, byte[]> Files(byte[] zip)
        {
            Dictionary<string, byte[]> r = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long all = 0;
            foreach (KeyValuePair<string, Func<Stream>> e in Entries(zip))
            {
                string n = e.Key.Replace('\\', '/');
                if (n.EndsWith("/")) continue;
                if (!Regex.IsMatch(n, @"^BlazeButtons/(BlazeButtons\.exe|[\w-]+\.(md|txt)|modules/[\w-]+\.dll|docs/([\w-]+/)*[\w-]+\.(md|png))$")) throw new UserException("в архиве лишний файл " + n);
                using (Stream s = e.Value())
                using (MemoryStream m = new MemoryStream())
                {
                    byte[] b = new byte[65536];
                    try { for (int k; (k = s.Read(b, 0, b.Length)) > 0; ) { m.Write(b, 0, k); if ((all += k) > 4L * MostZip) throw new UserException("архив слишком большой"); } }
                    catch (InvalidDataException) { throw new UserException("архив повреждён"); }
                    r[n.Substring("BlazeButtons/".Length)] = m.ToArray();
                }
            }
            if (!r.ContainsKey("BlazeButtons.exe")) throw new UserException("в архиве нет программы");
            return r;
        }

        // Простой разбор .zip по оглавлению в конце файла: без лишней библиотеки, которой может не быть в системе.
        static IEnumerable<KeyValuePair<string, Func<Stream>>> Entries(byte[] z)
        {
            List<KeyValuePair<string, Func<Stream>>> r = new List<KeyValuePair<string, Func<Stream>>>();
            try
            {
                int end = z.Length - 22;
                while (end >= 0 && BitConverter.ToUInt32(z, end) != 0x06054B50) end--;
                if (end < 0) throw new UserException("архив повреждён");
                int count = BitConverter.ToUInt16(z, end + 10), at = checked((int)BitConverter.ToUInt32(z, end + 16));
                for (int i = 0; i < count; i++)
                {
                    if (BitConverter.ToUInt32(z, at) != 0x02014B50) throw new UserException("архив повреждён");
                    int way = BitConverter.ToUInt16(z, at + 10), size = checked((int)BitConverter.ToUInt32(z, at + 20)), name = BitConverter.ToUInt16(z, at + 28), local = checked((int)BitConverter.ToUInt32(z, at + 42));
                    if (way != 0 && way != 8) throw new UserException("архив сжат незнакомым способом");
                    string n = Encoding.UTF8.GetString(z, at + 46, name);
                    at += 46 + name + BitConverter.ToUInt16(z, at + 30) + BitConverter.ToUInt16(z, at + 32);
                    if (BitConverter.ToUInt32(z, local) != 0x04034B50) throw new UserException("архив повреждён");
                    int data = local + 30 + BitConverter.ToUInt16(z, local + 26) + BitConverter.ToUInt16(z, local + 28);
                    if (size < 0 || data > z.Length - size) throw new UserException("архив повреждён");
                    r.Add(new KeyValuePair<string, Func<Stream>>(n, delegate
                    {
                        Stream s = new MemoryStream(z, data, size, false);
                        return way == 0 ? s : new DeflateStream(s, CompressionMode.Decompress);
                    }));
                }
            }
            catch (ArgumentException) { throw new UserException("архив повреждён"); }   // смещение за концом файла
            catch (OverflowException) { throw new UserException("архив повреждён"); }
            return r;
        }

        // Ставит скачанное. Работающий .exe Windows не даёт перезаписать, но даёт переименовать.
        // Прежние файлы остаются в data\previous. При ошибке всё возвращается на место.
        public static Version Install(string home, string exe, Version now)
        {
            string path = Ready(home);
            byte[] zip = File.ReadAllBytes(path);
            string hash = File.ReadAllText(path + ".txt").Trim();
            Forget(home);   // второй раз тот же архив не пробуем
            if (ModuleLoader.HashOf(zip) != hash) throw new UserException("скачанный архив изменился");
            Dictionary<string, byte[]> files = Files(zip);
            Version v = VersionOf(files["BlazeButtons.exe"], home);
            if (v <= now) throw new UserException("в архиве версия " + v + ", а уже стоит " + now);
            string old = Path.Combine(Path.Combine(home, "data"), "previous");
            if (Directory.Exists(old)) Directory.Delete(old, true);
            List<CatalogItem> own = ModuleLoader.OwnItems();
            List<string[]> done = new List<string[]>();   // место, куда убрали прежний файл или null
            try
            {
                foreach (KeyValuePair<string, byte[]> f in files)
                {
                    string to = f.Key == "BlazeButtons.exe" ? exe : Path.Combine(home, f.Key.Replace('/', Path.DirectorySeparatorChar));
                    // Модули обновляются отдельно. Тот, который эта версия знает, но его здесь нет, удалил человек. Незнакомый появился в новой версии, его ставим.
                    if (f.Key.StartsWith("modules/", StringComparison.OrdinalIgnoreCase) && File.Exists(to)) continue;
                    if (!File.Exists(to) && own.Exists(delegate(CatalogItem i) { return string.Equals("modules/" + i.file, f.Key, StringComparison.OrdinalIgnoreCase); })) continue;
                    string back = null;
                    if (File.Exists(to))
                    {
                        back = Path.Combine(old, f.Key.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(back));
                        File.Move(to, back);
                    }
                    done.Add(new string[] { to, back });
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.WriteAllBytes(to, f.Value);
                }
            }
            catch (Exception)
            {
                for (int i = done.Count - 1; i >= 0; i--)
                    try
                    {
                        if (File.Exists(done[i][0])) File.Delete(done[i][0]);
                        if (done[i][1] != null) File.Move(done[i][1], done[i][0]);
                    }
                    catch (Exception e) { Log.Write("ОШИБКА", "Не вернулся файл " + done[i][0] + ", прежний лежит в data\\previous: " + e.Message); }   // остальные возвращаем
                throw;
            }
            return v;
        }

        public static void Forget(string home) { File.Delete(Ready(home)); File.Delete(Ready(home) + ".txt"); }

        static Version VersionOf(byte[] exe, string home)
        {
            string f = Path.Combine(Path.Combine(home, "data"), "check.tmp");
            File.WriteAllBytes(f, exe);
            try
            {
                Version v;
                AssemblyName a = AssemblyName.GetAssemblyName(f);
                if (a.Name != "BlazeButtons") throw new UserException("в архиве другая программа");
                v = a.Version;
                return Short(v);
            }
            catch (BadImageFormatException) { throw new UserException("программа в архиве повреждена"); }
            finally { File.Delete(f); }
        }

        public class CatalogFile { public List<CatalogItem> modules { get; set; } }

        public static List<CatalogItem> Catalog()
        {
            return Catalog(null);
        }

        // «владелец/проект» из ссылки или как есть; null, если это не похоже на репозиторий GitHub.
        public static string RepoName(string s)
        {
            Match m = Regex.Match((s ?? "").Trim(), @"^(?:https://)?(?:www\.)?(?:github\.com/)?([A-Za-z0-9][A-Za-z0-9-]{0,38})/([A-Za-z0-9._-]{1,100}?)(?:\.git)?(?:/.*)?$");
            return m.Success && m.Groups[2].Value.Trim('.') != "" && !m.Groups[1].Value.Equals("github", StringComparison.OrdinalIgnoreCase) ? m.Groups[1].Value + "/" + m.Groups[2].Value : null;
        }

        // Каталог стороннего репозитория: такой же catalog.json в его корне. Файлы берём только из него же.
        public static List<CatalogItem> Catalog(string repo)
        {
            return Items("https://raw.githubusercontent.com/" + (repo ?? Repo) + "/" + (repo == null ? "main" : "HEAD") + "/catalog.json", repo);
        }

        // Последние версии своих модулей. Список и файлы лежат в ветке modules репозитория программы.
        public static List<CatalogItem> Modules()
        {
            List<CatalogItem> r = Items("https://raw.githubusercontent.com/" + Repo + "/modules/modules.json", Repo);
            foreach (CatalogItem i in r) { i.Official = true; i.Source = null; i.author = "встроенный"; }
            r.Sort(ModuleLoader.InOrder);
            return r;
        }

        static List<CatalogItem> Items(string list, string repo)
        {
            List<CatalogItem> r = Json<CatalogFile>(Get(list, MostText)).modules ?? new List<CatalogItem>();
            r.RemoveAll(delegate(CatalogItem i)
            {
                Version v;
                bool ok = i != null && Regex.IsMatch(i.file ?? "", @"^[A-Za-z0-9_-]{1,60}\.dll$") && !string.IsNullOrEmpty(i.name) && TryVersion(i.version, out v) && Trusted(i.url) && Regex.IsMatch(i.sha256 ?? "", "^[0-9a-fA-F]{64}$")
                    && (repo == null || new Uri(i.url).AbsolutePath.StartsWith("/" + repo + "/", StringComparison.OrdinalIgnoreCase));
                if (i != null && !ok) Log.Write("ОШИБКА", "Каталог: запись «" + (i.name ?? i.file) + "» заполнена неверно");
                if (ok) { i.Source = repo; if (repo != null && !Trusted(i.page)) i.page = "https://github.com/" + repo; }
                return !ok;
            });
            return r;
        }

        public static byte[] Module(CatalogItem i)
        {
            byte[] b = Get(i.url, MostModule);
            if (ModuleLoader.HashOf(b) != i.sha256.ToLowerInvariant()) throw new UserException("файл не совпал с каталогом: контрольная сумма другая");
            return b;
        }
    }

    // Свои модули из выпуска и сторонние из каталога: каждый ставится, обновляется и удаляется отдельно.
    sealed class CatalogForm : FullForm
    {
        class View : ScrollView
        {
            public List<CatalogItem> Items = new List<CatalogItem>();
            public Func<CatalogItem, string> Can, Have;
            int Row(int i) { return Ui.Px(92 + (i < Items.Count && AntiCheat.Of(Items[i].about) != "" ? AntiCheat.Line : 0)); }
            public override int Need(int width) { int y = 0; for (int i = 0; i < Math.Max(1, Items.Count); i++) y += Row(i); return y; }
            public int At(Point p) { for (int i = 0, y = 0; i < Items.Count; i++) if (p.Y < (y += Row(i))) return i; return -1; }

            protected override void Draw(Graphics g)
            {
                int m = Ui.Px(22), bw = Ui.Px(150), bh = Ui.Px(48);
                for (int i = 0, y = 0; i < Items.Count; y += Row(i++))
                {
                    CatalogItem c = Items[i];
                    int h = Row(i) - Ui.Px(12);
                    string can = Can(c);
                    bool act = can == "Установить" || can == "Обновить";
                    if (can == "Установлен") can = "Удалить";
                    Ui.Fill(g, new RectangleF(0, y, Width, h), 16, Ui.Card, Color.Empty);
                    int w = Width - bw - 3 * m;
                    Ui.Draw(g, c.name, Ui.Font(18, true), new Rectangle(m, y + Ui.Px(12), w - Ui.Px(300), Ui.Px(28)), Ui.Text, Ui.Left);
                    Ui.Draw(g, (c.Source ?? (string.IsNullOrEmpty(c.author) ? "автор не указан" : c.author)) + " · " + (can == "Обновить" && Have(c) != null ? Have(c) + " → " : "") + c.version, Ui.Font(14, false), new Rectangle(m + w - Ui.Px(290), y + Ui.Px(12), Ui.Px(290), Ui.Px(28)), Ui.Faint, Ui.Right);
                    Ui.Draw(g, Machine.About(c.device, AntiCheat.Rest(c.about)), Ui.Font(14, false), new Rectangle(m, y + Ui.Px(44), w, Ui.Px(24)), Ui.Dim, Ui.Left);
                    if (AntiCheat.Of(c.about) != "") AntiCheat.Draw(g, c.about, m, y + Ui.Px(70), w);
                    Rectangle b = new Rectangle(Width - m - bw, y + (h - bh) / 2, bw, bh);
                    Ui.Fill(g, b, 12, act ? Ui.Accent : Ui.Raised, Color.Empty);
                    Ui.Draw(g, can, Ui.Font(15, true), b, act ? Color.White : Ui.Dim, Ui.Center);
                }
            }
        }

        readonly View view = new View();
        readonly ScrollBox box;
        readonly Btn done, repos;
        readonly ModuleLoader loader;
        readonly Action changed;
        readonly List<string> sources;
        const string Tip = "Модули скачиваются с GitHub по одному. При удалении настройки модуля остаются.";
        bool busy;

        public CatalogForm(ModuleLoader l, List<string> from, Action installed)
        {
            loader = l; changed = installed; sources = from;
            Head.Text = "Каталог модулей";
            view.Can = l.Can; view.Have = l.Have;
            view.Items = ModuleLoader.OwnItems();
            box = new ScrollBox(view);
            box.Tapped += delegate(Point p) { int n = view.At(p); if (n >= 0) Take(view.Items[n]); };
            done = new Btn("Назад", Look.Normal, Close);
            repos = new Btn("Репозитории", Look.Normal, Repos);
            Controls.Add(box); Controls.Add(done); Controls.Add(repos);
            Tell(Tip, Ui.Dim);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Refill();
        }

        // Сбой одного репозитория не мешает остальным.
        void Refill()
        {
            string[] from = sources.ToArray();
            Work(delegate
            {
                List<CatalogItem> got = new List<CatalogItem>();
                List<string> bad = new List<string>();
                List<CatalogItem> own = null;
                try { own = Updates.Modules(); }
                catch (UserException e) { bad.Add("модули программы: " + e.Message); }
                for (int n = -1; n < from.Length; n++)
                    try { got.AddRange(Updates.Catalog(n < 0 ? null : from[n])); }
                    catch (UserException e) { bad.Add((n < 0 ? "основной каталог" : from[n]) + ": " + e.Message); }
                got.RemoveAll(delegate(CatalogItem i) { return loader.Can(i) == "Встроен"; });
                return delegate
                {
                    if (own != null) { loader.Latest = own; changed(); }
                    view.Items = new List<CatalogItem>(own ?? ModuleLoader.OwnItems()); view.Items.AddRange(got); box.Fit();
                    if (bad.Count == 0) return;
                    Log.Write("ОШИБКА", "Каталог: " + string.Join("; ", bad.ToArray()));
                    Tell("Загрузилось не всё. " + string.Join("; ", bad.ToArray()) + ".", Ui.Warn);
                };
            });
        }

        void Repos()
        {
            if (busy) return;
            List<string> names = new List<string>(sources);
            names.Add("Добавить…");
            int n = Sheet.Pick(this, "Сторонние репозитории с модулями", names, -1);
            if (n < 0) return;
            if (n < sources.Count)
            {
                string r = sources[n];
                int k = Sheet.Pick(this, r, new string[] { "Открыть страницу", "Убрать из списка" }, -1);
                if (k == 0) using (Process.Start("https://github.com/" + r)) { }
                if (k != 1) return;
                sources.Remove(r); changed(); Refill();
                Tell(r + " убран. Поставленные из него модули остались, их можно выключить на странице «Модули».", Ui.Dim);
                return;
            }
            string s = Sheet.Ask(this, "Репозиторий: владелец/проект", "", 200);
            if (string.IsNullOrEmpty(s)) return;
            string repo = Updates.RepoName(s);
            if (repo == null) { Tell("Это не похоже на репозиторий GitHub. Пример: имя/проект.", Ui.Warn); return; }
            if (string.Equals(repo, Updates.Repo, StringComparison.OrdinalIgnoreCase) || sources.Exists(delegate(string x) { return string.Equals(x, repo, StringComparison.OrdinalIgnoreCase); })) { Tell(repo + " уже в списке.", Ui.Dim); return; }
            if (Sheet.Pick(this, "Модули из " + repo + " смогут всё, что и сама программа", new string[] { "Доверяю, добавить", "Отмена" }, 1) != 0) return;
            Tell("Загружаю каталог " + repo + "…", Ui.Dim);
            Work(delegate
            {
                int count;
                try { count = Updates.Catalog(repo).Count; }
                catch (UserException e) { throw new UserException(repo + ": " + (e.Message.Contains("ничего не выложено") ? "нет файла catalog.json" : e.Message)); }
                return delegate { sources.Add(repo); changed(); Tell(repo + " добавлен, модулей в нём: " + count + ".", Ui.Good); Refill(); };
            });
        }

        // Загрузка в своём потоке, итог в потоке окна.
        void Work(Func<Action> load)
        {
            if (busy) return;
            busy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Action then;
                try { then = load(); }
                catch (Exception e)
                {
                    if (!(e is UserException)) Log.Write("ОШИБКА", "Каталог: " + e);
                    then = delegate { Tell("Не получилось: " + e.Message + ".", Ui.Warn); };
                }
                try { BeginInvoke((MethodInvoker)delegate { busy = false; if (!IsDisposed) then(); }); }
                catch (InvalidOperationException) { }   // окно закрыли
            });
        }

        void OpenPage(CatalogItem i)
        {
            if (Updates.Trusted(i.page)) using (Process.Start(i.page)) { }
            else Tell("У модуля нет своей страницы.", Ui.Warn);
        }

        void Take(CatalogItem i)
        {
            string can = loader.Can(i);
            if (busy) return;
            if (can == "Установлен")
            {
                int k = Sheet.Pick(this, "Модуль «" + i.name + "» " + loader.Have(i), new string[] { "История изменений", "Удалить, настройки останутся", "Отмена" }, -1);
                if (k == 0) OpenPage(i);
                if (k != 1) return;
                try { loader.Remove(i.file); }
                catch (Exception e)
                {
                    if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                    Log.Write("ОШИБКА", "Модуль " + i.file + " не удалён: " + e.Message);
                    Tell("Не получилось удалить: " + e.Message, Ui.Warn);
                    return;
                }
                changed(); view.Invalidate(); Tell("«" + i.name + "» удалён. Исчезнет после перезапуска программы.", Ui.Good);
                return;
            }
            if (can != "Установить" && can != "Обновить") return;
            string what = i.Official ? "«" + i.name + "» " + i.version + (string.IsNullOrEmpty(i.changes) ? "" : "\n" + i.changes) : "«" + i.name + "» сможет всё, что и сама программа. Автор: " + (string.IsNullOrEmpty(i.author) ? "не указан" : i.author) + (i.Source == null ? "" : ", репозиторий " + i.Source);
            int n = i.Official && can == "Установить" ? 0 : Sheet.Pick(this, what, new string[] { can, i.Official ? "История изменений" : "Открыть страницу модуля", "Отмена" }, i.Official ? 0 : 2);
            if (n == 1) OpenPage(i);
            if (n != 0 || !Machine.Agree(this, i.name, i.device)) return;
            if (AntiCheat.Of(i.about) != loader.Known(i.file) && !AntiCheat.Agree(this, i.name, i.about)) return;
            Tell("Загружаю «" + i.name + "»…", Ui.Dim);
            Work(delegate
            {
                byte[] b = Updates.Module(i);
                return delegate
                {
                    loader.Install(i, b); changed(); view.Invalidate();
                    // Автор мог написать об античите в файле, но забыть в каталоге.
                    string risk = AntiCheat.Of(i.about) == "" ? loader.Known(i.file) : "";
                    Tell("«" + i.name + "» установлен. Заработает после перезапуска программы." + (risk == "" ? "" : " Античит: " + risk), risk == "" ? Ui.Good : Ui.Warn);
                };
            });
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (done == null) return;
            int m = Ui.Px(Side), y = Ui.Px(24), h = Ui.Px(50), w = ClientSize.Width - 2 * m;
            done.SetBounds(ClientSize.Width - m - done.Wide, y, done.Wide, h);
            repos.SetBounds(ClientSize.Width - m - done.Wide - Ui.Px(10) - repos.Wide, y, repos.Wide, h);
            Head.SetBounds(m, y, w - done.Wide - repos.Wide - m, h);
            y += h + Ui.Px(20);
            int foot = ClientSize.Height - Ui.Px(52);
            box.SetBounds(m, y, w, foot - y - Ui.Px(8));
            Status.SetBounds(m, foot, w, Ui.Px(36));
        }
    }
}
