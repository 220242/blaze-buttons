// Какие показатели даёт только модуль и что сделать, чтобы вместо прочерка появилось число.
using System;
using System.Collections.Generic;

namespace BlazeButtons
{
    // Page: страница, где это исправляют; null: исправлять нечего, нужно подождать или нажать кнопку на устройстве.
    class Need { public string Text, Page; }

    class Needs
    {
        // Сама программа читает только то, что отдаёт Windows. Файлы по порядку предпочтения.
        static readonly Dictionary<string, string[]> Sources = new Dictionary<string, string[]> {
            { "cputemp", new string[] { "Power.dll" } }, { "cpuw", new string[] { "Power.dll" } }, { "limit", new string[] { "Power.dll" } },
            { "conmode", new string[] { "Buttons.dll", "Rog.dll" } } };

        readonly ModuleLoader loader;
        readonly List<CatalogItem> own = ModuleLoader.OwnItems();
        public Func<string> Power = delegate { return null; };   // почему «Мощность» не может читать процессор

        public Needs(ModuleLoader l) { loader = l; }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        ModuleFile Have(string file) { return loader.Files.Find(delegate(ModuleFile f) { return Same(f.File, file) && !f.Gone; }); }
        CatalogItem Listed(string file)
        {
            Predicate<CatalogItem> same = delegate(CatalogItem i) { return Same(i.file, file); };
            return loader.Latest.Find(same) ?? own.Find(same);
        }

        string Device(string file)
        {
            ModuleFile f = Have(file);
            if (f != null) return f.Device;
            CatalogItem i = Listed(file);
            return i == null ? "" : i.device ?? "";
        }

        // null: показатель от модулей не зависит или данные уже есть.
        public Need Of(string id, Sample now)
        {
            string[] files;
            int dot = id.IndexOf('.');
            if (dot > 0) files = new string[] { id.Substring(0, dot) + ".dll" };   // показатель самого модуля
            else if (!Sources.TryGetValue(id, out files)) return null;
            foreach (string x in files) { ModuleFile r = Have(x); if (r != null && r.Running) return dot > 0 || Metric.Find(id).Text(now).Value != "–" ? null : Silent(id, r); }
            // Из нескольких подходит тот, что сделан для этого устройства.
            string file = Array.Find(files, delegate(string x) { return Machine.Fits(Device(x)); }) ?? files[0], device = Device(file);
            ModuleFile f = Have(file);
            CatalogItem item = Listed(file);
            string name = "«" + (f != null ? f.Name : item != null ? item.name : file) + "»";
            Need n = new Need();
            n.Page = "Модули";
            if (f != null && f.Problem != "") n.Text = "Модуль " + name + " остановлен из-за ошибки";
            else if (f != null && f.Want) n.Text = "Модуль " + name + " заработает после перезапуска программы";
            else if (f != null) n.Text = "Нужен модуль " + name + ", сейчас он выключен";
            else n.Text = "Нужен модуль " + name + ", он не установлен";
            if (!Machine.Fits(device)) n.Text += ". Он рассчитан на " + device + " и здесь может не работать";
            return n;
        }

        // Модуль работает, а числа нет.
        Need Silent(string id, ModuleFile f)
        {
            Need n = new Need();
            if (id == "conmode") { n.Text = "Режим станет известен, когда его переключат"; return n; }
            n.Page = f.Name;
            string why = Safe.Get("мощность", Power, null);
            n.Text = why ?? "Модуль «" + f.Name + "» пока не передал данные, причина может быть на его странице";
            return n;
        }

        // Одна подсказка на все включённые показатели; null: всё на месте.
        public Need Of(MonitorPreset p, Sample now)
        {
            List<string> texts = new List<string>(), titles = new List<string>();
            Need all = new Need();
            foreach (MonitorItem i in p.Items)
            {
                Need n = i.On ? Of(i.Id, now) : null;
                if (n == null) continue;
                int at = texts.IndexOf(n.Text);
                if (at < 0) { texts.Add(n.Text); titles.Add(Ui.T(Metric.Find(i.Id).Title)); }
                else titles[at] += ", " + Ui.T(Metric.Find(i.Id).Title);
                all.Page = all.Page ?? n.Page;
            }
            if (texts.Count == 0) return null;
            for (int i = 0; i < texts.Count; i++) all.Text += (i > 0 ? "\n" : "") + titles[i] + ". " + texts[i] + ".";
            return all;
        }
    }
}
