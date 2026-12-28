// Модуль макросов: запуск, надпись и страница.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Макросы")]
[assembly: AssemblyDescription("Цепочки нажатий на одну кнопку, запись с клавиатуры, скрипты в духе UOPilot. Античит: в сетевых играх макросы и скрипты часто запрещены, за них могут заблокировать аккаунт")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("5.2.1.0")]
[assembly: AssemblyFileVersion("5.2.1.0")]

namespace BlazeButtons.Macros
{
    public class MacrosSettings
    {
        public List<Macro> Macros { get; set; }
        public int Warned { get; set; }      // с каким предупреждением об античитах согласились: 1 макросы, 2 ещё и скрипты
        public bool? KeepNote { get; set; }   // надпись держится, пока макрос идёт
    }

    public class MacrosModule : Module
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        // Одновременно идёт один макрос. Та же кнопка его останавливает, другая заменяет своим.
        class Playing
        {
            public Macro Macro;
            public bool Test, Shown, Over;
            public string Text;
            public DateTime Start = DateTime.UtcNow;
            public readonly ManualResetEvent Stop = new ManualResetEvent(false), Done = new ManualResetEvent(false);
        }

        internal IHost Host;
        internal MacrosSettings Settings;
        readonly object gate = new object(), notes = new object();
        volatile Playing playing;
        MacrosPage page;

        public override string Id { get { return "macros"; } }

        public override void Start(IHost host)
        {
            Host = host;
            Settings = host.Load<MacrosSettings>();
            Settings.Macros = Macro.Repair(Settings.Macros);
            if (Settings.KeepNote == null) Settings.KeepNote = true;
            MacroStep.DoName = delegate(string type) { return host.ActionName(type, ""); };
            page = new MacrosPage(this);
            host.AddPage(Glyph.Macro, page);
            ActionKind k = new ActionKind();
            k.Type = "macro"; k.Tab = "Макросы";
            k.Items = delegate
            {
                List<ActionItem> r = new List<ActionItem>();
                foreach (Macro m in Settings.Macros) { ActionItem i = new ActionItem(m.Name, "macro", m.Id); i.Sub = m.Summary; r.Add(i); }
                return r;
            };
            k.Run = delegate(string id) { Toggle(Copy(id), false); };
            k.Try = delegate(string id) { Macro m = Copy(id); m.Repeat = 1; Test(m); };
            k.CreateTitle = "Новый макрос…";
            k.Create = delegate(ButtonBinding b) { page.New(b); };
            host.AddActions(k);
            // Во время проверки любая назначаемая кнопка означает «стоп».
            host.Intercept(delegate { Playing p = playing; if (p == null || !p.Test || p.Over) return false; p.Stop.Set(); return true; });
        }

        internal void Save() { Host.Save(Settings); }

        static int Risk(Macro m) { return m.Script == null ? 1 : 2; }

        // Предупреждение показываем один раз для макросов и один раз для скриптов.
        internal bool Agree(Form owner, Macro m)
        {
            int risk = Risk(m);
            if (Settings.Warned >= risk) return true;
            string text = risk == 1 ? "Макрос нажимает клавиши за вас. В сетевых играх это часто запрещено: античит может принять его за чит, а аккаунт заблокируют."
                : "Скрипт сам смотрит на экран и нажимает клавиши, как бот. В сетевых играх риск блокировки аккаунта ещё выше, чем у обычных макросов.";
            if (Sheet.Pick(owner, text, new string[] { "Понимаю", "Отмена" }, 1) != 0) return false;
            Settings.Warned = risk;
            Save();
            return true;
        }

        // Правка в редакторе не должна менять уже идущий макрос.
        Macro Copy(string id)
        {
            Macro m = Settings.Macros.Find(delegate(Macro x) { return x.Id == id; });
            if (m == null) throw new UserException("макрос удалён");
            Macro copy = new Macro();
            copy.Restore(m.Snapshot()); copy.Id = m.Id;
            return copy;
        }

        // Ждёт конца. Дольше минуты проверка не идёт.
        internal void Test(Macro m)
        {
            using (new System.Threading.Timer(delegate { Playing p = playing; if (p != null && p.Test) p.Stop.Set(); }, null, 60000, -1)) Toggle(m, true);
        }

