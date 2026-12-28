// Макросы без обращений к Windows: шаги, запись с клавиатуры и порядок выполнения.
using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace BlazeButtons.Macros
{
    // keys: нажать сочетание, down и up: зажать и отпустить, text, wait, mouse, launch, do: действие самой программы.
    public class MacroStep
    {
        public string Type { get; set; }
        public string Value { get; set; }
        public int Ms { get; set; }   // пауза или сколько держать клавиши

        public const int Tap = 50, MostMs = 600000;   // короче 50 мс игра может не заметить нажатие
        public static readonly string[] Mice = { "left", "right", "middle", "double", "wheelup", "wheeldown", "leftdown", "leftup", "rightdown", "rightup" },
            MiceNames = { "Левая кнопка", "Правая кнопка", "Средняя кнопка", "Двойной щелчок", "Колесо вверх", "Колесо вниз", "Зажать левую", "Отпустить левую", "Зажать правую", "Отпустить правую" };
        public static Func<string, string> DoName = delegate(string type) { return type; };   // названия знает сама программа

        public MacroStep() { }
        public MacroStep(string type, string value, int ms) { Type = type; Value = value; Ms = ms; }

        public bool Valid()
        {
            int[] vks;
            switch (Type)
            {
                case "keys": case "down": case "up": return Keys2.TryParse(Value, out vks);
                case "text": case "launch": return !string.IsNullOrEmpty(Value);
                case "wait": return Ms > 0;
                case "mouse": return Array.IndexOf(Mice, Value) >= 0;
                case "do": return !string.IsNullOrEmpty(Value) && Value != "macro";
            }
            return false;
        }

        [ScriptIgnore]
        public string Kind
        {
            get
            {
                switch (Type)
                {
                    case "keys": return "Нажать";
                    case "down": return "Зажать";
                    case "up": return "Отпустить";
                    case "text": return "Набрать";
                    case "wait": return "Пауза";
                    case "mouse": return "Мышь";
                    case "launch": return "Открыть";
                }
                return "Действие";
            }
        }

        [ScriptIgnore]
        public string Detail
        {
            get
            {
                if (Type == "wait") return Time(Ms);
                if (Type == "mouse") return MiceNames[Array.IndexOf(Mice, Value)];
                if (Type == "do") return DoName(Value);
                if (Type == "text") return "«" + Value + "»";
                return Value + (Type == "keys" && Ms > Tap ? ", держать " + Time(Ms) : "");
            }
        }

        public static string Time(int ms) { return ms < 1000 ? ms + " мс" : (ms / 1000.0).ToString(ms % 1000 == 0 ? "0" : "0.##", System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + " с"; }
    }

    public class Macro
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public int Repeat { get; set; }   // 0: пока не нажмут ещё раз
        public List<MacroStep> Steps { get; set; }
        public string Script { get; set; }   // не null: вместо шагов текст на языке скриптов

        public const int Most = 20, MostSteps = 200, MostRepeat = 999;

        public Macro() { Repeat = 1; Steps = new List<MacroStep>(); }

        public static Macro New(string name, int repeat, params MacroStep[] steps)
        {
            Macro m = new Macro();
            m.Id = Guid.NewGuid().ToString("N").Substring(0, 8); m.Name = name; m.Repeat = repeat;
            m.Steps.AddRange(steps);
            return m;
        }

        // Чужая правка файла не должна мешать запуску: непонятное выбрасываем.
        public static List<Macro> Repair(List<Macro> list)
        {
            if (list == null) return new List<Macro>();
            HashSet<string> ids = new HashSet<string>();
            list.RemoveAll(delegate(Macro m) { return m == null || string.IsNullOrEmpty(m.Id) || !ids.Add(m.Id); });
            if (list.Count > Most) list.RemoveRange(Most, list.Count - Most);
            foreach (Macro m in list)
            {
                if (string.IsNullOrEmpty(m.Name)) m.Name = "Макрос";
                m.Repeat = Math.Max(0, Math.Min(MostRepeat, m.Repeat));
                if (m.Steps == null) m.Steps = new List<MacroStep>();
                m.Steps.RemoveAll(delegate(MacroStep s) { return s == null || !s.Valid(); });
                if (m.Steps.Count > MostSteps) m.Steps.RemoveRange(MostSteps, m.Steps.Count - MostSteps);
                foreach (MacroStep s in m.Steps) s.Ms = Math.Max(0, Math.Min(MacroStep.MostMs, s.Ms));
            }
            return list;
        }

        [ScriptIgnore]
        public string Times { get { return Repeat == 0 ? "до второго нажатия" : Repeat == 1 ? "один раз" : Repeat + " " + Plural(Repeat, "раз", "раза", "раз"); } }

        [ScriptIgnore]
        public string Summary
        {
            get
            {
                if (Script != null)
                {
                    int n = 0;
                    foreach (string l in Script.Split('\n')) if (BlazeButtons.Macros.Script.Clean(l).Length > 0) n++;
                    return n == 0 ? "скрипт, пока пустой" : "скрипт, " + n + " " + Plural(n, "строка", "строки", "строк") + ", " + (Repeat == 1 ? "один раз" : "по кругу до второго нажатия");
                }
                if (Steps.Count == 0) return "пока пустой";
                int ms = 0;
                foreach (MacroStep s in Steps) ms += s.Type == "wait" ? s.Ms : s.Type == "keys" ? Math.Max(MacroStep.Tap, s.Ms) : s.Type == "mouse" ? MacroStep.Tap : 0;
                return Steps.Count + " " + Plural(Steps.Count, "шаг", "шага", "шагов") + ", " + MacroStep.Time(ms) + ", " + Times;
            }
        }

        public static string Plural(int n, string one, string few, string many)
        {
            int t = n % 100, o = n % 10;
            return t >= 11 && t <= 14 ? many : o == 1 ? one : o >= 2 && o <= 4 ? few : many;
        }

        public string Snapshot() { return new JavaScriptSerializer().Serialize(this); }

        public void Restore(string json)
        {
            Macro o = new JavaScriptSerializer().Deserialize<Macro>(json);
            Name = o.Name; Repeat = o.Repeat; Steps = o.Steps; Script = o.Script;
        }
    }

    // Нажатия и ожидание, общие для макросов и скриптов. Помнит всё зажатое, чтобы отпустить в конце, при остановке и при ошибке.
    public abstract class Hands
    {
        public Action<int, bool> Key = delegate { };      // код, true = отпустить
        public Action<char> Letter = delegate { };
        public Action<string, bool> Mouse = delegate { }; // left, right, middle; true = отпустить
        public Action<int> Wheel = delegate { };
        public Action<string> Launch = delegate { }, Do = delegate { };
        public Func<int, bool> Wait = delegate { return true; };   // false: пора остановиться

        protected const int MinRound = 20;   // повтор без пауз не должен занимать весь процессор
        readonly List<int> keys = new List<int>();
        readonly List<string> buttons = new List<string>();

        protected void Release()
        {
            for (int i = keys.Count - 1; i >= 0; i--) Key(keys[i], true);
            foreach (string b in buttons) Mouse(b, true);
            keys.Clear(); buttons.Clear();
        }

        protected void Down(int vk) { if (!keys.Contains(vk)) { keys.Add(vk); Key(vk, false); } }
        protected void Up(int vk) { if (keys.Remove(vk)) Key(vk, true); }
        protected void Press(string b) { if (!buttons.Contains(b)) { buttons.Add(b); Mouse(b, false); } }
        protected void Release(string b) { if (buttons.Remove(b)) Mouse(b, true); }

        protected bool Click(string b)
        {
            Press(b);
            bool go = Wait(MacroStep.Tap);
            Release(b);
            return go;
        }

        protected bool Type(string text)
        {
            foreach (char c in text) { Letter(c); if (!Wait(5)) return false; }
            return true;
        }

        // Клавиши, зажатые раньше отдельным шагом, остаются зажатыми.
        protected bool Tap(int[] vks, int ms)
        {
            List<int> own = new List<int>();
            foreach (int v in vks) if (!keys.Contains(v)) { own.Add(v); Down(v); }
            bool go = Wait(Math.Max(MacroStep.Tap, ms));
            for (int i = own.Count - 1; i >= 0; i--) Up(own[i]);
            return go;
        }
    }

    // Выполняет шаги по порядку.
    public class MacroPlayer : Hands
    {
        public int Rounds;

        // true, если дошёл до конца сам.
        public bool Run(Macro m)
        {
            Rounds = 0;
            try
            {
                if (m.Steps.Count == 0) return true;
                while (m.Repeat == 0 || Rounds < m.Repeat)
                {
                    foreach (MacroStep s in m.Steps) if (!Step(s) || !Wait(0)) return false;
                    Rounds++;
                    if (Rounds != m.Repeat && !Wait(MinRound)) return false;
                }
                return true;
            }
            finally { Release(); }
        }

        bool Step(MacroStep s)
        {
            int[] vks = null;
            if (s.Type == "wait") return Wait(s.Ms);
            if (s.Type == "launch") Launch(s.Value);
            else if (s.Type == "do") Do(s.Value);
            else if (s.Type == "text") return Type(s.Value);
            else if (s.Type == "mouse")
            {
                if (s.Value == "wheelup") Wheel(1);
                else if (s.Value == "wheeldown") Wheel(-1);
                else if (s.Value == "double") return Click("left") && Wait(MacroStep.Tap) && Click("left");
                else if (s.Value.EndsWith("down")) Press(s.Value.Substring(0, s.Value.Length - 4));
                else if (s.Value.EndsWith("up")) Release(s.Value.Substring(0, s.Value.Length - 2));
                else return Click(s.Value);
            }
            else if (Keys2.TryParse(s.Value, out vks))
            {
                if (s.Type == "down") foreach (int v in vks) Down(v);
                else if (s.Type == "up") for (int i = vks.Length - 1; i >= 0; i--) Up(vks[i]);
                else return Tap(vks, s.Ms);
            }
            return true;
        }
    }

    // Запись с настоящей клавиатуры. Нажатия остаются только здесь и в макросе, в журнал не пишутся.
    public class MacroRecorder
    {
        class Event { public int Vk; public bool Down; public long At; }
        readonly List<Event> events = new List<Event>();
        readonly HashSet<int> held = new HashSet<int>();
        readonly object gate = new object();
        const int MinPause = 30;

        public int Count { get { lock (gate) { int n = 0; foreach (Event e in events) if (e.Down) n++; return n; } } }

        static int Same(int vk) { return vk == 0xA3 || vk == 0x11 ? 0xA2 : vk == 0xA5 || vk == 0x12 ? 0xA4 : vk == 0xA1 || vk == 0x10 ? 0xA0 : vk == 0x5C ? 0x5B : vk; }

        // false: клавишу нажали ещё до записи, её отпускание должна получить Windows.
        public bool OnKey(int code, bool down, long now)
        {
            int vk = Same(code);
            lock (gate)
            {
                if (!down && !held.Contains(vk)) return false;
                if (down ? !held.Add(vk) : !held.Remove(vk)) return true;   // автоповтор
                Event e = new Event();
                e.Vk = vk; e.Down = down; e.At = now;
                events.Add(e);
                return true;
            }
        }

        public List<MacroStep> Steps()
        {
            lock (gate)
            {
                List<MacroStep> r = new List<MacroStep>();
                List<Event> all = new List<Event>(events);
                long end = all.Count == 0 ? 0 : all[all.Count - 1].At;
                foreach (int vk in held) { Event e = new Event(); e.Vk = vk; e.At = end; all.Add(e); }   // не отпустили до конца записи
                int i = 0;
                long last = -1;
                while (i < all.Count)
                {
                    int j = i, depth = 0;
                    do { depth += all[j].Down ? 1 : -1; j++; } while (depth > 0 && j < all.Count);
                    if (last >= 0) Pause(r, all[i].At - last);
                    Part(r, all, i, j);
                    last = all[j - 1].At;
                    i = j;
                }
                if (r.Count > Macro.MostSteps) r.RemoveRange(Macro.MostSteps, r.Count - Macro.MostSteps);
                return r;
            }
        }

        static void Pause(List<MacroStep> r, long ms)
        {
            if (ms >= MinPause) r.Add(new MacroStep("wait", "", (int)Math.Min(MacroStep.MostMs, (ms + 5) / 10 * 10)));
        }

        static string Name(int vk) { return vk == 0x5B ? "Win" : vk == 0xA2 ? "Ctrl" : vk == 0xA4 ? "Alt" : vk == 0xA0 ? "Shift" : Keys2.Name(vk); }

        // Сначала все нажатия, затем все отпускания, и обычная клавиша одна: это сочетание. Иначе записываем как есть.
        static void Part(List<MacroStep> r, List<Event> all, int from, int to)
        {
            int half = (to - from) / 2, plain = 0;
            bool chord = true;
            string text = "";
            for (int i = from; i < to; i++)
            {
                if (all[i].Down != i - from < half) chord = false;
                if (!all[i].Down) continue;
                if (Keys2.ModOf(all[i].Vk) == Mods.None) { plain++; if (i - from != half - 1) chord = false; }
                text += (text == "" ? "" : "+") + Name(all[i].Vk);
            }
            if (chord && plain <= 1)
            {
                long ms = (all[from + half].At - all[from + half - 1].At + 5) / 10 * 10;
                r.Add(new MacroStep("keys", text, (int)Math.Min(MacroStep.MostMs, Math.Max(MacroStep.Tap, ms))));
                return;
            }
            for (int i = from; i < to; i++)
            {
                if (i > from) Pause(r, all[i].At - all[i - 1].At);
                r.Add(new MacroStep(all[i].Down ? "down" : "up", Name(all[i].Vk), 0));
            }
        }
    }
}
