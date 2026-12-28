using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Мощность")]
[assembly: AssemblyDescription("Пресеты ватт, предел температуры и андервольт для Ryzen через драйвер PawnIO. Античит: некоторые, например FACEIT, не запускали игру, пока в системе есть драйвер PawnIO")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyTrademark("Acer Nitro Blaze 7")]
[assembly: AssemblyVersion("5.2.0.0")]
[assembly: AssemblyFileVersion("5.2.0.0")]

namespace BlazeButtons.Tuning
{
    public class PowerModule : Module
    {
        PowerPage page;
        public override string Id { get { return "power"; } }

        public override void Start(IHost host)
        {
            TuningSettings s = host.Load<TuningSettings>();
            s.Repair();
            Smu.Notes = host.Log;
            page = new PowerPage(s, host);
            host.AddPage(Glyph.Power, page);
            host.Share(page);
            host.AddAction("preset", "Следующий пресет мощности", page.NextPreset);
            IConsole console = host.Find<IConsole>();
            if (console != null) console.ModeChanged += page.ModeChanged;
        }

        public override void Tick() { page.Tick(page.Open); }
        public override void Stop() { page.Release(); }
    }

    // Экран «Мощность». Пределы меняются только касанием пресета, «Применить» или кнопкой консоли и после перезагрузки
    // сами не возвращаются, поэтому неудачный андервольт лечится перезапуском консоли.
    class PowerPage : Page, IPower
    {
        const string DriverPage = "https://pawnio.eu/";
        readonly TuningSettings settings;
        readonly bool admin;
        readonly long boot;
        readonly Action save;
        readonly IHost host;
        readonly List<PresetTile> tiles = new List<PresetTile>();
        readonly Card editor = new Card();
        readonly Caption risk = new Caption("Античит: некоторые, например FACEIT, не запускали игру, пока в системе есть драйвер PawnIO", 14, false, Ui.Warn, true);
        readonly Slider sustained, peak, temp, undervolt, undervoltGpu;
        readonly Switch hold = new Switch("Удерживать", "если консоль вернёт свои ватты, поставить мои снова");
        readonly Btn apply, store, rename, delete, reset, fix;
        readonly object gate = new object();
        Smu smu;                 // только под gate
        Limits factory, wanted;  // только под gate
        bool failed, busy, released, opened, modeChanged, loading;
        int applied, appliedGpu; // включённый сейчас андервольт
        int[] asked;             // только под gate: выбранные Вт, Вт, °C до ограничения для батареи
        string refused = "";     // только под gate
        DateTime nextNote;       // только под gate
        bool askedAc;            // только под gate: было ли питание от сети при записи
        DateTime next = DateTime.MaxValue, pendingAt = DateTime.MaxValue;
        int active = -1, selected; // включённый пресет и открытый в ползунках
        PowerPreset announce;      // чей результат показать в оверлее
        readonly HashSet<object> watching = new HashSet<object>();   // кому нужны свежие ватты, даже когда экран закрыт
        bool watch;
        public event Action<PowerReading> Reading = delegate { };
        public event Action PresetsChanged = delegate { }, Manual = delegate { };   // Manual: человек сам выбрал мощность или режим
        DateTime retry;

        public IList<PowerPreset> Presets { get { return settings.Presets; } }
        public int Active { get { return active; } }
        public int LimitW { get { Limits l = wanted ?? factory; return l == null ? 20 : (int)Math.Round(l.Stapm); } }

        public void Watch(object who, bool on) { if (on) watching.Add(who); else watching.Remove(who); watch = watching.Count > 0; }

