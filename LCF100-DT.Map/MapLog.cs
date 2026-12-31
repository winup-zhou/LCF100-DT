using System;
using System.IO;
using System.Text;

namespace Lcf100Dt.Map
{
    internal static class MapLog
    {
        private static readonly object Sync = new object();
        private static string path;
        private static bool enabled;

        public static void Initialize(string pluginDirectory, bool enable)
        {
            enabled = enable;
            path = Path.Combine(pluginDirectory, "LCF100-Map.log");
            if (!enable) return;
            try { File.WriteAllText(path, "LCF100-DT MAP log\r\n", new UTF8Encoding(false)); }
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
