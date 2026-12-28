using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Игра")]
[assembly: AssemblyDescription("Автомощность под заданный FPS, ограничение FPS и генерация кадров драйвера AMD")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("5.1.0.0")]
[assembly: AssemblyFileVersion("5.1.0.0")]

namespace BlazeButtons.Play
{
    public class GameSettings { public int Target { get; set; } }

    public class GameModule : Module
    {
        AutoPilot pilot;
        GamePage page;
        bool open;
        public override string Id { get { return "game"; } }

        public override void Start(IHost host)
        {
            pilot = new AutoPilot(host);
            string exe = Application.ExecutablePath;
            page = new GamePage(pilot, delegate(string a) { return Adlx.Run(exe, a); });
            host.AddPage(Glyph.Game, page);
            if (!pilot.Possible) return;
            host.Share(pilot);
            host.AddAction("auto", "Автомощность: вкл или выкл", delegate { pilot.On = !pilot.On; });
        }

        public override void Tick()
        {
            pilot.Tick();
            if (page.Open && !open) page.Read();
            open = page.Open;
            if (page.IsHandleCreated) page.Tick();
        }
    }

    // Автомощность: связывает счётчик кадров и модуль «Мощность».
    class AutoPilot : IAutoPower
    {
        readonly IHost host;
        readonly IPower power;   // null: модуль «Мощность» выключен
        readonly GameSettings settings;
        AutoPower auto;          // null, если автомощность выключена
        int written, refusals;   // что записано в процессор и сколько раз подряд он показал другое
        double lastFps;
        DateTime next, saveAt = DateTime.MaxValue;
        public event Action Changed = delegate { };

        public AutoPilot(IHost h)
        {
            host = h; power = h.Find<IPower>(); settings = h.Load<GameSettings>();
            if (settings.Target < AutoPower.MinTarget || settings.Target > AutoPower.MaxTarget) settings.Target = 40;
            if (power == null) return;
            power.Reading += delegate(PowerReading r) { Check(r); };
            power.Manual += delegate { if (auto == null) return; Off("выключена: мощность выбрана вручную"); };
            h.Game.Failed += delegate { if (auto == null) return; Off("выключена: кадры не считаются"); power.AutoStop(); };
            h.Game.AddNote(delegate
            {
                if (auto == null) return null;
                GameNote n = new GameNote();
                n.Text = "цель " + Target; n.Latin = "target " + Target; n.Color = Ok ? Ui.Dim : Ui.Warn;
                return n;
            });
        }

        public bool Possible { get { return power != null; } }
        public int Least { get { return AutoPower.MinTarget; } }
        public int Most { get { return AutoPower.MaxTarget; } }

        // Включение не запоминаем: после перезагрузки программа сама мощность не меняет.
        public bool On
        {
            get { return auto != null; }
            set
            {
                if (value == (auto != null) || power == null) return;
                string problem = value ? power.Problem() : null;
                if (problem != null) { host.Game.Flash(problem, Ui.Warn, 4); Changed(); return; }
                if (!value) { Off("выключена"); power.AutoStop(); return; }
                host.Log("Автомощность включена, цель " + Target + " FPS");
                auto = new AutoPower(Target, power.LimitW); written = refusals = 0;
                Watch(true);
                power.AutoStart(Target);
                Changed();
            }
        }

        void Watch(bool on) { host.Game.Need(this, on); power.Watch(this, on); }
        void Off(string why) { auto = null; Watch(false); host.Log("Автомощность " + why); Changed(); }

        public int Target
        {
            get { return settings.Target; }
            set
            {
                if (settings.Target == value) return;
                settings.Target = value;
                if (auto != null) auto.Retarget(value);
                saveAt = DateTime.UtcNow.AddMilliseconds(700);   // ползунок меняет настройку много раз подряд
                Changed();
            }
        }

        public bool Ok { get { return auto == null || auto.W < AutoPower.MaxW || lastFps <= 0 || lastFps >= Target * 0.97; } }
        public string Text
        {
            get
            {
                return power == null ? "Автомощности нужен модуль «Мощность»."
                    : auto == null ? "Автомощность выключена, действует выбранный пресет."
                    : !Ok ? "На " + AutoPower.MaxW + " Вт выходит меньше " + Target + " FPS: снизьте цель или графику в игре."
                    : "Сейчас " + auto.W + " Вт для " + Target + " FPS.";
            }
        }

        // Процессор мог вернуть свои пределы. Пробуем ещё, но не бесконечно.
        void Check(PowerReading l)
        {
            if (auto == null || written == 0) return;
            if (Math.Abs(l.LimitW - written) < 1) { refusals = 0; return; }
            if (++refusals < 6) { written = 0; return; }
            Off("выключена: процессор держит " + l.LimitW + " Вт");
            host.Game.Flash("Автомощность выключена: процессор не принимает ватты", Ui.Warn, 5);
        }

        public void Tick()
        {
            DateTime now = DateTime.UtcNow;
            if (now >= saveAt) { saveAt = DateTime.MaxValue; host.Save(settings); }
            if (auto == null) return;
            if (written != auto.W && power.AutoWrite(auto.W)) written = auto.W;
            if (now < next) return;
            next = now.AddMilliseconds(500);
            bool ok = Ok;
            double fps = host.Game.Fps;
            lastFps = host.Game.FullScreen ? fps : 0;   // по рабочему столу и браузеру мощность не подбираем
            int was = auto.W;
            if (auto.Reading(lastFps, now.ToFileTimeUtc()) != 0) { host.Log(fps.ToString("0.0") + " FPS, " + was + " -> " + auto.W + " Вт"); Changed(); }
            else if (ok != Ok) Changed();
        }
    }

