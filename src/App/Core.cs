// Логика без обращений к Windows: конфигурация, сопоставление нажатий, запись кнопок.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace BlazeButtons
{
    [Flags]
    public enum Mods { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Win = 8 }

    // Что считается нажатием кнопки. Type: "key", "hid", "wmi" или "guide" (кнопка Xbox).
    public class Trigger
    {
        public string Type { get; set; }
        // key
        public int Mods { get; set; }
        public int Vk { get; set; }
        public int MaxGapMs { get; set; }   // 0 = не проверять скорость сочетания
        // hid
        public string Device { get; set; }
        public int ReportId { get; set; }
        public int Index { get; set; }
        public int Mask { get; set; }
        public int Value { get; set; }
        // wmi
        public string WmiClass { get; set; }
        public Dictionary<string, string> WmiProps { get; set; }

        public string Describe()
        {
            if (Type == "key") return Keys2.Chord((Mods)Mods, Vk);
            if (Type == "hid") return "HID отчёт " + ReportId + ", байт " + Index + ", бит " + Value.ToString("X2") + ", " + Device;
            if (Type == "guide") return "кнопка Xbox";
            if (Type == "hold") return "удерживать около секунды";
            if (Type == "combo") return "обе кнопки вместе";
            if (Type == "wmi")
            {
                string s = "WMI " + WmiClass;
                if (WmiProps != null) foreach (KeyValuePair<string, string> p in WmiProps) s += " " + p.Key + "=" + p.Value;
                return s;
            }
            return "?";
        }
    }

    public class ButtonAction
    {
        public string Type { get; set; }    // none, launch, keys, osk, monitor или действие модуля
        public string Value { get; set; }
    }

    public class ButtonBinding
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public Trigger Trigger { get; set; }
        public ButtonAction Action { get; set; }
    }

    public class OverlaySettings
    {
        public string Show { get; set; }      // always, switch, off
        public string Corner { get; set; }    // top-left, top, top-right, bottom-left, bottom, bottom-right
        public string[] Names { get; set; }   // названия для кодов 11, 12, 13
        public bool? PadNotes { get; set; }   // сообщать о переключении «мышь / геймпад»
        public int LastCode { get; set; }
        public long LastBoot { get; set; }    // время запуска Windows, при котором записан LastCode

        public static OverlaySettings Default()
        {
            OverlaySettings o = new OverlaySettings();
            o.Show = "switch"; o.Corner = "top-right"; o.PadNotes = true;
            o.Names = new string[] { "Тихий", "Сбалансированный", "Производительность" };
            return o;
        }

        // После перезагрузки консоль могла сбросить режим, поэтому старый код не показываем.
        public int KnownCode(long boot)
        {
            return PerfMode.Index(LastCode) >= 0 && Math.Abs(boot - LastBoot) < 120 ? LastCode : 0;
        }

        public void Repair()
        {
            OverlaySettings d = Default();
            if (Show != "always" && Show != "switch" && Show != "off") Show = d.Show;
            if (Array.IndexOf(new string[] { "top-left", "top", "top-right", "bottom-left", "bottom", "bottom-right" }, Corner) < 0) Corner = d.Corner;
            if (PadNotes == null) PadNotes = true;
            if (Names == null || Names.Length != 3) Names = d.Names;
            for (int i = 0; i < 3; i++) if (string.IsNullOrEmpty(Names[i])) Names[i] = d.Names[i];
        }
    }

    // Удержание «Клавиатуры» переключает стики между мышью и геймпадом.
    // Отчёт 2, байт 9, бит 02: переключение; отчёт 3, байт 9, бит 04: сейчас режим мыши.
    public class PadMode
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
            if (device != Config.PadDevice || r.Length < 10) return false;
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

    public static class PerfMode
    {
        public static int Index(int code) { return code >= 0x11 && code <= 0x13 ? code - 0x11 : -1; }

        // IP3_WMIEvent EventDetail=01-12-00-... -> 0x12; 0, если событие о другом.
        public static int FromEvent(string cls, Dictionary<string, string> props)
        {
            string v;
            if (cls != "IP3_WMIEvent" || !props.TryGetValue("EventDetail", out v)) return 0;
            if (v == "01-11-00-00-00-00-00-00") return 0x11;
            if (v == "01-12-00-00-00-00-00-00") return 0x12;
            if (v == "01-13-00-00-00-00-00-00") return 0x13;
            return 0;
        }
    }

    public class Config
    {
        public List<ButtonBinding> Buttons { get; set; }
        public List<ModuleChoice> Modules { get; set; }
        public OverlaySettings Overlay { get; set; }
        public MonitorSettings Monitor { get; set; }
        public int Updates { get; set; }       // номер из Updates.Modes
        public int? LowBattery { get; set; }   // процент для предупреждения, 0: не предупреждать
        public bool AdminStart { get; set; }   // автозапуск через планировщик, с правами администратора

        public static Config Default()
        {
            Config c = new Config();
            c.Buttons = new List<ButtonBinding>();
            c.Modules = new List<ModuleChoice>();
            c.Overlay = OverlaySettings.Default();
            c.Monitor = new MonitorSettings();
            c.LowBattery = 20;
            c.Monitor.Repair();
            Trigger winD = new Trigger();
            winD.Type = "key"; winD.Mods = (int)Mods.Win; winD.Vk = 0x44; winD.MaxGapMs = 45;
            c.Buttons.Add(Make("game", "Game Space", winD, "launch", "steam://open/main"));
            Trigger guide = new Trigger();
            guide.Type = "guide";
            c.Buttons.Add(Make("gamehold", "Game Space (удержание)", guide, "none", ""));
            // Сигналы Blaze 7 найдены по журналам нажатий. Режим по кругу шлёт три кода.
            c.Buttons.Add(Make("more", "Три точки", Pad(9, 1), "keys", "Win+G"));
            Trigger hold = new Trigger();
            hold.Type = "hold";
            c.Buttons.Add(Make("morehold", "Три точки (удержание)", hold, "none", ""));
            c.Buttons.Add(Make("mode", "Режим", Acer("11", "12", "13"), "none", ""));
            c.Buttons.Add(Make("keyboard", "Клавиатура", Acer("38"), "osk", ""));
            Trigger both = new Trigger();
            both.Type = "combo";
            c.Buttons.Add(Make("combo", "Три точки + Клавиатура", both, "preset", ""));
            return c;
        }

        public const string PadDevice = "VID_2F24&PID_0135&MI_03|FF00:0001";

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
                foreach (ButtonBinding d in Default().Buttons)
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
        void Repair()
        {
            if (Overlay == null) Overlay = OverlaySettings.Default();
            Overlay.Repair();
            if (Modules == null) Modules = new List<ModuleChoice>();
            Modules.RemoveAll(delegate(ModuleChoice m) { return m == null || string.IsNullOrEmpty(m.File); });
            if (Monitor == null) Monitor = new MonitorSettings();
            Monitor.Repair();
            if (Updates < 0 || Updates >= BlazeButtons.Updates.Modes.Length) Updates = 0;
            if (LowBattery == null || Array.IndexOf(BatteryWatch.Levels, LowBattery.Value) < 0) LowBattery = 20;
            List<ButtonBinding> defaults = Default().Buttons;
            for (int n = 0; n < defaults.Count; n++)
            {
                ButtonBinding d = defaults[n];
                ButtonBinding b = Buttons.Find(delegate(ButtonBinding x) { return x.Id == d.Id; });
                if (b == null) { Buttons.Insert(Math.Min(n, Buttons.Count), d); continue; }   // кнопка из новой версии
                Trigger t = b.Trigger;
                bool broken = t != null && t.Type == "hid" && t.Device == PadDevice && t.Index == 1 && t.Mask == 0xFF && t.Value == 0x80;
                if (t != null && !broken && !WrongGuess(b)) continue;
                string want = d.Trigger.Describe();
                bool taken = Buttons.Exists(delegate(ButtonBinding x) { return x.Trigger != null && x.Trigger.Describe() == want; });
                b.Trigger = taken ? null : d.Trigger;
            }
        }

        static ButtonBinding Make(string id, string name, Trigger t, string type, string value)
        {
            ButtonBinding b = new ButtonBinding();
            b.Id = id; b.Name = name; b.Trigger = t;
            b.Action = new ButtonAction();
            b.Action.Type = type; b.Action.Value = value;
            return b;
        }

        public string ToJson() { return new JavaScriptSerializer().Serialize(this); }

        public static Config FromJson(string json)
        {
            Config c = new JavaScriptSerializer().Deserialize<Config>(json);
            if (c == null || c.Buttons == null || c.Buttons.Count == 0)
                throw new InvalidDataException("в файле нет кнопок");
            foreach (ButtonBinding b in c.Buttons)
            {
                if (b == null || string.IsNullOrEmpty(b.Id)) throw new InvalidDataException("кнопка без Id");
                if (b.Name == null) b.Name = b.Id;
                if (b.Action == null) { b.Action = new ButtonAction(); b.Action.Type = "none"; }
            }
            return c;
        }

        // Повреждённый файл не затирается: он остаётся рядом с расширением .bad.
        public static Config Load(string path, out string problem)
        {
            problem = null;
            if (!File.Exists(path)) return Default();
            try { Config c = FromJson(File.ReadAllText(path, Encoding.UTF8)); c.Repair(); return c; }
            catch (Exception e)
            {
                string bad = path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad";
                File.Copy(path, bad, true);
                problem = "Настройки не прочитаны (" + e.Message + "), копия: " + bad;
                return Default();
            }
        }

        public void Save(string path)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, ToJson(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }

    public static class Keys2
    {
        static readonly Dictionary<string, int> names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        static Keys2()
        {
            for (int c = 'A'; c <= 'Z'; c++) names[((char)c).ToString()] = c;
            for (int c = '0'; c <= '9'; c++) names[((char)c).ToString()] = c;
            for (int i = 1; i <= 24; i++) names["F" + i] = 0x6F + i;
            names["Esc"] = 0x1B; names["Tab"] = 0x09; names["Enter"] = 0x0D; names["Space"] = 0x20;
            names["Backspace"] = 0x08; names["Delete"] = 0x2E; names["Insert"] = 0x2D;
            names["Home"] = 0x24; names["End"] = 0x23; names["PageUp"] = 0x21; names["PageDown"] = 0x22;
            names["Left"] = 0x25; names["Up"] = 0x26; names["Right"] = 0x27; names["Down"] = 0x28;
            names["PrintScreen"] = 0x2C; names["Pause"] = 0x13; names["Apps"] = 0x5D;
            names["VolumeMute"] = 0xAD; names["VolumeDown"] = 0xAE; names["VolumeUp"] = 0xAF;
            names["MediaNext"] = 0xB0; names["MediaPrev"] = 0xB1; names["MediaPlay"] = 0xB3;
            for (int i = 0; i <= 9; i++) names["Num" + i] = 0x60 + i;
            names["NumMul"] = 0x6A; names["NumAdd"] = 0x6B; names["NumSub"] = 0x6D; names["NumDot"] = 0x6E; names["NumDiv"] = 0x6F;
            names["CapsLock"] = 0x14; names["NumLock"] = 0x90; names["ScrollLock"] = 0x91;
            names[";"] = 0xBA; names["="] = 0xBB; names[","] = 0xBC; names["-"] = 0xBD; names["."] = 0xBE; names["/"] = 0xBF; names["`"] = 0xC0;
            names["["] = 0xDB; names["\\"] = 0xDC; names["]"] = 0xDD; names["'"] = 0xDE;
        }

        public static Mods ModOf(int vk)
        {
            switch (vk)
            {
                case 0x11: case 0xA2: case 0xA3: return Mods.Ctrl;
                case 0x10: case 0xA0: case 0xA1: return Mods.Shift;
                case 0x12: case 0xA4: case 0xA5: return Mods.Alt;
                case 0x5B: case 0x5C: return Mods.Win;
            }
            return Mods.None;
        }

        public static string Name(int vk)
        {
            foreach (KeyValuePair<string, int> p in names) if (p.Value == vk) return p.Key;
            return "VK_" + vk.ToString("X2");
        }

        public static string Chord(Mods m, int vk)
        {
            string s = "";
            if ((m & Mods.Win) != 0) s += "Win+";
            if ((m & Mods.Ctrl) != 0) s += "Ctrl+";
            if ((m & Mods.Alt) != 0) s += "Alt+";
            if ((m & Mods.Shift) != 0) s += "Shift+";
            return s + Name(vk);
        }

        // "Win+Shift+S" -> коды клавиш в порядке нажатия.
        public static bool TryParse(string text, out int[] vks)
        {
            vks = null;
            if (string.IsNullOrEmpty(text)) return false;
            List<int> list = new List<int>();
            foreach (string raw in text.Split('+'))
            {
                string p = raw.Trim();
                int vk;
                if (p.Equals("Win", StringComparison.OrdinalIgnoreCase)) vk = 0x5B;
                else if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) vk = 0xA2;
                else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) vk = 0xA4;
                else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) vk = 0xA0;
                else if (!names.TryGetValue(p, out vk)
                    && !(p.StartsWith("VK_") && int.TryParse(p.Substring(3), System.Globalization.NumberStyles.HexNumber, null, out vk) && vk > 0 && vk < 0xFF)) return false;
                if (list.Contains(vk)) return false;
                list.Add(vk);
            }
            vks = list.ToArray();
            return vks.Length > 0;
        }

        // Служебные клавиши, которыми не набирают текст.
        public static bool IsSpecial(int vk)
        {
            return (vk >= 0x70 && vk <= 0x87) || (vk >= 0xA6 && vk <= 0xB7) || (vk >= 0xE8 && vk <= 0xFE)
                || vk == 0x2C || vk == 0x5D || vk == 0x5F || (vk >= 0x88 && vk <= 0x8F) || vk == 0x07;
        }

        // В журнал не попадает набираемый текст: видны только служебные клавиши и сочетания с Win.
        public static bool SafeToLog(Mods held, int vk)
        {
            return ModOf(vk) != Mods.None || IsSpecial(vk) || (held & Mods.Win) != 0;
        }
    }

    public class KeyDecision
    {
        public bool Swallow;
        public ButtonBinding Fire;
        public Mods Held;
        public long GapMs;
    }

    public class ChordEngine
    {
        readonly HashSet<int> heldMods = new HashSet<int>();
        readonly HashSet<int> swallowed = new HashSet<int>();
        long lastModDown;

        public Mods Held
        {
            get { Mods m = Mods.None; foreach (int v in heldMods) m |= Keys2.ModOf(v); return m; }
        }

        public static ButtonBinding FindMissed(int vk, long gap, IList<ButtonBinding> bindings)
        {
            if (vk == 0) return null;
            foreach (ButtonBinding b in bindings)
            {
                Trigger t = b.Trigger;
                if (t != null && t.Type == "key" && t.Vk == vk && t.Mods == (int)Mods.Win && t.MaxGapMs > 0 && gap <= t.MaxGapMs) return b;
            }
            return null;
        }

        public int[] HeldModKeys() { int[] a = new int[heldMods.Count]; heldMods.CopyTo(a); return a; }

        public KeyDecision OnKey(int vk, bool down, long time, IList<ButtonBinding> bindings)
        {
            KeyDecision d = new KeyDecision();
            d.Held = Held;
            d.GapMs = time - lastModDown;
            if (Keys2.ModOf(vk) != Mods.None)
            {
                if (!down) heldMods.Remove(vk);
                else if (heldMods.Add(vk)) lastModDown = time;
                return d;
            }
            if (!down) { d.Swallow = swallowed.Remove(vk); return d; }
            if (swallowed.Contains(vk)) { d.Swallow = true; return d; }
            foreach (ButtonBinding b in bindings)
            {
                Trigger t = b.Trigger;
                if (t == null || t.Type != "key" || t.Vk != vk || (Mods)t.Mods != d.Held) continue;
                if (d.Held != Mods.None && t.MaxGapMs > 0 && d.GapMs > t.MaxGapMs) continue;
                swallowed.Add(vk);
                d.Swallow = true; d.Fire = b;
                break;
            }
            return d;
        }
    }

    // «Три точки»: коротко, удержание или вместе с «Клавиатурой». Пока неясно, что из этого нажали, действие откладываем.
    // «Три точки» сообщают о нажатии и отпускании, «Клавиатура» шлёт одно событие.
    public class ComboEngine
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

    public class HidEngine
    {
        readonly HashSet<string> pressed = new HashSet<string>();

        public bool Pressed(string id) { return pressed.Contains(id); }

        public List<ButtonBinding> OnReport(string device, byte[] r, IList<ButtonBinding> bindings)
        {
            List<ButtonBinding> fire = new List<ButtonBinding>();
            foreach (ButtonBinding b in bindings)
            {
                Trigger t = b.Trigger;
                if (t == null || t.Type != "hid" || t.Device != device) continue;
                if (r.Length == 0 || r[0] != t.ReportId || t.Index < 0 || t.Index >= r.Length) continue;
                if ((r[t.Index] & t.Mask) != t.Value) pressed.Remove(b.Id);
                else if (pressed.Add(b.Id)) fire.Add(b);
            }
            return fire;
        }
    }

    public static class WmiMatch
    {
        public static bool Matches(Trigger t, string cls, Dictionary<string, string> props)
        {
            if (t == null || t.Type != "wmi" || t.WmiClass != cls || t.WmiProps == null) return false;
            foreach (KeyValuePair<string, string> p in t.WmiProps)
            {
                string v;
                if (!props.TryGetValue(p.Key, out v) || Array.IndexOf(p.Value.Split(new char[] { '|' }), v) < 0) return false;
            }
            return true;
        }
    }

    // Запись кнопки: сначала тишина (запоминаем шум датчиков), потом ждём нажатие.
    public class Learner
    {
        class Seen { public byte[] First; public byte[] Noise; }
        readonly Dictionary<string, Seen> seen = new Dictionary<string, Seen>();
        readonly Dictionary<string, byte[]> pending = new Dictionary<string, byte[]>();
        readonly long captureFrom;
        Trigger key, hid, wmi, guide;
        long firstAt = -1;

        public Learner(long now, long baselineMs) { captureFrom = now + baselineMs; }

        public bool Capturing(long now) { return now >= captureFrom; }

        void Note(long now) { if (firstAt < 0) firstAt = now; }

        public void OnKey(Mods held, int vk, long gap, long now)
        {
            if (!Capturing(now) || key != null || Keys2.ModOf(vk) != Mods.None) return;
            // Обычную клавишу без сочетания назначать нельзя: она перестанет печатать.
            bool chord = (held & ~Mods.Shift) != Mods.None;
            if (!chord && !Keys2.IsSpecial(vk)) return;
            key = new Trigger();
            key.Type = "key"; key.Mods = (int)held; key.Vk = vk;
            key.MaxGapMs = held == Mods.None ? 0 : (int)Math.Max(30, Math.Min(120, gap * 2 + 15));
            Note(now);
        }

        public void OnReport(string device, byte[] r, long now)
        {
            if (r.Length == 0) return;
            string id = device + "/" + r[0] + "/" + r.Length;
            Seen s;
            bool known = seen.TryGetValue(id, out s);
            if (!Capturing(now))
            {
                if (!known) { s = new Seen(); s.First = (byte[])r.Clone(); s.Noise = new byte[r.Length]; seen[id] = s; }
                else for (int i = 0; i < r.Length; i++) s.Noise[i] |= (byte)(r[i] ^ s.First[i]);
                return;
            }
            if (hid != null) return;
            // Если устройство до нажатия молчало, сравниваем нажатие с отпусканием:
            // по одному отчёту не понять, какие байты относятся к кнопке.
            byte[] other;
            if (known) other = s.First;
            else if (!pending.TryGetValue(id, out other)) { pending[id] = (byte[])r.Clone(); return; }
            for (int i = r.Length == 1 ? 0 : 1; i < r.Length; i++)
            {
                if (known && s.Noise[i] != 0) continue;
                int mask = r[i] ^ other[i];
                if (mask == 0) continue;
                int value = (known ? r[i] : other[i]) & mask;
                if (!known && value == 0) value = r[i] & mask;
                hid = new Trigger();
                hid.Type = "hid"; hid.Device = device; hid.ReportId = r[0];
                hid.Index = i; hid.Mask = mask; hid.Value = value;
                Note(now);
                return;
            }
        }

        public void OnGuide(long now)
        {
            if (!Capturing(now) || guide != null) return;
            guide = new Trigger();
            guide.Type = "guide";
            Note(now);
        }

        public void OnWmi(string cls, Dictionary<string, string> props, long now)
        {
            if (!Capturing(now) || wmi != null) return;
            wmi = new Trigger();
            wmi.Type = "wmi"; wmi.WmiClass = cls; wmi.WmiProps = new Dictionary<string, string>(props);
            Note(now);
        }

        // Полсекунды после первого сигнала ждём остальные; клавиша важнее, её можно заглушить.
        public Trigger Result(long now)
        {
            if (firstAt < 0 || now - firstAt < 500) return null;
            return key ?? hid ?? wmi ?? guide;
        }
    }

    public static class DeviceNames
    {
        // \\?\HID#VID_0502&PID_1234&MI_03&Col01#8&abc&0&0000#{guid} -> VID_0502&PID_1234&MI_03&COL01
        public static string Short(string path)
        {
            if (string.IsNullOrEmpty(path)) return "без имени";
            string[] p = path.Split('#');
            return p.Length > 1 ? p[1].ToUpperInvariant() : path;
        }
    }
}
