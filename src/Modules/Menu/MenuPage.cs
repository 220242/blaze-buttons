// Страница «Быстрое меню»: чем его открыть и что в нём показывать.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BlazeButtons.Menu
{
    public class MenuSettings
    {
        public bool Presets { get; set; }
        public bool Auto { get; set; }
        public bool Overlay { get; set; }
        public bool Bright { get; set; }
        public bool Loud { get; set; }
        public bool Rate { get; set; }
        public bool Extra { get; set; }    // переключатели других модулей
        public bool Left { get; set; }     // у левого края экрана
        public bool Pad { get; set; }      // управление геймпадом
        public bool Focus { get; set; }    // пока меню открыто, нажатия идут ему, а не игре
        public MenuSettings() { Pad = Focus = Presets = Auto = Overlay = Bright = Loud = Rate = Extra = true; }
    }

    class MenuPage : Page
    {
        readonly IHost host;
        readonly QuickMenu menu;
        readonly Card how = new Card(), what = new Card();
        readonly Caption howTitle = new Caption("Как открыть", 17, true, Ui.Text, false), whatTitle = new Caption("Что показывать", 17, true, Ui.Text, false),
            about = new Caption("Окно поверх игры: игра не сворачивается. Та же кнопка закрывает его, без действий оно исчезнет само через 25 секунд.", 15, false, Ui.Dim, true),
            hint = new Caption("", 14, false, Ui.Dim, true);
        readonly Choice button = new Choice(), side = new Choice();
        readonly Btn open;
        readonly Switch pad = new Switch("Управление геймпадом", "крестовина или левый стик, A и B"), focus = new Switch("Забирать управление у игры", "игра может встать на паузу");
        readonly List<Switch> parts = new List<Switch>();
        static readonly string[] Sides = { "Меню справа", "Меню слева" };

        public MenuPage(IHost h, MenuSettings s, QuickMenu m) : base("Быстрое меню", "Меню")
        {
            host = h; menu = m;
            open = new Btn("Открыть сейчас", Look.Primary, menu.Toggle);
            button.Click += delegate { Assign(); };
            side.Text = Sides[s.Left ? 1 : 0];
            side.Click += delegate
            {
                int i = Sheet.Pick(FindForm(), "Где показывать меню", Sides, s.Left ? 1 : 0);
                if (i < 0) return;
                s.Left = i == 1; side.Text = Sides[i]; Keep(s);
            };
            how.Controls.AddRange(new Control[] { howTitle, about, button, hint, side, open, pad, focus });
            pad.Checked = s.Pad; focus.Checked = s.Focus; focus.Enabled = s.Pad;
            pad.Changed += delegate { s.Pad = focus.Enabled = pad.Checked; Keep(s); };
            focus.Changed += delegate { s.Focus = focus.Checked; Keep(s); };
            what.Controls.Add(whatTitle);
            bool power = h.Find<IPower>() != null, pilot = h.Find<IAutoPower>() != null;
            Part("Пресеты мощности", power ? "" : "нужен модуль «Мощность»", s.Presets, power, delegate(bool on) { s.Presets = on; Keep(s); });
            Part("Автомощность и цель FPS", pilot ? "" : "нужен модуль «Автомощность»", s.Auto, pilot, delegate(bool on) { s.Auto = on; Keep(s); });
            Part("Включение оверлея", "", s.Overlay, true, delegate(bool on) { s.Overlay = on; Keep(s); });
            Part("Яркость", "", s.Bright, true, delegate(bool on) { s.Bright = on; Keep(s); });
            Part("Громкость", "", s.Loud, true, delegate(bool on) { s.Loud = on; Keep(s); });
            Part("Частота экрана", "", s.Rate, true, delegate(bool on) { s.Rate = on; Keep(s); });
            Part("Переключатели модулей", "например, AFMF и Chill из модуля «AMD»", s.Extra, true, delegate(bool on) { s.Extra = on; Keep(s); });
            Controls.Add(how); Controls.Add(what);
            host.ButtonsChanged += Fresh;
            Fresh();
        }

        void Part(string title, string sub, bool on, bool can, Action<bool> set)
        {
            Switch w = new Switch(title, sub);
            w.Checked = on; w.Enabled = can;
            w.Changed += delegate { set(w.Checked); };
            parts.Add(w); what.Controls.Add(w);
        }

        void Keep(MenuSettings s) { host.Save(s); menu.Rebuild(); Say("Сохранено."); }

        internal static bool Opens(ButtonBinding b) { return b.Action.Type == "menu"; }

        void Fresh()
        {
            List<string> now = new List<string>();
            foreach (ButtonBinding b in host.Buttons) if (Opens(b)) now.Add(b.Name);
            bool any = host.Buttons.Count > 0;
            button.Enabled = any;
            button.Text = now.Count > 0 ? string.Join(", ", now.ToArray()) : "Кнопка не назначена";
            hint.Color = now.Count > 0 ? Ui.Dim : Ui.Warn;
            hint.Text = !any ? "Чтобы открывать меню кнопкой, нужен модуль кнопок для вашего устройства." : now.Count > 0 ? "Коснитесь, чтобы сменить или убрать кнопку." : "Коснитесь и выберите кнопку, иначе из игры меню не открыть.";
            button.Invalidate(); hint.Invalidate();
        }

        void Assign()
        {
            IList<ButtonBinding> all = host.Buttons;
            List<string> names = new List<string>();
            int now = -1;
            foreach (ButtonBinding b in all)
            {
                if (Opens(b)) now = names.Count;
                names.Add(b.Name + (Opens(b) ? " · убрать" : b.Action.Type == "none" ? "" : " · занята"));
            }
            int i = Sheet.Pick(FindForm(), "Какой кнопкой открывать меню", names, now);
            if (i < 0) return;
            string was = all[i].Action.Type == "none" || Opens(all[i]) ? "" : " Раньше было: " + host.ActionName(all[i].Action.Type, all[i].Action.Value) + ".";
            if (Opens(all[i])) { host.Assign(all[i], "none", ""); Say(all[i].Name + " больше не открывает меню."); }
            else { host.Assign(all[i], "menu", ""); Say(all[i].Name + " открывает меню." + was); }
        }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), gap = Ui.Px(Gap), w = (width - gap) / 2, m = Ui.Px(24), i = w - 2 * m, h = Ui.Px(486);
            Put(how, 0, y, w, h); Put(what, w + gap, y, width - w - gap, h);
            Put(howTitle, m, Ui.Px(20), i, Ui.Px(26)); Put(about, m, Ui.Px(54), i, Ui.Px(88));
            Put(button, m, Ui.Px(146), i, Ui.Px(52)); Put(hint, m, Ui.Px(204), i, Ui.Px(44));
            int half = (i - gap) / 2;
            Put(side, m, Ui.Px(258), half, Ui.Px(52)); Put(open, m + half + gap, Ui.Px(258), i - half - gap, Ui.Px(52));
            Put(pad, m, Ui.Px(330), i, Ui.Px(62)); Put(focus, m, Ui.Px(400), i, Ui.Px(62));
            Put(whatTitle, m, Ui.Px(20), i, Ui.Px(26));
            for (int n = 0; n < parts.Count; n++) Put(parts[n], m, Ui.Px(50 + 61 * n), i, Ui.Px(60));
        }
    }
}
