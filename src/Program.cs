using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace XepPhoi
{
    static class Program
    {
        private const string InstanceMutexName = "XepPhoi_SingleInstance_Mutex";

        [STAThread]
        static void Main(string[] args)
        {
            if (args != null && args.Length >= 2 && string.Equals(args[0], "--multi", StringComparison.OrdinalIgnoreCase))
            {
                string fileArg = args[1];
                try
                {
                    using (Mutex existing = Mutex.OpenExisting(InstanceMutexName))
                    {
                        string inboxDir = Path.Combine(Path.GetTempPath(), "XepPhoi_Inbox");
                        Directory.CreateDirectory(inboxDir);
                        string reqPath = Path.Combine(inboxDir, "req_" + DateTime.UtcNow.Ticks + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
                        File.WriteAllText(reqPath, fileArg, new UTF8Encoding(false));
                        return;
                    }
                }
                catch
                {
                    // No existing instance running; continue startup
                }
            }

            bool createdNew;
            using (Mutex instanceMutex = new Mutex(true, InstanceMutexName, out createdNew))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(args));
                GC.KeepAlive(instanceMutex);
            }
        }
    }
}