        internal void Toggle(Macro m, bool test)
        {
            if (Settings.Warned < Risk(m)) throw new UserException("сначала прочитайте предупреждение об античитах: откройте «" + m.Name + "» на странице «Макросы»");
            Playing mine = new Playing();
            mine.Macro = m; mine.Test = test;
            lock (gate)
            {
                Playing old = playing;
                if (old != null && !old.Done.WaitOne(0))
                {
                    old.Stop.Set();
                    old.Done.WaitOne(3000);
                    if (old.Macro.Id == m.Id && !test) return;
                }
                mine.Start = DateTime.UtcNow;
                playing = mine;
            }
            Play(m, mine);
        }

        // Точные паузы. При проверке без Windows этой библиотеки нет.
        static void Fine(bool on)
        {
            try { if (on) timeBeginPeriod(1); else timeEndPeriod(1); }
            catch (DllNotFoundException) { }
        }

        void Play(Macro m, Playing p)
        {
            Hands hands;
            ScriptRunner runner = null;
            MacroPlayer player = null;
            if (m.Script != null)
            {
                hands = runner = new ScriptRunner();
                runner.Move = Send.Move;
                runner.Where = delegate { Point at = Cursor.Position; return new int[] { at.X, at.Y }; };
                runner.Grab = Shot.Colors;
                runner.Note = delegate(string s) { Say(p, s); };
                runner.Write = Host.Log;
                runner.Alarm = delegate { SystemSounds.Exclamation.Play(); };
                runner.Battery = delegate { float f = SystemInformation.PowerStatus.BatteryLifePercent; return f > 1 ? -1 : (int)Math.Round(f * 100); };
            }
            else hands = player = new MacroPlayer();
            hands.Wait = delegate(int ms) { return !p.Stop.WaitOne(ms); };
            hands.Key = Send.Key; hands.Letter = Send.Letter; hands.Mouse = Send.Mouse; hands.Wheel = Send.Wheel; hands.Launch = Send.Launch;
            hands.Do = delegate(string type) { if (type != "macro") Host.Do(type, ""); };
            // В журнал идут только название и число повторов: в шагах может быть личный текст.
            Host.Log(m.Name + ": начало, " + m.Summary);
            if (Settings.KeepNote != true && m.Repeat == 0) Host.Note("Макрос «" + m.Name + "» идёт. Та же кнопка остановит", Ui.Good);
            bool whole = false;
            string error = null;
            Fine(true);
            try
            {
                Host.ReleaseModifiers();
                if (runner != null) whole = runner.Run(Script.Parse(m.Script), m.Repeat);
                else whole = player.Run(m);
            }
            catch (ScriptException e) { error = e.Message; }
            finally
            {
                Fine(false);
                Host.Log(m.Name + (error != null ? ": ошибка, " + (error.IndexOf(':') < 0 ? "" : error.Substring(0, error.IndexOf(':')).ToLower()) : whole ? ": готово" : ": остановлен") + ", повторов " + (runner != null ? runner.Rounds : player.Rounds));
                lock (notes) { p.Over = true; if (p.Shown) Host.Stick(null, Ui.Good); }
                if (error != null) Host.Note(error, Ui.Warn);
                else if (!whole) Host.Note("Макрос остановлен", Ui.Warn);
                p.Done.Set();
            }
            if (error != null && p.Test) throw new UserException(error);
        }

        // Сообщение скрипта: в постоянной надписи или на пару секунд.
        void Say(Playing p, string s)
        {
            if (Settings.KeepNote != true) { Host.Note(s, Ui.Good); return; }
            lock (notes) { if (p.Over) return; p.Text = s; p.Shown = true; Host.Stick(s, Ui.Good); }
        }

        // Короткие макросы заканчиваются раньше, чем надпись успела бы пригодиться.
        public override void Tick()
        {
            Playing p = playing;
            if (p == null || Settings.KeepNote != true) return;
            lock (notes)
            {
                if (p.Over || p.Shown || (DateTime.UtcNow - p.Start).TotalMilliseconds < 500) return;
                p.Shown = true;
                Host.Stick("Идёт «" + p.Macro.Name + "»", Ui.Good);
            }
        }

