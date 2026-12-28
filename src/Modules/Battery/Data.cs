// Данные модуля «Батарея» без окон, чтобы их можно было проверить отдельно.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;

namespace BlazeButtons.Battery
{
    // Одно чтение. Энергия в мВт·ч, мощность в мВт: зарядка больше нуля, разряд меньше.
    public class Reading
    {
        [DllImport("powrprof.dll")] static extern uint CallNtPowerInformation(int level, IntPtr input, uint inSize, [Out] int[] output, uint outSize);

        public bool Ac;
        public double Left, Full, Rate;
        public double Percent { get { return Math.Min(100, 100 * Left / Full); } }

        // null: батареи нет.
        public static Reading Now()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;   // проверки без Windows
            int[] b = new int[8];   // SYSTEM_BATTERY_STATE
            if (CallNtPowerInformation(5, IntPtr.Zero, 0, b, 32) != 0 || (b[0] & 0xFF00) == 0 || b[2] <= 0) return null;
            Reading r = new Reading();
            r.Ac = (b[0] & 0xFF) != 0; r.Full = (uint)b[2]; r.Left = (uint)b[3]; r.Rate = b[4] == int.MinValue ? 0 : b[4];
            return r;
        }
    }

    // Отрезок времени, на котором источник питания и игра не менялись. Время в секундах Unix.
    public class Span
    {
        public long From, To;
        public double Left0, Left1, Full, Rate;   // Rate: средняя мощность, мВт
        public bool Ac, Sleep;
        public string Game = "";
        public long Seconds { get { return To - From; } }
        public double P0 { get { return Percent(Left0); } }
        public double P1 { get { return Percent(Left1); } }
        double Percent(double left) { return Full <= 0 ? 0 : Math.Max(0, Math.Min(100, 100 * left / Full)); }

        public Span Clip(long from, long to)
        {
            Span s = (Span)MemberwiseClone();
            s.From = Math.Max(From, from); s.To = Math.Min(To, to);
            double all = Math.Max(1, To - From);
            s.Left0 = Left0 + (Left1 - Left0) * (s.From - From) / all;
            s.Left1 = Left0 + (Left1 - Left0) * (s.To - From) / all;
            return s;
        }

        static string N(double d) { return Math.Round(d).ToString(CultureInfo.InvariantCulture); }

        public string Line()
        {
            string game = Game.Replace(';', ' ').Replace('\r', ' ').Replace('\n', ' ');
            return string.Join(";", new string[] { From.ToString(CultureInfo.InvariantCulture), To.ToString(CultureInfo.InvariantCulture), N(Left0), N(Left1), N(Full), N(Rate), (Ac ? "a" : "b") + (Sleep ? "s" : ""), game });
        }

        // null: строка испорчена, например консоль выключилась во время записи.
        public static Span Parse(string line)
        {
            string[] p = line.Split(';');
            Span s = new Span();
            NumberStyles f = NumberStyles.AllowLeadingSign;
            CultureInfo c = CultureInfo.InvariantCulture;
            if (p.Length != 8 || !long.TryParse(p[0], f, c, out s.From) || !long.TryParse(p[1], f, c, out s.To)
                || !double.TryParse(p[2], f, c, out s.Left0) || !double.TryParse(p[3], f, c, out s.Left1)
                || !double.TryParse(p[4], f, c, out s.Full) || !double.TryParse(p[5], f, c, out s.Rate)
                || s.To < s.From || s.Full <= 0 || p[6].Length == 0) return null;
            s.Ac = p[6][0] == 'a'; s.Sleep = p[6].EndsWith("s"); s.Game = p[7];
            return s;
        }
    }

    // Отрезки в текстовом файле: новые дописываются в конец, старые выбрасываются при запуске.
    public class SpanFile
    {
        public const int Days = 60;
        public readonly List<Span> All = new List<Span>();
        readonly string path;

        public SpanFile(string file, long now)
        {
            path = file;
            if (!File.Exists(path)) return;
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            foreach (string l in lines) { Span s = Span.Parse(l); if (s != null && s.To >= now - Days * 86400L) All.Add(s); }
            if (All.Count == lines.Length) return;
            List<string> keep = new List<string>();
            foreach (Span s in All) keep.Add(s.Line());
            string tmp = path + ".tmp";
            File.WriteAllLines(tmp, keep.ToArray(), new UTF8Encoding(false));
            File.Replace(tmp, path, null);
        }

        public void Add(params Span[] spans)
        {
            if (spans.Length == 0) return;
            StringBuilder b = new StringBuilder();
            foreach (Span s in spans) { All.Add(s); b.Append(s.Line()).Append("\r\n"); }
            File.AppendAllText(path, b.ToString(), new UTF8Encoding(false));
        }
    }

    // Складывает чтения в отрезки по минуте. Когда от сети ничего не меняется, хватает одного на десять минут.
    public class Recorder
    {
        const int Lost = 10;       // секунд без чтений: консоль спала или программа не отвечала
        readonly Action<Span> done;
        Span now;
        double energy;

        public Recorder(Action<Span> save) { done = save; }
        public Span Current { get { return now; } }

        public void Feed(Reading r, string game, long time)
        {
            if (now != null && (r == null || time < now.To || time - now.To > Lost)) Cut();
            if (r == null) return;
            if (now != null)
            {
                energy += r.Rate * (time - now.To);
                now.To = time; now.Left1 = r.Left; now.Full = r.Full;
                now.Rate = now.Seconds == 0 ? r.Rate : energy / now.Seconds;
                bool still = r.Ac && Math.Abs(now.Rate) < 500 && now.Left0 == now.Left1;
                if (r.Ac == now.Ac && game == now.Game && now.Seconds < (still ? 600 : 60)) return;
                Cut();
            }
            now = new Span(); energy = 0;
            now.From = now.To = time; now.Left0 = now.Left1 = r.Left; now.Full = r.Full; now.Rate = r.Rate; now.Ac = r.Ac; now.Game = game;
        }

        public void Cut()
        {
            Span s = now;
            now = null;
            if (s != null && s.Seconds > 0) done(s);
        }
    }

    public class Wear { public DateTime Day; public double Full, Design; public int Cycles; }

    // Отчёт powercfg /batteryreport: что Windows сама помнит о батарее.
    public class Report
    {
        public readonly List<Span> Usage = new List<Span>();   // последний отрезок ещё не закончен
        public readonly List<Wear> History = new List<Wear>();

        // Права администратора не нужны. В файле есть серийный номер батареи, поэтому сразу удаляем его.
        public static string Run(string folder)
        {
            string file = Path.Combine(folder, "report.xml");
            try
            {
                ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "/batteryreport /duration 14 /xml /output \"" + file + "\"");
                i.UseShellExecute = false; i.CreateNoWindow = true; i.WorkingDirectory = folder;
                using (Process p = Process.Start(i))
                {
                    if (!p.WaitForExit(20000)) { p.Kill(); throw new UserException("Windows не ответила на запрос истории батареи"); }
                    if (p.ExitCode != 0 || !File.Exists(file)) throw new UserException("Windows не отдала историю батареи, код " + p.ExitCode);
                }
                return File.ReadAllText(file);
            }
            finally { File.Delete(file); }
        }

        static double Number(XmlElement e, string name)
        {
            double d;
            return double.TryParse(e.GetAttribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        static bool Time(string s, out DateTime t) { return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t); }

        public static Report Parse(string xml)
        {
            Report r = new Report();
            XmlDocument d = new XmlDocument();
            d.XmlResolver = null;
            d.LoadXml(xml);
            DateTime t;
            foreach (XmlElement e in d.GetElementsByTagName("UsageEntry"))
            {
                string kind = e.GetAttribute("EntryType");
                ulong ticks;   // у последней записи число не помещается в long
                if (kind == "ReportGenerated" || !Time(e.GetAttribute("Timestamp"), out t) || !ulong.TryParse(e.GetAttribute("Duration"), out ticks) || ticks > 90UL * 864000000000UL) continue;
                Span s = new Span();
                s.From = Clock.Unix(t); s.To = s.From + (long)(ticks / 10000000UL);
                s.Ac = e.GetAttribute("Ac") == "1";
                s.Sleep = kind != "Active";
                s.Game = kind;
                s.Full = Number(e, "FullChargeCapacity"); s.Left0 = Number(e, "ChargeCapacity"); s.Left1 = s.Left0 - Number(e, "Discharge");
                if (s.Full <= 0 || s.Seconds <= 0) continue;
                s.Rate = (s.Left1 - s.Left0) * 3600 / s.Seconds;
                r.Usage.Add(s);
            }
            foreach (XmlElement e in d.GetElementsByTagName("HistoryEntry"))
            {
                Wear w = new Wear();
                if (!DateTime.TryParse(e.GetAttribute("LocalStartDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out w.Day)) continue;
                w.Full = Number(e, "FullChargeCapacity"); w.Design = Number(e, "DesignCapacity"); w.Cycles = (int)Number(e, "CycleCount");
                if (w.Full > 0 && w.Design > 0) r.History.Add(w);
            }
            return r;
        }
    }

    public static class Clock
    {
        static readonly DateTime Zero = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static Func<long> Now = delegate { return Unix(DateTime.UtcNow); };   // заменяется в проверках
        public static long Unix(DateTime utc) { return (long)Math.Floor((utc - Zero).TotalSeconds); }
        public static DateTime Local(long t) { return Zero.AddSeconds(t).ToLocalTime(); }

        public static string Text(double seconds)
        {
            int m = (int)Math.Round(seconds / 60);
            if (m < 1) return "меньше минуты";
            if (m < 60) return m + " мин";
            if (m < 48 * 60) return m / 60 + " ч" + (m % 60 == 0 ? "" : " " + (m % 60).ToString("00") + " мин");
            return m / 1440 + " дн " + m % 1440 / 60 + " ч";
        }
    }

    public class GameUse
    {
        public string Name;
        public double Seconds, Energy, Full;                        // мВт·ч
        public double Watts { get { return Energy * 3.6 / Seconds; } }
        public double PerHour { get { return 100 * Energy * 3600 / Seconds / Full; } }
        public double Hours { get { return Full / (Energy * 3600 / Seconds); } }   // полной батареи
    }

    public class SleepRun
    {
        public long From, To;
        public double Lost, Full;                                   // мВт·ч
        public bool Deep;                                           // Suspend: гибернация или консоль выключена
        public double Percent { get { return 100 * Lost / Full; } }
        public double PerHour { get { return Percent * 3600 / Math.Max(1, To - From); } }
    }

    public static class Stats
    {
        // Своя запись точнее. Где её нет, берём Windows, а промежуток без данных остаётся «сном».
        public static List<Span> Curve(IList<Span> own, IList<Span> windows, long from, long to)
        {
            List<Span> r = new List<Span>();
            long at = from;
            int w = 0;
            for (int i = 0; i <= own.Count; i++)
            {
                Span s = i < own.Count ? own[i] : null;
                if (s != null && (s.To <= at || s.From >= to)) continue;
                long next = s == null ? to : Math.Max(at, s.From);
                if (next - at > 90)
                {
                    while (w < windows.Count && windows[w].To <= at) w++;
                    for (int k = w; k < windows.Count && windows[k].From < next; k++) if (windows[k].To > at) r.Add(windows[k].Clip(at, next));
                }
                if (s == null) break;
                r.Add(s.Clip(at, to));
                at = Math.Min(to, s.To);
            }
            // Стыки: короткие соединяем как есть, длинные отмечаем как время без данных.
            for (int i = r.Count - 1; i > 0; i--)
            {
                if (r[i].From - r[i - 1].To <= 90) continue;
                Span gap = new Span();
                gap.From = r[i - 1].To; gap.To = r[i].From; gap.Full = 100; gap.Left0 = r[i - 1].P1; gap.Left1 = r[i].P0; gap.Sleep = true;
                r.Insert(i, gap);
            }
            return r;
        }

        // Расход от батареи по играм, самые долгие сверху. "": всё, что было не на весь экран.
        public static List<GameUse> Games(IList<Span> own, long from)
        {
            Dictionary<string, GameUse> d = new Dictionary<string, GameUse>(StringComparer.OrdinalIgnoreCase);
            foreach (Span s in own)
            {
                if (s.Ac || s.Sleep || s.From < from || s.Rate >= 0) continue;
                GameUse g;
                if (!d.TryGetValue(s.Game, out g)) { d[s.Game] = g = new GameUse(); g.Name = s.Game; }
                g.Seconds += s.Seconds; g.Energy += -s.Rate * s.Seconds / 3600; g.Full = s.Full;
            }
            List<GameUse> r = new List<GameUse>(d.Values);
            r.RemoveAll(delegate(GameUse g) { return g.Seconds < 300; });   // за пять минут среднее ещё ничего не значит
            r.Sort(delegate(GameUse a, GameUse b) { return b.Seconds.CompareTo(a.Seconds); });
            return r;
        }

        // Сны от батареи, последние сверху. Короткие пробуждения не разрывают сон, время от сети не считаем.
        public static List<SleepRun> Sleeps(IList<Span> windows)
        {
            List<SleepRun> r = new List<SleepRun>();
            SleepRun now = null;
            foreach (Span s in windows)
            {
                bool deep = s.Game == "Suspend";
                double lost = s.Left0 - s.Left1;
                if (s.Ac || lost < 0) { now = null; continue; }
                if (!s.Sleep) { if (now != null && s.Seconds > 120) now = null; continue; }
                if (now == null || now.Deep != deep || s.From - now.To > 300)
                {
                    now = new SleepRun();
                    now.From = s.From; now.Deep = deep; now.Full = s.Full;
                    r.Add(now);
                }
                now.To = s.To; now.Lost += lost;
            }
            r.RemoveAll(delegate(SleepRun x) { return x.To - x.From < 600; });
            r.Reverse();
            return r;
        }

        // Средний расход обычного сна, % в час. NaN: данных меньше часа.
        public static double SleepRate(IList<SleepRun> runs)
        {
            double lost = 0, time = 0;
            foreach (SleepRun r in runs) if (!r.Deep) { lost += r.Percent; time += r.To - r.From; }
            return time < 3600 ? double.NaN : lost * 3600 / time;
        }

        // Соседние значения контроллера скачут на несколько процентов, поэтому линия идёт по середине пяти.
        public static double[] Smooth(IList<Wear> all)
        {
            double[] r = new double[all.Count];
            for (int i = 0; i < r.Length; i++)
            {
                List<double> near = new List<double>();
                for (int k = Math.Max(0, i - 2); k <= Math.Min(r.Length - 1, i + 2); k++) near.Add(100 * all[k].Full / all[k].Design);
                near.Sort();
                r[i] = near.Count % 2 == 1 ? near[near.Count / 2] : (near[near.Count / 2 - 1] + near[near.Count / 2]) / 2;
            }
            return r;
        }
    }

    // Время до процента. К концу батарея берёт всё меньше, поэтому запоминаем, сколько она принимала на каждом проценте.
    public class Forecast
    {
        readonly double[] taken = new double[100];   // мВт, 0: ещё не видели
        double rate = double.NaN, seconds;
        long last;
        public double Rate { get { return rate; } }  // сглаженная мощность, мВт

        public void Learn(Span s)
        {
            if (!s.Ac || s.Sleep || s.Seconds < 30 || s.Rate < 500) return;
            for (int p = (int)s.P0; p <= Math.Min(99, (int)s.P1); p++) taken[p] = Math.Max(taken[p], s.Rate);
        }

        public void Feed(Reading r, long now)
        {
            double step = Math.Max(0, now - last);
            last = now;
            if (r == null || Math.Abs(r.Rate) < 500) { rate = double.NaN; return; }
            if (double.IsNaN(rate) || Math.Sign(rate) != Math.Sign(r.Rate) || step > 60) { rate = r.Rate; seconds = 0; return; }
            seconds += step;
            rate += (r.Rate - rate) * Math.Min(1, step / Math.Min(90, Math.Max(Math.Max(step, 1), seconds)));
        }

        // Секунды до процента. NaN: туда сейчас не идём или ещё рано считать. sure = false: в конце может быть дольше.
        public double To(Reading r, double target, out bool sure)
        {
            sure = true;
            if (r == null || double.IsNaN(rate) || seconds < 10) return double.NaN;
            double at = r.Percent;
            if (rate < 0) return target < at ? (at - target) / 100 * r.Full / -rate * 3600 : double.NaN;
            if (target <= at) return double.NaN;
            double t = 0;
            while (at < target)
            {
                int p = (int)at;
                double next = Math.Min(target, p + 1), power = rate;
                if (taken[p] > 0) power = Math.Min(rate, taken[p]); else if (p >= 80) sure = false;
                t += (next - at) / 100 * r.Full / power * 3600;
                at = next;
            }
            return t;
        }
    }

    // Подключена к сети и всё равно разряжается. Минуту ждём: сразу после подключения контроллер ещё показывает разряд.
    public class WeakCharger
    {
        const int Wait = 60;
        long since = -1, calm = -1;
        public bool Active { get; private set; }

        // true: пора предупредить, один раз до восстановления.
        public bool Feed(Reading r, long now)
        {
            if (r == null || !r.Ac) { since = calm = -1; Active = false; return false; }
            if (r.Rate > -1000)
            {
                since = -1;
                if (calm < 0) calm = now;
                if (now - calm >= Wait) Active = false;
                return false;
            }
            calm = -1;
            if (since < 0 || now < since) since = now;
            if (Active || now - since < Wait) return false;
            Active = true;
            return true;
        }
    }
}
