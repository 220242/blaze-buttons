// Страница «ROG Strix»: три режима сверху, под ними вкладки.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace BlazeButtons.Rog
{
    class ModeTile : Widget
    {
        public readonly int Mode;
        readonly string sub;
        bool active;
        bool failed;
        public bool Failed { set { if (failed != value) { failed = value; Invalidate(); } } }   // выбран, но BIOS отказал
        public bool Active { get { return active; } set { if (active != value) { active = value; Invalidate(); } } }
        public ModeTile(int mode, string s) { Mode = mode; sub = s; Text = Modes.Names[mode]; }

        protected override void Draw(Graphics g)
        {
            Color c = Modes.Colors[Mode], fill = Active ? Color.FromArgb((Ui.Card.R * 4 + c.R) / 5, (Ui.Card.G * 4 + c.G) / 5, (Ui.Card.B * 4 + c.B) / 5) : Down ? Ui.Raised : Ui.Card;
            Ui.Fill(g, ClientRectangle, 16, fill, Active ? c : Color.Empty);
            int m = Ui.Px(20), d = Ui.Px(12), mid = Height / 2;
            using (SolidBrush b = new SolidBrush(Enabled ? c : Ui.Faint)) g.FillEllipse(b, m, mid - Ui.Px(18), d, d);
            int x = m + d + Ui.Px(12);
            Ui.Draw(g, Text, Ui.Font(21, true), new Rectangle(x, mid - Ui.Px(28), Width - x - m, Ui.Px(30)), Enabled ? Ui.Text : Ui.Faint, Ui.Left);
            Ui.Draw(g, Active ? (failed ? "BIOS не принял" : "включён") : sub, Ui.Font(14, false), new Rectangle(x, mid + Ui.Px(4), Width - x - m, Ui.Px(22)), Active ? c : Ui.Dim, Ui.Left);
        }
    }

    // Готовые цвета и свой.
    class Palette : Widget
    {
        static readonly int[] Colors = { 0xFF0000, 0xFF5000, 0xFFC800, 0x00FF00, 0x00FFC8, 0x0050FF, 0x9600FF, 0xFF0078, 0xFFFFFF };
        int value;
        public event Action<int> Picked = delegate { };
        public event Action Own = delegate { };
        public int Value { get { return value; } set { if (this.value != value) { this.value = value; Invalidate(); } } }

        internal Rectangle Cell(int i) { int gap = Ui.Px(8), n = Colors.Length + 1, w = (Width - gap * (n - 1)) / n; return new Rectangle(i * (w + gap), 0, w, Height); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            for (int i = 0; i <= Colors.Length; i++)
                if (Cell(i).Contains(e.Location)) { if (i < Colors.Length) Picked(Colors[i]); else BeginInvoke((MethodInvoker)delegate { Own(); }); }
        }

        protected override void Draw(Graphics g)
        {
            bool known = Array.IndexOf(Colors, value) >= 0;
            for (int i = 0; i <= Colors.Length; i++)
            {
                bool own = i == Colors.Length, on = own ? !known : Colors[i] == value;
                Color c = own && known ? Ui.Raised : Color.FromArgb(255, Color.FromArgb(own ? value : Colors[i]));
                Rectangle r = Cell(i);
                if (!Enabled) c = Color.FromArgb((Ui.Card.R * 3 + c.R) / 4, (Ui.Card.G * 3 + c.G) / 4, (Ui.Card.B * 3 + c.B) / 4);
                Ui.Fill(g, r, 10, c, on && Enabled ? Ui.Text : Color.Empty);
                if (on && Enabled) { r.Inflate(-Ui.Px(3), -Ui.Px(3)); using (GraphicsPath p = Ui.Round(r, Ui.Px(8))) using (Pen k = new Pen(Ui.Card, Ui.Px(2))) g.DrawPath(k, p); }
                if (own) Ui.Draw(g, "Свой", Ui.Font(15, true), Cell(i), known ? Ui.Text : c.GetBrightness() > 0.55f ? Color.Black : Color.White, Ui.Center);
            }
        }
    }

    class RogPage : Page
    {
        static readonly string[] SourceNames = { "не менять", "Тихий", "Баланс", "Турбо" }, Speeds = { "медленно", "обычно", "быстро" };
        readonly RogModule m;
        readonly string hello;
        readonly ModeTile[] tiles = { new ModeTile(Modes.Silent, "меньше шума и нагрева"), new ModeTile(Modes.Balanced, "на каждый день"), new ModeTile(Modes.Turbo, "для игр, от сети") };
        readonly TabStrip tabs = new TabStrip("Питание", "Вентиляторы", "Подсветка", "Кнопки");
        readonly Card power = new Card(), fans = new Card(), light = new Card(), keys = new Card();
        readonly Choice mains = new Choice(), battery = new Choice(), effect = new Choice(), speed = new Choice();
        readonly Switch windows = new Switch("Режим питания Windows", "переключать вместе с режимом"), boost = new Switch("Без Turbo Boost", ""),
            limitOn = new Switch("Предел заряда", "батарея медленнее изнашивается"), full = new Switch("Один раз до 100%", "потом предел вернётся сам"),
            fansOn = new Switch("Свои пределы оборотов", ""), lightOn = new Switch("Управлять подсветкой", "выключите, если светом управляет другая программа"),
            bar = new Switch("Полоса под корпусом", "горит вместе с клавиатурой"), asleep = new Switch("Светить во сне", "и после выключения");
        readonly Slider limit, cpuMin, cpuMax, gpuMin, gpuMax, level;
        readonly Palette palette = new Palette();
        readonly Caption fansNote = new Caption("Свою кривую по температуре BIOS этой модели не принимает, только нижний и верхний предел. Внутри них оборотами управляет он сам. Если процессор держится у 96°C, верхний предел снимется до смены режима.", 14, false, Ui.Dim, true),
            keysNote = new Caption("", 14, false, Ui.Dim, true);
        readonly List<Choice> rows = new List<Choice>();
        bool filling;

        public RogPage(RogModule module, string imported) : base("ROG Strix")
        {
            m = module; hello = imported;
            RogSettings s = m.Settings;
            foreach (ModeTile t in tiles) { int mode = t.Mode; t.Click += delegate { m.SetMode(mode, false); }; Controls.Add(t); }
            mains.Click += delegate { Source(true); };
            battery.Click += delegate { Source(false); };
            limit = Line(power, "Заряжать до", RogSettings.LeastLimit, 100, s.Limit == 0 ? 80 : s.Limit, delegate(int v) { s.Limit = v; m.LimitSoon(); }, Ui.Good);
            cpuMin = Line(fans, "Процессор, не ниже", 0, 100, 0, delegate(int v) { Fan(delegate(ModeSetup x) { x.CpuMin = v; x.CpuMax = Math.Max(v, x.CpuMax); }); }, Ui.Cool);
            cpuMax = Line(fans, "Процессор, не выше", ModeSetup.LeastTop, 100, 100, delegate(int v) { Fan(delegate(ModeSetup x) { x.CpuMax = v; x.CpuMin = Math.Min(v, x.CpuMin); }); }, Ui.Cool);
            gpuMin = Line(fans, "Видеокарта, не ниже", 0, 100, 0, delegate(int v) { Fan(delegate(ModeSetup x) { x.GpuMin = v; x.GpuMax = Math.Max(v, x.GpuMax); }); }, Ui.Good);
            gpuMax = Line(fans, "Видеокарта, не выше", ModeSetup.LeastTop, 100, 100, delegate(int v) { Fan(delegate(ModeSetup x) { x.GpuMax = v; x.GpuMin = Math.Min(v, x.GpuMin); }); }, Ui.Good);
            level = new Slider("Яркость", 0, 3, s.Light.Level, "из 3");
            level.Lead = 200; level.Changed += delegate { if (filling) return; s.Light.Level = level.Value; m.LightSoon(200); };
            Flip(windows, delegate(bool on) { s.Windows = on; m.SaveSoon(); });
            Flip(boost, delegate(bool on) { m.Setup.NoBoost = on; m.SetMode(s.Mode, false); });
            Flip(limitOn, delegate(bool on)
            {
                // Прежний предел BIOS помнит, поэтому при отключении возвращаем 100%.
                if (on) { s.Limit = limit.Value; m.LimitSoon(); return; }
                s.Limit = 100; s.Full = false; m.WriteLimit(false); s.Limit = 0; m.SaveSoon();
            });
            Flip(full, delegate(bool on) { m.SetFull(on, false); });
            Flip(fansOn, delegate(bool on) { m.Setup.Fans = on; m.FansSoon(); });
            Flip(lightOn, delegate(bool on) { s.Light.Own = on; m.LightSoon(0); });
            Flip(bar, delegate(bool on) { s.Light.Bar = on; m.LightSoon(0); });
            Flip(asleep, delegate(bool on) { s.Light.Asleep = on; m.LightSoon(0); });
            effect.Click += delegate
            {
                int i = Sheet.Pick(FindForm(), "Эффект", LightSetup.EffectNames, Array.IndexOf(LightSetup.Effects, s.Light.Effect));
                if (i >= 0) { s.Light.Effect = LightSetup.Effects[i]; m.LightSoon(0); Fill(); }
            };
            speed.Click += delegate { int i = Sheet.Pick(FindForm(), "Скорость", Speeds, s.Light.Speed); if (i >= 0) { s.Light.Speed = i; m.LightSoon(0); Fill(); } };
            palette.Picked += Recolor;
            palette.Own += delegate
            {
                string t = Sheet.Ask(FindForm(), "Цвет, например FF8000", s.Light.Color.ToString("X6"), 7);
                int v;
                if (t == null) return;
                if (t.TrimStart('#').Length == 6 && int.TryParse(t.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) Recolor(v);
                else Say("Нужны шесть знаков: 0–9 и A–F", Ui.Warn);
            };
            m.Host.ButtonsChanged += Fill;
            power.Controls.AddRange(new Control[] { mains, battery, windows, boost, limitOn, full });
            fans.Controls.AddRange(new Control[] { fansOn, fansNote });
            light.Controls.AddRange(new Control[] { lightOn, effect, speed, palette, level, bar, asleep });
            keys.Controls.Add(keysNote);
            tabs.Changed += delegate { Arrange(Width, Height); };
            Controls.AddRange(new Control[] { tabs, power, fans, light, keys });
            m.Changed += Fill;
            Fill();
        }

        // Кнопки модуль берёт, только когда BIOS ответил, поэтому строки появляются позже страницы.
        void FillKeys()
        {
            bool grown = rows.Count < m.Keys.Count;
            while (rows.Count < m.Keys.Count)
            {
                ButtonBinding b = m.Keys[rows.Count];
                Choice c = new Choice();
                c.Click += delegate { ButtonSetup how = new ButtonSetup(); how.Note = "Armoury Crate может ответить на эту кнопку тоже."; m.Input.Choose(b, how); };
                rows.Add(c); keys.Controls.Add(c);
            }
            for (int i = 0; i < rows.Count; i++) { rows[i].Text = m.Keys[i].Name + ": " + m.Host.ActionName(m.Keys[i].Action.Type, m.Keys[i].Action.Value); rows[i].Invalidate(); }
            keysNote.Text = !m.Ready ? "Кнопки появятся, когда ответит BIOS ASUS."
                : m.Input == null ? "Кнопками управляет другой модуль. Чтобы настроить их здесь, выключите его на странице «Модули»."
                : "Коснитесь строки, чтобы сменить действие. Если кнопка не срабатывает, откройте её и запишите сигнал. Яркость подсветки на Fn + F2 и Fn + F3 работает сама.";
            if (grown && Parent != null) Arrange(Width, Height);
        }

        Slider Line(Card card, string title, int lo, int hi, int v, Action<int> set, Color color)
        {
            Slider s = new Slider(title, lo, hi, v, "%");
            s.Lead = 200; s.Color = color;
            s.Changed += delegate { if (!filling) set(s.Value); };
            card.Controls.Add(s);
            return s;
        }

        void Flip(Switch s, Action<bool> set) { s.Changed += delegate { if (filling) return; set(s.Checked); Fill(); }; }

        void Fan(Action<ModeSetup> change) { change(m.Setup); m.FansSoon(); Fill(); }
        void Recolor(int color) { m.Settings.Light.Color = color; m.LightSoon(0); Fill(); }

        void Source(bool ac)
        {
            int now = ac ? m.Settings.OnMains : m.Settings.OnBattery;
            int i = Sheet.Pick(FindForm(), ac ? "Режим при подключении к сети" : "Режим при работе от батареи", SourceNames, Array.IndexOf(Modes.Order, now) + 1);
            if (i < 0) return;
            int mode = i == 0 ? -1 : Modes.Order[i - 1];
            if (ac) m.Settings.OnMains = mode; else m.Settings.OnBattery = mode;
            m.SaveSoon();
            if (mode >= 0 && Charger.On() == ac) m.SetMode(mode, false);
            Fill();
        }

        static string SourceName(int mode) { return SourceNames[Array.IndexOf(Modes.Order, mode) + 1]; }

        internal void Fill()
        {
            filling = true;
            RogSettings s = m.Settings;
            LightSetup l = s.Light;
            ModeSetup x = m.Setup;
            foreach (ModeTile t in tiles) { t.Enabled = m.Ready; t.Active = m.Ready && t.Mode == s.Mode; t.Failed = m.ModeFailed; }
            mains.Text = "От сети: " + SourceName(s.OnMains); battery.Text = "От батареи: " + SourceName(s.OnBattery);
            windows.Checked = s.Windows;
            boost.Enabled = m.Ready && x != null; boost.Checked = x != null && x.NoBoost;
            boost.Sub = x == null ? "сначала выберите режим" : "холоднее, но медленнее. Для режима: " + Modes.Names[s.Mode];
            limitOn.Enabled = m.HasLimit; limitOn.Checked = s.Limit != 0;
            limit.Enabled = m.HasLimit && s.Limit != 0 && !s.Full; if (s.Limit != 0) limit.Value = s.Limit;
            full.Enabled = m.HasLimit && s.Limit != 0; full.Checked = s.Full;
            fansOn.Enabled = m.HasRange && x != null; fansOn.Checked = x != null && x.Fans;
            fansOn.Sub = !m.HasRange && m.Ready ? "BIOS их не поддерживает" : x == null ? "сначала выберите режим" : "для режима: " + Modes.Names[s.Mode];
            foreach (Slider f in new Slider[] { cpuMin, cpuMax, gpuMin, gpuMax }) f.Enabled = fansOn.Enabled && x.Fans;
            if (x != null) { cpuMin.Value = x.CpuMin; cpuMax.Value = x.CpuMax; gpuMin.Value = x.GpuMin; gpuMax.Value = x.GpuMax; }
            lightOn.Checked = l.Own;
            effect.Text = "Эффект: " + LightSetup.EffectNames[Array.IndexOf(LightSetup.Effects, l.Effect)]; speed.Text = "Скорость: " + Speeds[l.Speed];
            effect.Enabled = level.Enabled = bar.Enabled = asleep.Enabled = l.Own; speed.Enabled = l.Own && l.Moving; palette.Enabled = l.Own && l.Colored;
            palette.Value = l.Color; level.Value = l.Level; bar.Checked = l.Bar; asleep.Checked = l.Asleep;
            FillKeys();
            foreach (Widget w in new Widget[] { boost, fansOn }) w.Invalidate();
            Chips(m.Temp < 0 ? "" : "Процессор " + m.Temp + "°C", m.CpuFan < 0 ? "" : "Обороты " + m.CpuFan * 100 + (m.GpuFan < 0 ? "" : " / " + m.GpuFan * 100));
            if (m.Problem != "") Say(m.Problem, Ui.Warn);
            else if (m.Refused != "") Say(m.Refused, Ui.Warn);
            else if (m.Hot) Say("Процессор перегревался, верхний предел вентиляторов снят до смены режима.", Ui.Warn);
            else if (m.Rival != "") Say("Работает " + m.Rival + ": настройки будут перебивать друг друга.", Ui.Warn);
            else if (l.Own && m.LightProblem != "") Say("Подсветка: " + m.LightProblem, Ui.Warn);
            else if (hello != "") Say(hello);
            else Say(x == null ? "Выберите режим. Пока он не выбран, модуль ничего не меняет." : "BIOS отвечает.", x == null ? Ui.Dim : Ui.Good);
            filling = false;
        }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), gap = Ui.Px(Gap), w = (width - 2 * gap) / 3, h = Ui.Px(92), p = Ui.Px(22), row = Ui.Px(58);
            for (int i = 0; i < 3; i++) Put(tiles[i], i * (w + gap), y, i == 2 ? width - 2 * (w + gap) : w, h);
            y += h + gap;
            Put(tabs, 0, y, width, Ui.Px(46));
            y += tabs.Height + gap;
            Card[] cards = { power, fans, light, keys };
            for (int i = 0; i < cards.Length; i++) { cards[i].Visible = i == tabs.Current; Put(cards[i], 0, y, width, Math.Max(row, height - Ui.Px(Foot) - y)); }
            int all = width - 2 * p, half = (all - 2 * gap) / 2, right = p + half + 2 * gap, area = cards[0].Height, box = Ui.Px(50);
            int step = Math.Min(Ui.Px(72), (area - Ui.Px(20)) / 4), top = Ui.Px(10) + (step - row) / 2;

            int pad = (row - box) / 2;
            Put(mains, p, top + pad, half, box); Put(battery, right, top + pad, half, box);
            Put(windows, p, top + step, half, row); Put(boost, right, top + step, half, row);
            Put(limitOn, p, top + 2 * step, half, row); Put(full, right, top + 2 * step, half, row);
            Put(limit, p, top + 3 * step, all, row);

            int five = Math.Min(Ui.Px(60), (area - Ui.Px(70)) / 5), fh = Math.Min(row, five);
            Put(fansOn, p, Ui.Px(8), all, fh);
            Slider[] f = { cpuMin, cpuMax, gpuMin, gpuMax };
            for (int i = 0; i < 4; i++) Put(f[i], p, Ui.Px(8) + (i + 1) * five, all, fh);
            Put(fansNote, p, Ui.Px(12) + 5 * five, all, Math.Max(0, area - Ui.Px(16) - 5 * five));

            int lh = Math.Min(row, five), lb = Math.Min(box, five - Ui.Px(6)), at = Ui.Px(10);
            Put(lightOn, p, at, all, lh); at += five;
            Put(effect, p, at, half, lb); Put(speed, right, at, half, lb); at += five;
            Put(palette, p, at, all, lb); at += five;
            Put(level, p, at, all, lh); at += five;
            Put(bar, p, at, half, lh); Put(asleep, right, at, half, lh);

            for (int i = 0; i < rows.Count; i++) Put(rows[i], i % 2 == 0 ? p : right, Ui.Px(18) + i / 2 * Ui.Px(62), half, box);
            int under = Ui.Px(24) + (rows.Count + 1) / 2 * Ui.Px(62);
            Put(keysNote, p, under, all, Math.Max(0, area - under - Ui.Px(10)));
        }
    }
}
