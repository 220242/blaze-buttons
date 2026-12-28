// Железо ноутбука ASUS: команды BIOS через фирменный драйвер, подсветка по USB, питание Windows.
// Номера команд взяты из открытых описаний (драйвер asus-wmi в Linux, G-Helper) и проверены чтением на G531GT.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace BlazeButtons.Rog
{
    // Всё, что модуль меняет в ноутбуке. Заменяется в проверках. Вызывается из одного рабочего потока.
    public interface ILaptop
    {
        string Open();                                 // пусто, если драйвер ASUS отвечает, иначе почему нет
        int Read(uint id);                             // -1: BIOS такой команды не знает
        bool Write(uint id, params byte[] data);       // true: BIOS принял
        void Light(byte[][] output, byte[] feature);   // UserException, если подсветка не нашлась
        int[] Boost();                                 // Turbo Boost от сети и от батареи, null: не читается
        void SetBoost(int ac, int dc);
        void WindowsMode(int mode);
    }

    static class Bios
    {
        public const uint Mode = 0x00120075, Limit = 0x00120057, CpuFan = 0x00110013, GpuFan = 0x00110014,
            CpuRange = 0x00110022, GpuRange = 0x00110023, CpuTemp = 0x00120094;

        // Ответ на чтение: в старшей половине признак, что команда есть, в младшей значение.
        public static int Decode(int raw) { return (raw & 0x10000) == 0 ? -1 : raw & 0xFFFF; }

        public static byte[] Request(string method, uint id, byte[] data)
        {
            byte[] b = new byte[12 + data.Length];
            for (int i = 0; i < 4; i++) b[i] = (byte)method[i];
            BitConverter.GetBytes(4 + data.Length).CopyTo(b, 4);
            BitConverter.GetBytes(id).CopyTo(b, 8);
            data.CopyTo(b, 12);
            return b;
        }
    }

    sealed class Laptop : ILaptop
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr h, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int got, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(IntPtr h, byte[] data, int size, out int written, IntPtr overlapped);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        static readonly IntPtr Bad = new IntPtr(-1);
        const uint ReadWrite = 0xC0000000;
        IntPtr driver = Bad;

        static IntPtr Connect(string path) { return CreateFileW(path, ReadWrite, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero); }

        public string Open()
        {
            if (driver != Bad) return "";
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return "нужна Windows";
            driver = Connect(@"\\.\ATKACPI");
            return driver != Bad ? "" : "драйвер ASUS System Control Interface не найден, код " + Marshal.GetLastWin32Error();
        }

        byte[] Call(string method, uint id, byte[] data)
        {
            byte[] q = Bios.Request(method, id, data), a = new byte[16];
            int got;
            return driver != Bad && DeviceIoControl(driver, 0x0022240C, q, q.Length, a, a.Length, out got, IntPtr.Zero) ? a : null;
        }

        public int Read(uint id) { byte[] a = Call("DSTS", id, new byte[4]); return a == null ? -1 : Bios.Decode(BitConverter.ToInt32(a, 0)); }
        public bool Write(uint id, params byte[] data) { byte[] a = Call("DEVS", id, data); return a != null && BitConverter.ToInt32(a, 0) == 1; }

        // ---- Подсветка ----

        [StructLayout(LayoutKind.Sequential)] struct Interface { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(IntPtr h, byte[] data, int size);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr data);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);
        [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, [Out] byte[] caps, ref ushort count, IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetButtonCaps(int type, [Out] byte[] caps, ref ushort count, IntPtr data);
        [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(ref Guid cls, IntPtr filter, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid cls, int index, ref Interface item);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref Interface item, byte[] detail, int size, out int need, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        class Board { public string Path; public int Output, Feature; public List<byte> Reports = new List<byte>(); }
        List<Board> boards;

        // Клавиатура ноутбука видна как несколько устройств. Нужны те, что понимают отчёты подсветки 5A и 5D.
        static List<Board> Find()
        {
            List<Board> found = new List<Board>();
            Guid hid;
            HidD_GetHidGuid(out hid);
            IntPtr set = SetupDiGetClassDevsW(ref hid, IntPtr.Zero, IntPtr.Zero, 0x12);   // только подключённые
            if (set == Bad) return found;
            try
            {
                Interface item = new Interface();
                item.Size = Marshal.SizeOf(typeof(Interface));
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref item); i++)
                {
                    int need;
                    SetupDiGetDeviceInterfaceDetailW(set, ref item, null, 0, out need, IntPtr.Zero);
                    if (need <= 4) continue;
                    byte[] detail = new byte[need];
                    detail[0] = 8;   // размер заголовка в 64-битной Windows
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref item, detail, need, out need, IntPtr.Zero)) continue;
                    string path = System.Text.Encoding.Unicode.GetString(detail, 4, detail.Length - 4).TrimEnd('\0');
                    // 1866: клавиатура G531GT. Мыши и другая периферия ASUS сюда не попадают.
                    if (path.IndexOf("vid_0b05&pid_1866", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Board b = Look(path);
                    if (b != null) found.Add(b);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return found;
        }

        static Board Look(string path)
        {
            IntPtr h = Connect(path), data;
            if (h == Bad) return null;   // саму клавиатуру Windows держит за собой
            try
            {
                if (!HidD_GetPreparsedData(h, out data)) return null;
                try
                {
                    const int Ok = 0x00110000, Feature = 2, One = 72;   // One: размер записи HIDP_VALUE_CAPS и HIDP_BUTTON_CAPS
                    ushort[] caps = new ushort[32];
                    if (HidP_GetCaps(data, caps) != Ok || caps[4] == 0) return null;
                    Board b = new Board();
                    b.Path = path; b.Output = caps[3]; b.Feature = caps[4];
                    for (int kind = 0; kind < 2; kind++)
                    {
                        ushort n = caps[29 + kind];
                        if (n == 0) continue;
                        byte[] all = new byte[n * One];
                        int r = kind == 0 ? HidP_GetButtonCaps(Feature, all, ref n, data) : HidP_GetValueCaps(Feature, all, ref n, data);
                        for (int i = 0; r == Ok && i < n; i++) b.Reports.Add(all[i * One + 2]);
                    }
                    return b;
                }
                finally { HidD_FreePreparsedData(data); }
            }
            finally { CloseHandle(h); }
        }

        static byte[] Pad(byte[] data, int size) { byte[] b = new byte[Math.Max(size, data.Length)]; data.CopyTo(b, 0); return b; }

        static bool Send(Board b, IntPtr h, byte[] data, bool feature)
        {
            int n;
            if (!feature && b.Output > 0 && WriteFile(h, Pad(data, b.Output), Math.Max(b.Output, data.Length), out n, IntPtr.Zero)) return true;
            return HidD_SetFeature(h, Pad(data, b.Feature), Math.Max(b.Feature, data.Length));
        }

        public void Light(byte[][] output, byte[] feature)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) throw new UserException("нужна Windows");
            if (boards == null || boards.Count == 0) boards = Find();
            bool any = false;
            int error = 0;
            foreach (Board b in boards)
            {
                bool colors = b.Reports.Contains(0x5D), level = b.Reports.Contains(0x5A);
                if (!colors && !level) continue;
                IntPtr h = Connect(b.Path);
                if (h == Bad) { error = Marshal.GetLastWin32Error(); continue; }
                try
                {
                    if (colors) foreach (byte[] p in output) if (Send(b, h, p, false)) any = true; else error = Marshal.GetLastWin32Error();
                    if (level && feature != null) if (Send(b, h, feature, true)) any = true; else error = Marshal.GetLastWin32Error();
                }
                finally { CloseHandle(h); }
            }
            if (any) return;
            boards = null;   // после сна адрес клавиатуры мог смениться
            throw new UserException(error == 0 ? "клавиатура с подсветкой не найдена" : "клавиатура не приняла команду, код " + error);
        }

        // ---- Питание Windows ----

        static Guid Cpu = new Guid("54533251-82be-4824-96c1-47b60b740d00"), BoostMode = new Guid("be337238-0d82-4146-a960-4f3749d470c7");
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
        [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid mode);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        static void Check(uint code) { if (code != 0) throw new UserException(new Win32Exception((int)code).Message); }

        static Guid Scheme()
        {
            IntPtr p;
            Check(PowerGetActiveScheme(IntPtr.Zero, out p));
            try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); }
            finally { LocalFree(p); }
        }

        public int[] Boost()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            Guid s = Scheme();
            uint ac, dc;
            return PowerReadACValueIndex(IntPtr.Zero, ref s, ref Cpu, ref BoostMode, out ac) != 0 || PowerReadDCValueIndex(IntPtr.Zero, ref s, ref Cpu, ref BoostMode, out dc) != 0 ? null : new int[] { (int)ac, (int)dc };
        }

        public void SetBoost(int ac, int dc)
        {
            Guid s = Scheme();
            Check(PowerWriteACValueIndex(IntPtr.Zero, ref s, ref Cpu, ref BoostMode, (uint)ac));
            Check(PowerWriteDCValueIndex(IntPtr.Zero, ref s, ref Cpu, ref BoostMode, (uint)dc));
            Check(PowerSetActiveScheme(IntPtr.Zero, ref s));
        }

        public void WindowsMode(int mode)
        {
            string[] ids = { "00000000-0000-0000-0000-000000000000", "ded574b5-45a0-4f42-8737-46345c09c238", "961cc777-2547-4f9d-8174-7d86181b8a7a" };   // баланс, производительность, экономичность
            Check(PowerSetActiveOverlayScheme(new Guid(ids[mode])));
        }
    }
}
