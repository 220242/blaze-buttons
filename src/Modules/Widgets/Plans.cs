// Планы электропитания, режим питания Windows и диски. Прав администратора не требуют.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BlazeButtons.Widgets
{
    class PowerPlan
    {
        public readonly string Id, Name;
        public PowerPlan(string id, string name) { Id = id; Name = name; }
    }

    static class Plans
    {
        [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr group, uint access, uint index, [Out] byte[] buffer, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr group, IntPtr setting, [Out] byte[] buffer, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        // Заменяются в проверках.
        internal static Func<List<PowerPlan>> Read = ReadAll;
        internal static Func<string> ReadActive = ReadCurrent;
        internal static Action<string> Write = SetCurrent;

        static readonly object gate = new object();
        static List<PowerPlan> list;
        static string active;
        static DateTime listAt, activeAt;

        // Список меняется редко, а спрашивают о нём при каждой отрисовке.
        public static List<PowerPlan> List()
        {
            lock (gate)
            {
                if (list == null || DateTime.UtcNow > listAt.AddSeconds(15)) { list = Read(); listAt = DateTime.UtcNow; }
                return list;
            }
        }

        public static string Active()
        {
            lock (gate)
            {
                if (DateTime.UtcNow > activeAt.AddMilliseconds(700)) { active = ReadActive(); activeAt = DateTime.UtcNow; }
                return active;
            }
        }

        public static void Set(string id) { Write(id); Forget(); }
        internal static void Forget() { lock (gate) { list = null; activeAt = DateTime.MinValue; } }

        internal static void Check(uint code) { if (code != 0) throw new UserException(new Win32Exception((int)code).Message); }

        static List<PowerPlan> ReadAll()
        {
            List<PowerPlan> l = new List<PowerPlan>();
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return l;
            for (uint i = 0; i < 64; i++)
            {
                byte[] id = new byte[16];
                uint size = 16;
                if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, id, ref size) != 0) break;   // 16: ACCESS_SCHEME
                Guid g = new Guid(id);
                byte[] name = new byte[1024];
                size = 1024;
                string s = PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, name, ref size) == 0 ? Encoding.Unicode.GetString(name, 0, (int)size).TrimEnd('\0') : "";
                l.Add(new PowerPlan(g.ToString(), s == "" ? g.ToString().Substring(0, 8) : s));
            }
            return l;
        }

        static string ReadCurrent()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return null;
            try { return ((Guid)Marshal.PtrToStructure(p, typeof(Guid))).ToString(); }
            finally { LocalFree(p); }
        }

        static void SetCurrent(string id) { Guid g = new Guid(id); Check(PowerSetActiveScheme(IntPtr.Zero, ref g)); }
    }

    // Ползунок «Режим питания» из параметров Windows. Windows применяет его только при плане «Сбалансированный».
    static class WindowsModes
    {
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid mode);
        [DllImport("powrprof.dll")] static extern uint PowerGetActualOverlayScheme(out Guid mode);
        [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid mode);

        public static readonly PowerPlan[] All = { new PowerPlan("961cc777-2547-4f9d-8174-7d86181b8a7a", "Эффективность"), new PowerPlan("00000000-0000-0000-0000-000000000000", "Сбалансированный"), new PowerPlan("ded574b5-45a0-4f42-8737-46345c09c238", "Производительность") };

        // Выбранный режим и тот, что действует на самом деле. Бывает, что Windows держит «Эффективность», что ни выбирай:
        // так было на консоли от сети, все вызовы при этом кончались успешно.
        internal static Func<string> Read = delegate
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            Guid g;
            try { return PowerGetActualOverlayScheme(out g) == 0 ? g.ToString() : null; }
            catch (EntryPointNotFoundException) { return null; }
        };
        internal static Func<string> Effective = delegate
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            Guid g;
            try { return PowerGetEffectiveOverlayScheme(out g) == 0 ? g.ToString() : null; }
            catch (EntryPointNotFoundException) { return null; }
        };

        // Название режима, который Windows держит вместо выбранного; null: действует выбранный.
        public static string Held()
        {
            string want = Read(), now = Effective();
            if (want == null || now == null || want == now) return null;
            PowerPlan p = Array.Find(All, delegate(PowerPlan x) { return x.Id == now; });
            return p == null ? null : p.Name;
        }
        internal static Action<string> Write = delegate(string id) { Plans.Check(PowerSetActiveOverlayScheme(new Guid(id))); };

        public static void Set(string id) { Write(id); }
    }

    class Drive { public string Name; public double Free, Total; }

    // Уснувший диск отвечает не сразу, поэтому спрашиваем в стороне от окна.
    static class Drives
    {
        internal static Func<List<Drive>> Read = delegate
        {
            List<Drive> l = new List<Drive>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
                try
                {
                    if ((d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) || !d.IsReady) continue;
                    Drive x = new Drive();
                    x.Name = d.Name.TrimEnd('\\'); x.Free = d.AvailableFreeSpace / 1073741824.0; x.Total = d.TotalSize / 1073741824.0;
                    if (x.Total > 0) l.Add(x);
                }
                catch (IOException) { }                   // диск вынули
                catch (UnauthorizedAccessException) { }
            return l;
        };

        static volatile List<Drive> last = new List<Drive>();
        static DateTime next;
        static volatile bool busy;

        public static List<Drive> Now()
        {
            if (!busy && DateTime.UtcNow >= next)
            {
                busy = true; next = DateTime.UtcNow.AddSeconds(30);
                ThreadPool.QueueUserWorkItem(delegate { try { last = Read(); } finally { busy = false; } });
            }
            return last;
        }

        internal static void Forget() { next = DateTime.MinValue; }
    }
}
