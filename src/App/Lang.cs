// Язык интерфейса. В коде тексты русские, английские пары лежат в en.txt рядом с кодом: у программы свои, у модуля свои.
// Переводим при выводе. Надпись часто сложена из кусков и чисел, поэтому ищем в ней самые длинные известные куски,
// остальное (числа, названия игр, имена макросов) остаётся как есть.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace BlazeButtons
{
    static class Lang
    {
        public const string File = "en.txt";
        public static bool English { get; private set; }
        public static string Other { get { return English ? "Русский" : "English"; } }   // название языка, на который можно перейти

        static readonly object gate = new object();
        static readonly Dictionary<string, string> pairs = new Dictionary<string, string>();
        static readonly Dictionary<char, List<string>> starts = new Dictionary<char, List<string>>();   // куски по первой букве, длинные раньше
        static Dictionary<string, string> done = new Dictionary<string, string>();                       // уже переведённое
        const int Most = 4000;

        static Lang() { Add(Assembly.GetExecutingAssembly()); }

        public static void Set(bool english) { English = english; }

        // Язык новой установки: русский там, где на нём обычно читают, иначе английский.
        public static bool SystemEnglish()
        {
            return Array.IndexOf(new string[] { "ru", "be", "uk", "kk", "ky", "tg", "uz" }, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) < 0;
        }

        // Перевод, который лежит внутри файла модуля. Без него модуль остаётся на русском.
        public static void Add(Assembly a)
        {
            using (Stream s = a.GetManifestResourceStream(File))
                if (s != null) using (StreamReader r = new StreamReader(s, Encoding.UTF8)) Add(r.ReadToEnd().Split('\n'));
        }

        static string Plain(string s) { return s.Replace("\\r", "\r").Replace("\\n", "\n"); }

        static void Add(string[] lines)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string line in lines)
            {
                int i = line.IndexOf('\t');
                if (i > 0 && line[0] != '#') d[Plain(line.Substring(0, i))] = Plain(line.Substring(i + 1).TrimEnd('\r'));
            }
            Add(d);
        }

        // Уже известное не меняем: сторонний модуль не должен переписать надписи программы.
        public static void Add(IDictionary<string, string> more)
        {
            if (more == null) return;
            lock (gate)
            {
                foreach (KeyValuePair<string, string> p in more)
                {
                    if (string.IsNullOrEmpty(p.Key) || p.Value == null || pairs.ContainsKey(p.Key)) continue;
                    pairs[p.Key] = p.Value;
                    if (p.Key.Trim().Length < 2 && p.Key.Trim().Length == p.Key.Length) continue;   // одна буква вроде «В» (вольты) только целиком
                    List<string> l;
                    if (!starts.TryGetValue(p.Key[0], out l)) starts[p.Key[0]] = l = new List<string>();
                    int at = l.FindIndex(delegate(string k) { return k.Length < p.Key.Length; });
                    l.Insert(at < 0 ? l.Count : at, p.Key);
                }
                done = new Dictionary<string, string>();
            }
        }

        public static string T(string s)
        {
            if (!English || string.IsNullOrEmpty(s) || !Russian(s)) return s;
            lock (gate)
            {
                string r;
                if (pairs.TryGetValue(s, out r) || done.TryGetValue(s, out r)) return r;
                r = Pieces(s);
                if (done.Count >= Most) done.Clear();
                done[s] = r;
                return r;
            }
        }

        // Что так и осталось с русскими буквами: для проверок.
        public static List<string> Left()
        {
            lock (gate) { List<string> l = new List<string>(); foreach (string s in done.Values) if (Russian(s)) l.Add(s); return l; }
        }

        public static bool Russian(string s) { foreach (char c in s) if (c >= '\u0400' && c <= '\u04FF') return true; return false; }

        // Кусок не должен начинаться или кончаться посреди слова.
        static bool Fits(string s, int at, string key)
        {
            int end = at + key.Length;
            return string.CompareOrdinal(s, at, key, 0, key.Length) == 0
                && (at == 0 || !char.IsLetter(s[at - 1]) || !char.IsLetter(key[0])) && (end == s.Length || !char.IsLetter(s[end]) || !char.IsLetter(key[key.Length - 1]));
        }

        static string Pieces(string s)
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < s.Length; )
            {
                List<string> l;
                string key = starts.TryGetValue(s[i], out l) ? l.Find(delegate(string k) { return Fits(s, i, k); }) : null;
                if (key == null) { b.Append(s[i++]); continue; }
                b.Append(pairs[key]); i += key.Length;
            }
            // Кавычки вокруг имени могли остаться от куска без букв.
            return b.Replace('«', '“').Replace('»', '”').ToString();
        }
    }
}
