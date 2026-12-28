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
            Check(File.ReadAllBytes(exe).Length == app.Length && File.ReadAllBytes(Path.Combine(home, "modules/Macros.dll")).Length == mod.Length && File.ReadAllText(Path.Combine(home, "modules/Other.dll")) == "чужой" && File.ReadAllText(Path.Combine(home, "config.json")) == "мои настройки"
                && File.ReadAllText(Path.Combine(home, "data/previous/BlazeButtons.exe")) == "старая" && File.ReadAllText(Path.Combine(home, "data/previous/modules/Macros.dll")) == "старый модуль" && !File.Exists(Updates.Ready(home)), "новые файлы на месте, прежние сохранены, чужое не тронуто");
            Check(!File.Exists(Path.Combine(home, "modules/Power.dll")) && File.Exists(Path.Combine(home, "modules/Newest.dll")), "обновление не возвращает удалённый модуль, но ставит новый");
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
            if (!string.IsNullOrEmpty(real)) { Dictionary<string, byte[]> got = Updates.Files(File.ReadAllBytes(real)); Check(got.Count > 10 && got.ContainsKey("modules/Power.dll") && got.ContainsKey("docs/modules.md"), "архив выпуска читается"); }

            // Каталог
            string hash = ModuleLoader.HashOf(mod), item = "{\"file\":\"FILE\",\"name\":\"Т\",\"version\":\"VER\",\"api\":API,\"url\":\"https://github.com/m.dll\",\"sha256\":\"" + hash + "\"}";
            Func<string, string, string, string> one = delegate(string f, string ver, string a) { return item.Replace("FILE", f).Replace("VER", ver).Replace("API", a); };
            web[list] = Encoding.UTF8.GetBytes("{\"modules\":[" + one("New.dll", "9.0", "1") + "," + one("../x.dll", "1.0", "1") + "," + one("Bad.dll", "x", "1") + ",null," + one("Macros.dll", "9.0", "1").Replace(hash, ModuleLoader.HashOf(app)) + "," + one("Far.dll", "1.0", "2") + "," + one("Url.dll", "1.0", "1").Replace("github.com", "evil.ru") + "]}");
            List<CatalogItem> c = Updates.Catalog();
            Check(c.Count == 3 && c[0].file == "New.dll", "неверные записи каталога пропущены: " + c.Count);
            List<ModuleChoice> choices = new List<ModuleChoice>();
            ModuleLoader l = new ModuleLoader(Path.Combine(home, "modules"), choices);
            Check(l.Can(c[0]) == "Установить" && l.Can(c[1]) == "Встроен" && l.Can(c[2]) == "Не подходит", "что можно сделать с модулем");
            web["https://github.com/m.dll"] = app; Check(Why(delegate { Updates.Module(c[0]); }).Contains("каталогом"), "подменённый модуль не ставится");
            web["https://github.com/m.dll"] = mod;
            l.Install(c[0].file, Updates.Module(c[0]));
            Check(l.Can(c[0]) == "Установлен" && Why(delegate { l.Install("Power.dll", mod); }) != "" && Why(delegate { l.Install("power.dll", mod); }) != "", "установлен, имя встроенного занять нельзя");
            l = new ModuleLoader(Path.Combine(home, "modules"), choices);
            Check(Named(l, "New.dll").Want && !Named(l, "New.dll").Own, "после перезапуска модуль включён");
            c[0].sha256 = ModuleLoader.HashOf(app); Check(l.Can(c[0]) == "Обновить", "вышла новая версия модуля");
            c[0].version = "5.0"; Check(l.Can(c[0]) == "Установлен", "старая версия из каталога не предлагается");

            // Свои модули по одному
            List<CatalogItem> own = ModuleLoader.OwnItems();
            Check(own.Count == 6 && own[0].file == "Macros.dll" && own[5].file == "Modes.dll" && own.TrueForAll(delegate(CatalogItem i) { return i.name != "" && i.about != "" && Updates.Trusted(i.url) && i.url.EndsWith("/v" + Updates.Current + "/" + i.file); }), "список своих модулей");
            string bare = Path.Combine(home, "bare");
            choices = new List<ModuleChoice>();
            l = new ModuleLoader(bare, choices);
            Check(l.Files.Count == 0 && own.TrueForAll(delegate(CatalogItem i) { return l.Can(i) == "Установить"; }), "программа без модулей");
            foreach (CatalogItem i in own) web[i.url] = File.ReadAllBytes(Path.Combine(here, "modules/" + i.file));
            l.Install(own[2].file, Updates.Module(own[2]));
            Check(l.Can(own[2]) == "Установлен" && l.Can(own[3]) == "Установить" && l.Files.Count == 1 && l.Files[0].Own, "поставлен только один модуль");
            foreach (CatalogItem i in own)
            {
                Version mv;
                ModuleFile mf = Named(new ModuleLoader(Path.Combine(here, "modules"), new List<ModuleChoice>()), i.file);
                Check(mf.Own && mf.Name == i.name && mf.About == i.about && Updates.TryVersion(mf.Version, out mv) && mv == Updates.Current, "сведения и версия " + i.file + ": " + mf.Version);
            }
            l = new ModuleLoader(bare, choices);
            Check(l.Files[0].Want && l.Files[0].Own, "свой модуль из выпуска работает как встроенный");
            l.Choose(l.Files[0], false); l.Files[0].Running = true; l.Remove(own[2].file);
            Check(l.Files[0].Gone && l.Can(own[2]) == "Установить" && choices.Count == 0 && !File.Exists(Path.Combine(bare, own[2].file)), "удалён, доработает до перезапуска");
            l.Install(own[2].file, Updates.Module(own[2])); Check(!l.Files[0].Gone && l.Files[0].Want && l.Files.Count == 1, "поставлен снова");
            l.Files[0].Running = false; l.Remove(own[2].file); Check(l.Files.Count == 0, "неработающий исчезает сразу");
            File.WriteAllBytes(Path.Combine(bare, "Bench.dll"), mod); l = new ModuleLoader(bare, choices);
            Check(l.Can(own[1]) == "Обновить" && !l.Files[0].Own, "чужой файл на месте своего можно заменить настоящим");
            l.Install("Bench.dll", Updates.Module(own[1])); Check(l.Files[0].Own && l.Can(own[1]) == "Установлен", "настоящий модуль на месте");

            web[list] = Encoding.UTF8.GetBytes(File.ReadAllText("catalog.json"));
            int entries = File.ReadAllText("catalog.json").Split(new string[] { "\"file\"" }, StringSplitOptions.None).Length - 1;
            Check(Updates.Catalog().Count == entries, "catalog.json заполнен верно");
            Directory.Delete(home, true);
        }
    }
}
