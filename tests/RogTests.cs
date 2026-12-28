// Проверки модуля «ROG Strix». BIOS ненастоящий, ответы на чтение сняты с G531GT.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using BlazeButtons.Rog;

namespace BlazeButtons
{
    static partial class Tests
    {
        class FakeLaptop : ILaptop
        {
            public readonly List<string> Did = new List<string>();
            public readonly Dictionary<uint, int> Raw = new Dictionary<uint, int>();
            public string Missing = "", LightFails = "";
            public bool Refuse;
            public int[] Now = { 2, 2 };
            void Add(string s) { lock (Did) Did.Add(s); }
            public string Take() { lock (Did) { string s = string.Join(" ", Did.ToArray()); Did.Clear(); return s; } }
            public string Open() { return Missing; }
            public int Read(uint id) { int v; return Raw.TryGetValue(id, out v) ? Bios.Decode(v) : -1; }
            public bool Write(uint id, params byte[] d) { Add((id & 0xFFFFF).ToString("X") + "=" + BitConverter.ToString(d)); return !Refuse; }
            public void Light(byte[][] p, byte[] f) { if (LightFails != "") throw new UserException(LightFails); Add("light" + p.Length + "/" + f[4]); }
            public int[] Boost() { return (int[])Now.Clone(); }
            public void SetBoost(int ac, int dc) { Now = new int[] { ac, dc }; Add("boost" + ac + dc); }
            public void WindowsMode(int m) { Add("win" + m); }
        }

        const string OldConfig = "{\"performance_mode\":1,\"performance_1\":1,\"performance_0\":2,\"charge_limit\":60,\"aura_color\":-1,\"aura_mode\":0,\"keyboard_brightness\":0,\"auto_boost_2\":0,\"auto_apply_1\":1,"
            + "\"fan_profile_cpu_1\":\"14-3F-44-48-4C-50-54-62-11-1A-22-29-34-43-51-5A\",\"fan_profile_gpu_1\":\"14-3F-44-48-4C-50-54-62-16-1F-26-2D-39-47-55-5F\",\"fan_profile_cpu_2\":\"1E-3C-41\"}";

        // Действия и показатели общие на всю программу, а модуль здесь запускается несколько раз.
        static void Forget()
        {
            ActionBook.Kinds.RemoveAll(delegate(ActionKind k) { return k.Type == "rog"; });
            Metric.All = Array.FindAll(Metric.All, delegate(Metric x) { return !x.Id.StartsWith("rog."); });
        }

        // mono не рисует вложенные элементы вместе с окном, поэтому каждый рисуется отдельно.
        static void Snap(Control c, System.Drawing.Bitmap to, int x, int y)
        {
            if (!c.Visible || c.Width <= 0 || c.Height <= 0) return;
            using (System.Drawing.Bitmap own = new System.Drawing.Bitmap(c.Width, c.Height))
            {
                c.DrawToBitmap(own, new System.Drawing.Rectangle(0, 0, own.Width, own.Height));
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(to)) g.DrawImageUnscaled(own, x, y);
            }
            for (int i = c.Controls.Count - 1; i >= 0; i--) Snap(c.Controls[i], to, x + c.Controls[i].Left, y + c.Controls[i].Top);
        }

