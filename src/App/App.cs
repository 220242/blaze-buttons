using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Blaze Buttons")]
[assembly: AssemblyVersion("5.6.2.0")]
[assembly: AssemblyFileVersion("5.6.2.0")]

namespace BlazeButtons
{
    class MainForm : Form
    {
        const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run", RunName = "BlazeButtons";
        readonly string configPath;
        readonly Config config;
        readonly InputHub hub;
        readonly Panel side = new Panel();
        readonly Btn elevate;   // запуск от администратора, если прав ещё нет
        readonly List<Page> pages = new List<Page>();
        readonly List<NavItem> nav = new List<NavItem>();
        readonly DevicePage device;
        readonly SettingsPage options;
        readonly Overlay overlay;
        readonly Monitoring monitor;
        readonly MonitorPage data;
        readonly ModuleLoader loader;
        readonly ModulesPage modules;
        readonly ConsoleState console;
        readonly long boot;
        readonly bool admin;
        readonly string home;
        public readonly List<QuickItem> Quick = new List<QuickItem>();   // переключатели модулей для быстрого меню
        public readonly List<object> Services = new List<object>();   // чем модули делятся друг с другом
        readonly bool live;
        int page = -1;
        readonly bool fresh;   // настроек ещё не было: программу запустили впервые
        bool loadingInfo, exiting, checking, filling, startHidden;
        DateTime nextBattery = DateTime.MaxValue, nextWatch, nextCheck = DateTime.UtcNow.AddSeconds(30);
        bool updating;
        Release release;       // найденная версия новее этой
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

