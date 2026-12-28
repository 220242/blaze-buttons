using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Замеры FPS")]
[assembly: AssemblyDescription("Замер на минуту одной кнопкой и таблица прогонов: FPS, худшие 1%, ватты")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("5.1.1.0")]
[assembly: AssemblyFileVersion("5.1.1.0")]

namespace BlazeButtons.Benchmark
{
    public class BenchModule : Module
    {
        IHost host;
        string path;
        internal Bench Bench;
        internal List<BenchRun> Runs;
        internal event Action Changed = delegate { };
        internal Action<string, Color> Say = delegate { };

        public override string Id { get { return "bench"; } }

        public override void Start(IHost h)
        {
            host = h; path = Path.Combine(h.Folder, "runs.json");
            Runs = BenchStore.Load(path, h.Error);
            Bench = new Bench(h.Game.Frames);
            Bench.Done += Finished;
            Bench.Failed += delegate(string why) { host.Log(why); Flash(why, Ui.Warn, 4); Changed(); };
            h.Game.Failed += delegate(string why) { if (Bench.Active) Bench.Fail(why.TrimEnd('.')); };   // без кадров замер невозможен
            h.Game.AddNote(delegate
            {
                if (!Bench.Active) return null;
                GameNote n = new GameNote();
                n.Text = Bench.Text(DateTime.UtcNow.ToFileTimeUtc()); n.Latin = "BENCH"; n.Color = Ui.Accent; n.Force = true;
                return n;
            });
            h.AddAction("bench", "Замер FPS на минуту", delegate { Press(0); });
            h.AddPage(Glyph.Chart, new RunsPage(this));
        }

        IPower power;
        public override void Tick()
        {
            if (power == null && (power = host.Find<IPower>()) != null) power.Reading += delegate(PowerReading r) { Bench.Power(r.Watts, r.Temp, r.LimitW); };
            if (Bench.Active) Bench.Tick(host.Game.Pid, host.Game.Name, DateTime.UtcNow.ToFileTimeUtc());
            host.Game.Need(this, Bench.Active);
            if (power != null) power.Watch(this, Bench.Active);
        }

        internal void Press(int delay)
        {
            Bench.Press(delay, DateTime.UtcNow.ToFileTimeUtc());
            host.Game.Need(this, Bench.Active);
            Changed();
        }

        void Flash(string text, Color c, int seconds) { host.Game.Flash(text, c, seconds); Say(text + ".", c); }

        void Finished(BenchRun r)
        {
            r.Charger = Charger.On();
            host.Log(r.Game + ": " + r.Fps + " FPS, худшие 1% " + r.Low + ", " + r.Seconds + " с, " + r.Watts + " Вт из " + r.LimitW + ", до " + r.TempMax + " °C");
            Runs.Insert(0, r);
            SaveRuns();
            Flash(r.Fps.ToString("0.0") + " FPS, худшие 1%: " + r.Low.ToString("0.0"), Ui.Good, 8);
            Changed();
        }

        internal void SaveRuns()
        {
            try { BenchStore.Save(path, Runs); }
            catch (Exception e) { host.Error("замеры не сохранены: " + e.Message); Say("Замеры не сохранены: " + e.Message, Ui.Accent); }
        }
    }

    // Таблица прогонов. Касание строки предлагает удалить её.
    class RunsView : ScrollView
    {
        public List<BenchRun> Runs;
        public int Seen = -1;   // сколько замеров было при последней раскладке
        static readonly string[] Titles = { "Когда", "Игра", "FPS", "Худшие 1%", "Ватты", "Предел", "Макс. °C" };
        static readonly float[] Parts = { 0.13f, 0.27f, 0.12f, 0.14f, 0.12f, 0.11f, 0.11f };
        int Row { get { return Ui.Px(52); } }
        public int Head { get { return Ui.Px(40); } }

        public override int Need(int width) { return Runs.Count == 0 ? 0 : Head + Runs.Count * Row; }
        public int At(int y) { int i = (y - Head) / Row; return y >= Head && i < Runs.Count ? i : -1; }

        protected override void Draw(Graphics g)
        {
            if (Runs.Count == 0)
            {
                Ui.Draw(g, "Замеров пока нет. Проходите один и тот же участок игры: тогда числа можно сравнивать.", Ui.Font(16, false), new Rectangle(Ui.Px(40), 0, Width - Ui.Px(80), Height), Ui.Dim, Ui.Center);
                return;
            }
            Line(g, 0, Head, Titles, true);
            for (int i = 0; i < Runs.Count; i++)
            {
                BenchRun r = Runs[i];
                int y = Head + i * Row;
                using (Pen p = new Pen(Ui.Line)) g.DrawLine(p, 0, y, Width, y);
                Line(g, y, Row, new string[] { r.Time, r.Game, r.Fps.ToString("0.0"), r.Low.ToString("0.0"), r.Watts > 0 ? r.Watts.ToString("0.0") : "–", r.LimitW > 0 ? r.LimitW + " Вт" : "–", r.TempMax > 0 ? r.TempMax.ToString() : "–" }, false);
            }
        }

        void Line(Graphics g, int y, int h, string[] cells, bool head)
        {
            float x = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                int w = (int)(Width * Parts[i]);
                Font f = head ? Ui.Font(14, false) : Ui.Font(i == 2 ? 20 : 16, i == 1 || i == 2);
                Ui.Draw(g, cells[i], f, new Rectangle((int)x, y, w - Ui.Px(8), h), head || i == 0 ? Ui.Dim : Ui.Text, i < 2 ? Ui.Left : Ui.Right);
                x += w;
            }
        }
    }

    // «Замеры»: кнопка и таблица прогонов.
    class RunsPage : Page
    {
        readonly Card list = new Card();
        readonly Btn start;
        readonly RunsView view = new RunsView();
        readonly ScrollBox box;

        public RunsPage(BenchModule m) : base("Замеры")
        {
            start = new Btn("Замер через 10 с", Look.Primary, delegate
            {
                bool was = m.Bench.Active;
                m.Press(10);
                if (!was && m.Bench.Active) Say("Вернитесь в игру: через 10 секунд начнётся замер на минуту.", Ui.Warn);
            });
            view.Runs = m.Runs;
            box = new ScrollBox(view);
            box.BackColor = Ui.Card;
            box.Tapped += delegate(Point p)
            {
                int i = view.At(p.Y);
                if (i < 0) return;
                BenchRun r = m.Runs[i];
                if (Sheet.Pick(FindForm(), r.Game + ", " + r.Fps.ToString("0.0") + " FPS", new string[] { "Удалить замер" }, -1) != 0) return;
                m.Runs.Remove(r); m.SaveRuns(); box.Fit();
            };
            m.Changed += delegate
            {
                string s = m.Bench.Active ? "Остановить замер" : "Замер через 10 с";
                if (start.Text != s) start.Text = s;
                if (view.Seen != m.Runs.Count) { view.Seen = m.Runs.Count; box.Fit(); }
            };
            m.Say = Say;
            list.Controls.Add(box);
            Controls.AddRange(new Control[] { list, start });
            Say("Замер можно запускать и кнопкой, если есть модуль кнопок для вашего устройства.");
        }

        protected override void Arrange(int width, int height)
        {
            int m = Ui.Px(24), y = Ui.Px(Top0), bw = Ui.Px(200);
            Put(start, width - bw, Ui.Px(12), bw, Ui.Px(46));
            Put(list, 0, y, width, height - y - Ui.Px(Foot));
            Put(box, m, Ui.Px(10), width - 2 * m, list.Height - Ui.Px(20));
        }
    }
}
