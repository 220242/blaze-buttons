// Модуль кнопок целиком и программа без него. Сигналы ненастоящие, ожидания настоящие.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using BlazeButtons.Blaze7;

namespace BlazeButtons
{
    static partial class Tests
    {
        class FakeInput : IInput
        {
            public readonly List<ButtonBinding> All = new List<ButtonBinding>();
            public readonly List<string> Ran = new List<string>();
            public Action<ButtonBinding, bool> Changed;
            public string Classes;
            public IList<ButtonBinding> List { get { return All; } }
            public void Save() { }
            public void Start(string classes, Action<ButtonBinding, bool> changed) { Classes = classes; Changed = changed; }
            public void Run(ButtonBinding b) { lock (Ran) Ran.Add(b.Id); }
            public void Choose(ButtonBinding b, ButtonSetup s) { }
            public event Action<string, byte[]> Report = delegate { };
            public event Action<string, IDictionary<string, string>> Wmi = delegate { };
            public void Send(string device, byte[] r) { Report(device, r); }
            public void Send(string cls, IDictionary<string, string> p) { Wmi(cls, p); }
            public ButtonBinding this[string id] { get { return All.Find(delegate(ButtonBinding b) { return b.Id == id; }); } }
            public string Take(int ms) { DateTime end = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(10); } lock (Ran) { string s = string.Join(",", Ran.ToArray()); Ran.Clear(); return s; } }
        }

        static void ButtonTests()
        {
            string home = Path.Combine(Path.GetTempPath(), "bb-btn-" + Guid.NewGuid());
            Directory.CreateDirectory(home);
            MainForm form = new MainForm(home, false, false, false);
            form.Show(); Application.DoEvents();
            Check(form.Titles == "Оверлей|Устройство|Настройки|Модули" && form.Buttons.Count == 0 && form.Failed == "", "программа без модулей: " + form.Titles);
            FakeInput input = new FakeInput();
            object hub = form.Services.Find(delegate(object o) { return o is IInput; });
            form.Services.Remove(hub); form.Services.Add(input);
            ModuleFile file = new ModuleFile(); file.File = "Buttons.dll";
            ButtonsModule m = new ButtonsModule(); file.Module = m; file.Host = new ModuleHost(form, file, home); file.Running = true;
            m.Start(file.Host);
            Check(input.All.Count == 7 && input.Classes.Contains("Acer") && form.Titles.EndsWith("|Кнопки"), "модуль кнопок запущен");

            input["combo"].Action.Type = "none"; input["morehold"].Action.Type = "none";
            foreach (string id in new string[] { "game", "gamehold", "more", "keyboard", "mode" }) { input.Changed(input[id], true); Check(input.Take(0) == id, "сразу срабатывает " + id); if (id == "more") input.Changed(input[id], false); }
            Check(input.Take(400) == "", "лишнего не срабатывает");
            input["combo"].Action.Type = "osk"; input["morehold"].Action.Type = "osk";
            input.Changed(input["more"], true); input.Changed(input["keyboard"], true); input.Changed(input["more"], false);
            Check(input.Take(1000) == "combo", "вместе");
            input.Changed(input["more"], true); Check(input.Take(1000) == "morehold", "удержание"); input.Changed(input["more"], false); Check(input.Take(400) == "", "после удержания тихо");
            input.Changed(input["more"], true); input.Changed(input["more"], false); Check(input.Take(1000) == "more", "короткое нажатие");
            input.Changed(input["keyboard"], true); Check(input.Take(500) == "keyboard", "клавиатура отдельно");

            IConsole console = null; foreach (object o in form.Services) if (o is IConsole) console = (IConsole)o;
            int mode = 0; bool? mouse = null; console.ModeChanged += delegate { mode = console.Mode; }; console.PadChanged += delegate(bool x) { mouse = x; };
            Dictionary<string, string> ev = new Dictionary<string, string>(); ev["EventDetail"] = "01-13-00-00-00-00-00-00";
            input.Send("IP3_WMIEvent", ev); input.Take(100); Check(mode == 0x13 && console.Sure, "режим дошёл до программы");
            console.SetMode(5); Check(console.Mode == 0x13, "незнакомый режим не принимается");
            byte[] st = Pad(0, 6); st[0] = 3;
            input.Send(Blaze.PadDevice, Pad(0, 2)); input.Send(Blaze.PadDevice, st); input.Take(600); Check(mouse == true, "стики в режиме мыши");
            form.Quit(); Application.DoEvents();
            try { Directory.Delete(home, true); } catch (IOException) { }

            string was = Machine.Name;
            Machine.Name = "Acer Nitro Blaze 7 GN771";
            Check(Machine.Fits("Acer Nitro Blaze 7") && Machine.Fits("") && Machine.Fits(null) && !Machine.Fits("ASUS ROG Ally") && !Machine.Fits("Acer Nitro Blaze 8"), "модуль для этого устройства");
            Machine.Name = "Valve Jupiter";
            ModuleLoader l = new ModuleLoader(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "modules"), new List<ModuleChoice>());
            Check(!Named(l, "Buttons.dll").Want && !Named(l, "Power.dll").Want && Named(l, "Macros.dll").Want && Named(l, "Modes.dll").Want, "на другом устройстве выключены только «Кнопки» и «Мощность»");
            Machine.Name = was; Check(Machine.Fits("что угодно") == (was == ""), "неизвестная модель не мешает");
        }
    }
}