        public MainForm(string dir, bool hidden, bool live, bool check)
        {
            checking = check;
            this.live = live;
            startHidden = hidden;
            home = dir;
            configPath = Path.Combine(dir, "config.json");
            string problem;
            if (!check) ModuleStore.Split(dir, configPath);
            config = Config.Load(configPath, out problem);
            if (problem != null) Log.Write("ОШИБКА", problem);
            fresh = !File.Exists(configPath);
            // Кто пользовался программой до перевода, остаётся на русском.
            if (config.Language != "ru" && config.Language != "en") config.Language = fresh && Lang.SystemEnglish() ? "en" : "ru";
            Lang.Set(config.Language == "en");
            hub = new InputHub(config.Buttons, Save, live && !check);
            hub.Chooser = delegate(ButtonBinding b, ButtonSetup s) { new ActionForm(b, s, config.Buttons, hub, delegate(string type, string value) { Assign(b, type, value); }, delegate { Save(); Safe.Raise("кнопки изменились", ButtonsChanged); }, SetDebug).Show(this); };
            boot = live ? Native.BootTime() : 0;
            overlay = new Overlay(config.Overlay);
            console = new ConsoleState(config.Overlay, boot, overlay, Save);

            admin = IsAdmin();
            Text = "Blaze Buttons";
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Ui.Back;
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(Math.Min(area.Width, Ui.Px(1180)), Math.Min(area.Height, Ui.Px(700)));
            MinimumSize = Size;
            WindowState = FormWindowState.Maximized;   // экран бывает маленький
            Icon = MakeIcon();

            monitor = new Monitoring(config.Monitor, Save);
            monitor.ConsoleMode = delegate { return console.Mode; };
            monitor.ModeNames = delegate { config.Overlay.Repair(); return config.Overlay.Names; };
            device = new DevicePage(LoadInfo, OpenInfo, admin ? null : (Action)delegate { Restart(true, "Устройство"); });
            options = new SettingsPage(delegate { using (Process.Start("explorer.exe", "/select,\"" + Log.FilePath + "\"")) { } }, delegate { exiting = true; Close(); }, CheckNow);
            data = new MonitorPage(config.Monitor, monitor, Save);
            loader = new ModuleLoader(Path.Combine(dir, "modules"), config.Modules);
            loader.Skipped = config.Skipped;
            if (!check) loader.Mark = Path.Combine(Path.Combine(dir, "data"), "module-start.txt");
            data.Needs = new Needs(loader);
            data.Needs.Power = delegate { foreach (object o in Services) if (o is IPower) return ((IPower)o).Problem(); return null; };
            data.OpenPage = ShowPage;
            modules = new ModulesPage(loader, config.Sources, Save, delegate { Restart(false, "Модули"); }, delegate { return live && !check && config.Updates != 2; });
            AddPage(Glyph.Screen, data, false);
            AddPage(Glyph.Device, device, false);
            AddPage(Glyph.Settings, options, false);
            AddPage(Glyph.Modules, modules, false);
            side.BackColor = Ui.Side;
            Caption name = new Caption("Blaze Buttons", 21, true, Ui.Text, false), version = new Caption("версия " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + (admin ? "\nот администратора" : ""), 13, false, Ui.Faint, true);
            Caption own = new Caption("Из модулей", 13, true, Ui.Faint, false);
            side.Controls.Add(name); side.Controls.Add(version); side.Controls.Add(own);
            if (!admin)
            {
                elevate = new Btn("Запуск от админа", Look.Normal, delegate { Restart(true, pages[page].Title); });
                side.Controls.Add(elevate);
            }
            side.Layout += delegate
            {
                int m = Ui.Px(14), w = side.Width - 2 * m;
                name.SetBounds(m + Ui.Px(12), Ui.Px(18), w - Ui.Px(12), Ui.Px(36));
                int y = Ui.Px(72);
                // Модулей может быть много: тогда строки становятся ниже, чтобы все поместились.
                int least = 0, room = side.Height - Ui.Px(admin ? 60 : 98);
                foreach (NavItem n in nav) least += Ui.Px(n.Minor ? 50 : 58);
                double k = Math.Min(1, (room - y - Ui.Px(42)) / (double)Math.Max(1, least));
                bool minor = false;
                foreach (NavItem n in nav)
                {
                    if (n.Minor && !minor) { minor = true; own.SetBounds(m + Ui.Px(18), y + Ui.Px(14), w, Ui.Px(22)); y += Ui.Px(42); }
                    n.SetBounds(m, y, w, (int)(Ui.Px(n.Minor ? 46 : 54) * k));
                    y += (int)(Ui.Px(n.Minor ? 50 : 58) * k);
                }
                own.Visible = minor;
                version.SetBounds(m + Ui.Px(12), side.Height - Ui.Px(admin ? 56 : 32), w, Ui.Px(admin ? 42 : 22));
                if (elevate != null) elevate.SetBounds(m, side.Height - Ui.Px(88), w, Ui.Px(46));
            };
            Controls.Add(side);

            options.Auto.Checked = config.AdminStart || GetAutostart();
            options.Auto.Enabled = !config.AdminStart;
            options.Admin.Checked = config.AdminStart;
            options.Admin.Enabled = admin;
            if (!admin) options.Admin.Sub = "чтобы изменить, запустите программу от администратора";
            if (config.AdminStart) RefreshAdminStart();
            else if (options.Auto.Checked) SetAutostart(true);   // после обновления автозапуск должен вести на текущий файл
            options.Auto.Changed += delegate { if (!filling) SetAutostart(options.Auto.Checked); };
            options.Admin.Changed += delegate { if (!filling) SetAdminStart(options.Admin.Checked); };
            options.Debug.Changed += delegate { if (!filling) Log.SetDebug(options.Debug.Checked); };
            options.Output.Text = MonitorSettings.Outputs[config.Monitor.Output];
            options.Output.Click += delegate
            {
                int i = Sheet.Pick(this, "Вывод оверлея данных", MonitorSettings.Outputs, config.Monitor.Output);
                if (i < 0) return;
                if (i == 2 && config.Monitor.Output != 2 && Sheet.Pick(this, "RTSS встраивается в саму игру. Античит может не пустить в игру или принять его за чит.", new string[] { "Понимаю, через RTSS", "Отмена" }, 1) != 0) return;
                config.Monitor.Output = i; options.Output.Text = MonitorSettings.Outputs[i];
                Save(); monitor.OutputChanged();
                options.Say(i == 0 ? "Обычно это окно поверх игры, а если игра его закрывает и запущен RTSS, то через него. RTSS может не понравиться античиту." : i == 1 ? "Всегда окно поверх игры." :
                    Rtss.Running() ? "RTSS найден. Место текста на экране задаётся в нём." : "RTSS не запущен: это отдельная программа RivaTuner Statistics Server. Пока оверлей выводится окном.", i == 2 && !Rtss.Running() ? Ui.Warn : Ui.Good);
            };
            options.Low.Text = LowName(config.LowBattery.Value);
            options.Low.Click += delegate
            {
                int i = Sheet.Pick(this, "Предупреждать о низком заряде", Array.ConvertAll(BatteryWatch.Levels, LowName), Array.IndexOf(BatteryWatch.Levels, config.LowBattery.Value));
                if (i < 0) return;
                config.LowBattery = BatteryWatch.Levels[i]; options.Low.Text = LowName(BatteryWatch.Levels[i]); Save();
            };
            Actions.ToggleMonitor = delegate { Later(monitor.Step); };
            Actions.OnWindow = Later;

            options.News.Text = Updates.Modes[config.Updates];
            options.NewHint.Text = "сейчас версия " + Updates.Current;
            options.News.Click += delegate
            {
                int i = Sheet.Pick(this, "Обновления с GitHub", Updates.Modes, config.Updates);
                if (i < 0) return;
                config.Updates = i; options.News.Text = Updates.Modes[i];
                if (i != 1) try { Updates.Forget(home); } catch (IOException) { }
                Save();
                if (i != 2) nextCheck = DateTime.UtcNow;
            };

            ContextMenuStrip trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add(Ui.T("Открыть"), null, delegate { Reveal(); });
            trayMenu.Items.Add(Ui.T("Выход"), null, delegate { exiting = true; Close(); });
            options.Language.Click += delegate
            {
                Lang.Set(!Lang.English);
                config.Language = Lang.English ? "en" : "ru"; Save();
                trayMenu.Items[0].Text = Ui.T("Открыть"); trayMenu.Items[1].Text = Ui.T("Выход");
                Relay(this);
            };
            tray.Icon = Icon; tray.Text = "Blaze Buttons"; tray.ContextMenuStrip = trayMenu; tray.Visible = true;
            tray.DoubleClick += delegate { Reveal(); };

            Ui.DarkTitle(this);
            Go(0);
            Log.Line += OnLogLine;
            // Окно уже собрано: модули добавляют свои страницы, действия и показатели.
            Services.Add(console); Services.Add(hub); Services.Add(monitor);
            // Окно принадлежит потоку, который первым спросил Handle. Модуль может обратиться сюда из фонового потока
            // ещё до показа окна, и тогда оно перестало бы отвечать. Поэтому создаём его здесь.
            IntPtr mine = Handle;
            loader.Start(delegate(ModuleFile f) { return new ModuleHost(this, f, dir); });
            foreach (object o in Services) if (o is IPower) monitor.Power = (IPower)o;
            modules.Fresh();
            TellBroken();
            if (fresh && loader.Files.Count == 0) ShowPage(modules.Title);   // модулей в архиве нет, их выбирают здесь
            Safe.Raise("кнопки изменились", ButtonsChanged);
            if (checking) return;
            if (live)
            {
                AddNewModules();
                LoadInfo();
                ThreadPool.QueueUserWorkItem(delegate { DeviceInfo.Save(InfoPath); });
            }
            timer.Interval = 200;
            timer.Tick += delegate { Tick(); };
            timer.Start();
            if (problem != null) data.Say(problem, Ui.Warn);
        }

