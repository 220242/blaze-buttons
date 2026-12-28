// Источники сигналов: клавиатурный перехват, Raw Input (HID) и события WMI.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace BlazeButtons
{
    sealed class InputHub : IDisposable
    {
        readonly object gate = new object();
        readonly ChordEngine chords = new ChordEngine();
        readonly HidEngine hids = new HidEngine();
        readonly ComboEngine combo = new ComboEngine();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Action<ButtonBinding> fire;
        volatile ButtonBinding[] bindings = new ButtonBinding[0];
        Learner learner;
        KeyboardHook hook;
        RawWindow raw;
        readonly List<ManagementEventWatcher> watchers = new List<ManagementEventWatcher>();

        public event Action<bool> PadChanged;   // true = мышь; приходит в потоке окна
        readonly PadMode pad = new PadMode();
        public event Action<int> ModeChanged;   // приходит из потока WMI

        public InputHub(Action<ButtonBinding> fire) { this.fire = fire; }

        ButtonBinding Find(string id) { foreach (ButtonBinding b in bindings) if (b.Id == id) return b; return null; }

        bool ComboOn()
        {
            ButtonBinding c = Find("combo"), m = Find("more"), k = Find("keyboard");
            return c != null && c.Action.Type != "none" && m != null && m.Trigger != null && k != null && k.Trigger != null;
        }

        // Без отпускания удержание не отличить, а его видно только у кнопок контроллера.
        bool HoldOn()
        {
            ButtonBinding h = Find("morehold"), m = Find("more");
            return h != null && h.Action.Type != "none" && m != null && m.Trigger != null && m.Trigger.Type == "hid";
        }

        // «Три точки» и «Клавиатура» проходят через ComboEngine, если назначено сочетание или удержание. Остальные срабатывают сразу.
        void Emit(ButtonBinding b)
        {
            bool dots = b.Id == "more", both = ComboOn(), hold = HoldOn();
            if (!(dots && (both || hold)) && !(b.Id == "keyboard" && both)) { fire(b); return; }
            string id;
            lock (gate)
            {
                long now = clock.ElapsedMilliseconds;
                combo.Combo = both; combo.Hold = hold;
                id = dots ? combo.Dots(true, now) : combo.Keyboard(now);
                // Отпускание видно только у кнопок контроллера.
                if (dots && b.Trigger.Type != "hid") combo.Dots(false, now);
            }
            Log.Write("СОЧЕТАНИЕ", b.Name + (id == null ? ": жду продолжения" : id == "combo" ? ": вместе" : ""));
            FireId(id);
            Later(ComboEngine.WaitMs + 20);
            if (dots && hold) Later(ComboEngine.HoldMs + 20);
        }

        void FireId(string id)
        {
            ButtonBinding b = id == null ? null : Find(id);
            if (b != null) fire(b);
        }

        void Later(int ms)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(ms);
                string id;
                lock (gate) id = combo.Tick(clock.ElapsedMilliseconds);
                if (id == "morehold") Log.Write("СОЧЕТАНИЕ", "Три точки: удержание");
                FireId(id);
            });
        }

        public void SetBindings(IEnumerable<ButtonBinding> b) { bindings = new List<ButtonBinding>(b).ToArray(); }

        public void Start()
        {
            hook = new KeyboardHook(this);
            // Без HID программа всё равно полезна, поэтому его сбой не останавливает запуск.
            try { raw = new RawWindow(this); }
            catch (Exception e) { Log.Write("ОШИБКА", "Raw Input не запущен: " + e); }
            ThreadPool.QueueUserWorkItem(delegate { StartWmi(); });
            Thread guide = new Thread(WatchGuide);
            guide.IsBackground = true;
            guide.Start();
        }

        void OnGuide(long now)
        {
            List<ButtonBinding> hit = new List<ButtonBinding>();
            lock (gate)
            {
                if (learner != null) learner.OnGuide(now);
                else foreach (ButtonBinding b in bindings) if (b.Trigger != null && b.Trigger.Type == "guide") hit.Add(b);
            }
            foreach (ButtonBinding b in hit) fire(b);
        }

        void WatchGuide()
        {
            bool was = false;
            long since = 0;
            try
            {
                while (true)
                {
                    bool now = Native.GuidePressed();
                    if (now != was)
                    {
                        long t = clock.ElapsedMilliseconds;
                        Log.Write("XBOX", now ? "кнопка Xbox нажата" : "кнопка Xbox отпущена через " + (t - since) + " мс");
                        since = t;
                        was = now;
                        if (now) OnGuide(t);
                    }
                    Thread.Sleep(30);
                }
            }
            catch (Exception e) { Log.Write("ОШИБКА", "Кнопка Xbox не отслеживается: " + e.Message); }
        }

        public void BeginLearn() { lock (gate) learner = new Learner(clock.ElapsedMilliseconds, 1500); }
        public void EndLearn() { lock (gate) learner = null; }
        public bool LearnReady() { lock (gate) return learner != null && learner.Capturing(clock.ElapsedMilliseconds); }
        public Trigger LearnResult() { lock (gate) return learner == null ? null : learner.Result(clock.ElapsedMilliseconds); }

        long lastHookKey, rawWinAt = -10000;
        int rawKey;
        long rawGap;

        // Иногда Raw Input видит нажатие, а перехват нет. Тогда действие запускаем отсюда,
        // хотя само Win+D Windows уже выполнила. Вызывается в потоке окна.
        void OnRawKey(int vk, bool down, string device)
        {
            long now = clock.ElapsedMilliseconds;
            if (vk != 0x5B)
            {
                // Нажатие буквы Windows иногда не показывает, поэтому подходит и отпускание.
                if (rawKey == 0 && Keys2.ModOf(vk) == Mods.None && now - rawWinAt < 150) { rawKey = vk; rawGap = now - rawWinAt; }
                return;
            }
            if (!down) return;
            rawWinAt = now;
            rawKey = 0;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 150;
            t.Tick += delegate
            {
                t.Dispose();
                if (clock.ElapsedMilliseconds - Interlocked.Read(ref lastHookKey) < 400) return;
                ButtonBinding hit = null;
                lock (gate)
                    if (learner == null) hit = ChordEngine.FindMissed(rawKey, rawGap, bindings);
                Log.Write("ПРОПУСК", "Перехват не получил Win от " + device + ", активная программа: " + Native.ForegroundProcess()
                    + ", клавиша " + (rawKey == 0 ? "нет" : Keys2.Name(rawKey)) + " через " + rawGap + " мс"
                    + (hit != null ? ", запускаю действие по запасному пути" : ""));
                rawKey = 0;
                hook.Reinstall();
                if (hit != null) fire(hit);
            };
            t.Start();
        }

        public Func<int, bool, long, bool> Capture;   // модуль забирает клавиши себе, например для записи макроса

        public int[] HeldModKeys() { lock (gate) return chords.HeldModKeys(); }

        // Возвращает true, если нажатие нужно скрыть от Windows.
        bool OnKey(int vk, int scan, bool down, uint flags)
        {
            KeyDecision d;
            bool learning;
            Interlocked.Exchange(ref lastHookKey, clock.ElapsedMilliseconds);
            Func<int, bool, long, bool> take = Capture;
            if (take != null && take(vk, down, clock.ElapsedMilliseconds)) return true;
            lock (gate)
            {
                long now = clock.ElapsedMilliseconds;
                learning = learner != null;
                d = chords.OnKey(vk, down, now, learning ? new ButtonBinding[0] : bindings);
                if (learning && down) learner.OnKey(d.Held, vk, d.GapMs, now);
            }
            if (Log.Debug)
            {
                bool safe = Keys2.SafeToLog(d.Held, vk);
                Log.Write("КЛАВИША", (safe ? Keys2.Chord(Keys2.ModOf(vk) != Mods.None ? Mods.None : d.Held, vk)
                        + " vk=" + vk.ToString("X2") + " scan=" + scan.ToString("X2") : "обычная клавиша (скрыта)")
                    + (down ? " нажата" : " отпущена") + " flags=" + flags.ToString("X")
                    + (d.Held != Mods.None && down ? " пауза=" + d.GapMs + "мс" : "") + (d.Swallow ? " ПЕРЕХВАЧЕНА" : ""));
            }
            if (d.Fire != null)
            {
                // Пустая клавиша не даёт меню «Пуск» открыться после отпускания Win.
                if ((d.Held & (Mods.Win | Mods.Alt)) != 0) Native.Send(Native.Key(0xE8, false), Native.Key(0xE8, true));
                fire(d.Fire);
            }
            return d.Swallow;
        }

        void OnReport(string device, bool learnable, byte[] report)
        {
            if (pad.OnReport(device, report, clock.ElapsedMilliseconds))
            {
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 300;
                t.Tick += delegate
                {
                    t.Dispose();
                    Log.Write("СТИКИ", (pad.Mouse ? "мышь" : "геймпад") + ", байты режима:" + pad.TakeTrace());
                    if (PadChanged != null) PadChanged(pad.Mouse);
                };
                t.Start();
            }
            List<ButtonBinding> hit;
            bool released;
            string after = null;
            lock (gate)
            {
                long now = clock.ElapsedMilliseconds;
                if (learner != null)
                {
                    if (learnable) learner.OnReport(device, report, now);
                    return;
                }
                bool was = hids.Pressed("more");
                hit = hids.OnReport(device, report, bindings);
                released = was && !hids.Pressed("more");
                if (released) after = combo.Dots(false, now);
            }
            foreach (ButtonBinding b in hit) Emit(b);
            if (!released || !(ComboOn() || HoldOn())) return;
            FireId(after);
            Later(ComboEngine.WaitMs + 20);
        }

        void StartWmi()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\CIMV2",
                    "SELECT Name, DeviceID, Status FROM Win32_PnPEntity WHERE Name LIKE '%Acer%' OR DeviceID LIKE 'HID\\\\%' OR DeviceID LIKE 'ACPI\\\\ACR%' OR DeviceID LIKE 'ACPI\\\\PNP0C14%'"))
                    foreach (ManagementBaseObject o in s.Get())
                        Log.Write("УСТР-ВО", o["Name"] + " | " + o["DeviceID"] + " | " + o["Status"]);
            }
            catch (Exception e) { Log.Write("ОШИБКА", "Список устройств: " + e.Message); }

            List<string> all = new List<string>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM meta_class WHERE __this ISA 'WMIEvent'"))
                    foreach (ManagementBaseObject o in s.Get()) all.Add(o.ClassPath.ClassName);
            }
            catch (Exception e) { Log.Write("WMI", "Список событий недоступен: " + e.Message); }
            Log.Write("WMI", "Классы событий: " + string.Join(", ", all.ToArray()));
            DescribeAcer();
            foreach (string cls in all)
            {
                if (!Regex.IsMatch(cls, "Acer|APGe|Gaming|Hot_?Key|Handheld|WMID|^IP3", RegexOptions.IgnoreCase)) continue;
                string name = cls;
                ManagementEventWatcher w = new ManagementEventWatcher("root\\WMI", "SELECT * FROM " + name);
                w.EventArrived += delegate(object o, EventArrivedEventArgs a) { OnWmi(name, a.NewEvent); };
                try
                {
                    w.Start();
                    lock (watchers) watchers.Add(w);
                    Log.Write("WMI", "Слушаю " + name);
                }
                catch (Exception e)
                {
                    w.Dispose();
                    Log.Write("WMI", name + " недоступен: " + e.Message + " (нужен запуск от администратора)");
                }
            }
        }

        // Только имена классов, полей и методов: методы не вызываем, их действие неизвестно.
        static void DescribeAcer()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM meta_class"))
                    foreach (ManagementBaseObject o in s.Get())
                    {
                        ManagementClass c = o as ManagementClass;
                        if (c == null || !Regex.IsMatch(c.ClassPath.ClassName, "^IP3|Acer|RWEC", RegexOptions.IgnoreCase)) continue;
                        StringBuilder t = new StringBuilder(c.ClassPath.ClassName + ": поля");
                        foreach (PropertyData p in c.Properties) t.Append(' ').Append(p.Name);
                        t.Append("; методы");
                        foreach (MethodData m in c.Methods) t.Append(' ').Append(m.Name);
                        Log.Write("WMI", t.ToString());
                    }
            }
            catch (Exception e) { Log.Write("WMI", "Классы Acer не прочитаны: " + e.Message); }
        }

        void OnWmi(string cls, ManagementBaseObject ev)
        {
            Dictionary<string, string> props = new Dictionary<string, string>();
            StringBuilder text = new StringBuilder();
            foreach (PropertyData p in ev.Properties)
            {
                if (p.Name == "SECURITY_DESCRIPTOR" || p.Name == "TIME_CREATED" || p.Name == "InstanceName" || p.Name == "Active") continue;
                byte[] bytes = p.Value as byte[];
                string v = bytes != null ? BitConverter.ToString(bytes) : Convert.ToString(p.Value);
                props[p.Name] = v;
                text.Append(' ').Append(p.Name).Append('=').Append(v);
            }
            Log.Dbg("WMI", cls + text);
            int mode = PerfMode.FromEvent(cls, props);
            Action<int> changed = ModeChanged;
            if (mode != 0 && changed != null) changed(mode);
            List<ButtonBinding> hit = new List<ButtonBinding>();
            lock (gate)
            {
                if (learner != null) learner.OnWmi(cls, props, clock.ElapsedMilliseconds);
                else foreach (ButtonBinding b in bindings) if (WmiMatch.Matches(b.Trigger, cls, props)) hit.Add(b);
            }
            foreach (ButtonBinding b in hit) Emit(b);
        }

        public void Dispose()
        {
            if (hook != null) hook.Dispose();
            if (raw != null) raw.DestroyHandle();
            lock (watchers) foreach (ManagementEventWatcher w in watchers) try { w.Stop(); w.Dispose(); } catch (Exception) { }
        }

        sealed class KeyboardHook : IDisposable
        {
            readonly InputHub hub;
            readonly Native.HookProc proc;    // ссылка держит делегат живым
            readonly Thread thread;
            ApplicationContext ctx;
            IntPtr handle;
            volatile bool reinstall;

            public void Reinstall() { reinstall = true; }

            public KeyboardHook(InputHub hub)
            {
                this.hub = hub;
                proc = Callback;
                thread = new Thread(Run);
                thread.IsBackground = true;
                thread.Priority = ThreadPriority.Highest;
                thread.Start();
            }

            void Run()
            {
                ctx = new ApplicationContext();
                Install();
                // Windows молча снимает перехват, если он однажды ответил медленно, поэтому обновляем его.
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 500;
                int ticks = 0;
                t.Tick += delegate
                {
                    if (++ticks < 120 && !reinstall) return;
                    ticks = 0; reinstall = false;
                    Native.UnhookWindowsHookEx(handle);
                    Install();
                };
                t.Start();
                Application.Run(ctx);
                t.Dispose();
                Native.UnhookWindowsHookEx(handle);
            }

            void Install()
            {
                IntPtr old = handle;
                handle = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
                if (handle == IntPtr.Zero) Log.Write("ОШИБКА", "Перехват клавиш не включился, код " + Marshal.GetLastWin32Error());
                else if (old == IntPtr.Zero) Log.Write("СТАРТ", "Перехват клавиш включён");
            }

            IntPtr Callback(int code, IntPtr w, IntPtr l)
            {
                if (code == 0)
                {
                    try
                    {
                        Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(Native.KBDLLHOOKSTRUCT));
                        int msg = w.ToInt32();
                        if (k.dwExtraInfo != Native.Magic
                            && hub.OnKey((int)k.vkCode, (int)k.scanCode, msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN, k.flags))
                            return new IntPtr(1);
                    }
                    catch (Exception e) { Log.Write("ОШИБКА", "Перехват: " + e); }
                }
                return Native.CallNextHookEx(handle, code, w, l);
            }

            public void Dispose() { if (ctx != null) ctx.ExitThread(); thread.Join(1000); }
        }

        sealed class RawWindow : NativeWindow
        {
            class Dev
            {
                public string Name; public uint Type; public int Page, Usage;
                public byte[] Prev; public long Count, LogWindow; public int Logged;
            }
            readonly InputHub hub;
            readonly Dictionary<IntPtr, Dev> devs = new Dictionary<IntPtr, Dev>();
            readonly HashSet<int> registered = new HashSet<int>();
            bool rawWin;
            static readonly uint HeaderSize = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER));

            public RawWindow(InputHub hub)
            {
                this.hub = hub;
                CreateHandle(new CreateParams());
                Scan();
            }

            void Scan()
            {
                uint size = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICELIST)), n = 0;
                Native.GetRawInputDeviceList(null, ref n, size);
                n += 8;
                Native.RAWINPUTDEVICELIST[] list = new Native.RAWINPUTDEVICELIST[n];
                uint got = Native.GetRawInputDeviceList(list, ref n, size);
                if (got == uint.MaxValue) { Log.Write("ОШИБКА", "Список HID, код " + Marshal.GetLastWin32Error()); return; }
                for (int i = 0; i < got; i++) Add(list[i].hDevice);
            }

            Dev Add(IntPtr h)
            {
                Dev d;
                if (devs.TryGetValue(h, out d)) return d;
                d = new Dev();
                uint chars = 0;
                Native.GetRawInputDeviceInfo(h, Native.RIDI_DEVICENAME, null, ref chars);
                StringBuilder sb = new StringBuilder((int)chars + 1);
                Native.GetRawInputDeviceInfo(h, Native.RIDI_DEVICENAME, sb, ref chars);
                byte[] info = new byte[32];
                BitConverter.GetBytes(32).CopyTo(info, 0);
                uint len = 32;
                Native.GetRawInputDeviceInfoBytes(h, Native.RIDI_DEVICEINFO, info, ref len);
                d.Type = BitConverter.ToUInt32(info, 4);
                if (d.Type == 2) { d.Page = BitConverter.ToUInt16(info, 20); d.Usage = BitConverter.ToUInt16(info, 22); }
                else { d.Page = 1; d.Usage = d.Type == 1 ? 6 : 2; }
                d.Name = DeviceNames.Short(sb.ToString()) + "|" + d.Page.ToString("X4") + ":" + d.Usage.ToString("X4");
                devs[h] = d;
                // Не слушаем мышь, сенсорный экран и ключи безопасности.
                bool skip = d.Type == 0 || d.Page == 0x0D || d.Page == 0xF1D0;
                Log.Write("HID", d.Name + (skip ? " (пропущено)" : ""));
                if (!skip && registered.Add(d.Page << 16 | d.Usage))
                {
                    Native.RAWINPUTDEVICE r = new Native.RAWINPUTDEVICE();
                    r.usUsagePage = (ushort)d.Page; r.usUsage = (ushort)d.Usage;
                    r.dwFlags = Native.RIDEV_INPUTSINK | Native.RIDEV_DEVNOTIFY; r.hwndTarget = Handle;
                    if (!Native.RegisterRawInputDevices(new Native.RAWINPUTDEVICE[] { r }, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE))))
                        Log.Write("ОШИБКА", "Не удалось слушать " + d.Name + ", код " + Marshal.GetLastWin32Error());
                }
                return d;
            }

            protected override void WndProc(ref Message m)
            {
                try
                {
                    if (m.Msg == Native.WM_INPUT) Read(m.LParam);
                    else if (m.Msg == Native.WM_INPUT_DEVICE_CHANGE)
                    {
                        if (m.WParam.ToInt64() == 2) devs.Remove(m.LParam); else Add(m.LParam);
                    }
                }
                catch (Exception e) { Log.Write("ОШИБКА", "Raw Input: " + e); }
                base.WndProc(ref m);
            }

            void Read(IntPtr h)
            {
                uint size = 0;
                Native.GetRawInputData(h, Native.RID_INPUT, null, ref size, HeaderSize);
                if (size < HeaderSize) return;
                byte[] b = new byte[size];
                if (Native.GetRawInputData(h, Native.RID_INPUT, b, ref size, HeaderSize) != b.Length) return;
                IntPtr dev = new IntPtr(BitConverter.ToInt64(b, 8));
                Dev d;
                if (!devs.TryGetValue(dev, out d))
                {
                    if (dev == IntPtr.Zero) return;
                    d = Add(dev);
                }
                int at = (int)HeaderSize;
                if (d.Type == 1)
                {
                    // Имя устройства помогает отличить кнопки консоли от внешней клавиатуры.
                    int vk = BitConverter.ToUInt16(b, at + 6);
                    bool down = (b[at + 2] & 1) == 0;
                    if (vk == 0x5B) rawWin = down;
                    if (Log.Debug && Keys2.SafeToLog(rawWin ? Mods.Win : Mods.None, vk))
                        Log.Write("ИСТОЧНИК", "vk=" + vk.ToString("X2") + (down ? " нажата" : " отпущена") + " от " + d.Name);
                    hub.OnRawKey(vk, down, d.Name);
                    return;
                }
                if (d.Type != 2) return;
                int one = BitConverter.ToInt32(b, at), count = BitConverter.ToInt32(b, at + 4);
                bool gamepad = d.Page == 1 && (d.Usage == 4 || d.Usage == 5);
                for (int i = 0; i < count; i++)
                {
                    if (one <= 0 || at + 8 + one * (i + 1) > b.Length) break;
                    byte[] r = new byte[one];
                    Buffer.BlockCopy(b, at + 8 + one * i, r, 0, one);
                    if (Log.Debug) LogReport(d, r);
                    hub.OnReport(d.Name, !gamepad, r);
                }
            }

            // Датчики шлют сотни сообщений в секунду, поэтому пишем только изменения, не чаще 20 в секунду.
            void LogReport(Dev d, byte[] r)
            {
                d.Count++;
                long sec = hub.clock.ElapsedMilliseconds / 1000;
                if (sec != d.LogWindow) { d.LogWindow = sec; d.Logged = 0; }
                bool same = d.Prev != null && d.Prev.Length == r.Length;
                for (int i = 0; same && i < r.Length; i++) same = d.Prev[i] == r[i];
                d.Prev = r;
                if (same || d.Logged++ >= 20) return;
                Log.Write("HID", d.Name + " #" + d.Count + " " + BitConverter.ToString(r));
            }
        }
    }
}
