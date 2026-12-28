// Сколько ещё проработает батарея и когда предупредить о низком заряде.
using System;
using System.Runtime.InteropServices;

namespace BlazeButtons
{
    public class BatteryWatch
    {
        [DllImport("powrprof.dll")] static extern uint CallNtPowerInformation(int level, IntPtr input, uint inSize, [Out] int[] output, uint outSize);

        public static readonly int[] Levels = { 0, 10, 15, 20, 30 };   // 0: не предупреждать
        const double Smooth = 90;   // секунд: игра то грузит консоль, то нет, а время не должно прыгать

        double watts = double.NaN, seconds;
        DateTime last;
        int warned = 101;          // самый низкий уровень, о котором уже сказали

        public double Percent = double.NaN;
        public double Minutes = double.NaN;   // до разряда меньше нуля, до полной зарядки больше нуля

        // Заряд и ёмкость в Вт·ч, мощность со знаком: разряд отрицательный.
        public void Feed(double left, double full, double w, DateTime now)
        {
            double step = Math.Max(0, (now - last).TotalSeconds);
            last = now;
            Percent = full > 0 ? Math.Min(100, 100 * left / full) : double.NaN;
            if (Math.Abs(w) < 0.5) { watts = Minutes = double.NaN; return; }
            // Подключили или вынули зарядку, или консоль спала: прежнее среднее уже не подходит.
            if (double.IsNaN(watts) || Math.Sign(w) != Math.Sign(watts) || step > 60) { watts = w; seconds = 0; }
            else { seconds += step; watts += (w - watts) * Math.Min(1, step / Math.Min(Smooth, Math.Max(step, seconds))); }
            Minutes = seconds < 10 || full <= 0 ? double.NaN : watts < 0 ? left / watts * 60 : Math.Max(0, full - left) / watts * 60;
        }

        // Текст предупреждения или null. Каждый уровень звучит один раз за разряд.
        public string Warning(int level, bool charger)
        {
            if (charger) { warned = 101; return null; }
            if (level == 0 || double.IsNaN(Percent)) return null;
            foreach (int l in new int[] { 5, 10, level })
            {
                if (l > level || Percent > l) continue;
                if (l >= warned) return null;
                warned = l;
                return "Батарея " + Math.Floor(Percent) + "%" + (Minutes < 0 ? ", хватит примерно на " + Spoken(-Minutes) : "");
            }
            return null;
        }

        static string Spoken(double m) { int n = Math.Max(1, (int)m); return n < 60 ? n + " мин" : n / 60 + " ч " + (n % 60).ToString("00") + " мин"; }

        // «1:12» до разряда, «+0:40» до полной зарядки.
        public static string Clock(double m)
        {
            if (double.IsNaN(m) || Math.Abs(m) >= 6000) return "–";
            int n = (int)Math.Abs(m);
            return (m > 0 ? "+" : "") + n / 60 + ":" + (n % 60).ToString("00");
        }

        public void Read()
        {
            int[] b = new int[8];   // SYSTEM_BATTERY_STATE
            if (CallNtPowerInformation(5, IntPtr.Zero, 0, b, 32) != 0 || (b[0] & 0xFF00) == 0 || b[2] <= 0) { Percent = Minutes = double.NaN; return; }
            Feed((uint)b[3] / 1000.0, (uint)b[2] / 1000.0, b[4] == int.MinValue ? 0 : b[4] / 1000.0, DateTime.UtcNow);
        }
    }
}
