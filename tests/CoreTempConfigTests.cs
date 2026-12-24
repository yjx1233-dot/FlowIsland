using System;
using System.IO;
using System.Text;

namespace Island
{
    internal static class CoreTempConfigTests
    {
        static void Require(bool condition, string test)
        {
            if (!condition) throw new InvalidOperationException("FAILED Core Temp setup: " + test);
        }

        internal static void Run()
        {
            string directory = Path.Combine(Path.GetTempPath(), "FlowIsland.CoreTemp." + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(directory, "CoreTemp.ini");
            string backup = file + ".before-flowisland";
            try
            {
                CoreTempConfig.Apply(directory);
                string fresh = File.ReadAllText(file);
                Require(fresh.Contains("Minimized=1;") && fresh.Contains("SingleInstance=1;") &&
                    fresh.Contains("W7TBDisableMinimizeToTray=0;") && fresh.Contains("Fahr=0;") &&
                    fresh.Contains("ShowDTJ=0;") && !fresh.Contains("Startup") && !fresh.Contains("Snmp"),
                    "minimized single instance and absolute Celsius");
                Require(fresh.Contains("SystrayOption=-1;") && fresh.Contains("Sensor_Highest temperature=d8ff,0,0;") &&
                    fresh.Contains("Sensor_Core #0=d8ff,0,0;") && fresh.Contains("Sensor_Core #255=d8ff,0,0;") &&
                    fresh.Contains("Sensor_CPU #127=d8ff,0,0;"), "all built-in sensor slots");
                CoreTempConfig.Apply(directory);
                Require(File.ReadAllText(file) == fresh && !File.Exists(backup), "idempotent new install");
                Console.WriteLine("PASS Core Temp first-run single icon, Celsius and repeat configuration");

                string old = "[Display]\nMinimized=0;\nFahr=1;\nLabelColor=abc;\n[Advanced]\nShowDTJ=1;\n" +
                    "[System Tray]\nSystrayOption=3;\nSensor_Core #1=ff00,1,1;\nSensor_Power=ff00,1,1;\n" +
                    "SystrayFontSize=10;\n[Other]\n; 保留\nSensor_Custom=leave;\nMinimized=0;\n";
                File.WriteAllText(file, old, new UTF8Encoding(true));
                CoreTempConfig.Apply(directory);
                string converted = File.ReadAllText(file);
                Require(File.ReadAllText(backup) == old && converted.Contains("LabelColor=abc;") &&
                    converted.Contains("SystrayFontSize=10;") && converted.Contains("; 保留\r\nSensor_Custom=leave;\r\nMinimized=0;"),
                    "backup and unrelated settings");
                Require(!converted.Contains("ff00,1,1;") && converted.Contains("Sensor_Power=d8ff,0,0;") &&
                    !converted.Contains("ShowDTJ=1;") && !converted.Contains("SystrayOption=3;"),
                    "old numeric icons disabled");
                File.WriteAllText(file, converted.Replace("ShowDTJ=0;", "ShowDTJ=1;"));
                CoreTempConfig.Apply(directory);
                Require(File.ReadAllText(file) == converted && File.ReadAllText(backup) == old &&
                    Directory.GetFiles(directory).Length == 2, "repair preserves original backup and no staging files");
                Console.WriteLine("PASS Core Temp existing setup migration, backup and safe repeat repair");
            }
            finally
            {
                if (File.Exists(backup)) File.Delete(backup);
                if (File.Exists(file)) File.Delete(file);
                if (Directory.Exists(directory)) Directory.Delete(directory);
            }
        }
    }
}
