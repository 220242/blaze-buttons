// Кадры игр: Windows сама сообщает о каждом через трассировку событий (ETW), в игру ничего не внедряется.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace BlazeButtons
{
    public class FrameStats
    {
        public double Fps, Low, Seconds;
        public int Frames;

        // Low: частота, соответствующая среднему времени самых долгих 1% кадров. null, если кадров мало.
        public static FrameStats From(List<long> times)
        {
            if (times == null || times.Count < 10) return null;
            List<long> gaps = new List<long>();
            for (int i = 1; i < times.Count; i++) gaps.Add(times[i] - times[i - 1]);
            gaps.Sort();
            FrameStats s = new FrameStats();
            s.Frames = gaps.Count;
            s.Seconds = (times[times.Count - 1] - times[0]) / 1e7;
            if (s.Seconds <= 0) return null;
            s.Fps = s.Frames / s.Seconds;
            int n = Math.Max(1, gaps.Count / 100);
            long slow = 0;
            for (int i = gaps.Count - n; i < gaps.Count; i++) slow += gaps[i];
            s.Low = n * 1e7 / slow;
            return s;
        }
    }

    // Время кадров по процессам и цепочкам вывода. Время везде в единицах FILETIME (100 нс, UTC).
    public class FrameLog
    {
        const long Second = 10000000, Fresh = 25 * Second / 10, Keep = 32 * Second;
        // Kernel: кадры, замеченные ядром. Нужны для игр без DXGI (Vulkan, OpenGL), у остальных дали бы двойной счёт.
        class Chain { public int Pid; public bool Kernel; public List<long> Times = new List<long>(); public long Seen; public int Odd;
            // Насколько события отстают от часов. Обычная задержка пачки не считается.
            public long Lag { get { long l = Times.Count == 0 ? 0 : Seen - Times[Times.Count - 1]; return Math.Abs(l) < 16 * Second / 10 ? 0 : l; } } }

        readonly Dictionary<string, Chain> chains = new Dictionary<string, Chain>();
        int recordPid;
        long recordFrom, lastClean;
        public int Dxgi, Kernel, Strange;   // счётчики для журнала

        public void Add(int pid, long chain, bool kernel, long time) { Add(pid, chain, kernel, time, time); }

        // seen: когда событие дошло до нас. Метки Windows могут отставать или перескочить вместе с часами.
        public void Add(int pid, long chain, bool kernel, long time, long seen)
        {
            lock (chains)
            {
                if (kernel) Kernel++; else Dxgi++;
                string key = pid + (kernel ? "k" : "d" + chain);
                Chain c;
                if (!chains.TryGetValue(key, out c)) { chains[key] = c = new Chain(); c.Pid = pid; c.Kernel = kernel; }
                if (c.Times.Count > 0 && seen - c.Seen < 2 * Second && Math.Abs(time - c.Times[c.Times.Count - 1]) > 5 * Second)
                {
                    // Одиночную странную метку пропускаем, а если такие пошли подряд, значит, сдвинулись часы.
                    Strange++;
                    if (++c.Odd < 20) return;
                    c.Times.Clear();
                }
                c.Odd = 0; c.Seen = seen;
                // Буферы разных ядер процессора могут прийти не по порядку.
                int at = c.Times.Count;
                while (at > 0 && c.Times[at - 1] > time) at--;
                c.Times.Insert(at, time);
                if (Math.Abs(seen - lastClean) > Second) { lastClean = seen; Clean(seen); }
            }
        }

        void Clean(long now)
        {
            List<string> dead = new List<string>();
            foreach (KeyValuePair<string, Chain> p in chains)
            {
                long from = recordPid != 0 && p.Value.Pid == recordPid ? recordFrom - Keep : now - Keep;
                from -= p.Value.Lag;
                int n = 0;
                while (n < p.Value.Times.Count && p.Value.Times[n] < from) n++;
                p.Value.Times.RemoveRange(0, n);
                if (p.Value.Times.Count == 0) dead.Add(p.Key);
            }
            foreach (string k in dead) chains.Remove(k);
        }

        // Самая активная цепочка процесса за промежуток. Кадры ядра берём, только если DXGI молчит.
        List<long> Best(int pid, long from, long to)
        {
            List<long> best = null;
            foreach (bool kernel in new bool[] { false, true })
            {
                foreach (Chain c in chains.Values)
                {
                    if (c.Pid != pid || c.Kernel != kernel) continue;
                    long lag = c.Lag, first = from - lag, end = to == long.MaxValue ? to : to - lag;
                    int a = c.Times.Count, b;   // список по порядку, нужное лежит в конце
                    while (a > 0 && c.Times[a - 1] >= first) a--;
                    b = c.Times.Count;
                    while (b > a && c.Times[b - 1] > end) b--;
                    List<long> t = c.Times.GetRange(a, b - a);
                    if (t.Count > 1 && (best == null || t.Count > best.Count)) best = t;
                }
                if (best != null) return best;
            }
            return null;
        }

        // Кадров в секунду сейчас; 0, если процесс ничего не рисует.
        public double Fps(int pid, long now)
        {
            lock (chains)
            {
                // События приходят пачками раз в секунду, поэтому отсчитываем от последнего кадра, а не от текущего времени.
                List<long> t = Best(pid, now - Fresh, long.MaxValue);
                if (t == null) return 0;
                long last = t[t.Count - 1];
                int i = 0;
                while (t[i] < last - Second && i < t.Count - 2) i++;
                return last > t[i] ? (t.Count - 1 - i) * 1e7 / (last - t[i]) : 0;
            }
        }

        // Откуда видны кадры процесса: 1 DXGI, 2 только ядро, 0 их нет.
        public int Source(int pid, long now)
        {
            int r = 0;
            lock (chains) foreach (Chain c in chains.Values) if (c.Pid == pid && now - c.Seen < Fresh) { if (!c.Kernel) return 1; r = 2; }
            return r;
        }

        // Для журнала: чем заняты цепочки процесса, если FPS вдруг ноль.
        public string About(int pid, long now)
        {
            lock (chains)
            {
                string s = "";
                foreach (Chain c in chains.Values)
                    if (c.Pid == pid && c.Times.Count > 0) s += (c.Kernel ? "; ядро " : "; DXGI ") + c.Times.Count + " кадров, пришли " + ((now - c.Seen) / 1e7).ToString("0.0") + " с назад, метка " + ((now - c.Times[c.Times.Count - 1]) / 1e7).ToString("0.0") + " с назад";
                return (s == "" ? "; от процесса " + pid + " кадров нет" : s) + ", странных меток " + Strange;
            }
        }

        // Худшие 1% за последние полминуты; NaN, пока кадров мало.
        public double Low(int pid, long now)
        {
            lock (chains)
            {
                FrameStats s = FrameStats.From(Best(pid, now - 30 * Second, long.MaxValue));
                return s == null || s.Frames < 100 ? double.NaN : s.Low;
            }
        }

        // Длительность последних кадров в миллисекундах, для графика. null, если игра молчит.
        public double[] Recent(int pid, long now, int most)
        {
            lock (chains)
            {
                List<long> t = Best(pid, now - 10 * Second, long.MaxValue);
                if (t == null || Best(pid, now - Fresh, long.MaxValue) == null) return null;
                int n = Math.Min(most, t.Count - 1);
                double[] ms = new double[n];
                for (int i = 0; i < n; i++) ms[i] = (t[t.Count - n + i] - t[t.Count - n + i - 1]) / 1e4;
                return ms;
            }
        }

        public void Record(int pid, long from) { lock (chains) { recordPid = pid; recordFrom = from; } }

        public List<long> Recorded(long to) { lock (chains) return recordPid == 0 ? null : Best(recordPid, recordFrom, to); }
    }

    // Сеанс ETW. Требует прав администратора или группы «Пользователи журналов производительности».
    sealed class FpsMeter : IDisposable
    {
        const string Session = "BlazeButtons-FPS";
        static readonly Guid Dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), DxgKrnl = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");
        const int PresentStart = 42, PresentMpoStart = 55, KernelPresent = 184;

        delegate void EventCallback(IntPtr record);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int StartTrace(out ulong session, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int ControlTrace(ulong session, string name, IntPtr props, uint code);
        [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong session, ref Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ulong OpenTrace(IntPtr logfile);
        [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")] static extern int CloseTrace(ulong handle);

        public readonly FrameLog Frames;
        readonly EventCallback callback;   // держим ссылку, пока Windows зовёт нас
        readonly IntPtr name;
        ulong session, trace = ulong.MaxValue;
        bool complained;

        public FpsMeter(FrameLog log)
        {
            Frames = log;
            callback = OnEvent;
            name = Marshal.StringToHGlobalUni(Session);
            try { Start(); }
            catch { Dispose(); throw; }
        }

        void Start()
        {
            int e = WithProps(delegate(IntPtr p) { return StartTrace(out session, Session, p); });
            if (e == 183)   // остался от прошлого запуска, который завершился аварийно
            {
                Stop();
                e = WithProps(delegate(IntPtr p) { return StartTrace(out session, Session, p); });
            }
            if (e == 5) throw new UserException("FPS виден только после запуска от администратора.");
            if (e != 0) throw new UserException("Windows не дала считать кадры: ", e);
            e = Enable(Dxgi, 0x8000000000000002, PresentStart, PresentMpoStart);
            if (e != 0) throw new UserException("Не включились события DXGI: ", e);
            e = Enable(DxgKrnl, 0x4000000008000001, KernelPresent);
            if (e != 0) Log.Write("FPS", "События DxgKrnl не включились, код " + e + ": игры без DirectX считаться не будут");

            IntPtr f = Zero(448);   // EVENT_TRACE_LOGFILEW, x64
            try
            {
                Marshal.WriteIntPtr(f, 8, name);
                Marshal.WriteInt32(f, 28, 0x100 | 0x10000000);   // REAL_TIME, EVENT_RECORD; время событий в FILETIME
                Marshal.WriteIntPtr(f, 424, Marshal.GetFunctionPointerForDelegate(callback));
                trace = OpenTrace(f);
                if (trace == ulong.MaxValue) throw new UserException("Не открылся поток кадров: ", Marshal.GetLastWin32Error());
            }
            finally { Marshal.FreeHGlobal(f); }
            ulong h = trace;
            Thread t = new Thread(delegate() { int r = ProcessTrace(new ulong[] { h }, 1, IntPtr.Zero, IntPtr.Zero); Log.Write("FPS", "Поток кадров закончился, код " + r); });
            t.IsBackground = true; t.Name = "ETW"; t.Priority = ThreadPriority.AboveNormal;
            t.Start();
        }

        static IntPtr Zero(int size)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, p, size);
            return p;
        }

        // EVENT_TRACE_PROPERTIES, x64: 120 байт и место под имя сеанса.
        static int WithProps(Func<IntPtr, int> call)
        {
            const int size = 120 + 2 * 1024;
            IntPtr p = Zero(size);
            try
            {
                Marshal.WriteInt32(p, 0, size);
                Marshal.WriteInt32(p, 40, 1);          // время по QPC
                Marshal.WriteInt32(p, 44, 0x20000);    // WNODE_FLAG_TRACED_GUID
                Marshal.WriteInt32(p, 48, 64);         // буфер 64 КБ
                Marshal.WriteInt32(p, 52, 32); Marshal.WriteInt32(p, 56, 128);
                Marshal.WriteInt32(p, 64, 0x100);      // EVENT_TRACE_REAL_TIME_MODE
                Marshal.WriteInt32(p, 68, 1);          // отдавать буферы раз в секунду
                Marshal.WriteInt32(p, 116, 120);       // смещение имени сеанса
                return call(p);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        // Фильтр по номерам событий, чтобы Windows не присылала тысячи лишних.
        int Enable(Guid provider, ulong keyword, params int[] ids)
        {
            int size = 4 + 2 * ids.Length;
            IntPtr filter = Zero(size), desc = Zero(16), p = Zero(48);
            try
            {
                Marshal.WriteByte(filter, 0, 1);       // FilterIn
                Marshal.WriteInt16(filter, 2, (short)ids.Length);
                for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(filter, 4 + 2 * i, (short)ids[i]);
                Marshal.WriteInt64(desc, 0, filter.ToInt64());
                Marshal.WriteInt32(desc, 8, size);
                Marshal.WriteInt32(desc, 12, unchecked((int)0x80000200));   // EVENT_FILTER_TYPE_EVENT_ID
                Marshal.WriteInt32(p, 0, 2);           // ENABLE_TRACE_PARAMETERS_VERSION_2
                Marshal.WriteIntPtr(p, 32, desc);
                Marshal.WriteInt32(p, 40, 1);
                return EnableTraceEx2(session, ref provider, 1, 4, keyword, 0, 0, p);
            }
            finally { Marshal.FreeHGlobal(filter); Marshal.FreeHGlobal(desc); Marshal.FreeHGlobal(p); }
        }

        // EVENT_RECORD, x64.
        void OnEvent(IntPtr r)
        {
            try
            {
                int id = (ushort)Marshal.ReadInt16(r, 40), pid = Marshal.ReadInt32(r, 12);
                long time = Marshal.ReadInt64(r, 16);
                if (id == KernelPresent) { Frames.Add(pid, 0, true, time, DateTime.UtcNow.ToFileTimeUtc()); return; }
                if (id != PresentStart && id != PresentMpoStart) return;
                IntPtr data = Marshal.ReadIntPtr(r, 96);
                if ((ushort)Marshal.ReadInt16(r, 86) < 12 || data == IntPtr.Zero) return;
                if ((Marshal.ReadInt32(data, 8) & 1) != 0) return;   // DXGI_PRESENT_TEST: кадр не выводится
                Frames.Add(pid, Marshal.ReadInt64(data, 0), false, time, DateTime.UtcNow.ToFileTimeUtc());
            }
            catch (Exception e) { if (!complained) { complained = true; Log.Write("ОШИБКА", "FPS: " + e); } }
        }

        void Stop() { WithProps(delegate(IntPtr p) { return ControlTrace(0, Session, p, 1); }); }

        public void Dispose()
        {
            if (trace != ulong.MaxValue) { CloseTrace(trace); trace = ulong.MaxValue; }
            if (session != 0) { Stop(); session = 0; }
            // Имя не освобождаем: поток ETW может ещё дорабатывать, а это несколько десятков байт.
        }
    }
}
