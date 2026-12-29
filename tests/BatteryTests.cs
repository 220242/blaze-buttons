// Проверки модуля «Батарея»: запись, отчёт Windows, сроки, предупреждение, страница.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using BlazeButtons.Battery;

namespace BlazeButtons
{
    static partial class Tests
    {
        const string BatteryXml = "<?xml version=\"1.0\" encoding=\"utf-8\"?><BatteryReport xmlns=\"http://schemas.microsoft.com/battery/2012\"><RecentUsage>"
            + "<UsageEntry Timestamp=\"2026-12-19T15:50:30Z\" Duration=\"18125734493\" Ac=\"0\" EntryType=\"Active\" ChargeCapacity=\"49575\" Discharge=\"12992\" FullChargeCapacity=\"49575\"/>"
            + "<UsageEntry Timestamp=\"2026-12-19T16:20:42Z\" Duration=\"36000000000\" Ac=\"0\" EntryType=\"ConnectedStandby\" ChargeCapacity=\"36583\" Discharge=\"991\" FullChargeCapacity=\"49575\"/>"
            + "<UsageEntry Timestamp=\"2026-12-19T17:20:42Z\" Duration=\"783825174092\" Ac=\"0\" EntryType=\"Suspend\" ChargeCapacity=\"35592\" Discharge=\"1161\" FullChargeCapacity=\"49575\"/>"
            + "<UsageEntry Timestamp=\"2026-12-20T15:26:49Z\" Duration=\"20407741055\" Ac=\"1\" EntryType=\"Active\" ChargeCapacity=\"34377\" Discharge=\"-10449\" FullChargeCapacity=\"49284\"/>"
            + "<UsageEntry Timestamp=\"2026-12-28T07:36:33Z\" Duration=\"18446744073709465955\" Ac=\"1\" EntryType=\"ReportGenerated\" ChargeCapacity=\"47671\" Discharge=\"0\" FullChargeCapacity=\"49737\"/>"
            + "</RecentUsage><History>"
            + "<HistoryEntry LocalStartDate=\"2026-08-31T03:14:00\" DesignCapacity=\"50039\" FullChargeCapacity=\"50304\" CycleCount=\"0\"/>"
            + "<HistoryEntry LocalStartDate=\"2026-12-26T00:00:00\" DesignCapacity=\"50039\" FullChargeCapacity=\"48403\" CycleCount=\"0\"/>"
            + "</History></BatteryReport>";

        static Reading Charge(double percent, double watts, bool ac)
        {
            Reading r = new Reading();
            r.Full = 50000; r.Left = percent * 500; r.Rate = watts * 1000; r.Ac = ac;
            return r;
        }

