// Чем игра рисует (DirectX, Vulkan, OpenGL) и запасной вывод оверлея через RivaTuner Statistics Server.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BlazeButtons
{
    // Определяем по библиотекам, которые загрузила игра, и по тому, какие события кадров от неё идут. В игру ничего не внедряем.
    static class GameApi
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll", SetLastError = true)] static extern bool EnumProcessModulesEx(IntPtr process, [Out] IntPtr[] modules, uint bytes, out uint needed, uint filter);
        [DllImport("psapi.dll", CharSet = CharSet.Unicode)] static extern uint GetModuleFileNameEx(IntPtr process, IntPtr module, StringBuilder name, uint size);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        // Монопольный полный экран DirectX: обычные окна поверх такой игры не видны.
        public static bool Exclusive()
        {
            int s;
            return SHQueryUserNotificationState(out s) == 0 && s == 3;
        }

        static readonly string[] VulkanDrivers = { "amdvlk64.dll", "amdvlk32.dll", "nvoglv64.dll", "nvoglv32.dll", "igvk64.dll", "igvk32.dll" };
        static readonly string[] Dx11Drivers = { "atidxx", "amdxx", "nvwgf2", "nvldumd", "igd10", "igd11" };

        // dxgi: кадры идут через DXGI (DirectX 10-12), иначе их видит только ядро. null, если не понять.
        public static string Guess(IList<string> paths, bool dxgi)
        {
            Dictionary<string, string> m = new Dictionary<string, string>();
            foreach (string p in paths) m[p.Substring(p.LastIndexOf('\\') + 1).ToLowerInvariant()] = p.ToLowerInvariant();
            Func<string, bool> has = delegate(string n) { return m.ContainsKey(n); };
            Func<string, bool> local = delegate(string n) { string p; return m.TryGetValue(n, out p) && !p.Contains("\\system32\\") && !p.Contains("\\syswow64\\"); };
            bool vulkan = has("vulkan-1.dll") && Array.Exists(VulkanDrivers, delegate(string n) { return has(n); }), dx11 = false;
            foreach (string n in m.Keys) if (Array.Exists(Dx11Drivers, delegate(string d) { return n.StartsWith(d); })) dx11 = true;
            // Прослойки, которые переводят DirectX в Vulkan, лежат рядом с игрой.
            if (vulkan && local("d3d12.dll")) return "VKD3D";
            if (vulkan && !dx11 && (local("d3d11.dll") || local("d3d9.dll") || local("d3d10core.dll"))) return "DXVK";
            // D3D12Core появляется, только когда игра действительно создала устройство DirectX 12.
            if (dxgi) return has("d3d12core.dll") ? "DX12" : vulkan && !dx11 ? "Vulkan" : has("d3d11.dll") ? "DX11" : has("d3d10.dll") || has("d3d10_1.dll") ? "DX10" : vulkan ? "Vulkan" : null;
            return vulkan ? "Vulkan" : has("opengl32.dll") && !has("d3d9.dll") ? "OpenGL" : has("d3d9.dll") ? "DX9" : has("opengl32.dll") ? "OpenGL"
                : has("d3d8.dll") ? "DX8" : has("d3d12core.dll") ? "DX12" : has("d3d11.dll") ? "DX11" : null;
        }

        static List<string> Modules(int pid, out string problem)
        {
            problem = "";
            List<string> l = new List<string>();
            IntPtr h = OpenProcess(0x0410, false, pid);   // QUERY_INFORMATION, VM_READ
            if (h == IntPtr.Zero) { problem = "игра не дала посмотреть свои библиотеки, код " + Marshal.GetLastWin32Error(); return l; }
            try
            {
                IntPtr[] all = new IntPtr[2048];
                uint need;
                if (!EnumProcessModulesEx(h, all, (uint)(all.Length * IntPtr.Size), out need, 3)) { problem = "список библиотек не прочитан, код " + Marshal.GetLastWin32Error(); return l; }
                StringBuilder s = new StringBuilder(600);
                for (int i = 0; i < Math.Min(all.Length, (int)need / IntPtr.Size); i++) if (GetModuleFileNameEx(h, all[i], s, 600) > 0) l.Add(s.ToString());
            }
            finally { CloseHandle(h); }
            return l;
        }

        static readonly object gate = new object();
        static int known, tries;
        static string name;
        static bool busy;
        static DateTime next;
        internal static Func<int, bool, string> Look = Read;   // заменяется при проверке без Windows

        // Ответ сразу, а чтение в фоне: игра загружает библиотеки не мгновенно, поэтому первое время перепроверяем.
        public static string Of(int pid, int source)
        {
            lock (gate)
            {
                if (pid != known) { known = pid; name = null; tries = 0; next = DateTime.MinValue; }
                if (pid == 0) return null;
                if (source != 0 && !busy && tries < 12 && DateTime.UtcNow >= next)
                {
                    busy = true; tries++;
                    next = DateTime.UtcNow.AddSeconds(tries < 4 ? 3 : 15);
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        string r = null;
                        try { r = Look(pid, source == 1); }
                        catch (Exception e) { Log.Write("API", e.Message); }
                        lock (gate)
                        {
                            busy = false;
                            if (pid != known || r == null || r == name) return;
                            name = r;
                            Log.Write("API", Native.ProcessName(pid) + ": " + r + ", кадры " + (source == 1 ? "DXGI" : "ядра"));
                        }
                    });
                }
                return name;
            }
        }

        static string lastProblem;

        static string Read(int pid, bool dxgi)
        {
            string r = Rtss.ApiOf(pid);
            if (r != null) return r;
            string problem;
            List<string> m = Modules(pid, out problem);
            r = Guess(m, dxgi);
            if (r == null)
            {
                if (problem == "") problem = "по библиотекам не понять (" + m.Count + ")";
                if (problem != lastProblem) Log.Write("API", lastProblem = problem);
            }
            return r;
        }
    }

    // RTSS рисует внутри кадра игры, поэтому его текст виден и в монопольном полном экране.
    // Мы только кладём строку в его общую память, как это делают HWiNFO и CapFrameX.
    static class Rtss
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr MapViewOfFile(IntPtr map, uint access, uint high, uint low, UIntPtr size);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        const string Owner = "BlazeButtons";
        static readonly string[] Apis = { null, "OpenGL", "DDraw", "DX8", "DX9", "DX9", "DX10", "DX11", "DX12", "DX12", "Vulkan" };
        static bool shown;

        // Память открываем на каждый вызов: RTSS могли закрыть или перезапустить.
        static bool With(Func<IntPtr, bool> work)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return false;
            IntPtr map = OpenFileMapping(0xF001F, false, "RTSSSharedMemoryV2");
            if (map == IntPtr.Zero) return false;
            IntPtr p = IntPtr.Zero;
            try
            {
                p = MapViewOfFile(map, 0xF001F, 0, 0, UIntPtr.Zero);
                return p != IntPtr.Zero && Valid(p) && work(p);
            }
            finally { if (p != IntPtr.Zero) UnmapViewOfFile(p); CloseHandle(map); }
        }

        static bool Valid(IntPtr p) { return Marshal.ReadInt32(p, 0) == 0x52545353 && Marshal.ReadInt32(p, 4) >= 0x00020000; }

        public static bool Running() { return With(delegate { return true; }); }

        public static string ApiOf(int pid)
        {
            string r = null;
            With(delegate(IntPtr p) { r = FindApi(p, pid); return true; });
            return r;
        }

        internal static string FindApi(IntPtr p, int pid)
        {
            int size = Marshal.ReadInt32(p, 8), at = Marshal.ReadInt32(p, 12), n = Marshal.ReadInt32(p, 16);
            for (int i = 0; i < n; i++)
            {
                if (Marshal.ReadInt32(p, at + i * size) != pid) continue;
                int api = Marshal.ReadInt32(p, at + i * size + 264) & 0xFFFF;
                return api < Apis.Length ? Apis[api] : null;
            }
            return null;
        }

        public static bool Show(string text)
        {
            bool ok = With(delegate(IntPtr p) { return Write(p, text); });
            if (ok) shown = true;
            return ok;
        }

        public static void Clear()
        {
            if (!shown) return;
            shown = false;
            With(delegate(IntPtr p) { return Write(p, null); });
        }

        // Своё место в списке строк RTSS. null освобождает его.
        internal static unsafe bool Write(IntPtr p, string text)
        {
            int version = Marshal.ReadInt32(p, 4), size = Marshal.ReadInt32(p, 20), at = Marshal.ReadInt32(p, 24), n = Marshal.ReadInt32(p, 28);
            int slot = 0;
            for (int i = 1; i < n && slot == 0; i++) if (Text(p, at + i * size + 256) == Owner) slot = i;   // место 0 занимает сам RTSS
            if (slot == 0 && text == null) return true;
            for (int i = 1; i < n && slot == 0; i++) if (Marshal.ReadByte(p, at + i * size + 256) == 0) slot = i;
            if (slot == 0) return false;
            int entry = at + slot * size;
            bool locks = version >= 0x0002000E;
            if (locks)
            {
                int k = 0;
                while (Interlocked.CompareExchange(ref *(int*)(p + 36), 1, 0) != 0) { if (++k > 20) return true; Thread.Sleep(1); }   // занято: обновим в следующий раз
            }
            try
            {
                Put(p, entry + 256, text == null ? "" : Owner, 256);
                bool big = version >= 0x00020007;
                Put(p, entry, big || text == null ? "" : text, 256);
                if (big) Put(p, entry + 512, text ?? "", 4096);
                Marshal.WriteInt32(p, 32, Marshal.ReadInt32(p, 32) + 1);   // просим перерисовать
            }
            finally { if (locks) Marshal.WriteInt32(p, 36, 0); }
            return true;
        }

        static string Text(IntPtr p, int at)
        {
            StringBuilder s = new StringBuilder();
            for (int i = 0; i < 255; i++) { byte b = Marshal.ReadByte(p, at + i); if (b == 0) break; s.Append((char)b); }
            return s.ToString();
        }

        static void Put(IntPtr p, int at, string s, int room)
        {
            byte[] b = Encoding.ASCII.GetBytes(s);
            int n = Math.Min(b.Length, room - 1);
            Marshal.Copy(b, 0, p + at, n);
            Marshal.WriteByte(p, at + n, 0);
        }
    }
}
