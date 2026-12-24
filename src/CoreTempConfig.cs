using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Island
{
    // Apply only to FlowIsland's own Core Temp 1.21 portable directory, before
    // launch. Core Temp writes its in-memory settings back when it exits.
    internal static class CoreTempConfig
    {
        const string Tray = "System tray";
        const string Hidden = "d8ff,0,0;";
        static readonly Encoding Utf8 = new UTF8Encoding(true, true);

        static void SetSection(List<string> lines, string name, Dictionary<string,string> values)
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool active = false;
            int insert = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    active = String.Equals(line.Substring(1, line.Length - 2).Trim(), name,
                        StringComparison.OrdinalIgnoreCase);
                    if (active) insert = i + 1;
                    continue;
                }
                if (!active) continue;
                int equal = line.IndexOf('=');
                if (equal <= 0) continue;
                string key = line.Substring(0, equal).Trim();
                string value;
                if (name == Tray && key.StartsWith("Sensor_", StringComparison.OrdinalIgnoreCase))
                    value = Hidden; // Includes custom or device-specific numeric sensors.
                else if (!values.TryGetValue(key, out value)) continue;
                lines[i] = key + "=" + value;
                found.Add(key);
            }
            if (insert < 0)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Length != 0) lines.Add("");
                lines.Add("[" + name + "]");
                insert = lines.Count;
            }
            var missing = new List<string>();
            foreach (var pair in values)
                if (!found.Contains(pair.Key)) missing.Add(pair.Key + "=" + pair.Value);
            lines.InsertRange(insert, missing);
        }

        internal static void Apply(string directory)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "CoreTemp.ini");
            bool existed = File.Exists(path);
            string original;
            try { original = existed ? File.ReadAllText(path, Utf8) : ""; }
            catch (DecoderFallbackException ex) { throw new IOException("CoreTemp.ini 编码无法识别。", ex); }

            var lines = new List<string>();
            using (var reader = new StringReader(original))
            {
                string line;
                while ((line = reader.ReadLine()) != null) lines.Add(line);
            }
            var comparer = StringComparer.OrdinalIgnoreCase;
            // CoreTempMappingObjectEx is published normally. Leave the
            // independent SNMP interface and Windows startup settings alone.
            SetSection(lines, "Advanced", new Dictionary<string,string>(comparer) { { "ShowDTJ", "0;" } });
            SetSection(lines, "Display", new Dictionary<string,string>(comparer)
                { { "Fahr", "0;" }, { "Minimized", "1;" } });
            SetSection(lines, "General", new Dictionary<string,string>(comparer) { { "SingleInstance", "1;" } });
            SetSection(lines, "Windows 7 Taskbar button settings", new Dictionary<string,string>(comparer)
                { { "W7TBDisableMinimizeToTray", "0;" } });

            // The shared data supports up to 256 core readings and 128 CPUs.
            // Preconfigure all slots before the first sample exists. 1.21
            // needs individual sensor flags even with SystrayOption set.
            var sensors = new Dictionary<string,string>(comparer) {
                { "SystrayOption", "-1;" }, { "Sensor_Highest temperature", Hidden }
            };
            for (int i = 0; i < 256; i++) sensors.Add("Sensor_Core #" + i.ToString(CultureInfo.InvariantCulture), Hidden);
            for (int i = 0; i < 128; i++) sensors.Add("Sensor_CPU #" + i.ToString(CultureInfo.InvariantCulture), Hidden);
            SetSection(lines, Tray, sensors);

            string text = String.Join("\r\n", lines) + "\r\n";
            if (original == text) return;
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string backup = path + ".before-flowisland";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, Utf8)) writer.Write(text);
                if (existed) File.Replace(temp, path, File.Exists(backup) ? null : backup);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
