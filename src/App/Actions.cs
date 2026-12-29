using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace BlazeButtons
{
    // Всё, что можно назначить кнопке: своё и из модулей.
    static class ActionBook
    {
        static readonly ActionItem[] First = { new ActionItem("Оверлей: показать, сменить, убрать", "monitor", "") },
            Last = { new ActionItem("Экранная клавиатура", "osk", ""), new ActionItem("Ничего не делать", "none", "") };
        public static readonly ActionItem[] Open = {
            new ActionItem("Открыть Steam", "launch", "steam://open/main"), new ActionItem("Steam Big Picture", "launch", "steam://open/bigpicture"),
            new ActionItem("Открыть Xbox", "launch", "xbox:"), new ActionItem("Диспетчер задач", "launch", "taskmgr.exe") };
        public static readonly ActionItem[] Keys = {
            new ActionItem("Game Bar (Win+G)", "keys", "Win+G"), new ActionItem("Переключить окно (Alt+Tab)", "keys", "Alt+Tab"),
            new ActionItem("Снимок экрана (Win+PrtSc)", "keys", "Win+PrintScreen"), new ActionItem("Рабочий стол (Win+D)", "keys", "Win+D"),
            new ActionItem("Весь экран (Alt+Enter)", "keys", "Alt+Enter"), new ActionItem("Закрыть окно (Alt+F4)", "keys", "Alt+F4"),
            new ActionItem("Громче", "keys", "VolumeUp"), new ActionItem("Тише", "keys", "VolumeDown"), new ActionItem("Без звука", "keys", "VolumeMute"),
            new ActionItem("Музыка: пауза", "keys", "MediaPlay"), new ActionItem("Esc", "keys", "Esc") };
        public static readonly List<ActionKind> Kinds = new List<ActionKind>();

        public static void Add(ActionKind k)
        {
            if (string.IsNullOrEmpty(k.Type) || k.Run == null || k.Items == null) throw new UserException("у действия нужны Type, Items и Run");
            if (Array.IndexOf(new string[] { "none", "launch", "keys", "osk", "monitor" }, k.Type) >= 0 || Find(k.Type) != null) throw new UserException("действие «" + k.Type + "» уже есть");
            Kinds.Add(k);
        }

        public static ActionKind Find(string type) { return Kinds.Find(delegate(ActionKind k) { return k.Type == type; }); }

        // Что модуль предлагает прямо сейчас. Если он ошибся, остальные действия всё равно можно назначить.
        public static List<ActionItem> Items(ActionKind k)
        {
            IList<ActionItem> got = Safe.Get("действия " + k.Type, k.Items, null);
            List<ActionItem> r = new List<ActionItem>();
            if (got != null) foreach (ActionItem i in got) if (i != null) { i.Title = i.Title ?? k.Type; i.Sub = i.Sub ?? ""; i.Value = i.Value ?? ""; r.Add(i); }
            return r;
        }

        // Действия без вкладки: свои и модулей.
        public static List<ActionItem> Program()
        {
            List<ActionItem> r = new List<ActionItem>(First);
            foreach (ActionKind k in Kinds) if (k.Tab == null) r.AddRange(Items(k));
            r.AddRange(Last);
            return r;
        }

        public static List<ActionItem> Simple() { List<ActionItem> r = Program(); r.RemoveAll(delegate(ActionItem i) { return i.Type == "none"; }); return r; }

        public static string Name(string type, string value)
        {
            value = value ?? "";
            List<ActionItem> all = new List<ActionItem>(First);
            all.AddRange(Last); all.AddRange(Open); all.AddRange(Keys);
            ActionKind kind = Find(type);
            if (kind != null) all.AddRange(Items(kind));
            foreach (ActionItem i in all) if (i.Type == type && i.Value == value) return kind != null && kind.Tab != null ? kind.Tab + ": " + i.Title : i.Title;
            if (type == "keys") return "Клавиши " + value;
            if (type == "launch") return value.IndexOf('\\') >= 0 ? "Открыть " + Path.GetFileNameWithoutExtension(value) : value;
            return kind != null ? "Уже удалено" : "Нужен выключенный модуль";
        }
    }

    static class Actions
    {
        public static Action ToggleMonitor = delegate { };
        public static Action<Action> OnWindow = delegate(Action a) { a(); };   // выполнить в потоке окна
        public static readonly List<Func<ButtonBinding, bool>> Interceptors = new List<Func<ButtonBinding, bool>>();

        public static void Run(ButtonBinding b, InputHub hub)
        {
            foreach (Func<ButtonBinding, bool> f in Interceptors.ToArray())
                try { if (f(b)) return; }
                catch (Exception e) { Log.Write("ОШИБКА", "Модуль, " + b.Name + ": " + e.Message); }
            string type = b.Action.Type, value = b.Action.Value;
            Log.Write("ДЕЙСТВИЕ", b.Name + ": " + type + " " + value);
            Thread t = new Thread(delegate()
            {
                try { Do(type, value, hub); }
                catch (Exception e) { Log.Write("ОШИБКА", b.Name + ": " + e.Message); }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public static void Do(string type, string value, InputHub hub)
        {
            if (type == "none") return;
            if (type == "launch") Launch(value);
            else if (type == "keys") SendChord(value, hub);
            else if (type == "osk") TouchKeyboard();
            else if (type == "monitor") OnWindow(ToggleMonitor);
            else
            {
                ActionKind k = ActionBook.Find(type);
                if (k == null) throw new UserException("действие «" + type + "» есть только в выключенном модуле");
                if (!k.OnWindow) { k.Run(value); return; }
                OnWindow(delegate
                {
                    try { k.Run(value); }
                    catch (Exception e) { Log.Write("ОШИБКА", "Действие " + type + ": " + e); }
                });
            }
        }

        public static void Launch(string target)
        {
            ProcessStartInfo p = new ProcessStartInfo(target);
            p.UseShellExecute = true;
            using (Process.Start(p)) { }
        }

        // Ждём, пока кнопка отпустит свои Win и Ctrl, иначе они смешаются с нашими нажатиями.
        public static void ReleaseMods(InputHub hub)
        {
            for (int i = 0; i < 50 && hub.HeldModKeys().Length > 0; i++) Thread.Sleep(10);
            foreach (int m in hub.HeldModKeys()) Native.Send(Native.Key(m, true));
        }

        static void SendChord(string text, InputHub hub)
        {
            int[] vks;
            if (!Keys2.TryParse(text, out vks)) throw new FormatException("непонятное сочетание: " + text);
            ReleaseMods(hub);
            List<Native.INPUT> seq = new List<Native.INPUT>();
            foreach (int v in vks) seq.Add(Native.Key(v, false));
            for (int i = vks.Length - 1; i >= 0; i--) seq.Add(Native.Key(vks[i], true));
            Native.Send(seq.ToArray());
        }

        static void TouchKeyboard()
        {
            if (ToggleTip()) return;
            string tip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), "microsoft shared\\ink\\TabTip.exe");
            if (File.Exists(tip))
            {
                Launch(tip);
                Thread.Sleep(500);
                if (ToggleTip()) return;
            }
            Log.Write("ДЕЙСТВИЕ", "Сенсорная клавиатура недоступна, открываю osk.exe");
            Launch("osk.exe");
        }

        static bool ToggleTip()
        {
            object o = null;
            try
            {
                o = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376")));
                ((ITipInvocation)o).Toggle(Native.GetDesktopWindow());
                return true;
            }
            catch (Exception e) { Log.Dbg("ДЕЙСТВИЕ", "TabTip: " + e.Message); return false; }
            finally { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
        }
    }
}
