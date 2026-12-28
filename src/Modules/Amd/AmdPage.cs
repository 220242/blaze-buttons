// Модуль «AMD»: функции драйвера Radeon на одной странице, в быстром меню и на кнопках.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("AMD")]
[assembly: AssemblyDescription("Функции драйвера Radeon: предел FPS, генерация кадров AFMF, Chill, Anti-Lag, резкость, Vari-Bright")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace BlazeButtons.Amd
{
    public class AmdSettings { public bool Warned { get; set; } }   // с предупреждением об Anti-Lag согласились

    public class AmdModule : Module
    {
        // Что можно переключить кнопкой и в быстром меню: имя, полное название, короткое.
        static readonly string[,] Toggles = { { "frames", "Генерация кадров AFMF", "AFMF" }, { "chill", "Radeon Chill", "Chill" }, { "lag", "Anti-Lag", "Anti-Lag" }, { "sharp", "Резкость", "Резкость" }, { "limit", "Ограничение FPS", "Предел FPS" } };
        internal static Func<IHost, string[], IList<string>> Run = delegate(IHost h, string[] a) { return h.RunApart(a); };   // заменяется в проверках
        DriverLink radeon;
        AmdPage page;
        bool open;
        public override string Id { get { return "amd"; } }

        public override void Start(IHost host)
        {
            radeon = new DriverLink(host);
            page = new AmdPage(radeon);
            host.AddPage(Glyph.Card, page);
            ActionKind k = new ActionKind();
            k.Type = "amd"; k.OnWindow = true;
            List<ActionItem> items = new List<ActionItem>();
            for (int i = 0; i < Toggles.GetLength(0); i++)
            {
                string name = Toggles[i, 0];
                items.Add(new ActionItem("AMD, " + Toggles[i, 1] + ": вкл или выкл", "amd", name));
                QuickItem q = new QuickItem();
                q.Title = Toggles[i, 2];
                q.Can = delegate { return radeon.State[name].Ok; };
                q.On = delegate { return radeon.State[name].On; };
                q.Toggle = delegate { Toggle(name); };
                if (i == 0) q.Opened = delegate { radeon.Send("", 0); };   // одного чтения хватает на все
                radeon.Changed += q.Fresh;
                host.AddQuick(q);
            }
            k.Items = delegate { return items; };
            k.Run = Toggle;
            host.AddActions(k);
        }

        // Из игры: предупреждение показать негде, поэтому до согласия Anti-Lag не включаем.
        void Toggle(string name)
        {
            if (name == "lag" && !radeon.Settings.Warned && !radeon.State["lag"].On) { radeon.Host.Note("Anti-Lag: сначала включите его на странице «AMD», там предупреждение об античитах", Ui.Warn); return; }
            radeon.Send(name + "=!", 0, name);
        }

        // Отдельный процесс.
        public override void Apart(TextWriter output, string[] args)
        {
            try { Driver.Work(output, args); }
            catch (Exception e) { output.WriteLine(e.Message); }
        }

        public override void Tick()
        {
            if (page.Open && !open) radeon.Send("", 0);
            open = page.Open;
            if (page.IsHandleCreated || radeon.Host.Window.IsHandleCreated) radeon.Tick();
        }
    }

    // Очередь команд драйверу и последнее известное состояние. Всё в потоке окна, сам драйвер в другом процессе.
    class DriverLink
    {
        public readonly IHost Host;
        public readonly AmdSettings Settings;
        public State State = new State();
        public string Asked = "";          // последние выполненные команды
        public bool Waiting { get { return args.Count > 0; } }
        public event Action Changed = delegate { };
        readonly Dictionary<string, string> args = new Dictionary<string, string>();
        bool busy;
        string announce = "";
        DateTime applyAt = DateTime.MaxValue;

        public DriverLink(IHost h) { Host = h; Settings = h.Load<AmdSettings>(); }

        // Разные команды складываем вместе, одинаковые заменяем последней. wait: ползунок ещё двигают. tell: показать итог поверх игры.
        public void Send(string command, int wait, string tell = "")
        {
            int i = command.IndexOf('=');
            if (i > 0) args[command.Substring(0, i)] = command;
            if (tell != "") announce = tell;
            applyAt = DateTime.UtcNow.AddMilliseconds(wait);
        }

        public void Tick()
        {
            if (busy || DateTime.UtcNow < applyAt) return;
            applyAt = DateTime.MaxValue; busy = true;
            string[] a = new List<string>(args.Values).ToArray();
            args.Clear();
            string tell = announce;
            announce = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                State s = new State();
                try { foreach (string line in AmdModule.Run(Host, a)) s.Take(line); }
                catch (UserException e) { s.Problem = e.Message; }
                Host.Ui(delegate { Done(s, string.Join(" ", a), tell); });
            });
        }

        void Done(State s, string asked, string tell)
        {
            busy = false;
            State = s; Asked = asked;
            string log = asked == "" ? "чтение" : asked;
            foreach (string n in State.Names) { Feature f = s[n]; log += ", " + n + " " + (!f.Ok ? "нет" : f.On ? "вкл" : "выкл") + (f.Values.Length == 0 ? "" : " " + string.Join("/", Array.ConvertAll(f.Values, delegate(int v) { return v.ToString(); }))); }
            Host.Log(log + (s.Problem == "" ? "" : ". " + s.Problem));
            if (tell != "") Host.Note(s.Problem != "" ? s.Problem : Text(tell), s.Problem != "" || !s[tell].Ok ? Ui.Warn : s[tell].On ? Ui.Good : Ui.Text);
            Changed();
        }

        // Состояние словами, для надписи поверх игры и строки внизу страницы.
        public string Text(string name)
        {
            Feature f = State[name];
            string title = name == "frames" ? "Генерация кадров" : name == "chill" ? "Chill" : name == "lag" ? "Anti-Lag" : name == "sharp" ? "Резкость" : name == "vari" ? "Vari-Bright" : "Предел FPS";
            if (!f.Ok) return title + ": драйвер не поддерживает";
            return title + ": " + (!f.On ? "выключено" : name == "chill" ? f[0] + "–" + f[1] + " FPS" : name == "limit" ? f[0].ToString() : name == "sharp" ? f[0] + "%" : "включено");
        }
    }

    class AmdPage : Page
    {
        static readonly string[] ModeNames = { "Качество", "Поиск движения", "Быстрые сцены", "Способ" }, Levels = { "Самая яркая картинка", "Ярче", "Поровну", "Экономнее", "Больше всего экономии" };
        static readonly string[][] ModeValues = { new string[] { "авто", "лучше картинка", "меньше нагрузка" }, new string[] { "авто", "обычный", "усиленный" }, new string[] { "повторять кадр", "смешивать кадры" }, new string[] { "авто", "улучшенный", "обычный" } };
        readonly DriverLink radeon;
        readonly Card motion = new Card(), look = new Card();
        readonly Dictionary<string, Switch> switches = new Dictionary<string, Switch>();
        readonly Dictionary<string, string> subs = new Dictionary<string, string>();
        readonly Slider limit, low, high, sharp;
        readonly Choice modes = new Choice(), level = new Choice();
        bool filling;

        public AmdPage(DriverLink r) : base("Функции AMD", "AMD")
        {
            radeon = r;
            limit = Line(motion, "Предел", 20, 120, 60, "FPS", "limitfps");
            low = Line(motion, "Не ниже", 30, 120, 40, "FPS", "chillmin");
            high = Line(motion, "Не выше", 30, 120, 60, "FPS", "chillmax");
            sharp = Line(look, "Сила", 0, 100, 50, "%", "sharpness");
            Flip(motion, "limit", "Ограничить FPS", "меньше нагрев и шум");
            Flip(motion, "frames", "Генерация кадров AFMF", "плавнее, но отклик не быстрее; лучше от 60 FPS");
            Flip(motion, "chill", "Radeon Chill", "без движения снижает FPS, бережёт батарею");
            Flip(motion, "lag", "Anti-Lag", "быстрее отклик; с Chill не работает. Есть риск с античитами");
            Flip(look, "sharp", "Резкость", "полезна в 720p и 900p");
            Flip(look, "vari", "Vari-Bright", "меняет яркость и контраст ради батареи");
            modes.Click += delegate { Modes(); };
            level.Click += delegate
            {
                int i = Sheet.Pick(FindForm(), "Что важнее для Vari-Bright", Levels, radeon.State["vari"][0]);
                if (i >= 0) radeon.Send("varilevel=" + i, 0);
            };
            motion.Controls.Add(modes); look.Controls.Add(level);
            Controls.AddRange(new Control[] { motion, look });
            radeon.Changed += Fill;
            Fill();
            Say("Спрашиваю драйвер AMD…", Ui.Warn);
        }

        Slider Line(Card card, string title, int lo, int hi, int v, string unit, string command)
        {
            Slider s = new Slider(title, lo, hi, v, unit);
            s.Lead = 96; s.Color = Ui.Cool;
            s.Changed += delegate { if (!filling) radeon.Send(command + "=" + s.Value, 700); };   // пишем, когда ползунок остановился
            card.Controls.Add(s);
            return s;
        }

        void Flip(Card card, string name, string title, string sub)
        {
            Switch s = new Switch(title, sub);
            subs[name] = sub;
            s.Changed += delegate
            {
                if (filling) return;
                if (name == "lag" && s.Checked && !Agree()) { filling = true; s.Checked = false; filling = false; return; }
                radeon.Send(name + "=" + (s.Checked ? 1 : 0), 0);
            };
            switches[name] = s; card.Controls.Add(s);
        }

        bool Agree()
        {
            if (radeon.Settings.Warned) return true;
            if (Sheet.Pick(FindForm(), "Античит: прошлая функция AMD, Anti-Lag+, приводила к блокировкам в Counter-Strike 2, и AMD её отключила. Это другая функция, обычный Anti-Lag, но с античитами мы её не проверяли.", new string[] { "Понимаю, включить", "Отмена" }, 1) != 0) return false;
            radeon.Settings.Warned = true; radeon.Host.Save(radeon.Settings);
            return true;
        }

        void Modes()
        {
            Feature m = radeon.State["modes"];
            List<string> names = new List<string>();
            for (int i = 0; i < ModeNames.Length; i++) names.Add(ModeNames[i] + ": " + Mode(m, i));
            int n = Sheet.Pick(FindForm(), "Режимы генерации кадров", names, -1);
            if (n < 0) return;
            int v = Sheet.Pick(FindForm(), ModeNames[n], ModeValues[n], m[n]);
            if (v >= 0) radeon.Send(Driver.ModeKeys[n] + "=" + v, 0);
        }

        static string Mode(Feature m, int i) { return m[i] >= 0 && m[i] < ModeValues[i].Length ? ModeValues[i][m[i]] : "неизвестно"; }

        static void Put(Slider s, Feature f, int i) { s.Enabled = f.Ok; if (f.Ok && f[i] >= 0) { s.Value = f[i]; s.Note(s.Value == f[i] ? "" : "сейчас " + f[i]); } }

        void Fill()
        {
            State s = radeon.State;
            bool again = radeon.Waiting;   // пока ждали ответа, человек уже изменил что-то ещё
            if (!again)
            {
                filling = true;
                foreach (KeyValuePair<string, Switch> p in switches)
                {
                    Feature f = s[p.Key];
                    p.Value.Enabled = f.Ok; p.Value.Checked = f.On; p.Value.Sub = f.Ok || s.Problem != "" ? subs[p.Key] : "драйвер не поддерживает"; p.Value.Invalidate();
                }
                Put(limit, s["limit"], 0); Put(low, s["chill"], 0); Put(high, s["chill"], 1); Put(sharp, s["sharp"], 0);
                filling = false;
            }
            Feature m = s["modes"], v = s["vari"];
            modes.Enabled = m.Ok; modes.Text = m.Ok ? "Качество: " + Mode(m, 0) : "Режимы: драйвер не даёт менять"; modes.Invalidate();
            level.Enabled = v.Ok; level.Text = v.Ok && v[0] >= 0 ? Levels[v[0]] : "Уровень неизвестен"; level.Invalidate();
            if (s.Problem != "") { Say(s.Problem.TrimEnd('.') + ".", Ui.Warn); return; }
            string name = radeon.Asked.Split(' ')[0].Split('=')[0];
            foreach (string n in State.Names) if (n != "modes" && name.StartsWith(n)) { Say(radeon.Text(n) + "."); return; }
            Say("Настройки драйвера действуют во всех играх, как в программе AMD. Уже запущенную игру иногда нужно перезапустить.");
        }

        protected override void Arrange(int width, int height)
        {
            int m = Ui.Px(24), y = Ui.Px(Top0), h = Ui.Px(64), left = (width - 2 * m) * 48 / 100, x = m + left + Ui.Px(32), w = width - m - x, p = Ui.Px(10), ch = Ui.Px(46);
            Put(motion, 0, y, width, 5 * h + 2 * p);
            Put(switches["limit"], m, p, left, h); Put(limit, x, p, w, h);
            Put(switches["frames"], m, p + h, left, h); Put(modes, x, p + h + (h - ch) / 2, w, ch);
            Put(switches["chill"], m, p + 2 * h, left, h); Put(low, x, p + 2 * h, w, h); Put(high, x, p + 3 * h, w, h);
            Put(switches["lag"], m, p + 4 * h, width - 2 * m, h);
            y += motion.Height + Ui.Px(Gap);
            Put(look, 0, y, width, 2 * h + 2 * p);
            Put(switches["sharp"], m, p, left, h); Put(sharp, x, p, w, h);
            Put(switches["vari"], m, p + h, left, h); Put(level, x, p + h + (h - ch) / 2, w, ch);
        }
    }
}
