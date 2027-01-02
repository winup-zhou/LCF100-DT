using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

using Lcf100Dt.Map;

namespace Lcf100Dt
{
    internal sealed class LcfConfig
    {
        public string PluginDir { get; private set; }
        public bool LogFile { get; private set; } = true;

        public Keys ModeCounterClockwise { get; private set; } = Keys.OemOpenBrackets;
        public Keys ModeClockwise { get; private set; } = Keys.OemCloseBrackets;

        public LcfOnboardSettings Logic { get; } = new LcfOnboardSettings();

        public int PanelTargetSpeed { get; private set; } = 300;
        public int PanelActualSpeed { get; private set; } = 301;
        public int PanelRunning { get; private set; } = 302;
        public int PanelZeroTarget { get; private set; } = 303;
        public int PanelOverspeedAlarm { get; private set; } = 304;
        public int PanelOverspeedBuzzer { get; private set; } = 305;
        public int PanelAtpFault { get; private set; } = 306;
        public int PanelCodeValid { get; private set; } = 307;
        public int PanelModeSwitch { get; private set; } = 308;
        public int PanelPsdRunning { get; private set; } = 309;
        public int PanelPsdAligned { get; private set; } = 310;
        public int PanelPsdCommunication { get; private set; } = 311;
        public int PanelPsdFault { get; private set; } = 312;

        public int SoundOverspeedBuzzer { get; private set; } = 30;
        public int SoundModeSwitch { get; private set; } = 21;

        public static LcfConfig Load()
        {
            LcfConfig config = new LcfConfig();
            config.PluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
            IniFile ini = IniFile.Load(Path.Combine(config.PluginDir, "LCF100-DT.ini"));
            config.LogFile = ini.GetBool("general", "logfile", true);

            config.ModeCounterClockwise = ParseKey(ini.GetString("keys", "modeccw", "OemOpenBrackets"), Keys.OemOpenBrackets);
            config.ModeClockwise = ParseKey(ini.GetString("keys", "modecw", "OemCloseBrackets"), Keys.OemCloseBrackets);
            if (config.ModeCounterClockwise == config.ModeClockwise)
            {
                config.ModeClockwise = config.ModeCounterClockwise == Keys.OemCloseBrackets
                    ? Keys.OemOpenBrackets
                    : Keys.OemCloseBrackets;
            }

            LcfOnboardSettings s = config.Logic;
            // 速度防护值（超速 3/6 km/h、常用制动 2/3 km/h、EB 达最高安全速度、RM 25/20 km/h）
            // 按 13 号线 ATP 课件固定写死在 LcfOnboardSettings 默认值中，不读取 INI。
            // 仅自检时间与调试用强制故障保留配置。
            s.SelfTestSeconds = Math.Max(0.0, ini.GetDouble("safety", "selftestseconds", 20.0));
            s.SimulateAtpFault = ini.GetBool("simulation", "atpfault", false);

            config.PanelTargetSpeed = ini.GetInt("panel", "targetspeed", config.PanelTargetSpeed);
            config.PanelActualSpeed = ini.GetInt("panel", "actualspeed", config.PanelActualSpeed);
            config.PanelRunning = ini.GetInt("panel", "running", config.PanelRunning);
            config.PanelZeroTarget = ini.GetInt("panel", "zerotarget", config.PanelZeroTarget);
            config.PanelOverspeedAlarm = ini.GetInt("panel", "overspeedalarm", config.PanelOverspeedAlarm);
            config.PanelOverspeedBuzzer = ini.GetInt("panel", "overspeedbuzzer", config.PanelOverspeedBuzzer);
            config.PanelAtpFault = ini.GetInt("panel", "atpfault", config.PanelAtpFault);
            config.PanelCodeValid = ini.GetInt("panel", "codevalid", config.PanelCodeValid);
            config.PanelModeSwitch = ini.GetInt("panel", "modeswitch", config.PanelModeSwitch);
            config.PanelPsdRunning = ini.GetInt("panel", "psdrunning", config.PanelPsdRunning);
            config.PanelPsdAligned = ini.GetInt("panel", "psdaligned", config.PanelPsdAligned);
            config.PanelPsdCommunication = ini.GetInt("panel", "psdcommunication", config.PanelPsdCommunication);
            config.PanelPsdFault = ini.GetInt("panel", "psdfault", config.PanelPsdFault);

            config.SoundOverspeedBuzzer = ini.GetInt("sounds", "overspeedbuzzer", config.SoundOverspeedBuzzer);
            config.SoundModeSwitch = ini.GetInt("sounds", "modeswitch", config.SoundModeSwitch);
            return config;
        }

        private static Keys ParseKey(string text, Keys fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            if (Enum.TryParse(text.Trim(), true, out Keys key) && key != Keys.None) return key;
            return fallback;
        }
    }
}
