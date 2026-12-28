using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace BlazeButtons
{
    // Запуск при входе в Windows с правами администратора и без запроса UAC. Обычный автозапуск таких прав не даёт.
    static class Autostart
    {
        const string TaskName = "BlazeButtons";

        public static string TaskXml(string sid, string exe)
        {
            // По умолчанию планировщик не запускает задачи от батареи и останавливает их через три дня, для консоли это не подходит.
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n"
                + "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<RegistrationInfo><Description>Blaze Buttons: кнопки и пресеты мощности</Description></RegistrationInfo>"
                + "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + sid + "</UserId></LogonTrigger></Triggers>"
                + "<Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
                + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
                + "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority></Settings>"
                + "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(exe) + "</Command><Arguments>--tray</Arguments></Exec></Actions></Task>";
        }

        public static void Create(string exe)
        {
            string sid;
            using (WindowsIdentity id = WindowsIdentity.GetCurrent()) sid = id.User.Value;
            string file = Path.Combine(Path.GetTempPath(), "blaze-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(file, TaskXml(sid, exe), Encoding.Unicode);
            try { Run("/Create /TN " + TaskName + " /XML \"" + file + "\" /F"); }
            finally { File.Delete(file); }
        }

        public static void Delete() { Run("/Delete /TN " + TaskName + " /F"); }

        static void Run(string args)
        {
            ProcessStartInfo p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args);
            p.UseShellExecute = false; p.CreateNoWindow = true;
            using (Process x = Process.Start(p))
            {
                if (!x.WaitForExit(10000)) throw new TimeoutException("планировщик Windows не ответил");
                if (x.ExitCode != 0) throw new InvalidOperationException("планировщик Windows вернул код " + x.ExitCode);
            }
        }
    }
}