        public override void Stop()
        {
            Playing p = playing;
            if (p == null) return;
            p.Stop.Set();
            p.Done.WaitOne(1000);
        }
    }

    class MacrosPage : Page
    {
        const string Tip = "Коснитесь макроса, чтобы изменить его. Та же кнопка останавливает идущий макрос.";
        readonly MacrosModule module;
        readonly MacrosView view = new MacrosView();
        readonly ScrollBox box;
        readonly Card card = new Card();
        readonly Caption risk = new Caption("Античит: в сетевых играх макросы и скрипты часто запрещены, за них могут заблокировать аккаунт", 14, false, Ui.Warn, true);
        readonly Switch keep = new Switch("Надпись, пока макрос идёт", "остаётся на экране до его конца, место то же, что у остальных надписей");
        List<Macro> Macros { get { return module.Settings.Macros; } }

        public MacrosPage(MacrosModule owner) : base("Макросы")
        {
            module = owner;
            view.Macros = Macros; view.UsedBy = UsedBy;
            box = new ScrollBox(view);
            box.Tapped += delegate(Point p)
            {
                bool assign;
                int n = view.At(p, out assign);
                if (n < 0) return;
                if (n == Macros.Count) New(null);
                else if (!module.Agree(FindForm(), Macros[n])) return;
                else if (assign) Assign(FindForm(), Macros[n]);
                else Edit(Macros[n]);
            };
            keep.Checked = module.Settings.KeepNote == true;
            keep.Changed += delegate { module.Settings.KeepNote = keep.Checked; module.Save(); };
            card.Controls.Add(keep);
            Controls.AddRange(new Control[] { risk, card, box });
            module.Host.ButtonsChanged += delegate { box.Fit(); };
            Say(Tip);
        }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), h = Ui.Px(84), m = Ui.Px(24);
            Put(risk, Ui.Px(230), Ui.Px(14), width - Ui.Px(230), Ui.Px(44));
            Put(card, 0, y, width, h);
            Put(keep, m, Ui.Px(8), width - 2 * m, h - Ui.Px(16));
            y += h + Ui.Px(Gap);
            Put(box, 0, y, width, height - y - Ui.Px(Foot));
        }

        string UsedBy(Macro m)
        {
            List<string> r = new List<string>();
            foreach (ButtonBinding b in module.Host.Buttons) if (b.Action.Type == "macro" && b.Action.Value == m.Id) r.Add(b.Name);
            return string.Join(", ", r.ToArray());
        }

        public void New(ButtonBinding assignTo)
        {
            if (Macros.Count >= Macro.Most) return;
            int i = Sheet.Pick(module.Host.Window, "Новый макрос", new string[] { "Пустой", "Записать с клавиатуры", "Пример: автокликер", "Пример: держать W до второго нажатия", "Скрипт (для опытных)" }, -1);
            if (i < 0) return;
            string name = Ui.T("Макрос ") + (Macros.Count + 1);
            Macro m = i == 2 ? Macro.New(Ui.T("Автокликер"), 0, new MacroStep("mouse", "left", 0), new MacroStep("wait", "", 100)) :
                i == 3 ? Macro.New(Ui.T("Держать W"), 0, new MacroStep("down", "W", 0), new MacroStep("wait", "", 1000)) : Macro.New(name, 1);
            if (i == 4) { m.Name = Ui.T("Скрипт ") + (Macros.Count + 1); m.Script = Ui.T(ScriptEditor.Example); }
            if (!module.Agree(module.Host.Window, m)) return;
            Macros.Add(m);
            module.Save();
            if (assignTo != null) module.Host.Assign(assignTo, "macro", m.Id);
            box.Fit();
            Form f = Edit(m);
            if (i == 1) ((MacroEditor)f).ToggleRecord();
        }

        public Form Edit(Macro m)
        {
            Action save = delegate { module.Save(); box.Fit(); };
            Func<string> used = delegate { return UsedBy(m); };
            FullForm f;
            if (m.Script != null) { ScriptEditor s = new ScriptEditor(m, module, save, used); s.Assign = delegate { Assign(s, m); }; s.FormClosed += delegate { if (s.Delete) Remove(m); }; f = s; }
            else { MacroEditor s = new MacroEditor(m, module, save, used); s.Assign = delegate { Assign(s, m); }; s.FormClosed += delegate { if (s.Delete) Remove(m); }; f = s; }
            f.Show(module.Host.Window);
            return f;
        }

        void Assign(Form owner, Macro m)
        {
            IList<ButtonBinding> all = module.Host.Buttons;
            if (all.Count == 0) { Say("Назначать пока некуда: нужен модуль кнопок для вашего устройства.", Ui.Warn); return; }
            List<string> names = new List<string>();
            int now = -1;
            foreach (ButtonBinding b in all)
            {
                bool mine = b.Action.Type == "macro" && b.Action.Value == m.Id;
                if (mine) now = names.Count;
                names.Add(b.Name + (mine ? " (снять)" : ""));
            }
            int i = Sheet.Pick(owner, "Кнопка для «" + m.Name + "»", names, now);
            if (i < 0) return;
            if (all[i].Action.Type == "macro" && all[i].Action.Value == m.Id) module.Host.Assign(all[i], "none", ""); else module.Host.Assign(all[i], "macro", m.Id);
            Say(all[i].Name + ": сохранено.");
        }

        void Remove(Macro m)
        {
            foreach (ButtonBinding b in module.Host.Buttons) if (b.Action.Type == "macro" && b.Action.Value == m.Id) module.Host.Assign(b, "none", "");
            Macros.Remove(m);
            module.Save();
            box.Fit();
            Say("Макрос «" + m.Name + "» удалён.");
        }
    }

    // Список макросов на странице.
    class MacrosView : ScrollView
    {
        public List<Macro> Macros;
        public Func<Macro, string> UsedBy;
        int Row { get { return Ui.Px(84); } }
        int Side { get { return Ui.Px(150); } }
        bool Full { get { return Macros.Count >= Macro.Most; } }

        public override int Need(int width) { return Macros.Count * Row + (Full ? 0 : Row); }

        // Номер макроса под пальцем. «Новый макрос» имеет номер Count.
        public int At(Point p, out bool assign) { assign = p.X >= Width - Side; int n = p.Y / Row; return n < Macros.Count || (n == Macros.Count && !Full) ? n : -1; }

        protected override void Draw(Graphics g)
        {
            int m = Ui.Px(22), h = Row - Ui.Px(12);
            for (int i = 0; i < Macros.Count; i++)
            {
                Macro o = Macros[i];
                int y = i * Row;
                string used = UsedBy(o);
                Ui.Fill(g, new RectangleF(0, y, Width, h), 16, Ui.Card, Color.Empty);
                Ui.Draw(g, o.Name, Ui.Font(18, true), new Rectangle(m, y + Ui.Px(10), Width - Side - 2 * m, Ui.Px(28)), Ui.Text, Ui.Left);
                Ui.Draw(g, o.Summary + (used.Length == 0 ? "" : " · " + used), Ui.Font(14, false), new Rectangle(m, y + Ui.Px(39), Width - Side - 2 * m, Ui.Px(22)), Ui.Dim, Ui.Left);
                Rectangle b = new Rectangle(Width - Side, y + Ui.Px(12), Side - Ui.Px(14), h - Ui.Px(24));
                Ui.Fill(g, b, 12, Ui.Raised, Color.Empty);
                Ui.Draw(g, "Назначить", Ui.Font(15, true), b, used.Length == 0 ? Ui.Accent : Ui.Text, Ui.Center);
            }
            if (Full) return;
            Rectangle r = new Rectangle(1, Macros.Count * Row + 1, Width - 3, h - 3);
            using (GraphicsPath p = Ui.Round(r, Ui.Px(16))) using (Pen n = new Pen(Ui.Line, Ui.Px(2))) { n.DashStyle = DashStyle.Dash; g.DrawPath(n, p); }
            Ui.Draw(g, "+ Новый макрос", Ui.Font(17, true), r, Ui.Dim, Ui.Center);
        }
    }
}
