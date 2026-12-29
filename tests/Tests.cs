using System;
using BlazeButtons.Blaze7;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

using BlazeButtons.Benchmark;
using BlazeButtons.Macros;
using BlazeButtons.Play;
using BlazeButtons.Tuning;

namespace BlazeButtons
{
    // Процессор понарошку: регистры почтового ящика и таблица питания.
    class FakeSmu : IModule
    {
        public int Reject, Tries;
        public long Code = 30, Table = 0x4C0009, Answer = 1;
        public Dictionary<long, long> Regs = new Dictionary<long, long>();
        public List<string> Sent = new List<string>();
        public float[] T = new float[18];
        public FakeSmu() { T[0] = 25; T[2] = 35; T[4] = 28; T[16] = 95; T[17] = 50; }
        public long[] Call(string n, long[] i, int o)
        {
            long[] r = new long[o];
            if (n == "ioctl_update_pm_table" || n == "ioctl_send_smu_command") { Tries++; if (Reject > 0) { Reject--; throw new UserException(n, 1359); } }
            if (n == "ioctl_get_code_name") r[0] = Code;
            else if (n == "ioctl_resolve_pm_table") r[0] = Table;
            else if (n == "ioctl_read_pm_table") Buffer.BlockCopy(T, 0, r, 0, 72);
            else if (n == "ioctl_read_smu_register") r[0] = Regs[i[0]];
            else if (n == "ioctl_write_smu_register")
            {
                Regs[i[0]] = i[1];
                if (i[0] == 0x3B10A20) { Sent.Add("G" + i[1].ToString("X") + ":" + Regs[0x3B10A88]); Regs[0x3B10A80] = Answer; }
                if (i[0] != 0x3B10528) return r;
                long a = Regs[0x3B10998];
                Sent.Add(i[1].ToString("X") + ":" + a);
                Regs[0x3B10578] = Answer;
                if (i[1] == 0x14) T[0] = a / 1000f;
                if (i[1] == 0x15) T[2] = a / 1000f;
                if (i[1] == 0x16) T[4] = a / 1000f;
                if (i[1] == 0x19) T[16] = a;
            }
            return r;
        }
        public void Dispose() { }
    }

    static partial class Tests
    {
        static bool Refuses(Action a) { try { a(); return false; } catch (UserException) { return true; } catch (ArgumentOutOfRangeException) { return true; } }

        const long Sec = 10000000;

        // Игра понарошку: FPS растёт с ваттами всё медленнее, счётчик опаздывает на секунду, limit задаёт предел FPS. Возвращает ватты по полсекунды.
        static int[] Play(AutoPower a, double atTen, double limit, int seconds, Random r, out double fps)
        {
            int[] w = new int[seconds * 2];
            double sum = 0; int n = 0;
            for (int i = 0; i < w.Length; i++)
            {
                int was = i < 3 ? a.W : w[i - 3];
                double f = Math.Min(limit, atTen * Math.Pow(was / 10.0, 0.6)) * (0.985 + 0.03 * r.NextDouble());
                if (i > w.Length / 2) { sum += f; n++; }
                a.Reading(f, 133000000000000000 + (long)i * Sec / 2);
                w[i] = a.W;
            }
            fps = sum / n;
            return w;
        }

