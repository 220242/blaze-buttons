// Питание глазами Windows: режим, зарядка, напряжение батареи. И где среди адаптеров NPU.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BlazeButtons
{
    static class WindowsMode
    {
        delegate void Changed(int mode, IntPtr context);
        [DllImport("powrprof.dll")] static extern int PowerRegisterForEffectivePowerModeNotifications(uint version, Changed callback, IntPtr context, out IntPtr handle);

        // Порядок как в EFFECTIVE_POWER_MODE. Версия 1 не сообщает об игровом режиме, он заслонял бы настоящий.
        public static readonly string[] Names = { "Экономия заряда", "Экономичный", "Баланс", "Высокая мощность", "Максимум" };
        public static readonly string[] Latin = { "Saver", "Efficient", "Balanced", "High", "Max" };

        static readonly Changed callback = delegate(int m, IntPtr c) { mode = m; };   // поле, чтобы сборщик мусора его не убрал
        static volatile int mode = -1;
        static bool asked;

        // Подписка одна на всю жизнь программы: Windows сразу сообщает текущий режим, а потом каждую перемену.
        public static int Current
        {
            get
            {
                if (!asked)
                {
                    asked = true;
                    try
                    {
                        IntPtr handle;
                        int e = PowerRegisterForEffectivePowerModeNotifications(1, callback, IntPtr.Zero, out handle);
                        if (e != 0) Log.Write("ДАТЧИКИ", "режим питания Windows неизвестен, код " + e.ToString("X"));
                    }
                    catch (EntryPointNotFoundException) { Log.Write("ДАТЧИКИ", "эта Windows не сообщает режим питания"); }
                }
                int m = mode;
                return m < Names.Length ? m : -1;
            }
        }
    }

    // Счётчики Windows показывают NPU рядом с видеокартами. Отличает его LUID, который меняется после перезагрузки или смены драйвера.
    sealed class Npu
    {
        [StructLayout(LayoutKind.Sequential)] struct Key { public Guid Set; public uint Id; }
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_PropertyW(uint node, ref Key key, out uint type, [Out] byte[] buffer, ref uint size, uint flags);

        const string Accelerators = "{F01A9D53-3FF6-48D2-9F97-C8A7004BE10C}";   // класс устройств ComputeAccelerator
        const uint ByClass = 0x200, Present = 0x100;

        List<string> cards = new List<string>();
        DateTime again;
        string said;

        // Загрузка в процентах или NaN, если NPU нет. items: движки engtype_Compute всех адаптеров.
        public double Load(List<KeyValuePair<string, double>> items)
        {
            List<KeyValuePair<string, double>> mine = items.FindAll(Has);
            if (mine.Count == 0 && DateTime.UtcNow >= again)
            {
                again = DateTime.UtcNow.AddSeconds(30);
                cards = Find();
                string found = cards.Count == 0 ? "NPU не найден" : "NPU: " + string.Join(", ", cards.ToArray());
                if (found != said) Log.Write("ДАТЧИКИ", said = found);
                mine = items.FindAll(Has);
            }
            return Math.Min(100, Sensors.MaxByCard(mine));
        }

        bool Has(KeyValuePair<string, double> i) { return On(cards, i.Key); }
        public List<KeyValuePair<string, double>> Without(List<KeyValuePair<string, double>> items) { return items.FindAll(delegate(KeyValuePair<string, double> i) { return !Has(i); }); }

        internal static bool On(List<string> cards, string instance) { return cards.Exists(delegate(string c) { return instance.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0; }); }

        // Так LUID записан в именах счётчиков: luid_0x00000000_0x1F587110.
        internal static string Tag(ulong luid) { return "luid_0x" + (luid >> 32).ToString("X8") + "_0x" + (luid & 0xFFFFFFFF).ToString("X8"); }

        static List<string> Find()
        {
            List<string> l = new List<string>();
            uint n;
            if (CM_Get_Device_ID_List_SizeW(out n, Accelerators, ByClass | Present) != 0 || n < 2) return l;
            char[] ids = new char[n];
            if (CM_Get_Device_ID_ListW(Accelerators, ids, n, ByClass | Present) != 0) return l;
            foreach (string id in new string(ids).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
            {
                uint node, type, size = 8;
                Key luid = new Key();
                luid.Set = new Guid("60B193CB-5276-4D0F-96FC-F173ABAD3EC6"); luid.Id = 2;   // DEVPKEY_Gpu_Luid
                byte[] v = new byte[8];
                if (CM_Locate_DevNodeW(out node, id, 0) == 0 && CM_Get_DevNode_PropertyW(node, ref luid, out type, v, ref size, 0) == 0 && size == 8) l.Add(Tag(BitConverter.ToUInt64(v, 0)));
            }
            return l;
        }
    }
}
