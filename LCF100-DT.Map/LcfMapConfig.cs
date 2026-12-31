using System;
using System.IO;
using System.Reflection;

namespace Lcf100Dt.Map
{
    internal static class LcfMapConfig
    {
        public static string PluginDir { get; private set; }
        public static bool LogFile { get; private set; } = true;
        public static double PsdOpenDelayMs { get; private set; } = 2000.0;
        public static double PsdCloseDelayMs { get; private set; } = 2000.0;
        public static double PsdOpenDurationMs { get; private set; } = 0.0;
        public static double PsdCloseDurationMs { get; private set; } = 0.0;
        public static double PsdRandomRangeMs { get; private set; } = 500.0;
        public static double PlatformLength { get; private set; } = 140.0;
        public static double StoppedSpeedKmh { get; private set; } = 0.5;
        public static double StopWindow { get; private set; } = 1.0;
        public static int FaultStationNumber { get; private set; } = 0;
        public static bool GlobalPsdFault { get; private set; } = false;

        public static void Load()
        {
            PluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
            IniFile ini = IniFile.Load(Path.Combine(PluginDir, "LCF100MapConfig.ini"));
            LogFile = ini.GetBool("general", "logfile", true);

            PsdOpenDelayMs = Math.Max(0.0, ini.GetDouble("psd", "opendelay", 2000.0));
            PsdCloseDelayMs = Math.Max(0.0, ini.GetDouble("psd", "closedelay", 2000.0));
            PsdOpenDurationMs = Math.Max(0.0, ini.GetDouble("psd", "openduration", 0.0));
            PsdCloseDurationMs = Math.Max(0.0, ini.GetDouble("psd", "closeduration", 0.0));
            PsdRandomRangeMs = Math.Max(0.0, ini.GetDouble("psd", "randomrange", 500.0));
            PlatformLength = Math.Max(0.0, ini.GetDouble("psd", "platformlength", 140.0));
            StoppedSpeedKmh = Math.Max(0.0, ini.GetDouble("psd", "stoppedspeed", 0.5));
            StopWindow = ini.GetDouble("psd", "stopwindow", 1.0);
            FaultStationNumber = Math.Max(0, ini.GetInt("psd", "faultstation", 0));
            GlobalPsdFault = ini.GetBool("psd", "globalfault", false);
        }
    }
}
