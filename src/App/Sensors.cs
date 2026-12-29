// Показатели для оверлея: что бывает, как выглядит и откуда берётся.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BlazeButtons
{
    // Снимок всех показателей. NaN: значение неизвестно.
    public class Sample
    {
        public double Fps = double.NaN, Low = double.NaN;
        public double CpuLoad = double.NaN, CpuMHz = double.NaN, CpuTemp = double.NaN, CpuW = double.NaN;
        public double GpuLoad = double.NaN, GpuMHz = double.NaN, GpuTemp = double.NaN, GpuW = double.NaN;
        public double VramUsed = double.NaN, VramTotal = double.NaN, RamUsed = double.NaN, RamTotal = double.NaN;   // ГБ
        public double Minutes = double.NaN;   // до разряда меньше нуля, до полной зарядки больше
        public double Battery = double.NaN, BatteryW = double.NaN;   // расход отрицательный, зарядка положительная
        public double VramMHz = double.NaN, VramShared = double.NaN, Fan = double.NaN;
        public double DiskLoad = double.NaN, DiskMB = double.NaN, NetDown = double.NaN, NetUp = double.NaN;   // МБ/с и Мбит/с
        public double Npu = double.NaN, BatteryRate = double.NaN, BatteryV = double.NaN, LimitW = double.NaN;   // BatteryRate: процентов в час, знак как у BatteryW
        public int WindowsMode = -1, ConsoleMode = -1;   // номера в WindowsMode.Names и в названиях режимов консоли
        public string ConsoleName;
        public bool? Charger;
        public double[] Cores, Frames;   // загрузка потоков ЦП в процентах, длительность последних кадров в мс
        public string Api;               // DX12, Vulkan и так далее
        public Sample Copy() { return (Sample)MemberwiseClone(); }
    }

    // Bars: столбики от 0 до 100, иначе Graph рисуется линией.
    public class MetricText { public string Group, Value, Unit, Widest, Latin; public bool Hot, Drawn, Bars; public double[] Graph; }

    public class Metric
    {
        public readonly string Id, Title;
        readonly string group, unit, widest;
        readonly Func<Sample, string> value;
        readonly Func<Sample, bool> hot;
        Func<Sample, double[]> graph;
        Func<Sample, string> latin;   // слово для стиля Steam Deck и RTSS, где кириллицы нет
        bool bars;
        public readonly bool Default;

        Metric(string id, string title, string g, string u, string w, bool def, Func<Sample, string> v, Func<Sample, bool> h) { Id = id; Title = title; group = g; unit = u; widest = w; Default = def; value = v; hot = h; }
        Metric(string id, string title, string g, string u, string w, bool def, Func<Sample, string> v) : this(id, title, g, u, w, def, v, null) { }

        static string N(double v, string format) { return double.IsNaN(v) ? "–" : v.ToString(format); }
        static string Of(double used, double total) { return double.IsNaN(used) ? "–" : used.ToString("0.0") + (double.IsNaN(total) ? "" : "/" + total.ToString("0.#")); }

        public static Metric[] All = {
            new Metric("fps", "FPS", "", "FPS", "000", true, delegate(Sample s) { return s.Fps > 0 ? s.Fps.ToString("0") : "–"; }),
            new Metric("low", "Худшие 1% за 30 секунд", "", "FPS 1%", "000", false, delegate(Sample s) { return N(s.Low, "0"); }),
            new Metric("frame", "Время кадра", "", "мс", "00.0", false, delegate(Sample s) { return s.Fps > 0 ? (1000 / s.Fps).ToString("0.0") : "–"; }),
            new Metric("api", "DirectX, Vulkan или OpenGL", "", "", "Vulkan", true, delegate(Sample s) { return s.Api ?? "–"; }),
            Drawing("graph", "График времени кадра", "", true, false, delegate(Sample s) { return s.Frames; }, delegate(Sample s) { return s.Fps > 0 ? (1000 / s.Fps).ToString("0.0") + " мс" : "–"; }),
            new Metric("gpuload", "Загрузка ГПУ", "ГПУ", "%", "000", true, delegate(Sample s) { return N(s.GpuLoad, "0"); }),
            new Metric("gpumhz", "Частота ГПУ", "ГПУ", "МГц", "0000", true, delegate(Sample s) { return N(s.GpuMHz, "0"); }),
            new Metric("gputemp", "Температура ГПУ", "ГПУ", "°C", "00", false, delegate(Sample s) { return N(s.GpuTemp, "0"); }, delegate(Sample s) { return s.GpuTemp >= 90; }),
            new Metric("gpuw", "Мощность ГПУ", "ГПУ", "Вт", "00", false, delegate(Sample s) { return N(s.GpuW, "0"); }),
            new Metric("vram", "Видеопамять", "ВИДЕО", "ГБ", "0.0/0.0", true, delegate(Sample s) { return Of(s.VramUsed, s.VramTotal); }, delegate(Sample s) { return s.VramUsed > s.VramTotal * 0.95; }),
            new Metric("shared", "Общая видеопамять", "ВИДЕО", "ГБ общей", "0.0", false, delegate(Sample s) { return N(s.VramShared, "0.0"); }),
            new Metric("vrammhz", "Частота видеопамяти", "ВИДЕО", "МГц", "0000", false, delegate(Sample s) { return N(s.VramMHz, "0"); }),
            new Metric("cpuload", "Загрузка ЦП", "ЦП", "%", "000", true, delegate(Sample s) { return N(s.CpuLoad, "0"); }),
            Drawing("cores", "Загрузка по ядрам ЦП", "ЦП", false, true, delegate(Sample s) { return s.Cores; }, delegate(Sample s) { return s.Cores == null ? "–" : s.Cores.Length + " потоков"; }),
            new Metric("cpumhz", "Частота ЦП", "ЦП", "МГц", "0000", true, delegate(Sample s) { return N(s.CpuMHz, "0"); }),
            new Metric("cputemp", "Температура ЦП", "ЦП", "°C", "00", true, delegate(Sample s) { return N(s.CpuTemp, "0"); }, delegate(Sample s) { return s.CpuTemp >= 90; }),
            new Metric("cpuw", "Мощность ЦП вместе с ГПУ", "ЦП", "Вт", "00", true, delegate(Sample s) { return N(s.CpuW, "0"); }),
            new Metric("npu", "Загрузка НПУ", "НПУ", "%", "000", false, delegate(Sample s) { return N(s.Npu, "0"); }),
            new Metric("ram", "Память", "ПАМЯТЬ", "ГБ", "00.0/00.0", true, delegate(Sample s) { return Of(s.RamUsed, s.RamTotal); }, delegate(Sample s) { return s.RamUsed > s.RamTotal * 0.95; }),
            new Metric("fan", "Обороты вентилятора", "ВЕНТ", "об/мин", "0000", false, delegate(Sample s) { return N(s.Fan, "0"); }),
            new Metric("diskload", "Нагрузка диска", "ДИСК", "%", "000", false, delegate(Sample s) { return N(s.DiskLoad, "0"); }),
            new Metric("diskmb", "Скорость диска", "ДИСК", "МБ/с", "0000", false, delegate(Sample s) { return N(s.DiskMB, "0"); }),
            new Metric("netdown", "Сеть: приём", "СЕТЬ", "Мбит/с ↓", "000.0", false, delegate(Sample s) { return N(s.NetDown, "0.0"); }),
            new Metric("netup", "Сеть: отправка", "СЕТЬ", "Мбит/с ↑", "000.0", false, delegate(Sample s) { return N(s.NetUp, "0.0"); }),
            Word("conmode", "Режим устройства", "", false, delegate(Sample s) { return s.ConsoleMode < 0 ? "–" : s.ConsoleName; }, delegate(Sample s) { return s.ConsoleMode < 0 ? "–" : ConsoleLatin[s.ConsoleMode]; }, null),
            Word("winmode", "Режим питания Windows", "в Windows", true, delegate(Sample s) { return s.WindowsMode < 0 ? "–" : WindowsMode.Names[s.WindowsMode]; }, delegate(Sample s) { return s.WindowsMode < 0 ? "–" : WindowsMode.Latin[s.WindowsMode]; }, null),
            Word("charger", "Откуда питание", "", true, delegate(Sample s) { return Source(s, "От батареи", "Заряжается", "От сети", "Зарядки не хватает"); }, delegate(Sample s) { return Source(s, "Battery", "Charging", "AC", "Weak AC"); }, Weak),
            new Metric("limit", "Предел мощности", "ПИТАНИЕ", "Вт предел", "00", false, delegate(Sample s) { return N(s.LimitW, "0"); }),
            new Metric("battery", "Заряд батареи", "БАТАРЕЯ", "%", "00", true, delegate(Sample s) { return N(s.Battery, "0"); }),
            new Metric("batteryw", "Расход или зарядка батареи", "БАТАРЕЯ", "Вт", "+00.0", false, delegate(Sample s) { return N(s.BatteryW, "+0.0;-0.0;0.0"); }),
            new Metric("batrate", "Скорость зарядки или разряда", "БАТАРЕЯ", "%/ч", "+00", true, delegate(Sample s) { return N(s.BatteryRate, "+0;-0;0"); }),
            new Metric("batv", "Напряжение батареи", "БАТАРЕЯ", "В", "00.0", false, delegate(Sample s) { return N(s.BatteryV, "0.0"); }),
            new Metric("left", "Время до разряда или зарядки", "БАТАРЕЯ", "ч", "+0:00", true, delegate(Sample s) { return BatteryWatch.Clock(s.Minutes); }, delegate(Sample s) { return s.Minutes < 0 && s.Minutes > -15; }),
            new Metric("clock", "Часы", "", "", "00:00", false, delegate(Sample s) { return DateTime.Now.ToString("HH:mm"); }),
        };

        public string Group { get { return group; } }
        public bool Drawn { get { return graph != null; } }
        // Примерная ширина в знаках, чтобы поделить показатели на строки поровну.
        public int Weight { get { return Drawn ? 14 : (widest == "" ? 14 : widest.Length) + unit.Length + 2; } }

        static readonly string[] ConsoleLatin = { "Quiet", "Balanced", "Performance" };

        // Зарядка подключена, но консоль всё равно тратит батарею: блок питания слабый.
        static bool Weak(Sample s) { return s.Charger == true && s.BatteryW < -0.5; }
        static string Source(Sample s, string battery, string charging, string ac, string weak) { return s.Charger == null ? "–" : s.Charger == false ? battery : Weak(s) ? weak : s.BatteryW > 0.5 ? charging : ac; }

        static Metric Word(string id, string title, string u, bool def, Func<Sample, string> v, Func<Sample, string> english, Func<Sample, bool> h)
        {
            Metric m = new Metric(id, title, "ПИТАНИЕ", u, "", def, v, h);
            m.latin = english;
            return m;
        }

        static Metric Drawing(string id, string title, string g, bool def, bool columns, Func<Sample, double[]> data, Func<Sample, string> v)
        {
            Metric m = new Metric(id, title, g, "", "", def, v);
            m.graph = data; m.bars = columns;
            return m;
        }

        const int Longest = 40;   // знаков в значении показателя модуля

        // Показатель модуля. После него нужен Repair настроек оверлея, иначе у пресетов не будет этого показателя.
        public static void Add(string id, string title, string g, string u, Func<string> v)
        {
            if (Array.Exists(All, delegate(Metric m) { return m.Id == id; })) throw new UserException("показатель «" + id + "» уже есть");
            if (v == null) throw new UserException("у показателя «" + id + "» нет значения");
            List<Metric> l = new List<Metric>(All);
            // Оверлей рисует все показатели разом, поэтому ошибка или негодный текст одного не должны доходить до рисования.
            l.Add(new Metric(id, string.IsNullOrEmpty(title) ? id : title, g ?? "", u ?? "", "0000", false, delegate
            {
                string s = Safe.Get("показатель " + id, v, null) ?? "–";
                return s.Length > Longest ? s.Substring(0, Longest) + "…" : s;
            }));
            All = l.ToArray();
        }

        public static Metric Find(string id) { 
            Metric found = Array.Find(All, delegate(Metric m) { return m.Id == id; });
            // Модуль выключен: показатель остаётся на своём месте с прочерком.
            return found == null && id != null && id.IndexOf('.') > 0 ? new Metric(id, "Показатель выключенного модуля", "", "", "0", false, delegate { return "–"; }) : found;
        }

        public MetricText Text(Sample s)
        {
            MetricText t = new MetricText();
            t.Group = group; t.Value = value(s); t.Unit = unit; t.Widest = widest; t.Hot = hot != null && hot(s); t.Latin = latin == null ? t.Value : latin(s);
            if (graph != null) { t.Drawn = true; t.Bars = bars; t.Graph = graph(s); }
            return t;
        }
    }

    // Счётчики Windows (PDH) работают на любом ПК. Частоту и температуру видеокарты добавляет драйвер AMD.
    sealed class Sensors
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, [Out] double[] value);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] ulong[] status);
        [DllImport("powrprof.dll")] static extern uint CallNtPowerInformation(int level, IntPtr input, uint inSize, [Out] int[] output, uint outSize);
        const uint Double = 0x200 | 0x8000;   // без обрезки на 100%

        readonly string exe;
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Sample last = new Sample();
        double[] amd;               // последняя строка от драйвера AMD
        DateTime amdAt, nextNote;
        volatile bool on;
        Thread thread;
        Process child;
        int childStarts;
        bool complained;

        public Sensors(string exePath) { exe = exePath; }

        public Sample Last { get { lock (gate) return last; } }

        public bool On
        {
            set
            {
                if (on == value) return;
                on = value;
                if (value && thread == null) { thread = new Thread(Loop); thread.IsBackground = true; thread.Name = "Датчики"; thread.Start(); }
                wake.Set();
            }
        }

        readonly Npu npu = new Npu();
        public volatile bool Voltage;   // напряжение нужно: его отдаёт только WMI, а это лишняя работа
        double volts = double.NaN;
        DateTime voltsAt;

        IntPtr compute, query, load, perf, freq, engines, dedicated, shared, cores, idle, disk, down, up;

        void Loop()
        {
            for (; ; )
            {
                if (!on)
                {
                    Close();
                    wake.WaitOne();
                    continue;
                }
                try
                {
                    if (query == IntPtr.Zero) Open();
                    KeepChild();
                    Sample s = Read();
                    lock (gate) last = s;
                    if (DateTime.UtcNow >= nextNote) { nextNote = DateTime.UtcNow.AddMinutes(1); Log.Write("ДАТЧИКИ", Describe(s)); }
                }
                catch (Exception e) { if (!complained) { complained = true; Log.Write("ОШИБКА", "Датчики: " + e); } }
                wake.WaitOne(1000);
            }
        }

        static string Describe(Sample s)
        {
            StringBuilder b = new StringBuilder();
            foreach (Metric m in Metric.All)
                if (m.Id != "fps" && m.Id != "low" && m.Id != "frame" && m.Id != "graph" && m.Id != "clock" && m.Id != "cputemp" && m.Id != "cpuw" && m.Id != "conmode" && m.Id != "limit" && m.Id != "left") { MetricText t = m.Text(s); b.Append(m.Title + " " + t.Value + " " + t.Unit + ", "); }
            return b.ToString().TrimEnd(',', ' ');
        }

        IntPtr Add(string path)
        {
            IntPtr c;
            uint e = PdhAddEnglishCounter(query, path, IntPtr.Zero, out c);
            if (e == 0) return c;
            Log.Write("ДАТЧИКИ", "нет счётчика " + path + ", код " + e.ToString("X"));
            return IntPtr.Zero;
        }

        void Open()
        {
            uint e = PdhOpenQuery(null, IntPtr.Zero, out query);
            if (e != 0) { query = IntPtr.Zero; throw new InvalidOperationException("PDH, код " + e.ToString("X")); }
            load = Add("\\Processor Information(_Total)\\% Processor Utility");
            perf = Add("\\Processor Information(_Total)\\% Processor Performance");
            freq = Add("\\Processor Information(_Total)\\Processor Frequency");
            engines = Add("\\GPU Engine(*engtype_3D)\\Utilization Percentage");
            compute = Add("\\GPU Engine(*engtype_Compute)\\Utilization Percentage");
            dedicated = Add("\\GPU Adapter Memory(*)\\Dedicated Usage");
            shared = Add("\\GPU Adapter Memory(*)\\Shared Usage");
            cores = Add("\\Processor Information(*)\\% Processor Utility");
            idle = Add("\\PhysicalDisk(_Total)\\% Idle Time");
            disk = Add("\\PhysicalDisk(_Total)\\Disk Bytes/sec");
            down = Add("\\Network Interface(*)\\Bytes Received/sec");
            up = Add("\\Network Interface(*)\\Bytes Sent/sec");
            PdhCollectQueryData(query);   // проценты считаются между двумя замерами
            nextNote = DateTime.UtcNow.AddSeconds(5);
        }

        void Close()
        {
            if (query != IntPtr.Zero) { PdhCloseQuery(query); query = IntPtr.Zero; }
            Process p = child;
            child = null; amd = null; childStarts = 0;
            if (p == null) return;
            try { p.StandardInput.Close(); }   // дочерний процесс выходит, когда ввод закрылся
            catch (Exception) { }
            p.Dispose();
        }

        static double Value(IntPtr c)
        {
            double[] v = new double[2];   // состояние и число, 16 байт
            return c != IntPtr.Zero && PdhGetFormattedCounterValue(c, Double, IntPtr.Zero, v) == 0 ? v[1] : double.NaN;
        }

        // Суммы по видеокартам, затем самая занятая. Имя: pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D.
        static double Busiest(IntPtr c) { return MaxByCard(Values(c)); }

        static List<KeyValuePair<string, double>> Values(IntPtr c)
        {
            List<KeyValuePair<string, double>> items = new List<KeyValuePair<string, double>>();
            if (c == IntPtr.Zero) return items;
            uint size = 0, count;
            PdhGetFormattedCounterArray(c, Double, ref size, out count, IntPtr.Zero);
            if (size == 0) return items;
            size += 4096;   // между вызовами мог появиться новый процесс
            IntPtr p = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(c, Double, ref size, out count, p) != 0) return items;
                byte[] eight = new byte[8];
                for (int i = 0; i < count; i++)
                {
                    int at = i * 24;   // имя 8, состояние 8, число 8
                    if (Marshal.ReadInt32(p, at + 8) > 1) continue;   // только VALID_DATA и NEW_DATA
                    Marshal.Copy(new IntPtr(p.ToInt64() + at + 16), eight, 0, 8);
                    items.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, at)), BitConverter.ToDouble(eight, 0)));
                }
                return items;
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        internal static double MaxByCard(List<KeyValuePair<string, double>> items)
        {
            Dictionary<string, double> sums = new Dictionary<string, double>();
            foreach (KeyValuePair<string, double> i in items)
            {
                int at = i.Key.IndexOf("luid");
                string card = at < 0 ? i.Key : i.Key.Substring(at);
                double s;
                sums.TryGetValue(card, out s);
                sums[card] = s + i.Value;
            }
            double max = double.NaN;
            foreach (double v in sums.Values) if (!(v <= max)) max = v;
            return max;
        }

        // Потоки по порядку. Имена: "0,0" ... "0,15", а "_Total" и "0,_Total" это итоги.
        internal static double[] Threads(List<KeyValuePair<string, double>> items)
        {
            SortedDictionary<int, double> l = new SortedDictionary<int, double>();
            foreach (KeyValuePair<string, double> i in items)
            {
                string[] p = i.Key.Split(',');
                int a, b;
                if (p.Length == 2 && int.TryParse(p[0], out a) && int.TryParse(p[1], out b)) l[a * 1000 + b] = Math.Max(0, Math.Min(100, i.Value));
            }
            double[] v = new double[l.Count];
            l.Values.CopyTo(v, 0);
            return v.Length == 0 ? null : v;
        }

        const double GB = 1073741824.0;

        Sample Read()
        {
            Sample s = new Sample();
            PdhCollectQueryData(query);
            s.CpuLoad = Math.Min(100, Value(load));
            s.CpuMHz = Value(freq) * Value(perf) / 100;
            s.VramUsed = Busiest(dedicated) / GB;
            s.Npu = npu.Load(Values(compute));
            s.VramShared = MaxByCard(npu.Without(Values(shared))) / GB;
            s.Cores = Threads(Values(cores));
            s.DiskLoad = Math.Max(0, Math.Min(100, 100 - Value(idle)));
            s.DiskMB = Value(disk) / 1048576;
            // Самый занятый адаптер, а не сумма: виртуальные повторяют трафик настоящего.
            s.NetDown = Busiest(down) * 8 / 1e6; s.NetUp = Busiest(up) * 8 / 1e6;
            ulong[] m = new ulong[8];
            m[0] = 64;
            if (GlobalMemoryStatusEx(m)) { s.RamTotal = m[1] / GB; s.RamUsed = (m[1] - m[2]) / GB; }
            int[] b = new int[8];   // SYSTEM_BATTERY_STATE
            if (CallNtPowerInformation(5, IntPtr.Zero, 0, b, 32) == 0 && (b[0] & 0xFF00) != 0 && b[2] > 0)
            {
                s.Battery = Math.Min(100, 100.0 * (uint)b[3] / (uint)b[2]);
                if (b[4] != int.MinValue) { s.BatteryW = b[4] / 1000.0; s.BatteryRate = 100.0 * b[4] / (uint)b[2]; }
                s.Charger = (b[0] & 0xFF) != 0;
                if (Voltage && DateTime.UtcNow >= voltsAt) { voltsAt = DateTime.UtcNow.AddSeconds(5); volts = DeviceInfo.BatteryVolts(); }
                if (Voltage) s.BatteryV = volts;
            }
            s.WindowsMode = WindowsMode.Current;
            double[] a;
            lock (gate) a = DateTime.UtcNow < amdAt.AddSeconds(5) ? amd : null;
            if (a != null) { s.GpuLoad = a[0]; s.GpuMHz = a[1]; s.GpuTemp = a[2]; s.GpuW = a[3]; s.VramTotal = a[5] / 1024; s.VramMHz = a[6]; s.Fan = a[7]; if (double.IsNaN(s.VramUsed)) s.VramUsed = a[4] / 1024; }
            if (double.IsNaN(s.GpuLoad)) s.GpuLoad = Math.Min(100, Busiest(engines));
            return s;
        }

        // Драйвер AMD опрашивает отдельный процесс, чтобы его сбой не закрыл программу.
        void KeepChild()
        {
            if (child != null && !child.HasExited) return;
            if (child != null) { Log.Write("ДАТЧИКИ", "опрос AMD завершился, код " + child.ExitCode.ToString("X")); child.Dispose(); child = null; }
            if (childStarts >= 3) return;
            childStarts++;
            ProcessStartInfo i = new ProcessStartInfo(exe, "--adlx watch");
            i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardOutput = true; i.RedirectStandardInput = true; i.StandardOutputEncoding = Encoding.UTF8;
            Process p = Process.Start(i);
            p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e)
            {
                if (string.IsNullOrEmpty(e.Data)) return;
                double[] v = Parse(e.Data);
                if (v == null) Log.Write("ДАТЧИКИ", "AMD: " + e.Data);
                else lock (gate) { amd = v; amdAt = DateTime.UtcNow; }
            };
            p.BeginOutputReadLine();
            child = p;
        }

        // "=gpu загрузка МГц °C Вт видеопамять_МБ всего_МБ МГц_видеопамяти обороты"; прочерк, если драйвер значения не знает.
        internal static double[] Parse(string line)
        {
            string[] p = line.Split(' ');
            if (p.Length != 9 || p[0] != "=gpu") return null;
            double[] v = new double[8];
            for (int i = 0; i < 8; i++) if (!double.TryParse(p[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) v[i] = double.NaN;
            return v;
        }
    }
}
