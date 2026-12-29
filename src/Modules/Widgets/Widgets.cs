// Модуль «Виджеты»: показатели, планы питания, часы, диски и кнопки программы прямо на рабочем столе.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Виджеты")]
[assembly: AssemblyDescription("Показатели датчиков, графики, планы электропитания, часы, диски и кнопки программы на рабочем столе")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace BlazeButtons.Widgets
{
    public class DeskWidget
    {
        public string Kind { get; set; }          // одно из Kinds
        public string Name { get; set; }          // заголовок на виджете, пусто: без него
        public bool Off { get; set; }
        public int Size { get; set; }             // проценты
        public int Back { get; set; }             // непрозрачность фона, проценты
        public int Color { get; set; }            // номер из Painter.Colors
        public int Style { get; set; }            // вид показателей: 0 крупно, 1 с названиями, 2 с графиками
        public bool Top { get; set; }             // поверх окон, а не только на столе
        public List<string> Items { get; set; }   // что показывать, по порядку; null: всё, что есть
        public string Screen { get; set; }        // имя монитора, null: основной
        public bool Right { get; set; }           // отступы считаются от ближнего края, чтобы место пережило смену разрешения
        public bool Bottom { get; set; }
        public int X { get; set; }
        public int Y { get; set; }

        public static readonly string[] Kinds = { "data", "plans", "modes", "clock", "disks", "actions" },
            Titles = { "Показатели", "Планы электропитания", "Режим питания Windows", "Часы", "Диски", "Кнопки программы" };
        public const int MinSize = 50, MaxSize = 250;

        public static DeskWidget New(string kind, params string[] items)
        {
            DeskWidget w = new DeskWidget();
            w.Kind = kind; w.Name = ""; w.Size = 100; w.Back = 60; w.Right = true; w.X = w.Y = Ui.Px(24);
            if (items.Length > 0) w.Items = new List<string>(items);
            return w;
        }

        public string Title { get { return string.IsNullOrEmpty(Name) ? Titles[Array.IndexOf(Kinds, Kind)] : Name; } }
        public bool Clicks { get { return Kind == "plans" || Kind == "modes" || Kind == "actions"; } }

        // false: такой виджет эта версия не знает.
        public bool Repair()
        {
            if (Array.IndexOf(Kinds, Kind) < 0) return false;
            Name = Name ?? "";
            Size = Size == 0 ? 100 : Math.Max(MinSize, Math.Min(MaxSize, Size));
            Back = Math.Max(0, Math.Min(100, Back));
            if (Color < 0 || Color >= Painter.Colors.Length) Color = 0;
            if (Style < 0 || Style > 2) Style = 0;
            if (Items != null) Items.RemoveAll(string.IsNullOrEmpty);
            return true;
        }

        // Место левого верхнего угла. Виджет не может оказаться за краем экрана.
        public Point Place(Rectangle area, Size size)
        {
            int x = Right ? area.Right - X - size.Width : area.Left + X, y = Bottom ? area.Bottom - Y - size.Height : area.Top + Y;
            return new Point(Math.Max(area.Left, Math.Min(area.Right - size.Width, x)), Math.Max(area.Top, Math.Min(area.Bottom - size.Height, y)));
        }

        public void Moved(Rectangle area, Rectangle at)
        {
            Right = at.Left + at.Width / 2 > area.Left + area.Width / 2; Bottom = at.Top + at.Height / 2 > area.Top + area.Height / 2;
            X = Math.Max(0, Right ? area.Right - at.Right : at.Left - area.Left); Y = Math.Max(0, Bottom ? area.Bottom - at.Bottom : at.Top - area.Top);
        }
    }

    public class DeskSettings
    {
        public bool Hidden { get; set; }              // все виджеты убраны
        public List<DeskWidget> Widgets { get; set; } // null: модуль запущен впервые
        public void Repair() { if (Widgets != null) Widgets.RemoveAll(delegate(DeskWidget w) { return w == null || !w.Repair(); }); }
    }

    public class WidgetsModule : Module
    {
        public const int Most = 20;
        internal static Func<bool> HasBattery = delegate { return Desk.Windows && (SystemInformation.PowerStatus.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0; };

        internal IHost Host;
        internal DeskSettings Settings;
        internal Feed Feed;
        internal Desk Desk;
        internal event Action Changed = delegate { };   // список, вид или состояние поменялись не на странице
        DateTime saveAt = DateTime.MaxValue;

        public override string Id { get { return "widgets"; } }

        public override void Start(IHost host)
        {
            Host = host;
            Settings = host.Load<DeskSettings>();
            Settings.Repair();
            Feed = new Feed(host);
            Desk = new Desk(this);
            host.AddAction("widgets", "Виджеты: показать или убрать", delegate { Show(Settings.Hidden); });
            ActionKind plans = new ActionKind();
            plans.Type = "plan";
            plans.Items = delegate { return Plans.List().ConvertAll<ActionItem>(delegate(PowerPlan p) { return new ActionItem("План питания: " + p.Name, "plan", p.Id); }); };
            plans.Run = delegate(string id)
            {
                try { Plans.Set(id); PowerPlan p = Plans.List().Find(delegate(PowerPlan x) { return x.Id == id; }); host.Note("План питания: " + (p == null ? "?" : p.Name), Ui.Good); }
                catch (Exception e) { Failed("План питания", e); }
            };
            host.AddActions(plans);
            host.AddMetric("plan", "План электропитания", "ПИТАНИЕ", "", delegate { PowerPlan p = Plans.List().Find(delegate(PowerPlan x) { return x.Id == Plans.Active(); }); return p == null ? "–" : p.Name; });
            host.AddPage(Glyph.Widgets, new WidgetsPage(this));
            if (Settings.Widgets == null) First();
        }

        // Первый запуск: сразу показываем полезное, остальное человек настроит.
        void First()
        {
            Settings.Widgets = new List<DeskWidget>();
            if (HasBattery())
            {
                List<string> ids = new List<string> { "batteryw", "battery" };
                if (Host.Find<IPower>() != null) ids.Add("cputemp");
                else foreach (Metric m in Feed.Metrics()) if (m.Id == "rog.cputemp") ids.Add(m.Id);
                ids.Add("left");
                Add(DeskWidget.New("data", ids.ToArray()));
            }
            else { DeskWidget w = DeskWidget.New("data", "cpuload", "gpuload", "ram"); w.Style = 1; Add(w); }
            Add(DeskWidget.New(Plans.List().Count > 1 ? "plans" : "modes"));   // на устройствах с современным сном план обычно один
            Save();
        }

        // Новый встаёт под последним у правого края, а если там уже нет места, левее.
        internal void Add(DeskWidget w)
        {
            Rectangle area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            int gap = Ui.Px(12), edge = Ui.Px(24);
            Size size = Desk.Measure(w);
            w.X = w.Y = edge;
            foreach (DeskWidget o in Settings.Widgets)
            {
                if (!o.Right || o.Bottom || o.Screen != null || o.X != w.X) continue;
                w.Y = Math.Max(w.Y, o.Y + Desk.Measure(o).Height + gap);
                if (w.Y + size.Height > area.Height - edge) { w.Y = edge; w.X = o.X + Ui.Px(300); }
            }
            Settings.Widgets.Add(w);
            Desk.Fresh();
        }

        internal void Remove(DeskWidget w) { Settings.Widgets.Remove(w); Save(); Desk.Fresh(); }

        internal void Show(bool on) { Settings.Hidden = !on; Save(); Desk.Fresh(); Changed(); }

        internal void Save() { saveAt = DateTime.MaxValue; Host.Save(Settings); }
        // Ползунок меняет настройку много раз подряд, файл пишем один раз.
        internal void SaveSoon() { saveAt = DateTime.UtcNow.AddMilliseconds(700); Desk.Fresh(); }

        internal static int Settle = 1500;   // мс: за это время Windows или другая программа успевает вернуть своё
        int presses;

        // Windows приняла выбор, но действует ли он?
        void Verify(DeskWidget w, string id)
        {
            string now;
            if (w.Kind == "plans")
            {
                now = Plans.ReadActive();
                if (now == null || now == id) return;
                Host.Log(w.Title + ": выбран " + id + ", а включён " + now);
                Host.Note("План питания вернула другая программа", Ui.Warn);
                return;
            }
            now = WindowsModes.Held();
            if (now == null) return;
            Host.Log(w.Title + ": выбран " + WindowsModes.Read() + ", а действует " + WindowsModes.Effective());
            Host.Note("Windows держит другой режим. Проверьте экономию энергии в её параметрах", Ui.Warn);
        }

        // Нажатие на виджете. Своё действие может идти долго, поэтому не в потоке окна.
        internal void Press(DeskWidget w, string id)
        {
            int n = Interlocked.Increment(ref presses);
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool done = false;
                try
                {
                    Host.Log("Нажатие: " + w.Title + ", " + id);
                    if (w.Kind == "plans") Plans.Set(id);
                    else if (w.Kind == "modes") WindowsModes.Set(id);
                    else if (w.Kind == "actions") { string[] a = Feed.Split(id); Host.Do(a[0], a[1]); }
                    done = w.Kind != "actions";
                }
                catch (Exception e) { Failed(w.Title, e); }
                Host.Ui(Desk.Fresh);
                if (!done) return;
                Thread.Sleep(Settle);
                if (n != presses) return;   // уже нажали другое
                try { Verify(w, id); } catch (Exception e) { Host.Error(w.Title + ": " + e); }
            });
        }

        void Failed(string what, Exception e) { Host.Error(what + ": " + e); Host.Note("Не получилось: " + e.Message, Ui.Accent); }

        public override void Tick()
        {
            if (DateTime.UtcNow >= saveAt) Save();
            Desk.Tick();
        }

        public override void Stop()
        {
            if (saveAt != DateTime.MaxValue) Save();
            Desk.Dispose();
        }
    }
}
