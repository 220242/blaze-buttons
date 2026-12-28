// Настройки модуля, перенос из G-Helper и команды подсветки.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace BlazeButtons.Rog
{
    // Номера режимов как у BIOS.
    static class Modes
    {
        public const int Balanced = 0, Turbo = 1, Silent = 2;
        public static readonly int[] Order = { Silent, Balanced, Turbo };   // по кругу и на странице
        public static readonly string[] Names = { "Баланс", "Турбо", "Тихий" };
        public static readonly Color[] Colors = { Ui.Good, Ui.Hot, Ui.Cool };
        public static readonly int[] Codes = { 0x12, 0x13, 0x11 };           // те же режимы для IConsole
        public static bool Known(int m) { return m >= 0 && m < 3; }
        public static int Next(int m) { return Order[(Array.IndexOf(Order, m) + 1) % 3]; }
    }

    // Что ещё меняется вместе с режимом. Обороты в процентах.
    public class ModeSetup
    {
        public const int LeastTop = 60;      // верхний предел ниже не опускаем: ноутбуку нужен запас на охлаждение
        public bool Fans { get; set; }
        public int CpuMin { get; set; }
        public int CpuMax { get; set; }
        public int GpuMin { get; set; }
        public int GpuMax { get; set; }
        public bool NoBoost { get; set; }
        public ModeSetup() { CpuMax = GpuMax = 100; }

        public void Repair()
        {
            CpuMax = Clamp(CpuMax, LeastTop, 100); GpuMax = Clamp(GpuMax, LeastTop, 100);
            CpuMin = Clamp(CpuMin, 0, CpuMax); GpuMin = Clamp(GpuMin, 0, GpuMax);
        }

        public bool Capped { get { return Fans && (CpuMax < 100 || GpuMax < 100); } }
        static int Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }
        public static byte[] Range(int min, int max) { return new byte[] { (byte)(min * 255 / 100), (byte)(max * 255 / 100) }; }
    }

    public class LightSetup
    {
        public static readonly int[] Effects = { 0, 1, 2, 3, 10 };
        public static readonly string[] EffectNames = { "Один цвет", "Дыхание", "Смена цветов", "Радуга", "Мигание" };
        public bool Own { get; set; }       // подсветкой управляет модуль
        public int Effect { get; set; }
        public int Color { get; set; }      // RRGGBB
        public int Speed { get; set; }
        public int Level { get; set; }
        public bool Bar { get; set; }
        public bool Asleep { get; set; }
        public LightSetup() { Color = 0xFF0000; Speed = 1; Level = 2; Bar = true; }

        public void Repair()
        {
            if (Array.IndexOf(Effects, Effect) < 0) Effect = 0;
            Color &= 0xFFFFFF; Speed = Math.Max(0, Math.Min(2, Speed)); Level = Math.Max(0, Math.Min(3, Level));
        }

        public bool Colored { get { return Effect != 2 && Effect != 3; } }
        public bool Moving { get { return Effect != 0; } }

        public byte[] Brightness() { return new byte[] { 0x5A, 0xBA, 0xC5, 0xC4, (byte)Level }; }

        public byte[][] Packets()
        {
            byte[] hello = new byte[15];
            hello[0] = 0x5D;
            for (int i = 0; i < 14; i++) hello[i + 1] = (byte)"ASUS Tech.Inc."[i];
            // Где свет горит: включение и работа всегда, сон и выключение по желанию.
            byte keys = (byte)(Asleep ? 0xFF : 0x0F), bar = (byte)(!Bar ? 0 : Asleep ? 0x1F : 0x07), rest = (byte)(Asleep ? 0xFF : 0x33);
            byte[] look = new byte[17];
            look[0] = 0x5D; look[1] = 0xB3; look[3] = (byte)Effect;
            look[4] = (byte)(Color >> 16); look[5] = (byte)(Color >> 8); look[6] = (byte)Color;
            look[7] = new byte[] { 0xE1, 0xEB, 0xF5 }[Speed];
            look[9] = (byte)(Effect == 1 ? 1 : 0);   // дыхание между цветом и чёрным
            return new byte[][] { new byte[] { 0x5D, 0xB9 }, hello, new byte[] { 0x5D, 0xBD, 1, keys, bar, rest, rest, 0xFF }, look, new byte[] { 0x5D, 0xB5, 0, 0, 0 }, new byte[] { 0x5D, 0xB4 } };
        }
    }

    public class RogSettings
    {
        public const int LeastLimit = 40;
        public bool Started { get; set; }      // настройки G-Helper уже искали
        public int Mode { get; set; }          // последний выбранный; -1: режим не трогаем
        public int OnMains { get; set; }       // -1: при подключении сети режим не менять
        public int OnBattery { get; set; }
        public bool Windows { get; set; }      // менять и режим питания Windows
        public int Limit { get; set; }         // 0: пределом заряда не управляем
        public bool Full { get; set; }         // один раз зарядить до 100%
        public int[] BoostWas { get; set; }    // что было до отключения Turbo Boost
        public ModeSetup[] Setups { get; set; }
        public LightSetup Light { get; set; }
        public RogSettings() { Mode = OnMains = OnBattery = -1; Windows = true; Light = new LightSetup(); }

        public void Repair()
        {
            if (!Modes.Known(Mode)) Mode = -1;
            if (!Modes.Known(OnMains)) OnMains = -1;
            if (!Modes.Known(OnBattery)) OnBattery = -1;
            if (Limit != 0) Limit = Math.Max(LeastLimit, Math.Min(100, Limit));
            if (BoostWas != null && BoostWas.Length != 2) BoostWas = null;
            ModeSetup[] all = Setups ?? new ModeSetup[0];
            Array.Resize(ref all, 3);
            for (int i = 0; i < 3; i++) { if (all[i] == null) all[i] = new ModeSetup(); all[i].Repair(); }
            Setups = all;
            if (Light == null) Light = new LightSetup();
            Light.Repair();
        }

        // Настройки G-Helper, чтобы после перехода всё осталось как было. Файл только читаем.
        public bool Import(string json)
        {
            Dictionary<string, object> c;
            try { c = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            if (c == null) return false;
            Mode = Number(c, "performance_mode", -1); OnMains = Number(c, "performance_1", -1); OnBattery = Number(c, "performance_0", -1);
            Limit = Number(c, "charge_limit", 0);
            Setups = new ModeSetup[3];
            for (int i = 0; i < 3; i++)
            {
                ModeSetup s = Setups[i] = new ModeSetup();
                byte[] cpu = Curve(c, "fan_profile_cpu_" + i), gpu = Curve(c, "fan_profile_gpu_" + i);
                s.NoBoost = Number(c, "auto_boost_" + i, -1) == 0;
                s.Fans = Number(c, "auto_apply_" + i, 0) == 1 && cpu != null && gpu != null;
                if (!s.Fans) continue;
                s.CpuMin = cpu[8]; s.CpuMax = cpu[15]; s.GpuMin = gpu[8]; s.GpuMax = gpu[15];   // эта модель берёт от кривой только края
            }
            Light = new LightSetup();
            if (c.ContainsKey("aura_mode") || c.ContainsKey("aura_color"))
            {
                Light.Own = true;
                Light.Effect = Number(c, "aura_mode", 0); Light.Color = Number(c, "aura_color", -1); Light.Speed = Number(c, "aura_speed", 1); Light.Level = Number(c, "keyboard_brightness", 2);
            }
            Repair();
            return true;
        }

        static int Number(Dictionary<string, object> c, string key, int none) { object v; return c.TryGetValue(key, out v) && v is int ? (int)v : none; }

        static byte[] Curve(Dictionary<string, object> c, string key)
        {
            object v;
            string[] p = c.TryGetValue(key, out v) && v is string ? ((string)v).Split('-') : new string[0];
            byte[] b = new byte[16];
            if (p.Length != 16) return null;
            for (int i = 0; i < 16; i++) if (!byte.TryParse(p[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b[i])) return null;
            return b;
        }

        public static string OldFile() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GHelper", "config.json"); }
    }
}