        public PowerPage(TuningSettings s, IHost h) : base("Мощность")
        {
            settings = s; host = h; boot = h.BootTime; admin = h.Admin; save = delegate { h.Save(settings); };
            selected = s.LastPreset;
            PowerPreset p = s.Presets[selected];
            sustained = new Slider("Постоянная мощность", TuningSettings.MinW, TuningSettings.MaxSustainedW, p.SustainedW, "Вт");
            peak = new Slider("Пиковая мощность", TuningSettings.MinW, TuningSettings.MaxPeakW, p.PeakW, "Вт");
            temp = new Slider("Предел температуры", TuningSettings.MinTemp, TuningSettings.MaxTemp, p.TempC, "°C");
            undervolt = new Slider("Андервольт ядер", 0, TuningSettings.MaxUndervolt, p.Undervolt, "");
            undervoltGpu = new Slider("Андервольт графики", 0, TuningSettings.MaxUndervolt, p.UndervoltGpu, "");
            undervolt.Note("опыт, начинайте с 5"); undervoltGpu.Note("опыт, начинайте с 5");
            sustained.Changed += delegate { if (peak.Value < sustained.Value) peak.Value = sustained.Value; };
            peak.Changed += delegate { if (sustained.Value > peak.Value) sustained.Value = Math.Min(peak.Value, sustained.Maximum); };
            foreach (Slider x in Sliders()) { x.Changed += Edited; editor.Controls.Add(x); }
            hold.Checked = s.Hold;
            hold.Changed += delegate { settings.Hold = hold.Checked; save(); };
            editor.Controls.Add(hold);
            apply = new Btn("Применить", Look.Primary, delegate { Manual(); active = Matches(settings.Presets[selected]) ? selected : -1; Apply(); });
            store = new Btn("Сохранить", Look.Normal, Store);
            rename = new Btn("Название", Look.Quiet, Rename);
            delete = new Btn("Удалить", Look.Quiet, Delete);
            reset = new Btn("Вернуть заводские", Look.Quiet, Reset);
            fix = new Btn("Перезапустить от администратора", Look.Primary, delegate
            {
                if (!admin) { host.RestartAsAdmin(this); return; }
                if (Sheet.Pick(FindForm(), "Драйвер PawnIO работает постоянно, даже когда программа закрыта. Некоторые античиты, например FACEIT, не запускали с ним игру. Поможет удаление драйвера.", new string[] { "Понимаю, открыть сайт", "Отмена" }, 1) == 0) using (Process.Start(DriverPage)) { }
            });
            Controls.AddRange(new Control[] { risk, editor, apply, store, rename, delete, reset, fix });
            BuildTiles();
            Edited();
            Ready();
            if (admin) Say("Подключаюсь к процессору…", Ui.Warn); else Say("Пресеты и ползунки заработают после запуска от администратора.", Ui.Warn);
        }

        Slider[] Sliders() { return new Slider[] { sustained, peak, temp, undervolt, undervoltGpu }; }

        protected override void Arrange(int width, int height)
        {
            int gap = Ui.Px(Gap), y = Ui.Px(Top0), th = Ui.Px(104), n = Math.Max(4, tiles.Count);
            for (int i = 0; i < tiles.Count; i++)
            {
                int x0 = i * (width + gap) / n, x1 = (i + 1) * (width + gap) / n - gap;
                Put(tiles[i], x0, y, x1 - x0, th);
            }
            Put(risk, Ui.Px(200), Ui.Px(14), Math.Max(0, width - Ui.Px(200) - Ui.Px(290)), Ui.Px(44));
            y += th + gap;
            int bh = Ui.Px(50), by = height - Ui.Px(Foot) - bh, eh = by - gap - y, m = Ui.Px(24), pad = Ui.Px(12), hh = Ui.Px(56);
            Put(editor, 0, y, width, eh);
            int sh = Math.Min(Ui.Px(62), (eh - 2 * pad - hh) / 5), sy = pad;
            foreach (Slider s in Sliders()) { Put(s, m, sy, width - 2 * m, sh); sy += sh; }
            Put(hold, m, sy + (eh - pad - sy - hh) / 2, width - 2 * m, hh);

            int x = 0;
            foreach (Btn b in new Btn[] { fix, apply, store, rename, delete })
            {
                if (b == fix ? !NeedsFix : b == apply && NeedsFix) { Put(b, 0, by, 0, 0); continue; }
                int w = b == apply ? Ui.Px(170) : b.Wide;
                Put(b, x, by, w, bh); x += w + Ui.Px(10);
            }
            Put(reset, width - reset.Wide, by, reset.Wide, bh);
        }

