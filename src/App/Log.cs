using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

namespace BlazeButtons
{
    // Ошибка, текст которой понятен человеку и не требует стека в журнале.
    public class UserException : Exception
    {
        public readonly int Code;   // ошибка Windows, если она есть
        public UserException(string s) : base(s) { }
        public UserException(string s, int code) : base(s + new System.ComponentModel.Win32Exception(code).Message + " (" + code + ")") { Code = code; }
    }

    // Запись идёт в отдельном потоке, чтобы не задерживать перехват клавиш.
    static class Log
    {
        static readonly BlockingCollection<string> queue = new BlockingCollection<string>(20000);
        static Thread writer;
        static long debugUntil;
        public static string FilePath;
        public static event Action<string> Line;

        public static bool Debug { get { return DateTime.UtcNow.Ticks < Interlocked.Read(ref debugUntil); } }

        public static void SetDebug(bool on)
        {
            Interlocked.Exchange(ref debugUntil, on ? DateTime.UtcNow.AddMinutes(15).Ticks : 0);
            Write("ОТЛАДКА", on ? "включена на 15 минут" : "выключена");
        }

        public static void Start(string dir)
        {
            Directory.CreateDirectory(dir);
            string[] old = Directory.GetFiles(dir, "blaze-*.log");
            Array.Sort(old, StringComparer.Ordinal);
            for (int i = 0; i < old.Length - 9; i++) try { File.Delete(old[i]); } catch (IOException) { }
            FilePath = Path.Combine(dir, "blaze-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            writer = new Thread(Run);
            writer.IsBackground = true;
            writer.Start();
        }

        static void Run()
        {
            using (FileStream fs = new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            using (StreamWriter w = new StreamWriter(fs, new UTF8Encoding(true)))
                foreach (string s in queue.GetConsumingEnumerable())
                {
                    if (fs.Length < 20 * 1024 * 1024) w.WriteLine(s);
                    if (queue.Count == 0) w.Flush();
                    Action<string> h = Line;
                    if (h != null) h(s);
                }
        }

        public static void Write(string kind, string text)
        {
            if (!queue.IsAddingCompleted)
                queue.TryAdd(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + kind.PadRight(9) + " " + text);
        }

        public static void Dbg(string kind, string text) { if (Debug) Write(kind, text); }

        public static void Stop()
        {
            queue.CompleteAdding();
            if (writer != null) writer.Join(1000);
        }
    }
}
