// Технические данные устройства для диагностики. Серийные номера и MAC-адреса намеренно не читаются.
using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Text;
using Microsoft.Win32;

namespace BlazeButtons
{
    class InfoRow
    {
        public string Group, Name, Value;
        public bool Warn;
        public InfoRow(string group, string name, string value, bool warn) { Group = group; Name = name; Value = value; Warn = warn; }
    }

    static class DeviceInfo
    {
        const string Cim = "root\\CIMV2", Wmi = "root\\WMI", Storage = "root\\Microsoft\\Windows\\Storage";
        const string NeedAdmin = "нужен запуск от администратора";

        // Данные для вкладки «Устройство». Сбой одного раздела не мешает остальным.
        public static List<InfoRow> Overview(bool admin)
        {
            List<InfoRow> rows = new List<InfoRow>(BatteryNow());
            Try(rows, "Накопители", delegate { Disks(rows, admin); });
            Try(rows, "Температура", delegate { Temperature(rows, admin); });
            Try(rows, "Память", delegate { Memory(rows); });
            Try(rows, "Процессор и видео", delegate { Chips(rows); });
            Try(rows, "Система", delegate { SystemRows(rows); });
            return rows;
        }

        static void Try(List<InfoRow> rows, string group, Action read)
        {
            try { read(); }
            catch (Exception e)
            {
                rows.Add(new InfoRow(group, "Не прочитано", e.Message.Trim(), true));
                Log.Write("ОШИБКА", "Вкладка «Устройство», " + group + ": " + e.Message.Trim());
            }
        }

        static ManagementBaseObject First(string scope, string from)
        {
            List<ManagementBaseObject> all = Query(scope, from);
            return all.Count > 0 ? all[0] : null;
        }

        static long Num(ManagementBaseObject m, string prop)
        {
            if (m == null) return 0;
            try { object v = m[prop]; return v == null ? 0 : Convert.ToInt64(v); }
            catch (ManagementException) { return 0; }
        }

        static string Text(ManagementBaseObject m, string prop) { return Convert.ToString(m[prop]).Trim(); }

        public static double BatteryVolts()
        {
            try { long mv = Num(First(Wmi, "BatteryStatus"), "Voltage"); return mv > 0 ? mv / 1000.0 : double.NaN; }
            catch (ManagementException) { return double.NaN; }
        }

        public static List<InfoRow> BatteryNow()
        {
            List<InfoRow> rows = new List<InfoRow>();
            Try(rows, "Батарея", delegate
            {
                ManagementBaseObject s = First(Wmi, "BatteryStatus");
                if (s == null) { rows.Add(new InfoRow("Батарея", "Состояние", "батарея не найдена", true)); return; }
                rows.AddRange(BatteryRows(Num(First(Wmi, "BatteryStaticData"), "DesignedCapacity"),
                    Num(First(Wmi, "BatteryFullChargedCapacity"), "FullChargedCapacity"), Num(s, "RemainingCapacity"),
                    Num(s, "PowerOnline") != 0, Num(s, "ChargeRate"), Num(s, "DischargeRate"), Num(First(Wmi, "BatteryCycleCount"), "CycleCount")));
            });
            return rows;
        }

        public static List<InfoRow> BatteryRows(long design, long full, long now, bool online, long charge, long discharge, long cycles)
        {
            List<InfoRow> r = new List<InfoRow>();
            const string g = "Батарея";
            bool worn = design > 0 && full > 0 && full * 100 < design * 80;
            r.Add(new InfoRow(g, "Износ", Wear(design, full), worn));
            r.Add(new InfoRow(g, "Ёмкость", Wh(full) + " из " + Wh(design) + " по паспорту", false));
            r.Add(new InfoRow(g, "Заряд", full > 0 ? Math.Min(100, (now * 100 + full / 2) / full) + "% (" + Wh(now) + ")" : "неизвестно", false));
            string state;
            if (charge > 0) state = "заряжается, " + Watts(charge);
            else if (discharge > 0) state = "разряжается, " + Watts(discharge) + (now > 0 ? ", хватит примерно на " + Hours(now, discharge) : "");
            else state = online ? "питание от сети" : "от батареи";
            r.Add(new InfoRow(g, "Состояние", state, false));
            r.Add(new InfoRow(g, "Циклы", cycles > 0 ? cycles.ToString() : "устройство не сообщает", false));
            return r;
        }