        static void Shots(MainForm form)
        {
            string to = Environment.GetEnvironmentVariable("BLAZE_SHOTS");
            Page page = null;
            Predicate<Control> dig = null;
            dig = delegate(Control c) { if (c is Page && ((Page)c).Title == "ROG Strix") { page = (Page)c; return true; } foreach (Control x in c.Controls) if (dig(x)) return true; return false; };
            dig(form);
            TabStrip tabs = null;
            bool english = Lang.English; Lang.Set(false);
            foreach (Control c in page.Controls) if (c is TabStrip) tabs = (TabStrip)c;
            for (int i = 0; i < 4; i++)
            {
                tabs.Current = i; tabs.Invalidate();
                page.Height++; page.Height--; Application.DoEvents();
                using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(form.Width, form.Height))
                {
                    Snap(form, b, 0, 0);
                    if (!string.IsNullOrEmpty(to)) b.Save(Path.Combine(to, "rog" + i + ".png"));
                }
            }
            Lang.Set(english);
        }

        static void RogTests()
        {
            // Что уходит в BIOS и в клавиатуру.
            Check(Bios.Decode(0x00010003) == 3 && Bios.Decode(0x00090000) == 0 && Bios.Decode(0) == -1 && Bios.Decode(0x0001002B) == 43, "ответ BIOS");
            Check(BitConverter.ToString(Bios.Request("DEVS", Bios.Limit, new byte[] { 60, 0, 0, 0 })) == "44-45-56-53-08-00-00-00-57-00-12-00-3C-00-00-00", "запрос к BIOS");
            Check(BitConverter.ToString(ModeSetup.Range(17, 90)) == "2B-E5" && BitConverter.ToString(ModeSetup.Range(22, 95)) == "38-F2", "пределы вентиляторов те же, что принял BIOS");
            LightSetup l = new LightSetup(); l.Color = 0xFFFFFF; l.Asleep = true;
            byte[][] p = l.Packets();
            Check(BitConverter.ToString(p[1]) == "5D-41-53-55-53-20-54-65-63-68-2E-49-6E-63-2E" && BitConverter.ToString(p[2]) == "5D-BD-01-FF-1F-FF-FF-FF" && BitConverter.ToString(p[3]).StartsWith("5D-B3-00-00-FF-FF-FF-EB-00-00-") && p[3].Length == 17, "команды подсветки");
            l.Bar = l.Asleep = false; Check(BitConverter.ToString(l.Packets()[2]) == "5D-BD-01-0F-00-33-33-FF", "полоса и сон выключены");

            // Настройки.
            RogSettings s = new RogSettings();
            Check(s.Import(OldConfig) && s.Mode == 1 && s.OnMains == 1 && s.OnBattery == 2 && s.Limit == 60 && s.Light.Own && s.Light.Color == 0xFFFFFF && s.Light.Level == 0, "настройки G-Helper");
            Check(s.Setups[1].Fans && s.Setups[1].CpuMin == 17 && s.Setups[1].CpuMax == 90 && s.Setups[1].GpuMax == 95 && !s.Setups[2].Fans && s.Setups[2].NoBoost && !s.Setups[1].NoBoost, "вентиляторы и Turbo Boost из G-Helper");
            Check(!new RogSettings().Import("{обрыв") && !new RogSettings().Import("[1]") && new RogSettings().Import("{}"), "испорченный файл G-Helper");
            s = new RogSettings(); s.Mode = 9; s.Limit = 5; s.Setups = new ModeSetup[] { new ModeSetup { CpuMax = 10, CpuMin = 90 } }; s.Light = null; s.Repair();
            Check(s.Mode == -1 && s.Limit == 40 && s.Setups.Length == 3 && s.Setups[0].CpuMax == 60 && s.Setups[0].CpuMin == 60 && s.Light != null, "починка настроек");
            Check(Rog.Modes.Next(-1) == 2 && Rog.Modes.Next(2) == 0 && Rog.Modes.Next(0) == 1 && Rog.Modes.Next(1) == 2, "режимы по кругу");

            // Весь модуль.
            string home = Path.Combine(Path.GetTempPath(), "bb-rog-" + Guid.NewGuid());
            Directory.CreateDirectory(home);
            MainForm form = new MainForm(home, false, false, false);
            form.Show(); Application.DoEvents();
            FakeInput input = new FakeInput();
            form.Services.Remove(form.Services.Find(delegate(object o) { return o is IInput; })); form.Services.Add(input);
            IConsole console = (IConsole)form.Services.Find(delegate(object o) { return o is IConsole; });
            FakeLaptop pc = new FakeLaptop();
            foreach (uint id in new uint[] { Bios.Mode, Bios.Limit, Bios.CpuRange, Bios.GpuRange }) pc.Raw[id] = 0x10000;
            pc.Raw[Bios.CpuFan] = 0x1002B; pc.Raw[Bios.GpuFan] = 0x1002A; pc.Raw[Bios.CpuTemp] = 0x1003F;
            Func<ILaptop> make = RogModule.Make; Func<DateTime> clock = RogModule.Now; Func<float> charge = RogModule.Charge; Func<string> old = RogModule.Old, rivals = RogModule.Rivals; Func<bool> mains = Charger.On;
            DateTime now = new DateTime(2026, 12, 28, 9, 0, 0); bool ac = true; float level = 0.5f;
            RogModule.Make = delegate { return pc; }; RogModule.Now = delegate { return now; }; RogModule.Charge = delegate { return level; }; RogModule.Old = delegate { return null; }; RogModule.Rivals = delegate { return ""; }; Charger.On = delegate { return ac; };
            RogModule m = new RogModule();
            Action settle = delegate { DateTime end = DateTime.UtcNow.AddSeconds(5); do { Application.DoEvents(); Thread.Sleep(5); } while (!m.Idle && DateTime.UtcNow < end); Application.DoEvents(); };
            Action<double> pass = delegate(double sec) { while (sec > 0) { now = now.AddSeconds(Math.Min(sec, 1)); sec -= 1; m.Tick(); settle(); } };
            ModuleHost host = new ModuleHost(form, new ModuleFile { File = "Rog.dll", Module = m }, home);
            Forget();
            m.Start(host); settle();
            Check(m.Ready && m.HasRange && pc.Take() == "" && form.Titles.EndsWith("|ROG Strix"), "сам по себе модуль ничего не меняет");

            m.SetMode(1, true); settle();
            Check(pc.Take() == "20075=01-00-00-00 win1" && console.Mode == 0x13, "Турбо");
            m.Setup.Fans = true; m.Setup.CpuMin = 17; m.Setup.CpuMax = 90; m.Setup.GpuMin = 22; m.Setup.GpuMax = 95; m.FansSoon(); pass(1);
            Check(pc.Take() == "10022=2B-E5 10023=38-F2", "пределы вентиляторов");
            m.Settings.Setups[2].NoBoost = true; m.SetMode(2, false); settle();
            Check(pc.Take() == "20075=02-00-00-00 boost00 win2" && m.Settings.BoostWas[0] == 2, "в тихом режиме Turbo Boost выключен");
            m.SetMode(2, false); settle(); Check(m.Settings.BoostWas[0] == 2 && !pc.Take().Contains("boost"), "повтор не теряет прежнее значение");
            m.SetMode(1, false); settle();
            Check(pc.Take() == "20075=01-00-00-00 10022=2B-E5 10023=38-F2 boost22 win1" && m.Settings.BoostWas == null, "Turbo Boost возвращается");

            // Перегрев.
            pc.Raw[Bios.CpuTemp] = 0x10000 + 97; pass(20);
            Check(m.Hot && pc.Take() == "10022=2B-FF 10023=38-FF", "при перегреве верхний предел снят один раз");
            pc.Raw[Bios.CpuTemp] = 0x1003F; m.SetMode(1, false); settle(); Check(!m.Hot && pc.Take().Contains("10022=2B-E5"), "со сменой режима предел возвращается");

            pc.Now = new int[] { 0, 0 }; m.SetMode(1, false); settle(); Check(pc.Now[0] == 2 && pc.Now[1] == 2, "Turbo Boost, оставленный выключенным другой программой, включён"); pc.Take();

            // Питание, сон, заряд.
            m.Settings.OnMains = 1; m.Settings.OnBattery = 2; ac = false; pass(1);
            Check(pc.Take().StartsWith("20075=02") && m.Settings.Mode == 2, "от батареи тихий");
            m.Settings.Limit = 60; ac = true; pass(1);
            string did = pc.Take(); Check(did.StartsWith("20075=01") && did.EndsWith("20057=3C-00-00-00"), "от сети турбо и предел заряда: " + did);
            now = now.AddHours(8); m.Tick(); settle(); did = pc.Take(); Check(did.StartsWith("20075=01") && did.EndsWith("20057=3C-00-00-00"), "после сна всё повторено");
            m.Act("full"); settle(); Check(pc.Take() == "20057=64-00-00-00" && m.Settings.Full, "один раз до 100%");
            level = 1; pass(1); Check(pc.Take() == "20057=3C-00-00-00" && !m.Settings.Full, "после полной зарядки предел вернулся");

            // Кнопки и подсветка.
            Check(input.Classes == "^AsusAtkWmiEvent$" && input["rogf5"].Trigger.WmiProps["EventID"] == "174|153" && input["rogf5"].Action.Value == "next", "кнопки ноутбука");
            Dictionary<string, string> ev = new Dictionary<string, string>(); ev["EventID"] = "56";
            Check(WmiMatch.Matches(input["rogkey"].Trigger, "AsusAtkWmiEvent", ev) && !WmiMatch.Matches(input["rogf5"].Trigger, "AsusAtkWmiEvent", ev), "сигнал кнопки ROG");
            input.Changed(input["rogkey"], true); Check(input.Take(0) == "rogkey", "кнопка ROG нажата");
            ev["EventID"] = "196"; input.Send("AsusAtkWmiEvent", ev); settle(); Check(pc.Take() == "light0/3", "Fn+F3 ярче");
            m.Act("next"); settle(); Check(m.Settings.Mode == 2, "следующий режим"); pc.Take();
            m.Act("effect"); pass(1); Check(pc.Take() == "light6/3" && m.Settings.Light.Own && m.Settings.Light.Effect == 1, "следующий эффект");
            pc.LightFails = "нет клавиатуры"; m.WriteLight(); settle(); Check(m.LightProblem == "нет клавиатуры" && m.Refused == "", "сбой подсветки виден и ничего не ломает");
            pc.LightFails = ""; pc.Refuse = true; m.SetMode(0, false); settle(); Check(m.ModeFailed && m.Refused.Contains("не принял"), "отказ BIOS виден"); pc.Refuse = false; m.SetMode(0, false); settle(); Check(!m.ModeFailed && m.Refused == "", "после удачи отказ снят"); m.WriteLight(); settle(); Check(m.LightProblem == "", "подсветка вернулась"); pc.Take();

            RogSettings saved = host.Load<RogSettings>(); pass(2); saved = host.Load<RogSettings>();
            Check(saved.Started && saved.Limit == 60 && saved.Setups[1].CpuMax == 90 && saved.OnBattery == 2, "настройки сохранены");

            // Страница рисуется на всех вкладках. BLAZE_SHOTS=<папка>: сохранить снимки.
            form.ShowPage("ROG Strix"); m.Settings.Light.Own = true; pass(3);
            Shots(form);

            // Кнопки заняты другим модулем, а драйвера ASUS нет.
            FakeLaptop none = new FakeLaptop(); none.Missing = "драйвера нет"; pc = none;
            m = new RogModule(); Forget(); m.Start(new ModuleHost(form, new ModuleFile { File = "Rog.dll", Module = m }, home)); settle(); m.SetMode(1, false); pass(2);
            Check(!m.Ready && m.Problem.Contains("драйвера нет") && none.Take() == "", "без драйвера модуль молчит");
            Check(m.Input == null && m.Keys.Count == 0, "без драйвера кнопки остаются другим модулям");
            RogModule.Make = make; RogModule.Now = clock; RogModule.Charge = charge; RogModule.Old = old; RogModule.Rivals = rivals; Charger.On = mains;
            form.Quit(); Application.DoEvents();
            try { Directory.Delete(home, true); } catch (IOException) { }
        }
    }
}
