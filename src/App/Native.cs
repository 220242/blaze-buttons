using System;
using System.Runtime.InteropServices;
using System.Text;

namespace BlazeButtons
{
    static class Native
    {
        public const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
        public const int WM_INPUT = 0xFF, WM_INPUT_DEVICE_CHANGE = 0xFE;
        public const uint RID_INPUT = 0x10000003, RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000b;
        public const uint RIDEV_INPUTSINK = 0x100, RIDEV_DEVNOTIFY = 0x2000;
        public static readonly IntPtr Magic = new IntPtr(0x424C5A42);   // метка своих нажатий

        public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICELIST { public IntPtr hDevice; public uint dwType; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice, wParam; }

        // Сборка только под x64, поэтому смещение объединения равно 8.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        public struct INPUT
        {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public ushort wVk;
            [FieldOffset(10)] public ushort wScan;
            [FieldOffset(12)] public uint dwFlags;
            [FieldOffset(16)] public uint time;
            [FieldOffset(24)] public IntPtr dwExtraInfo;
            // мышь (type = 0) раскладывает те же байты иначе
            [FieldOffset(8)] public int mouseX;
            [FieldOffset(12)] public int mouseY;
            [FieldOffset(16)] public int mouseData;
            [FieldOffset(20)] public uint mouseFlags;
            [FieldOffset(32)] public IntPtr mouseExtra;
        }

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll", SetLastError = true)] public static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, StringBuilder data, ref uint size);
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "GetRawInputDeviceInfoW")] public static extern uint GetRawInputDeviceInfoBytes(IntPtr dev, uint cmd, byte[] data, ref uint size);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devs, uint count, uint size);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] data, ref uint size, uint headerSize);

        // Функция № 100 не описана Microsoft, но только она сообщает о кнопке Xbox (бит 0x0400).
        [DllImport("xinput1_4.dll", EntryPoint = "#100")] static extern int XInputGetStateEx(int user, byte[] state);

        public static bool GuidePressed()
        {
            byte[] s = new byte[32];   // XINPUT_STATE: номер пакета, затем кнопки со смещением 4
            for (int i = 0; i < 4; i++)
                if (XInputGetStateEx(i, s) == 0 && (BitConverter.ToUInt16(s, 4) & 0x0400) != 0) return true;
            return false;
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        // NOSIZE, NOMOVE, NOACTIVATE
        public static void KeepOnTop(IntPtr h) { SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); }

        // Секунды Unix, когда запустилась Windows.
        public static long BootTime()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds - (long)(GetTickCount64() / 1000);
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc f, IntPtr l);

        public static string ProcessName(int pid)
        {
            try { using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(pid)) return p.ProcessName; }
            catch (Exception) { return "?"; }
        }

        static uint lastPid, lastReal;
        static IntPtr lastWindow;

        // Процесс активного окна. Окна приложений из Store принадлежат ApplicationFrameHost, сама игра лежит внутри.
        public static int ForegroundGame()
        {
            IntPtr h = GetForegroundWindow();
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (h == lastWindow && pid == lastPid) return (int)lastReal;
            uint real = pid;
            if (pid != 0 && ProcessName((int)pid) == "ApplicationFrameHost")
            {
                EnumChildWindows(h, delegate(IntPtr c, IntPtr l) { uint p; GetWindowThreadProcessId(c, out p); if (p == pid) return true; real = p; return false; }, IntPtr.Zero);
                if (real == pid) return 0;   // содержимое окна ещё не появилось
            }
            lastWindow = h; lastPid = pid; lastReal = real;
            return (int)real;
        }

        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, [Out] int[] rect);

        // Активное окно занимает весь экран вместе с панелью задач: так выглядит игра, а не браузер.
        public static bool ForegroundFills()
        {
            int[] r = new int[4];
            System.Drawing.Rectangle s = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            return GetWindowRect(GetForegroundWindow(), r) && r[0] <= s.Left && r[1] <= s.Top && r[2] >= s.Right && r[3] >= s.Bottom;
        }

        public static string ForegroundProcess()
        {
            uint pid;
            GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            try { using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById((int)pid)) return p.ProcessName; }
            catch (Exception e) { return "неизвестна (" + e.Message + ")"; }
        }

        public static INPUT Key(int vk, bool up)
        {
            INPUT i = new INPUT();
            i.type = 1;
            i.wVk = (ushort)vk;
            i.wScan = (ushort)MapVirtualKey((uint)vk, 0);
            bool ext = (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x5B || vk == 0x5C || vk == 0x5D
                || vk == 0x2C || vk == 0xA3 || vk == 0xA5 || (vk >= 0xAD && vk <= 0xB7);
            i.dwFlags = (up ? 2u : 0u) | (ext ? 1u : 0u);
            i.dwExtraInfo = Magic;
            return i;
        }

        // Буква напрямую, без раскладки.
        public static INPUT Letter(char c, bool up)
        {
            INPUT i = new INPUT();
            i.type = 1; i.wScan = c; i.dwFlags = up ? 6u : 4u; i.dwExtraInfo = Magic;
            return i;
        }

        public static INPUT Mouse(string button, bool up)
        {
            INPUT i = new INPUT();
            uint down = button == "right" ? 8u : button == "middle" ? 0x20u : 2u;
            i.mouseFlags = up ? down * 2 : down; i.mouseExtra = Magic;
            return i;
        }

        // Координаты основного экрана. Через ввод, а не SetCursorPos: так движение видят и игры.
        public static INPUT Move(int x, int y)
        {
            System.Drawing.Size s = System.Windows.Forms.Screen.PrimaryScreen.Bounds.Size;
            INPUT i = new INPUT();
            i.mouseX = Normal(x, s.Width); i.mouseY = Normal(y, s.Height);
            i.mouseFlags = 0x8001; i.mouseExtra = Magic;   // MOVE, ABSOLUTE
            return i;
        }

        public static int Normal(int v, int size) { return (int)(((long)v * 65536 + size / 2) / size); }

        public static INPUT Wheel(int steps)
        {
            INPUT i = new INPUT();
            i.mouseFlags = 0x800; i.mouseData = 120 * steps; i.mouseExtra = Magic;
            return i;
        }

        public static void Send(params INPUT[] keys)
        {
            uint n = SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(INPUT)));
            if (n != keys.Length) Log.Write("ОШИБКА", "SendInput отправил " + n + " из " + keys.Length + ", код " + Marshal.GetLastWin32Error());
        }
    }

    [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITipInvocation { void Toggle(IntPtr hwnd); }

    // Нажатия от имени человека. Своё нажатие программа не принимает за кнопку консоли.
    public static class Send
    {
        public static void Key(int vk, bool up) { Native.Send(Native.Key(vk, up)); }
        public static void Letter(char c) { Native.Send(Native.Letter(c, false), Native.Letter(c, true)); }
        public static void Mouse(string button, bool up) { Native.Send(Native.Mouse(button, up)); }   // left, right, middle
        public static void Move(int x, int y) { Native.Send(Native.Move(x, y)); }
        public static void Wheel(int steps) { Native.Send(Native.Wheel(steps)); }                     // больше нуля: вверх
        public static void Launch(string target) { Actions.Launch(target); }                          // программа, файл или ссылка
    }

    // Что сейчас на основном экране.
    public static class Shot
    {
        public static System.Drawing.Bitmap Take(System.Drawing.Rectangle r)
        {
            System.Drawing.Bitmap b = new System.Drawing.Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(r.Location, System.Drawing.Point.Empty, r.Size, System.Drawing.CopyPixelOperation.SourceCopy);
            return b;
        }

        // Цвета построчно, красный в младшем байте. null, если место за краем экрана.
        public static int[] Colors(int x, int y, int w, int h)
        {
            System.Drawing.Rectangle r = new System.Drawing.Rectangle(x, y, w, h), all = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            if (w <= 0 || h <= 0 || !all.Contains(r)) return null;
            using (System.Drawing.Bitmap b = Take(r))
            {
                System.Drawing.Imaging.BitmapData d = b.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                int[] c = new int[w * h];
                try { for (int j = 0; j < h; j++) Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)j * d.Stride), c, j * w, w); }
                finally { b.UnlockBits(d); }
                for (int i = 0; i < c.Length; i++) c[i] = (c[i] & 0xFF) << 16 | c[i] & 0xFF00 | c[i] >> 16 & 0xFF;
                return c;
            }
        }
    }

    // Питание от сети. Заменяется при проверке без Windows.
    public static class Charger
    {
        public static Func<bool> On = delegate { return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online; };
    }
}
