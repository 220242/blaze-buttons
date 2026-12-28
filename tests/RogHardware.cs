// Проверка модуля «ROG Strix» на настоящем ноутбуке, без окна программы. В обычные проверки не входит.
// Собирается вместе с src/Modules/Rog/Asus.cs и Settings.cs, нужна BlazeButtons.exe рядом. G-Helper перед запуском закрыть.
// Запуск: RogHardware.exe <режим 0-2> <предел заряда> <цвет RRGGBB> <яркость 0-3>, всё это вернётся в конце.
// Режим нужен в параметрах: BIOS G531GT на чтение всегда отвечает 3, что бы ни было включено.
// Каждый шаг пишет, что принял BIOS и что после этого прочиталось. В конце всё возвращается, даже после ошибки.
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace BlazeButtons.Rog
{
    static class Hardware
    {
        [DllImport("powrprof.dll")] static extern uint PowerGetActualOverlayScheme(out Guid mode);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid mode);

        static readonly Laptop pc = new Laptop();

        static void Say(string s) { Console.WriteLine(DateTime.Now.ToString("HH:mm:ss ") + s); }

        static string State()
        {
            Guid g;
            uint r = PowerGetActualOverlayScheme(out g);
            PowerStatus p = SystemInformation.PowerStatus;
            return "mode=" + pc.Read(Bios.Mode) + " cpu=" + pc.Read(Bios.CpuFan) * 100 + " gpu=" + pc.Read(Bios.GpuFan) * 100 + " temp=" + pc.Read(Bios.CpuTemp)
                + " windows=" + (r == 0 ? g.ToString().Substring(0, 8) : "error " + r) + " mains=" + p.PowerLineStatus + " battery=" + (int)(p.BatteryLifePercent * 100) + "% " + p.BatteryChargeStatus;
        }

        static void Watch(string what, int seconds)
        {
            for (int i = 0; i < seconds; i += 4) { Thread.Sleep(4000); Say("  " + what + ": " + State()); }
        }

        static void Try(string what, Action step)
        {
            try { step(); }
            catch (Exception e) { Say(what + ": FAILED " + e.GetType().Name + " " + e.Message); }
        }

        static void SetMode(int m) { Say("mode " + m + ": accepted=" + pc.Write(Bios.Mode, (byte)m, 0, 0, 0)); }

        static LightSetup Look(int color, int level, int effect)
        {
            LightSetup l = new LightSetup();
            l.Color = color; l.Level = level; l.Effect = effect;
            l.Repair();
            return l;
        }

        static int Main(string[] args)
        {
            int mode, limit, color, level;
            if (args.Length != 4 || !int.TryParse(args[0], out mode) || !Modes.Known(mode) || !int.TryParse(args[1], out limit) || limit < RogSettings.LeastLimit || limit > 100
                || !int.TryParse(args[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out color) || !int.TryParse(args[3], out level))
            { Console.WriteLine("RogHardware.exe <mode 0-2> <limit 40-100> <RRGGBB> <level 0-3>"); return 2; }
            string why = pc.Open();
            if (why != "") { Say("driver: " + why); return 1; }
            Guid windows;
            bool known = PowerGetActualOverlayScheme(out windows) == 0;
            int[] boost = null;
            Try("boost read", delegate { boost = pc.Boost(); });
            Say("start: " + State() + " boost=" + (boost == null ? "?" : boost[0] + "/" + boost[1]));
            Say("known to BIOS (not -1): limit=" + pc.Read(Bios.Limit) + " cpu range=" + pc.Read(Bios.CpuRange) + " gpu range=" + pc.Read(Bios.GpuRange));
            try
            {
                foreach (int m in new int[] { Modes.Turbo, Modes.Balanced, Modes.Silent }) { SetMode(m); Watch("mode " + m, 12); }
                // Нижний предел должен поднять обороты, а повторный выбор режима вернуть заводские.
                Say("fans 60-100: accepted=" + pc.Write(Bios.CpuRange, ModeSetup.Range(60, 100)) + "/" + pc.Write(Bios.GpuRange, ModeSetup.Range(60, 100)));
                Watch("fans 60-100", 20);
                SetMode(Modes.Silent);
                Watch("factory fans", 24);

                foreach (int m in new int[] { 1, 0, 2 }) Try("windows " + m, delegate { pc.WindowsMode(m); Thread.Sleep(500); Say("windows " + m + ": " + State()); });
                if (boost != null) Try("boost", delegate { pc.SetBoost(0, 0); int[] b = pc.Boost(); Say("boost off: reads " + b[0] + "/" + b[1]); });

                Say("limit 100: accepted=" + pc.Write(Bios.Limit, 100, 0, 0, 0));
                Watch("limit 100", 16);
                Say("limit " + limit + ": accepted=" + pc.Write(Bios.Limit, (byte)limit, 0, 0, 0));
                Watch("limit " + limit, 16);

                Try("light", delegate
                {
                    foreach (int c in new int[] { 0xFF0000, 0x00FF00, 0x0000FF }) { LightSetup l = Look(c, 3, 0); pc.Light(l.Packets(), l.Brightness()); Say("light " + c.ToString("X6") + ": sent"); Thread.Sleep(3000); }
                });
            }
            finally
            {
                Try("restore mode", delegate { SetMode(mode); });
                Try("restore boost", delegate { if (boost != null) pc.SetBoost(boost[0], boost[1]); });
                Try("restore windows", delegate { if (known) Say("windows back: " + PowerSetActiveOverlayScheme(windows)); });
                Try("restore limit", delegate { Say("limit back: " + pc.Write(Bios.Limit, (byte)limit, 0, 0, 0)); });
                Try("restore light", delegate { LightSetup l = Look(color, level, 0); pc.Light(l.Packets(), l.Brightness()); Say("light back"); });
                int[] now = null;
                Try("boost read", delegate { now = pc.Boost(); });
                Say("end: " + State() + " boost=" + (now == null ? "?" : now[0] + "/" + now[1]));
            }
            return 0;
        }
    }
}