        static string Wh(long mwh) { return mwh > 0 ? (mwh / 1000.0).ToString("0.0") + " Вт·ч" : "неизвестно"; }
        static string Watts(long mw) { return (mw / 1000.0).ToString("0.0") + " Вт"; }
        static string Hours(long mwh, long mw) { long min = mwh * 60 / mw; return min / 60 + " ч " + min % 60 + " мин"; }
        static string GiB(long bytes) { return (bytes / 1073741824.0).ToString("0") + " ГиБ"; }

        static void Disks(List<InfoRow> rows, bool admin)
        {
            const string g = "Накопители";
            foreach (ManagementBaseObject m in Query(Storage, "MSFT_PhysicalDisk"))
            {
                string name = Text(m, "FriendlyName");
                long health = Num(m, "HealthStatus");
                rows.Add(new InfoRow(g, name, GiB(Num(m, "Size")) + ", " + Format("HealthStatus", health), health != 0));
                if (Num(m, "BusType") != 17) continue;   // износ сообщают только NVMe
                if (!admin) { rows.Add(new InfoRow(g, "   Износ и температура", NeedAdmin, false)); continue; }
                bool any = false;
                foreach (ManagementBaseObject c in ((ManagementObject)m).GetRelated("MSFT_StorageReliabilityCounter"))
                {
                    any = true;
                    long wear = Num(c, "Wear"), temp = Num(c, "Temperature"), hours = Num(c, "PowerOnHours");
                    rows.Add(new InfoRow(g, "   Износ", wear + "%", wear >= 80));
                    if (temp > 0) rows.Add(new InfoRow(g, "   Температура", temp + " °C", temp >= 70));
                    if (hours > 0) rows.Add(new InfoRow(g, "   Наработка", hours + " ч", false));
                }
                if (!any) rows.Add(new InfoRow(g, "   Износ и температура", "накопитель не сообщает", false));
            }
            foreach (ManagementBaseObject m in Query(Cim, "Win32_LogicalDisk WHERE Size > 0"))
            {
                long size = Num(m, "Size"), free = Num(m, "FreeSpace");
                rows.Add(new InfoRow(g, "Диск " + Text(m, "DeviceID"), "свободно " + GiB(free) + " из " + GiB(size), free * 10 < size));
            }
        }

        static void Temperature(List<InfoRow> rows, bool admin)
        {
            const string g = "Температура";
            if (!admin) { rows.Add(new InfoRow(g, "Датчики платы", NeedAdmin, false)); return; }
            foreach (ManagementBaseObject m in Query(Wmi, "MSAcpi_ThermalZoneTemperature"))
            {
                string zone = Text(m, "InstanceName");
                rows.Add(new InfoRow(g, zone.Substring(zone.LastIndexOf('\\') + 1), Format("CurrentTemperature", m["CurrentTemperature"]), false));
            }
        }

        static void Memory(List<InfoRow> rows)
        {
            long total = 0, speed = 0, type = 0;
            string maker = "";
            List<ManagementBaseObject> all = Query(Cim, "Win32_PhysicalMemory");
            foreach (ManagementBaseObject m in all)
            {
                total += Num(m, "Capacity"); speed = Num(m, "ConfiguredClockSpeed"); type = Num(m, "SMBIOSMemoryType"); maker = Text(m, "Manufacturer");
            }
            string kind = type == 35 ? "LPDDR5" : type == 34 ? "DDR5" : type == 30 ? "LPDDR4" : type == 26 ? "DDR4" : "тип " + type;
            rows.Add(new InfoRow("Память", "Установлено", GiB(total) + ", " + kind + ", " + speed + " МТ/с, " + maker, false));
            rows.Add(new InfoRow("Память", "Доступно Windows", (Num(First(Cim, "Win32_ComputerSystem"), "TotalPhysicalMemory") / 1073741824.0).ToString("0.0")
                + " ГиБ, остальное занимает видеокарта", false));
        }

