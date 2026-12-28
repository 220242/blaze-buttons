// Загрузка модулей и страница «Модули».
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace BlazeButtons
{
    // Что человек решил про файл модуля. Hash: какой именно файл он разрешил.
    public class ModuleChoice
    {
        public string File { get; set; }
        public bool On { get; set; }
        public string Hash { get; set; }
        public bool Own { get; set; }        // файл выпущен вместе с программой или взят из её списка модулей
        public string Source { get; set; }   // из какого репозитория поставлен; null: положен вручную или из основного каталога
    }

    // Для какого устройства модуль. Без пометки: для любого.
    static class Machine
    {
        public static string Name = Read();   // например «Acer Nitro Blaze 7 GN771»; пусто, если неизвестно

        static string Read()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return "";
            try { using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS")) return k == null ? "" : (k.GetValue("SystemManufacturer") + " " + k.GetValue("SystemProductName")).Trim(); }
            catch (Exception e) { Log.Write("ОШИБКА", "Модель устройства не прочитана: " + e.Message); return ""; }
        }

        // Каждое слово пометки должно быть в названии устройства. Если модель неизвестна, модулю не мешаем.
        public static bool Fits(string device)
        {
            if (string.IsNullOrEmpty(device) || Name == "") return true;
            string[] have = Name.ToLowerInvariant().Split(' ');
            return Array.TrueForAll(device.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), delegate(string w) { return Array.IndexOf(have, w) >= 0; });
        }

        public static string About(string device, string about) { return string.IsNullOrEmpty(device) ? about : (Fits(device) ? "Для " : "Рассчитан на ") + device + ". " + about; }

        // Модуль чужого устройства можно включить, но человек должен согласиться сам.
        public static bool Agree(IWin32Window owner, string name, string device)
        {
            return Fits(device) || Sheet.Pick(owner, "Модуль «" + name + "» сделан для " + device + ". На этом устройстве он может не работать или навредить, включаете на свой страх и риск.", new string[] { "Всё равно включить", "Отмена" }, 1) == 0;
        }
    }

    // Предупреждение об античитах. Модуль пишет его в конце своего описания после слова «Античит:», поэтому оно видно
    // в каталоге и в списке модулей ещё до запуска кода.
    static class AntiCheat
    {
        const string Mark = "Античит:";
        static int At(string about) { return (about ?? "").IndexOf(Mark, StringComparison.OrdinalIgnoreCase); }
        public static string Of(string about) { int i = At(about); return i < 0 ? "" : about.Substring(i + Mark.Length).Trim(); }
        public static string Rest(string about) { int i = At(about); return i < 0 ? about ?? "" : about.Substring(0, i).Trim().TrimEnd('.'); }

        public static bool Agree(IWin32Window owner, string name, string about)
        {
            string risk = Of(about);
            return risk == "" || Sheet.Pick(owner, "«" + name + "» и античиты: " + risk + (risk.EndsWith(".") ? "" : "."), new string[] { "Понимаю, включить", "Отмена" }, 1) == 0;
        }

        // Третья строка в списках модулей.
        public const int Line = 26;
        public static void Draw(Graphics g, string about, int x, int y, int w) { Ui.Draw(g, "Античит: " + Of(about), Ui.Font(14, false), new Rectangle(x, y, w, Ui.Px(24)), Ui.Warn, Ui.Left); }
    }

    class ModuleFile
    {
        public string File, Name, About, Version, Author, Hash, Device = "", Problem = "";
        public bool Own;          // собран вместе с программой
        public bool Want;         // включён в настройках
        public bool Fresh;        // поставлен или обновлён из каталога, ждёт перезапуска
        public bool Gone;         // файл удалён, но модуль работает до перезапуска
        public bool Running, Changed;   // Changed: разрешали другой файл
        public byte[] Bytes;
        public string Works;      // сумма файла, из которого запущен модуль: на диске может лежать уже новый
        public Module Module;
        public ModuleHost Host;
    }

    class ModuleLoader
    {
        // Порядок запуска и страниц своих модулей: «Игра» пользуется «Мощностью», «Меню» обоими.
        static readonly string[] Order = { "Buttons", "Macros", "Bench", "Power", "Game", "Amd", "Battery", "Menu", "Modes" };
        public readonly List<ModuleFile> Files = new List<ModuleFile>();
        readonly List<ModuleChoice> choices;
        readonly string folder;
        readonly Dictionary<string, string> known;   // свои модули этой сборки и их SHA-256
        static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        public string Folder { get { return folder; } }
        public List<CatalogItem> Latest = new List<CatalogItem>();   // последний полученный список своих модулей
        public int Newer { get { return Latest.FindAll(delegate(CatalogItem i) { return Can(i) == "Обновить"; }).Count; } }

        static ModuleLoader()
        {
            // Модули загружаются из памяти, поэтому саму программу и друг друга находят здесь. Имя файла программы может быть любым.
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object o, ResolveEventArgs e)
            {
                string name = new AssemblyName(e.Name).Name;
                Assembly me = Assembly.GetExecutingAssembly(), a;
                return name == me.GetName().Name ? me : loaded.TryGetValue(name, out a) ? a : null;
            };
        }

        // Список своих модулей вшит в программу при сборке: файл, SHA-256, название, описание, устройство, версия, Api через табуляцию.
        // По нему свои модули отличаются от чужих и подменённых. Более новые берутся из списка в ветке modules репозитория.
        public static List<CatalogItem> OwnItems()
        {
            List<CatalogItem> r = new List<CatalogItem>();
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("modules.txt"))
                if (s != null)
                    using (StreamReader t = new StreamReader(s))
                        for (string l = t.ReadLine(); l != null; l = t.ReadLine())
                        {
                            string[] p = l.Split('\t');
                            if (p.Length != 7) continue;
                            CatalogItem i = new CatalogItem();
                            i.file = p[0]; i.sha256 = p[1]; i.name = p[2]; i.about = p[3]; i.device = p[4];
                            i.author = "встроенный"; i.version = p[5]; i.api = int.Parse(p[6]); i.Official = true;
                            i.url = "https://raw.githubusercontent.com/" + Updates.Repo + "/modules/" + Path.GetFileNameWithoutExtension(i.file) + "/" + i.version + "/" + i.file;
                            i.page = "https://github.com/" + Updates.Repo + "/blob/main/src/Modules/" + Path.GetFileNameWithoutExtension(i.file) + "/CHANGELOG.md";
                            r.Add(i);
                        }
            r.Sort(InOrder);
            return r;
        }

        public static int InOrder(CatalogItem a, CatalogItem b) { int x = Place(a.file), y = Place(b.file); return x != y ? x - y : string.CompareOrdinal(a.file, b.file); }

        static Dictionary<string, string> OwnHashes()
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (CatalogItem i in OwnItems()) r[i.file] = i.sha256;
            return r;
        }

        // Свой ли это файл: его знает эта сборка, или программа сама взяла его из своего списка модулей.
        bool Own(string file, string hash)
        {
            string h;
            if (hash == null) return false;
            if (known.TryGetValue(file, out h) && Same(h, hash)) return true;
            ModuleChoice c = Choice(file);
            return c != null && c.Own && c.Hash == hash;
        }

        ModuleChoice Choice(string file) { return choices.Find(delegate(ModuleChoice x) { return x != null && Same(x.File, file); }); }

        public static string HashOf(byte[] b) { using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

        public ModuleLoader(string dir, List<ModuleChoice> saved) : this(dir, saved, OwnHashes()) { }

        public ModuleLoader(string dir, List<ModuleChoice> saved, Dictionary<string, string> own)
        {
            folder = dir; choices = saved; known = own;
            if (!Directory.Exists(dir)) return;
            foreach (string path in Directory.GetFiles(dir, "*.dll"))
            {
                ModuleFile f = new ModuleFile();
                f.File = Path.GetFileName(path);
                Read(f, path);
                f.Own = Own(f.File, f.Hash);
                ModuleChoice c = Choice(f.File);
                f.Want = c == null ? f.Own && Machine.Fits(f.Device) : c.On && (f.Own || c.Hash == f.Hash);
                f.Changed = !f.Own && c != null && c.On && c.Hash != f.Hash;
                Files.Add(f);
                // Запоминаем свои файлы: следующая версия программы будет знать уже другие контрольные суммы, а модуль останется прежним.
                if (f.Own && (c == null || !c.Own || c.Hash != f.Hash)) Choose(f, f.Want);
            }
            Files.Sort(delegate(ModuleFile a, ModuleFile b) { int x = Place(a), y = Place(b); return x != y ? x - y : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
        }

        static void Read(ModuleFile f, string path)
        {
            try
            {
                // Сведения о файле читаются без запуска его кода.
                f.Bytes = File.ReadAllBytes(path); f.Hash = HashOf(f.Bytes);
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                f.Name = Or(v.FileDescription, Path.GetFileNameWithoutExtension(path)); f.About = Or(v.Comments, ""); f.Version = Or(v.FileVersion, "?"); Version short3; if (Updates.TryVersion(f.Version, out short3)) f.Version = short3.ToString(); f.Author = Or(v.CompanyName, "автор не указан"); f.Device = Or(v.LegalTrademarks, "");
            }
            catch (Exception e) { f.Name = f.Name ?? f.File; f.About = f.Version = f.Author = ""; f.Problem = "файл не читается: " + e.Message; }
        }

        static bool Taken(string file) { return Array.Exists(Order, delegate(string o) { return Same(o, Path.GetFileNameWithoutExtension(file)); }); }

        // Что можно сделать с модулем из каталога.
        public string Can(CatalogItem i)
        {
            if (Taken(i.file) && !i.Official) return "Встроен";
            ModuleFile f = Files.Find(delegate(ModuleFile x) { return Same(x.File, i.file); });
            if (i.api > ModuleHost.Version) return f == null || f.Gone ? "Не подходит" : "Установлен";   // прежнюю версию всё ещё можно удалить
            if (f == null || f.Gone) return "Установить";
            if (Same(f.Hash, i.sha256)) return "Установлен";
            if (i.Official && !f.Own) return "Обновить";   // на месте своего модуля лежит чужой файл
            if (!i.Official && !Same(From(i.file), i.Source ?? Updates.Repo)) return "Имя занято";   // модуль обновляется только оттуда, откуда поставлен
            Version have, there;
            return Updates.TryVersion(i.version, out there) && (!Updates.TryVersion(f.Version, out have) || there > have) ? "Обновить" : "Установлен";
        }

        // Какая версия стоит сейчас; null, если модуля нет.
        public string Have(CatalogItem i) { ModuleFile f = Files.Find(delegate(ModuleFile x) { return Same(x.File, i.file) && !x.Gone; }); return f == null ? null : f.Version; }

        // Предупреждение об античитах у файла, который уже стоит и включён: с ним человек согласился.
        public string Known(string file) { ModuleFile f = Files.Find(delegate(ModuleFile x) { return Same(x.File, file) && x.Want && !x.Gone; }); return f == null ? "" : AntiCheat.Of(f.About); }

        string From(string file) { ModuleChoice c = Choice(file); return c == null || c.Source == null ? Updates.Repo : c.Source; }

        // Файл уже проверен по каталогу, и человек согласился его поставить. Работать он начнёт после перезапуска.
        public void Install(CatalogItem i, byte[] bytes)
        {
            string file = i.file, source = i.Source;
            if (Taken(file) && !i.Official) throw new UserException("это имя занято встроенным модулем");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, file), tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            ModuleFile f = Files.Find(delegate(ModuleFile x) { return Same(x.File, file); });
            if (f == null) { f = new ModuleFile(); f.File = file; Files.Add(f); }
            f.Problem = ""; f.Gone = false;
            Read(f, path);
            f.Own = i.Official;
            f.Fresh = true;
            Choose(f, true);
            choices[choices.Count - 1].Source = source;
            Log.Write("МОДУЛЬ", file + " " + f.Version + ": установлен из " + (source ?? "каталога"));
        }

        // Удаляет только файл. Настройки в data остаются, работающий модуль доработает до перезапуска.
        public void Remove(string file)
        {
            ModuleFile f = Files.Find(delegate(ModuleFile x) { return Same(x.File, file) && !x.Gone; });
            if (f == null) return;
            File.Delete(Path.Combine(folder, f.File));
            choices.RemoveAll(delegate(ModuleChoice x) { return x == null || Same(x.File, f.File); });
            f.Want = f.Fresh = f.Changed = false; f.Problem = "";
            if (f.Running) f.Gone = true; else Files.Remove(f);
            Log.Write("МОДУЛЬ", f.File + " " + f.Version + ": удалён");
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        static string Or(string s, string other) { return string.IsNullOrEmpty(s) || s.Trim().Length == 0 ? other : s.Trim(); }
        static int Place(ModuleFile f) { return f.Own ? Place(f.File) : Order.Length; }
        static int Place(string file) { int i = Array.FindIndex(Order, delegate(string o) { return Same(o, Path.GetFileNameWithoutExtension(file)); }); return i < 0 ? Order.Length : i; }

        public void Choose(ModuleFile f, bool on)
        {
            ModuleChoice c = new ModuleChoice(), was = Choice(f.File);
            choices.RemoveAll(delegate(ModuleChoice x) { return x == null || Same(x.File, f.File); });
            c.File = f.File; c.On = on; c.Hash = f.Hash; c.Own = f.Own; c.Source = was == null ? null : was.Source;
            choices.Add(c);
            f.Want = on; f.Changed = false;
        }

        public static Module Create(byte[] bytes)
        {
            Assembly a = Assembly.Load(bytes);
            loaded[a.GetName().Name] = a;
            Type found = null;
            foreach (Type t in a.GetExportedTypes())
                if (!t.IsAbstract && typeof(Module).IsAssignableFrom(t)) { if (found != null) throw new UserException("в файле больше одного модуля"); found = t; }
            if (found == null) throw new UserException("в файле нет открытого класса, который наследует Module");
            return (Module)Activator.CreateInstance(found);
        }

        public void Start(Func<ModuleFile, ModuleHost> host)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModuleFile f in Files)
            {
                if (!f.Want || f.Problem != "") continue;
                Guard(f, delegate
                {
                    Module m = Create(f.Bytes);
                    string id = m.Id ?? "";
                    if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_-]{1,40}$")) throw new UserException("Id модуля должен состоять из латинских букв и цифр");
                    if (!ids.Add(id)) throw new UserException("модуль с Id «" + id + "» уже запущен");
                    f.Module = m; f.Works = f.Hash;
                    f.Host = host(f);
                    m.Start(f.Host);
                    f.Running = true;
                    Log.Write("МОДУЛЬ", f.File + " " + f.Version + (f.Own ? "" : ", сторонний, " + f.Author) + ": запущен");
                });
                f.Bytes = null;
            }
        }

        // Ошибка модуля не должна закрывать программу. Сбойный модуль до перезапуска больше не вызываем.
        public static void Guard(ModuleFile f, Action what)
        {
            try { what(); }
            catch (Exception e)
            {
                if (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
                f.Problem = e is MissingMemberException || e is TypeLoadException || e is ReflectionTypeLoadException ? "собран для другой версии программы" : e.Message;
                f.Running = false;
                Log.Write("ОШИБКА", "Модуль " + f.File + ": " + (e is UserException ? e.Message : e.ToString()));
            }
        }

        public void Tick() { foreach (ModuleFile f in Files) if (f.Running) Guard(f, f.Module.Tick); }

        public void Stop()
        {
            for (int i = Files.Count - 1; i >= 0; i--) { ModuleFile f = Files[i]; if (f.Module != null) { bool was = f.Running; f.Running = false; if (was) Guard(f, f.Module.Stop); } }
        }
    }

    // Настройки модуля лежат отдельно, в data\<Id>\settings.json.
    static class ModuleStore
    {
        public static T Load<T>(string folder) where T : class, new()
        {
            string path = Path.Combine(folder, "settings.json");
            if (!File.Exists(path)) return new T();
            try { return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)) ?? new T(); }
            catch (Exception e)
            {
                File.Copy(path, path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad", true);
                Log.Write("ОШИБКА", "Настройки модуля не прочитаны (" + path + "): " + e.Message);
                return new T();
            }
        }

        public static void Save(string folder, object o)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "settings.json"), tmp = path + ".tmp";
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            File.WriteAllText(tmp, s.Serialize(o), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        // До 5.0 всё лежало в config.json. Переносим один раз, старый файл оставляем рядом.
        public static void Split(string home, string configPath)
        {
            string copy = Path.Combine(home, "config-before-5.0.json");
            if (!File.Exists(configPath) || File.Exists(copy)) return;
            Dictionary<string, object> c;
            try { c = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(configPath, Encoding.UTF8)) as Dictionary<string, object>; }
            catch (Exception) { return; }   // о повреждённом файле скажет Config.Load
            if (c == null || c.ContainsKey("Modules")) return;
            File.Copy(configPath, copy);
            object v, target;
            if (c.TryGetValue("Tuning", out v) && v != null) First(home, "power", v);
            if (c.TryGetValue("Macros", out v) && v != null) { Dictionary<string, object> m = new Dictionary<string, object>(); m["Macros"] = v; First(home, "macros", m); }
            Dictionary<string, object> o = c.TryGetValue("Monitor", out v) ? v as Dictionary<string, object> : null;
            if (o != null && o.TryGetValue("TargetFps", out target)) { Dictionary<string, object> g = new Dictionary<string, object>(); g["Target"] = target; First(home, "game", g); }
            string runs = Path.Combine(home, "runs.json"), bench = Path.Combine(Path.Combine(home, "data"), "bench");
            if (File.Exists(runs) && !File.Exists(Path.Combine(bench, "runs.json"))) { Directory.CreateDirectory(bench); File.Copy(runs, Path.Combine(bench, "runs.json")); }
            Log.Write("НАСТРОЙКА", "Настройки разложены по модулям, прежний файл: config-before-5.0.json");
        }

        static void First(string home, string id, object o)
        {
            string f = Path.Combine(Path.Combine(home, "data"), id);
            if (!File.Exists(Path.Combine(f, "settings.json"))) Save(f, o);
        }
    }

    // То, что видит модуль. Почти всё передаёт главному окну.
    class ModuleHost : IHost
    {
        readonly MainForm form;
        readonly ModuleFile file;
        readonly string folder;
        public ModuleHost(MainForm f, ModuleFile m, string home) { form = f; file = m; folder = Path.Combine(Path.Combine(home, "data"), m.Module.Id.ToLowerInvariant()); }

        public const int Version = 4;   // 2: IInput, пометка устройства; 3: Glyph.Menu; 4: Apart, AddQuick, Glyph.Card
        public int Api { get { return Version; } }
        public string Home { get { return form.Home; } }
        public string Folder { get { Directory.CreateDirectory(folder); return folder; } }
        public Form Window { get { return form; } }
        public bool Admin { get { return form.Admin; } }
        public long BootTime { get { return form.Boot; } }
        public void Ui(Action what) { form.Later(delegate { ModuleLoader.Guard(file, what); }); }
        string Tag { get { return file.Module.Id.ToUpperInvariant(); } }
        public void Log(string text) { BlazeButtons.Log.Write(Tag, text); }
        public void Error(string text) { BlazeButtons.Log.Write("ОШИБКА", Tag + ": " + text); }
        public T Load<T>() where T : class, new() { return ModuleStore.Load<T>(folder); }
        public void Save(object settings)
        {
            if (form.Checking) return;
            try { ModuleStore.Save(folder, settings); }
            catch (Exception e) { Error("настройки не сохранены: " + e.Message); form.Warn("Настройки не сохранены: " + e.Message); }
        }
        public void AddPage(Glyph icon, Page page) { form.AddPage(icon, page, true); }
        public void AddAction(string type, string title, Action run)
        {
            ActionKind k = new ActionKind();
            ActionItem[] one = { new ActionItem(title, type, "") };
            k.Type = type; k.OnWindow = true; k.Items = delegate { return one; }; k.Run = delegate { run(); };
            AddActions(k);
        }
        public void AddActions(ActionKind kind) { ActionBook.Add(kind); }
        public void AddMetric(string id, string title, string group, string unit, Func<string> value) { form.AddMetric(file.Module.Id.ToLowerInvariant() + "." + id, title, group, unit, value); }
        public IList<ButtonBinding> Buttons { get { return form.Buttons.AsReadOnly(); } }
        public void Assign(ButtonBinding button, string type, string value) { form.Assign(button, type, value); }
        public event Action ButtonsChanged { add { form.ButtonsChanged += value; } remove { form.ButtonsChanged -= value; } }
        public IList<ActionItem> Actions() { return ActionBook.Simple(); }
        public string ActionName(string type, string value) { return ActionBook.Name(type, value); }
        public void Do(string type, string value) { BlazeButtons.Actions.Do(type, value, form.Hub); }
        public void Intercept(Func<ButtonBinding, bool> take) { BlazeButtons.Actions.Interceptors.Add(take); }
        public void CaptureKeys(Func<int, bool, long, bool> take) { form.Hub.Capture(take); }
        public void ReleaseModifiers() { BlazeButtons.Actions.ReleaseMods(form.Hub); }
        public void Note(string text, Color color) { form.Later(delegate { form.Label.Note(text, color); }); }
        public void Stick(string text, Color color) { form.Later(delegate { form.Label.Stick(file, text, color); }); }
        public void Status(string text, Color color) { form.Later(delegate { form.Label.Status(text, color); }); }
        public IGameWatch Game { get { return form.Watch; } }
        public void RestartAsAdmin(Page open) { form.Restart(true, open.Title); }
        public void Share(object service) { form.Services.Add(service); }
        public IList<string> RunApart(params string[] args) { return OtherProcess.Run(file, args); }
        public void AddQuick(QuickItem item) { form.Quick.Add(item); }
        public IList<QuickItem> Quick { get { return form.Quick.AsReadOnly(); } }
        public T Find<T>() where T : class { foreach (object o in form.Services) { T t = o as T; if (t != null) return t; } return null; }
    }

    // Часть модуля в отдельном процессе: BlazeButtons.exe --apart <файл модуля> <SHA-256> <аргументы>.
    static class OtherProcess
    {
        public const string Key = "--apart";
        const int Longest = 15000;

        public static IList<string> Run(ModuleFile f, string[] args)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) throw new UserException("нужна Windows");
            foreach (string a in args) if (!System.Text.RegularExpressions.Regex.IsMatch(a, "^[^\\s\"\\\\]+$")) throw new ArgumentException("Аргументы без пробелов и кавычек: " + a);
            List<string> lines = new List<string>();
            ProcessStartInfo i = new ProcessStartInfo(Application.ExecutablePath, Key + " " + f.File + " " + f.Works + " " + string.Join(" ", args));
            i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardOutput = true; i.StandardOutputEncoding = Encoding.UTF8;
            using (Process p = Process.Start(i))
            {
                p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e) { if (!string.IsNullOrEmpty(e.Data)) lock (lines) lines.Add(e.Data); };
                p.BeginOutputReadLine();
                if (!p.WaitForExit(Longest)) { try { p.Kill(); } catch (InvalidOperationException) { } throw new UserException("нет ответа за " + Longest / 1000 + " секунд"); }
                p.WaitForExit();
                if (p.ExitCode == Changed) throw new UserException("файл модуля изменился, перезапустите программу");
                if (p.ExitCode != 0) throw new UserException("отдельный процесс остановился с ошибкой " + p.ExitCode.ToString("X"));
            }
            return lines;
        }

        const int Changed = 3;

        // Другая сторона. Запускаем только тот самый файл, который уже работает в программе.
        public static int Work(string home, string[] args, TextWriter w)
        {
            string path = Path.Combine(Path.Combine(home, "modules"), Path.GetFileName(args[1]));
            byte[] b = File.Exists(path) ? File.ReadAllBytes(path) : new byte[0];
            if (ModuleLoader.HashOf(b) != args[2]) return Changed;
            string[] rest = new string[args.Length - 3];
            Array.Copy(args, 3, rest, 0, rest.Length);
            ModuleLoader.Create(b).Apart(w, rest);
            return 0;
        }
    }

    class ModulesView : ScrollView
    {
        public List<ModuleFile> Files;
        int Row(int i) { return Ui.Px(92 + (i < Files.Count && AntiCheat.Of(Files[i].About) != "" ? AntiCheat.Line : 0)); }
        public override int Need(int width) { int y = 0; for (int i = 0; i < Math.Max(1, Files.Count); i++) y += Row(i); return y; }
        public int At(Point p) { for (int i = 0, y = 0; i < Files.Count; i++) if (p.Y < (y += Row(i))) return i; return -1; }

        static string State(ModuleFile f, out Color c)
        {
            c = Ui.Warn;
            if (f.Gone) return "Удалён, исчезнет после перезапуска программы. Настройки останутся.";
            if (f.Problem != "") return "Не работает: " + f.Problem;
            if (f.Changed) return "Файл изменился после того, как вы его разрешили. Включите снова, если доверяете ему.";
            if (f.Fresh && f.Want && f.Running) return "Обновлён, новая версия заработает после перезапуска программы.";
            if (f.Want != f.Running) return f.Want ? "Заработает после перезапуска программы." : "Выключится после перезапуска программы.";
            c = Ui.Dim;
            return Machine.About(f.Device, AntiCheat.Rest(f.About));
        }

        protected override void Draw(Graphics g)
        {
            if (Files.Count == 0) { Ui.Draw(g, "Модулей нет. Поставить любой можно из «Каталога».", Ui.Font(16, false), new Rectangle(0, 0, Width, Ui.Px(80)), Ui.Dim, Ui.Center); return; }
            int m = Ui.Px(22), sw = Ui.Px(56), sh = Ui.Px(32);
            for (int i = 0, y = 0; i < Files.Count; y += Row(i++))
            {
                ModuleFile f = Files[i];
                Color c;
                string state = State(f, out c);
                int h = Row(i) - Ui.Px(12), x = Width - m - sw, d = sh - 2 * Ui.Px(4);
                Ui.Fill(g, new RectangleF(0, y, Width, h), 16, Ui.Card, Color.Empty);
                Ui.Draw(g, f.Name, Ui.Font(18, true), new Rectangle(m, y + Ui.Px(12), x - 2 * m - Ui.Px(240), Ui.Px(28)), Ui.Text, Ui.Left);
                Ui.Draw(g, (f.Own ? "встроенный" : f.Author) + " · " + f.Version, Ui.Font(14, false), new Rectangle(x - m - Ui.Px(230), y + Ui.Px(12), Ui.Px(230), Ui.Px(28)), f.Own ? Ui.Faint : Ui.Warn, Ui.Right);
                Ui.Draw(g, state, Ui.Font(14, false), new Rectangle(m, y + Ui.Px(44), x - 2 * m, Ui.Px(24)), c, Ui.Left);
                if (AntiCheat.Of(f.About) != "") AntiCheat.Draw(g, f.About, m, y + Ui.Px(70), x - 2 * m);
                Ui.Fill(g, new RectangleF(x, y + (h - sh) / 2, sw, sh), 16, f.Want ? Ui.Accent : Ui.Pressed, Color.Empty);
                using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, f.Want ? x + sw - Ui.Px(4) - d : x + Ui.Px(4), y + (h - d) / 2, d, d);
            }
        }
    }

    class ModulesPage : Page
    {
        const string Tip = "Поставить и удалить модуль можно в «Каталоге». Свой: положите .dll в папку modules, подробнее в docs\\modules.md.";
        readonly ModuleLoader loader;
        readonly ModulesView view = new ModulesView();
        readonly ScrollBox box;
        readonly Btn folder, restart, catalog;
        bool again;   // есть что применить перезапуском

        public ModulesPage(ModuleLoader l, List<string> sources, Action save, Action start) : base("Модули")
        {
            loader = l;
            view.Files = l.Files;
            box = new ScrollBox(view);
            box.Tapped += delegate(Point p)
            {
                int n = view.At(p);
                if (n < 0) return;
                ModuleFile f = l.Files[n];
                if (f.Hash == null || f.Gone) return;
                if (!f.Want && !f.Own && Sheet.Pick(FindForm(), "«" + f.Name + "» не из этой программы. Он сможет всё, что и она.", new string[] { "Доверяю, включить", "Не включать" }, 1) != 0) return;
                if (!f.Want && (!Machine.Agree(FindForm(), f.Name, f.Device) || !AntiCheat.Agree(FindForm(), f.Name, f.About))) return;
                l.Choose(f, !f.Want);
                save();
                Fresh();
            };
            folder = new Btn("Открыть папку", Look.Quiet, delegate { Directory.CreateDirectory(l.Folder); using (Process.Start(l.Folder)) { } });
            restart = new Btn("Перезапустить", Look.Primary, start);
            catalog = new Btn("Каталог", Look.Normal, delegate { new CatalogForm(l, sources, delegate { save(); Fresh(); }).Show(FindForm()); });
            Controls.AddRange(new Control[] { box, folder, restart, catalog });
            Fresh();
        }

        public void Fresh()
        {
            again = loader.Files.Exists(delegate(ModuleFile f) { return f.Problem == "" && (f.Want != f.Running || (f.Fresh && f.Want)); });
            restart.Visible = again;
            int news = loader.Newer;
            catalog.Text = news > 0 ? "Каталог, новых версий: " + news : "Каталог"; catalog.Look = news > 0 ? Look.Primary : Look.Normal; catalog.Invalidate();
            if (again) Say("Перемены вступят в силу после перезапуска программы.", Ui.Warn); else Say(Tip);
            box.Fit();
            PerformLayout();
        }

        protected override void Arrange(int width, int height)
        {
            int x = width, y = Ui.Px(12), h = Ui.Px(46);
            foreach (Btn b in new Btn[] { restart, catalog, folder }) { if (b == restart && !again) continue; x -= b.Wide; Put(b, x, y, b.Wide, h); x -= Ui.Px(10); }
            Put(box, 0, Ui.Px(Top0), width, height - Ui.Px(Top0) - Ui.Px(Foot));
        }
    }
}