        bool NeedsFix { get { return !admin || noDriver; } }
        bool noDriver;

        void Ready() { apply.Enabled = reset.Enabled = smu != null && !failed && !busyByUser && factory != null; }
        bool busyByUser;

        void BuildTiles()
        {
            foreach (PresetTile t in tiles) { Controls.Remove(t); t.Dispose(); }
            tiles.Clear();
            for (int i = 0; i <= settings.Presets.Count; i++)
            {
                if (i == settings.Presets.Count && i == TuningSettings.MaxPresets) break;
                int n = i;
                PresetTile t = new PresetTile();
                t.Preset = i < settings.Presets.Count ? settings.Presets[i] : null;
                t.Click += delegate { if (t.Preset == null) Add(); else Choose(n); };
                tiles.Add(t); Controls.Add(t);
            }
            Marks();
            PerformLayout();
        }

        void Marks()
        {
            for (int i = 0; i < tiles.Count; i++) { tiles[i].Active = i == active; tiles[i].Selected = i == selected; tiles[i].Invalidate(); }
            PresetsChanged();
        }

        bool Matches(PowerPreset p)
        {
            return p.SustainedW == sustained.Value && p.PeakW == peak.Value && p.TempC == temp.Value && p.Undervolt == undervolt.Value && p.UndervoltGpu == undervoltGpu.Value;
        }

        void Edited()
        {
            if (loading) return;
            foreach (Slider s in new Slider[] { sustained, peak }) { s.Color = Ui.Watts(sustained.Value); s.Invalidate(); }
            temp.Color = Ui.Hot; undervolt.Color = undervoltGpu.Color = Ui.Cool;
            store.Enabled = !Matches(settings.Presets[selected]);
            delete.Enabled = settings.Presets.Count > 1;
        }

        void OpenPreset(int i)
        {
            selected = i;
            PowerPreset p = settings.Presets[i];
            loading = true;
            sustained.Value = p.SustainedW; peak.Value = p.PeakW; temp.Value = p.TempC; undervolt.Value = p.Undervolt; undervoltGpu.Value = p.UndervoltGpu;
            loading = false;
            Edited(); Marks();
        }

        // Касание плитки: сразу включаем, если процессор доступен.
        public void Choose(int i)
        {
            if (Problem() != null) { OpenPreset(i); host.Note(Problem(), Ui.Warn); return; }
            Turn(i, 0);
        }

        void Turn(int i, int wait)
        {
            Manual();
            active = settings.LastPreset = i;
            OpenPreset(i);
            host.Status(settings.Presets[i].Title(), Ui.Watts(settings.Presets[i].SustainedW));
            pendingAt = DateTime.UtcNow.AddMilliseconds(wait);
        }

        void Copy(PowerPreset p) { p.SustainedW = sustained.Value; p.PeakW = peak.Value; p.TempC = temp.Value; p.Undervolt = undervolt.Value; p.UndervoltGpu = undervoltGpu.Value; }

        void Stored(string message) { settings.Repair(); save(); BuildTiles(); Edited(); Say(message); }

        void Store()
        {
            PowerPreset p = settings.Presets[selected];
            Copy(p);
            if (active == selected) active = -1;   // в процессоре ещё старые значения
            Stored("Пресет «" + p.Name + "» сохранён.");
        }

