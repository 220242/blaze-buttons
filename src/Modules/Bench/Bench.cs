// Замер на минуту: логика без окон, чтобы её можно было проверить отдельно.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace BlazeButtons.Benchmark
{
    public class BenchRun
    {
        public string Time { get; set; }
        public string Game { get; set; }
        public double Fps { get; set; }
        public double Low { get; set; }
        public double Seconds { get; set; }
        public double Watts { get; set; }   // 0, если ватты не читаются
        public int TempMax { get; set; }
        public int LimitW { get; set; }
        public bool Charger { get; set; }
    }

    public class Bench
    {
        public const int Length = 60, Shortest = 10;
        const long Second = 10000000;
        enum State { Idle, Countdown, Looking, Running, Closing }

        readonly FrameLog frames;
        State state;
        long at;              // срок текущего состояния
        long start, end, seen;
        int pid, limit, samples, temp;
        double watts;
        string game;
        public event Action<BenchRun> Done;
        public event Action<string> Failed;

        public Bench(FrameLog log) { frames = log; }
        public bool Active { get { return state != State.Idle; } }

        // Кнопка: начать, а при повторном нажатии закончить раньше.
        public void Press(int delay, long now)
        {
            if (state == State.Running && now - start >= Shortest * Second) { Close(now); return; }
            if (state == State.Closing) return;
            if (state != State.Idle) { Fail("Замер отменён"); return; }
            state = delay > 0 ? State.Countdown : State.Looking;
            at = now + (delay > 0 ? delay : 5) * Second;
        }

        void Close(long to) { end = to; state = State.Closing; at = Math.Max(to, seen) + 2 * Second; }
        public void Fail(string why) { Reset(); if (Failed != null) Failed(why); }
        void Reset() { state = State.Idle; frames.Record(0, 0); }

        public void Power(double w, double c, double limitW)
        {
            if (state != State.Running) return;
            watts += w; samples++; temp = Math.Max(temp, (int)Math.Round(c)); limit = (int)Math.Round(limitW);
        }

        // Процесс на переднем плане и время. Свою программу игрой не считаем: тогда foreground = 0.
        public void Tick(int foreground, string name, long now)
        {
            if (state == State.Countdown && now >= at) { state = State.Looking; at = now + 5 * Second; }
            if (state == State.Looking)
            {
                if (foreground != 0 && frames.Fps(foreground, now) >= 1)
                {
                    pid = foreground; game = name; start = seen = now;
                    watts = 0; samples = temp = limit = 0;
                    frames.Record(pid, start);
                    state = State.Running;
                }
                else if (now >= at) Fail("Не вижу кадров игры");
            }
            else if (state == State.Running)
            {
                if (frames.Fps(pid, now) > 0) seen = now;
                if (now - start >= Length * Second) Close(start + Length * Second);
                else if (now - seen > 10 * Second) Close(seen);   // игра закрылась
            }
            else if (state == State.Closing && now >= at) Finish();
        }

        void Finish()
        {
            FrameStats s = FrameStats.From(frames.Recorded(end));
            if (s == null || s.Seconds < Shortest - 1) { Fail("Замер слишком короткий"); return; }
            Reset();
            BenchRun r = new BenchRun();
            r.Time = DateTime.FromFileTimeUtc(start).ToLocalTime().ToString("dd.MM HH:mm");
            r.Game = game; r.Fps = Math.Round(s.Fps, 1); r.Low = Math.Round(s.Low, 1); r.Seconds = Math.Round(s.Seconds, 1);
            r.Watts = samples == 0 ? 0 : Math.Round(watts / samples, 1); r.TempMax = temp; r.LimitW = limit;
            if (Done != null) Done(r);
        }

        public string Text(long now)
        {
            if (state == State.Countdown) return "замер через " + Math.Max(1, (at - now + Second - 1) / Second);
            if (state == State.Looking) return "ищу игру";
            if (state == State.Running) return "замер " + Math.Max(0, Length - (now - start) / Second) + " с";
            if (state == State.Closing) return "считаю";
            return "";
        }
    }

    public static class BenchStore
    {
        const int Most = 200;

        public static List<BenchRun> Load(string path, Action<string> complain)
        {
            if (!File.Exists(path)) return new List<BenchRun>();
            try
            {
                List<BenchRun> l = new JavaScriptSerializer().Deserialize<List<BenchRun>>(File.ReadAllText(path, Encoding.UTF8)) ?? new List<BenchRun>();
                l.RemoveAll(delegate(BenchRun r) { return r == null; });
                return l;
            }
            catch (Exception e)
            {
                File.Copy(path, path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad", true);
                complain("замеры не прочитаны: " + e.Message);
                return new List<BenchRun>();
            }
        }

        public static void Save(string path, List<BenchRun> runs)
        {
            if (runs.Count > Most) runs.RemoveRange(Most, runs.Count - Most);   // новые сверху
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(runs), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
    }
}
