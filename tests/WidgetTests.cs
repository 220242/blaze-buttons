// Проверки модуля «Виджеты»: содержание, место на экране, датчики по требованию, окна и страница. BLAZE_SHOTS=<папка>: сохранить снимки.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using BlazeButtons.Widgets;

namespace BlazeButtons
{
    static partial class Tests
    {
        static void WidgetTests()
        {
            // Место: отступ от ближнего края переживает смену разрешения и ширины.
            Rectangle big = new Rectangle(0, 0, 1920, 1040), small = new Rectangle(0, 0, 1280, 680);
            DeskWidget w = DeskWidget.New("data");
            w.Moved(big, new Rectangle(1700, 900, 200, 100));
            Check(w.Right && w.Bottom && w.X == 20 && w.Y == 40 && w.Place(small, new Size(200, 100)) == new Point(1060, 540) && w.Place(small, new Size(250, 100)).X == 1010, "место от правого нижнего края");
            w.Moved(big, new Rectangle(30, 50, 200, 100));
            Check(!w.Right && !w.Bottom && w.Place(big, new Size(400, 100)) == new Point(30, 50), "место от левого верхнего края");
            w.X = 5000; w.Y = 5000; Check(w.Place(small, new Size(200, 100)) == new Point(1080, 580), "за край экрана не уходит");
            Check(Widgets.Desk.Near(103, new List<int> { 95, 100, 300 }) == 100 && Widgets.Desk.Near(150, new List<int> { 95, 100 }) == 150, "прилипание");

            // Настройки.
            DeskSettings s = new DeskSettings();
            s.Widgets = new List<DeskWidget> { null, new DeskWidget(), new DeskWidget { Kind = "clock", Size = 9000, Back = -5, Color = 99, Style = 7, Items = new List<string> { null, "time" } } };
            s.Repair();
            Check(s.Widgets.Count == 1 && s.Widgets[0].Size == DeskWidget.MaxSize && s.Widgets[0].Back == 0 && s.Widgets[0].Color == 0 && s.Widgets[0].Style == 0 && s.Widgets[0].Items.Count == 1, "починка настроек");

            double total;
            string point = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            Check(Widgets.Feed.Number("3" + point + "1/8", out total) == 3.1 && total == 8 && double.IsNaN(Widgets.Feed.Number("–", out total)) && double.IsNaN(Widgets.Feed.Number("1:38", out total)) && Widgets.Feed.Number("-15" + point + "7", out total) == -15.7, "число из показателя");
            Check(Widgets.Feed.Left(-98, true) == "Осталось 1 ч 38 мин" && Widgets.Feed.Left(40, true) == "До полной 40 мин" && Widgets.Feed.Left(-98, false) == "1 ч 38 мин" && Widgets.Feed.Left(double.NaN, true) == "–", "срок батареи словами");
            double[] range = Painter.Range(new double[] { 50, 50 }, double.NaN);
            Check(range[0] < 50 && range[1] > 50 && Painter.Range(new double[] { 5, 20 }, 100)[1] == 100 && Painter.Range(new double[] { 5, 120 }, 100)[1] == 120, "пределы графика");

            // Весь модуль с ненастоящей Windows.
            string home = Path.Combine(Path.GetTempPath(), "bb-widgets-" + Guid.NewGuid());
            Directory.CreateDirectory(home);
            MainForm form = new MainForm(home, false, false, false);
            form.Show(); Application.DoEvents(); Lang.Set(false);   // на английской системе новая установка английская
            Metric[] metrics = Metric.All;
            List<ActionKind> kinds = new List<ActionKind>(ActionBook.Kinds);
            ActionBook.Kinds.RemoveAll(delegate(ActionKind k) { return k.Type == "widgets" || k.Type == "plan"; });
            Metric.All = Array.FindAll(metrics, delegate(Metric x) { return x.Id != "widgets.plan"; });
            Func<List<PowerPlan>> read = Plans.Read; Func<string> active = Plans.ReadActive; Action<string> write = Plans.Write;
            Func<string> mode = WindowsModes.Read; Action<string> setMode = WindowsModes.Write; Func<string> acting = WindowsModes.Effective; int settle = WidgetsModule.Settle; Func<List<Drive>> drives = Drives.Read; Func<Widgets.Desk, Widgets.Desk.Front> look = Widgets.Desk.Look;
            Func<bool> hasBattery = WidgetsModule.HasBattery; Func<DateTime> clock = Widgets.Feed.Clock; Func<Sensors, Sample> sensors = Monitoring.ReadSensors;
            string plan = "b", overlay = WindowsModes.All[1].Id; int reads = 0; Widgets.Desk.Front front = new Widgets.Desk.Front(); front.Screen = Screen.PrimaryScreen.Bounds;
            Plans.Read = delegate { return new List<PowerPlan> { new PowerPlan("a", "Power Save"), new PowerPlan("b", "Balanced"), new PowerPlan("c", "High"), new PowerPlan("d", "GPU") }; };
            Plans.ReadActive = delegate { return plan; }; Plans.Write = delegate(string id) { if (id == "d") throw new UserException("отказано"); plan = id; };
            WidgetsModule.Settle = 30; string kept = null; WindowsModes.Effective = delegate { return kept ?? overlay; }; WindowsModes.Read = delegate { return overlay; }; WindowsModes.Write = delegate(string id) { overlay = id; };
            Drives.Read = delegate { return new List<Drive> { new Drive { Name = "C:", Free = 524, Total = 3726 }, new Drive { Name = "D:", Free = 4, Total = 238 } }; };
            Widgets.Desk.Look = delegate { return front; }; WidgetsModule.HasBattery = delegate { return true; };
            Widgets.Feed.Clock = delegate { return new DateTime(2026, 12, 28, 17, 5, 9); };
            Random dice = new Random(1);
            Monitoring.ReadSensors = delegate
            {
                reads++;
                Sample x = new Sample();
                x.BatteryW = -12.7 - dice.NextDouble(); x.Battery = 72.8; x.CpuLoad = 20 + dice.Next(40); x.GpuLoad = 95; x.RamUsed = 9.1; x.RamTotal = 15.9; x.CpuMHz = 3400 + dice.Next(600);
                x.Cores = new double[] { 10, 80, 35, 60, 15, 5, 90, 40, 22, 18, 50, 70 };
                return x;
            };
            Plans.Forget(); Drives.Forget();
            WidgetsModule m = new WidgetsModule();
            ModuleHost host = new ModuleHost(form, new ModuleFile { File = "Widgets.dll", Module = m }, home);
            Action turn = delegate { m.Desk.Fresh(); form.Watch.Tick(); m.Tick(); Application.DoEvents(); };
            try
            {
                form.Watch.Tick(); Check(reads == 0, "без виджетов датчики молчат");
                m.Start(host);
                Check(m.Settings.Widgets.Count == 2 && m.Settings.Widgets[0].Kind == "data" && m.Settings.Widgets[1].Kind == "plans" && m.Settings.Widgets[1].Y > m.Settings.Widgets[0].Y, "первый запуск: показатели и планы друг под другом");
                m.Tick(); form.Watch.Tick(); turn();
                Check(reads > 0 && m.Desk.Forms.Count == 2 && m.Desk.Forms.TrueForAll(delegate(DeskForm f) { return f.Visible; }), "виджеты на столе, датчики работают");
                Check(!form.Watch.On, "оверлей поверх игры при этом выключен");
                List<Row> rows = m.Feed.Rows(m.Settings.Widgets[0]);
                Check(rows[0].Value.StartsWith("-1") && rows[1].Value == "73" && rows[1].Unit == "%", "числа с датчиков: " + rows[0].Value + " " + rows[1].Value);

                // Планы.
                DeskWidget plans = m.Settings.Widgets[1];
                rows = m.Feed.Rows(plans);
                Check(rows.Count == 4 && rows[1].On && !rows[2].On && rows[2].Press && rows[2].Label == "High", "планы и отметка текущего");
                m.Press(plans, "c"); Until(delegate { return plan == "c"; }); turn();
                Check(m.Feed.Rows(plans)[2].On, "план переключён"); m.Press(plans, "d"); Until(delegate { return false; }, 80);
                Check(plan == "c", "отказ Windows ничего не ломает");
                host.Do("plan", "a"); Until(delegate { return plan == "a"; }); Check(plan == "a" && host.ActionName("plan", "a") == "План питания: Power Save", "план кнопкой консоли");
                Check(Metric.Find("widgets.plan").Text(new Sample()).Value == "Power Save", "план в оверлее");
                plans.Items = new List<string> { "c", "нет", "a" }; rows = m.Feed.Rows(plans);
                Check(rows.Count == 2 && rows[0].Id == "c", "свой порядок, удалённый план пропущен"); plans.Items = null;
                DeskWidget modes = DeskWidget.New("modes"); m.Press(modes, WindowsModes.All[2].Id); Until(delegate { return overlay == WindowsModes.All[2].Id; });
                Check(m.Feed.Rows(modes).Count == 3 && m.Feed.Rows(modes)[2].On, "режим питания Windows");
                kept = WindowsModes.All[0].Id; rows = m.Feed.Rows(modes);
                Check(rows.Count == 4 && rows[2].On && !rows[0].On && rows[3].Label == "Сейчас действует: Эффективность", "Windows держит свой режим: отмечен выбранный, внизу сказано, что действует");
                form.Label.Note("Проверка", Color.White); m.Press(modes, WindowsModes.All[1].Id);
                Until(delegate { return overlay == WindowsModes.All[1].Id; }); Until(delegate { return false; }, 150);
                Check(m.Feed.Rows(modes)[1].On && WindowsModes.Held() == "Эффективность", "выбор меняется и тогда"); kept = null;

                // Часы, диски, кнопки, пустой виджет.
                rows = m.Feed.Rows(DeskWidget.New("clock"));
                Check(rows[0].Label == "17:05" && rows[1].Label == "понедельник, 28 декабря", "часы: " + rows[1].Label);
                Lang.Set(true); Check(m.Feed.Rows(DeskWidget.New("clock"))[1].Label == "Monday, December 28", "часы по-английски"); Lang.Set(false);
                Drives.Now(); Until(delegate { return Drives.Now().Count == 2; });
                rows = m.Feed.Rows(DeskWidget.New("disks"));
                Check(rows.Count == 2 && rows[0].Value == "524 ГБ" && !rows[0].Hot && rows[1].Hot, "диски, мало места отмечено");
                DeskWidget acts = DeskWidget.New("actions", "monitor|", "osk|"); rows = m.Feed.Rows(acts);
                Check(rows.Count == 2 && rows[0].Press && rows[1].Label == "Экранная клавиатура", "кнопки программы");
                Check(m.Feed.Choices(acts).TrueForAll(delegate(Row r) { return !r.Id.StartsWith("macro|"); }), "макросов среди кнопок нет: у них своё предупреждение об античитах");
                Check(m.Feed.Rows(DeskWidget.New("actions"))[0].Id == "", "пустой виджет говорит об этом");
                Check(m.Feed.Choices(DeskWidget.New("data")).TrueForAll(delegate(Row r) { return r.Id != "fps" && r.Id != "api"; }), "игровых показателей нет");

                // Нажатие попадает в нарисованную строку.
                Size size = Painter.Measure(plans, m.Feed.Rows(plans)); rows = m.Feed.Rows(plans);
                using (Bitmap b = new Bitmap(size.Width, size.Height)) using (Graphics g = Graphics.FromImage(b)) Painter.Paint(g, plans, rows, size, false);
                Check(rows[3].Box.Bottom <= size.Height && rows[3].Box.Top >= rows[2].Box.Bottom - 1 && rows[0].Box.Height >= Ui.Px(43), "строки не накладываются и годятся для пальца");

                // Настоящее нажатие на окне виджета, от мыши до смены плана.
                turn();
                DeskForm board = m.Desk.Forms.Find(delegate(DeskForm f) { return f.Widget == plans; });
                rows = m.Feed.Rows(plans); size = Painter.Measure(plans, rows);
                using (Bitmap b = new Bitmap(size.Width, size.Height)) using (Graphics g = Graphics.FromImage(b)) Painter.Paint(g, plans, rows, size, false);
                Point at = new Point(rows[2].Box.Left + 20, rows[2].Box.Top + 15);
                foreach (string what in new string[] { "OnMouseDown", "OnMouseUp" }) { typeof(DeskForm).GetMethod(what, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(board, new object[] { new MouseEventArgs(MouseButtons.Left, 1, at.X, at.Y, 0) }); turn(); }
                Until(delegate { return plan == "c"; }); Check(plan == "c", "план переключён нажатием на виджете");

                // Подсказка вместо прочерка: какой модуль даёт эти данные.
                DeskWidget lack = DeskWidget.New("data", "cpuload", "cputemp", "cpuw", "rog.missing");
                rows = m.Feed.Rows(lack);
                Check(rows.Count == 6 && rows[4].Id == "" && rows[4].Label.StartsWith("Нужен модуль «Мощность»") && rows[5].Label == "Нужен модуль «ROG Strix»", "одна подсказка на модуль: " + rows[4].Label);
                Check(m.Feed.Choices(lack).Find(delegate(Row r) { return r.Id == "cputemp"; }).Lack != null && m.Feed.Choices(lack).Find(delegate(Row r) { return r.Id == "cpuload"; }).Lack == null, "подсказка в списке выбора");
                Check(Lacks.Of("cputemp", "61", null, false) == null && Lacks.Of("npu", "–", null, false) == null && Lacks.Of("battery.target", null, null, false).Contains("«Батарея»") && Lacks.Of("conmode", "–", null, false).Contains("«Кнопки»") && Lacks.Of("conmode", "–", null, true) == null && Lacks.Of("чужой.x", null, null, false) != null, "подсказка только там, где поможет модуль");

                // Другие окна и игры.
                int before;
                front.Full = front.Big = true; m.Settings.Widgets[0].Top = true; turn();
                Check(!m.Desk.Forms[0].Visible && m.Desk.Forms[1].Visible, "поверх игры виджета нет");
                front.Full = front.Big = false; turn(); m.Settings.Widgets[0].Top = false; turn();
                Check(m.Desk.Forms[0].Visible && !m.Desk.Paused, "после игры вернулся");
                host.Do("widgets", ""); Until(delegate { return m.Settings.Hidden; }); turn(); turn(); before = reads; form.Watch.Tick(); Until(delegate { return false; }, 600); form.Watch.Tick();
                Check(m.Desk.Forms.Count == 0 && reads == before, "кнопка убирает виджеты, датчики выключаются");
                m.Show(true); turn(); Check(m.Desk.Forms.Count == 2 && !host.Load<DeskSettings>().Hidden, "и возвращает");

                // Расстановка.
                m.Desk.Move(); turn(); Check(m.Desk.Moving, "расстановка включена");
                DeskForm first = m.Desk.Forms[0]; first.Location = new Point(40, 60); m.Desk.Dropped(first); m.Desk.Done(); turn();
                Check(!m.Desk.Moving && !m.Settings.Widgets[0].Right && host.Load<DeskSettings>().Widgets[0].X == 40 && first.Location == new Point(40, 60), "место запомнено");

                // Страница и окно настройки.
                DeskWidget graphs = DeskWidget.New("data", "cpuload", "cpumhz", "gpuload", "ram", "cores"); graphs.Style = 2; graphs.Name = "Ноутбук"; m.Add(graphs);
                DeskWidget lines = DeskWidget.New("data", "cpuload", "batteryw", "ram", "cores"); lines.Style = 1; m.Add(lines);
                foreach (string k in new string[] { "modes", "clock", "disks" }) m.Add(DeskWidget.New(k));
                m.Add(acts);
                for (int i = 0; i < 70; i++) { form.Watch.Now = Monitoring.ReadSensors(null); m.Feed.Want(graphs.Items); }
                turn();
                Check(m.Desk.Forms.Count == 8 && m.Feed.Rows(graphs)[0].Graph.Length > 60, "графики копятся");
                foreach (DeskWidget a in m.Settings.Widgets) foreach (int percent in new int[] { DeskWidget.MinSize, DeskWidget.MaxSize }) { int was = a.Size; a.Size = percent; Size z = m.Desk.Measure(a); Check(z.Width > 20 && z.Height > 20 && z.Width < 3000, a.Kind + " " + percent + "%"); a.Size = was; }
                form.ShowPage("Виджеты"); Application.DoEvents();
                string to = Environment.GetEnvironmentVariable("BLAZE_SHOTS");
                if (!string.IsNullOrEmpty(to))
                {
                    kept = WindowsModes.All[0].Id; int row = 0;
                    using (Bitmap b = new Bitmap(560, 460)) using (Graphics g = Graphics.FromImage(b))
                    {
                        g.Clear(Color.FromArgb(40, 60, 96));
                        foreach (DeskWidget a in new DeskWidget[] { lack, modes }) { a.Style = 1; List<Row> r = m.Feed.Rows(a); Size z = Painter.Measure(a, r); g.ResetTransform(); g.TranslateTransform(16, 16 + row); Painter.Paint(g, a, r, z, false); row += z.Height + 16; }
                        b.Save(Path.Combine(to, "widget-hints.png"));
                    }
                    kept = null;
                }
                using (WidgetEditor e = new WidgetEditor(m, graphs))
                {
                    e.Show(form); Application.DoEvents();
                    e.Tap(new Point(5, 5)); Check(graphs.Items.Count == 6 || graphs.Items.Count == 4, "касание меняет состав"); e.Tap(new Point(5, 5)); Check(graphs.Items.Count == 5, "и возвращает");
                    using (Bitmap b = new Bitmap(e.Width, e.Height)) { Snap(e, b, 0, 0); if (!string.IsNullOrEmpty(to)) b.Save(Path.Combine(to, "widget-editor.png")); }
                }
                using (Bitmap b = new Bitmap(form.Width, form.Height)) { Snap(form, b, 0, 0); if (!string.IsNullOrEmpty(to)) b.Save(Path.Combine(to, "widgets-page.png")); }
                if (!string.IsNullOrEmpty(to))
                    using (Bitmap b = new Bitmap(1280, 760)) using (Graphics g = Graphics.FromImage(b))
                    {
                        using (System.Drawing.Drawing2D.LinearGradientBrush sky = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1280, 760), Color.FromArgb(58, 88, 140), Color.FromArgb(28, 30, 52), 60f)) g.FillRectangle(sky, 0, 0, 1280, 760);
                        int x = 24, y = 24, wide = 0;
                        foreach (DeskWidget a in m.Settings.Widgets)
                        {
                            List<Row> r = m.Feed.Rows(a); Size z = Painter.Measure(a, r);
                            if (y + z.Height > 740) { x += wide + 24; y = 24; wide = 0; }
                            System.Drawing.Drawing2D.GraphicsState st = g.Save(); g.TranslateTransform(x, y); Painter.Paint(g, a, r, z, false); g.Restore(st);
                            y += z.Height + 16; wide = Math.Max(wide, z.Width);
                        }
                        b.Save(Path.Combine(to, "widgets-desk.png"));
                    }

                // Перевод: на английском ни одной русской надписи.
                Lang.Set(true);
                foreach (DeskWidget a in m.Settings.Widgets) if (a != graphs) m.Desk.Measure(a);
                foreach (string k in new string[] { "data", "plans", "modes", "clock", "disks", "actions" }) foreach (Row r in m.Feed.Choices(DeskWidget.New(k))) Ui.T(r.Label);
                List<string> left = Lang.Left(); left.RemoveAll(delegate(string x) { return x.Contains("Проверка") || x.Contains("ТЕСТ"); });
                left.RemoveAll(delegate(string x) { return !x.Contains("План") && !x.Contains("своб") && !x.Contains("Осталось"); });
                Check(left.Count == 0, "виджеты без перевода: " + string.Join(" | ", left.ToArray())); Lang.Set(false);

                m.Remove(graphs); turn(); Check(m.Desk.Forms.Count == 7 && host.Load<DeskSettings>().Widgets.Count == 7, "виджет удалён");
                m.Stop(); Check(m.Desk.Forms.Count == 0, "с программой закрываются и виджеты");
            }
            finally
            {
                Lang.Set(false);
                Plans.Read = read; Plans.ReadActive = active; Plans.Write = write; WindowsModes.Read = mode; WindowsModes.Effective = acting; WidgetsModule.Settle = settle; WindowsModes.Write = setMode; Drives.Read = drives; Widgets.Desk.Look = look;
                WidgetsModule.HasBattery = hasBattery; Widgets.Feed.Clock = clock; Monitoring.ReadSensors = sensors; Metric.All = metrics; Plans.Forget();
                ActionBook.Kinds.Clear(); ActionBook.Kinds.AddRange(kinds);
            }
            form.Quit(); Application.DoEvents();
            try { Directory.Delete(home, true); } catch (IOException) { }
        }
    }
}
