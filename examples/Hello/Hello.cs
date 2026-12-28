// Пример модуля: страница, действие для кнопки, показатель оверлея и настройки.
using System;
using System.Drawing;
using System.Windows.Forms;
using BlazeButtons;

[assembly: System.Reflection.AssemblyTitle("Пример")]                          // название в списке модулей
[assembly: System.Reflection.AssemblyDescription("Считает нажатия кнопки")]    // что он делает
[assembly: System.Reflection.AssemblyCompany("Ваше имя")]                      // автор
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

public class HelloSettings { public int Count { get; set; } }

public class HelloModule : Module
{
    IHost host;
    HelloSettings settings;
    HelloPage page;

    public override string Id { get { return "hello"; } }    // имя папки с настройками: data\hello

    public override void Start(IHost h)
    {
        host = h;
        settings = host.Load<HelloSettings>();
        page = new HelloPage(settings, delegate { settings.Count = 0; Changed(); });
        host.AddPage(Glyph.Chart, page);
        host.AddAction("hello.count", "Пример: посчитать нажатие", delegate
        {
            settings.Count++;
            Changed();
            host.Note("Нажатий: " + settings.Count, Ui.Good);
        });
        host.AddMetric("count", "Нажатия из примера", "ПРИМЕР", "шт", delegate { return settings.Count.ToString(); });
    }

    void Changed() { host.Save(settings); page.Fill(); }
}

class HelloPage : Page
{
    readonly HelloSettings settings;
    readonly Card card = new Card();
    readonly Caption text = new Caption("", 26, true, Ui.Text, false);
    readonly Btn reset;

    public HelloPage(HelloSettings s, Action clear) : base("Пример")
    {
        settings = s;
        reset = new Btn("Обнулить", Look.Primary, clear);
        card.Controls.Add(text); card.Controls.Add(reset);
        Controls.Add(card);
        Say("Назначьте действие «Пример: посчитать нажатие» в «Кнопках».");
        Fill();
    }

    public void Fill() { text.Text = "Нажатий: " + settings.Count; text.Invalidate(); }

    // Все размеры задаются через Ui.Px: он учитывает масштаб экрана.
    protected override void Arrange(int width, int height)
    {
        int m = Ui.Px(24);
        Put(card, 0, Ui.Px(Top0), width, Ui.Px(110));
        Put(text, m, 0, width - 3 * m - reset.Wide, Ui.Px(110));
        Put(reset, width - m - reset.Wide, Ui.Px(31), reset.Wide, Ui.Px(48));
    }
}
