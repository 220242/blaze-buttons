// Всё, чем пользуется модуль. Описание с примерами: docs/modules.md.
// Менять здесь можно только добавляя новое: от этих типов зависят чужие модули.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace BlazeButtons
{
    // Модуль: файл .dll в папке modules с одним открытым классом, который наследует этот.
    // Все методы вызываются в потоке окна.
    public abstract class Module
    {
        public abstract string Id { get; }        // латинские буквы и цифры: имя папки с настройками
        public abstract void Start(IHost host);
        public virtual void Tick() { }            // пять раз в секунду
        public virtual void Stop() { }            // программа закрывается
        // Работа в отдельном процессе, см. IHost.RunApart. Start в нём не вызывается, окон и настроек нет.
        public virtual void Apart(TextWriter output, string[] args) { }
    }

    public interface IHost
    {
        int Api { get; }               // версия этого интерфейса
        string Home { get; }           // папка программы
        string Folder { get; }         // папка модуля для настроек и данных
        Form Window { get; }           // главное окно
        bool Admin { get; }            // программа запущена с правами администратора
        long BootTime { get; }         // время запуска Windows, FILETIME
        void Ui(Action what);          // выполнить в потоке окна
        void Log(string text);
        void Error(string text);

        T Load<T>() where T : class, new();   // настройки модуля из settings.json, новые, если файла нет
        void Save(object settings);

        void AddPage(Glyph icon, Page page);
        void AddAction(string type, string title, Action run);   // одно действие для кнопок, выполняется в потоке окна
        void AddActions(ActionKind kind);                        // набор действий, который меняется
        void AddMetric(string id, string title, string group, string unit, Func<string> value);   // показатель для оверлея

        IList<ButtonBinding> Buttons { get; }                    // кнопки устройства; пусто, если модуля кнопок нет
        void Assign(ButtonBinding button, string type, string value);
        event Action ButtonsChanged;
        IList<ActionItem> Actions();                             // действия программы и модулей без сочетаний и ссылок
        string ActionName(string type, string value);
        void Do(string type, string value);                      // выполнить действие и дождаться его
        void Intercept(Func<ButtonBinding, bool> take);          // true: нажатие кнопки забрал модуль

        void CaptureKeys(Func<int, bool, long, bool> take);      // код, нажата ли, время в мс; true: клавишу забрал модуль. null: перестать
        void ReleaseModifiers();                                 // дождаться, пока кнопка устройства отпустит свои Win и Ctrl

        void Note(string text, Color color);                     // надпись на пару секунд
        void Stick(string text, Color color);                    // надпись, пока её не уберут: text = null
        void Status(string text, Color color);                   // вместо названия режима

        IGameWatch Game { get; }
        void RestartAsAdmin(Page open);                          // и открыть эту страницу
        void Share(object service);                              // отдать объект другим модулям
        T Find<T>() where T : class;                             // объект другого модуля или null

        // Запускает Apart этого же модуля в отдельном процессе, ждёт до 15 секунд и возвращает его строки. Для чужих библиотек,
        // сбой которых иначе закрыл бы программу. Вызывать не из потока окна. Аргументы без пробелов и кавычек.
        IList<string> RunApart(params string[] args);
        void AddQuick(QuickItem item);                           // переключатель в быстром меню
        IList<QuickItem> Quick { get; }                          // переключатели всех модулей, для модуля меню
    }

    // Действие, которое можно назначить кнопке.
    public class ActionItem
    {
        public string Title, Sub = "", Type, Value;
        public ActionItem(string title, string type, string value) { Title = title; Type = type; Value = value; }
        internal bool Is(ButtonAction a) { return Type == a.Type && Value == (a.Value ?? ""); }
    }

    // Переключатель, который модуль отдаёт быстрому меню. Название короткое: в ряд помещаются пять.
    public class QuickItem
    {
        public string Title;
        public Func<bool> On = delegate { return false; }, Can = delegate { return true; };
        public Action Toggle = delegate { }, Opened = delegate { };   // Opened: меню открыли, пора обновить сведения
        public event Action Changed = delegate { };
        public void Fresh() { Changed(); }                            // состояние изменилось, меню пора перерисовать
    }

    // Набор действий одного вида: например, все макросы.
    public class ActionKind
    {
        public string Type;
        public string Tab;                                // своя вкладка в окне выбора; null: среди действий программы
        public Func<IList<ActionItem>> Items;             // что показать прямо сейчас
        public Action<string> Run;                        // Value выбранного действия; в отдельном потоке, если OnWindow = false
        public bool OnWindow;
        public Action<string> Try;                        // «Проверить»: программа свёрнута, метод ждёт конца. null: обычный Run
        public string CreateTitle;                        // последняя плитка, например «Новый макрос…»
        public Action<ButtonBinding> Create;
    }

    // Показатели, которые знает программа и её модули. Берётся через host.Find<ISensors>().
    public interface ISensors
    {
        IList<Metric> All { get; }                        // всё, кроме показателей игры: им нужен счётчик кадров, см. IGameWatch
        Sample Now { get; }                               // последний замер; текст показателя даёт metric.Text(Now)
        void Need(object who, params string[] ids);       // эти показатели нужны; без ids: больше не нужны. Датчики работают, только пока нужны
    }

    // Подпись под показателями оверлея. Force: показать, даже если оверлей выключен.
    public class GameNote
    {
        public string Text = "", Latin = "";
        public Color Color = Ui.Dim;
        public bool Force;
    }

    // Игра на переднем плане и её кадры. Кадры считаются, только пока они кому-то нужны.
    public interface IGameWatch
    {
        bool OverlayOn { get; set; }
        event Action Changed;                             // оверлей включили, выключили или сменили пресет
        void Need(object who, bool on);
        event Action<string> Failed;                      // кадры посчитать нельзя, например нет прав администратора
        int Pid { get; }                                  // 0: игры нет
        string Name { get; }
        double Fps { get; }                               // 0: кадров нет
        bool FullScreen { get; }
        FrameLog Frames { get; }
        void Flash(string text, Color color, int seconds);   // сообщение в оверлее
        void AddNote(Func<GameNote> note);                // вызывается при каждой отрисовке; null: сказать нечего
    }

    // Кнопки устройства. Берётся через host.Find<IInput>(). Сама программа не знает, какие кнопки есть у устройства:
    // это описывает модуль, например src/Modules/Buttons для Acer Nitro Blaze 7. Пока никто не вызвал Start, программа ничего не слушает.
    public interface IInput
    {
        IList<ButtonBinding> List { get; }                // кнопки, их сигналы и действия; список можно менять, потом вызвать Save
        void Save();
        // wmiClasses: какие классы событий WMI слушать, регулярное выражение, или null.
        // changed(кнопка, нажата) приходит из разных потоков. Отпускание видно только у сигналов "hid".
        void Start(string wmiClasses, Action<ButtonBinding, bool> changed);
        void Run(ButtonBinding button);                   // выполнить назначенное действие
        void Choose(ButtonBinding button, ButtonSetup setup);   // окно выбора действия и записи сигнала
        event Action<string, byte[]> Report;              // каждый отчёт HID, в потоке окна
        event Action<string, IDictionary<string, string>> Wmi;   // каждое событие WMI, в своём потоке
    }

    public class ButtonSetup
    {
        public bool Fixed;                                // сигнал записывать нельзя, например у сочетания двух кнопок
        public string Note = "";                          // пояснение под названием кнопки
        public Func<Trigger, Trigger> Complete;           // поправить записанный сигнал; null: оставить как есть
    }

    // Режимы производительности устройства. Берётся через host.Find<IConsole>().
    public interface IConsole
    {
        OverlaySettings Settings { get; }
        int Mode { get; }                                 // код режима, 0: неизвестен
        bool Sure { get; }                                // false: режим мог смениться без программы
        event Action ModeChanged;
        event Action<bool> PadChanged;                    // true: стики в режиме мыши
        void Show(bool flash);                            // надпись с режимом
        void Save();
        void SetMode(int code);                           // сообщает модуль кнопок: 0x11 тихий, 0x12 обычный, 0x13 быстрый
        void SetPad(bool mouse);
    }

    public class PowerPreset
    {
        public string Name { get; set; }
        public int SustainedW { get; set; }
        public int PeakW { get; set; }
        public int TempC { get; set; }
        public int Undervolt { get; set; }
        public int UndervoltGpu { get; set; }

        public static PowerPreset Make(string name, int w, int p)
        {
            PowerPreset x = new PowerPreset();
            x.Name = name; x.SustainedW = w; x.PeakW = p; x.TempC = 90;
            return x;
        }

        public string Title() { return Name + ": " + SustainedW + "/" + PeakW + " Вт"; }
    }

    public class PowerReading { public double Watts, Temp, LimitW; }

    // Модуль «Мощность».
    public interface IPower
    {
        IList<PowerPreset> Presets { get; }
        int Active { get; }                               // -1: ни один пресет не включён
        int LimitW { get; }
        string Problem();                                 // почему мощность нельзя менять; null, если можно
        void Choose(int preset);
        void Watch(object who, bool on);                  // пока включено, Reading приходит раз в секунду
        event Action<PowerReading> Reading;
        event Action PresetsChanged;
        event Action Manual;                              // мощность или режим выбрал человек
        void AutoStart(int targetFps);
        void AutoStop();
        bool AutoWrite(int watts);                        // false: процессор ещё занят прошлой командой
    }

    // Автомощность из модуля «Автомощность» (Game.dll).
    public interface IAutoPower
    {
        bool On { get; set; }
        int Target { get; set; }
        int Least { get; }
        int Most { get; }
        event Action Changed;
    }
}
