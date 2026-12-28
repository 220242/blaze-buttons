using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BlazeButtons.Tuning
{
    public class TuningSettings
    {
        public const int MaxPresets = 8;
        public List<PowerPreset> Presets { get; set; }
        public int LastPreset { get; set; }
        public bool Hold { get; set; }

        static List<PowerPreset> DefaultPresets()
        {
            List<PowerPreset> l = new List<PowerPreset>();
            l.Add(PowerPreset.Make("Экономный", 10, 15)); l.Add(PowerPreset.Make("Средний", 20, 25)); l.Add(PowerPreset.Make("Максимум", 30, 35));
            return l;
        }

        // Первое нажатие включает последний выбранный пресет, следующие идут по кругу.
        public int NextPreset(int active) { return active < 0 || active >= Presets.Count ? LastPreset : (active + 1) % Presets.Count; }

        void RepairPresets()
        {
            if (Presets != null) Presets.RemoveAll(delegate(PowerPreset p) { return p == null; });
            if (Presets == null || Presets.Count == 0) Presets = DefaultPresets();
            if (Presets.Count > MaxPresets) Presets.RemoveRange(MaxPresets, Presets.Count - MaxPresets);
            for (int i = 0; i < Presets.Count; i++)
            {
                PowerPreset p = Presets[i];
                string n = (p.Name ?? "").Trim();
                p.Name = n.Length == 0 ? "Пресет " + (i + 1) : n.Length > 30 ? n.Substring(0, 30) : n;
                p.SustainedW = Clamp(p.SustainedW, MinW, MaxSustainedW);
                p.PeakW = Math.Max(Clamp(p.PeakW, MinW, MaxPeakW), p.SustainedW);
                p.TempC = p.TempC == 0 ? 90 : Clamp(p.TempC, MinTemp, MaxTemp);
                p.Undervolt = Clamp(p.Undervolt, 0, MaxUndervolt);
                p.UndervoltGpu = Clamp(p.UndervoltGpu, 0, MaxUndervolt);
            }
            LastPreset = Clamp(LastPreset, 0, Presets.Count - 1);
        }

        public int SustainedW { get; set; }
        public int PeakW { get; set; }
        public int TempC { get; set; }
        public int Undervolt { get; set; }   // 0..20 шагов Curve Optimizer вниз
        public int UndervoltGpu { get; set; } // то же для встроенной графики
        // Состояние до изменений живёт до перезагрузки, иначе перезапуск программы принял бы свои значения за заводские.
        public long Boot { get; set; }
        public float[] Factory { get; set; }
        public int Applied { get; set; }
        public int AppliedGpu { get; set; }

        internal Limits KnownFactory(long boot)
        {
            if (Factory == null || Factory.Length != 4 || Math.Abs(boot - Boot) >= 120) return null;
            Limits l = new Limits();
            l.Stapm = Factory[0]; l.Fast = Factory[1]; l.Slow = Factory[2]; l.Temp = Factory[3];
            return l;
        }

        internal void Remember(long boot, Limits l, int applied, int gpu)
        {
            Boot = boot; Applied = applied; AppliedGpu = gpu;
            Factory = new float[] { l.Stapm, l.Fast, l.Slow, l.Temp };
        }

        // AMD указывает для 8840HS 20-30 Вт и предел кристалла 100 °C. При 40 Вт вся консоль берёт около 60 Вт,
        // это потолок для зарядки на 65 Вт. Батарее на 50 Втч оставляем прежние 30 и 35 Вт.
        public const int MinW = 8, MaxSustainedW = 40, MaxPeakW = 45, BatterySustainedW = 30, BatteryPeakW = 35, MinTemp = 65, MaxTemp = 95, MaxUndervolt = 20;

        public static TuningSettings Default()
        {
            TuningSettings t = new TuningSettings();
            t.SustainedW = 20; t.PeakW = 28; t.TempC = 90;
            t.Presets = DefaultPresets();
            return t;
        }

        // Файл настроек можно изменить руками, поэтому границы проверяются и здесь, и перед записью в процессор.
        public void Repair()
        {
            TuningSettings d = Default();
            if (SustainedW == 0) SustainedW = d.SustainedW;
            if (PeakW == 0) PeakW = d.PeakW;
            if (TempC == 0) TempC = d.TempC;
            SustainedW = Clamp(SustainedW, MinW, MaxSustainedW);
            PeakW = Math.Max(Clamp(PeakW, MinW, MaxPeakW), SustainedW);
            TempC = Clamp(TempC, MinTemp, MaxTemp);
            Undervolt = Clamp(Undervolt, 0, MaxUndervolt);
            UndervoltGpu = Clamp(UndervoltGpu, 0, MaxUndervolt);
            RepairPresets();
        }

        public static bool NeedsCharger(int sustained, int peak) { return sustained > BatterySustainedW || peak > BatteryPeakW; }

        static int Clamp(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }
    }

    class Limits
    {
        public float Stapm, Fast, Slow, Temp;            // пределы
        public float StapmNow, FastNow, SlowNow, TempNow;

        public bool Same(Limits o)
        {
            return Math.Abs(Stapm - o.Stapm) < 1 && Math.Abs(Fast - o.Fast) < 1 && Math.Abs(Slow - o.Slow) < 1 && Math.Abs(Temp - o.Temp) < 1;
        }

        // Чего процессор не дал из запрошенного; пусто, если принял всё.
        public string Refused(int sustained, int peak, int temp)
        {
            string s = "";
            if (Math.Abs(Stapm - sustained) >= 1) s += ", постоянная " + Stapm.ToString("0") + " Вт вместо " + sustained;
            if (Math.Abs(Fast - peak) >= 1) s += ", пиковая " + Fast.ToString("0") + " Вт вместо " + peak;
            if (Math.Abs(Temp - temp) >= 1) s += ", температура " + Temp.ToString("0") + " °C вместо " + temp;
            return s.Length == 0 ? s : s.Substring(2);
        }

        public string Now() { return "сейчас " + StapmNow.ToString("0.0") + "/" + SlowNow.ToString("0.0") + "/" + FastNow.ToString("0.0") + " Вт, " + TempNow.ToString("0") + " °C"; }

        public override string ToString()
        {
            return "постоянная " + Stapm.ToString("0.#") + "/" + Slow.ToString("0.#") + " Вт, пиковая " + Fast.ToString("0.#") + " Вт, температура " + Temp.ToString("0.#") + " °C";
        }
    }

    interface IModule : IDisposable { long[] Call(string name, long[] input, int outputs); }

    // Команды и адреса взяты из RyzenAdj (lib/api.c, lib/nb_smu_ops.c) для Phoenix и Hawk Point.
    sealed class Smu : IDisposable
    {
        const int MsgReg = 0x3B10528, RspReg = 0x3B10578, ArgReg = 0x3B10998;
        const int CmdTest = 0x01, CmdStapm = 0x14, CmdFast = 0x15, CmdSlow = 0x16, CmdTemp = 0x19, CmdCurveAll = 0x4C;
        const int GpuMsgReg = 0x3B10A20, GpuRspReg = 0x3B10A80, GpuArgReg = 0x3B10A88, CmdCurveGpu = 0xB7;
        readonly IModule module;
        readonly Mutex pci;
        bool retried;
        public int TableVersion { get; private set; }

        public Smu(IModule m, Mutex pciLock)
        {
            module = m; pci = pciLock;
            Locked(delegate
            {
                long code = module.Call("ioctl_get_code_name", new long[0], 1)[0];
                if (code != 23 && code != 30) throw new UserException("Процессор не Phoenix и не Hawk Point (код " + code + "), настройка отключена.");
                TableVersion = (int)module.Call("ioctl_resolve_pm_table", new long[0], 2)[0];
                if (TableVersion < 0x4C0006 || TableVersion > 0x4C0009)
                    throw new UserException("Незнакомая версия таблицы питания " + TableVersion.ToString("X") + ", настройка отключена.");
                Send(CmdTest, 0x47, "проверка связи");
            });
        }

        public Limits Read()
        {
            Limits l = null;
            Locked(delegate { l = ReadTable(); });
            return l;
        }

        Limits ReadTable()
        {
            RefreshTable();
            long[] q = module.Call("ioctl_read_pm_table", new long[0], 9);
            if (q[0] == 0) { Thread.Sleep(10); RefreshTable(); q = module.Call("ioctl_read_pm_table", new long[0], 9); }
            byte[] b = new byte[72];
            Buffer.BlockCopy(q, 0, b, 0, 72);
            Limits l = new Limits();
            l.Stapm = BitConverter.ToSingle(b, 0); l.StapmNow = BitConverter.ToSingle(b, 4);
            l.Fast = BitConverter.ToSingle(b, 8); l.FastNow = BitConverter.ToSingle(b, 12);
            l.Slow = BitConverter.ToSingle(b, 16); l.SlowNow = BitConverter.ToSingle(b, 20);
            l.Temp = BitConverter.ToSingle(b, 0x40); l.TempNow = BitConverter.ToSingle(b, 0x44);
            // Если раскладка таблицы другая, числа будут бессмысленными. Тогда ничего не показываем и не пишем.
            if (!(l.Stapm >= 3 && l.Stapm <= 120 && l.Fast >= 3 && l.Fast <= 120 && l.Slow >= 3 && l.Slow <= 120 && l.Temp >= 40 && l.Temp <= 110))
                throw new UserException("Таблица питания читается неверно (" + l + "), настройка отключена.");
            return l;
        }

        // Первый запрос после загрузки процессор часто отклоняет, RyzenAdj в этом случае тоже повторяет его с паузой.
        // 1359: отклонено до готовности, 170: занят. Чётные попытки шлют команду с аргументом 0, как RyzenAdj, а не 3, как модуль.
        public static Action<string> Notes = delegate { };   // куда писать в журнал
        void RefreshTable()
        {
            int[] pauses = { 10, 20, 100, 100, 300, 300 };
            for (int n = 0; ; n++)
                try
                {
                    if (n % 2 == 0) module.Call("ioctl_update_pm_table", new long[0], 0);
                    else module.Call("ioctl_send_smu_command", new long[] { 0x65, 0, 0, 0, 0, 0, 0 }, 6);
                    if (n > 0 && !retried) { retried = true; Notes("таблица питания получена с попытки " + (n + 1)); }
                    return;
                }
                catch (UserException e)
                {
                    if ((e.Code != 1359 && e.Code != 170) || n == pauses.Length) throw;
                    Thread.Sleep(pauses[n]);
                }
        }

        // Возвращает пределы, которые процессор показывает после записи.
        public Limits Write(float stapm, float fast, float slow, float temp)
        {
            if (!(temp >= 40 && temp <= 105)) throw new ArgumentOutOfRangeException("temp");
            Limits l = null;
            Locked(delegate
            {
                ReadTable();
                Send(CmdStapm, Milliwatts(stapm), "постоянная мощность");
                Send(CmdFast, Milliwatts(fast), "пиковая мощность");
                Send(CmdSlow, Milliwatts(slow), "средняя мощность");
                Send(CmdTemp, (int)Math.Round(temp), "предел температуры");
                Thread.Sleep(50);
                l = ReadTable();
            });
            return l;
        }

        // Прочитать андервольт обратно нельзя, процессор только подтверждает приём команды.
        public void WriteUndervolt(int steps)
        {
            if (steps < 0 || steps > TuningSettings.MaxUndervolt) throw new ArgumentOutOfRangeException("steps");
            Locked(delegate { Send(CmdCurveAll, CurveArg(steps), "андервольт"); });
        }

        public void WriteUndervoltGpu(int steps)
        {
            if (steps < 0 || steps > TuningSettings.MaxUndervolt) throw new ArgumentOutOfRangeException("steps");
            Locked(delegate { Send(GpuMsgReg, GpuRspReg, GpuArgReg, CmdCurveGpu, CurveArg(steps), "андервольт графики"); });
        }

        public static int CurveArg(int steps) { return steps == 0 ? 0 : 0x100000 - steps; }

        static int Milliwatts(float w)
        {
            if (!(w >= 3 && w <= 120)) throw new ArgumentOutOfRangeException("w");
            return (int)Math.Round(w * 1000);
        }

        int Reg(int a) { return (int)module.Call("ioctl_read_smu_register", new long[] { a }, 1)[0]; }
        void Reg(int a, int v) { module.Call("ioctl_write_smu_register", new long[] { a, (uint)v }, 0); }

        void Send(int cmd, int arg, string what) { Send(MsgReg, RspReg, ArgReg, cmd, arg, what); }

        void Send(int msg, int rsp, int args, int cmd, int arg, string what)
        {
            Reg(rsp, 0);
            for (int i = 0; i < 6; i++) Reg(args + 4 * i, i == 0 ? arg : 0);
            Reg(msg, cmd);
            int r = 0;
            for (int i = 0; i < 1000 && (r = Reg(rsp)) == 0; i++) if (i > 50) Thread.Sleep(1);
            if (r == 1) return;
            throw new UserException("Процессор не принял команду «" + what + "»: " + (r == 0 ? "нет ответа"
                : r == 0xFE ? "команда неизвестна" : r == 0xFD ? "запрещено прошивкой" : r == 0xFC ? "занят" : "код " + r.ToString("X")) + ".");
        }

        // Общая блокировка с программами мониторинга, чтобы не перебивать друг другу команды.
        void Locked(Action a)
        {
            bool got;
            try { got = pci.WaitOne(3000); }
            catch (AbandonedMutexException) { got = true; }
            if (!got) throw new UserException("Процессор занят другой программой мониторинга.");
            try { a(); }
            finally { pci.ReleaseMutex(); }
        }

        public void Dispose() { module.Dispose(); pci.Dispose(); }

        public static Smu Open()
        {
            PawnIo p = new PawnIo();
            try { return new Smu(p, new Mutex(false, "Global\\Access_PCI")); }
            catch { p.Dispose(); throw; }
        }
    }

    // Доступ к драйверу PawnIO. Модуль RyzenSMU подписан автором драйвера, другой код драйвер не загрузит.
    sealed class PawnIo : IModule
    {
        const uint LoadBinary = 0xA1B22084, Execute = 0xA1B22104;
        readonly Microsoft.Win32.SafeHandles.SafeFileHandle handle;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, byte[] input, int inSize, byte[] output, int outSize, out int read, IntPtr overlapped);

        public static string InstalledVersion()
        {
            using (Microsoft.Win32.RegistryKey root = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
            using (Microsoft.Win32.RegistryKey k = root.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PawnIO"))
                return k == null ? null : k.GetValue("DisplayVersion") as string ?? "?";
        }

        public PawnIo()
        {
            handle = CreateFile("\\\\?\\GLOBALROOT\\Device\\PawnIO", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int e = Marshal.GetLastWin32Error();
                throw new UserException(e == 5 ? "Драйвер PawnIO доступен только администратору."
                    : e == 2 || e == 3 ? "Драйвер PawnIO не запущен." : "Драйвер PawnIO не открылся: " + new Win32Exception(e).Message);
            }
            byte[] module;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("RyzenSMU.bin"))
            using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); module = m.ToArray(); }
            int read;
            if (!DeviceIoControl(handle, LoadBinary, module, module.Length, null, 0, out read, IntPtr.Zero))
            {
                string why = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                handle.Dispose();
                throw new UserException("PawnIO не загрузил модуль RyzenSMU: " + why);
            }
        }

        public static byte[] Pack(string name, long[] input)
        {
            byte[] b = new byte[32 + input.Length * 8];
            Encoding.ASCII.GetBytes(name, 0, name.Length, b, 0);
            Buffer.BlockCopy(input, 0, b, 32, input.Length * 8);
            return b;
        }

        public long[] Call(string name, long[] input, int outputs)
        {
            byte[] i = Pack(name, input), o = new byte[outputs * 8];
            int read;
            if (!DeviceIoControl(handle, Execute, i, i.Length, o, o.Length, out read, IntPtr.Zero))
                throw new UserException("PawnIO, " + name + ": ", Marshal.GetLastWin32Error());
            if (read < o.Length) throw new UserException("PawnIO, " + name + ": неполный ответ, " + read + " из " + o.Length + " байт");
            long[] r = new long[outputs];
            Buffer.BlockCopy(o, 0, r, 0, o.Length);
            return r;
        }

        public void Dispose() { handle.Dispose(); }
    }
}
