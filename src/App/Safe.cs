// Граница между программой и модулями. Модуль только добавляет своё: его ошибка не должна отнимать то, что программа умеет без него.
// Поэтому любой вызов кода модуля из программы идёт через этот класс или через ModuleLoader.Guard.
using System;
using System.Collections.Generic;

namespace BlazeButtons
{
    static class Safe
    {
        static readonly HashSet<string> told = new HashSet<string>();

        // Одна и та же ошибка может повторяться много раз в секунду, а в журнале нужна одна запись.
        public static void Tell(string what, Exception e)
        {
            string key = what + "|" + e.GetType().Name + "|" + e.Message;
            lock (told) if (told.Count > 500 || !told.Add(key)) return;
            Log.Write("ОШИБКА", "Модуль, " + what + ": " + e);
        }

        public static bool Run(string what, Action a)
        {
            try { a(); return true; }
            catch (Exception e) { Tell(what, e); return false; }
        }

        // Значение от модуля или запасное, если модуль ошибся.
        public static T Get<T>(string what, Func<T> read, T other)
        {
            try { return read(); }
            catch (Exception e) { Tell(what, e); return other; }
        }

        // Событие: сбой одного подписчика не мешает остальным и тому, кто событие вызвал.
        public static void Raise(string what, Action all)
        {
            if (all != null) foreach (Action one in all.GetInvocationList()) Run(what, one);
        }

        public static void Raise<T>(string what, Action<T> all, T x)
        {
            if (all != null) foreach (Action<T> one in all.GetInvocationList()) { Action<T> f = one; Run(what, delegate { f(x); }); }
        }

        public static void Raise<A, B>(string what, Action<A, B> all, A x, B y)
        {
            if (all != null) foreach (Action<A, B> one in all.GetInvocationList()) { Action<A, B> f = one; Run(what, delegate { f(x, y); }); }
        }
    }
}