        // Для проверок.
        internal string Titles { get { return string.Join("|", pages.ConvertAll(delegate(Page p) { return p.Title; }).ToArray()); } }
        internal Btn Elevate { get { return elevate; } }
        internal string Opened { get { return pages[page].Title; } }
        internal string Failed { get { return string.Join("|", loader.Files.FindAll(delegate(ModuleFile f) { return f.Problem != ""; }).ConvertAll(delegate(ModuleFile f) { return f.File + ": " + f.Problem; }).ToArray()); } }
        internal void Quit() { exiting = true; Close(); }

        // То, чем пользуются модули.
        public string Home { get { return home; } }
        public bool Admin { get { return admin; } }
        public long Boot { get { return boot; } }
        public bool Checking { get { return checking; } }
        public InputHub Hub { get { return hub; } }
        public Overlay Label { get { return overlay; } }
        public Monitoring Watch { get { return monitor; } }
        public List<ButtonBinding> Buttons { get { return config.Buttons; } }
        public event Action ButtonsChanged = delegate { };
        public void Assign(ButtonBinding b, string type, string value) { b.Action.Type = type; b.Action.Value = value; Save(); Safe.Raise("кнопки изменились", ButtonsChanged); }
        public void Warn(string text) { pages[Math.Max(0, page)].Say(text, Ui.Accent); }
        public void AddMetric(string id, string title, string group, string unit, Func<string> value)
        {
            Metric.Add(id, title, group, unit, value);
            config.Monitor.Repair();   // настройки прочитаны раньше модулей: новому показателю нужно место в каждом пресете
        }

        public void Later(Action what)
        {
            try { BeginInvoke(what); }
            catch (InvalidOperationException) { }   // окно закрывается
        }

