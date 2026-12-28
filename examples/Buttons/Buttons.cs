// Пример модуля кнопок для своего устройства. Здесь две кнопки: F13 и записанная человеком.
// Модуль кнопок в программе работает один: на своём устройстве выключите встроенный «Кнопки».
using System;
using System.Collections.Generic;
using System.Reflection;
using BlazeButtons;

[assembly: AssemblyTitle("Кнопки моего устройства")]
[assembly: AssemblyDescription("Пример: две кнопки с назначаемыми действиями")]
[assembly: AssemblyCompany("Ваше имя")]
[assembly: AssemblyTrademark("")]   // модель, например "ASUS ROG Ally": на других устройствах модуль покажут как неподходящий
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

public class MyButtons : BlazeButtons.Module
{
    public override string Id { get { return "mybuttons"; } }

    public override void Start(IHost host)
    {
        IInput input = host.Find<IInput>();
        Trigger f13 = new Trigger();
        f13.Type = "key"; f13.Vk = 0x7C;
        ButtonBinding[] mine = { Get(input, "my-left", "Левая", f13), Get(input, "my-right", "Правая", null) };
        host.AddPage(Glyph.Buttons, new MyPage(host, input, mine));
        // changed приходит из других потоков. Удержания и сочетания можно собрать здесь же.
        input.Start(null, delegate(ButtonBinding b, bool down) { if (down) input.Run(b); });
    }

    // Кнопка и её действие хранятся в настройках программы. Добавляем, только если её ещё нет.
    static ButtonBinding Get(IInput input, string id, string name, Trigger signal)
    {
        foreach (ButtonBinding x in input.List) if (x.Id == id) return x;
        ButtonBinding b = new ButtonBinding();
        b.Id = id; b.Name = name; b.Trigger = signal;
        b.Action = new ButtonAction(); b.Action.Type = "none"; b.Action.Value = "";
        input.List.Add(b);
        return b;
    }

    class MyPage : Page
    {
        readonly List<Choice> rows = new List<Choice>();

        public MyPage(IHost host, IInput input, ButtonBinding[] mine) : base("Кнопки")
        {
            Action show = delegate { for (int i = 0; i < mine.Length; i++) { rows[i].Text = mine[i].Name + ": " + host.ActionName(mine[i].Action.Type, mine[i].Action.Value); rows[i].Invalidate(); } };
            foreach (ButtonBinding each in mine)
            {
                ButtonBinding b = each;
                Choice c = new Choice();
                c.Click += delegate { input.Choose(b, new ButtonSetup()); };   // окно выбора действия и записи сигнала уже готово
                rows.Add(c); Controls.Add(c);
            }
            show();
            host.ButtonsChanged += show;
        }

        protected override void Arrange(int width, int height)
        {
            for (int i = 0; i < rows.Count; i++) Put(rows[i], 0, Ui.Px(80 + 64 * i), Math.Min(width, Ui.Px(560)), Ui.Px(52));
        }
    }
}
