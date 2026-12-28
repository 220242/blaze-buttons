using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Автомощность")]
[assembly: AssemblyDescription("Автомощность: держит заданный FPS наименьшими ваттами")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("5.3.0.0")]
[assembly: AssemblyFileVersion("5.3.0.0")]

namespace BlazeButtons.Play
{
    public class GameSettings { public int Target { get; set; } }

    public class GameModule : Module
    {
        AutoPilot pilot;
        public override string Id { get { return "game"; } }

        public override void Start(IHost host)
        {
            pilot = new AutoPilot(host);
            host.AddPage(Glyph.Game, new GamePage(pilot));
            if (!pilot.Possible) return;
            host.Share(pilot);
            host.AddAction("auto", "Автомощность: вкл или выкл", delegate { pilot.On = !pilot.On; });
        }

        public override void Tick() { pilot.Tick(); }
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

    class GamePage : Page
    {
        readonly AutoPilot monitor;
        readonly Card card = new Card();
        readonly Switch auto = new Switch("Автомощность", "держать заданный FPS наименьшими ваттами: тише, холоднее, дольше от батареи");
        readonly Slider target;
        readonly Caption hint = new Caption("Ограничение FPS с тем же числом помогает автомощности работать ровнее. Оно и генерация кадров теперь в модуле «AMD».", 15, false, Ui.Dim, true);
        bool filling;

        public GamePage(AutoPilot m) : base("Автомощность")
        {
            monitor = m;
            target = new Slider("Цель", AutoPower.MinTarget, AutoPower.MaxTarget, m.Target, "FPS");
            target.Color = Ui.Good;
            auto.Changed += delegate { if (!filling) monitor.On = auto.Checked; };
            target.Changed += delegate { if (!filling) monitor.Target = target.Value; };
            card.Controls.AddRange(new Control[] { auto, target, hint });
            Controls.Add(card);
            monitor.Changed += Refill;
            auto.Enabled = target.Enabled = m.Possible;
            Refill();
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
            int m = Ui.Px(24), w = width - 2 * m, h = Ui.Px(64);
            Put(card, 0, Ui.Px(Top0), width, 2 * h + Ui.Px(76));
            Put(auto, m, Ui.Px(10), w, h); Put(target, m, Ui.Px(10) + h, w, h); Put(hint, m, Ui.Px(18) + 2 * h, w, Ui.Px(46));
        }
    }
}