    // «Игра»: автомощность и функции драйвера AMD.
    class GamePage : Page
    {
        readonly AutoPilot monitor;
        readonly Func<string, AmdState> amd;
        readonly Card powerCard = new Card(), amdCard = new Card();
        readonly Caption amdTitle = new Caption("Драйвер AMD", 18, true, Ui.Text, false),
            amdHint = new Caption("Действует во всех играх, как в программе AMD. Уже запущенную игру иногда нужно перезапустить.", 14, false, Ui.Dim, false);
        readonly Switch auto = new Switch("Автомощность", "держать заданный FPS наименьшими ваттами: тише, холоднее, дольше от батареи"),
            limit = new Switch("Ограничить FPS", "с тем же числом, что и цель, автомощность работает ровнее"),
            frames = new Switch("Генерация кадров AFMF 2", "картинка плавнее, отклик не быстрее; лучше от 60 FPS");
        readonly Slider target, fps;
        bool filling, busy;
        DateTime applyAt = DateTime.MaxValue;
        string args = "";

        public GamePage(AutoPilot m, Func<string, AmdState> run) : base("Игра")
        {
            monitor = m; amd = run;
            target = new Slider("Цель", AutoPower.MinTarget, AutoPower.MaxTarget, m.Target, "FPS");
            fps = new Slider("Предел", AutoPower.MinTarget, AutoPower.MaxTarget, 60, "FPS");
            target.Color = Ui.Good; fps.Color = Ui.Cool;
            auto.Changed += delegate { if (!filling) monitor.On = auto.Checked; };
            target.Changed += delegate { if (!filling) monitor.Target = target.Value; };
            limit.Changed += delegate { if (!filling) Send("limit=" + (limit.Checked ? fps.Value : 0), 0); };
            fps.Changed += delegate { if (!filling && limit.Checked) Send("limit=" + fps.Value, 700); };   // пишем, когда ползунок остановился
            frames.Changed += delegate { if (!filling) Send("frames=" + (frames.Checked ? 1 : 0), 0); };
            powerCard.Controls.AddRange(new Control[] { auto, target });
            amdCard.Controls.AddRange(new Control[] { amdTitle, amdHint, limit, fps, frames });
            Controls.AddRange(new Control[] { powerCard, amdCard });
            monitor.Changed += Refill;
            auto.Enabled = target.Enabled = m.Possible;
            Refill();
            limit.Enabled = fps.Enabled = frames.Enabled = false;
        }

        void Refill()
        {
            filling = true;
            auto.Checked = monitor.On; target.Value = monitor.Target;
            filling = false;
            Say(monitor.Text, monitor.Ok ? Ui.Good : Ui.Warn);
        }

        protected override void Arrange(int width, int height)
        {
            int m = Ui.Px(24), y = Ui.Px(Top0), w = width - 2 * m, h = Ui.Px(64);
            Put(powerCard, 0, y, width, 2 * h + Ui.Px(20));
            Put(auto, m, Ui.Px(10), w, h); Put(target, m, Ui.Px(10) + h, w, h);
            y += powerCard.Height + Ui.Px(Gap);
            Put(amdCard, 0, y, width, 3 * h + Ui.Px(84));
            Put(amdTitle, m, Ui.Px(14), w, Ui.Px(26)); Put(amdHint, m, Ui.Px(42), w, Ui.Px(22));
            Put(limit, m, Ui.Px(72), w, h); Put(fps, m, Ui.Px(72) + h, w, h); Put(frames, m, Ui.Px(72) + 2 * h, w, h);
        }

        public void Read() { Send("", 0); }

        // Команды разного вида складываем вместе, одинаковые заменяем последней.
        void Send(string a, int wait)
        {
            if (a != "")
            {
                List<string> keep = new List<string>();
                foreach (string s in args.Split(' ')) if (s != "" && s.Split('=')[0] != a.Split('=')[0]) keep.Add(s);
                keep.Add(a);
                args = string.Join(" ", keep.ToArray());
            }
            applyAt = DateTime.UtcNow.AddMilliseconds(wait);
        }

        public void Tick()
        {
            if (busy || DateTime.UtcNow < applyAt) return;
            applyAt = DateTime.MaxValue; busy = true;
            string a = args;
            args = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                AmdState s = amd(a);
                try { BeginInvoke((MethodInvoker)delegate { Show(s, a); }); }
                catch (InvalidOperationException) { }   // окно закрывается
            });
        }

        void Show(AmdState s, string asked)
        {
            busy = false;
            bool again = args != "";   // пока ждали ответа, человек уже изменил что-то ещё
            limit.Enabled = fps.Enabled = s.LimitOk; frames.Enabled = s.FramesOk;
            if (!again)
            {
                filling = true;
                limit.Checked = s.LimitOn; frames.Checked = s.FramesOn;
                if (s.Fps > 0) fps.Value = s.Fps;
                filling = false;
            }
            if (s.Problem != "") Say("AMD: " + s.Problem + ".", Ui.Warn);
            else if (asked != "") Say("Драйвер AMD: ограничение FPS " + (s.LimitOn ? s.Fps.ToString() : "выключено") + ", генерация кадров " + (s.FramesOn ? "включена" : "выключена") + ".");
        }
    }
}
