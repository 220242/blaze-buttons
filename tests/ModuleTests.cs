// Загрузка модулей, перенос настроек из прежних версий и главное окно с настоящими модулями.
using System;
using BlazeButtons.Blaze7;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using BlazeButtons.Benchmark;
using BlazeButtons.Macros;
using BlazeButtons.Amd;
using BlazeButtons.Play;
using BlazeButtons.Tuning;

namespace BlazeButtons
{
    // Модуль понарошку: ломается, когда попросят.
    public class BrokenModule : Module
    {
        public static bool Bad;
        public static int Ticks;
        public override string Id { get { return "broken"; } }
        public override void Start(IHost host) { host.AddMetric("x", "Проверка", "ТЕСТ", "шт", delegate { return "7"; }); host.AddAction("broken", "Проверка модуля", delegate { }); }
        public override void Tick() { Ticks++; if (Bad) throw new InvalidOperationException("так задумано"); }
    }

    static partial class Tests
    {
        static ModuleFile Named(ModuleLoader l, string file) { return l.Files.Find(delegate(ModuleFile f) { return f.File == file; }); }

        static void ModuleTests()
        {
            string here = AppDomain.CurrentDomain.BaseDirectory, home = Path.Combine(Path.GetTempPath(), "bb-home-" + Guid.NewGuid()), mods = Path.Combine(home, "modules");
            Directory.CreateDirectory(mods);
            foreach (string f in Directory.GetFiles(Path.Combine(here, "modules"), "*.dll")) File.Copy(f, Path.Combine(mods, Path.GetFileName(f)));
            File.Copy(Path.Combine(here, "Tests.exe"), Path.Combine(mods, "Broken.dll"));
            File.WriteAllText(Path.Combine(mods, "Junk.dll"), "не библиотека");

            // Свои модули узнаются по вшитым контрольным суммам, чужие выключены, пока их не разрешат.
            List<ModuleChoice> choices = new List<ModuleChoice>();
            ModuleLoader l = new ModuleLoader(mods, choices);
            Check(l.Files.Count == 13 && l.Files.FindAll(delegate(ModuleFile f) { return f.Own && f.Want; }).Count == 11, "свои модули включены: " + l.Files.Count);
            Check(l.Files[0].File == "Buttons.dll" && l.Files[3].File == "Power.dll" && l.Files[5].File == "Amd.dll" && l.Files[6].File == "Battery.dll" && l.Files[8].File == "Modes.dll", "порядок модулей");
            Check(Named(l, "Macros.dll").Name == "Макросы" && new Version(Named(l, "Macros.dll").Version) >= new Version("5.2.0") && Named(l, "Macros.dll").Author == "Blaze Buttons", "сведения о модуле: " + Named(l, "Macros.dll").Name);
            // Предупреждение об античитах видно без запуска модуля.
            Check(AntiCheat.Of(Named(l, "Macros.dll").About).Contains("заблокировать") && AntiCheat.Of(Named(l, "Power.dll").About).Contains("PawnIO") && AntiCheat.Of(Named(l, "Bench.dll").About) == "", "предупреждения об античитах у модулей");
            Check(AntiCheat.Rest("Кликает. Античит: опасно") == "Кликает" && AntiCheat.Of("Кликает. античит: опасно") == "опасно" && AntiCheat.Rest(null) == "" && AntiCheat.Of(null) == "" && AntiCheat.Agree(null, "а", "Без риска"), "разбор предупреждения");
            Check(l.Known("macros.dll") == AntiCheat.Of(Named(l, "Macros.dll").About) && l.Known("нет.dll") == "", "с чем человек уже согласился");
            MacrosModule mm = new MacrosModule(); mm.Settings = new MacrosSettings();
            Macro keys = Macro.New("Клик", 1, new MacroStep("mouse", "left", 0)), script = Macro.New("Бот", 1); script.Script = "left";
            Check(Refuses(delegate { mm.Toggle(keys, false); }) && Refuses(delegate { mm.Toggle(script, true); }), "без согласия макрос не запускается");
            mm.Settings.Warned = 1;
            Check(mm.Agree(null, keys) && Refuses(delegate { mm.Toggle(script, false); }), "согласие на макросы не распространяется на скрипты");
            ModuleFile broken = Named(l, "Broken.dll"), junk = Named(l, "Junk.dll");
            Check(!broken.Own && !broken.Want && !junk.Want, "сторонние выключены");
            l.Choose(broken, true); l.Choose(junk, true);
            l = new ModuleLoader(mods, choices);
            Check(Named(l, "Broken.dll").Want && !Named(l, "Broken.dll").Changed, "разрешённый включён");
            byte[] b = File.ReadAllBytes(Path.Combine(mods, "Broken.dll")); Array.Resize(ref b, b.Length + 1);
            File.WriteAllBytes(Path.Combine(mods, "Broken.dll"), b);
            l = new ModuleLoader(mods, choices);
            Check(!Named(l, "Broken.dll").Want && Named(l, "Broken.dll").Changed, "изменённый файл нужно разрешить заново");
            l.Choose(Named(l, "Broken.dll"), true);
            byte[] own = File.ReadAllBytes(Path.Combine(mods, "Bench.dll")), more = (byte[])own.Clone(); Array.Resize(ref more, more.Length + 1);
            File.WriteAllBytes(Path.Combine(mods, "Bench.dll"), more);
            Check(!Named(new ModuleLoader(mods, choices), "Bench.dll").Own && !Named(new ModuleLoader(mods, choices), "Bench.dll").Want, "подменённый свой модуль считается сторонним");
            File.WriteAllBytes(Path.Combine(mods, "Bench.dll"), own);

            // Настройки 4.1 раскладываются по модулям.
            Dictionary<string, object> c = new Dictionary<string, object>();
            c["Buttons"] = Blazed(Config.Default()).Buttons;
            TuningSettings t = new TuningSettings(); t.Repair(); t.Presets[0].Name = "Мой";
            c["Tuning"] = t; c["Macros"] = new Macro[] { Macro.New("Старый", 0, new MacroStep("keys", "F5", 0)) };
            Dictionary<string, object> mon = new Dictionary<string, object>(); mon["TargetFps"] = 55; c["Monitor"] = mon;
            string config = Path.Combine(home, "config.json");
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            File.WriteAllText(config, js.Serialize(c));
            File.WriteAllText(Path.Combine(home, "runs.json"), "[]");
            ModuleStore.Split(home, config);
            string data = Path.Combine(home, "data");
            Check(ModuleStore.Load<TuningSettings>(Path.Combine(data, "power")).Presets[0].Name == "Мой" && ModuleStore.Load<MacrosSettings>(Path.Combine(data, "macros")).Macros[0].Name == "Старый"
                && ModuleStore.Load<GameSettings>(Path.Combine(data, "game")).Target == 55 && File.Exists(Path.Combine(data, "bench/runs.json")) && File.Exists(Path.Combine(home, "config-before-5.0.json")), "перенос настроек 4.1");
            string problem;
            Config now = Config.Load(config, out problem);
            Check(problem == null && now.Modules.Count == 0, "настройки 4.1 читаются");
            now.Modules = choices;
            MonitorItem extra = new MonitorItem(); extra.Id = "broken.x"; extra.On = true; now.Monitor.Items.Add(extra);
            now.Save(config);
            now = Config.Load(config, out problem);
            Check(now.Monitor.Items.Exists(delegate(MonitorItem i) { return i.Id == "broken.x"; }), "показатель выключенного модуля не теряется");
            Check(Metric.Find("broken.x").Text(new Sample()).Value == "–", "показатель выключенного модуля");

            // Настоящее окно с настоящими модулями.
            Ui.Setup(96, new System.Drawing.Size(1920, 1032));
            Charger.On = delegate { return true; };
            Application.ThreadException += delegate(object o, System.Threading.ThreadExceptionEventArgs e) { Check(false, "ошибка в окне: " + e.Exception); };
            MainForm form = new MainForm(home, false, false, false);
            form.Show(); Application.DoEvents();
            Check(form.Titles == "Оверлей|Устройство|Настройки|Модули|Кнопки|Макросы|Замеры|Мощность|Автомощность|AMD|Батарея|Меню|Режимы|ROG Strix|Виджеты", "страницы: " + form.Titles);
            // Кнопка нужна, только пока прав нет, и её надпись помещается на обоих языках.
            Check((form.Elevate == null) == form.Admin, "кнопка запуска от администратора");
            if (form.Elevate != null)
            {
                Check(form.Elevate.Bottom < form.Elevate.Parent.Height, "кнопка запуска видна");
                foreach (bool english in new bool[] { true, false }) { Lang.Set(english); Check(form.Elevate.Wide <= form.Elevate.Width + Ui.Px(24), "надпись помещается: " + form.Elevate.Wide + " из " + form.Elevate.Width); }
            }
            Check(form.Failed.IndexOf("Junk.dll") >= 0 && form.Failed.IndexOf("Broken") < 0 && form.Failed.IndexOf("Macros") < 0 && form.Failed.Split('|').Length == 1, "сбоит только испорченный файл: " + form.Failed);
            foreach (string type in new string[] { "monitor", "bench", "preset", "auto", "menu", "broken" }) Check(ActionBook.Program().Exists(delegate(ActionItem i) { return i.Type == type; }), "действие " + type);
            Check(ActionBook.Name("preset", "") == "Следующий пресет мощности" && ActionBook.Name("macro", js.Serialize(0)) == "Уже удалено" && ActionBook.Name("нет", "") == "Нужен выключенный модуль", "названия действий");
            Check(Metric.Find("broken.x").Text(new Sample()).Value == "7", "показатель модуля");
            foreach (string title in form.Titles.Split('|')) { form.ShowPage(title); for (int i = 0; i < 3; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(70); } }
            Check(BrokenModule.Ticks == 0, "модуль загружен отдельно от проверок");
            Check(form.Failed.Split('|').Length == 1, "после обхода страниц ошибок нет: " + form.Failed);
            Check(form.Buttons.Count == 7 && form.Buttons[0].Id == "game", "модуль дал программе кнопки");
            BlazeButtons.Menu.MenuSettings ms = new BlazeButtons.Menu.MenuSettings();
            Check(ms.Presets && ms.Auto && ms.Overlay && ms.Bright && ms.Loud && ms.Rate && !ms.Left && js.Deserialize<BlazeButtons.Menu.MenuSettings>("{\"Rate\":false}").Bright, "меню по умолчанию показывает всё");
            BlazeButtons.Menu.QuickMenu.ReadBrightness = BlazeButtons.Menu.QuickMenu.ReadLoudness = delegate { return 40; };
            BlazeButtons.Menu.QuickMenu.ReadRate = delegate { return 60; }; BlazeButtons.Menu.QuickMenu.ReadRates = delegate { return new List<int> { 60, 120 }; };
            foreach (bool on in new bool[] { true, false })
            {
                ms.Presets = ms.Auto = ms.Overlay = ms.Bright = ms.Rate = ms.Extra = on;
                BlazeButtons.Menu.QuickMenu qm = new BlazeButtons.Menu.QuickMenu(new ModuleHost(form, new ModuleFile { File = "Menu.dll", Module = new BlazeButtons.Menu.MenuModule() }, home), ms);
                qm.Toggle(); for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                int shown = 0; foreach (Control k in qm.Controls[0].Controls) if (k.Visible) shown++;
                Check(qm.Visible && (on ? shown > 6 : shown == 3), "состав меню: " + shown);   // без остального: заголовок, «Закрыть» и громкость
                ms.Left = on; qm.Rebuild(); Check(qm.Visible && (qm.Left < 100) == on, "сторона экрана"); qm.Toggle(); Check(!qm.Visible, "меню закрыто"); qm.Dispose();
            }
            AmdTests(form, home);
            BatteryTests(form, home);
            LangTests(form);
            PadTests(form, home);
            int seen = 0; form.ButtonsChanged += delegate { seen++; };
            form.Assign(form.Buttons[0], "osk", "");
            Check(seen == 1 && Config.Load(config, out problem).Buttons[0].Action.Type == "osk" && Config.Load(config, out problem).Known == null, "назначение сохраняется");
            Check(Why(delegate { form.Hub.Start(null, delegate { }); }).Contains("другой модуль"), "кнопками управляет один модуль");
            form.Quit();
            Application.DoEvents();
            try { Directory.Delete(home, true); } catch (IOException) { }
        }

