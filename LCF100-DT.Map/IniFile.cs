using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Lcf100Dt.Map
{
    /// <summary>简单的 UTF-8 INI 读取器；键名不区分大小写。</summary>
    public sealed class IniFile
    {
        private readonly Dictionary<string, Dictionary<string, string>> sections =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        public static IniFile Load(string path)
        {
            IniFile ini = new IniFile();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return ini;
            string current = "";
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    current = line.Substring(1, line.Length - 2).Trim();
                    if (!ini.sections.ContainsKey(current))
                        ini.sections[current] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();
                int comment = value.IndexOf(';');
                if (comment >= 0) value = value.Substring(0, comment).Trim();
                if (!ini.sections.TryGetValue(current, out Dictionary<string, string> section))
                {
                    section = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    ini.sections[current] = section;
                }
                section[key] = value;
            }
            return ini;
        }

        public string GetString(string section, string key, string defaultValue)
        {
            if (sections.TryGetValue(section, out Dictionary<string, string> values)
                && values.TryGetValue(key, out string value)
                && !string.IsNullOrEmpty(value))
            {
                return value;
            }
            return defaultValue;
        }

        public int GetInt(string section, string key, int defaultValue)
        {
            string text = GetString(section, key, null);
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : defaultValue;
        }

        public double GetDouble(string section, string key, double defaultValue)
        {
            string text = GetString(section, key, null);
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                ? value
                : defaultValue;
        }

        public bool GetBool(string section, string key, bool defaultValue)
        {
            string text = GetString(section, key, null);
            if (bool.TryParse(text, out bool value)) return value;
            if (text == "1") return true;
            if (text == "0") return false;
            return defaultValue;
        }
    }
}
