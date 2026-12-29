// Обновления и каталог: GitHub здесь ненастоящий, файлы настоящие.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace BlazeButtons
{
    static partial class Tests
    {
        static byte[] Zip(params object[] files)
        {
            MemoryStream m = new MemoryStream(), list = new MemoryStream();
            BinaryWriter w = new BinaryWriter(m), c = new BinaryWriter(list);
            for (int i = 0; i < files.Length; i += 2)
            {
                byte[] name = Encoding.UTF8.GetBytes((string)files[i]), data = (byte[])files[i + 1];
                MemoryStream d = new MemoryStream();
                using (DeflateStream f = new DeflateStream(d, CompressionMode.Compress, true)) f.Write(data, 0, data.Length);
                byte[] small = i % 4 == 0 ? data : d.ToArray();   // через один: без сжатия и со сжатием
                int at = (int)m.Position;
                w.Write(0x04034B50); w.Write(new byte[4]); w.Write((short)(i % 4 == 0 ? 0 : 8)); w.Write(new byte[8]); w.Write(small.Length); w.Write(data.Length); w.Write((short)name.Length); w.Write((short)0); w.Write(name); w.Write(small);
                c.Write(0x02014B50); c.Write(new byte[6]); c.Write((short)(i % 4 == 0 ? 0 : 8)); c.Write(new byte[8]); c.Write(small.Length); c.Write(data.Length); c.Write((short)name.Length); c.Write(new byte[12]); c.Write(at); c.Write(name);
            }
            int start = (int)m.Position;
            w.Write(list.ToArray());
            w.Write(0x06054B50); w.Write(new byte[4]); w.Write((short)(files.Length / 2)); w.Write((short)(files.Length / 2)); w.Write((int)list.Length); w.Write(start); w.Write((short)0);
            return m.ToArray();
        }

        static string Why(Action a) { try { a(); return ""; } catch (UserException e) { return e.Message; } }

        static void UpdateTests()
        {
            Version v;
            Check(Updates.TryVersion("v5.1", out v) && v == new Version(5, 1, 0) && Updates.TryVersion("5.1.2.0", out v) && v == new Version(5, 1, 2) && !Updates.TryVersion("5", out v) && !Updates.TryVersion("v5.1-beta", out v) && !Updates.TryVersion(null, out v), "номера версий");
            Check(new Version(5, 10, 0) > new Version(5, 9, 9), "5.10 новее 5.9");
            Check(Updates.Trusted("https://github.com/a/b") && !Updates.Trusted("http://github.com/a") && !Updates.Trusted("https://github.com.evil.ru/a") && !Updates.Trusted("https://github.com@evil.ru/a") && !Updates.Trusted("https://github.com:444/a") && !Updates.Trusted(null) && !Updates.Trusted("file:///c:/a"), "только GitHub");

            Check(System.Net.ServicePointManager.SecurityProtocol == System.Net.SecurityProtocolType.Tls12, "GitHub принимает только новый TLS");

            string here = AppDomain.CurrentDomain.BaseDirectory, home = Path.Combine(Path.GetTempPath(), "bb-up-" + Guid.NewGuid()), exe = Path.Combine(home, "Мой Blaze.exe");
            Directory.CreateDirectory(Path.Combine(home, "modules"));
            File.WriteAllText(exe, "старая"); File.WriteAllText(Path.Combine(home, "modules/Macros.dll"), "старый модуль"); File.WriteAllText(Path.Combine(home, "modules/Other.dll"), "чужой"); File.WriteAllText(Path.Combine(home, "config.json"), "мои настройки");
            byte[] app = File.ReadAllBytes(Path.Combine(here, "BlazeButtons.exe")), mod = File.ReadAllBytes(Path.Combine(here, "modules/Macros.dll"));
            byte[] zip = Zip("BlazeButtons/", new byte[0], "BlazeButtons/BlazeButtons.exe", app, "BlazeButtons/modules/Macros.dll", mod, "BlazeButtons/docs/screens/a.png", mod, "BlazeButtons/README.md", mod, "BlazeButtons/modules/Power.dll", mod, "BlazeButtons/modules/Newest.dll", mod);
            string digest = "sha256:" + ModuleLoader.HashOf(zip), tag = "v5.1", files = "[{\"name\":\"other.txt\"},{\"name\":\"BlazeButtons.zip\",\"digest\":\"DIGEST\",\"browser_download_url\":\"https://github.com/x/y/BlazeButtons.zip\"}]";
            Dictionary<string, byte[]> web = new Dictionary<string, byte[]>();
            Updates.Get = delegate(string url, int most) { byte[] b; if (!web.TryGetValue(url, out b)) throw new UserException("нет связи"); return b; };
            string api = "https://api.github.com/repos/" + Updates.Repo + "/releases/latest", list = "https://raw.githubusercontent.com/" + Updates.Repo + "/main/catalog.json";
            Action<string, string, string> say = delegate(string t, string a, string d) { web[api] = Encoding.UTF8.GetBytes("{\"tag_name\":\"" + t + "\",\"html_url\":\"https://github.com/x\",\"assets\":" + a.Replace("DIGEST", d) + "}"); };
            Check(Why(delegate { Updates.Latest(); }) == "нет связи", "без сети");
            web[api] = Encoding.UTF8.GetBytes("<html>"); Check(Why(delegate { Updates.Latest(); }) != "", "ответ не JSON");
            say("ночная", files, digest); Check(Why(delegate { Updates.Latest(); }).Contains("номер"), "непонятный номер выпуска");
            say(tag, "[]", digest); Check(Why(delegate { Updates.Latest(); }).Contains("нет архива"), "выпуск без архива");
            say(tag, files, ""); Check(Why(delegate { Updates.Latest(); }).Contains("суммы"), "архив без контрольной суммы не берём");
            say(tag, files, digest);
            Release r = Updates.Latest();
            Check(r.Version == new Version(5, 1, 0) && r.Page == "https://github.com/x", "последний выпуск");
            web[r.Url] = mod; Check(Why(delegate { Updates.Fetch(r, home); }).Contains("сумма") && !File.Exists(Updates.Ready(home)), "подменённый архив не сохраняется");
            web[r.Url] = zip; Updates.Fetch(r, home); Updates.Fetch(r, home);
            Check(File.Exists(Updates.Ready(home)) && File.ReadAllText(exe) == "старая", "до установки файлы не тронуты");
            Check(Updates.Install(home, exe, new Version(4, 9, 0)) == Updates.Current, "установка");
            Check(File.ReadAllBytes(exe).Length == app.Length && File.ReadAllText(Path.Combine(home, "modules/Macros.dll")) == "старый модуль" && File.ReadAllText(Path.Combine(home, "modules/Other.dll")) == "чужой" && File.ReadAllText(Path.Combine(home, "config.json")) == "мои настройки"
                && File.ReadAllText(Path.Combine(home, "data/previous/BlazeButtons.exe")) == "старая" && !File.Exists(Path.Combine(home, "data/previous/modules/Macros.dll")) && !File.Exists(Updates.Ready(home)), "новая программа на месте, прежняя сохранена, модули не тронуты");
            Check(!File.Exists(Path.Combine(home, "modules/Power.dll")) && !File.Exists(Path.Combine(home, "modules/Newest.dll")), "обновление не ставит модули: их выбирает человек");
            Updates.Fetch(r, home); Check(Why(delegate { Updates.Install(home, exe, Updates.Current); }).Contains("уже стоит") && !File.Exists(Updates.Ready(home)), "ту же версию не ставим");
            Updates.Fetch(r, home); File.WriteAllBytes(Updates.Ready(home), mod); Check(Why(delegate { Updates.Install(home, exe, new Version(1, 0, 0)); }).Contains("изменился"), "архив подменили на диске");
            // Место занято папкой: установка срывается посередине и всё возвращает.
            File.WriteAllText(exe, "старая"); File.Delete(Path.Combine(home, "README.md")); Directory.CreateDirectory(Path.Combine(home, "README.md"));
            Updates.Fetch(r, home);
            bool failed = false; try { Updates.Install(home, exe, new Version(1, 0, 0)); } catch (Exception) { failed = true; }
            Check(failed && File.ReadAllText(exe) == "старая" && File.Exists(Path.Combine(home, "modules/Macros.dll")), "сорванная установка возвращает прежние файлы");
            foreach (string bad in new string[] { "BlazeButtons/../evil.dll", "evil.exe", "BlazeButtons/config.json", "BlazeButtons/modules/../../x.dll", "BlazeButtons/modules/sub/x.dll", "BlazeButtons/data/macros/settings.json", "/BlazeButtons/a.md" })
                Check(Why(delegate { Updates.Files(Zip("BlazeButtons/BlazeButtons.exe", app, bad, mod)); }).Contains("лишний"), "лишний файл в архиве: " + bad);
            Check(Why(delegate { Updates.Files(mod); }).Contains("повреждён") && Why(delegate { Updates.Files(Zip("BlazeButtons/README.md", mod)); }).Contains("нет программы"), "негодный архив");

            for (int i = 0; i < 300; i++)
            {
                byte[] torn = (byte[])zip.Clone(); Random rnd = new Random(i);
                if (i % 2 == 0) Array.Resize(ref torn, rnd.Next(torn.Length)); else for (int k = 0; k < 6; k++) torn[torn.Length - 1 - rnd.Next(500)] = (byte)rnd.Next(256);
                try { Updates.Files(torn); } catch (UserException) { } catch (Exception e) { Check(false, "повреждённый архив " + i + ": " + e); break; }
            }
            string real = Environment.GetEnvironmentVariable("BLAZE_ZIP");   // настоящий архив выпуска, если он уже собран
            string ready = Environment.GetEnvironmentVariable("BLAZE_MODULES");   // готовые модули из ветки modules
            if (!string.IsNullOrEmpty(real)) { Dictionary<string, byte[]> got = Updates.Files(File.ReadAllBytes(real)); Check(got.ContainsKey("README.md") && got.ContainsKey("docs/modules.md") && !new List<string>(got.Keys).Exists(delegate(string k) { return k.StartsWith("modules/"); }), "архив выпуска читается, модулей в нём нет"); }

            // Каталог
            string hash = ModuleLoader.HashOf(mod), item = "{\"file\":\"FILE\",\"name\":\"Т\",\"version\":\"VER\",\"api\":API,\"url\":\"https://github.com/m.dll\",\"sha256\":\"" + hash + "\"}";
            Func<string, string, string, string> one = delegate(string f, string ver, string a) { return item.Replace("FILE", f).Replace("VER", ver).Replace("API", a); };
            web[list] = Encoding.UTF8.GetBytes("{\"modules\":[" + one("New.dll", "9.0", "1") + "," + one("../x.dll", "1.0", "1") + "," + one("Bad.dll", "x", "1") + ",null," + one("Macros.dll", "9.0", "1").Replace(hash, ModuleLoader.HashOf(app)) + "," + one("Far.dll", "1.0", "99") + "," + one("Url.dll", "1.0", "1").Replace("github.com", "evil.ru") + "]}");
            List<CatalogItem> c = Updates.Catalog();
            Check(c.Count == 3 && c[0].file == "New.dll", "неверные записи каталога пропущены: " + c.Count);
            List<ModuleChoice> choices = new List<ModuleChoice>();
            ModuleLoader l = new ModuleLoader(Path.Combine(home, "modules"), choices);
            Check(l.Can(c[0]) == "Установить" && l.Can(c[1]) == "Встроен" && l.Can(c[2]) == "Не подходит", "что можно сделать с модулем");
            web["https://github.com/m.dll"] = app; Check(Why(delegate { Updates.Module(c[0]); }).Contains("каталогом"), "подменённый модуль не ставится");
            web["https://github.com/m.dll"] = mod;
            l.Install(c[0], Updates.Module(c[0]));
            Check(l.Can(c[0]) == "Установлен" && Why(delegate { l.Install(new CatalogItem { file = "Power.dll" }, mod); }) != "" && Why(delegate { l.Install(new CatalogItem { file = "power.dll" }, mod); }) != "", "установлен, имя встроенного занять нельзя");
            l = new ModuleLoader(Path.Combine(home, "modules"), choices);
            Check(Named(l, "New.dll").Want && !Named(l, "New.dll").Own, "после перезапуска модуль включён");
            c[0].sha256 = ModuleLoader.HashOf(app); Check(l.Can(c[0]) == "Обновить", "вышла новая версия модуля");
            c[0].version = "5.0"; Check(l.Can(c[0]) == "Установлен", "старая версия из каталога не предлагается");

            // Свои модули по одному
            List<CatalogItem> own = ModuleLoader.OwnItems();
            Check(own.Count == 11 && own[0].file == "Buttons.dll" && own[8].file == "Modes.dll" && own[0].device == "Acer Nitro Blaze 7" && own[1].device == "" && own.TrueForAll(delegate(CatalogItem i) { return i.name != "" && i.about != "" && Updates.Trusted(i.url) && i.url.EndsWith("/modules/" + i.file.Replace(".dll", "") + "/" + i.version + "/" + i.file); }), "список своих модулей");
            string bare = Path.Combine(home, "bare");
            choices = new List<ModuleChoice>();
            l = new ModuleLoader(bare, choices);
            Check(l.Files.Count == 0 && own.TrueForAll(delegate(CatalogItem i) { return l.Can(i) == "Установить"; }), "программа без модулей");
            foreach (CatalogItem i in own) web[i.url] = File.ReadAllBytes(Path.Combine(here, "modules/" + i.file));
            l.Install(own[3], Updates.Module(own[3]));
            Check(l.Can(own[3]) == "Установлен" && l.Can(own[4]) == "Установить" && l.Files.Count == 1 && l.Files[0].Own, "поставлен только один модуль");
            foreach (CatalogItem i in own)
            {
                Version mv;
                ModuleFile mf = Named(new ModuleLoader(Path.Combine(here, "modules"), new List<ModuleChoice>()), i.file);
                Check(mf.Own && mf.Name == i.name && mf.About == i.about && mf.Device == i.device && Updates.TryVersion(mf.Version, out mv) && mf.Version == i.version, "сведения и версия " + i.file + ": " + mf.Version);
            }
            l = new ModuleLoader(bare, choices);
            Check(l.Files[0].Want && l.Files[0].Own, "свой модуль из выпуска работает как встроенный");
            l.Choose(l.Files[0], false); l.Files[0].Running = true; l.Remove(own[3].file);
            Check(l.Files[0].Gone && l.Can(own[3]) == "Установить" && choices.Count == 0 && !File.Exists(Path.Combine(bare, own[3].file)), "удалён, доработает до перезапуска");
            l.Install(own[3], Updates.Module(own[3])); Check(!l.Files[0].Gone && l.Files[0].Want && l.Files.Count == 1, "поставлен снова");
            l.Files[0].Running = false; l.Remove(own[3].file); Check(l.Files.Count == 0, "неработающий исчезает сразу");
            File.WriteAllBytes(Path.Combine(bare, "Bench.dll"), mod); l = new ModuleLoader(bare, choices);
            Check(l.Can(own[2]) == "Обновить" && !l.Files[0].Own, "чужой файл на месте своего можно заменить настоящим");
            l.Install(own[2], Updates.Module(own[2])); Check(l.Files[0].Own && l.Can(own[2]) == "Установлен", "настоящий модуль на месте");

            web[list] = Encoding.UTF8.GetBytes(File.ReadAllText("catalog.json"));
            int entries = File.ReadAllText("catalog.json").Split(new string[] { "\"file\"" }, StringSplitOptions.None).Length - 1;
            Check(Updates.Catalog().Count == entries, "catalog.json заполнен верно");

            // Модули со своими версиями
            string mine = "https://raw.githubusercontent.com/" + Updates.Repo + "/modules/", line = "{\"file\":\"Bench.dll\",\"name\":\"Замеры FPS\",\"version\":\"VER\",\"api\":2,\"changes\":\"- новое\",\"url\":\"URL\",\"sha256\":\"" + ModuleLoader.HashOf(app) + "\"}";
            web[mine + "modules.json"] = Encoding.UTF8.GetBytes("{\"modules\":[" + line.Replace("VER", "99.0.0").Replace("URL", mine + "Bench/99.0.0/Bench.dll") + "," + line.Replace("VER", "99.0.0").Replace("URL", "https://github.com/evil/x/Bench.dll") + "]}");
            List<CatalogItem> later = Updates.Modules();
            Check(later.Count == 1 && later[0].Official && later[0].changes == "- новое", "список своих модулей: только из репозитория программы");
            string sep = Path.Combine(home, "sep"); Directory.CreateDirectory(sep); File.Copy(Path.Combine(here, "modules/Bench.dll"), Path.Combine(sep, "Bench.dll")); File.Copy(Path.Combine(here, "modules/Modes.dll"), Path.Combine(sep, "Modes.dll"));
            choices = new List<ModuleChoice>(); l = new ModuleLoader(sep, choices); l.Choose(Named(l, "Modes.dll"), false);
            Check(choices.Count == 2 && l.Can(later[0]) == "Обновить" && l.Can(own[2]) == "Установлен" && new Version(l.Have(own[2])) >= new Version("5.1.0"), "новая версия только у одного модуля");
            // Программа обновилась и знает уже другие суммы, модули прежние.
            l = new ModuleLoader(sep, choices, new Dictionary<string, string>());
            Check(Named(l, "Bench.dll").Own && Named(l, "Bench.dll").Want && Named(l, "Modes.dll").Own && !Named(l, "Modes.dll").Want, "после обновления программы прежние модули остаются своими");
            web[later[0].url] = app; l.Install(later[0], Updates.Module(later[0])); l = new ModuleLoader(sep, choices, new Dictionary<string, string>());
            Check(Named(l, "Bench.dll").Own && Named(l, "Bench.dll").Want && l.Can(later[0]) == "Установлен", "обновлённый модуль свой и включён");
            File.AppendAllText(Path.Combine(sep, "Bench.dll"), "x"); l = new ModuleLoader(sep, choices, new Dictionary<string, string>());
            Check(!Named(l, "Bench.dll").Own && !Named(l, "Bench.dll").Want && l.Can(later[0]) == "Обновить", "подменённый файл выключен");
            CatalogItem fake = later[0]; fake.Official = false; Check(l.Can(fake) == "Встроен", "сторонний каталог не займёт имя своего модуля");

            // Первый запуск из архива: модулей нет, поэтому сразу открыта страница, где их выбирают.
            string empty = Path.Combine(home, "empty"); Directory.CreateDirectory(empty);
            MainForm first = new MainForm(empty, false, false, false);
            Check(first.IsHandleCreated && !first.InvokeRequired, "окно создано в своём потоке ещё до показа"); first.Show();
            Check(first.Opened == "Модули" && first.Titles.Split('|').Length == 4, "первый запуск без модулей: " + first.Opened); first.Quit();
            Config.Default().Save(Path.Combine(empty, "config.json"));
            first = new MainForm(empty, false, false, false); first.Show();
            Check(first.Opened != "Модули", "дальше программа открывается как обычно"); first.Quit();

            // Готовые модули, собранные раньше, работают с этой программой.
            if (!string.IsNullOrEmpty(ready))
            {
                string old = Path.Combine(home, "old"); Directory.CreateDirectory(Path.Combine(old, "modules"));
                Config oc = Config.Default();
                foreach (string file in Directory.GetFiles(ready, "*.dll")) { File.Copy(file, Path.Combine(old, "modules", Path.GetFileName(file))); oc.Modules.Add(new ModuleChoice { File = Path.GetFileName(file), On = true, Hash = ModuleLoader.HashOf(File.ReadAllBytes(file)) }); }
                Check(oc.Modules.Count > 0, "готовые модули на месте");
                oc.Save(Path.Combine(old, "config.json"));
                ActionBook.Kinds.Clear();
                Metric.All = Array.FindAll(Metric.All, delegate(Metric x) { return x.Id.IndexOf('.') < 0; });   // показатели модулей прежнего окна
                MainForm w = new MainForm(old, false, false, false); w.Show();
                foreach (string title in w.Titles.Split('|')) { w.ShowPage(title); for (int n = 0; n < 5; n++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(60); } }
                Check(w.Failed == "" && w.Titles.Split('|').Length == 4 + oc.Modules.Count && w.Buttons.Count == 7, "готовые модули работают: " + w.Titles + " " + w.Failed); w.Quit();
            }

            BookTests(home, here, web, app);

            // Сторонние репозитории
            Check(Updates.RepoName("https://github.com/Some-One/my.mods/releases") == "Some-One/my.mods" && Updates.RepoName(" a/b ") == "a/b" && Updates.RepoName("github.com/a/b.git") == "a/b" && Updates.RepoName("https://evil.ru/a/b") == null
                && Updates.RepoName("a") == null && Updates.RepoName("a/..") == null && Updates.RepoName("../x") == null && Updates.RepoName(null) == null && Updates.RepoName("a/b?x=1") == null, "имя репозитория");
            string they = "https://raw.githubusercontent.com/some/mods/HEAD/catalog.json", from = item.Replace("https://github.com/m.dll", "https://github.com/some/mods/releases/download/v1/Third.dll").Replace("FILE", "Third.dll").Replace("VER", "9.0").Replace("API", "2");
            web[they] = Encoding.UTF8.GetBytes("{\"modules\":[" + from + "," + from.Replace("some/mods/", "other/mods/") + "," + from.Replace("some/mods/", "some/modsevil/") + "]}");
            c = Updates.Catalog("some/mods");
            Check(c.Count == 1 && c[0].Source == "some/mods" && c[0].page == "https://github.com/some/mods", "из чужого репозитория только его файлы: " + c.Count);
            web[c[0].url] = mod;
            choices = new List<ModuleChoice>(); l = new ModuleLoader(Path.Combine(home, "third"), choices);
            Check(l.Can(c[0]) == "Установить", "модуль из чужого репозитория"); l.Install(c[0], Updates.Module(c[0]));
            l.Choose(l.Files[0], false); l.Choose(l.Files[0], true);
            Check(choices.Count == 1 && choices[0].Source == "some/mods" && l.Can(c[0]) == "Установлен" && !l.Files[0].Own, "откуда поставлен, не забывается");
            c[0].sha256 = ModuleLoader.HashOf(app); c[0].version = "99.0"; Check(l.Can(c[0]) == "Обновить", "обновление из того же репозитория");
            c[0].Source = "evil/mods"; Check(l.Can(c[0]) == "Имя занято", "чужой репозиторий не подменит модуль");
            c[0].Source = null; Check(l.Can(c[0]) == "Имя занято", "и основной каталог тоже");
            Config sc = Config.Default(); sc.Sources.Add("a/b"); sc.Sources.Add("https://x"); string sf = Path.Combine(home, "s.json"), sp; sc.Save(sf);
            Check(string.Join(",", Config.Load(sf, out sp).Sources.ToArray()) == "a/b" && sp == null, "список репозиториев");

            // 5.0.2 при обновлении не кладёт незнакомый ей модуль: программа докачивает его сама и только один раз.
            string late = Path.Combine(home, "late");
            Directory.CreateDirectory(Path.Combine(late, "modules"));
            File.Copy(Path.Combine(here, "modules/Macros.dll"), Path.Combine(late, "modules/Macros.dll"));
            Config lc = Blazed(Config.Default()); lc.Buttons[0].Action.Value = "моё"; lc.Save(Path.Combine(late, "config.json"));
            MainForm win = new MainForm(late, false, false, false); win.Show();
            win.AddNewModules();
            for (int n = 0; n < 100 && !File.Exists(Path.Combine(late, "modules/Buttons.dll")); n++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            for (int n = 0; n < 10; n++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            if (!win.IsDisposed) win.Quit();
            lc = Config.Load(Path.Combine(late, "config.json"), out sp);
            Check(File.Exists(Path.Combine(late, "modules/Buttons.dll")) && !File.Exists(Path.Combine(late, "modules/Power.dll")) && lc.Known.Contains("Buttons.dll") && lc.Buttons.Count == 7 && lc.Buttons[0].Action.Value == "моё", "новый модуль докачан, удалённые не вернулись, назначения целы");
            File.Delete(Path.Combine(late, "modules/Buttons.dll"));
            win = new MainForm(late, false, false, false); win.Show(); win.AddNewModules();
            for (int n = 0; n < 15; n++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            Check(!File.Exists(Path.Combine(late, "modules/Buttons.dll")) && win.Buttons[0].Action.Value == "моё", "удалённый человеком модуль не возвращается"); win.Quit();
            Directory.Delete(home, true);
        }

        // Таблица модулей: наметить, отменить, применить всё разом.
        static void BookTests(string home, string here, Dictionary<string, byte[]> web, byte[] app)
        {
            string dir = Path.Combine(home, "book"); Directory.CreateDirectory(dir);
            foreach (string n in new string[] { "Bench.dll", "Modes.dll", "Macros.dll" }) File.Copy(Path.Combine(here, "modules/" + n), Path.Combine(dir, n));
            List<ModuleChoice> choices = new List<ModuleChoice>();
            ModuleLoader l = new ModuleLoader(dir, choices);
            foreach (ModuleFile f in l.Files) f.Running = f.Want;
            List<CatalogItem> own = ModuleLoader.OwnItems();
            CatalogItem bench = own.Find(delegate(CatalogItem i) { return i.file == "Bench.dll"; });
            bench.version = "99.0.0"; bench.sha256 = ModuleLoader.HashOf(app); web[bench.url] = app;
            l.Latest = own;
            ModuleBook b = new ModuleBook(l, new List<string> { "a/b" });
            Func<string, ModuleRow> row = delegate(string f) { return b.Rows.Find(delegate(ModuleRow r) { return (r.File != null ? r.File.File : r.Item.file) == f; }); };
            Check(b.Groups.Count == 2 && b.Groups[0].Title == Updates.Repo && b.Groups[1].Title == "a/b" && b.Rows.Count == own.Count && b.Newer == 1 && b.Free == own.Count - 3 && !b.Waits, "таблица: свой репозиторий первым, " + b.Newer + " и " + b.Free);
            ModuleRow up = row("Bench.dll"), old = row("Modes.dll"), fresh = row("Battery.dll"), macros = row("Macros.dll");
            System.Drawing.Color c;
            Check(up.State(out c) == "есть новая версия" && old.State(out c) == "работает" && fresh.State(out c) == "доступен" && macros.Risk != "", "состояния модулей");
            Check(up.May(Plan.Get) && !old.May(Plan.Get) && old.May(Plan.Off) && !old.May(Plan.On) && fresh.May(Plan.Get) && !fresh.May(Plan.Remove) && !fresh.May(Plan.On) && !up.May(Plan.None), "какие действия доступны");
            old.Set(Plan.Off); Check(old.May(Plan.On) && !old.May(Plan.Off) && old.Plan == Plan.Off && l.Files.TrueForAll(delegate(ModuleFile f) { return f.Want; }), "намеченное пока ничего не меняет");
            old.Set(Plan.On); Check(old.Plan == Plan.None, "включить намеченное к выключению: просто отмена");
            fresh.Set(Plan.Get); old.Set(Plan.Remove); old.Picked = true;
            b.Fill();
            Check(b.Planned.Count == 2 && row("Modes.dll").Picked && row("Battery.dll").Plan == Plan.Get, "намеченное переживает новую проверку");
            web.Remove(row("Battery.dll").Item.url);
            Check(Why(delegate { b.Load(b.Planned); }).Contains("«Батарея»") && l.Files.Count == 3, "не скачалось: ничего не изменилось");
            web[row("Battery.dll").Item.url] = File.ReadAllBytes(Path.Combine(here, "modules/Battery.dll"));
            List<ModuleRow> plan = b.Planned;
            Check(b.Apply(plan, b.Load(plan)).Count == 0 && b.Planned.Count == 0 && b.Waits, "применено разом");
            b.Fill();
            Check(!File.Exists(Path.Combine(dir, "Modes.dll")) && File.Exists(Path.Combine(dir, "Battery.dll")) && row("Bench.dll").File.Version != "99.0.0" && ModuleLoader.HashOf(File.ReadAllBytes(Path.Combine(dir, "Bench.dll"))) != bench.sha256, "невыбранное обновление не поставлено");
            Check(row("Modes.dll").State(out c) == "удалён, ждёт перезапуска" && row("Battery.dll").State(out c) == "ждёт перезапуска", "состояние до перезапуска");
            l.Skip(row("Bench.dll").Item, true); b.Fill();
            Check(b.Newer == 0 && l.Newer == 0 && row("Bench.dll").May(Plan.Get), "пропущенная версия не напоминает о себе, но доступна");
            row("Bench.dll").Item.version = "99.0.1"; b.Fill(); Check(b.Newer == 1, "следующая версия предлагается снова");
            File.WriteAllBytes(Path.Combine(dir, "Mine.dll"), app); l = new ModuleLoader(dir, choices); b = new ModuleBook(l, new List<string>());
            Check(b.Groups[b.Groups.Count - 1].Title == "Из папки modules" && b.Groups[b.Groups.Count - 1].Rows.Count == 1 && !row("Mine.dll").File.Want, "свой файл отдельной группой");
        }
    }
}