        // Драйвер заменён: проверяем разбор ответов, очередь команд и согласие.
        static void AmdTests(MainForm form, string home)
        {
            State s = new State();
            foreach (string l in new string[] { "=limit 1 0 60", "=chill 1 1 40 75", "=lag 1 0", "=frames 0 0", "=vari 1 1 2" }) s.Take(l);
            Check(s["chill"].Ok && s["chill"].On && s["chill"][1] == 75 && s["chill"][2] == -1 && !s["frames"].Ok && !s["нет"].Ok && s["limit"][0] == 60 && s.Problem == "", "ответ драйвера");
            s.Take("Драйвер не изменил Chill, код 3"); s.Take("ещё"); Check(s.Problem.EndsWith("код 3"), "первая ошибка драйвера");
            Check(Driver.Wanted(null, true) == null && Driver.Wanted("!", true) == false && Driver.Wanted("!", false) == true && Driver.Wanted("1", true) == true && Driver.Wanted("0", true) == false, "включить, выключить, переключить");

            List<string> sent = new List<string>();
            string[] answer = { "=limit 1 0 60", "=frames 1 0", "=modes 1 0 0 2 1 0", "=chill 1 1 40 75", "=lag 1 0", "=sharp 1 0 80", "=vari 1 1 2" };
            AmdModule.Run = delegate(IHost h, string[] a) { lock (sent) sent.Add(string.Join(" ", a)); return answer; };
            AmdModule m = new AmdModule();
            ModuleHost host = new ModuleHost(form, new ModuleFile { File = "Amd.dll", Module = m }, home);
            int before = host.Quick.Count;
            ActionBook.Kinds.RemoveAll(delegate(ActionKind k) { return k.Type == "amd"; });
            m.Start(host);
            Action wait = delegate { for (int i = 0; i < 15; i++) { m.Tick(); Application.DoEvents(); System.Threading.Thread.Sleep(10); } };
            Check(ActionBook.Name("amd", "chill").Contains("Chill"), "действие для кнопки");
            QuickItem lag = null, chill = null;
            for (int i = before; i < host.Quick.Count; i++) if (host.Quick[i].Title == "Anti-Lag") lag = host.Quick[i]; else if (host.Quick[i].Title == "Chill") chill = host.Quick[i];
            Check(host.Quick.Count == before + 5 && !chill.Can(), "переключатели для быстрого меню");
            host.Quick[before].Opened(); wait();
            Check(sent.Count == 1 && sent[0] == "" && chill.Can() && chill.On() && !lag.On(), "открытие меню только читает");
            lag.Toggle(); wait(); Check(sent.Count == 1, "Anti-Lag без согласия не включается");
            chill.Toggle(); wait(); Check(sent.Count == 2 && sent[1] == "chill=!", "Chill переключается: " + sent[sent.Count - 1]);
            DriverLink link = new DriverLink(host); link.Settings.Warned = true;
            link.Send("chillmin=40", 0); link.Send("chillmin=45", 0); link.Send("chill=1", 0);
            for (int i = 0; i < 15; i++) { link.Tick(); Application.DoEvents(); System.Threading.Thread.Sleep(10); }
            Check(sent.Count == 3 && sent[2] == "chillmin=45 chill=1", "последнее значение ползунка: " + sent[sent.Count - 1]);
            Check(link.Text("chill") == "Chill: 40–75 FPS" && link.Text("lag") == "Anti-Lag: выключено", "состояние словами: " + link.Text("chill"));
            AmdModule.Run = delegate { throw new UserException("нет ответа"); };
            link.Send("", 0); for (int i = 0; i < 15; i++) { link.Tick(); Application.DoEvents(); System.Threading.Thread.Sleep(10); }
            Check(link.State.Problem == "нет ответа" && !link.State["chill"].Ok, "сбой драйвера виден");

            // Отдельный процесс запускает только тот же самый файл.
            string app = AppDomain.CurrentDomain.BaseDirectory, sum = ModuleLoader.HashOf(File.ReadAllBytes(Path.Combine(app, "modules/Amd.dll")));
            StringWriter w = new StringWriter();
            Check(OtherProcess.Work(app, new string[] { "--apart", "Amd.dll", sum }, w) == 0 && w.ToString().Trim() != "", "модуль отвечает из отдельного процесса");
            Check(OtherProcess.Work(app, new string[] { "--apart", "Amd.dll", sum.Replace(sum[0], sum[0] == '0' ? '1' : '0') }, w) != 0 && OtherProcess.Work(app, new string[] { "--apart", "../Amd.dll", "x" }, w) != 0, "изменённый файл не запускается");
        }
    }
}
