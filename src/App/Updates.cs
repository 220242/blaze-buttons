// Обновления программы и списки модулей. Источник один: репозиторий программы на GitHub.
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
        public Dictionary<string, string> en { get; set; }   // перевод названия, описания и истории, пока модуль не скачан
        internal bool Official;               // из списка модулей самой программы
        internal string Source;               // сторонний репозиторий; null: основной каталог
    }

    static class Updates
    {
        public const string Repo = "220242/blaze-buttons";   // в своей копии проекта замените на свой репозиторий
        public static readonly string[] Modes = { "Сообщать о новых", "Ставить программу при запуске", "Не проверять" };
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
            bool had = Directory.Exists(Path.Combine(home, "modules"));
            List<string[]> done = new List<string[]>();   // место, куда убрали прежний файл или null
            try
            {
                foreach (KeyValuePair<string, byte[]> f in files)
                {
                    string to = f.Key == "BlazeButtons.exe" ? exe : Path.Combine(home, f.Key.Replace('/', Path.DirectorySeparatorChar));
                    // Модули человек выбирает сам, на странице «Модули». Кладём их, только если своей папки ещё нет совсем.
                    if (f.Key.StartsWith("modules/", StringComparison.OrdinalIgnoreCase) && had) continue;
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
                if (ok) { Lang.Add(i.en); i.Source = repo; if (repo != null && !Trusted(i.page)) i.page = "https://github.com/" + repo; }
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
}
