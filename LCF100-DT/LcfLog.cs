using System;
using System.IO;
using System.Text;

namespace Lcf100Dt
{
    internal static class LcfLog
    {
        private static readonly object Sync = new object();
        private static string path;
        private static bool enabled;

        public static void Initialize(string pluginDirectory, bool enable)
        {
            enabled = enable;
            path = Path.Combine(pluginDirectory, "LCF100-DT.log");
            if (!enable) return;
            try { File.WriteAllText(path, "LCF100-DT vehicle log\r\n", new UTF8Encoding(false)); }
            catch { enabled = false; }
        }

        public static void Write(string message)
        {
            if (!enabled || string.IsNullOrEmpty(path)) return;
            try
            {
                lock (Sync)
                {
                    File.AppendAllText(path,
                        DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + "\r\n",
                        new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }
}
