// Кнопки Acer Nitro Blaze 7: их сигналы, удержания и сочетание. Сигналы найдены по журналам нажатий.
using System;
using System.Collections.Generic;

namespace BlazeButtons.Blaze7
{
    static class Blaze
    {
        // Классы событий WMI, в которых бывают кнопки Acer.
        public const string Wmi = "Acer|APGe|Gaming|Hot_?Key|Handheld|WMID|^IP3";

        public static List<ButtonBinding> Default()
        {
            List<ButtonBinding> r = new List<ButtonBinding>();
            Trigger winD = new Trigger();
            winD.Type = "key"; winD.Mods = (int)Mods.Win; winD.Vk = 0x44; winD.MaxGapMs = 45;
            r.Add(Make("game", "Game Space", winD, "launch", "steam://open/main"));
            Trigger guide = new Trigger();
            guide.Type = "guide";
            r.Add(Make("gamehold", "Game Space (удержание)", guide, "none", ""));
            // Сигналы Blaze 7 найдены по журналам нажатий. Режим по кругу шлёт три кода.
            r.Add(Make("more", "Три точки", Pad(9, 1), "keys", "Win+G"));
            Trigger hold = new Trigger();
            hold.Type = "hold";
            r.Add(Make("morehold", "Три точки (удержание)", hold, "none", ""));
            r.Add(Make("mode", "Режим", Acer("11", "12", "13"), "none", ""));
            r.Add(Make("keyboard", "Клавиатура", Acer("38"), "osk", ""));
            Trigger both = new Trigger();
            both.Type = "combo";
            r.Add(Make("combo", "Три точки + Клавиатура", both, "preset", ""));
            return r;
        }

        public static ButtonBinding Find(IList<ButtonBinding> list, string id) { foreach (ButtonBinding b in list) if (b.Id == id) return b; return null; }

        internal const string PadDevice = "VID_2F24&PID_0135&MI_03|FF00:0001";

        static Trigger Pad(int index, int bit)
        {
            Trigger t = new Trigger();
            t.Type = "hid"; t.Device = PadDevice; t.ReportId = 2; t.Index = index; t.Mask = bit; t.Value = bit;
            return t;
        }

        static Trigger Acer(params string[] codes)
        {
            Trigger t = new Trigger();
            t.Type = "wmi"; t.WmiClass = "IP3_WMIEvent";
            t.WmiProps = new Dictionary<string, string>();
            for (int i = 0; i < codes.Length; i++) codes[i] = "01-" + codes[i] + "-00-00-00-00-00-00";
            t.WmiProps["EventDetail"] = string.Join("|", codes);
            return t;
        }

        // Одно нажатие «Режима» даёт один код из трёх, поэтому записанный сигнал заменяем полным.
        public static Trigger Complete(Trigger t)
        {
            if (t.Type == "wmi")
                foreach (ButtonBinding d in Default())
                    if (WmiMatch.Matches(d.Trigger, t.WmiClass, t.WmiProps)) return d.Trigger;
            return t;
        }

        // Версия 1.1 ошибочно приписала режиму и клавиатуре биты контроллера.
        static bool WrongGuess(ButtonBinding b)
        {
            string s = b.Trigger.Describe();
            return (b.Id == "mode" && s == Pad(9, 2).Describe()) || (b.Id == "keyboard" && s == Pad(8, 4).Describe());
        }

        // Версия 1.0 записывала байт 1=80 (центр стика), одинаковый у всех кнопок. Меняем его и пустые сигналы на верные.
        public static void Repair(IList<ButtonBinding> list)
        {
            List<ButtonBinding> buttons = new List<ButtonBinding>(list);
            List<ButtonBinding> defaults = Default();
            for (int n = 0; n < defaults.Count; n++)
            {
                ButtonBinding d = defaults[n];
                ButtonBinding b = buttons.Find(delegate(ButtonBinding x) { return x.Id == d.Id; });
                if (b == null) { buttons.Insert(Math.Min(n, buttons.Count), d); continue; }   // кнопка из новой версии
                Trigger t = b.Trigger;
                bool broken = t != null && t.Type == "hid" && t.Device == PadDevice && t.Index == 1 && t.Mask == 0xFF && t.Value == 0x80;
                if (t != null && !broken && !WrongGuess(b)) continue;
                string want = d.Trigger.Describe();
                bool taken = buttons.Exists(delegate(ButtonBinding x) { return x.Trigger != null && x.Trigger.Describe() == want; });
                b.Trigger = taken ? null : d.Trigger;
            }
            list.Clear();
            foreach (ButtonBinding b in buttons) list.Add(b);
        }