        static Icon MakeIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (System.Drawing.Drawing2D.GraphicsPath p = Ui.Round(new RectangleF(0, 0, 31, 31), 8)) using (SolidBrush b = new SolidBrush(Ui.Accent)) g.FillPath(b, p);
                    g.FillPolygon(Brushes.White, new Point[] { new Point(18, 4), new Point(8, 18), new Point(15, 18), new Point(13, 28), new Point(24, 13), new Point(17, 13) });
                }
                return System.Drawing.Icon.FromHandle(bmp.GetHicon());
            }
        }

        public void AddPage(Glyph icon, Page p, bool minor)
        {
            int n = pages.Count;
            NavItem i = new NavItem(p.Title, icon, delegate { Go(n); });
            i.Minor = minor;
            p.Visible = false;
            pages.Add(p); nav.Add(i); side.Controls.Add(i);
            try { Controls.Add(p); }
            catch (Exception) { pages.Remove(p); nav.Remove(i); side.Controls.Remove(i); Controls.Remove(p); throw; }   // иначе номера страниц разошлись бы
        }

        readonly List<ModuleFile> broken = new List<ModuleFile>();   // о каких сбойных модулях уже сказали

        // Модуль остановился: программа работает дальше, но человек должен узнать, почему пропала часть функций.
        void TellBroken()
        {
            List<ModuleFile> now = loader.Files.FindAll(delegate(ModuleFile f) { return f.Want && f.Problem != "" && !broken.Contains(f); });
            if (now.Count == 0) return;
            broken.AddRange(now);
            modules.Fresh();
            string s = "Из-за ошибки не работают модули: " + string.Join(", ", now.ConvertAll(delegate(ModuleFile f) { return "«" + f.Name + "»"; }).ToArray()) + ". Всё остальное работает.";
            modules.Say(s, Ui.Warn);
            if (live && !checking) tray.ShowBalloonTip(5000, "Blaze Buttons", Ui.T(s), ToolTipIcon.Warning);
        }

        // Ошибка в потоке окна, например после нажатия. Раньше её было видно только в журнале, и казалось, что кнопка просто не работает.
        internal void Fault(Exception e)
        {
            ModuleFile f = loader.Blame(e);
            Warn((f == null ? "Не получилось из-за ошибки: " : "Ошибка модуля «" + f.Name + "»: ") + e.Message.TrimEnd('.') + ". Подробности в журнале.");
        }

        // Ошибка в фоновом потоке. Windows закрывает из-за неё всю программу, но если ошибся модуль, достаточно остановить его.
        // true: программу можно оставить, этот поток больше не нужен.
        internal bool Survives(Exception e)
        {
            if (e == null || !InvokeRequired || e is OutOfMemoryException || e is AccessViolationException || e is SEHException) return false;
            ModuleFile f = loader.Blame(e);
            if (f == null) return false;
            Later(delegate { if (f.Problem == "") ModuleLoader.Fail(f, e.Message); });
            return true;
        }

        public void Go(int n)
        {
            if (n == page) return;
            page = n;
            for (int i = 0; i < pages.Count; i++) { nav[i].On = i == n; nav[i].Invalidate(); int k = i; Safe.Run("показ страницы " + pages[k].Title, delegate { pages[k].Visible = k == n; }); }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (WindowState == FormWindowState.Minimized) return;
            int w = Ui.Px(212), m = Ui.Px(28);
            side.SetBounds(0, 0, w, ClientSize.Height);
            foreach (Page p in pages) { Page q = p; Safe.Run("размер страницы " + q.Title, delegate { q.SetBounds(w + m, 0, ClientSize.Width - w - 2 * m, ClientSize.Height); }); }
        }

        static string InfoPath { get { return Path.Combine(Path.GetDirectoryName(Log.FilePath), "device-info.txt"); } }

        void LoadInfo()
        {
            if (loadingInfo) return;
            loadingInfo = true;
            InBackground(delegate { return DeviceInfo.Overview(admin); }, delegate(List<InfoRow> rows) { loadingInfo = false; device.ShowInfo(rows); });
        }

        void LoadBattery()
        {
            nextBattery = DateTime.MaxValue;
            InBackground(DeviceInfo.BatteryNow, device.UpdateInfo);
        }

        void InBackground(Func<List<InfoRow>> read, Action<List<InfoRow>> show)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<InfoRow> rows = read();
                try { BeginInvoke((MethodInvoker)delegate { show(rows); nextBattery = DateTime.UtcNow.AddSeconds(5); }); }
                catch (InvalidOperationException) { }   // окно закрывается
            });
        }

        void OpenInfo()
        {
            if (File.Exists(InfoPath)) using (Process.Start("notepad.exe", "\"" + InfoPath + "\"")) { }
            else device.Say("Сведения ещё собираются, попробуйте через несколько секунд.", Ui.Warn);
        }

        void Save()
        {
            hub.SetBindings();
            if (checking) return;
            try { config.Save(configPath); }
            catch (Exception e) { pages[Math.Max(0, page)].Say("Настройки не сохранены: " + e.Message, Ui.Accent); Log.Write("ОШИБКА", "Сохранение: " + e); }
        }

        // Надписи на другом языке другой длины: раскладываем и рисуем всё заново.
        static void Relay(Control c)
        {
            foreach (Control x in c.Controls) Relay(x);
            c.PerformLayout(); c.Invalidate();
        }

        static string LowName(int percent) { return percent == 0 ? "Не предупреждать" : "На " + percent + "%"; }

        // Кнопка в «Настройках»: проверить или поставить найденное.
        void CheckNow()
        {
            if (release == null) { LookForNew(true); return; }
            Release r = release;
            int i = Sheet.Pick(this, "Поставить версию " + r.Version + "? Программа перезапустится.", new string[] { "Обновить", "Что нового", "Не сейчас" }, 0);
            if (i == 1 && Updates.Trusted(r.Page)) using (Process.Start(r.Page)) { }
            if (i != 0) return;
            options.Say("Загружаю версию " + r.Version + "…", Ui.Warn);
            Online(delegate { Updates.Fetch(r, home); return delegate
            {
                Version v = Updates.Install(home, Application.ExecutablePath, Updates.Current);
                Log.Write("ОБНОВЛЕНИЕ", "Поставлена версия " + v + ", прежняя в data\\previous");
                Restart(false, "Настройки");
            }; }, true);
        }

        // Раз в сутки или по кнопке. Уходит только обычный запрос к GitHub, без сведений об устройстве.
        void LookForNew(bool asked)
        {
            nextCheck = DateTime.UtcNow.AddDays(1);
            if (asked) options.Say("Спрашиваю GitHub…", Ui.Warn);
            bool ahead = config.Updates == 1 && !asked;
            Online(delegate
            {
                Release r = Updates.Latest();
                bool newer = r.Version > Updates.Current;
                if (newer && ahead) Updates.Fetch(r, home);
                List<CatalogItem> mods = null;
                try { mods = Updates.Modules(); }
                catch (UserException e) { Log.Write("ОШИБКА", "Обновления модулей: " + e.Message); }
                return delegate
                {
                    string extra = mods == null ? "" : ModuleNews(mods);
                    Log.Write("ОБНОВЛЕНИЕ", "На GitHub версия " + r.Version + ", здесь " + Updates.Current);
                    options.NewHint.Text = "версия " + Updates.Current + ", проверено в " + DateTime.Now.ToString("HH:mm"); options.NewHint.Invalidate();
                    if (!newer)
                    {
                        if (asked) options.Say("Стоит последняя версия, " + Updates.Current + "." + extra, extra == "" ? Ui.Good : Ui.Warn);
                        else if (extra != "") tray.ShowBalloonTip(5000, "Blaze Buttons", Ui.T(extra.Trim()), ToolTipIcon.Info);
                        return;
                    }
                    release = r;
                    options.Check.Text = "Обновить до " + r.Version; options.Check.Look = Look.Primary; options.PerformLayout(); options.Check.Invalidate();
                    string s = "Вышла версия " + r.Version + (ahead ? ". Она встанет при следующем запуске программы." : ". Поставить её можно в «Настройках».") + extra;
                    options.Say(s, Ui.Good);
                    if (!asked) tray.ShowBalloonTip(5000, "Blaze Buttons", Ui.T(s), ToolTipIcon.Info);
                };
            }, asked);
        }

        // У модулей свои версии, что из них обновить, выбирают на странице «Модули». Возвращает, что сказать человеку.
        string ModuleNews(List<CatalogItem> mods)
        {
            loader.Latest = new List<CatalogItem>(mods);
            modules.Fresh();
            mods.RemoveAll(delegate(CatalogItem i) { return loader.Can(i) != "Обновить" || loader.Skips(i); });
            if (mods.Count == 0) return "";
            string names = string.Join(", ", mods.ConvertAll(delegate(CatalogItem i) { return "«" + i.name + "» " + i.version; }).ToArray());
            Log.Write("ОБНОВЛЕНИЕ", "Новые версии модулей: " + names);
            return " Есть новые версии модулей: " + names + ". Выберите нужные на странице «Модули».";
        }

        // О модулях, появившихся в этой версии, только сообщаем. Сами скачиваем один: «Кнопки» до 5.1 были частью программы.
        internal void AddNewModules()
        {
            List<CatalogItem> own = ModuleLoader.OwnItems(), add = new List<CatalogItem>();
            if (config.Known == null) config.Known = fresh ? own.ConvertAll(delegate(CatalogItem i) { return i.file; }) : new List<string> { "Macros.dll", "Bench.dll", "Power.dll", "Game.dll", "Menu.dll", "Modes.dll" };
            List<string> offer = new List<string>();
            foreach (CatalogItem i in own)
            {
                if (config.Known.Contains(i.file)) continue;
                if (loader.Can(i) == "Установить" && i.file == "Buttons.dll") { add.Add(i); continue; }
                if (loader.Can(i) == "Установить") offer.Add("«" + i.name + "»");
                config.Known.Add(i.file);
            }
            Save();
            if (offer.Count > 0) tray.ShowBalloonTip(5000, "Blaze Buttons", Ui.T("Появились новые модули: " + string.Join(", ", offer.ToArray()) + ". Скачать их можно на странице «Модули»."), ToolTipIcon.Info);
            if (add.Count == 0) return;
            modules.Say("Скачиваю новые модули этой версии…", Ui.Warn);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<byte[]> got = add.ConvertAll<byte[]>(Updates.Module);
                    Later(delegate
                    {
                        try
                        {
                            for (int n = 0; n < add.Count; n++) { loader.Install(add[n], got[n]); config.Known.Add(add[n].file); }
                            Save();
                            Restart(false, pages[Math.Max(0, page)].Title);
                        }
                        catch (Exception e) { NotAdded(e); }
                    });
                }
                catch (Exception e) { Later(delegate { NotAdded(e); }); }
            });
        }

        void NotAdded(Exception e)
        {
            Log.Write("ОШИБКА", "Новые модули не скачаны: " + (e is UserException ? e.Message : e.ToString()));
            modules.Say("Новые модули не скачались: " + e.Message + ". Скачайте их здесь или перезапустите программу.", Ui.Warn);
            tray.ShowBalloonTip(5000, "Blaze Buttons", Ui.T("Не все модули новой версии скачались. Подробнее на странице «Модули»."), ToolTipIcon.Warning);
        }

        void Online(Func<Action> load, bool asked)
        {
            if (updating) return;
            updating = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Action then = null;
                Exception bad = null;
                try { then = load(); }
                catch (Exception e) { bad = e; }
                Later(delegate
                {
                    updating = false;
                    try { if (bad == null) then(); }
                    catch (Exception e) { bad = e; }
                    if (bad == null) return;
                    Log.Write("ОШИБКА", "Обновление: " + (bad is UserException ? bad.Message : bad.ToString()));
                    if (asked) options.Say("Не получилось: " + bad.Message + ".", Ui.Warn);
                });
            });
        }

        void WatchBattery()
        {
            if (DateTime.UtcNow < nextWatch) return;
            nextWatch = DateTime.UtcNow.AddSeconds(5);
            monitor.Battery.Read();
            string s = monitor.Battery.Warning(config.LowBattery.Value, Charger.On());
            if (s == null) return;
            Log.Write("БАТАРЕЯ", s);
            overlay.Alert(s, monitor.Battery.Percent <= 10 ? Ui.Accent : Ui.Warn);
        }

        void Tick()
        {
            if (live) WatchBattery();
            if (live && config.Updates != 2 && DateTime.UtcNow > nextCheck) LookForNew(false);
            bool shown = Visible && WindowState != FormWindowState.Minimized;
            for (int i = 0; i < pages.Count; i++) pages[i].Open = shown && i == page;
            monitor.Watched = shown && pages[page] == data;
            monitor.Tick();
            if (monitor.Watched) data.Tick();
            loader.Tick();
            TellBroken();
            if (Visible && pages[page] == device && DateTime.UtcNow > nextBattery) LoadBattery();
            if (options.Debug.Checked != Log.Debug) { filling = true; options.Debug.Checked = Log.Debug; filling = false; }
        }

        void SetDebug(bool on) { Log.SetDebug(on); filling = true; options.Debug.Checked = on; filling = false; }

        void OnLogLine(string s)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke((MethodInvoker)delegate { if (Visible) options.AddLine(s); }); }
            catch (InvalidOperationException) { }   // окно закрывается
        }

        static bool IsAdmin()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        // Перезапуск с прежними правами или с правами администратора, затем откроется та же страница.
        public void Restart(bool asAdmin, string title)
        {
            ProcessStartInfo p = new ProcessStartInfo(Application.ExecutablePath, "--wait" + (startHidden ? " --tray" : "") + " --page \"" + title.Replace("\"", "") + "\"");
            p.UseShellExecute = true; if (asAdmin) p.Verb = "runas";
            try { using (Process.Start(p)) { } }
            catch (System.ComponentModel.Win32Exception) { pages[page].Say("Запуск от администратора отменён.", Ui.Warn); return; }
            exiting = true;
            Close();
        }

        static bool GetAutostart()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null;
        }

        void SetAutostart(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --tray");
                else k.DeleteValue(RunName, false);
            Log.Write("НАСТРОЙКА", "Автозапуск " + (on ? "включён" : "выключен"));
        }

        // Задача помнит путь к файлу, поэтому после обновления её нужно переписать.
        // Самопроверка на настоящем экране: показывает каждый пресет, снимает только его область и выходит. Настройки не сохраняет.
        public void Check(string folder)
        {
            int n = 0;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 3000;
            MonitorSettings s = config.Monitor;
            s.On = false;
            Shown += delegate { t.Start(); };
            t.Tick += delegate
            {
                try
                {
                    if (n == 0) { Go(0); Shot(Bounds, folder, "page"); ShowPage("Настройки"); Shot(Bounds, folder, "settings"); WindowState = FormWindowState.Minimized; overlay.Alert("Батарея 20%, хватит примерно на 35 мин", Ui.Warn); Shot(overlay.Bounds, folder, "battery"); }
                    else if (s.On) foreach (Form w in Application.OpenForms) if (w is MonitorWindow && w.Visible) Shot(w.Bounds, folder, "preset" + (s.Current + 1) + "-" + n);
                    if (n++ < s.Presets.Count + 1) { monitor.Step(); return; }
                }
                catch (Exception e) { Log.Write("ОШИБКА", "Проверка: " + e); Environment.ExitCode = 1; }
                t.Stop(); exiting = true; Close();
            };
        }

        static void Shot(Rectangle r, string folder, string name)
        {
            for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(30); }
            using (Bitmap b = new Bitmap(r.Width, r.Height))
            {
                using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);
                b.Save(Path.Combine(folder, "check-" + name + ".png"));
            }
            Log.Write("ПРОВЕРКА", name + " " + r);
        }

        void RefreshAdminStart()
        {
            if (!live || !IsAdmin()) return;
            string exe = Application.ExecutablePath;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Autostart.Create(exe); }
                catch (Exception e) { Log.Write("ОШИБКА", "Автозапуск от администратора: " + e.Message); }
            });
        }

        void SetAdminStart(bool on)
        {
            try { if (on) Autostart.Create(Application.ExecutablePath); else Autostart.Delete(); }
            catch (Exception e)
            {
                Log.Write("ОШИБКА", "Автозапуск от администратора: " + e.Message);
                options.Say("Не получилось изменить автозапуск: " + e.Message, Ui.Accent);
                filling = true; options.Admin.Checked = !on; filling = false;
                return;
            }
            config.AdminStart = on;
            Save();
            SetAutostart(!on);   // два автозапуска сразу мешали бы друг другу
            filling = true; options.Auto.Checked = true; options.Auto.Enabled = !on; filling = false;
            Log.Write("НАСТРОЙКА", "Автозапуск от администратора " + (on ? "включён" : "выключен"));
            options.Say(on ? "Готово: пресеты будут работать сразу после входа в Windows." : "Автозапуск снова обычный, без прав администратора.");
        }

        public void ShowPage(string title) { int n = pages.FindIndex(delegate(Page p) { return p.Title.Replace("\"", "") == title.Replace("\"", ""); }); if (n >= 0) Go(n); }

        void Reveal() { startHidden = false; Show(); WindowState = FormWindowState.Maximized; Activate(); }

        protected override void SetVisibleCore(bool value) { base.SetVisibleCore(value && !startHidden); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                tray.ShowBalloonTip(3000, "Blaze Buttons", Ui.T("Программа продолжает работать. Полностью закрыть её можно в «Настройках»."), ToolTipIcon.Info);
                return;
            }
            tray.Visible = false;
            timer.Stop();
            Log.Line -= OnLogLine;
            loader.Stop();
            hub.Dispose();
            overlay.Dispose();
            monitor.Dispose();
            base.OnFormClosing(e);
            Application.ExitThread();
        }
    }

    // Режим устройства: код сообщает модуль кнопок, надписью управляет модуль режимов.
    class ConsoleState : IConsole
    {
        readonly OverlaySettings settings;
        readonly Overlay label;
        readonly Action save;
        readonly long boot;
        int mode;
        bool sure;
        public event Action ModeChanged = delegate { };
        public event Action<bool> PadChanged = delegate { };

        public ConsoleState(OverlaySettings s, long bootTime, Overlay o, Action saveConfig) { settings = s; boot = bootTime; label = o; save = saveConfig; mode = s.KnownCode(boot); }

        public OverlaySettings Settings { get { return settings; } }
        public int Mode { get { return mode; } }
        public bool Sure { get { return sure; } }
        public void Show(bool flash) { label.Modes = true; label.Display(mode, sure, flash); }
        public void Save() { settings.Repair(); save(); }
        public void SetPad(bool mouse) { Safe.Raise("стики", PadChanged, mouse); }

        public void SetMode(int code)
        {
            if (PerfMode.Index(code) < 0) return;
            settings.Repair();
            Log.Write("РЕЖИМ", code.ToString("X2") + " " + settings.Names[PerfMode.Index(code)]);
            mode = code; sure = true;
            settings.LastCode = code; settings.LastBoot = boot;
            save();
            Safe.Raise("смена режима", ModeChanged);
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
            if (Array.IndexOf(args, "--adlx") >= 0)
            {
                using (StreamWriter w = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false))) { w.AutoFlush = true; Adlx.Work(w, args); }
                return 0;
            }
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            if (args.Length >= 3 && args[0] == OtherProcess.Key)
                using (StreamWriter w = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false))) { w.AutoFlush = true; return OtherProcess.Work(dir, args, w); }
            bool first;
            using (Mutex one = new Mutex(false, "Local\\BlazeButtons"))
            {
                try { first = one.WaitOne(Array.IndexOf(args, "--wait") >= 0 ? 5000 : 0); }
                catch (AbandonedMutexException) { first = true; }
                if (!first) { Lang.Set(Lang.SystemEnglish()); MessageBox.Show(Ui.T("Blaze Buttons уже работает. Значок находится рядом с часами."), "Blaze Buttons"); return 0; }
                if (windows) Native.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Log.Start(Path.Combine(dir, "logs"));
                Log.Write("СТАРТ", "Blaze Buttons " + Assembly.GetExecutingAssembly().GetName().Version + ", " + Environment.OSVersion + ", x64=" + Environment.Is64BitProcess);
                MainForm f = null;
                AppDomain.CurrentDomain.UnhandledException += delegate(object o, UnhandledExceptionEventArgs e)
                {
                    Log.Write("СБОЙ", "" + e.ExceptionObject);
                    // Программа закроется, как только этот метод вернётся. Поток модуля оставляем здесь навсегда, остальное работает дальше.
                    if (f != null && f.Survives(e.ExceptionObject as Exception)) { Thread.CurrentThread.IsBackground = true; Thread.Sleep(Timeout.Infinite); }
                    Log.Stop(); MessageBox.Show(Ui.T("Программа остановилась из-за ошибки. Подробности в журнале:\n") + Log.FilePath, "Blaze Buttons");
                };
                Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { Log.Write("СБОЙ", "" + e.Exception); if (f != null) f.Fault(e.Exception); };
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Ui.Setup(g.DpiX, Screen.PrimaryScreen.WorkingArea.Size);
                if (Array.IndexOf(args, "--check") < 0 && File.Exists(Updates.Ready(dir) + ".txt"))
                    try
                    {
                        Version v = Updates.Install(dir, Application.ExecutablePath, Updates.Current);
                        Log.Write("ОБНОВЛЕНИЕ", "Поставлена версия " + v + ", прежняя в data\\previous");
                        using (Process.Start(Application.ExecutablePath, "--wait" + (Array.IndexOf(args, "--tray") >= 0 ? " --tray" : ""))) { }
                        Log.Stop();
                        one.ReleaseMutex();
                        return 0;
                    }
                    catch (Exception e) { Log.Write("ОШИБКА", "Обновление: " + e); }   // работаем на прежней версии
                int check = Array.IndexOf(args, "--check"), open = Array.IndexOf(args, "--page");
                f = new MainForm(dir, Array.IndexOf(args, "--tray") >= 0, windows, check >= 0);
                if (open >= 0 && open + 1 < args.Length) f.ShowPage(args[open + 1]);
                if (check >= 0) f.Check(check + 1 < args.Length ? args[check + 1] : Path.Combine(dir, "logs"));
                Application.Run(f);
                Log.Write("СТОП", "Выход");
                Log.Stop();
                one.ReleaseMutex();
            }
            return 0;
        }
    }
}