        void Add()
        {
            string name = Sheet.Ask(FindForm(), "Название нового пресета", "Пресет " + (settings.Presets.Count + 1), 30);
            if (string.IsNullOrEmpty(name)) return;
            PowerPreset p = new PowerPreset();
            p.Name = name; Copy(p);
            settings.Presets.Add(p);
            selected = settings.Presets.Count - 1;
            Stored("Пресет «" + name + "» добавлен. Настройте ползунки и нажмите «Сохранить».");
        }

        void Rename()
        {
            PowerPreset p = settings.Presets[selected];
            string name = Sheet.Ask(FindForm(), "Название пресета", p.Name, 30);
            if (string.IsNullOrEmpty(name)) return;
            p.Name = name;
            Stored("Название изменено.");
        }

        void Delete()
        {
            string name = settings.Presets[selected].Name;
            settings.Presets.RemoveAt(selected);
            active = -1; pendingAt = DateTime.MaxValue;
            selected = Math.Min(selected, settings.Presets.Count - 1);
            Stored("Пресет «" + name + "» удалён.");
            OpenPreset(selected);
        }

        // Почему мощностью нельзя управлять; null, если можно.
        public string Problem() { return !admin ? "Мощность: нужны права администратора" : DriverVersion() == null ? "Мощность: нужен драйвер PawnIO" : null; }

        // Автомощность: пресеты не действуют, пока она включена.
        public void AutoStart(int target)
        {
            active = -1; pendingAt = DateTime.MaxValue;
            Marks();
            host.Status("Автомощность: " + target + " FPS", Ui.Good);
        }

        public void AutoStop() { Turn(settings.LastPreset, 0); }

        // false, если процессор сейчас занят прошлой командой.
        public bool AutoWrite(int w)
        {
            if (busy) return false;
            int c = settings.TempC;
            Run(null, delegate
            {
                if (smu == null || factory == null) Connect();
                asked = new int[] { w, Math.Min(35, w + 5), c };
                return WriteAsked();
            });
            return true;
        }

        // Нажатие кнопки консоли. Название видно сразу, а в процессор пишем, когда перестали листать.
        public void NextPreset()
        {
            string problem = Problem();
            if (problem != null) { Say(problem, Ui.Warn); host.Log(problem); host.Note(problem, Ui.Warn); return; }
            Turn(settings.NextPreset(active), 600);
        }

        // Драйвер трогаем только после того, как страницу открыли, выбрали пресет или включили монитор.
        void Connecting()
        {
            if (!admin || busy || (smu != null && !failed)) return;
            bool missing = DriverVersion() == null;
            if (missing != noDriver) { noDriver = missing; fix.Text = "Скачать драйвер PawnIO"; PerformLayout(); }
            if (missing) { Say("Нужен драйвер PawnIO. Установите его и откройте этот экран снова.", Ui.Warn); return; }
            Run(null, Connect);
        }

        Limits Connect()
        {
            if (smu == null) { smu = Smu.Open(); host.Log("PawnIO " + DriverVersion() + ", таблица " + smu.TableVersion.ToString("X")); }
            Limits l = smu.Read();
            if (factory == null && (factory = settings.KnownFactory(boot)) != null) { applied = settings.Applied; appliedGpu = settings.AppliedGpu; }
            if (factory == null) { factory = l; host.Log("Заводские пределы: " + l); }
            return l;
        }