        static ButtonBinding Make(string id, string name, Trigger t, string type, string value)
        {
            ButtonBinding b = new ButtonBinding();
            b.Id = id; b.Name = name; b.Trigger = t;
            b.Action = new ButtonAction();
            b.Action.Type = type; b.Action.Value = value;
            return b;
        }

        // Код режима из события; 0, если событие о другом.
        public static int Mode(string cls, IDictionary<string, string> props)
        {
            string v;
            if (cls != "IP3_WMIEvent" || !props.TryGetValue("EventDetail", out v)) return 0;
            if (v == "01-11-00-00-00-00-00-00") return 0x11;
            if (v == "01-12-00-00-00-00-00-00") return 0x12;
            if (v == "01-13-00-00-00-00-00-00") return 0x13;
            return 0;
        }
    }

    // Удержание «Клавиатуры» переключает стики между мышью и геймпадом.
    // Отчёт 2, байт 9, бит 02: переключение; отчёт 3, байт 9, бит 04: сейчас режим мыши.
    class PadMode
    {
        bool pressed;
        long lastPressed;
        string trace = "";
        public bool Mouse { get; private set; }

        // Что контроллер прислал во время переключения, для журнала.
        public string TakeTrace() { string t = trace; trace = ""; return t; }

        // true в момент переключения. Бит режима в отчёте 3 меняется на 30 мс позже, поэтому читать Mouse нужно с задержкой.
        public bool OnReport(string device, byte[] r, long now)
        {
            if (device != Blaze.PadDevice || r.Length < 10) return false;
            if (trace.Length < 200) trace += " " + r[0] + ":" + r[9].ToString("X2");
            if (r[0] == 3) Mouse = (r[9] & 4) != 0;
            if (r[0] != 2) return false;
            // После перехода в режим мыши контроллер не сообщает об отпускании, поэтому
            // новый сигнал спустя полсекунды тоже считаем нажатием.
            bool was = pressed && now - lastPressed < 500;
            pressed = (r[9] & 2) != 0;
            if (pressed) lastPressed = now;
            if (pressed && !was) trace = " " + r[0] + ":" + r[9].ToString("X2");
            return pressed && !was;
        }
    }

    // «Три точки»: коротко, удержание или вместе с «Клавиатурой». Пока неясно, что из этого нажали, действие откладываем.
    // «Три точки» сообщают о нажатии и отпускании, «Клавиатура» шлёт одно событие.
    class ComboEngine
    {
        public const int WaitMs = 300, HoldMs = 800;
        const int MaxHoldMs = 5000;
        public bool Combo = true, Hold;   // что из этого назначено
        bool held, used;
        long heldAt, dotsDue = -1, keyDue = -1;

        // Каждый вызов возвращает Id того, что нужно запустить: more, morehold, keyboard, combo или ничего.
        public string Dots(bool down, long now)
        {
            if (down)
            {
                held = true; heldAt = now; used = false; dotsDue = -1;
                if (keyDue < 0) return null;
                keyDue = -1; used = true;
                return "combo";
            }
            bool alone = held && !used;
            held = false;
            if (!alone) return null;
            if (Hold && now - heldAt >= HoldMs) return "morehold";   // таймер опоздал
            if (!Combo) return "more";
            dotsDue = now + WaitMs;
            return null;
        }

        public string Keyboard(long now)
        {
            if (!Combo) return "keyboard";
            // Если отпускание потерялось, старое нажатие не должно превращать «Клавиатуру» в сочетание навсегда.
            if (held && now - heldAt > MaxHoldMs) held = false;
            if (held || dotsDue >= 0) { used = true; dotsDue = -1; return "combo"; }
            bool earlier = keyDue >= 0;
            keyDue = now + WaitMs;
            return earlier ? "keyboard" : null;
        }

        public string Tick(long now)
        {
            if (Hold && held && !used && now - heldAt >= HoldMs) { used = true; return "morehold"; }
            if (dotsDue >= 0 && now >= dotsDue) { dotsDue = -1; return "more"; }
            if (keyDue >= 0 && now >= keyDue) { keyDue = -1; return "keyboard"; }
            return null;
        }
    }
}
