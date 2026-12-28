// Функции драйвера AMD через библиотеку ADLX. Порядок методов взят из заголовков ADLX SDK 2.0
// (GPUOpen-LibrariesAndSDKs/ADLX). Этот код работает только в отдельном процессе: ошибка внутри чужой библиотеки не закроет программу.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace BlazeButtons.Amd
{
    // Одна функция драйвера, как её описал драйвер.
    public class Feature
    {
        public bool Ok, On;            // Ok: драйвер её поддерживает
        public int[] Values = new int[0];
        public int this[int i] { get { return i < Values.Length ? Values[i] : -1; } }
    }

    // limit: предел FPS. frames: AFMF, modes: его режимы. chill: наименьший и наибольший FPS. lag: Anti-Lag. sharp: резкость. vari: уровень Vari-Bright.
    public class State
    {
        public static readonly string[] Names = { "limit", "frames", "modes", "chill", "lag", "sharp", "vari" };
        readonly Dictionary<string, Feature> all = new Dictionary<string, Feature>();
        public string Problem = "";    // пусто, если всё прочиталось и записалось

        public Feature this[string name] { get { Feature f; return all.TryGetValue(name, out f) ? f : new Feature(); } }

        // Строка от отдельного процесса: "=chill 1 0 30 60": поддерживается, выключена, значения. Остальное считаем сообщением об ошибке.
        public void Take(string line)
        {
            string[] p = line.Split(' ');
            if (!line.StartsWith("=") || p.Length < 3 || Array.IndexOf(Names, p[0].Substring(1)) < 0) { if (Problem == "") Problem = line; return; }
            Feature f = new Feature();
            f.Ok = p[1] == "1"; f.On = p[2] == "1"; f.Values = new int[p.Length - 3];
            for (int i = 3; i < p.Length; i++) f.Values[i - 3] = int.Parse(p[i], CultureInfo.InvariantCulture);
            all[p[0].Substring(1)] = f;
        }
    }

    static class Driver
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string name, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr lib, string name);

        struct Range { public int Min, Max, Step; }
        delegate int Init(ulong version, out IntPtr system);
        delegate int Terminate();
        delegate int Call(IntPtr self);
        delegate uint Count(IntPtr self);
        delegate int GetPtr(IntPtr self, out IntPtr result);
        delegate int GetFor(IntPtr self, IntPtr target, out IntPtr result);
        delegate int GetAt(IntPtr self, uint index, out IntPtr result);
        delegate int GetInt(IntPtr self, out int result);
        delegate int GetBool(IntPtr self, out byte result);
        delegate int GetRange(IntPtr self, out Range result);
        delegate int SetInt(IntPtr self, int value);
        delegate int SetBool(IntPtr self, byte value);
        delegate int Query(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr result);

        static T Method<T>(IntPtr o, int index) where T : class
        {
            IntPtr f = Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), index * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(f, typeof(T));
        }

        static bool Ok(int r) { return r >= 0 && r <= 2; }
        static void Need(int r, string what) { if (!Ok(r)) throw new InvalidOperationException(what + ": код " + r); }
        static bool Flag(IntPtr o, int index) { byte b; return Ok(Method<GetBool>(o, index)(o, out b)) && b != 0; }
        static int Number(IntPtr o, int index) { int v; return Ok(Method<GetInt>(o, index)(o, out v)) ? v : -1; }
        static IntPtr For(IntPtr o, int index, IntPtr target) { IntPtr x; return Ok(Method<GetFor>(o, index)(o, target, out x)) ? x : IntPtr.Zero; }

        static Dictionary<string, string> asked;
        static Dictionary<string, string> said;
        static string error;

        static void Set(int r, string what) { if (!Ok(r) && error == null) error = "Драйвер не изменил " + what + ", код " + r; }

        // Первая видеокарта или экран, где функция есть, и отвечает за всех.
        static void Say(string name, bool ok, bool on, params int[] values)
        {
            string was;
            if (said.TryGetValue(name, out was) && (was.StartsWith("1") || !ok)) return;
            string s = (ok ? "1 " : "0 ") + (on ? "1" : "0");
            foreach (int v in values) s += " " + v.ToString(CultureInfo.InvariantCulture);
            said[name] = s;
        }

        // Что просят: 1, 0 или "!" (переключить). null: не трогать.
        internal static bool? Wanted(string value, bool now) { return value == null ? (bool?)null : value == "!" ? !now : value == "1"; }
        static string Ask(string name) { string s; return asked.TryGetValue(name, out s) ? s : null; }
        static bool Ask(string name, out int v) { v = 0; return int.TryParse(Ask(name) ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out v); }

        // args: имя=значение, например chill=1, chillmin=40, sharpness=60. Без них только читает.
        public static void Work(TextWriter w, string[] args)
        {
            asked = new Dictionary<string, string>(); said = new Dictionary<string, string>(); error = null;
            foreach (string a in args) { int i = a.IndexOf('='); if (i > 0) asked[a.Substring(0, i)] = a.Substring(i + 1); }
            IntPtr lib = LoadLibraryEx("amdadlx64.dll", IntPtr.Zero, 0x800);   // только из System32
            if (lib == IntPtr.Zero) throw new InvalidOperationException("Драйвер AMD не найден, код " + Marshal.GetLastWin32Error());
            IntPtr init = GetProcAddress(lib, "ADLXInitialize"), stop = GetProcAddress(lib, "ADLXTerminate");
            if (init == IntPtr.Zero || stop == IntPtr.Zero) throw new InvalidOperationException("В библиотеке AMD нет нужных функций");
            IntPtr system, gpus, gpu, s3d;
            Need(((Init)Marshal.GetDelegateForFunctionPointer(init, typeof(Init)))(2UL << 48 | 125, out system), "Запуск библиотеки AMD");
            Need(Method<GetPtr>(system, 1)(system, out gpus), "Список видеокарт");
            Need(Method<GetPtr>(system, 7)(system, out s3d), "Настройки графики");
            uint n = Method<Count>(gpus, 3)(gpus);
            for (uint i = 0; i < n; i++)
            {
                if (!Ok(Method<GetAt>(gpus, 11)(gpus, i, out gpu)) || gpu == IntPtr.Zero) continue;
                Limit(For(s3d, 9, gpu));
                ChillAndLag(For(s3d, 4, gpu), For(s3d, 3, gpu));
                Sharp(For(s3d, 6, gpu));
            }
            Frames(s3d);
            Vari(system);
            foreach (KeyValuePair<string, string> p in said) w.WriteLine("=" + p.Key + " " + p.Value);
            if (error != null) w.WriteLine(error);
            ((Terminate)Marshal.GetDelegateForFunctionPointer(stop, typeof(Terminate)))();
        }

        static int Fit(IntPtr x, int range, int v)
        {
            Range r;
            return Ok(Method<GetRange>(x, range)(x, out r)) && r.Max > r.Min ? Math.Max(r.Min, Math.Min(r.Max, v)) : v;
        }

        static void Limit(IntPtr x)
        {
            if (x == IntPtr.Zero || !Flag(x, 3)) { Say("limit", false, false); return; }
            bool? on = Wanted(Ask("limit"), Flag(x, 4));
            int v;
            if (on != null) Set(Method<SetBool>(x, 7)(x, (byte)(on.Value ? 1 : 0)), "ограничение FPS");
            if (Ask("limitfps", out v)) Set(Method<SetInt>(x, 8)(x, Fit(x, 5, v)), "предел FPS");
            Say("limit", true, Flag(x, 4), Number(x, 6));
        }

        // Вместе они не работают, поэтому включение одного выключает другое.
        static void ChillAndLag(IntPtr chill, IntPtr lag)
        {
            bool c = chill != IntPtr.Zero && Flag(chill, 3), l = lag != IntPtr.Zero && Flag(lag, 3);
            bool? wantChill = c ? Wanted(Ask("chill"), Flag(chill, 4)) : null, wantLag = l ? Wanted(Ask("lag"), Flag(lag, 4)) : null;
            if (wantLag == true && c && Flag(chill, 4)) wantChill = false;
            else if (wantChill == true && l && Flag(lag, 4)) wantLag = false;
            // Сначала выключаем, потом включаем.
            for (int pass = 0; pass < 2; pass++)
            {
                if (wantChill == (pass == 1)) Set(Method<SetBool>(chill, 8)(chill, (byte)pass), "Chill");
                if (wantLag == (pass == 1)) Set(Method<SetBool>(lag, 5)(lag, (byte)pass), "Anti-Lag");
            }
            int lo, hi;
            if (c && Ask("chillmin", out lo))
            {
                lo = Fit(chill, 5, lo);
                if (Number(chill, 7) < lo) Set(Method<SetInt>(chill, 10)(chill, lo), "верхний FPS Chill");
                Set(Method<SetInt>(chill, 9)(chill, lo), "нижний FPS Chill");
            }
            if (c && Ask("chillmax", out hi))
            {
                hi = Fit(chill, 5, hi);
                if (Number(chill, 6) > hi) Set(Method<SetInt>(chill, 9)(chill, hi), "нижний FPS Chill");
                Set(Method<SetInt>(chill, 10)(chill, hi), "верхний FPS Chill");
            }
            if (c) Say("chill", true, Flag(chill, 4), Number(chill, 6), Number(chill, 7)); else Say("chill", false, false);
            Say("lag", l, l && Flag(lag, 4));
        }

        static void Sharp(IntPtr x)
        {
            if (x == IntPtr.Zero || !Flag(x, 3)) { Say("sharp", false, false); return; }
            bool? on = Wanted(Ask("sharp"), Flag(x, 4));
            int v;
            if (on != null) Set(Method<SetBool>(x, 7)(x, (byte)(on.Value ? 1 : 0)), "резкость");
            if (Ask("sharpness", out v)) Set(Method<SetInt>(x, 8)(x, Fit(x, 5, v)), "степень резкости");
            Say("sharp", true, Flag(x, 4), Number(x, 6));
        }

        // Общая для всех видеокарт. Режимы появились в драйвере позже самой функции.
        public static readonly string[] ModeKeys = { "quality", "search", "fast", "algorithm" };
        static readonly int[] ModeGet = { 10, 8, 12, 6 };

        static void Frames(IntPtr s3d)
        {
            IntPtr s1, x, y;
            if (!Ok(Method<Query>(s3d, 2)(s3d, "IADLX3DSettingsServices1", out s1)) || s1 == IntPtr.Zero || !Ok(Method<GetPtr>(s1, 17)(s1, out x)) || x == IntPtr.Zero || !Flag(x, 3)) { Say("frames", false, false); Say("modes", false, false); return; }
            bool? on = Wanted(Ask("frames"), Flag(x, 4));
            if (on != null) Set(Method<SetBool>(x, 5)(x, (byte)(on.Value ? 1 : 0)), "генерацию кадров");
            Say("frames", true, Flag(x, 4));
            if (!Ok(Method<Query>(x, 2)(x, "IADLX3DAMDFluidMotionFrames1", out y)) || y == IntPtr.Zero) { Say("modes", false, false); return; }
            int[] now = new int[ModeKeys.Length];
            for (int i = 0; i < now.Length; i++)
            {
                int v;
                if (Ask(ModeKeys[i], out v)) Set(Method<SetInt>(y, ModeGet[i] + 1)(y, v), "режим генерации кадров");
                now[i] = Number(y, ModeGet[i]);
            }
            Say("modes", true, false, now);
        }

        static void Vari(IntPtr system)
        {
            IntPtr services, list, screen;
            Say("vari", false, false);
            if (!Ok(Method<GetPtr>(system, 3)(system, out services)) || services == IntPtr.Zero || !Ok(Method<GetPtr>(services, 4)(services, out list)) || list == IntPtr.Zero) return;
            uint n = Method<Count>(list, 3)(list);
            for (uint i = 0; i < n; i++)
            {
                if (!Ok(Method<GetAt>(list, 11)(list, i, out screen)) || screen == IntPtr.Zero) continue;
                IntPtr x = For(services, 19, screen);
                if (x == IntPtr.Zero || !Flag(x, 3)) continue;
                bool? on = Wanted(Ask("vari"), Flag(x, 4));
                int v;
                if (on != null) Set(Method<SetBool>(x, 5)(x, (byte)(on.Value ? 1 : 0)), "Vari-Bright");
                if (Ask("varilevel", out v) && v >= 0 && v < 5) Set(Method<Call>(x, 11 + v)(x), "уровень Vari-Bright");
                int level = -1;
                for (int k = 0; k < 5; k++) if (level < 0 && Flag(x, 6 + k)) level = k;
                Say("vari", true, Flag(x, 4), level);
            }
        }
    }
}
