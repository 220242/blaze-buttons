// Язык скриптов в духе UOPilot: разбор и выполнение без обращений к Windows.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BlazeButtons.Macros
{
    public class ScriptException : Exception
    {
        public readonly int Line;   // с единицы
        public ScriptException(int line, string s) : base("Строка " + line + ": " + s) { Line = line; }
    }

    // Переменные одной процедуры или самого скрипта.
    public class Frame
    {
        public Frame Up;
        public int Back = -1;        // куда вернуться
        public bool Sub;             // gosub: переменные общие с вызвавшим
        public string Proc;
        public Dictionary<string, object> Vars = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Dictionary<string, object>> Arrays = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, double[]> Loops = new Dictionary<int, double[]>();

        public Dictionary<string, object> Array(string name)
        {
            Dictionary<string, object> a;
            if (!Arrays.TryGetValue(name, out a)) Arrays[name] = a = new Dictionary<string, object>();
            return a;
        }
    }

    public delegate object Expr(ScriptRunner r, Frame f);

    class Token
    {
        public char Kind;   // n: число, s: строка, w: слово, v: #x или $x, a: %x, o: знак, r: содержимое findcolor
        public string Text;
        public double Number;
        public bool Before, After, Comma;   // пробел до и после, запятая до
    }

    public class Statement
    {
        public int Line, Jump = -1;
        public string Op, Name = "", Raw = "";
        public bool Not;
        public List<Expr> Args = new List<Expr>();
        public List<string> Names = new List<string>();
    }

    public class Script
    {
        public readonly List<Statement> Code = new List<Statement>();
        public readonly Dictionary<string, int> Labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), Procs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        const string Ident = @"[\p{L}_][\p{L}\p{Nd}_]*";
        static readonly Regex Lexer = new Regex(@"\G(?:(?<n>0[xX][0-9a-fA-F]+|\d+(?:\.\d+)?)|""(?<s>[^""]*)""|(?<v>[#$]" + Ident + @")|(?<a>%" + Ident + @")|(?<w>" + Ident + @")|(?<o><>|!=|<=|>=|[-+*/<>=()\[\]]))");
        static readonly string[] Funcs = { "random", "round", "floor", "ceil", "abs", "sqrt", "color", "findcolor", "size", "red", "green", "blue" },
            Values = { "hour", "min", "sec", "timer", "battery" }, Logic = { "and", "or", "xor" };
        static readonly Dictionary<string, string> Closes = new Dictionary<string, string> { { "end_if", "if" }, { "end_while", "while" }, { "end_for", "for" }, { "end_repeat", "repeat" }, { "end_proc", "proc" } };
        static readonly string[] Loops = { "while", "for", "repeat" };
        static readonly HashSet<string> Windows = new HashSet<string> { "findwindow", "workwindow", "getwindow", "showwindow", "sendmessage", "postmessage", "setwindowtext", "getwindowtext", "findimage", "getimage", "loadimage", "saveimage", "memory" };

        int line;                    // разбираемая строка
        List<Token> t; int p; bool list, loose;

        ScriptException Bad(string s) { return new ScriptException(line, s); }

        public static Script Parse(string text)
        {
            Script s = new Script();
            s.Read(text ?? "");
            return s;
        }

        // Комментарий начинается с //, но не внутри ссылки https://.
        public static string Clean(string s)
        {
            for (int i = 0; i + 1 < s.Length; i++)
                if (s[i] == '/' && s[i + 1] == '/' && (i == 0 || s[i - 1] != ':')) return s.Substring(0, i).Trim();
            return s.Trim();
        }

        void Read(string text)
        {
            List<int> open = new List<int>();                 // незакрытые блоки
            List<KeyValuePair<int, int>> breaks = new List<KeyValuePair<int, int>>();   // оператор и цикл, из которого он выходит
            Dictionary<int, int> ends = new Dictionary<int, int>();
            string[] lines = text.Replace("\r", "").Split('\n');
            string proc = null;
            for (int n = 0; n < lines.Length; n++)
            {
                line = n + 1;
                string s = Clean(lines[n]);
                if (s.Length == 0) continue;
                if (s[0] == ':')
                {
                    string label = s.Substring(1).Trim();
                    if (label.Length == 0) throw Bad("у метки нет имени.");
                    if (Labels.ContainsKey(label)) throw Bad("метка «" + label + "» уже есть.");
                    Labels[label] = Code.Count;
                    continue;
                }
                int cut = s.IndexOfAny(new char[] { ' ', '\t', '(' });
                string op = (cut < 0 ? s : s.Substring(0, cut)).ToLowerInvariant(), rest = cut < 0 ? "" : s.Substring(cut).Trim();
                Statement c = new Statement();
                c.Line = line; c.Raw = rest;
                op = Alias(op);
                if (op.EndsWith("_not") && (op == "if_not" || op == "while_not")) { c.Not = true; op = op.Substring(0, op.Length - 4); }
                c.Op = op;
                int at = Code.Count;
                string start;
                if (op == "else")
                {
                    if (open.Count == 0 || Code[open[open.Count - 1]].Op != "if") throw Bad("else без if.");
                    Code[open[open.Count - 1]].Jump = at + 1;
                    open[open.Count - 1] = at;
                }
                else if (Closes.TryGetValue(op, out start))
                {
                    int b = open.Count == 0 ? -1 : open[open.Count - 1];
                    string was = b < 0 ? "" : Code[b].Op == "else" ? "if" : Code[b].Op;
                    if (was != start) throw Bad(op + " без " + start + (was == "" ? "." : ": сначала закройте " + was + " из строки " + Code[b].Line + "."));
                    open.RemoveAt(open.Count - 1);
                    Code[b].Jump = at + 1;
                    if (Array.IndexOf(Loops, start) >= 0) { c.Jump = b; ends[b] = at; }
                    if (start == "proc") proc = null;
                }
                else if (op == "break" || op == "continue")
                {
                    int depth = 1;
                    if (rest.Length > 0 && (op == "continue" || !int.TryParse(rest, out depth) || depth < 1)) throw Bad("после " + op + " может стоять только число циклов.");
                    int found = -1;
                    for (int i = open.Count - 1; i >= 0 && depth > 0; i--)
                        if (Array.IndexOf(Loops, Code[open[i]].Op) >= 0 && --depth == 0) found = open[i];
                    if (found < 0) throw Bad(op + " вне цикла.");
                    breaks.Add(new KeyValuePair<int, int>(at, found));
                }
                else
                {
                    Command(c);
                    if (op == "proc")
                    {
                        if (proc != null || open.Count > 0) throw Bad("процедуру нельзя объявить внутри блока.");
                        if (Procs.ContainsKey(c.Name)) throw Bad("процедура «" + c.Name + "» уже есть.");
                        Procs[c.Name] = at; proc = c.Name;
                    }
                    if (op == "if" || op == "while" || op == "for" || op == "repeat" || op == "proc") open.Add(at);
                }
                Code.Add(c);
            }
            if (open.Count > 0) { Statement o = Code[open[open.Count - 1]]; line = o.Line; string k = o.Op == "else" ? "if" : o.Op; throw Bad(k + " не закрыт, нужен end_" + k + "."); }
            foreach (KeyValuePair<int, int> b in breaks) Code[b.Key].Jump = Code[b.Key].Op == "break" ? ends[b.Value] + 1 : ends[b.Value];
            foreach (Statement c in Code)
            {
                line = c.Line;
                if ((c.Op == "goto" || c.Op == "gosub") && !Labels.ContainsKey(c.Name)) throw Bad("нет метки «" + c.Name + "».");
                if (c.Op == "call" && !Procs.ContainsKey(c.Name)) throw Bad("нет процедуры «" + c.Name + "».");
            }
        }

        // Варианты k, p и 217 в UOPilot различаются способом отправки в окно. Здесь нажатие всегда настоящее.
        static string Alias(string op)
        {
            Match m = Regex.Match(op, "^[kp]?((?:double_)?(?:left|right|middle)(?:_down|_up)?|wheel_(?:down|up))$");
            if (m.Success) return m.Groups[1].Value;
            switch (op)
            {
                case "send217": return "send";
                case "send217_down": case "sendex_down": return "send_down";
                case "send217_up": case "sendex_up": return "send_up";
                case "end_script": case "stop_script": case "exit": return "stop";
                case "move_smooth": return "movesmooth";
                case "hint": case "msg": return "msg";
                case "endif": return "end_if";
                case "endwhile": return "end_while";
                case "endfor": return "end_for";
                case "endrepeat": return "end_repeat";
            }
            return op;
        }

        void Command(Statement c)
        {
            string op = c.Op, raw = c.Raw;
            Match m;
            if (Regex.IsMatch(op, "^(double_)?(left|right|middle)(_down|_up)?$")) { Args(c, raw, 0, 2, 4, 6); return; }
            switch (op)
            {
                case "move": Args(c, raw, 2, 4, 6); return;
                case "movesmooth": Args(c, raw, 2, 3); return;
                case "drag": Args(c, raw, 4); return;
                case "wheel_down": case "wheel_up": Args(c, raw, 0, 1); return;
                case "send": case "sendex": case "say": case "text": case "msg": case "log": case "exec": case "do":
                    if (raw.Length == 0) throw Bad("после " + op + " ничего нет.");
                    return;
                case "send_down": case "send_up":
                    m = Regex.Match(raw, @"^(\S+)(?:\s+(\d+))?$");
                    if (!m.Success) throw Bad("нужна одна клавиша, например " + op + " {Shift}.");
                    if (raw.IndexOfAny(new char[] { '#', '$', '%' }) < 0 && ScriptRunner.Keys(m.Groups[1].Value) == null) throw Bad("не знаю клавишу " + m.Groups[1].Value + ".");
                    return;
                case "alarm": return;
                case "wait":
                    if (Regex.IsMatch(raw, @"^\d+\s*(ms|s|sec|m|min|h|hour)$", RegexOptions.IgnoreCase)) return;
                    c.Args.Add(Whole(raw, false));
                    return;
                case "if": case "while": c.Args.Add(Whole(raw, true)); return;
                case "repeat": c.Args.Add(Whole(raw, false)); return;
                case "for":
                    Lex(raw);
                    if (t.Count == 0 || t[0].Kind != 'v' || t[0].Text[0] != '#') throw Bad("нужно for #i начало конец [шаг].");
                    c.Name = t[0].Text; p = 1;
                    Rest(c, 2, 3);
                    return;
                case "goto": case "gosub":
                    if (raw.Length == 0) throw Bad("после " + op + " нужно имя метки.");
                    c.Name = raw.TrimStart(':');
                    return;
                case "return": case "stop": return;
                case "proc": case "call":
                    m = Regex.Match(raw, "^(" + Ident + @")\s*(.*)$");
                    if (!m.Success) throw Bad("после " + op + " нужно имя процедуры.");
                    c.Name = m.Groups[1].Value;
                    if (op == "proc") { Lex(m.Groups[2].Value); foreach (Token x in t) { if (x.Kind != 'v' && x.Kind != 'a') throw Bad("в proc после имени идут переменные."); c.Names.Add(x.Text); } return; }
                    Lex(m.Groups[2].Value); p = 0;
                    while (p < t.Count)
                    {
                        if (t[p].Kind == 'a' && (p + 1 == t.Count || t[p + 1].Text != "[")) { c.Names.Add(t[p].Text); c.Args.Add(null); p++; }   // массив целиком
                        else { c.Names.Add(""); list = true; loose = true; c.Args.Add(Sum()); }
                    }
                    return;
                case "get":
                    m = Regex.Match(raw, @"^(mouse_pos|color)\s+(.*)$", RegexOptions.IgnoreCase);
                    if (!m.Success) throw Bad("умею get mouse_pos и get color.");
                    c.Name = m.Groups[1].Value.ToLowerInvariant();
                    Lex(m.Groups[2].Value);
                    if (c.Name == "mouse_pos")
                    {
                        t.RemoveAll(delegate(Token x) { return x.Kind == 'w' && x.Text == "abs"; });
                        if (t.Count != 2 || t[0].Kind != 'v' || t[1].Kind != 'v') throw Bad("нужно get mouse_pos #x #y.");
                        c.Names.Add(t[0].Text); c.Names.Add(t[1].Text);
                        return;
                    }
                    if (t.Count < 3 || t[0].Kind != 'v') throw Bad("нужно get color #c x y.");
                    c.Names.Add(t[0].Text); p = 1;
                    Rest(c, 2);
                    return;
                case "set": Set(c); return;
            }
            if (Windows.Contains(op)) throw Bad("команда " + op + " пока не поддерживается: окна и картинки искать не умею.");
            throw Bad("не знаю команду «" + op + "».");
        }

        void Set(Statement c)
        {
            Match m = Regex.Match(c.Raw, "^([#$%])(" + Ident + @")\s*(\[[^\]]*\])?\s*(?:=\s*)?(.*)$");
            if (!m.Success) throw Bad("нужно set #число значение, set $строка текст или set %массив [номер] значение.");
            char kind = m.Groups[1].Value[0];
            c.Name = kind + m.Groups[2].Value;
            string value = m.Groups[4].Value;
            if ((kind == '%') != m.Groups[3].Success) throw Bad(kind == '%' ? "у массива нужен номер: set %a [1] значение." : "номер в скобках бывает только у массива.");
            if (kind == '%')
            {
                Lex(m.Groups[3].Value.Trim('[', ']')); p = 0; list = true; loose = false;
                while (p < t.Count) c.Args.Add(Sum());
                if (c.Args.Count < 1 || c.Args.Count > 2) throw Bad("у массива один или два номера.");
            }
            c.Raw = value;
            if (value.Length == 0) { if (kind == '#') throw Bad("нет значения для " + c.Name + "."); c.Args.Add(delegate { return ""; }); return; }
            if (kind == '#') { c.Args.Add(Whole(value, false)); return; }
            // Строке присваивают текст, но вычисления и функции тоже работают.
            Match f = Regex.Match(value, "^(" + Ident + @")\s*\(");
            double number;
            bool math = f.Success && Array.IndexOf(Funcs, f.Groups[1].Value.ToLowerInvariant()) >= 0 || double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) || (kind == '%' && Regex.IsMatch(value, @"^[-#%(\d]"));
            if (math) { c.Args.Add(Whole(value, false)); return; }
            c.Args.Add(delegate(ScriptRunner r, Frame x) { return r.Fill(value, x); });
        }

        void Args(Statement c, string raw, params int[] counts)
        {
            Lex(raw); p = 0;
            Rest(c, counts);
        }

        void Rest(Statement c, params int[] counts)
        {
            list = true; loose = false;
            while (p < t.Count)
            {
                if (t[p].Kind == 'w' && (t[p].Text == "abs" || t[p].Text == "nooffset")) { p++; continue; }   // координаты и так экранные
                c.Args.Add(Sum());
            }
            if (Array.IndexOf(counts, c.Args.Count) < 0) throw Bad("чисел " + c.Args.Count + ", а нужно " + string.Join(" или ", Array.ConvertAll(counts, delegate(int x) { return x.ToString(); })) + ".");
        }

        Expr Whole(string raw, bool condition)
        {
            Lex(raw); p = 0; list = condition; loose = condition;
            if (t.Count == 0) throw Bad(condition ? "нет условия." : "нет числа.");
            Expr e = condition ? Or() : Sum();
            if (p < t.Count) throw Bad("не понял «" + t[p].Text + "».");
            return e;
        }

        void Lex(string s)
        {
            t = new List<Token>();
            bool space = true, comma = false;
            for (int i = 0; i < s.Length; )
            {
                if (char.IsWhiteSpace(s[i])) { space = true; i++; continue; }
                if (s[i] == ',' || s[i] == ';') { comma = space = true; i++; continue; }
                Match m = Lexer.Match(s, i);
                if (!m.Success) throw Bad("не понял «" + s.Substring(i, Math.Min(12, s.Length - i)) + "».");
                Token k = new Token();
                k.Before = space; k.Comma = comma; space = comma = false;
                foreach (string g in new string[] { "n", "s", "v", "a", "w", "o" }) if (m.Groups[g].Success) { k.Kind = g[0]; k.Text = m.Groups[g].Value; }
                if (k.Kind == 'n') k.Number = k.Text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt64(k.Text.Substring(2), 16) : double.Parse(k.Text, CultureInfo.InvariantCulture);
                if (k.Kind == 'w') k.Text = k.Text.ToLowerInvariant();
                i += m.Length;
                k.After = i >= s.Length || char.IsWhiteSpace(s[i]);
                t.Add(k);
                if (k.Kind == 'w' && k.Text == "findcolor")
                {
                    while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                    int end = Close(s, i);
                    if (end < 0) throw Bad("у findcolor не закрыта скобка.");
                    Token r = new Token();
                    r.Kind = 'r'; r.Text = s.Substring(i + 1, end - i - 1);
                    t.Add(r);
                    i = end + 1;
                }
            }
        }

        static int Close(string s, int at)
        {
            if (at >= s.Length || s[at] != '(') return -1;
            for (int i = at, d = 0; i < s.Length; i++) { if (s[i] == '(') d++; else if (s[i] == ')' && --d == 0) return i; }
            return -1;
        }

        Token Now { get { return p < t.Count ? t[p] : null; } }
        bool Take(string s) { if (Now == null || Now.Kind != 'o' || Now.Text != s) return false; p++; return true; }

        Expr Or()
        {
            Expr a = Compare();
            while (Now != null && Now.Kind == 'w' && Array.IndexOf(Logic, Now.Text) >= 0)
            {
                string op = t[p++].Text;
                Expr x = a, y = Compare();
                a = delegate(ScriptRunner r, Frame f)
                {
                    bool l = True(x(r, f));
                    if (op == "and" && !l) return 0.0;
                    if (op == "or" && l) return 1.0;
                    bool g = True(y(r, f));
                    return (op == "xor" ? l != g : g) ? 1.0 : 0.0;
                };
            }
            return a;
        }

        static bool True(object o) { return o is double ? (double)o != 0 : ((string)o).Length > 0 && (string)o != "0"; }

        bool Ends { get { return Now == null || (Now.Kind == 'o' && Now.Text != "(" && Now.Text != "-" && Now.Text != "+") || (Now.Kind == 'w' && (Array.IndexOf(Logic, Now.Text) >= 0 || Now.Text == "abs")); } }

        // Сравнение или цвет точки: X Y ЦВЕТ [ЦВЕТ2].
        Expr Compare()
        {
            Expr a = Sum();
            if (Now != null && Now.Kind == 'o' && Array.IndexOf(new string[] { "=", "<>", "!=", "<", ">", "<=", ">=" }, Now.Text) >= 0)
            {
                string op = t[p++].Text;
                Expr b = Sum();
                return delegate(ScriptRunner r, Frame f) { return Check(op, a(r, f), b(r, f)) ? 1.0 : 0.0; };
            }
            if (Ends) { if (Now != null && Now.Text == "abs") throw Bad("перед abs нужны X, Y и цвет."); return a; }
            List<Expr> l = new List<Expr>();
            l.Add(a);
            while (!Ends) l.Add(Sum());
            if (Now != null && Now.Text == "abs") p++;
            if (l.Count != 3 && l.Count != 4) throw Bad("для цвета точки нужно X Y ЦВЕТ или X Y ЦВЕТ1 ЦВЕТ2.");
            return delegate(ScriptRunner r, Frame f)
            {
                int c = r.Color(r.Int(l[0](r, f)), r.Int(l[1](r, f))), low = r.Int(l[2](r, f)), high = l.Count == 4 ? r.Int(l[3](r, f)) : low;
                return ScriptRunner.Between(c, low, high) ? 1.0 : 0.0;
            };
        }

        static bool Check(string op, object a, object b)
        {
            double x, y;
            if (Number(a, out x) && Number(b, out y))
                switch (op) { case "=": return x == y; case "<": return x < y; case ">": return x > y; case "<=": return x <= y; case ">=": return x >= y; default: return x != y; }
            string s = ScriptRunner.Text(a), z = ScriptRunner.Text(b);
            int n = string.Compare(s, z, StringComparison.CurrentCultureIgnoreCase);
            switch (op)
            {
                case "=": return n == 0;
                case "<": return n < 0;
                case ">": return n > 0;
                case "<=": return z.IndexOf(s, StringComparison.CurrentCultureIgnoreCase) >= 0;   // левая строка есть в правой
                case ">=": return s.IndexOf(z, StringComparison.CurrentCultureIgnoreCase) >= 0;
                default: return n != 0;
            }
        }

        public static bool Number(object o, out double v)
        {
            if (o is double) { v = (double)o; return true; }
            return double.TryParse((string)o, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        // В списке чисел «100 -5» это два числа, а «100 - 5» одно.
        bool More(string a, string b)
        {
            Token k = Now;
            return k != null && k.Kind == 'o' && (k.Text == a || k.Text == b) && !k.Comma && !(list && k.Before && !k.After);
        }

        Expr Sum()
        {
            Expr a = Product();
            while (More("+", "-"))
            {
                bool plus = t[p++].Text == "+";
                Expr x = a, y = Product();
                a = delegate(ScriptRunner r, Frame f) { double l = r.Num(x(r, f)), g = r.Num(y(r, f)); return plus ? l + g : l - g; };
            }
            return a;
        }

        Expr Product()
        {
            Expr a = Unary();
            while (More("*", "/"))
            {
                bool times = t[p++].Text == "*";
                Expr x = a, y = Unary();
                a = delegate(ScriptRunner r, Frame f)
                {
                    double l = r.Num(x(r, f)), g = r.Num(y(r, f));
                    if (!times && g == 0) throw r.Bad("деление на ноль.");
                    return times ? l * g : l / g;
                };
            }
            return a;
        }

        Expr Unary()
        {
            if (Take("+")) return Unary();
            if (!Take("-")) return Primary();
            Expr e = Unary();
            return delegate(ScriptRunner r, Frame f) { return -r.Num(e(r, f)); };
        }

        List<Expr> Inside()
        {
            if (!Take("(")) throw Bad("нужна скобка.");
            bool l = list, o = loose;
            list = true; loose = false;
            List<Expr> r = new List<Expr>();
            while (!Take(")"))
            {
                if (Now == null) throw Bad("не закрыта скобка.");
                if (Now.Kind == 'w' && Now.Text == "abs" && p + 1 < t.Count && t[p + 1].Text == ")") { p++; continue; }
                r.Add(Sum());
            }
            list = l; loose = o;
            return r;
        }

        Expr Primary()
        {
            Token k = Now;
            if (k == null) throw Bad("не хватает значения.");
            p++;
            if (k.Kind == 'n') { object v = k.Number; return delegate { return v; }; }
            if (k.Kind == 's') { string s = k.Text; return delegate(ScriptRunner r, Frame f) { return r.Fill(s, f); }; }
            if (k.Kind == 'v') { string n = k.Text; return delegate(ScriptRunner r, Frame f) { return r.Get(n, f); }; }
            if (k.Kind == 'a')
            {
                if (!Take("[")) throw Bad("после " + k.Text + " нужен номер в скобках [ ].");
                bool l = list; list = true;
                List<Expr> i = new List<Expr>();
                while (!Take("]")) { if (Now == null) throw Bad("не закрыта скобка ]."); i.Add(Sum()); }
                list = l;
                if (i.Count < 1 || i.Count > 2) throw Bad("у массива один или два номера.");
                string n = k.Text;
                return delegate(ScriptRunner r, Frame f) { return r.Item(n, ScriptRunner.Index(r, f, i), f); };
            }
            if (k.Kind == 'o' && k.Text == "(")
            {
                bool l = list, o = loose;
                list = loose = true;
                Expr e = Or();
                list = l; loose = o;
                if (!Take(")")) throw Bad("не закрыта скобка.");
                return e;
            }
            if (k.Kind == 'w')
            {
                if (k.Text == "findcolor") return FindColor(t[p++].Text);
                bool call = Now != null && Now.Kind == 'o' && Now.Text == "(";
                if (Array.IndexOf(Values, k.Text) >= 0 && !call) { string n = k.Text; return delegate(ScriptRunner r, Frame f) { return r.Value(n); }; }
                if (Array.IndexOf(Funcs, k.Text) >= 0 && (call || k.Text == "random"))
                {
                    if (k.Text == "size")
                    {
                        if (p + 2 >= t.Count || t[p + 1].Kind != 'a' || t[p + 2].Text != ")") throw Bad("нужно size(%массив).");
                        string n = t[p + 1].Text; p += 3;
                        return delegate(ScriptRunner r, Frame f) { return r.Size(n, f); };
                    }
                    List<Expr> a = new List<Expr>();
                    if (call) a = Inside(); else a.Add(Unary());
                    if (a.Count != (k.Text == "color" ? 2 : 1)) throw Bad(k.Text == "color" ? "нужно color(x y)." : "у " + k.Text + " одно число в скобках.");
                    return Function(k.Text, a);
                }
                if (loose && Array.IndexOf(Logic, k.Text) < 0) { string s = k.Text; return delegate { return s; }; }
            }
            throw Bad("не понял «" + k.Text + "».");
        }

        static Expr Function(string n, List<Expr> a)
        {
            return delegate(ScriptRunner r, Frame f)
            {
                double x = r.Num(a[0](r, f));
                switch (n)
                {
                    case "random": return (double)r.Random((int)Math.Max(1, Math.Min(int.MaxValue, x)));
                    case "round": return Math.Round(x, MidpointRounding.AwayFromZero);
                    case "floor": return Math.Floor(x);
                    case "ceil": return Math.Ceiling(x);
                    case "abs": return Math.Abs(x);
                    case "sqrt": if (x < 0) throw r.Bad("корень из отрицательного числа."); return Math.Sqrt(x);
                    case "red": return (double)((int)x & 255);
                    case "green": return (double)((int)x >> 8 & 255);
                    case "blue": return (double)((int)x >> 16 & 255);
                }
                return (double)r.Color(r.Int(x), r.Int(a[1](r, f)));
            };
        }

        // Куски по пробелам и запятым, скобки не разрываем.
        static List<string> Split(string s, bool commasOnly)
        {
            List<string> r = new List<string>();
            StringBuilder b = new StringBuilder();
            int d = 0;
            foreach (char c in s + ",")
            {
                if (c == '(' || c == '[') d++;
                if (c == ')' || c == ']') d--;
                if (d == 0 && (c == ',' || (!commasOnly && char.IsWhiteSpace(c)))) { if (b.ToString().Trim().Length > 0) r.Add(b.ToString().Trim()); b.Length = 0; }
                else b.Append(c);
            }
            return r;
        }

        class Range { public Expr Low, High; public Expr[] Lows = new Expr[3], Highs = new Expr[3]; }

        Expr Side(string s, bool high)
        {
            int cut = s.IndexOf('-', 1);
            return Small(cut < 0 ? s : high ? s.Substring(cut + 1) : s.Substring(0, cut));
        }

        // Отдельное выражение внутри findcolor: разбираем его, не потеряв место в строке.
        Expr Small(string s)
        {
            List<Token> was = t; int at = p; bool l = list, o = loose;
            Expr e = Whole(s, false);
            t = was; p = at; list = l; loose = o;
            return e;
        }

        // x1 y1 x2 y2 шагX шагY (цвета) %массив [способ [сколько [отклонение]]] [abs]
        Expr FindColor(string raw)
        {
            List<string> a = Split(raw, false);
            a.RemoveAll(delegate(string s) { return s.ToLowerInvariant() == "abs"; });
            int arr = a.FindIndex(delegate(string s) { return s[0] == '%'; });
            if (arr != 7 && !(arr < 0 && a.Count == 7)) throw Bad("нужно findcolor(x1 y1 x2 y2 1 1 (цвет) %массив).");
            List<Expr> n = new List<Expr>();
            for (int i = 0; i < 6; i++) n.Add(Small(a[i]));
            List<Expr> tail = new List<Expr>();
            for (int i = 8; i < a.Count; i++) tail.Add(Small(a[i]));
            string name = arr < 0 ? null : a[7];
            List<Range> ranges = new List<Range>();
            foreach (string part in Split(a[6][0] == '(' ? a[6].Substring(1, a[6].Length - 2) : a[6], true))
            {
                Range g = new Range();
                if (Regex.IsMatch(part, @"^[RGB]\s*\(", RegexOptions.IgnoreCase))
                    foreach (Match m in Regex.Matches(part, @"([RGB])\s*\(([^)]*)\)", RegexOptions.IgnoreCase))
                    {
                        int c = "RGB".IndexOf(char.ToUpperInvariant(m.Groups[1].Value[0]));
                        g.Lows[c] = Side(m.Groups[2].Value, false); g.Highs[c] = Side(m.Groups[2].Value, true);
                    }
                else { g.Low = Side(part, false); g.High = Side(part, true); }
                ranges.Add(g);
            }
            if (ranges.Count == 0) throw Bad("в findcolor не указан цвет.");
            return delegate(ScriptRunner r, Frame f)
            {
                double slack = tail.Count > 2 ? r.Num(tail[2](r, f)) : 0;
                int off = (int)(Math.Max(0, Math.Min(100, slack)) * 255 / 100);
                List<int[]> want = new List<int[]>();   // минимум и максимум каждого канала
                foreach (Range g in ranges)
                {
                    int[] w = { 0, 255, 0, 255, 0, 255 };
                    int low = g.Low == null ? 0 : r.Int(g.Low(r, f)), high = g.Low == null ? 0 : r.Int(g.High(r, f));
                    for (int c = 0; c < 3; c++)
                        if (g.Low != null) { w[2 * c] = (low >> 8 * c & 255) - off; w[2 * c + 1] = (high >> 8 * c & 255) + off; }
                        else if (g.Lows[c] != null) { w[2 * c] = r.Int(g.Lows[c](r, f)) - off; w[2 * c + 1] = r.Int(g.Highs[c](r, f)) + off; }
                    want.Add(w);
                }
                int[] at = new int[6];
                for (int i = 0; i < 6; i++) at[i] = r.Int(n[i](r, f));
                int most = tail.Count > 1 ? r.Int(tail[1](r, f)) : 0;
                return (double)r.Search(at, want, name == null ? null : f.Array(name), most <= 0 ? 10000 : most);
            };
        }
    }

    // Выполняет скрипт. Нажатия, экран и ожидание даёт тот, кто запускает.
    public class ScriptRunner : Hands
    {
        public Action<int, int> Move = delegate { };
        public Func<int[]> Where = delegate { return new int[2]; };
        public Func<int, int, int, int, int[]> Grab;      // x, y, ширина, высота; цвета как в UOPilot: красный в младшем байте
        public Action<string> Note = delegate { }, Write = delegate { };
        public Action Alarm = delegate { };
        public Func<int> Battery = delegate { return -1; };
        public Func<DateTime> Clock = delegate { return DateTime.Now; };
        public int Rounds;

        const int MostDepth = 200;
        readonly Random random;
        Script code;
        DateTime began;
        int line, idle;

        public ScriptRunner() : this(Environment.TickCount) { }
        public ScriptRunner(int seed) { random = new Random(seed); }

        public ScriptException Bad(string s) { return new ScriptException(line, s); }

        // true, если дошёл до конца сам. repeat = 0: по кругу.
        public bool Run(Script s, int repeat)
        {
            code = s; Rounds = 0; began = Clock();
            try
            {
                if (s.Code.Count == 0) return true;
                while (repeat == 0 || Rounds < repeat)
                {
                    int end = Once();
                    if (end < 0) return false;
                    Rounds++;
                    if (end > 0) return true;   // end_script заканчивает и круг, и повторы
                    if (Rounds != repeat && !Wait(MinRound)) return false;
                }
                return true;
            }
            finally { Release(); }
        }

        // -1: остановлен, 0: конец текста, 1: end_script.
        int Once()
        {
            Frame f = new Frame();
            int pc = 0, depth = 0;
            idle = 0;
            while (pc < code.Code.Count)
            {
                Statement c = code.Code[pc];
                line = c.Line;
                if (!Wait(0)) return -1;
                // Пустой цикл не должен занимать весь процессор.
                if (++idle >= 200) { idle = 0; if (!Wait(1)) return -1; }
                pc++;
                switch (c.Op)
                {
                    case "stop": return 1;
                    case "if": case "while": if ((Num(c.Args[0](this, f)) != 0) == c.Not) pc = c.Jump; break;
                    case "else": case "end_while": case "break": case "continue": case "proc": pc = c.Jump; break;
                    case "end_if": break;
                    case "repeat":
                    {
                        double n = Num(c.Args[0](this, f));
                        f.Loops[pc - 1] = new double[] { n };
                        if (n < 1) pc = c.Jump;
                        break;
                    }
                    case "end_repeat": { double[] n; if (f.Loops.TryGetValue(c.Jump, out n) && --n[0] >= 1) pc = c.Jump + 1; break; }
                    case "for":
                    {
                        double from = Num(c.Args[0](this, f)), to = Num(c.Args[1](this, f)), step = c.Args.Count > 2 ? Num(c.Args[2](this, f)) : 1;
                        if (step == 0) throw Bad("шаг цикла равен нулю.");
                        f.Loops[pc - 1] = new double[] { to, step };
                        Put(c.Name, from, f);
                        if (step > 0 ? from > to : from < to) pc = c.Jump;
                        break;
                    }
                    case "end_for":
                    {
                        double[] n;
                        if (!f.Loops.TryGetValue(c.Jump, out n)) break;   // попали сюда через goto
                        string v = code.Code[c.Jump].Name;
                        double x = Num(Get(v, f)) + n[1];
                        Put(v, x, f);
                        if (n[1] > 0 ? x <= n[0] : x >= n[0]) pc = c.Jump + 1;
                        break;
                    }
                    case "goto": pc = code.Labels[c.Name]; break;
                    case "gosub": case "call":
                    {
                        if (++depth > MostDepth) throw Bad("слишком много вложенных вызовов.");
                        Frame g = new Frame();
                        g.Up = f; g.Back = pc;
                        if (c.Op == "gosub") { g.Sub = true; g.Vars = f.Vars; g.Arrays = f.Arrays; g.Loops = new Dictionary<int, double[]>(); pc = code.Labels[c.Name]; }
                        else
                        {
                            int at = code.Procs[c.Name];
                            List<string> names = code.Code[at].Names;
                            g.Proc = c.Name;
                            if (c.Args.Count != names.Count) throw Bad("процедуре «" + c.Name + "» нужно значений: " + names.Count + ".");
                            for (int i = 0; i < names.Count; i++)
                            {
                                if ((c.Args[i] == null) != (names[i][0] == '%')) throw Bad("в процедуру «" + c.Name + "» массив передают в массив.");
                                if (c.Args[i] == null) g.Arrays[names[i]] = f.Array(c.Names[i]);
                                else Put(names[i], c.Args[i](this, f), g);
                            }
                            pc = at + 1;
                        }
                        f = g;
                        break;
                    }
                    case "return": case "end_proc":
                    {
                        if (f.Up == null) break;   // return без gosub ничего не делает, как в UOPilot
                        Frame was = f;
                        if (c.Op == "end_proc") while (was.Sub) was = was.Up;   // gosub без return внутри процедуры
                        object result;
                        if (was.Proc != null && was.Vars.TryGetValue("$result", out result)) was.Up.Vars["$" + was.Proc] = result;
                        pc = was.Back; f = was.Up; depth--;
                        break;
                    }
                    case "set":
                    {
                        object v = c.Args[c.Args.Count - 1](this, f);
                        if (c.Name[0] == '%') f.Array(c.Name)[Index(this, f, c.Args.GetRange(0, c.Args.Count - 1))] = v;
                        else Put(c.Name, v, f);
                        break;
                    }
                    case "get":
                        if (c.Name == "mouse_pos") { int[] at = Where(); Put(c.Names[0], (double)at[0], f); Put(c.Names[1], (double)at[1], f); }
                        else Put(c.Names[0], (double)Color(Int(c.Args[0](this, f)), Int(c.Args[1](this, f))), f);
                        break;
                    default: if (!Act(c, f)) return -1; break;
                }
            }
            return 0;
        }

        bool Act(Statement c, Frame f)
        {
            List<int> a = new List<int>();
            if (c.Op != "wait") foreach (Expr e in c.Args) a.Add(Int(e(this, f)));
            switch (c.Op)
            {
                case "wait": return Wait(Delay(c, f));
                case "move": Point(a); return true;
                case "movesmooth": return Glide(a[0], a[1], a.Count > 2 ? a[2] : 300);
                case "drag":
                    Move(a[0], a[1]);
                    if (!Wait(MacroStep.Tap)) return false;
                    Press("left");
                    if (!Wait(MacroStep.Tap) || !Glide(a[2], a[3], 200) || !Wait(MacroStep.Tap)) return false;
                    Release("left");
                    return true;
                case "wheel_down": case "wheel_up":
                    for (int i = 0; i < (a.Count > 0 ? a[0] : 1); i++) { Wheel(c.Op == "wheel_up" ? 1 : -1); if (!Wait(20)) return false; }
                    return true;
                case "send_down": case "send_up":
                {
                    string[] w = Fill(c.Raw, f).Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    int[] k = w.Length == 0 ? null : Keys(w[0]);
                    if (k == null) throw Bad("не знаю клавишу " + (w.Length == 0 ? "" : w[0]) + ".");
                    if (c.Op == "send_down") foreach (int v in k) Down(v); else for (int i = k.Length - 1; i >= 0; i--) Up(k[i]);
                    int ms;
                    return w.Length < 2 || !int.TryParse(w[1], out ms) || Wait(ms);
                }
                case "send": case "sendex": return Send(Fill(c.Raw, f), c.Op == "sendex");
                case "say": return Type(Fill(c.Raw, f)) && Tap(new int[] { 0x0D }, MacroStep.Tap);
                case "text": return Type(Fill(c.Raw, f));
                case "msg": Note(Fill(c.Raw, f)); return true;
                case "log": Write(Fill(c.Raw, f)); return true;
                case "alarm": Alarm(); return true;
                case "exec": Launch(Fill(c.Raw, f).Trim('"')); return true;
                case "do": Do(Fill(c.Raw, f)); return true;
            }
            // Мышь: [double_]кнопка[_down|_up]
            string op = c.Op;
            bool twice = op.StartsWith("double_");
            if (twice) op = op.Substring(7);
            string button = op.Split('_')[0];
            if (a.Count > 0) { Point(a); if (!Wait(10)) return false; }
            if (op.EndsWith("_down")) { Press(button); return true; }
            if (op.EndsWith("_up")) { Release(button); return true; }
            return Click(button) && (!twice || (Wait(MacroStep.Tap) && Click(button)));
        }

        // X Y и необязательный случайный разброс: вправо, вниз, влево, вверх.
        void Point(List<int> a)
        {
            int x = a[0], y = a[1];
            if (a.Count >= 4)
            {
                int l = a.Count > 4 ? Math.Abs(a[4]) : 0, u = a.Count > 5 ? Math.Abs(a[5]) : 0;
                x += random.Next(l + Math.Abs(a[2]) + 1) - l; y += random.Next(u + Math.Abs(a[3]) + 1) - u;
            }
            Move(x, y);
        }

        bool Glide(int x, int y, int ms)
        {
            int[] from = Where();
            int n = Math.Max(1, Math.Min(ms, 60000) / 10);
            for (int i = 1; i <= n; i++) { Move(from[0] + (x - from[0]) * i / n, from[1] + (y - from[1]) * i / n); if (!Wait(10)) return false; }
            return true;
        }

        int Delay(Statement c, Frame f)
        {
            Match m = Regex.Match(c.Raw, @"^(\d+)\s*([a-zA-Z]+)$");
            double ms;
            if (m.Success)
            {
                string u = m.Groups[2].Value.ToLowerInvariant();
                ms = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (u == "ms" ? 1 : u[0] == 's' ? 1000 : u[0] == 'm' ? 60000 : 3600000);
            }
            else ms = Num(c.Args[0](this, f));
            idle = 0;
            return (int)Math.Max(0, Math.Min(int.MaxValue, ms));
        }

        static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "escape", "Esc" }, { "del", "Delete" }, { "ins", "Insert" }, { "pgup", "PageUp" }, { "pgdn", "PageDown" }, { "bs", "Backspace" }, { "return", "Enter" }, { "prtsc", "PrintScreen" },
            { "num_plus", "NumAdd" }, { "num_minus", "NumSub" }, { "num_mult", "NumMul" }, { "num_div", "NumDiv" }, { "spacebar", "Space" }, { "control", "Ctrl" }, { "menu", "Alt" } };

        // «q», «{F1}», «{num_4}», «F1» или «Ctrl+S». null, если это не клавиша.
        public static int[] Keys(string s)
        {
            int[] k;
            if (s.Length > 2 && s[0] == '{' && s[s.Length - 1] == '}') s = s.Substring(1, s.Length - 2).Trim();
            string name;
            if (Names.TryGetValue(s, out name)) s = name;
            Match m = Regex.Match(s, "^num_?([0-9])$", RegexOptions.IgnoreCase);
            if (m.Success) s = "Num" + m.Groups[1].Value;
            return Keys2.TryParse(s, out k) ? k : null;
        }

        bool Send(string s, bool ex)
        {
            Match m = Regex.Match(s, @"^(\{[^}]+\}|\S+)(?:\s+(\d+))?$");
            if (m.Success && !(ex && s.IndexOfAny(new char[] { '^', '@', '~' }) >= 0))
            {
                int[] k = Keys(m.Groups[1].Value);
                int ms = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
                if (k != null) return Tap(k, MacroStep.Tap) && (ms <= MacroStep.Tap || Wait(ms - MacroStep.Tap));
            }
            // Текст, внутри которого бывают {Клавиши}, а в sendex ещё ^ Ctrl, @ Alt и ~ Shift перед буквой.
            List<int> mods = new List<int>();
            for (int i = 0; i < s.Length; i++)
            {
                int mod = !ex ? 0 : s[i] == '^' ? 0xA2 : s[i] == '@' ? 0xA4 : s[i] == '~' ? 0xA0 : 0;
                if (mod != 0) { mods.Add(mod); continue; }
                int end = s[i] == '{' ? s.IndexOf('}', i) : -1;
                int[] k = end > i + 1 ? Keys(s.Substring(i, end - i + 1)) : mods.Count > 0 ? Keys(s[i].ToString()) : null;
                if (k == null) { if (mods.Count > 0) throw Bad("не знаю клавишу после ^, @ или ~."); Letter(s[i]); if (!Wait(5)) return false; continue; }
                mods.AddRange(k);
                if (!Tap(mods.ToArray(), MacroStep.Tap)) return false;
                mods.Clear();
                if (end > 0) i = end;
            }
            return true;
        }

        public static string Text(object o)
        {
            if (o is double) return ((double)o).ToString("0.######", CultureInfo.InvariantCulture);
            return (string)o;
        }

        static readonly Regex InText = new Regex(@"([#$][\p{L}_][\p{L}\p{Nd}_]*)|(%[\p{L}_][\p{L}\p{Nd}_]*)\s*\[\s*([^\]]+)\]");

        // Подставляет значения переменных в текст. Незнакомые имена остаются как есть.
        public string Fill(string s, Frame f)
        {
            if (s.IndexOfAny(new char[] { '#', '$', '%' }) < 0) return s;
            return InText.Replace(s, delegate(Match m)
            {
                object v;
                if (m.Groups[1].Success)
                {
                    // «F#a»: имя кончается там, где кончается известная переменная.
                    for (string n = m.Value; n.Length > 1; n = n.Substring(0, n.Length - 1)) if (f.Vars.TryGetValue(n, out v)) return Text(v) + m.Value.Substring(n.Length);
                    return m.Value;
                }
                string key = "";
                foreach (string i in m.Groups[3].Value.Split(new char[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)) key += (key == "" ? "" : " ") + (i[0] == '#' && f.Vars.TryGetValue(i, out v) ? Text(v) : i);
                return f.Array(m.Groups[2].Value).TryGetValue(key, out v) ? Text(v) : "";
            });
        }

        public double Num(object o)
        {
            double v;
            if (!Script.Number(o, out v)) throw Bad("нужно число, а здесь «" + o + "».");
            return v;
        }

        public int Int(object o) { double v = Num(o); if (double.IsNaN(v) || Math.Abs(v) > int.MaxValue) throw Bad("слишком большое число."); return (int)v; }
        public int Random(int n) { return random.Next(n); }

        public object Get(string name, Frame f)
        {
            object v;
            if (f.Vars.TryGetValue(name, out v)) return v;
            if (name[0] == '$') return "";
            throw Bad("у " + name + " ещё нет значения.");
        }

        void Put(string name, object v, Frame f) { f.Vars[name] = name[0] == '#' ? Math.Truncate(Num(v)) : v; }

        public static string Index(ScriptRunner r, Frame f, List<Expr> i)
        {
            string k = "";
            foreach (Expr e in i) k += (k == "" ? "" : " ") + r.Int(e(r, f));
            return k;
        }

        public object Item(string name, string key, Frame f)
        {
            object v;
            if (f.Array(name).TryGetValue(key, out v)) return v;
            throw Bad("в массиве " + name + " нет [" + key + "].");
        }

        // Число строк: наибольший первый номер.
        public object Size(string name, Frame f)
        {
            int n = 0;
            foreach (string k in f.Array(name).Keys) n = Math.Max(n, int.Parse(k.Split(' ')[0]));
            return (double)n;
        }

        public object Value(string n)
        {
            DateTime t = Clock();
            return (double)(n == "hour" ? t.Hour : n == "min" ? t.Minute : n == "sec" ? t.Second : n == "battery" ? Battery() : Math.Floor((t - began).TotalMilliseconds));
        }

        public int Color(int x, int y)
        {
            int[] c = Grab(x, y, 1, 1);
            if (c == null) throw Bad("точка " + x + ", " + y + " за краем экрана.");
            return c[0];
        }

        // Каждый канал проверяем отдельно, как в UOPilot.
        public static bool Between(int c, int low, int high)
        {
            for (int i = 0; i < 24; i += 8) { int v = c >> i & 255; if (v < (low >> i & 255) || v > (high >> i & 255)) return false; }
            return true;
        }

        public int Search(int[] at, List<int[]> want, Dictionary<string, object> into, int most)
        {
            int x0 = Math.Min(at[0], at[2]), y0 = Math.Min(at[1], at[3]), w = Math.Abs(at[2] - at[0]) + 1, h = Math.Abs(at[3] - at[1]) + 1, dx = Math.Max(1, at[4]), dy = Math.Max(1, at[5]), n = 0;
            if (into != null) into.Clear();
            int[] map = (long)w * h > 40000000 ? null : Grab(x0, y0, w, h);
            if (map == null) throw Bad("область поиска выходит за край экрана.");
            for (int y = 0; y < h; y += dy)
                for (int x = 0; x < w; x += dx)
                {
                    int c = map[y * w + x], r = c & 255, g = c >> 8 & 255, b = c >> 16 & 255;
                    foreach (int[] q in want)
                    {
                        if (r < q[0] || r > q[1] || g < q[2] || g > q[3] || b < q[4] || b > q[5]) continue;
                        n++;
                        if (into != null) { into[n + " 1"] = (double)(x0 + x); into[n + " 2"] = (double)(y0 + y); into[n + " 3"] = (double)c; }
                        if (n >= most) return n;
                        break;
                    }
                }
            return n;
        }
    }
}