        static void BatteryTests(MainForm form, string home)
        {
            // Запись отрезками.
            List<Span> got = new List<Span>();
            Recorder rec = new Recorder(delegate(Span s) { got.Add(s); });
            for (int t = 0; t <= 120; t++) rec.Feed(Charge(80 - t * 0.01, -18, false), t < 90 ? "Game" : "", 1000 + t);
            Check(got.Count == 2 && got[0].Seconds == 60 && got[0].Game == "Game" && Math.Abs(got[0].Rate + 18000) < 1 && got[1].Seconds == 30 && got[1].To == 1090, "отрезок длится минуту и рвётся со сменой игры: " + got.Count);
            rec.Feed(Charge(70, -18, false), "", 5000);
            Check(got.Count == 3 && got[2].To == 1120 && rec.Current.From == 5000, "сон не попадает в отрезок");
            got.Clear(); rec = new Recorder(delegate(Span s) { got.Add(s); });
            for (int t = 0; t <= 1200; t++) rec.Feed(Charge(95, 0, true), "", t);
            Check(got.Count == 2 && got[0].Seconds == 600, "от сети без изменений отрезок длиннее");
            rec.Feed(null, "", 1201); Check(rec.Current == null, "без батареи записи нет");
            rec = new Recorder(delegate(Span s) { got.Add(s); }); got.Clear();
            for (int t = 0; t < 40; t++) rec.Feed(Charge(50, -10, false), "", 900 + t);
            rec.Feed(Charge(50, -10, false), "", 100);
            Check(got.Count == 1 && got[0].Seconds == 39 && rec.Current.From == 100, "часы перевели назад");

            // Файл.
            string path = Path.Combine(home, "charge-test.csv");
            long now = 1800000000;
            Span old = new Span(); old.From = now - 70 * 86400; old.To = old.From + 60; old.Full = 50000; old.Rate = -5000;
            Span a = new Span(); a.From = now - 7200; a.To = now - 3600; a.Full = 50000; a.Left0 = 40000; a.Left1 = 30000; a.Rate = -10000; a.Game = "Иг;ра\n";
            File.Delete(path);
            SpanFile file = new SpanFile(path, now); file.Add(old, a); File.AppendAllText(path, "12;ab");
            file = new SpanFile(path, now);
            Check(file.All.Count == 1 && file.All[0].Line() == a.Line() && file.All[0].Game == "Иг ра " && File.ReadAllLines(path).Length == 1, "старые и испорченные строки выброшены");
            foreach (string bad in new string[] { "", ";;;;;;;", "5;1;1;1;1;1;a;", "1;5;1;1;0;1;a;", "1;5;1;1;1;1;;" }) Check(Span.Parse(bad) == null, "негодная строка: " + bad);

            // Отчёт Windows.
            Report w = Report.Parse(BatteryXml);
            Check(w.Usage.Count == 4 && w.Usage[0].Seconds == 1812 && Math.Abs(w.Usage[0].P0 - 100) < 0.01 && w.Usage[0].Rate < -25000 && w.Usage[1].Sleep && w.Usage[3].Ac && w.Usage[3].Left1 == 44826, "отчёт Windows прочитан");
            Check(w.History.Count == 2 && w.History[1].Full == 48403 && w.History[1].Day == new DateTime(2026, 12, 26), "история ёмкости прочитана");
            List<SleepRun> sleeps = Stats.Sleeps(w.Usage);
            Check(sleeps.Count == 2 && sleeps[0].Deep && !sleeps[1].Deep && Math.Abs(sleeps[1].Percent - 2) < 0.01 && Math.Abs(Stats.SleepRate(sleeps) - 2) < 0.01, "сон отдельно от гибернации");
            Check(double.IsNaN(Stats.SleepRate(new List<SleepRun>())), "без снов среднего нет");
            bool refused = false; try { Report.Parse("<html"); } catch (System.Xml.XmlException) { refused = true; }
            Check(refused, "испорченный отчёт не принят");

            // Кривая: своё поверх Windows, промежуток отмечен.
            long f = w.Usage[0].From;
            Span mine = new Span(); mine.From = f + 600; mine.To = f + 1200; mine.Full = 50000; mine.Left0 = 45000; mine.Left1 = 43000; mine.Rate = -12000; mine.Game = "G";
            List<Span> c = Stats.Curve(new Span[] { mine }, w.Usage, f - 1000, f + 3 * 86400);
            bool solid = true; for (int i = 1; i < c.Count; i++) if (c[i].From < c[i - 1].To || c[i].From - c[i - 1].To > 90) solid = false;
            Check(solid && c[0].From == f && c[0].To == f + 600 && c[1].Game == "G" && c[2].From == f + 1200 && c.Exists(delegate(Span s) { return s.Sleep; }), "кривая без наложений и дыр: " + c.Count);
            Check(Stats.Curve(new Span[0], new Span[0], 0, 100).Count == 0, "пустая кривая");

            // Игры.
            Span ac = a.Clip(a.From, a.To); ac.Ac = true;
            Span brief = a.Clip(a.From, a.From + 100); brief.Game = "Мелочь";
            List<GameUse> games = Stats.Games(new Span[] { a, ac, brief }, now - 86400);
            Check(games.Count == 1 && Math.Abs(games[0].Watts - 10) < 0.01 && Math.Abs(games[0].PerHour - 20) < 0.01 && Math.Abs(games[0].Hours - 5) < 0.01, "расход игры: ватты, проценты, часы");

            // Сроки.
            bool sure;
            Forecast k = new Forecast();
            for (int t = 0; t <= 20; t++) k.Feed(Charge(60, 25, true), t);
            Check(Math.Abs(k.To(Charge(60, 25, true), 80, out sure) - 1440) < 1 && sure, "до 80% при 25 Вт 24 минуты");
            double plain = k.To(Charge(60, 25, true), 100, out sure); Check(!sure, "конец зарядки ещё не известен");
            for (int p = 80; p < 100; p++) { Span s = new Span(); s.Ac = true; s.From = 0; s.To = 60; s.Full = 50000; s.Left0 = p * 500 + 10; s.Left1 = p * 500 + 400; s.Rate = 5000; k.Learn(s); }
            Check(Math.Abs(k.To(Charge(60, 25, true), 100, out sure) - (1440 + 7200)) < 1 && sure && plain < 3000, "конец зарядки медленнее, это учтено");
            Check(double.IsNaN(k.To(Charge(60, 25, true), 50, out sure)), "зарядка ниже не ведёт");
            for (int t = 21; t <= 40; t++) k.Feed(Charge(60, -10, false), t);
            Check(Math.Abs(k.To(Charge(60, -10, false), 20, out sure) - 7200) < 1 && double.IsNaN(k.To(Charge(60, -10, false), 80, out sure)), "разряд до 20%");
            k.Feed(Charge(95, 0, true), 41); Check(double.IsNaN(k.To(Charge(95, 0, true), 100, out sure)), "не заряжается: срока нет");
            Check(Clock.Text(20) == "меньше минуты" && Clock.Text(3600) == "1 ч" && Clock.Text(5400) == "1 ч 30 мин" && Clock.Text(3 * 86400) == "3 дн 0 ч", "время словами");

            // Слабая зарядка.
            WeakCharger weak = new WeakCharger();
            int calls = 0;
            for (int t = 0; t < 300; t++) if (weak.Feed(Charge(50, -4, true), t)) calls++;
            Check(calls == 1 && weak.Active, "слабая зарядка: одно предупреждение");
            for (int t = 300; t < 330; t++) weak.Feed(Charge(50, 5, true), t);
            Check(weak.Active, "короткая передышка не отменяет");
            for (int t = 330; t < 400; t++) weak.Feed(Charge(50, 5, true), t);
            Check(!weak.Active, "зарядка снова справляется");
            for (int t = 400; t < 440; t++) if (weak.Feed(Charge(50, -4, true), t)) calls++;
            for (int t = 440; t < 600; t++) if (weak.Feed(Charge(50, -4, false), t)) calls++;
            Check(calls == 1 && !weak.Active, "от батареи и сразу после подключения молчит");

            // Весь модуль со страницей.
            long clock = Clock.Unix(new DateTime(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc));
            Func<long> realClock = Clock.Now; Func<Reading> realRead = BatteryModule.Read; Func<string, string> realReport = BatteryModule.Windows; Func<string> realFront = BatteryModule.Front;
            double percent = 70, rate = -15; bool mains = false; string answer = BatteryXml;
            Clock.Now = delegate { return clock; };
            BatteryModule.Read = delegate { return rate == 0 && percent == 0 ? null : Charge(percent, rate, mains); };
            BatteryModule.Windows = delegate { if (answer == "") throw new UserException("нет ответа"); return answer; };
            BatteryModule.Front = delegate { return "Cyberpunk2077"; };
            string folder = Path.Combine(home, "data/battery"); if (Directory.Exists(folder)) Directory.Delete(folder, true);
            BatteryModule m = new BatteryModule();
            ModuleHost host = new ModuleHost(form, new ModuleFile { File = "Battery.dll", Module = m }, home);
            Metric[] metrics = Metric.All;   // такой же показатель уже добавил модуль самого окна
            Metric.All = Array.FindAll(metrics, delegate(Metric x) { return x.Id != "battery.target"; }); Metric[] without = Metric.All;
            m.Start(host);
            Metric shown = Metric.Find("battery.target");
            // Настройки оверлея прочитаны раньше, чем модуль добавил показатель. «Изменить» всё равно открывает редактор.
            MonitorPage page = (MonitorPage)typeof(MainForm).GetField("data", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(form);
            MonitorSettings saved = ((Config)typeof(MainForm).GetField("config", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(form)).Monitor;
            Check(Why(delegate { for (int n = 0; n < saved.Presets.Count; n++) { saved.Select(n); using (OverlayEditor e = page.Editor()) { } } saved.Select(0); }) == "" && !saved.Shows("battery.target"), "редактор оверлея с показателем модуля");
            for (int t = 0; t < 400; t++) { clock++; percent -= 15 / 500.0 / 3.6 / 10; m.Tick(); }
            Until(delegate { return m.Wear.Count == 2; });
            Check(m.Wear.Count == 2 && m.Past.All.Count == 3, "история Windows забрана сама, без незаконченного отрезка: " + m.Past.All.Count);
            Check(m.Own.All.Count == 6 && m.Own.All[1].Game == "Cyberpunk2077", "своя запись идёт");
            Check(shown.Text(new Sample()).Value == "–", "цель выше заряда: срока нет");
            mains = true; rate = -3;
            for (int t = 0; t < 90; t++) { clock++; m.Tick(); }
            Check(m.Weak.Active, "модуль заметил слабую зарядку");
            m.Stop();
            Metric.All = without;
            BatteryModule again = new BatteryModule();
            again.Start(new ModuleHost(form, new ModuleFile { File = "Battery.dll", Module = again }, home));
            Check(again.Own.All.Count == m.Own.All.Count && again.Past.All.Count == 3 && Stats.Games(again.Own.All, 0).Count == 1, "после перезапуска всё на месте");
            answer = ""; clock += 90000; again.Tick(); Until(delegate { return again.Problem != ""; });
            Check(again.Problem == "нет ответа" && again.Past.All.Count == 3, "без ответа Windows своя запись остаётся");
            percent = rate = 0; clock++; again.Tick(); Check(again.Last == null, "без батареи модуль работает");
            again.Stop();
            Metric.All = metrics; Clock.Now = realClock; BatteryModule.Read = realRead; BatteryModule.Windows = realReport; BatteryModule.Front = realFront;
        }

        static void Until(Func<bool> done) { Until(done, 5000); }

        static void Until(Func<bool> done, int ms)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
            while (!done() && DateTime.UtcNow < end) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
        }
    }
}
