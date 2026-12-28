// Модуль «ROG Strix»: режимы, вентиляторы, предел заряда, подсветка и кнопки ноутбука ASUS вместо G-Helper и Armoury Crate.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("ROG Strix")]
[assembly: AssemblyDescription("Режимы, вентиляторы, предел заряда, Turbo Boost, подсветка и кнопки ROG. Сделан для G531GT. Античит: модуль обращается к драйверу ASUS и управляет подсветкой, с античитами он не проверялся, а из-за некоторых программ подсветки игроков блокировали")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyTrademark("ROG Strix")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace BlazeButtons.Rog
{
    public class RogModule : Module
    {
        // Заменяются в проверках.
        internal static Func<ILaptop> Make = delegate { return new Laptop(); };
        internal static Func<DateTime> Now = delegate { return DateTime.UtcNow; };
        internal static Func<float> Charge = delegate { return SystemInformation.PowerStatus.BatteryLifePercent; };
        internal static Func<string> Old = delegate { string f = RogSettings.OldFile(); return File.Exists(f) ? File.ReadAllText(f) : null; };
        internal static Func<string> Rivals = FindRivals;

        const int HotC = 96, HotSeconds = 10;
        internal const string WmiClass = "AsusAtkWmiEvent";

        internal IHost Host;
        internal RogSettings Settings;
        internal IInput Input;              // null: кнопками управляет другой модуль
        internal bool ModeFailed;   // BIOS отказался включить выбранный режим
        internal string Problem = "Спрашиваю BIOS…", Rival = "", LightProblem = "", Refused = "";
        internal bool Ready, HasLimit, HasFans, HasRange, HasTemp;
        internal int Temp = -1, CpuFan = -1, GpuFan = -1;
        internal readonly List<ButtonBinding> Keys = new List<ButtonBinding>();
        internal event Action Changed = delegate { };

        ILaptop laptop;
        RogPage page;
        readonly Queue<Action> work = new Queue<Action>();
        readonly List<QuickItem> quick = new List<QuickItem>();
        bool busy, reading, hot, plugged, looking;
        DateTime last, nextRead, asked, hotSince = DateTime.MaxValue, nextRivals;
        DateTime saveAt = DateTime.MaxValue, fansAt = DateTime.MaxValue, limitAt = DateTime.MaxValue, lightAt = DateTime.MaxValue;

        public override string Id { get { return "rog"; } }

        public override void Start(IHost host)
        {
            Host = host;
            Settings = host.Load<RogSettings>();
            string imported = "";
            if (!Settings.Started)
            {
                try { string old = Old(); if (old != null && Settings.Import(old)) imported = "Настройки перенесены из G-Helper."; }
                catch (IOException e) { host.Error("настройки G-Helper не прочитаны: " + e.Message); }
                catch (UnauthorizedAccessException e) { host.Error("настройки G-Helper не прочитаны: " + e.Message); }
                Settings.Started = true;
            }
            Settings.Repair();
            host.Save(Settings);
            laptop = Make();
            plugged = Charger.On();
            last = Now();
            page = new RogPage(this, imported);
            host.AddPage(Glyph.Modes, page);
            AddActions();
            Metric("cpufan", "Вентилятор процессора", "об/мин", delegate { return CpuFan < 0 ? -1 : CpuFan * 100; });
            Metric("gpufan", "Вентилятор видеокарты", "об/мин", delegate { return GpuFan < 0 ? -1 : GpuFan * 100; });
            Metric("cputemp", "Процессор по датчику ASUS", "°C", delegate { return Temp; });

            string why = "";
            bool mode = false, limit = false, fans = false, range = false, temp = false;
            Do(delegate
            {
                why = laptop.Open();
                if (why != "") return;
                mode = laptop.Read(Bios.Mode) >= 0; limit = laptop.Read(Bios.Limit) >= 0; fans = laptop.Read(Bios.CpuFan) >= 0;
                range = laptop.Read(Bios.CpuRange) >= 0 && laptop.Read(Bios.GpuRange) >= 0; temp = laptop.Read(Bios.CpuTemp) > 0;
            }, delegate
            {
                Problem = why != "" ? "Не работает: " + why : mode ? "" : "BIOS этого ноутбука не знает команду режимов";
                Ready = Problem == ""; HasLimit = Ready && limit; HasFans = Ready && fans; HasRange = Ready && range; HasTemp = Ready && temp;
                Host.Log(Ready ? "BIOS отвечает: предел заряда " + limit + ", обороты " + fans + ", пределы оборотов " + range + ", температура " + temp : Problem);
                if (Ready) { ListenKeys(); Reapply(false); }   // на чужом устройстве кнопки остаются другим модулям
                Fresh();
            });
        }

        // ---- Рабочий поток: команды выполняются по одной и по порядку ----

        internal void Do(Action what, Action then)
        {
            work.Enqueue(delegate
            {
                string error = null;
                try { what(); }
                catch (Exception e) { error = e.Message; }
                Host.Ui(delegate { if (error != null) Host.Error(error); then(); busy = false; Pump(); });
            });
            Pump();
        }

        void Pump()
        {
            if (busy || work.Count == 0) return;
            busy = true;
            Action next = work.Dequeue();
            ThreadPool.QueueUserWorkItem(delegate { next(); });
        }

        internal bool Idle { get { return !busy && work.Count == 0; } }

        void Fresh() { foreach (QuickItem q in quick) q.Fresh(); Changed(); }

        // ---- Режим ----

        internal ModeSetup Setup { get { return Modes.Known(Settings.Mode) ? Settings.Setups[Settings.Mode] : null; } }

        internal void SetMode(int mode, bool tell)
        {
            if (!Ready) { if (tell) Host.Note(Problem, Ui.Warn); return; }
            Settings.Mode = mode;
            SaveSoon();
            hot = false; hotSince = DateTime.MaxValue; fansAt = DateTime.MaxValue;
            ModeSetup s = Copy(Settings.Setups[mode]);
            bool windows = Settings.Windows, ranges = HasRange, ok = false, fans = true;
            int[] was = Settings.BoostWas;
            List<string> trouble = new List<string>();
            Do(delegate
            {
                ok = laptop.Write(Bios.Mode, (byte)mode, 0, 0, 0);
                if (!ok) return;
                Thread.Sleep(100);   // с новым режимом BIOS ставит свои обороты, наши пишем после
                if (s.Fans && ranges) fans = Ranges(s);
                try { was = Boost(s.NoBoost, was); } catch (UserException e) { trouble.Add("Turbo Boost: " + e.Message); }
                if (windows) try { laptop.WindowsMode(mode); } catch (UserException e) { trouble.Add("режим Windows: " + e.Message); }
            }, delegate
            {
                Settings.BoostWas = was;
                SaveSoon();
                ModeFailed = !ok;
                Refused = !ok ? "BIOS не принял режим" : !fans ? "BIOS не принял пределы вентиляторов" : trouble.Count > 0 ? "Не вышло: " + string.Join(", ", trouble.ToArray()) : "";
                Host.Log("режим " + mode + (ok ? " принят" : " не принят") + ", вентиляторы " + (s.Fans ? s.CpuMin + "-" + s.CpuMax + "/" + s.GpuMin + "-" + s.GpuMax + (fans ? "" : " не приняты") : "BIOS") + ", Turbo Boost " + (s.NoBoost ? "выкл" : "как в Windows") + (trouble.Count > 0 ? ", " + string.Join(", ", trouble.ToArray()) : ""));
                if (ok)
                {
                    IConsole console = Host.Find<IConsole>();
                    if (console != null) console.SetMode(Modes.Codes[mode]);
                }
                if (tell) Host.Note(Refused != "" ? Refused : Modes.Names[mode], Refused != "" ? Ui.Warn : Modes.Colors[mode]);
                Fresh();
            });
        }

        internal void NextMode() { SetMode(Modes.Next(Settings.Mode), true); }

        static ModeSetup Copy(ModeSetup s)
        {
            ModeSetup c = new ModeSetup();
            c.Fans = s.Fans; c.CpuMin = s.CpuMin; c.CpuMax = s.CpuMax; c.GpuMin = s.GpuMin; c.GpuMax = s.GpuMax; c.NoBoost = s.NoBoost;
            return c;
        }

        bool Ranges(ModeSetup s)
        {
            bool cpu = laptop.Write(Bios.CpuRange, ModeSetup.Range(s.CpuMin, s.CpuMax)), gpu = laptop.Write(Bios.GpuRange, ModeSetup.Range(s.GpuMin, s.GpuMax));
            return cpu && gpu;
        }

        // Возвращает, что нужно будет вернуть потом. null: Windows не трогали.
        const int BoostOn = 2;   // обычное значение Windows

        int[] Boost(bool off, int[] was)
        {
            if (!off)
            {
                // G-Helper выключает Turbo Boost в одном режиме и не возвращает в других. Здесь переключатель всегда говорит правду.
                int[] real = laptop.Boost(), want = was ?? real;
                if (want == null) return null;
                int ac = want[0] == 0 ? BoostOn : want[0], dc = want[1] == 0 ? BoostOn : want[1];
                if (real == null || real[0] != ac || real[1] != dc) laptop.SetBoost(ac, dc);
                return null;
            }
            int[] now = laptop.Boost();
            if (now == null) throw new UserException("Windows не отдала настройку");
            if (now[0] != 0 || now[1] != 0) laptop.SetBoost(0, 0);
            else if (was == null) return null;
            return was ?? now;
        }

        // Ползунки двигают часто, поэтому пишем, когда они остановились.
        internal void FansSoon() { SaveSoon(); fansAt = Now().AddMilliseconds(700); }
        internal void LimitSoon() { SaveSoon(); limitAt = Now().AddMilliseconds(700); }
        internal void LightSoon(int ms) { SaveSoon(); lightAt = Now().AddMilliseconds(ms); }
        internal void SaveSoon() { saveAt = Now().AddSeconds(1); }

        void WriteFans()
        {
            ModeSetup s = Setup;
            if (s == null || !HasRange) return;
            if (!s.Fans) { SetMode(Settings.Mode, false); return; }   // заводские обороты BIOS возвращает вместе с режимом
            ModeSetup c = Copy(s);
            bool ok = false;
            hot = false;
            Do(delegate { ok = Ranges(c); }, delegate { Refused = ok ? "" : "BIOS не принял пределы вентиляторов"; Host.Log("вентиляторы " + c.CpuMin + "-" + c.CpuMax + "/" + c.GpuMin + "-" + c.GpuMax + (ok ? "" : " не приняты")); Fresh(); });
        }

        // ---- Батарея ----

        internal void WriteLimit(bool tell)
        {
            if (!HasLimit || (Settings.Limit == 0 && !Settings.Full)) return;
            int v = Settings.Full ? 100 : Settings.Limit;
            bool ok = false;
            Do(delegate { ok = laptop.Write(Bios.Limit, (byte)v, 0, 0, 0); }, delegate
            {
                Refused = ok ? "" : "BIOS не принял предел заряда";
                Host.Log("предел заряда " + v + "%" + (ok ? "" : " не принят"));
                if (tell) Host.Note(ok ? "Заряд до " + v + "%" : Refused, ok ? Ui.Good : Ui.Warn);
                Fresh();
            });
        }

        internal void SetFull(bool on, bool tell)
        {
            if (!HasLimit || Settings.Limit == 0) return;
            Settings.Full = on;
            SaveSoon();
            WriteLimit(tell);
            Fresh();
        }

        // ---- Подсветка ----

        internal void WriteLight()
        {
            byte[][] packets = Settings.Light.Packets();
            byte[] level = Settings.Light.Brightness();
            Shine(delegate { laptop.Light(packets, level); });
        }

        void Shine(Action what)
        {
            string why = "";
            Do(delegate { try { what(); } catch (UserException e) { why = e.Message; } }, delegate
            {
                if (why != "" && why != LightProblem) Host.Log("подсветка: " + why);
                LightProblem = why;
                Changed();
            });
        }

        internal void Brighter(int by)
        {
            int v = Math.Max(0, Math.Min(3, Settings.Light.Level + by));
            Settings.Light.Level = v;
            SaveSoon();
            byte[] level = Settings.Light.Brightness();
            Shine(delegate { laptop.Light(new byte[0][], level); });
            Host.Note("Подсветка: " + (v == 0 ? "выключена" : v + " из 3"), Ui.Text);
            Changed();
        }

        internal void NextEffect()
        {
            LightSetup l = Settings.Light;
            int i = (Array.IndexOf(LightSetup.Effects, l.Effect) + 1) % LightSetup.Effects.Length;
            l.Effect = LightSetup.Effects[i]; l.Own = true;
            LightSoon(0);
            Host.Note("Подсветка: " + LightSetup.EffectNames[i], Ui.Text);
            Changed();
        }

        // ---- Кнопки и действия ----

        void ListenKeys()
        {
            IInput input = Host.Find<IInput>();
            if (input == null) return;
            try
            {
                input.Start("^" + WmiClass + "$", delegate(ButtonBinding b, bool down) { if (down) input.Run(b); });
            }
            catch (UserException e) { Host.Log("кнопки ноутбука выключены: " + e.Message); return; }
            Input = input;
            Keys.Add(Key(input, "rogkey", "Кнопка ROG", "56", "none", ""));
            Keys.Add(Key(input, "rogf5", "Fn + F5", "174|153", "rog", "next"));
            Keys.Add(Key(input, "rogf4", "Fn + F4", "179", "rog", "effect"));
            Keys.Add(Key(input, "rogmic", "Кнопка микрофона", "124", "none", ""));
            input.Save();
            input.Wmi += delegate(string cls, IDictionary<string, string> p)
            {
                string id;
                if (cls != WmiClass || !p.TryGetValue("EventID", out id)) return;
                Host.Log("событие " + id);
                if (id == "196" || id == "197") Host.Ui(delegate { Brighter(id == "196" ? 1 : -1); });   // Fn+F3 и Fn+F2
            };
        }

        static ButtonBinding Key(IInput input, string id, string name, string codes, string type, string value)
        {
            foreach (ButtonBinding x in input.List) if (x.Id == id) return x;
            ButtonBinding b = new ButtonBinding();
            b.Id = id; b.Name = name;
            b.Trigger = new Trigger();
            b.Trigger.Type = "wmi"; b.Trigger.WmiClass = WmiClass;
            b.Trigger.WmiProps = new Dictionary<string, string>();
            b.Trigger.WmiProps["EventID"] = codes;
            b.Action = new ButtonAction();
            b.Action.Type = type; b.Action.Value = value;
            input.List.Add(b);
            return b;
        }

        void AddActions()
        {
            List<ActionItem> items = new List<ActionItem>();
            items.Add(new ActionItem("Ноутбук: следующий режим", "rog", "next"));
            foreach (int m in Modes.Order) items.Add(new ActionItem("Ноутбук: " + Modes.Names[m], "rog", "mode" + m));
            items.Add(new ActionItem("Подсветка: ярче", "rog", "up"));
            items.Add(new ActionItem("Подсветка: темнее", "rog", "down"));
            items.Add(new ActionItem("Подсветка: другой эффект", "rog", "effect"));
            items.Add(new ActionItem("Один раз зарядить до 100%", "rog", "full"));
            ActionKind k = new ActionKind();
            k.Type = "rog"; k.OnWindow = true; k.Items = delegate { return items; }; k.Run = Act;
            Host.AddActions(k);
            Quick("Турбо", delegate { return Settings.Mode == Modes.Turbo; }, delegate { return Ready; }, delegate { SetMode(Settings.Mode == Modes.Turbo ? Modes.Balanced : Modes.Turbo, true); });
            Quick("Тихий", delegate { return Settings.Mode == Modes.Silent; }, delegate { return Ready; }, delegate { SetMode(Settings.Mode == Modes.Silent ? Modes.Balanced : Modes.Silent, true); });
            Quick("До 100%", delegate { return Settings.Full; }, delegate { return HasLimit && Settings.Limit != 0; }, delegate { SetFull(!Settings.Full, true); });
        }

        void Quick(string title, Func<bool> on, Func<bool> can, Action toggle)
        {
            QuickItem q = new QuickItem();
            q.Title = title; q.On = on; q.Can = can; q.Toggle = toggle;
            quick.Add(q);
            Host.AddQuick(q);
        }

        internal void Act(string what)
        {
            if (what == "next") NextMode();
            else if (what == "up" || what == "down") Brighter(what == "up" ? 1 : -1);
            else if (what == "effect") NextEffect();
            else if (what == "full")
            {
                if (HasLimit && Settings.Limit != 0) SetFull(!Settings.Full, true);
                else Host.Note("Сначала включите предел заряда на странице «ROG Strix»", Ui.Warn);
            }
            else if (what.StartsWith("mode")) SetMode(what[4] - '0', true);
        }

        void Metric(string id, string title, string unit, Func<int> value)
        {
            Host.AddMetric(id, title, "НОУТБУК", unit, delegate { asked = Now(); int v = value(); return v < 0 ? "–" : v.ToString(); });
        }

        // ---- Пять раз в секунду ----

        public override void Tick()
        {
            DateTime now = Now();
            if (Ready)
            {
                bool ac = Charger.On(), woke = now - last > TimeSpan.FromSeconds(15) || now < last;
                if (ac != plugged || woke) { plugged = ac; Reapply(true); }
                if (Settings.Full && Charge() >= 0.995f) { Host.Log("заряжено до 100%"); SetFull(false, false); }
                bool guard = Setup != null && Setup.Capped && HasRange && HasTemp;
                if (now >= nextRead && !reading && (page.Open || guard || now - asked < TimeSpan.FromSeconds(3))) ReadNow(now, guard);
            }
            last = now;
            if (page.Open && now >= nextRivals && !looking)
            {
                nextRivals = now.AddSeconds(5); looking = true;
                ThreadPool.QueueUserWorkItem(delegate { string r = Rivals(); Host.Ui(delegate { looking = false; if (r != Rival) { Rival = r; Changed(); } }); });
            }
            if (now >= fansAt) { fansAt = DateTime.MaxValue; WriteFans(); }
            if (now >= limitAt) { limitAt = DateTime.MaxValue; WriteLimit(false); }
            if (now >= lightAt) { lightAt = DateTime.MaxValue; if (Settings.Light.Own) WriteLight(); }
            if (now >= saveAt) { saveAt = DateTime.MaxValue; Host.Save(Settings); }
        }

        // После запуска, сна и смены питания BIOS мог всё вернуть, поэтому повторяем.
        void Reapply(bool tell)
        {
            int want = plugged ? Settings.OnMains : Settings.OnBattery, was = Settings.Mode;
            if (want < 0) want = was;
            if (want >= 0) SetMode(want, tell && want != was);
            WriteLimit(false);
            if (Settings.Light.Own) WriteLight();
        }

        void ReadNow(DateTime now, bool guard)
        {
            nextRead = now.AddSeconds(2); reading = true;
            int t = -1, c = -1, g = -1;
            Do(delegate { t = laptop.Read(Bios.CpuTemp); c = laptop.Read(Bios.CpuFan); g = laptop.Read(Bios.GpuFan); }, delegate
            {
                reading = false;
                Temp = t > 0 && t < 120 ? t : -1; CpuFan = c < 120 ? c : -1; GpuFan = g < 120 ? g : -1;
                if (guard) Guard();
                Changed();
            });
        }

        // Человек ограничил обороты, а процессор всё равно перегревается: снимаем верхний предел до следующей смены режима.
        void Guard()
        {
            DateTime now = Now();
            if (Temp < HotC) { hotSince = DateTime.MaxValue; return; }
            if (hotSince == DateTime.MaxValue) hotSince = now;
            if (hot || now - hotSince < TimeSpan.FromSeconds(HotSeconds) || Setup == null || !Setup.Capped) return;
            hot = true;
            ModeSetup s = Copy(Setup);
            s.CpuMax = s.GpuMax = 100;
            Host.Log("перегрев " + Temp + "°C, верхний предел вентиляторов снят");
            Host.Note("Процессор горячий: предел вентиляторов снят", Ui.Warn);
            Do(delegate { Ranges(s); }, delegate { });
        }

        internal bool Hot { get { return hot; } }

        // Эти программы пишут в тот же BIOS и перебивают настройки.
        static string FindRivals()
        {
            List<string> l = new List<string>();
            foreach (string[] p in new string[][] { new string[] { "GHelper", "G-Helper" }, new string[] { "ArmouryCrate.Service", "Armoury Crate" } })
            {
                Process[] found = Process.GetProcessesByName(p[0]);
                if (found.Length > 0) l.Add(p[1]);
                foreach (Process x in found) x.Dispose();
            }
            return string.Join(", ", l.ToArray());
        }

        public override void Stop() { Host.Save(Settings); }
    }
}
