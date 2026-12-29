// Базовая программа без модулей и рядом с модулем, который ошибается везде, где может.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace BlazeButtons
{
    static partial class Tests
    {
        class BadPage : Page
        {
            public static bool Angry;
            public BadPage() : base("Плохая") { }
            protected override void Arrange(int width, int height) { throw new InvalidOperationException("раскладка"); }
            protected override void OnVisibleChanged(EventArgs e) { if (Angry) throw new InvalidOperationException("показ"); }
        }

        class BadPower : IPower
        {
            public int Watched;
            public IList<PowerPreset> Presets { get { throw new InvalidOperationException(); } }
            public int Active { get { throw new InvalidOperationException(); } }
            public int LimitW { get { throw new InvalidOperationException(); } }
            public string Problem() { throw new InvalidOperationException(); }
            public void Choose(int preset) { throw new InvalidOperationException(); }
            public void Watch(object who, bool on) { Watched++; throw new InvalidOperationException("ватты"); }
            public event Action<PowerReading> Reading;
            public event Action PresetsChanged;
            public event Action Manual;
            public void AutoStart(int targetFps) { }
            public void AutoStop() { }
            public bool AutoWrite(int watts) { return false; }
            public void Send() { Reading(null); if (PresetsChanged != null) PresetsChanged(); if (Manual != null) Manual(); }
        }

        class NastyModule : Module
        {
            public override string Id { get { return "nasty"; } }
            public override void Start(IHost host) { }
            public static void Fall() { throw new InvalidOperationException("из модуля"); }
        }

        static T Field<T>(object o, string name) { return (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
        static string Falls(Action a) { try { a(); return ""; } catch (Exception e) { return e.GetType().Name + " " + e.Message; } }
        static void Spin(int times) { for (int i = 0; i < times; i++) { Application.DoEvents(); Thread.Sleep(10); } }

        // Всё, что человек делает в самой программе: страницы, пресеты, каждый показатель, выбор действия для кнопки, оверлей.
        static void BaseWorks(MainForm form, string when)
        {
            foreach (string title in new string[] { "Устройство", "Настройки", "Модули", "Оверлей" }) { form.ShowPage(title); Spin(3); Check(form.Opened == title, when + ": страница " + title); }
            List<Page> pages = Field<List<Page>>(form, "pages");
            foreach (Page p in pages) Check(p.Visible == (p.Title == "Оверлей") && p.Width > 100, when + ": на экране одна страница, " + p.Title);
            Config config = Field<Config>(form, "config");
            MonitorSettings s = config.Monitor;
            MonitorPage page = Field<MonitorPage>(form, "data");
            Check(Falls(delegate
            {
                for (int n = 0; n < s.Presets.Count; n++)
                {
                    s.Select(n);
                    using (OverlayEditor e = page.Editor())
                    {
                        MethodInfo fresh = typeof(OverlayEditor).GetMethod("Fresh", BindingFlags.NonPublic | BindingFlags.Instance), fill = typeof(OverlayEditor).GetMethod("Fill", BindingFlags.NonPublic | BindingFlags.Instance);
                        MonitorPreset was = s.Snapshot();
                        foreach (Metric m in Metric.All) if (!s.Item(m.Id).On) s.Toggle(s.Item(m.Id));
                        fresh.Invoke(e, null); fill.Invoke(e, null);
                        for (int k = 0; k < 5; k++) { s.Arrange(k); fresh.Invoke(e, null); }
                        was.CopyTo(s);
                    }
                }
                s.Select(0);
            }) == "", when + ": редактор каждого пресета");
            Check(Falls(delegate { foreach (ActionItem i in ActionBook.Program()) ActionBook.Name(i.Type, i.Value); }) == "" && ActionBook.Simple().Exists(delegate(ActionItem i) { return i.Type == "monitor"; }), when + ": список действий");
            ButtonBinding b = new ButtonBinding(); b.Id = b.Name = "x"; b.Action = new ButtonAction(); b.Action.Type = "macro"; b.Action.Value = "0";
            Check(Falls(delegate
            {
                foreach (int tab in new int[] { 0, 1, 2 })
                    using (ActionForm f = new ActionForm(b, null, new List<ButtonBinding>(), form.Hub, delegate { }, delegate { }, delegate { })) { Field<TabStrip>(f, "tabs").Current = tab; typeof(ActionForm).GetMethod("Fill", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, null); }
            }) == "", when + ": выбор действия");

            // Оверлей рисуется раз за разом: замеры идут, а не застряли на первом.
            Sample old = form.Watch.Now;
            Check(Falls(delegate { form.Watch.On = false; form.Watch.On = true; }) == "" && form.Watch.On, when + ": оверлей включается");
            for (int i = 0; i < 2; i++)
            {
                Sample before = form.Watch.Now;
                form.Watch.SaveSoon();
                Check(Falls(form.Watch.Tick) == "" && form.Watch.Now != before, when + ": оверлей обновляется");
            }
            Check(Falls(delegate { form.Watch.Step(); form.Watch.On = false; form.Watch.Tick(); }) == "", when + ": оверлей листается и выключается");
            Check(Falls(delegate { form.Label.Note("Проверка", Color.White); Spin(3); }) == "" && form.Label.Visible, when + ": надпись поверх окон");
            form.Assign(b, "osk", "");
            string problem, path = Field<string>(form, "configPath");
            Check(Config.Load(path, out problem).Monitor.Presets.Count == s.Presets.Count && problem == null, when + ": настройки сохраняются");
        }

        // Подсказка у данных, которых без модуля нет.
        static void NeedTests(MainForm form)
        {
            MonitorPage page = Field<MonitorPage>(form, "data");
            ModuleLoader loader = Field<ModuleLoader>(form, "loader");
            MonitorSettings s = Field<Config>(form, "config").Monitor;
            Needs needs = page.Needs;
            Sample none = new Sample();
            string machine = Machine.Name;
            string to = Environment.GetEnvironmentVariable("BLAZE_SHOTS");
            Action<string> shot = delegate(string name)
            {
                form.ShowPage("Оверлей"); page.Tick(); typeof(MonitorPage).GetField("next", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(page, DateTime.MinValue); page.Tick(); Spin(3);
                if (string.IsNullOrEmpty(to)) return;
                using (Bitmap b = new Bitmap(form.Width, form.Height)) { Snap(form, b, 0, 0); b.Save(Path.Combine(to, name + ".png")); }
                using (OverlayEditor e = page.Editor())
                {
                    Field<Canvas>(e, "canvas").Selected = s.Item("cputemp");
                    e.Show(); Spin(5);
                    typeof(OverlayEditor).GetMethod("Fill", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(e, null);
                    using (Bitmap b = new Bitmap(e.Width, e.Height)) { Snap(e, b, 0, 0); b.Save(Path.Combine(to, name + "-editor.png")); }
                    e.Hide();
                }
            };
            try
            {
                Machine.Name = "Acer Nitro Blaze 7 GN771";
                Check(needs.Of("cpuload", none) == null && needs.Of("clock", none) == null && needs.Of("fps", none) == null, "обычным показателям модуль не нужен");
                foreach (string id in new string[] { "cputemp", "cpuw", "limit" }) { Need n = needs.Of(id, none); Check(n != null && n.Text == "Нужен модуль «Мощность», он не установлен" && n.Page == "Модули", "подсказка: " + id); }
                Check(needs.Of("conmode", none).Text.Contains("«Кнопки»") && needs.Of("battery.target", none).Text.Contains("«Батарея»"), "режим и показатель удалённого модуля");
                Machine.Name = "ASUSTeK COMPUTER INC. ROG Strix G531GT_G531GT";
                Check(needs.Of("conmode", none).Text.Contains("«ROG Strix»") && needs.Of("cputemp", none).Text.Contains("рассчитан на Acer"), "на другом устройстве: " + needs.Of("cputemp", none).Text);
                Machine.Name = "Acer Nitro Blaze 7 GN771";

                foreach (MonitorItem i in s.Items) i.On = i.Id == "cpuload" || i.Id == "ram";
                Check(needs.Of(s, none) == null, "без таких показателей подсказки нет");
                shot("need-none");
                Check(!Field<Card>(page, "lack").Visible, "полоса с подсказкой скрыта");
                foreach (string id in new string[] { "cputemp", "cpuw", "conmode" }) s.Item(id).On = true;
                Need all = needs.Of(s, none);
                Check(all.Text.Split('\n').Length == 2 && all.Text.Contains("Температура ЦП, Мощность ЦП вместе с ГПУ. Нужен модуль «Мощность»"), "одна подсказка на пресет: " + all.Text);
                shot("need");
                Card lack = Field<Card>(page, "lack"); Btn open = Field<Btn>(page, "lackOpen");
                Check(lack.Visible && lack.Bottom <= Field<ScrollBox>(page, "box").Top && open.Right <= lack.Width && Field<Caption>(page, "lackText").Right <= open.Left, "полоса с подсказкой видна");
                open.Press(); Spin(2); Check(form.Opened == "Модули", "кнопка ведёт на страницу «Модули»");
                Check(double.IsNaN(MonitorPage.Example(none, needs).CpuTemp) && MonitorPage.Example(none, null).CpuTemp > 0, "образец не выдумывает то, чего не будет");

                ModuleFile f = new ModuleFile { File = "Power.dll", Name = "Мощность" };
                loader.Files.Add(f);
                Check(needs.Of("limit", none).Text.EndsWith("сейчас он выключен"), "модуль выключен");
                f.Want = true; Check(needs.Of("limit", none).Text.Contains("после перезапуска"), "модуль ждёт перезапуска");
                f.Problem = "x"; Check(needs.Of("limit", none).Text.Contains("из-за ошибки"), "модуль сломан");
                f.Problem = ""; f.Running = true;
                Func<string> real = needs.Power;
                needs.Power = delegate { return "Мощность: нужны права администратора"; };
                Check(needs.Of("limit", none).Text.Contains("права администратора") && needs.Of("limit", none).Page == "Мощность", "модулю чего-то не хватает");
                needs.Power = delegate { throw new InvalidOperationException(); };
                Check(needs.Of("limit", none).Text.Contains("не передал данные"), "сбой модуля не ломает подсказку");
                needs.Power = real;
                Sample got = new Sample(); got.LimitW = 25; Check(needs.Of("limit", got) == null, "данные есть, подсказки нет");
                loader.Files.Remove(f);
                Lang.Set(true); try { Check(!Lang.Russian(Ui.T(needs.Of(s, none).Text)), "подсказка по-английски: " + Ui.T(needs.Of(s, none).Text)); } finally { Lang.Set(false); }
            }
            finally { Machine.Name = machine; }
        }

        static void CoreTests()
        {
            Metric[] metrics = Metric.All;
            List<ActionKind> kinds = new List<ActionKind>(ActionBook.Kinds);
            List<Func<ButtonBinding, bool>> takes = new List<Func<ButtonBinding, bool>>(Actions.Interceptors);
            Func<int> front = Monitoring.Foreground; Func<Sensors, Sample> read = Monitoring.ReadSensors; Func<FrameLog, FpsMeter> meter = Monitoring.OpenMeter;
            string home = Path.Combine(Path.GetTempPath(), "bb-core-" + Guid.NewGuid());
            Directory.CreateDirectory(home);
            MainForm form = null;
            try
            {
                Metric.All = Array.FindAll(metrics, delegate(Metric m) { return m.Id.IndexOf('.') < 0; });
                ActionBook.Kinds.Clear(); Actions.Interceptors.Clear();
                Monitoring.Foreground = delegate { return 0; };
                Monitoring.ReadSensors = delegate { return new Sample(); };
                Monitoring.OpenMeter = delegate { throw new UserException("нет прав"); };

                // Настройки остались от модулей, которых больше нет, и одна кнопка записана негодной.
                Config c = Config.Default();
                MonitorItem gone = new MonitorItem(); gone.Id = "battery.target"; gone.On = true; c.Monitor.Items.Add(gone);
                c.LowBattery = 15;
                ButtonBinding good = new ButtonBinding(); good.Id = good.Name = "game"; good.Action = new ButtonAction(); good.Action.Type = "macro";
                c.Buttons.Add(good); c.Buttons.Add(null); c.Buttons.Add(new ButtonBinding());
                string path = Path.Combine(home, "config.json"), problem;
                c.Save(path);
                Config back = Config.Load(path, out problem);
                Check(problem == null && back.Buttons.Count == 1 && back.LowBattery == 15, "негодная кнопка не стирает остальные настройки");

                form = new MainForm(home, false, false, false);
                form.Show(); Spin(5);
                Check(form.Titles == "Оверлей|Устройство|Настройки|Модули" && form.Failed == "", "программа без модулей: " + form.Titles + " " + form.Failed);
                BaseWorks(form, "без модулей");

                NeedTests(form);

                // Показатель появился позже настроек и без Repair: запись для него заводится сама.
                Metric.Add("late.x", "Поздний", "ТЕСТ", "", delegate { return "1"; });
                MonitorPage page = Field<MonitorPage>(form, "data");
                Check(Falls(delegate { using (page.Editor()) { } }) == "", "редактор с показателем, которого нет в пресете");

                NastyModule nasty = new NastyModule();
                ModuleFile file = new ModuleFile { File = "Nasty.dll", Name = "Плохой", Module = nasty, Running = true, Want = true };
                ModuleLoader loader = Field<ModuleLoader>(form, "loader");
                loader.Files.Add(file);
                IHost host = new ModuleHost(form, file, home);
                host.AddMetric("throws", null, null, null, delegate { throw new InvalidOperationException("показатель"); });
                host.AddMetric("long", "Длинный", "ТЕСТ", "", delegate { return new string('W', 5000); });
                host.AddMetric("null", "Пустой", "ТЕСТ", "", delegate { return null; });
                Check(Metric.Find("nasty.throws").Text(new Sample()).Value == "–" && Metric.Find("nasty.long").Text(new Sample()).Value.Length < 50, "ошибка показателя даёт прочерк, длинный текст обрезан");
                ActionKind bad = new ActionKind(); bad.Type = "bad"; bad.Items = delegate { throw new InvalidOperationException("список"); }; bad.Run = delegate { NastyModule.Fall(); }; bad.OnWindow = true;
                ActionKind nul = new ActionKind(); nul.Type = "nul"; nul.Items = delegate { return new ActionItem[] { null, new ActionItem(null, "nul", null) { Sub = null } }; }; nul.Run = delegate { };
                ActionKind none = new ActionKind(); none.Type = "none2"; none.Tab = "Вкладка"; none.Items = delegate { return null; }; none.Run = delegate { };
                host.AddActions(bad); host.AddActions(nul); host.AddActions(none);
                host.Intercept(delegate { throw new InvalidOperationException("перехват"); });
                host.ButtonsChanged += NastyModule.Fall;
                int heard = 0; host.ButtonsChanged += delegate { heard++; };
                host.Game.Changed += NastyModule.Fall; host.Game.Failed += delegate { NastyModule.Fall(); };
                int failed = 0; host.Game.Failed += delegate { failed++; };
                host.Game.AddNote(delegate { throw new InvalidOperationException("подпись"); });
                host.Game.AddNote(delegate { return new GameNote { Text = null, Latin = null }; });
                host.Game.Flash(null, Color.White, 1);
                BadPower power = new BadPower(); form.Watch.Power = power; power.Send();
                host.Find<ISensors>().Need(nasty, "cputemp", null);
                IConsole console = host.Find<IConsole>();
                console.Settings.Names = null; console.Settings.Corner = null; console.Settings.Show = null;
                console.ModeChanged += NastyModule.Fall; int modes = 0; console.ModeChanged += delegate { modes++; };
                console.PadChanged += delegate { NastyModule.Fall(); };
                Check(Falls(delegate { console.SetMode(0x12); console.SetPad(true); console.Settings.Names = null; console.Show(true); console.Settings.Names = null; }) == "" && modes == 1, "режим устройства при испорченных настройках");
                host.Find<IInput>().List.Add(null); host.Find<IInput>().List.Add(new ButtonBinding());
                host.Find<IInput>().Save();
                host.AddPage(Glyph.Game, new BadPage()); BadPage.Angry = true;
                form.ShowPage("Плохая"); Spin(3);
                form.Size = new Size(form.Width + 10, form.Height); form.PerformLayout(); Spin(3);
                Check(Field<List<Page>>(form, "pages")[4].Message.Contains("раскладка"), "страница говорит, что показана не полностью");
                BaseWorks(form, "с плохим модулем");
                Check(heard > 0 && failed > 0, "остальные подписчики события получили: " + heard + ", " + failed);
                Check(power.Watched == 1, "сбойную мощность больше не спрашивают: " + power.Watched);
                Check(Falls(delegate { Actions.Do("bad", "", form.Hub); Spin(3); }) == "", "действие модуля с ошибкой");
                string off = null;
                Thread t = new Thread(delegate() { off = Falls(delegate { host.AddPage(Glyph.Game, null); }); }); t.Start(); t.Join();
                Check(off.StartsWith("UserException"), "страница не из потока окна отклонена: " + off);

                // Чья ошибка и что видно человеку.
                Exception mine = null, own = null;
                try { NastyModule.Fall(); } catch (Exception e) { mine = e; }
                try { int.Parse("x"); } catch (Exception e) { own = e; }
                Check(loader.Blame(mine) == file && loader.Blame(null) == null, "ошибка модуля узнаётся");
                form.Fault(mine);
                Check(page.Message.Contains("«Плохой»") && page.Message.Contains("из модуля"), "ошибка видна на странице: " + page.Message);
                loader.Files.Remove(file); form.Fault(own); loader.Files.Add(file);
                Check(page.Message.StartsWith("Не получилось из-за ошибки"), "ошибка программы видна на странице: " + page.Message);
                Check(!form.Survives(mine), "ошибка в потоке окна сюда не относится");
                bool lives = false;
                t = new Thread(delegate() { lives = form.Survives(mine); }); t.Start(); t.Join(); Spin(30);
                Check(lives && !file.Running && file.Problem == "из модуля", "ошибка в потоке модуля останавливает только его: " + file.Problem);
                Check(Field<ModulesPage>(form, "modules").Message.Contains("«Плохой»"), "на странице «Модули» сказано, что остановилось");
            }
            finally
            {
                if (form != null) { form.Quit(); Application.DoEvents(); }
                Metric.All = metrics; ActionBook.Kinds.Clear(); ActionBook.Kinds.AddRange(kinds); Actions.Interceptors.Clear(); Actions.Interceptors.AddRange(takes);
                Monitoring.Foreground = front; Monitoring.ReadSensors = read; Monitoring.OpenMeter = meter;
                try { Directory.Delete(home, true); } catch (IOException) { }
            }

            // Модуль, на котором оборвался прошлый запуск, один раз пропускается.
            string mods = Path.Combine(Path.GetTempPath(), "bb-mark-" + Guid.NewGuid()), mark = Path.Combine(mods, "data/module-start.txt");
            Directory.CreateDirectory(mods);
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tests.exe"), Path.Combine(mods, "Broken.dll"));
            List<ModuleChoice> choices = new List<ModuleChoice>();
            ModuleLoader l = new ModuleLoader(mods, choices);
            l.Choose(l.Files[0], true);
            string during = null;
            Func<ModuleFile, ModuleHost> host1 = delegate { during = File.ReadAllText(mark); throw new UserException("стоп"); };
            l.Mark = mark; l.Start(host1);
            Check(during == "Broken.dll " + l.Files[0].Hash && !File.Exists(mark) && l.Files[0].Problem == "стоп", "отметка стоит, только пока модуль запускается: " + l.Files[0].Problem);
            File.WriteAllText(mark, during); during = null;
            l = new ModuleLoader(mods, choices); l.Mark = mark; l.Start(host1);
            Check(during == null && l.Files[0].Problem.Contains("в прошлый раз") && l.Files[0].Want && !File.Exists(mark), "после оборванного запуска модуль пропущен");
            l = new ModuleLoader(mods, choices); l.Mark = mark; l.Start(host1);
            Check(during != null, "в следующий раз модуль снова пробуют");
            File.WriteAllText(mark, "Broken.dll другая-сумма"); during = null;
            l = new ModuleLoader(mods, choices); l.Mark = mark; l.Start(host1);
            Check(during != null, "обновлённый модуль не пропускают");
            Directory.Delete(mods, true);
        }
    }
}