        void Apply()
        {
            settings.SustainedW = sustained.Value; settings.PeakW = peak.Value; settings.TempC = temp.Value; settings.Undervolt = undervolt.Value; settings.UndervoltGpu = undervoltGpu.Value;
            settings.Repair();
            save();
            Marks();
            int w = settings.SustainedW, p = settings.PeakW, c = settings.TempC, u = settings.Undervolt, g = settings.UndervoltGpu;
            Run(TuningSettings.NeedsCharger(w, p) && !Charger.On() ? "Применено с ограничением 30/35 Вт: консоль работает от батареи." : "Применено: " + w + " Вт постоянно, " + p + " Вт в пике.", delegate
            {
                // Записываем намерение заранее: после зависания по журналу видно, какое значение виновато.
                host.Log("Применяю " + w + "/" + p + " Вт, " + c + " °C, андервольт -" + u + ", графики -" + g);
                if (smu == null || factory == null) Connect();
                asked = new int[] { w, p, c };
                Limits l = WriteAsked();
                // Выключение с быстрым запуском сбрасывает андервольт незаметно для программы, поэтому ненулевой пишем всегда.
                if (u != 0 || applied != 0) { smu.WriteUndervolt(u); applied = u; host.Log("Андервольт -" + u + " принят"); }
                if (g != 0 || appliedGpu != 0) { smu.WriteUndervoltGpu(g); appliedGpu = g; host.Log("Андервольт графики -" + g + " принят"); }
                return l;
            });
        }

        // Заменяется при проверке без Windows.
        internal static Func<string> DriverVersion = PawnIo.InstalledVersion;

        Limits WriteAsked()
        {
            askedAc = Charger.On();
            int w = askedAc ? asked[0] : Math.Min(asked[0], TuningSettings.BatterySustainedW);
            int p = askedAc ? asked[1] : Math.Min(asked[1], TuningSettings.BatteryPeakW);
            wanted = smu.Write(w, p, w, asked[2]);
            host.Log((askedAc ? "От сети" : "От батареи") + ", записано " + w + "/" + p + " Вт, процессор показывает: " + wanted);
            refused = wanted.Refused(w, p, asked[2]);
            return wanted;
        }

        void Reset()
        {
            Manual();
            hold.Checked = false; active = -1;
            Marks();
            Run("Возвращены значения, которые были до изменений.", delegate
            {
                wanted = null; asked = null;
                Limits l = smu.Write(factory.Stapm, factory.Fast, factory.Slow, factory.Temp);
                if (applied != 0) { smu.WriteUndervolt(0); applied = 0; }
                if (appliedGpu != 0) { smu.WriteUndervoltGpu(0); appliedGpu = 0; }
                host.Log("Сброс: " + l);
                return l;
            });
        }

        // Кнопка «Режим» ставит свои пределы. Без удержания они и становятся исходными.
        public void ModeChanged()
        {
            Manual();
            pendingAt = DateTime.MaxValue;
            if (!hold.Checked) { active = -1; Marks(); }
            if (smu == null || failed) return;
            next = DateTime.UtcNow.AddSeconds(2); modeChanged = true;
        }

        public void Tick(bool visible)
        {
            if (!visible) opened = false;
            else if (!opened && host.Window.IsHandleCreated) { opened = true; Connecting(); }
            if (!busy && DateTime.UtcNow >= pendingAt)
            {
                pendingAt = DateTime.MaxValue;
                announce = settings.Presets[active];
                host.Log("Пресет " + announce.Title());
                Apply();
                return;
            }
            if (watch && (smu == null || failed) && !busy && host.Window.IsHandleCreated && DateTime.UtcNow >= retry) { retry = DateTime.UtcNow.AddSeconds(30); Connecting(); return; }
            if (smu == null || failed || busy || DateTime.UtcNow < next || !(visible || watch || hold.Checked || modeChanged || PowerMatters())) return;
            bool keep = hold.Checked, fresh = modeChanged;
            modeChanged = false;
            Run(null, delegate
            {
                Limits l = smu.Read();
                if (fresh) host.Log("После смены режима: " + l + ", " + l.Now());
                else if (DateTime.UtcNow > nextNote) { nextNote = DateTime.UtcNow.AddMinutes(1); host.Log(l.Now()); }
                if (asked != null && askedAc != Charger.On() && TuningSettings.NeedsCharger(asked[0], asked[1]) && (keep || !fresh)) return WriteAsked();
                if (keep && wanted != null && !l.Same(wanted))
                {
                    host.Log("Консоль вернула " + l + ", ставлю свои");
                    return smu.Write(wanted.Stapm, wanted.Fast, wanted.Slow, wanted.Temp);
                }
                if (fresh && !keep) { factory = l; wanted = null; asked = null; }
                return l;
            });
        }