        static void Chips(List<InfoRow> rows)
        {
            const string g = "Процессор и видео";
            foreach (ManagementBaseObject m in Query(Cim, "Win32_Processor"))
                rows.Add(new InfoRow(g, "Процессор", Text(m, "Name") + ", ядер " + Num(m, "NumberOfCores") + ", потоков " + Num(m, "NumberOfLogicalProcessors"), false));
            foreach (ManagementBaseObject m in Query(Cim, "Win32_VideoController"))
            {
                rows.Add(new InfoRow(g, "Видео", Text(m, "Name") + ", драйвер " + Text(m, "DriverVersion") + " от " + Format("DriverDate", m["DriverDate"]), false));
                if (Num(m, "CurrentHorizontalResolution") > 0)
                    rows.Add(new InfoRow(g, "Экран", Num(m, "CurrentHorizontalResolution") + "×" + Num(m, "CurrentVerticalResolution") + ", " + Num(m, "CurrentRefreshRate") + " Гц", false));
            }
        }

        static void SystemRows(List<InfoRow> rows)
        {
            const string g = "Система";
            ManagementBaseObject c = First(Cim, "Win32_ComputerSystem"), b = First(Cim, "Win32_BIOS");
            if (c != null) rows.Add(new InfoRow(g, "Модель", Text(c, "Manufacturer") + " " + Text(c, "Model"), false));
            if (b != null) rows.Add(new InfoRow(g, "BIOS", Text(b, "SMBIOSBIOSVersion") + " от " + Format("ReleaseDate", b["ReleaseDate"]), false));
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion"))
                if (k != null) rows.Add(new InfoRow(g, "Windows", k.GetValue("DisplayVersion") + ", сборка " + k.GetValue("CurrentBuild") + "." + k.GetValue("UBR"), false));
            List<ManagementBaseObject> bad = Query(Cim, "Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0");
            if (bad.Count == 0) rows.Add(new InfoRow(g, "Устройства с ошибками", "нет", false));
            foreach (ManagementBaseObject m in bad)
                rows.Add(new InfoRow(g, "Ошибка устройства", Text(m, "Name") + ", код " + Num(m, "ConfigManagerErrorCode"), true));
        }

        public static void Save(string path)
        {
            try
            {
                File.WriteAllText(path, string.Join("\n", Array.ConvertAll<string, string>(Collect().Split('\n'), Ui.T)), new UTF8Encoding(true));
                Log.Write("СВЕДЕНИЯ", "Сохранены в " + path);
            }
            catch (Exception e) { Log.Write("ОШИБКА", "Сведения об устройстве: " + e.Message); }
        }

        static string Collect()
        {
            StringBuilder o = new StringBuilder();
            o.AppendLine("Blaze Buttons, сведения об устройстве, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            o.AppendLine("Серийные номера и MAC-адреса не записываются.");
            Windows(o);
            Section(o, "Модель", Cim, "Win32_ComputerSystem", "Manufacturer", "Model", "SystemSKUNumber", "TotalPhysicalMemory");
            Section(o, "Плата", Cim, "Win32_BaseBoard", "Manufacturer", "Product", "Version");
            Section(o, "BIOS", Cim, "Win32_BIOS", "SMBIOSBIOSVersion", "ReleaseDate", "EmbeddedControllerMajorVersion", "EmbeddedControllerMinorVersion");
            Section(o, "Процессор", Cim, "Win32_Processor", "Name", "NumberOfCores", "NumberOfLogicalProcessors", "MaxClockSpeed", "CurrentClockSpeed");
            Section(o, "Память (модули)", Cim, "Win32_PhysicalMemory", "Manufacturer", "PartNumber", "Capacity", "Speed", "ConfiguredClockSpeed", "SMBIOSMemoryType");
            Section(o, "Видео", Cim, "Win32_VideoController", "Name", "DriverVersion", "DriverDate", "AdapterRAM", "CurrentHorizontalResolution", "CurrentVerticalResolution", "CurrentRefreshRate");
            Section(o, "Накопители", Storage, "MSFT_PhysicalDisk", "FriendlyName", "FirmwareVersion", "Size", "MediaType", "BusType", "HealthStatus");
            List<InfoRow> disks = new List<InfoRow>();
            Try(disks, "Накопители", delegate { Disks(disks, true); });
            o.AppendLine().AppendLine("[Износ и температура накопителей (нужен запуск от администратора)]");
            foreach (InfoRow r in disks) o.AppendLine("  " + r.Name + ": " + r.Value);
            Section(o, "Тома", Cim, "Win32_LogicalDisk", "DeviceID", "FileSystem", "Size", "FreeSpace");
            Battery(o, Wmi);
            Section(o, "Датчики температуры (нужен запуск от администратора)", Wmi, "MSAcpi_ThermalZoneTemperature", "InstanceName", "CurrentTemperature");
            Section(o, "Сетевые адаптеры", Cim, "Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE", "Name", "NetEnabled");
            Section(o, "Звук", Cim, "Win32_SoundDevice", "Name", "Status");
            string maker = System.Text.RegularExpressions.Regex.Match(Machine.Name, "^[A-Za-z]+").Value;
            if (maker != "") Section(o, "Драйверы " + maker, Cim, "Win32_PnPSignedDriver WHERE DriverProviderName LIKE '%" + maker + "%'", "DeviceName", "DriverVersion", "InfName");
            Section(o, "Устройства с ошибкой", Cim, "Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0", "Name", "ConfigManagerErrorCode");
            return o.ToString();
        }

        static void Windows(StringBuilder o)
        {
            o.AppendLine().AppendLine("[Windows]");
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion"))
                if (k != null) o.AppendLine("  версия " + k.GetValue("DisplayVersion") + ", сборка " + k.GetValue("CurrentBuild") + "." + k.GetValue("UBR"));
        }

        static List<ManagementBaseObject> Query(string scope, string from)
        {
            List<ManagementBaseObject> list = new List<ManagementBaseObject>();
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, "SELECT * FROM " + from))
            {
                s.Options.Timeout = TimeSpan.FromSeconds(20);
                foreach (ManagementBaseObject m in s.Get()) list.Add(m);
            }
            return list;
        }

