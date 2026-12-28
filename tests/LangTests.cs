// Проверки перевода и управления меню с геймпада.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using BlazeButtons.Menu;

namespace BlazeButtons
{
    static partial class Tests
    {
        static void LangTests(MainForm form)
        {
            Check(!Lang.English && Ui.T("Настройки") == "Настройки", "по умолчанию русский");
            Lang.Set(true);
            try
            {
                Check(Ui.T("Настройки") == "Settings" && Ui.T("RTSS") == "RTSS" && Ui.T(null) == null && Ui.T("") == "", "строка целиком");
                Check(Ui.T("Проверено в 09:55. Новых версий: 2, можно скачать: 3.") == "Checked at 09:55. New versions: 2, available to download: 3.", "фраза из кусков: " + Ui.T("Проверено в 09:55. Новых версий: 2, можно скачать: 3."));
                Check(Ui.T("Батарея 20%, хватит примерно на 1 ч 05 мин") == "Battery 20%, about 1 h 05 min left" || Ui.T("Батарея 20%, хватит примерно на 1 ч 05 мин") == "Battery 20%, about 1 h 05 min", "числа внутри фразы: " + Ui.T("Батарея 20%, хватит примерно на 1 ч 05 мин"));
                Check(Ui.T("Преднастройки и Меню2") == "Преднастройки и Menu2" && Ui.T("Вася В окне") == "Вася В окне", "слова не режутся: " + Ui.T("Преднастройки и Меню2"));
                Check(Ui.T("Макрос «Моя цепочка» идёт. Та же кнопка остановит") == "Macro “Моя цепочка” is running. The same button stops it", "имя человека не переводится: " + Ui.T("Макрос «Моя цепочка» идёт. Та же кнопка остановит"));
                Lang.Add(new Dictionary<string, string> { { "Настройки", "Hacked" }, { "Новое слово", "New word" } });
                Check(Ui.T("Настройки") == "Settings" && Ui.T("Новое слово") == "New word", "модуль добавляет свои пары, но не меняет чужие");
                // Все страницы на английском: ни одной русской надписи.
                form.Show();
                using (Bitmap b = new Bitmap(Math.Max(1, form.Width), Math.Max(1, form.Height)))
                    foreach (string title in form.Titles.Split('|')) { form.ShowPage(title); Application.DoEvents(); form.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); }
                List<string> left = Lang.Left(), names = new List<string> { "Русский", "ТЕСТ", "шт", "Старый", "Мой" };   // язык и имена из самих проверок
                left.RemoveAll(delegate(string s) { return names.Contains(s) || s.Contains("Моя цепочка") || s.Contains("Вася") || s.Contains("Преднастройки"); });
                Check(left.Count == 0, "без перевода: " + string.Join(" | ", left.ToArray()));
            }
            finally { Lang.Set(false); }
        }

        static PadState Hold(int buttons, int x, int y) { PadState p = new PadState(); p.Here = true; p.Buttons = buttons; p.X = x; p.Y = y; return p; }

        static void PadTests(MainForm form, string home)
        {
            Menu.Pad p = new Menu.Pad();
            Check(p.Feed(Hold(0x1000, 0, 0), 0).Count == 0 && p.Feed(Hold(0x1000, 0, 0), 25).Count == 0 && p.Feed(Hold(0, 0, 0), 50).Count == 0 && p.Feed(Hold(0x1000, 0, 0), 75)[0] == PadMove.Press, "зажатое до открытия не считается");
            int n = 0;
            for (int t = 100; t <= 1100; t += 25) n += p.Feed(Hold(0x2, 0, 0), t).FindAll(delegate(PadMove m) { return m == PadMove.Down; }).Count;
            Check(n >= 5 && n <= 7, "удержание направления повторяется: " + n);
            Check(p.Feed(Hold(0, 0, 0), 2000).Count == 0 && p.Feed(Hold(0, 30000, 20000), 2025)[0] == PadMove.Right && p.Feed(Hold(0, 5000, 5000), 2050).Count == 0 && p.Feed(Hold(0, 0, 25000), 2075)[0] == PadMove.Up, "стик: одна ось, мёртвая зона");

            Func<PadState> real = Menu.Pad.Read;
            PadState now = Hold(0, 0, 0);
            Menu.Pad.Read = delegate { return now; };
            Func<int> b0 = QuickMenu.ReadBrightness, l0 = QuickMenu.ReadLoudness, r0 = QuickMenu.ReadRate; Func<List<int>> rs = QuickMenu.ReadRates;
            QuickMenu.ReadBrightness = QuickMenu.ReadLoudness = delegate { return -1; }; QuickMenu.ReadRate = delegate { return 60; }; QuickMenu.ReadRates = delegate { return new List<int> { 60 }; };
            try
            {
                ModuleHost host = new ModuleHost(form, new ModuleFile { File = "Menu.dll", Module = new MenuModule() }, home);
                MenuSettings s = new MenuSettings(); s.Extra = false;
                QuickMenu q = new QuickMenu(host, s);
                q.Toggle();
                Check(q.Visible && q.Chosen == null, "меню открыто, рамки ещё нет");
                q.Steer(PadMove.Down); Control first = q.Chosen;
                Check(first != null, "первое нажатие показывает рамку");
                HashSet<Control> seen = new HashSet<Control>();
                for (int i = 0; i < 12; i++) { q.Steer(PadMove.Down); seen.Add(q.Chosen); }
                for (int i = 0; i < 12; i++) { q.Steer(PadMove.Up); seen.Add(q.Chosen); }
                Check(seen.Count >= 3 && q.Chosen is Btn, "вниз до конца и вверх до кнопок: " + seen.Count);
                Switch w = null; foreach (Control c in seen) if (c is Switch && c.Text == "Оверлей данных") w = (Switch)c;
                bool was = w != null && w.Checked; q.Chosen = w; q.Steer(PadMove.Press);
                Check(w != null && w.Checked != was, "A переключает"); q.Steer(PadMove.Press);
                now = Hold(0, 0, 0); Until(delegate { return false; }, 80); now = Hold(0x2000, 0, 0); Until(delegate { return false; }, 80);
                Check(q.Visible, "B ещё держат: меню ждёт"); now = Hold(0, 0, 0); Until(delegate { return !q.Visible; }, 1000);
                Check(!q.Visible, "B закрывает меню"); q.Dispose();
            }
            finally { Menu.Pad.Read = real; QuickMenu.ReadBrightness = b0; QuickMenu.ReadLoudness = l0; QuickMenu.ReadRate = r0; QuickMenu.ReadRates = rs; }
        }
    }
}