        // Повышенную мощность нужно вовремя снять, даже когда окно скрыто.
        bool PowerMatters() { int[] a = asked; return a != null && TuningSettings.NeedsCharger(a[0], a[1]) && askedAc != Charger.On(); }

        void Run(string done, Func<Limits> work)
        {
            if (busy) return;
            busy = true;
            if (done != null) { busyByUser = true; Ready(); }
            ThreadPool.QueueUserWorkItem(delegate
            {
                Limits l = null; string error = null;
                lock (gate)
                {
                    if (released) return;
                    try { l = work(); }
                    catch (Exception e) { error = e.Message; host.Error((e is UserException ? e.Message : e.ToString())); }
                }
                try { host.Window.BeginInvoke((MethodInvoker)delegate { Finish(l, error, done); }); }
                catch (InvalidOperationException) { }   // окно закрывается
            });
        }

        void Finish(Limits l, string error, string done)
        {
            PowerPreset shown = announce;
            announce = null;
            busy = busyByUser = false; next = DateTime.UtcNow.AddSeconds(watch ? 1 : 2);
            bool first = !apply.Enabled && done == null;
            failed = error != null && done == null;   // после неудачной кнопки связь ещё проверит следующий опрос
            Ready();
            if (factory != null && (settings.Boot != boot || settings.Applied != applied || settings.AppliedGpu != appliedGpu || settings.KnownFactory(boot) == null || !settings.KnownFactory(boot).Same(factory)))
            {
                settings.Remember(boot, factory, applied, appliedGpu);
                save();
            }
            if (shown != null && error != null) { active = -1; host.Note("Пресет не включился: " + error, Ui.Warn); }
            else if (shown != null && refused != "") host.Status(shown.Name + ": принято " + l.Stapm.ToString("0") + "/" + l.Fast.ToString("0") + " Вт", Ui.Warn);
            Marks();
            if (error != null) { Say(error, Ui.Accent); if (failed) hold.Checked = false; return; }
            PowerReading r = new PowerReading();
            r.Watts = l.SlowNow; r.Temp = l.TempNow; r.LimitW = l.Stapm;
            Reading(r);
            Chips(l.SlowNow.ToString("0") + " Вт сейчас", l.TempNow.ToString("0") + " °C");
            sustained.Note("действует " + l.Stapm.ToString("0") + " Вт");
            peak.Note("действует " + l.Fast.ToString("0") + " Вт");
            temp.Note("действует " + l.Temp.ToString("0") + " °C");
            undervolt.Note(applied == 0 ? "опыт, начинайте с 5" : "включён −" + applied);
            undervoltGpu.Note(appliedGpu == 0 ? "опыт, начинайте с 5" : "включён −" + appliedGpu);
            if (done != null && asked != null && refused != "") Say("Процессор ограничил: " + refused + ".", Ui.Warn);
            else if (done != null) Say(done);
            else if (first) Say("Коснитесь пресета, чтобы включить его.");
        }

        public void Release()
        {
            lock (gate)
            {
                released = true;
                if (smu == null) return;
                // Без программы некому снизить мощность при отключении зарядки.
                try
                {
                    if (asked != null && askedAc && TuningSettings.NeedsCharger(asked[0], asked[1]))
                        smu.Write(Math.Min(asked[0], TuningSettings.BatterySustainedW), Math.Min(asked[1], TuningSettings.BatteryPeakW), Math.Min(asked[0], TuningSettings.BatterySustainedW), asked[2]);
                }
                catch (Exception e) { host.Error("при выходе: " + e.Message); }
                smu.Dispose();
            }
        }
    }
}