        static void Section(StringBuilder o, string title, string scope, string from, params string[] props)
        {
            o.AppendLine().AppendLine("[" + title + "]");
            try
            {
                List<ManagementBaseObject> all = Query(scope, from);
                if (all.Count == 0) o.AppendLine("  нет данных");
                foreach (ManagementBaseObject m in all)
                {
                    List<string> parts = new List<string>();
                    foreach (string p in props)
                    {
                        object v;
                        try { v = m[p]; } catch (ManagementException) { continue; }   // свойства нет в этой версии Windows
                        if (v != null) parts.Add(p + "=" + Format(p, v));
                    }
                    o.AppendLine("  " + string.Join("; ", parts.ToArray()));
                }
            }
            catch (Exception e) { o.AppendLine("  не прочитано: " + e.Message.Trim()); }
        }

        static string Format(string name, object v)
        {
            string s = Convert.ToString(v).Trim();
            double n;
            if ((name == "Capacity" || name == "Size" || name == "FreeSpace" || name == "TotalPhysicalMemory" || name == "AdapterRAM") && double.TryParse(s, out n))
                return (n / 1073741824.0).ToString("0.0") + " ГиБ";
            if (name == "CurrentTemperature" && double.TryParse(s, out n)) return (n / 10 - 273.15).ToString("0") + " °C";
            if (name == "HealthStatus") return s == "0" ? "исправен" : s == "1" ? "предупреждение" : s == "2" ? "неисправен" : s;
            if (name.EndsWith("Date") && s.Length >= 8) return s.Substring(0, 4) + "-" + s.Substring(4, 2) + "-" + s.Substring(6, 2);
            return s;
        }

        static void Battery(StringBuilder o, string wmi)
        {
            o.AppendLine().AppendLine("[Батарея]");
            long design = Read(o, wmi, "BatteryStaticData", "DesignedCapacity");
            long full = Read(o, wmi, "BatteryFullChargedCapacity", "FullChargedCapacity");
            Read(o, wmi, "BatteryCycleCount", "CycleCount");
            Read(o, wmi, "BatteryStatus", "RemainingCapacity");
            o.AppendLine("  износ: " + Wear(design, full));
        }

        static long Read(StringBuilder o, string wmi, string cls, string prop)
        {
            try
            {
                foreach (ManagementBaseObject m in Query(wmi, cls))
                {
                    long v = Convert.ToInt64(m[prop]);
                    o.AppendLine("  " + prop + "=" + v);
                    return v;
                }
                o.AppendLine("  " + prop + ": нет данных");
            }
            catch (Exception e) { o.AppendLine("  " + prop + ": не прочитано, " + e.Message.Trim()); }
            return 0;
        }

        public static string Wear(long design, long full)
        {
            if (design <= 0 || full <= 0) return "неизвестно";
            return Math.Max(0, (int)Math.Round(100.0 - 100.0 * full / design)) + "%";
        }
    }
}