        static void SensorTests()
        {
            Check(double.IsNaN(Sensors.MaxByCard(new List<KeyValuePair<string, double>>())), "нет счётчиков видеокарты");
            List<KeyValuePair<string, double>> l = new List<KeyValuePair<string, double>>();
            l.Add(new KeyValuePair<string, double>("pid_1_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 30));
            l.Add(new KeyValuePair<string, double>("pid_2_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 40));
            l.Add(new KeyValuePair<string, double>("pid_1_luid_0x0_0xB_phys_0_eng_0_engtype_3D", 50));
            Check(Sensors.MaxByCard(l) == 70, "загрузка по видеокартам");
            double[] a = Sensors.Parse("=gpu 97.5 2600 71.0 - 2650 3072 3750 -");
            Check(a != null && a[0] == 97.5 && a[1] == 2600 && double.IsNaN(a[3]) && a[5] == 3072 && a[6] == 3750 && double.IsNaN(a[7]) && Sensors.Parse("ошибка") == null, "строка драйвера AMD");

            l.Clear();
            foreach (string t in new string[] { "0,10", "0,2", "0,_Total", "_Total", "0,0" }) l.Add(new KeyValuePair<string, double>(t, t == "0,10" ? 130 : t.Length));
            a = Sensors.Threads(l);
            Check(a.Length == 3 && a[0] == 3 && a[2] == 100, "потоки ЦП по порядку");
            FrameLog fl = new FrameLog();
            Feed(fl, 7, 1, false, 133000000000000000, 133000000000000000 + Sec, Sec / 50);
            a = fl.Recent(7, 133000000000000000 + Sec, 20);
            Check(a.Length == 20 && a[0] == 20 && a[19] == 20 && fl.Recent(7, 133000000000000000 + 9 * Sec, 20) == null, "график кадров");

            MonitorSettings s = new MonitorSettings(); s.Repair();
            s.Items[0].Corner = "bottom"; s.Items[1].Corner = "?"; s.Items[1].On = true; s.Repair();
            Check(s.Rows("bottom").Count == 1 && s.Rows("bottom")[0].Count == 1 && s.Items[1].Corner == null && s.Back == 85, "своё место показателя");
            s.Items[0].Corner = null; s.Items[1].On = false;
            Check(s.Items.Count == Metric.All.Length && s.Items[0].Id == "fps" && s.Size == 100 && s.Shows("cpuw") && !s.Shows("clock"), "показатели по умолчанию");
            MonitorItem x = s.Items[0]; s.Items.RemoveAt(0); s.Items.Insert(3, x); s.Items.Add(x);
            x = new MonitorItem(); x.Id = "нет такого"; s.Items.Insert(0, x); s.Items.Add(null);
            s.Repair();
            Check(s.Items.Count == Metric.All.Length && s.Items[3].Id == "fps", "порядок сохраняется, лишнее убирается");
            s.Size = 105; s.Font = "нет такого"; s.Colors = 99; s.Items[0].Color = 50; s.Repair();
            Check(s.Size == 105 && s.Font == "Segoe UI*" && s.Items[0].Color == 0 && s.Colors == 0, "шрифт и цвета исправляются");
            int[] lines = { 2, 1, 1, 1, 6, 9 };
            for (int k = 0; k < MonitorPreset.Templates.Length; k++)
            {
                s.Fill(k);
                Check(s.Items.Count == Metric.All.Length && s.Shows("fps") && s.Deck == (k > 1) && !s.Shows("npu") && s.Rows(s.Corner).Count >= lines[k] && (k > 3 || s.Rows(s.Corner).Count == lines[k]), "готовый набор " + k + ", строк " + s.Rows(s.Corner).Count);
            }
            s.Fill(2); s.Toggle(s.Item("npu")); s.Font = "Arial"; s.Repair();
            Check(s.Shows("npu") && s.Font == "Arial" && s.Items[0].Id == "fps", "набор Steam Deck можно менять");
            RowTests();
            // Настройки 3.5 и 3.6.
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            Config was = Blazed(Config.Default()); was.Monitor = js.Deserialize<MonitorSettings>("{\"Style\":5,\"Column\":true,\"Size\":100,\"Back\":85,\"DeckBack\":25,\"Font\":\"Segoe UI*\",\"Items\":[{\"Id\":\"clock\",\"On\":true},{\"Id\":\"fps\",\"On\":false}],\"Presets\":[{\"Style\":0},{\"Style\":1},{\"Style\":2,\"InCycle\":true},{\"Style\":3},{\"Style\":4}]}");
            was.Monitor.Repair(); MonitorSettings o35 = was.Monitor;
            Check(o35.Deck && o35.FpsLabel && o35.Back == 25 && o35.Colors == MonitorLook.DeckScheme && o35.Items[0].Id == "clock" && !o35.Shows("fps") && !o35.Shows("npu"), "настройки 3.5: свой пресет");
            Check(o35.Presets[2].Rows("top-left").Count == 1 && o35.Presets[2].Shows("graph") && !o35.Presets[2].Shows("api") && o35.Presets[2].Name == "Deck 2" && o35.Presets[4].Rows("top-left").Count > 8, "настройки 3.5: уровни стали обычными пресетами");
            MonitorPreset o36 = js.Deserialize<MonitorPreset>("{\"Layout\":0,\"Name\":\"Моя\",\"Deck\":true,\"English\":false,\"Back\":50,\"Items\":[{\"Id\":\"fps\",\"On\":true,\"Corner\":\"bottom\"},{\"Id\":\"ram\",\"On\":true}]}"); o36.Repair();
            Check(o36.Name == "Моя" && o36.FpsLabel && !o36.English && o36.Rows("top-left").Count == 1 && o36.Rows("top-left")[0].Count == 2, "настройки 3.6: одна строка");
            o35.Select(2); o35.Fill(1); o35.Toggle(o35.Item("npu")); o35.Step(o35.Item("npu"), 0, 1); o35.Select(0); o35 = Config.FromJson(was.ToJson()).Monitor; o35.Repair();
            Check(o35.Deck && !o35.Presets[2].Deck && o35.Presets[2].Rows("top-left").Count == 2 && o35.Presets[2].Rows("top-left")[1][0].Id == "npu", "изменённый пресет сохраняется вместе со строками");
            MonitorSettings y = new MonitorSettings(); y.Column = true; y.Corner = "bottom"; y.Repair();
            Check(y.Presets.Count == 6 && y.Rows("bottom").Count > 4 && y.Preset(2).Deck && !y.Preset(0).Deck, "прежние настройки стали первым пресетом");
            string way = "";
            for (int k = 0; k < 7; k++) { y.Step(); way += y.On ? y.Current.ToString() : "-"; }
            Check(way == "01234-0", "цикл кнопки: " + way);
            y.Size = 130; y.Select(3); y.InCycle = false; y.Select(0);
            Config saved = Blazed(Config.Default()); saved.Monitor = y;
            string json = saved.ToJson(); MonitorSettings z = Config.FromJson(json).Monitor;
            Check(z.Size == 130 && !z.Preset(3).InCycle && z.Preset(3).Name == "Deck 2" && z.Current == 0, "пресеты сохраняются");
            way = ""; z.On = false; for (int k = 0; k < 5; k++) { z.Step(); way += z.On ? z.Current.ToString() : "-"; }
            Check(way == "0124-", "исключённый пресет пропускается: " + way);

            z.Select(0); z.Add(MonitorPreset.From(1)); Check(z.Current == 6 && z.Name == "Строка", "новый пресет действует сразу");
            z.Remove(2); Check(z.Presets.Count == 6 && z.Current == 5 && z.Name == "Строка", "удалён другой пресет");
            z.Remove(5); Check(z.Current == 4 && z.Name == z.Presets[4].Name, "удалён действующий пресет");

            foreach (long off in new long[] { 0, 40 * Sec, -40 * Sec })   // метки сдвинулись вместе с часами
            {
                long t0 = 133000000000000000; FrameLog q = new FrameLog();
                for (int k = 0; k < 200; k++) q.Add(7, 1, false, t0 + k * Sec / 50, t0 + k * Sec / 50);
                q.Add(7, 1, false, t0 + 500 * Sec, t0 + 4 * Sec);
                for (int k = 201; k < 500; k++) q.Add(7, 1, false, t0 + k * Sec / 50 + off, t0 + k * Sec / 50);
                Check(Math.Abs(q.Fps(7, t0 + 10 * Sec) - 50) < 1 && q.Fps(7, t0 + 14 * Sec) == 0, "сдвиг меток " + off / Sec + " с: " + q.Fps(7, t0 + 10 * Sec));
            }
            Check(Blazed(Config.Default()).LowBattery == 20, "предупреждение включено и без файла настроек");
            BatteryWatch bw = new BatteryWatch();
            DateTime d0 = new DateTime(2026, 12, 28);
            bw.Feed(48, 48, 0, d0); Check(double.IsNaN(bw.Minutes) && bw.Percent == 100 && BatteryWatch.Clock(bw.Minutes) == "–", "батарея полна, времени нет");
            Random rb = new Random(4); double lo = 0, hi = -9999;
            for (int k = 1; k <= 60; k++) { bw.Feed(24, 48, -40 + rb.Next(-15, 16), d0.AddSeconds(5 * k)); if (k > 24) { lo = Math.Min(lo, bw.Minutes); hi = Math.Max(hi, bw.Minutes); } }
            Check(lo > -42 && hi < -31, "время до разряда не прыгает: " + lo.ToString("0") + ".." + hi.ToString("0"));
            Check(BatteryWatch.Clock(-72.9) == "1:12" && BatteryWatch.Clock(40) == "+0:40", "время часами");
            bw.Feed(24, 48, 30, d0.AddSeconds(305)); Check(double.IsNaN(bw.Minutes), "зарядку подключили: считаем заново");
            bw.Feed(24, 48, 30, d0.AddSeconds(320)); Check(Math.Abs(bw.Minutes - 48) < 0.1, "время до полной зарядки");
            string said = "";
            foreach (double pc in new double[] { 25, 20, 19, 10, 9, 5, 4 }) { bw.Feed(pc, 100, -30, d0.AddSeconds(400 + 5 * (30 - pc))); string wn = bw.Warning(20, false); if (wn != null) said += pc + ";"; }
            Check(said == "20;10;5;", "предупреждения один раз на уровень: " + said);
            Check(bw.Warning(20, true) == null && bw.Warning(20, false).StartsWith("Батарея 4%, хватит") && bw.Warning(20, false) == null, "после зарядки предупреждает снова");
            Check(new BatteryWatch().Warning(20, false) == null, "без батареи молчит");
            string sys = "C:\\Windows\\System32\\", own = "D:\\Game\\";
            Func<bool, string[], string> api = delegate(bool dx, string[] m) { return GameApi.Guess(m, dx); };
            Check(api(true, new string[] { sys + "d3d11.dll", sys + "d3d12.dll", sys + "D3D12Core.dll", sys + "vulkan-1.dll" }) == "DX12", "API: DX12");
            Check(api(true, new string[] { sys + "d3d11.dll", sys + "d3d12.dll", sys + "atidxx64.dll", sys + "vulkan-1.dll" }) == "DX11", "API: DX11");
            Check(api(false, new string[] { sys + "vulkan-1.dll", sys + "amdvlk64.dll", sys + "opengl32.dll" }) == "Vulkan", "API: Vulkan");
            Check(api(true, new string[] { sys + "vulkan-1.dll", sys + "amdvlk64.dll", sys + "d3d11.dll" }) == "Vulkan", "API: Vulkan через DXGI");
            Check(api(false, new string[] { sys + "opengl32.dll", sys + "vulkan-1.dll" }) == "OpenGL", "API: OpenGL");
            Check(api(false, new string[] { sys + "d3d9.dll" }) == "DX9" && api(true, new string[0]) == null, "API: DX9 и неизвестный");
            Check(api(false, new string[] { own + "d3d11.dll", sys + "vulkan-1.dll", sys + "amdvlk64.dll" }) == "DXVK", "API: DXVK");
            IntPtr mem = System.Runtime.InteropServices.Marshal.AllocHGlobal(30000);
            for (int k = 0; k < 7500; k++) System.Runtime.InteropServices.Marshal.WriteInt32(mem, k * 4, 0);
            int[] top = { 0x52545353, 0x0002000E, 300, 25000, 2, 4608, 1000, 4 };
            for (int k = 0; k < top.Length; k++) System.Runtime.InteropServices.Marshal.WriteInt32(mem, k * 4, top[k]);
            System.Runtime.InteropServices.Marshal.WriteInt32(mem, 25300, 77); System.Runtime.InteropServices.Marshal.WriteInt32(mem, 25564, 0x1000A);
            Check(Rtss.FindApi(mem, 77) == "Vulkan" && Rtss.FindApi(mem, 78) == null, "API от RTSS");
            System.Runtime.InteropServices.Marshal.WriteByte(mem, 1000 + 4608 + 256, 65);   // место 1 занято другой программой
            Check(Rtss.Write(mem, "one") && Rtss.Write(mem, "two"), "запись в RTSS");
            int e2 = 1000 + 2 * 4608;
            Check(System.Runtime.InteropServices.Marshal.PtrToStringAnsi(mem + e2 + 512) == "two" && System.Runtime.InteropServices.Marshal.PtrToStringAnsi(mem + e2 + 256) == "BlazeButtons"
                && System.Runtime.InteropServices.Marshal.ReadInt32(mem, 32) == 2 && System.Runtime.InteropServices.Marshal.ReadInt32(mem, 36) == 0 && System.Runtime.InteropServices.Marshal.ReadByte(mem, 1000 + 3 * 4608 + 256) == 0, "RTSS: одно место, замок снят");
            Check(Rtss.Write(mem, null) && System.Runtime.InteropServices.Marshal.ReadByte(mem, e2 + 256) == 0 && System.Runtime.InteropServices.Marshal.ReadByte(mem, 1000 + 4608 + 256) == 65, "RTSS: место освобождено");
            Sample tag = new Sample(); tag.Fps = 45; tag.GpuLoad = 97; tag.GpuTemp = 95; tag.Api = "DX12";
            for (int k = 0; k < MonitorPreset.Templates.Length; k++)
            {
                s.Fill(k); string line = MonitorLook.Tagged(s, tag, "");
                foreach (char c in line) if (c > 126) { Check(false, "RTSS: только латиница, стиль " + k + ": " + line); break; }
                Check(line.Contains("45") && line.Length < 4000 && (k < 4 || line.Contains("\n")), "строка RTSS, стиль " + k + ": " + line.Length);
            }
            MonitorSettings old = new MonitorSettings(); old.Repair(); old.Items.RemoveAll(delegate(MonitorItem i) { return i.Id == "api"; });
            MonitorItem moved = old.Items.Find(delegate(MonitorItem i) { return i.Id == "frame"; }); old.Items.Remove(moved); old.Items.Insert(0, moved); old.Repair();
            Check(old.Items[1].Id == "api" && !old.Items[1].On, "новый показатель встаёт к соседу: " + old.Items.FindIndex(delegate(MonitorItem i) { return i.Id == "api"; }));
            Sample wide = new Sample(); Size big = new Size(9000, 9000);
            foreach (int k in new int[] { 0, 1, 3, 4, 5 })
            {
                s.Fill(k); int before = MonitorLook.Blocks(s, wide, "", Color.White, big)[0].Size.Width;
                s.Compact = true; Check(MonitorLook.Blocks(s, wide, "", Color.White, big)[0].Size.Width < before, "компактный вид уже, стиль " + k);
                foreach (MonitorLook.Block b in MonitorLook.Blocks(s, wide, "", Color.White, new Size(700, 2000))) Check(b.Size.Width <= 700, "оверлей помещается, стиль " + k + ": " + b.Size.Width);
            }
            s.Fill(1);
            List<MonitorLook.Block> one = MonitorLook.Blocks(s, wide, "", Color.White, new Size(900, 2000)), full = MonitorLook.Blocks(s, wide, "", Color.White, big);
            Check(one.Count == 1 && one[0].Size.Width <= 900 && one[0].Size.Height < full[0].Size.Height && one[0].Rows.Count == 1, "одна строка мельчает, а не переносится: " + one[0].Size);
            s.Fill(0);
            Sample n = new Sample();
            foreach (Metric m in Metric.All) if (m.Id != "clock") Check(m.Text(n).Value == "–" && !m.Text(n).Hot, "нет данных: " + m.Id);
            n.VramUsed = 2.95; n.VramTotal = 3; n.Fps = 40; n.CpuTemp = 91;
            Check(Metric.Find("vram").Text(n).Hot && Metric.Find("cputemp").Text(n).Hot && Metric.Find("frame").Text(n).Value.StartsWith("25"), "значения показателей");

            // Питание и NPU
            Check(Npu.Tag(0x1F587110) == "luid_0x00000000_0x1F587110", "LUID как в счётчиках");
            List<string> cards = new List<string>(new string[] { Npu.Tag(0x1F587110) });
            Check(Npu.On(cards, "pid_4_luid_0x00000000_0x1f587110_phys_0_eng_0_engtype_Compute") && !Npu.On(cards, "pid_4_luid_0x00000000_0x1F514ECC_phys_0_eng_1_engtype_Compute"), "NPU отличается от видеокарты");
            n = new Sample();
            Metric from = Metric.Find("charger");
            n.Charger = false; n.BatteryW = -20; Check(from.Text(n).Value == "От батареи" && !from.Text(n).Hot && from.Text(n).Latin == "Battery", "от батареи");
            n.Charger = true; Check(from.Text(n).Value == "Зарядки не хватает" && from.Text(n).Hot, "слабая зарядка");
            n.BatteryW = 30; Check(from.Text(n).Value == "Заряжается", "заряжается");
            n.BatteryW = 0; Check(from.Text(n).Value == "От сети", "от сети");
            n.BatteryRate = 61.4; Check(Metric.Find("batrate").Text(n).Value == "+61", "скорость зарядки");
            n.ConsoleMode = 2; n.ConsoleName = "Турбо"; n.WindowsMode = 4;
            Check(Metric.Find("conmode").Text(n).Value == "Турбо" && Metric.Find("winmode").Text(n).Value == "Максимум", "режимы");
            MonitorSettings all = new MonitorSettings(); all.Repair();
            Check(!all.Shows("npu") && !all.Shows("limit") && !all.Shows("conmode") && all.Shows("batrate"), "НПУ выключен по умолчанию");
            foreach (MonitorItem i in all.Items) i.On = true;
            foreach (int k in new int[] { 0, 1 })
            {
                all.Deck = all.English = k == 1;
                foreach (bool c in new bool[] { false, true }) { all.Arrange(c ? 0 : 4); if (!c) Check(all.Rows(all.Corner).Count == 4, "четыре строки"); Check(MonitorLook.Blocks(all, n, "", Color.White, new Size(1896, 1056)).Count == 1, "все показатели сразу, стиль " + k); }
            }
            string rtss = MonitorLook.Tagged(all, n, "").Replace("°", "");
            foreach (char ch in rtss) if (ch > 126) { Check(false, "кириллица в RTSS: " + rtss); break; }
            Check(rtss.Contains("Performance") && rtss.Contains("Max Win"), "режимы для RTSS");
        }

        static string Shape(MonitorPreset p, string corner)
        {
            return string.Join("|", p.Rows(corner).ConvertAll(delegate(List<MonitorItem> r) { return string.Join(",", r.ConvertAll(delegate(MonitorItem i) { return i.Id; }).ToArray()); }).ToArray());
        }

        static void RowTests()
        {
            MonitorPreset p = MonitorPreset.From(2);   // только FPS
            const string c = "top-left";
            foreach (string id in new string[] { "gpuload", "cpuload", "ram" }) p.Toggle(p.Item(id));
            Check(Shape(p, c) == "fps,gpuload,cpuload,ram", "новый показатель в той же строке: " + Shape(p, c));
            p.Toggle(p.Item("gputemp")); Check(Shape(p, c) == "fps,gpuload,gputemp,cpuload,ram", "встаёт к своей группе: " + Shape(p, c));
            p.Step(p.Item("ram"), -1, 0); Check(Shape(p, c) == "fps,gpuload,gputemp,ram,cpuload", "влево: " + Shape(p, c));
            Check(!p.Step(p.Item("cpuload"), 1, 0) && !p.Step(p.Item("fps"), -1, 0), "край строки");
            p.Step(p.Item("ram"), 0, 1); Check(Shape(p, c) == "fps,gpuload,gputemp,cpuload|ram", "вниз, новая строка: " + Shape(p, c));
            Check(!p.Step(p.Item("ram"), 0, 1), "ниже некуда");
            p.Step(p.Item("cpuload"), 0, 1); Check(Shape(p, c) == "fps,gpuload,gputemp|ram,cpuload", "вниз, в строку: " + Shape(p, c));
            p.Step(p.Item("fps"), 0, -1); Check(Shape(p, c) == "fps|gpuload,gputemp|ram,cpuload", "вверх, новая строка: " + Shape(p, c));
            p.Step(p.Item("fps"), 0, 1); Check(Shape(p, c) == "fps,gpuload,gputemp|ram,cpuload", "вниз, прежняя строка исчезла: " + Shape(p, c));
            p.Put(p.Item("ram"), c, 0, 1, false); Check(Shape(p, c) == "fps,ram,gpuload,gputemp|cpuload", "в середину другой строки: " + Shape(p, c));
            p.Put(p.Item("gputemp"), c, 1, 0, true); Check(Shape(p, c) == "fps,ram,gpuload|gputemp|cpuload", "между строк: " + Shape(p, c));
            p.Put(p.Item("fps"), "bottom", 0, 0, true); Check(Shape(p, "bottom") == "fps" && Shape(p, c) == "ram,gpuload|gputemp|cpuload" && p.Scattered, "своё место");
            p.Place("top"); Check(Shape(p, "top") == "ram,gpuload|gputemp|cpuload" && Shape(p, "bottom") == "fps", "перенос общего места");
            p.Place("bottom"); Check(Shape(p, "bottom") == "ram,gpuload|gputemp|cpuload|fps" && !p.Scattered, "общее место встретило отдельный показатель: " + Shape(p, "bottom"));
            p.Put(p.Item("ram"), c, 0, 0, true); p.Gather(); Check(Shape(p, "bottom") == "gpuload|gputemp|cpuload|fps|ram", "собрать в одно место: " + Shape(p, "bottom"));
            p.Arrange(1); Check(Shape(p, "bottom").Split('|').Length == 1, "всё в одну строку");
            p.Arrange(3); Check(Shape(p, "bottom").Split('|').Length == 3, "в три строки: " + Shape(p, "bottom"));
            p.Toggle(p.Item("gputemp")); Check(!p.Shows("gputemp") && p.Snapshot().Items[0] != p.Items[0], "убрать и копия");
        }

        static void AutoTests()
        {
            double f;
            foreach (double limit in new double[] { 1000, 40 })
            {
                AutoPower a = new AutoPower(40, 30);
                int[] w = Play(a, 30, limit, 600, new Random(5), out f);   // 40 FPS получаются примерно на 16 Вт
                int moves = 0, low = 99, high = 0;
                for (int i = 240; i < w.Length; i++) { if (w[i] != w[i - 1]) moves++; low = Math.Min(low, w[i]); high = Math.Max(high, w[i]); }
                Check(low >= 14 && high <= 18 && f > 38.8 && f < 42, "автомощность сходится, предел " + limit + ": " + low + "-" + high + " Вт, " + f.ToString("0.0") + " FPS");
                Check(moves <= 30, "автомощность не дёргается: " + moves + " перемен за 8 минут");
            }
            AutoPower b = new AutoPower(60, 8);
            Play(b, 15, 1000, 60, new Random(1), out f);
            Check(b.W == AutoPower.MaxW, "недостижимая цель: предел");
            b.Retarget(20); Play(b, 15, 1000, 120, new Random(1), out f);
            Check(b.W < 22 && b.W > 13, "новая цель: " + b.W);
            b = new AutoPower(40, 10); int[] up = Play(b, 12, 1000, 20, new Random(1), out f);
            Check(up[up.Length - 1] >= 25, "быстрый подъём: " + up[up.Length - 1]);
            b = new AutoPower(40, 20);
            for (int i = 0; i < 100; i++) b.Reading(0, 133000000000000000 + i * Sec);
            Check(b.W == 20, "без кадров мощность не меняется");
            Check(new AutoPower(40, 35).W == 30, "границы автомощности");
        }

        // Кадры с шагом gap от from до to.
        static void Feed(FrameLog l, int pid, long chain, bool kernel, long from, long to, long gap) { for (long t = from; t < to; t += gap) l.Add(pid, chain, kernel, t); }

        static void BenchTests()
        {
            long z = 133000000000000000;
            FrameLog l = new FrameLog();
            Feed(l, 7, 1, false, z, z + 4 * Sec, Sec / 50);
            Feed(l, 7, 2, false, z + 3 * Sec, z + 4 * Sec, Sec / 10);
            Feed(l, 7, 0, true, z + 3 * Sec, z + 4 * Sec, Sec / 100);
            Feed(l, 8, 0, true, z + 3 * Sec, z + 4 * Sec, Sec / 40);
            Check(Math.Abs(l.Fps(7, z + 4 * Sec) - 50) < 0.5, "FPS: берётся главная цепочка DXGI");
            Check(Math.Abs(l.Fps(8, z + 4 * Sec) - 40) < 0.5, "FPS: без DXGI считает ядро");
            Check(l.Fps(9, z + 4 * Sec) == 0 && l.Fps(7, z + 8 * Sec) == 0, "FPS: нет кадров");
            l = new FrameLog();
            l.Add(1, 1, false, z + 300); l.Add(1, 1, false, z + 100); l.Add(1, 1, false, z + 200);
            l.Record(1, z);
            System.Collections.Generic.List<long> got = l.Recorded(z + 1000);
            Check(got[0] == z + 100 && got[1] == z + 200 && got[2] == z + 300, "FPS: порядок событий");

            got = new System.Collections.Generic.List<long>();
            long at = z;
            for (int i = 0; i <= 200; i++) { got.Add(at); at += i >= 198 ? Sec / 10 : Sec / 100; }
            FrameStats s = FrameStats.From(got);
            Check(s.Frames == 200 && Math.Abs(s.Low - 10) < 0.01 && Math.Abs(s.Fps - 200 / 2.18) < 0.01, "FPS: средний и худшие 1%");

            // Полный замер: кадры приходят с опозданием, посередине игра рывком замирает на 2 секунды.
            l = new FrameLog(); Bench b = new Bench(l); BenchRun r = null; string why = null;
            b.Done += delegate(BenchRun x) { r = x; }; b.Failed += delegate(string x) { why = x; };
            b.Press(3, z);
            for (int n = 0; n < 5 * 75; n++)
            {
                long now = z + n * Sec / 5;
                if (n % 5 == 0 && n > 5 && n / 5 != 30 && n / 5 != 31) Feed(l, 7, 1, false, now - 2 * Sec, now - Sec, Sec / 25);
                if (n % 5 == 0) b.Power(20, 60 + n / 100, 20);
                b.Tick(n < 10 ? 0 : 7, "game", now);
            }
            Check(r != null && why == null && !b.Active && r.Game == "game" && Math.Abs(r.Seconds - 60) < 1.2 && r.Watts == 20 && r.LimitW == 20 && r.TempMax == 63, "замер целиком");
            Check(r != null && Math.Abs(r.Fps - 25 * 58 / 60.0) < 0.5 && r.Low < 12, "замер: рывок учтён");

            r = null; b.Press(0, z);
            b.Tick(0, "", z + Sec); b.Tick(0, "", z + 6 * Sec);
            Check(why == "Не вижу кадров игры" && !b.Active, "замер без игры");
            why = null; b.Press(5, z); b.Press(0, z + Sec);
            Check(why == "Замер отменён" && !b.Active, "замер отменяется");

            // Повторное нажатие заканчивает раньше, закрытая игра тоже.
            foreach (bool press in new bool[] { true, false })
            {
                l = new FrameLog(); b = new Bench(l); r = null;
                b.Done += delegate(BenchRun x) { r = x; };
                Feed(l, 7, 1, false, z - Sec, z, Sec / 30);
                b.Press(0, z);
                for (int n = 0; n < 40; n++)
                {
                    if (n < 20) Feed(l, 7, 1, false, z + n * Sec, z + (n + 1) * Sec, Sec / 25);
                    if (press && n == 15) b.Press(0, z + n * Sec);
                    b.Tick(7, "g", z + n * Sec);
                }
                Check(r != null && Math.Abs(r.Seconds - (press ? 15 : 20)) < 2.6 && Math.Abs(r.Fps - 25) < 0.1, press ? "замер закончен кнопкой" : "игра закрылась");
            }

            string f = Path.Combine(Path.GetTempPath(), "runs-" + Guid.NewGuid() + ".json");
            System.Collections.Generic.List<BenchRun> runs = new System.Collections.Generic.List<BenchRun>();
            runs.Add(r); BenchStore.Save(f, runs); BenchStore.Save(f, runs);
            Check(BenchStore.Load(f, delegate { }).Count == 1 && BenchStore.Load(f, delegate { })[0].Fps == r.Fps, "замеры сохраняются");
            File.Delete(f);
            Check(Config.FromJson("{\"Buttons\":[{\"Id\":\"game\"}]}").Monitor == null && Blazed(Config.Default()).Monitor.Corner == "top-left", "настройки монитора");
        }

        static void TuningTests()
        {
            FakeSmu f = new FakeSmu();
            Smu s = new Smu(f, new System.Threading.Mutex());
            Limits was = s.Read();
            Check(was.Stapm == 25 && was.Fast == 35 && was.Slow == 28 && was.Temp == 95 && was.TempNow == 50, "пределы читаются");
            Limits now = s.Write(15, 25, 15, 85);
            Check(string.Join(" ", f.Sent) == "1:71 14:15000 15:25000 16:15000 19:85", "команды мощности: " + string.Join(" ", f.Sent));
            Check(now.Stapm == 15 && now.Fast == 25 && now.Temp == 85 && !now.Same(was), "пределы после записи");
            Check(now.Refused(15, 25, 85) == "" && now.Refused(15, 38, 85) == "пиковая 25 Вт вместо 38", "видно, чего процессор не дал");
            f.Sent.Clear(); s.WriteUndervolt(10); s.WriteUndervolt(0);
            Check(string.Join(" ", f.Sent) == "4C:1048566 4C:0", "андервольт: " + string.Join(" ", f.Sent));
            f.Sent.Clear(); s.WriteUndervoltGpu(5);
            Check(f.Sent.Count == 1 && f.Sent[0] == "GB7:1048571" && Refuses(delegate { s.WriteUndervoltGpu(21); }), "андервольт графики");
            Check(!TuningSettings.NeedsCharger(30, 35) && TuningSettings.NeedsCharger(31, 35) && TuningSettings.NeedsCharger(30, 36), "когда нужна зарядка");
            f.Sent.Clear();
            Check(Refuses(delegate { s.WriteUndervolt(21); }) && Refuses(delegate { s.WriteUndervolt(-1); }) && Refuses(delegate { s.Write(15, 500, 15, 85); }) && !f.Sent.Exists(delegate(string x) { return x.StartsWith("15:"); }), "опасные значения не уходят");
            f.Answer = 0xFD; Check(Refuses(delegate { s.WriteUndervolt(5); }), "отказ прошивки виден");
            f.Answer = 1; f.T[0] = float.NaN; f.Sent.Clear();
            Check(Refuses(delegate { s.Write(15, 25, 15, 85); }) && f.Sent.Count == 0, "при непонятной таблице ничего не пишем");
            f = new FakeSmu(); s = new Smu(f, new System.Threading.Mutex()); f.Reject = 3;
            Check(s.Read().Fast == 35 && f.Tries == 4, "отклонённый запрос таблицы повторяется");
            f.Reject = 100; f.Tries = 0; f.Sent.Clear();
            Check(Refuses(delegate { s.Write(15, 25, 15, 85); }) && f.Tries == 7 && f.Sent.Count == 0, "повторы не бесконечны");
            f = new FakeSmu(); f.Code = 24; Check(Refuses(delegate { new Smu(f, new System.Threading.Mutex()); }) && f.Sent.Count == 0, "чужой процессор");
            f = new FakeSmu(); f.Table = 0x5D0008; Check(Refuses(delegate { new Smu(f, new System.Threading.Mutex()); }) && f.Sent.Count == 0, "чужая таблица");
            byte[] b = PawnIo.Pack("ioctl_x", new long[] { 0x0102, 3 });
            Check(b.Length == 48 && b[0] == (byte)'i' && b[7] == 0 && b[32] == 2 && b[33] == 1 && b[40] == 3, "запрос к драйверу");
            Check(Refuses(delegate { s.Write(15, 25, 15, 130); }), "температура ограничена");
            TuningSettings t = new TuningSettings(); t.Remember(5000, was, 10, 5);
            Check(t.KnownFactory(5010).Same(was) && t.KnownFactory(9000) == null, "исходные пределы до перезагрузки");
            t = new TuningSettings(); t.Repair();
            Check(t.Presets.Count == 3 && t.NextPreset(-1) == 0 && t.NextPreset(0) == 1 && t.NextPreset(2) == 0 && t.Presets[1].Title() == "Средний: 20/25 Вт", "пресеты по кругу");
            t.LastPreset = 2; Check(t.NextPreset(-1) == 2, "первое нажатие включает последний пресет");
            t.Presets.RemoveAt(2); t.Presets[0].Name = "  "; t.Presets[0].SustainedW = 500; t.Presets[0].Undervolt = 99; t.Repair();
            Check(t.LastPreset == 1 && t.Presets[0].Name == "Пресет 1" && t.Presets[0].SustainedW == 40 && t.Presets[0].PeakW == 40 && t.Presets[0].Undervolt == 20, "границы пресетов");
            string pf = Path.GetTempFileName(), pp;
            Config pc = Blazed(Config.Default()); pc.Buttons[2].Action.Type = "none"; pc.Buttons.RemoveAt(6); pc.Buttons.RemoveAt(3); pc.Save(pf);
            pc = Blazed(Config.Load(pf, out pp));
            Check(pp == null && pc.Buttons[2].Action.Type == "none" && pc.Buttons[3].Id == "morehold" && pc.Buttons[3].Action.Type == "none" && pc.Buttons[6].Id == "combo" && pc.Buttons[6].Action.Type == "preset", "сочетание получает пресеты");
            pc.Buttons[6].Action.Type = "none"; pc.Save(pf); pc = Blazed(Config.Load(pf, out pp)); File.Delete(pf);
            Check(pc.Buttons[6].Action.Type == "none", "выбор пользователя не меняется");
            ComboEngine ce = new ComboEngine();
            Check(ce.Dots(true, 0) == null && ce.Keyboard(100) == "combo" && ce.Dots(false, 200) == null && ce.Tick(900) == null, "сочетание: три точки раньше");
            Check(ce.Keyboard(1000) == null && ce.Dots(true, 1100) == "combo" && ce.Dots(false, 1200) == null && ce.Tick(1900) == null, "сочетание: клавиатура раньше");
            Check(ce.Dots(true, 2000) == null && ce.Dots(false, 2100) == null && ce.Tick(2200) == null && ce.Tick(2400) == "more" && ce.Tick(2800) == null, "три точки отдельно");
            Check(ce.Keyboard(3000) == null && ce.Tick(3100) == null && ce.Tick(3300) == "keyboard" && ce.Tick(3700) == null, "клавиатура отдельно");
            Check(ce.Dots(true, 4000) == null && ce.Dots(false, 4100) == null && ce.Keyboard(4250) == "combo" && ce.Tick(5000) == null, "событие клавиатуры после отпускания");
            Check(ce.Dots(true, 6000) == null && ce.Keyboard(6200) == "combo" && ce.Keyboard(6700) == "combo" && ce.Dots(false, 7000) == null && ce.Tick(8000) == null, "удерживать три точки и листать");
            Check(ce.Dots(true, 9000) == null && ce.Keyboard(20000) == null && ce.Tick(20300) == "keyboard", "потерянное отпускание");
            Check(ce.Keyboard(30000) == null && ce.Keyboard(30200) == "keyboard" && ce.Tick(30500) == "keyboard", "быстрые нажатия клавиатуры не теряются");
            ce = new ComboEngine(); ce.Hold = true;
            Check(ce.Dots(true, 0) == null && ce.Tick(320) == null && ce.Tick(820) == "morehold" && ce.Tick(900) == null && ce.Dots(false, 1500) == null && ce.Tick(2000) == null, "удержание трёх точек");
            Check(ce.Dots(true, 3000) == null && ce.Keyboard(3200) == "combo" && ce.Tick(3820) == null && ce.Dots(false, 4500) == null && ce.Tick(5000) == null, "сочетание отменяет удержание");
            Check(ce.Dots(true, 6000) == null && ce.Dots(false, 6200) == null && ce.Tick(6520) == "more" && ce.Tick(6820) == null, "короткое нажатие при назначенном удержании");
            Check(ce.Dots(true, 8000) == null && ce.Dots(false, 8900) == "morehold" && ce.Tick(9300) == null, "удержание, если таймер опоздал");
            ce.Combo = false;
            Check(ce.Dots(true, 10000) == null && ce.Dots(false, 10200) == "more" && ce.Keyboard(10250) == "keyboard" && ce.Tick(11000) == null, "без сочетания лишнего ожидания нет");
            ce.Hold = false; ce.Combo = true;
            Check(ce.Dots(true, 12000) == null && ce.Tick(12820) == null && ce.Dots(false, 13500) == null && ce.Tick(13820) == "more", "без удержания долгое нажатие остаётся обычным");
            System.Xml.XmlDocument xd = new System.Xml.XmlDocument(); xd.LoadXml(Autostart.TaskXml("S-1-5-21-1", "C:\\A & B\\x.exe"));
            Check(xd.GetElementsByTagName("Command")[0].InnerText == "C:\\A & B\\x.exe" && xd.GetElementsByTagName("RunLevel")[0].InnerText == "HighestAvailable", "задача автозапуска");
            Check(t.SustainedW == 20 && t.PeakW == 28 && t.TempC == 90 && t.Undervolt == 0, "настройки мощности по умолчанию");
            t.SustainedW = 300; t.PeakW = 9; t.TempC = 200; t.Undervolt = 99; t.Repair();
            Check(t.SustainedW == 40 && t.PeakW == 40 && t.TempC == 95 && t.Undervolt == 20, "границы настроек мощности");
        }

        static int failed, passed;
        static string Play(Macro m, int stopAt, out bool whole)
        {
            string log = "";
            int waits = 0;
            MacroPlayer p = new MacroPlayer();
            p.Key = delegate(int vk, bool up) { log += (up ? "-" : "+") + Keys2.Name(vk) + " "; };
            p.Letter = delegate(char c) { log += c + " "; };
            p.Mouse = delegate(string b, bool up) { log += (up ? "-" : "+") + b + " "; };
            p.Wheel = delegate(int n) { log += "w" + n + " "; };
            p.Do = delegate(string t) { log += t + " "; };
            p.Launch = delegate(string t) { if (t == "bad") throw new InvalidOperationException(); log += t + " "; };
            p.Wait = delegate(int ms) { if (ms > 0) { log += ms + " "; waits++; } return waits < stopAt; };
            try { whole = p.Run(m); } catch (InvalidOperationException) { whole = false; }
            return log.Trim();
        }

        static string Steps(MacroRecorder r)
        {
            string s = "";
            foreach (MacroStep x in r.Steps()) s += x.Type + ":" + x.Value + ":" + x.Ms + " ";
            return s.Trim();
        }

        static void MacroTests()
        {
            bool whole;
            Macro m = Macro.New("а", 1, new MacroStep("keys", "Ctrl+S", 0), new MacroStep("wait", "", 200), new MacroStep("text", "ab", 0), new MacroStep("mouse", "wheeldown", 0), new MacroStep("do", "monitor", 0));
            int[] c; Keys2.TryParse("Ctrl", out c);
            string ctrl = Keys2.Name(c[0]);
            Check(Play(m, 99, out whole) == "+" + ctrl + " +S 50 -S -" + ctrl + " 200 a 5 b 5 w-1 monitor" && whole, "порядок шагов");
            m = Macro.New("б", 0, new MacroStep("down", "W", 0), new MacroStep("mouse", "leftdown", 0), new MacroStep("wait", "", 1000));
            Check(Play(m, 5, out whole) == "+W +left 1000 20 1000 20 1000 -W -left" && !whole, "зажатое отпускается при остановке");
            m = Macro.New("в", 3, new MacroStep("mouse", "double", 0));
            Check(Play(m, 99, out whole) == "+left 50 -left 50 +left 50 -left 20 +left 50 -left 50 +left 50 -left 20 +left 50 -left 50 +left 50 -left" && whole, "повторы");
            m = Macro.New("г", 1, new MacroStep("down", "Shift", 0), new MacroStep("launch", "bad", 0));
            Check(Play(m, 99, out whole).Contains(" -") && !whole, "зажатое отпускается при ошибке");
            m = Macro.New("д", 1, new MacroStep("down", "W", 0), new MacroStep("keys", "W+E", 100), new MacroStep("up", "W", 0));
            Check(Play(m, 99, out whole) == "+W +E 100 -E -W", "зажатая клавиша остаётся зажатой");
            Check(Play(Macro.New("е", 0), 99, out whole) == "" && whole, "пустой макрос не зависает");
            Check(Play(Macro.New("ж", 0, new MacroStep("do", "menu", 0)), 3, out whole) == "menu 20 menu 20 menu 20", "повтор без пауз не занимает процессор");

            MacroRecorder r = new MacroRecorder();
            Check(!r.OnKey(0x41, false, 0), "чужое отпускание проходит");
            Check(r.OnKey(0xA3, true, 100) && r.OnKey(0x43, true, 150) && r.OnKey(0x43, true, 180) && r.OnKey(0x43, false, 240) && r.OnKey(0xA3, false, 250), "запись");
            r.OnKey(0x41, true, 752); r.OnKey(0x41, false, 772);
            Check(r.Count == 3 && Steps(r) == "keys:Ctrl+C:90 wait::500 keys:A:50", "сочетание, пауза, клавиша: " + Steps(r));
            r = new MacroRecorder();
            r.OnKey(0x57, true, 0); r.OnKey(0x20, true, 500); r.OnKey(0x20, false, 600); r.OnKey(0x57, false, 1000);
            Check(Steps(r) == "down:W:0 wait::500 down:Space:0 wait::100 up:Space:0 wait::400 up:W:0", "клавиши внахлёст: " + Steps(r));
            r = new MacroRecorder();
            r.OnKey(0x5B, true, 0); r.OnKey(0x44, true, 40);
            foreach (MacroStep s in r.Steps()) Check(s.Valid(), "незаконченное сочетание");
            Check(Steps(r) == "keys:Win+D:50", "неотпущенные клавиши: " + Steps(r));
            for (int vk = 1; vk < 255; vk++)
            {
                r = new MacroRecorder(); r.OnKey(vk, true, 0); r.OnKey(vk, false, 60);
                if (!r.Steps()[0].Valid()) Check(false, "клавиша " + vk);
            }

            List<Macro> list = new List<Macro>();
            m = Macro.New("з", 5000, new MacroStep("wait", "", 9000000), null, new MacroStep("mouse", "нет", 0), new MacroStep("text", "", 0), new MacroStep("keys", "Ctrl+Ё", 0));
            list.Add(m); list.Add(m); list.Add(null);
            string dir = Path.Combine(Path.GetTempPath(), "bb-macros-" + Guid.NewGuid());
            MacrosSettings ms = new MacrosSettings(); ms.Macros = list; ms.KeepNote = false;
            ModuleStore.Save(dir, ms); ModuleStore.Save(dir, ms);
            ms = ModuleStore.Load<MacrosSettings>(dir);
            list = Macro.Repair(ms.Macros);
            Check(ms.KeepNote == false && list.Count == 1 && list[0].Repeat == 999 && list[0].Steps.Count == 1 && list[0].Steps[0].Ms == MacroStep.MostMs, "починка макросов");
            Check(Macro.Repair(null).Count == 0, "настройки без макросов");
            Directory.Delete(dir, true);
            Check(Macro.Plural(1, "a", "b", "c") == "a" && Macro.Plural(22, "a", "b", "c") == "b" && Macro.Plural(12, "a", "b", "c") == "c", "склонение");
            string before = m.Snapshot();
            m.Steps.Clear(); m.Name = "x"; m.Restore(before);
            Check(m.Name == "з" && m.Steps.Count == 5, "отмена");
            Check(Marshal.SizeOf(typeof(Native.INPUT)) == 40 && (int)Marshal.OffsetOf(typeof(Native.INPUT), "mouseExtra") == 32, "размер INPUT");
        }

        static void Check(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine("FAIL " + what); } }

        static byte[] Pad(byte b8, byte b9)
        {
            byte[] r = new byte[64];
            r[0] = 2; r[1] = r[2] = r[3] = r[4] = 0x80; r[8] = b8; r[9] = b9;
            return r;
        }

        // Программа сама кнопок не знает, их добавляет модуль.
        static Config Blazed(Config c) { Blaze.Repair(c.Buttons); return c; }

        static int Main()
        {
            if (Environment.GetCommandLineArgs().Length > 1) return 0;   // так программа читает настройки AMD: запускает саму себя
            List<ButtonBinding> b = Blazed(Config.Default()).Buttons;
            // Кнопка: Win и D почти одновременно
            ChordEngine e = new ChordEngine();
            Check(!e.OnKey(0x5B, true, 1000, b).Swallow, "Win проходит");
            KeyDecision d = e.OnKey(0x44, true, 1003, b);
            Check(d.Swallow && d.Fire != null && d.Fire.Id == "game", "кнопка срабатывает");
            d = e.OnKey(0x44, true, 1500, b);
            Check(d.Swallow && d.Fire == null, "автоповтор не срабатывает");
            Check(e.OnKey(0x44, false, 1510, b).Swallow, "отпускание скрыто");
            Check(!e.OnKey(0x5B, false, 1511, b).Swallow && e.Held == Mods.None, "Win отпущен");
            // Человек: пауза больше
            e.OnKey(0x5B, true, 3000, b);
            d = e.OnKey(0x44, true, 3120, b);
            Check(!d.Swallow && d.Fire == null, "ручной Win+D не тронут");
            Check(!e.OnKey(0x44, false, 3150, b).Swallow, "ручной D отпущен");
            e.OnKey(0x5B, false, 3160, b);
            Check(!e.OnKey(0x44, true, 3161, b).Swallow, "буква D печатается");
            e.OnKey(0x44, false, 3170, b);
            // автоповтор Win не обновляет паузу
            e.OnKey(0x5B, true, 4000, b); e.OnKey(0x5B, true, 4500, b);
            Check(e.OnKey(0x44, true, 4510, b).Fire == null, "повтор Win не сбивает паузу");
            // лишний модификатор
            e = new ChordEngine();
            e.OnKey(0x5B, true, 1, b); e.OnKey(0xA0, true, 2, b);
            Check(e.OnKey(0x44, true, 3, b).Fire == null, "Win+Shift+D не тронут");

            // Запись HID с шумящим байтом
            Learner l = new Learner(0, 1500);
            l.OnReport("X", new byte[] { 5, 10, 0, 1 }, 100);
            l.OnReport("X", new byte[] { 5, 99, 0, 1 }, 200);
            l.OnReport("X", new byte[] { 5, 50, 0, 1 }, 1600);
            Check(l.Result(5000) == null, "шум не записан");
            l.OnReport("X", new byte[] { 5, 51, 0x20, 1 }, 2000);
            Check(l.Result(2100) == null, "ждём остальные сигналы");
            Trigger t = l.Result(2600);
            Check(t != null && t.Type == "hid" && t.Index == 2 && t.Mask == 0x20 && t.Value == 0x20, "HID записан");
            ButtonBinding hb = new ButtonBinding(); hb.Id = "more"; hb.Name = "m"; hb.Trigger = t;
            ButtonBinding[] hs = { hb };
            HidEngine h = new HidEngine();
            Check(h.OnReport("X", new byte[] { 5, 1, 0, 1 }, hs).Count == 0, "покой");
            Check(h.OnReport("X", new byte[] { 5, 1, 0x21, 1 }, hs).Count == 1, "нажатие");
            Check(h.OnReport("X", new byte[] { 5, 1, 0x21, 1 }, hs).Count == 0, "удержание");
            Check(h.OnReport("Y", new byte[] { 5, 1, 0x20, 1 }, hs).Count == 0, "чужое устройство");
            Check(h.OnReport("X", new byte[] { 5 }, hs).Count == 0, "короткий отчёт");
            h.OnReport("X", new byte[] { 5, 1, 0, 1 }, hs);
            Check(h.OnReport("X", new byte[] { 5, 1, 0x20, 1 }, hs).Count == 1, "второе нажатие");
            // Настоящие отчёты Blaze 7 из журнала: контроллер до нажатия молчит
            const string pad = "VID_2F24&PID_0135&MI_03|FF00:0001";
            byte[] idle = Pad(0, 0), dots = Pad(0, 1);
            Config def = Blazed(Config.Default());
            string[] ids = { "more" };
            byte[][] presses = { dots };
            for (int i = 0; i < 1; i++)
            {
                l = new Learner(0, 1500);
                l.OnReport(pad, presses[i], 2000);
                Check(l.Result(2700) == null, "ждём отпускания " + ids[i]);
                l.OnReport(pad, idle, 2800);
                t = l.Result(3400);
                Trigger want = def.Buttons.Find(delegate(ButtonBinding x) { return x.Id == ids[i]; }).Trigger;
                Check(t != null && t.Describe() == want.Describe() && t.Mask == want.Mask, "запись " + ids[i]);
                HidEngine he = new HidEngine();
                List<ButtonBinding> f1 = he.OnReport(pad, presses[i], def.Buttons);
                Check(f1.Count == 1 && f1[0].Id == ids[i], "срабатывает только " + ids[i]);
                Check(he.OnReport(pad, idle, def.Buttons).Count == 0, "отпускание " + ids[i]);
            }
            Check(new HidEngine().OnReport(pad, Pad(0, 2), def.Buttons).Count == 0 && new HidEngine().OnReport(pad, Pad(4, 0), def.Buttons).Count == 0, "чужие биты не срабатывают");
            // Коды WMI из журнала
            string[] codes = { "11", "12", "13", "38" };
            foreach (string code in codes)
            {
                Dictionary<string, string> ev = new Dictionary<string, string>();
                ev["EventDetail"] = "01-" + code + "-00-00-00-00-00-00";
                List<ButtonBinding> m = def.Buttons.FindAll(delegate(ButtonBinding x) { return WmiMatch.Matches(x.Trigger, "IP3_WMIEvent", ev); });
                string wantId = code == "38" ? "keyboard" : "mode";
                Check(m.Count == 1 && m[0].Id == wantId, "WMI " + code);
                l = new Learner(0, 0); l.OnWmi("IP3_WMIEvent", ev, 1);
                Check(Blaze.Complete(l.Result(600)).Describe() == m[0].Trigger.Describe(), "запись WMI " + code);
            }
            Dictionary<string, string> pe = new Dictionary<string, string>(); pe["EventDetail"] = "01-13-00-00-00-00-00-00";
            Check(Blaze.Mode("IP3_WMIEvent", pe) == 0x13 && Blaze.Mode("Other", pe) == 0, "режим из события");
            pe["EventDetail"] = "01-38-00-00-00-00-00-00";
            Check(Blaze.Mode("IP3_WMIEvent", pe) == 0 && PerfMode.Index(0) == -1 && PerfMode.Index(0x12) == 1, "клавиатура не режим");
            // Настоящая последовательность: после перехода в режим мыши отпускания (2:00) нет
            PadMode pm = new PadMode();
            byte[] st = Pad(0, 0); st[0] = 3; byte[] st2 = Pad(0, 2); st2[0] = 3; byte[] st6 = Pad(0, 6); st6[0] = 3;
            for (int round = 0; round < 2; round++)
            {
                long at = 10000 * (round + 1);
                Check(pm.OnReport(pad, Pad(0, 2), at) && !pm.OnReport(pad, st2, at + 21) && !pm.OnReport(pad, Pad(0, 2), at + 55) && !pm.OnReport(pad, st6, at + 66) && pm.Mouse, "геймпад -> мышь");
                Check(pm.TakeTrace() == " 2:02 3:02 2:02 3:06" && pm.TakeTrace() == "", "след переключения");
                Check(pm.OnReport(pad, Pad(0, 2), at + 5000) && !pm.OnReport(pad, st2, at + 5020) && !pm.OnReport(pad, Pad(0, 2), at + 5030)
                    && !pm.OnReport(pad, Pad(0, 0), at + 5150) && !pm.OnReport(pad, st, at + 5160) && !pm.Mouse, "мышь -> геймпад без отпускания");
            }
            Check(!pm.OnReport("другое", Pad(0, 2), 90000) && !pm.OnReport(pad, new byte[] { 2 }, 90000), "чужие отчёты");
            l = new Learner(0, 0); l.OnGuide(1);
            Check(l.Result(600).Type == "guide", "запись кнопки Xbox");
            OverlaySettings os = OverlaySettings.Default(); os.LastCode = 0x12; os.LastBoot = 1000;
            Check(os.KnownCode(1010) == 0x12 && os.KnownCode(5000) == 0, "режим после перезагрузки неизвестен");
            os.PadNotes = null; os.Corner = "x"; os.Show = null; os.Names = new string[] { "А", "" , null }; os.Repair();
            Check(os.PadNotes == true && os.Corner == "top-right" && os.Show == "switch" && os.Names[0] == "А" && os.Names[1] == "Сбалансированный", "настройки оверлея");
            string nf = Path.GetTempFileName(), np; File.WriteAllText(nf, "{\"Buttons\":[{\"Id\":\"game\"}]}");
            Check(Blazed(Config.Load(nf, out np)).Overlay.Names.Length == 3 && np == null && Blazed(Config.Load(nf, out np)).Buttons[1].Id == "gamehold" && Blazed(Config.Load(nf, out np)).Buttons.Count == 7, "настройки без оверлея"); File.Delete(nf);
            Check(def.Buttons[4].Trigger.Describe() != def.Buttons[5].Trigger.Describe(), "режим и клавиатура различаются");
            Check(ChordEngine.FindMissed(0x44, 11, def.Buttons).Id == "game" && ChordEngine.FindMissed(0x44, 120, def.Buttons) == null
                && ChordEngine.FindMissed(0x45, 5, def.Buttons) == null && ChordEngine.FindMissed(0, 0, def.Buttons) == null, "запасной путь");

            // Файл версии 1.0 с неверным сигналом
            string old = Path.Combine(Path.GetTempPath(), "bb-old-" + Guid.NewGuid() + ".json"), oldProblem;
            Config oc = Blazed(Config.Default());
            Trigger bad = new Trigger(); bad.Type = "hid"; bad.Device = pad; bad.ReportId = 2; bad.Index = 1; bad.Mask = 0xFF; bad.Value = 0x80;
            oc.Buttons[2].Trigger = bad; oc.Buttons[2].Action.Value = "Alt+Tab"; oc.Buttons[4].Trigger = null;
            Trigger guess = new Trigger(); guess.Type = "hid"; guess.Device = pad; guess.ReportId = 2; guess.Index = 8; guess.Mask = 4; guess.Value = 4; oc.Buttons[5].Trigger = guess;
            oc.Save(old); oc = Blazed(Config.Load(old, out oldProblem)); File.Delete(old);
            Check(oldProblem == null && oc.Buttons[2].Trigger.Index == 9 && oc.Buttons[2].Trigger.Mask == 1 && oc.Buttons[2].Action.Value == "Alt+Tab"
                && oc.Buttons[4].Trigger.Type == "wmi" && oc.Buttons[5].Trigger.Type == "wmi", "исправление старых настроек");
            Check(DeviceInfo.Wear(50000, 45000) == "10%" && DeviceInfo.Wear(50000, 51000) == "0%" && DeviceInfo.Wear(0, 5) == "неизвестно", "износ батареи");
            List<InfoRow> br = DeviceInfo.BatteryRows(50039, 48286, 41088, false, 0, 12000, 0);
            Check(br[0].Value == "4%" && !br[0].Warn && br[2].Value.StartsWith("85%") && br[3].Value.Contains("3 ч 25 мин") && br[4].Value.Contains("не сообщает"), "строки батареи");
            br = DeviceInfo.BatteryRows(50000, 35000, 36000, true, 20000, 0, 120);
            Check(br[0].Value == "30%" && br[0].Warn && br[2].Value.StartsWith("100%") && br[3].Value.StartsWith("заряжается, 20") && br[4].Value == "120", "изношенная батарея");
            br = DeviceInfo.BatteryRows(0, 0, 0, true, 0, 0, 0);
            Check(br[0].Value == "неизвестно" && br[2].Value == "неизвестно" && br[3].Value == "питание от сети", "батарея без данных");

            // Запись клавиш
            l = new Learner(0, 1500);
            l.OnKey(Mods.Win, 0x44, 3, 1000);
            l.OnKey(Mods.None, 0x41, 9, 2000);
            l.OnKey(Mods.Shift, 0x41, 9, 2000);
            Check(l.Result(9000) == null, "обычные клавиши не записываются");
            l.OnReport("Z", new byte[] { 7, 1 }, 2000); l.OnReport("Z", new byte[] { 7, 0 }, 2050);
            l.OnKey(Mods.Win, 0x44, 3, 2100);
            t = l.Result(2600);
            Check(t.Type == "key" && t.Vk == 0x44 && t.MaxGapMs == 30, "клавиша важнее HID");
            l = new Learner(0, 0); l.OnKey(Mods.None, 0x7C, 99999, 1);
            Check(l.Result(600).MaxGapMs == 0, "F13 без паузы");
            Dictionary<string, string> p = new Dictionary<string, string>(); p["EventDetail"] = "07-01";
            l = new Learner(0, 0); l.OnWmi("APGeEvent", p, 1); t = l.Result(600);
            Check(WmiMatch.Matches(t, "APGeEvent", p), "WMI совпадает");
            p["EventDetail"] = "07-02";
            Check(!WmiMatch.Matches(t, "APGeEvent", p), "другое WMI не совпадает");

            // Приватность журнала
            Check(!Keys2.SafeToLog(Mods.None, 0x41) && !Keys2.SafeToLog(Mods.Shift, 0x31) && !Keys2.SafeToLog(Mods.Ctrl | Mods.Alt, 0x41)
                && !Keys2.SafeToLog(Mods.None, 0x0D) && !Keys2.SafeToLog(Mods.None, 0xBA) && !Keys2.SafeToLog(Mods.None, 0x61), "текст скрыт");
            Check(Keys2.SafeToLog(Mods.Win, 0x44) && Keys2.SafeToLog(Mods.None, 0x7C) && Keys2.SafeToLog(Mods.None, 0x5B), "служебные видны");

            int[] vks;
            MacroTests();
            Check(Keys2.TryParse("Ctrl + shift+Esc", out vks) && vks.Length == 3 && vks[2] == 0x1B, "разбор сочетания");
            Check(!Keys2.TryParse("Win+", out vks) && !Keys2.TryParse("Foo", out vks) && !Keys2.TryParse("A+A", out vks), "ошибки разбора");
            foreach (string s in new string[] { "Win+G", "Alt+Tab", "Win+PrintScreen", "Win+D", "Esc" }) Check(Keys2.TryParse(s, out vks), s);

            // Файл настроек
            string f = Path.Combine(Path.GetTempPath(), "bb-" + Guid.NewGuid() + ".json"), problem;
            Config c = Blazed(Config.Default()); c.Buttons[2].Trigger = hb.Trigger; c.Save(f); c.Buttons[0].Action.Value = "C:\\Игры\\a.exe"; c.Save(f);
            Config c2 = Blazed(Config.Load(f, out problem));
            Check(problem == null && c2.Buttons.Count == 7 && c2.Buttons[2].Trigger.Mask == 0x20 && c2.Buttons[0].Action.Value == "C:\\Игры\\a.exe" && c2.Buttons[4].Trigger.Type == "wmi", "настройки читаются");
            File.WriteAllText(f, "{oops"); c2 = Blazed(Config.Load(f, out problem));
            Check(problem != null && c2.Buttons.Count == 7, "повреждённый файл");
            foreach (string x in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(f) + "*")) File.Delete(x);

            Check(DeviceNames.Short("\\\\?\\HID#VID_0502&PID_1&MI_03&Col01#8&a#{g}") == "VID_0502&PID_1&MI_03&COL01", "имя устройства");
            // Размеры структур Win32 x64
            Check(Marshal.SizeOf(typeof(Native.INPUT)) == 40, "INPUT");
            Check(Marshal.SizeOf(typeof(Native.RAWINPUTHEADER)) == 24, "RAWINPUTHEADER");
            Check(Marshal.SizeOf(typeof(Native.RAWINPUTDEVICELIST)) == 16, "RAWINPUTDEVICELIST");
            Check(Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)) == 16, "RAWINPUTDEVICE");
            Check(Marshal.SizeOf(typeof(Native.KBDLLHOOKSTRUCT)) == 24, "KBDLLHOOKSTRUCT");
            TuningTests();
            BenchTests();
            AutoTests();
            SensorTests();
            ScriptTests();
            CoreTests();
            ModuleTests();
            ButtonTests();
            RogTests();
            WidgetTests();
            UpdateTests();
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
