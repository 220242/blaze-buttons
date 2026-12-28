// Датчики видеокарты AMD через библиотеку ADLX. Ограничение FPS и AFMF оставлены здесь для модуля «Игра» 5.1, теперь ими занимается модуль «AMD».
// Порядок методов взят из заголовков ADLX SDK 2.0 (GPUOpen-LibrariesAndSDKs/ADLX). Работает в отдельном процессе:
// ошибка внутри чужой библиотеки тогда не закроет программу.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace BlazeButtons
{
    public class AmdState
    {
        public bool LimitOk, LimitOn, FramesOk, FramesOn;
        public int Fps;
        public string Problem = "";   // пусто, если всё прочиталось и записалось

        public void Take(string line)
        {
            string[] p = line.Split(' ');
            if (p[0] == "=limit") { LimitOk = p[1] == "1"; LimitOn = p[2] == "1"; Fps = int.Parse(p[3], CultureInfo.InvariantCulture); }
            else if (p[0] == "=frames") { FramesOk = p[1] == "1"; FramesOn = p[2] == "1"; }
            else Problem = line;
        }
    }

    public static class Adlx
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string name, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr lib, string name);

        delegate int Init(ulong version, out IntPtr system);
        delegate int Terminate();
        delegate int GetPtr(IntPtr self, out IntPtr result);
        delegate int GetFor(IntPtr self, IntPtr gpu, out IntPtr result);
        delegate int GetAt(IntPtr self, uint index, out IntPtr result);
        delegate int GetInt(IntPtr self, out int result);
        delegate int GetDouble(IntPtr self, out double result);
        delegate int GetBool(IntPtr self, out byte result);
        delegate int SetInt(IntPtr self, int value);
        delegate int SetBool(IntPtr self, byte value);
        delegate int Query(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr result);
        delegate int Release(IntPtr self);

        static T Method<T>(IntPtr o, int index) where T : class
        {
            IntPtr f = Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), index * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(f, typeof(T));
        }

        static bool Ok(int r) { return r >= 0 && r <= 2; }
        static void Free(IntPtr o) { if (o != IntPtr.Zero) Method<Release>(o, 1)(o); }
        static void Check(int r, string what) { if (!Ok(r)) throw new InvalidOperationException(what + ": код " + r); }

        static bool Flag(IntPtr o, int index) { byte b; return Ok(Method<GetBool>(o, index)(o, out b)) && b != 0; }

        // Дочерний процесс. args: limit=0 или limit=<FPS>, frames=0/1. Без них только читает.
        public static void Work(TextWriter w, string[] args)
        {
            try { Work2(w, args); }
            catch (Exception e) { w.WriteLine(e.Message); }
        }

        static void Work2(TextWriter w, string[] args)
        {
            IntPtr lib = LoadLibraryEx("amdadlx64.dll", IntPtr.Zero, 0x800);   // только из System32
            if (lib == IntPtr.Zero) throw new InvalidOperationException("библиотека AMD не найдена, код " + Marshal.GetLastWin32Error());
            IntPtr init = GetProcAddress(lib, "ADLXInitialize"), stop = GetProcAddress(lib, "ADLXTerminate");
            if (init == IntPtr.Zero || stop == IntPtr.Zero) throw new InvalidOperationException("в библиотеке AMD нет нужных функций");
            IntPtr system, gpus, gpu, s3d, s1, x;
            Check(((Init)Marshal.GetDelegateForFunctionPointer(init, typeof(Init)))(2UL << 48 | 125, out system), "запуск библиотеки AMD");
            Check(Method<GetPtr>(system, 1)(system, out gpus), "список видеокарт");
            Check(Method<GetAt>(gpus, 11)(gpus, 0, out gpu), "видеокарта");
            Check(Method<GetPtr>(system, 7)(system, out s3d), "настройки графики");
            if (Array.IndexOf(args, "watch") >= 0) { Watch(w, system, gpu); return; }
            string error = null;

            if (Ok(Method<GetFor>(s3d, 9)(s3d, gpu, out x)) && x != IntPtr.Zero)
            {
                foreach (string a in args)
                {
                    if (!a.StartsWith("limit=")) continue;
                    int fps = int.Parse(a.Substring(6), CultureInfo.InvariantCulture);
                    int r = Method<SetBool>(x, 7)(x, (byte)(fps > 0 ? 1 : 0));
                    if (Ok(r) && fps > 0) r = Method<SetInt>(x, 8)(x, fps);
                    if (!Ok(r)) error = "Драйвер не изменил ограничение FPS, код " + r;
                }
                int now;
                Method<GetInt>(x, 6)(x, out now);
                w.WriteLine("=limit " + (Flag(x, 3) ? 1 : 0) + " " + (Flag(x, 4) ? 1 : 0) + " " + now);
                Free(x);
            }
            if (Ok(Method<Query>(s3d, 2)(s3d, "IADLX3DSettingsServices1", out s1)) && s1 != IntPtr.Zero)
            {
                if (Ok(Method<GetPtr>(s1, 17)(s1, out x)) && x != IntPtr.Zero)
                {
                    foreach (string a in args)
                    {
                        if (!a.StartsWith("frames=")) continue;
                        int r = Method<SetBool>(x, 5)(x, (byte)(a == "frames=1" ? 1 : 0));
                        if (!Ok(r)) error = "Драйвер не изменил генерацию кадров, код " + r;
                    }
                    w.WriteLine("=frames " + (Flag(x, 3) ? 1 : 0) + " " + (Flag(x, 4) ? 1 : 0));
                    Free(x);
                }
                Free(s1);
            }
            if (error != null) w.WriteLine(error);
            Free(s3d); Free(gpu); Free(gpus);
            ((Terminate)Marshal.GetDelegateForFunctionPointer(stop, typeof(Terminate)))();
        }

        // Раз в секунду сообщает о видеокарте. Выходит вместе с программой: тогда закрывается ввод.
        static void Watch(TextWriter w, IntPtr system, IntPtr gpu)
        {
            System.Threading.Thread t = new System.Threading.Thread(delegate() { Stream i = Console.OpenStandardInput(); while (i.ReadByte() >= 0) { } Environment.Exit(0); });
            t.IsBackground = true; t.Start();
            IntPtr perf, m;
            int total;
            Check(Method<GetPtr>(system, 9)(system, out perf), "показатели видеокарты");
            if (!Ok(Method<GetInt>(gpu, 11)(gpu, out total))) total = 0;
            for (; ; )
            {
                int r = Method<GetFor>(perf, 18)(perf, gpu, out m);
                if (Ok(r) && m != IntPtr.Zero)
                {
                    w.WriteLine("=gpu " + Real(m, 4, true) + " " + Whole(m, 5) + " " + Real(m, 7, false) + " " + Real(m, 9, false) + " " + Whole(m, 12) + " " + (total > 0 ? total.ToString() : "-") + " " + Whole(m, 6) + " " + Whole(m, 11));
                    Free(m);
                }
                else { w.WriteLine("показатели недоступны, код " + r); return; }
                System.Threading.Thread.Sleep(1000);
            }
        }

        static string Real(IntPtr o, int index, bool zero)
        {
            double v;
            return Ok(Method<GetDouble>(o, index)(o, out v)) && (v > 0 || zero) ? v.ToString("0.0", CultureInfo.InvariantCulture) : "-";
        }

        static string Whole(IntPtr o, int index)
        {
            int v;
            return Ok(Method<GetInt>(o, index)(o, out v)) && v > 0 ? v.ToString(CultureInfo.InvariantCulture) : "-";
        }

        // Вызывается не из окна: занимает доли секунды, при сбое до 15 секунд.
        public static AmdState Run(string exe, string args)
        {
            AmdState s = new AmdState();
            try
            {
                ProcessStartInfo i = new ProcessStartInfo(exe, "--adlx " + args);
                i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardOutput = true; i.StandardOutputEncoding = Encoding.UTF8;
                using (Process p = Process.Start(i))
                {
                    p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e) { if (!string.IsNullOrEmpty(e.Data)) lock (s) s.Take(e.Data); };
                    p.BeginOutputReadLine();
                    if (!p.WaitForExit(15000)) { p.Kill(); s.Problem = "библиотека AMD не ответила"; }
                    else
                    {
                        p.WaitForExit();
                        if (p.ExitCode != 0) s.Problem = "библиотека AMD остановилась с ошибкой " + p.ExitCode.ToString("X");
                    }
                }
            }
            catch (Exception e) { s.Problem = e.Message; }
            Log.Write("AMD", (args == "" ? "чтение" : args) + ": ограничение FPS " + Word(s.LimitOk, s.LimitOn) + " " + s.Fps + ", генерация кадров " + Word(s.FramesOk, s.FramesOn) + (s.Problem == "" ? "" : ", " + s.Problem));
            return s;
        }

        static string Word(bool ok, bool on) { return !ok ? "недоступно" : on ? "включено" : "выключено"; }
    }
}
