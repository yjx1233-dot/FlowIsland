using System;
using System.Threading;

namespace Island
{
    internal static class SystemMonitorTests
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("FAILED system monitor: " + name);
        }

        internal static void Run()
        {
            Check(SystemMonitor.Usage(60, 70, 30) == 40, "idle included in kernel time");
            Check(SystemMonitor.Usage(100, 100, 0) == 0 && SystemMonitor.Usage(0, 0, 100) == 100,
                "CPU extremes");
            Check(!SystemMonitor.Usage(0, 0, 0).HasValue && !SystemMonitor.Usage(9, 1, 2).HasValue &&
                !SystemMonitor.Usage(1, -2, 3).HasValue, "counter reset or no sample");
            const string id = "/amdcpu/0/temperature/1";
            Check(SystemMonitor.Priority(id, "Core (Tctl/Tdie)", 63.5) >
                SystemMonitor.Priority(id, "CPU Core #1", 70), "prefer package to individual cores");
            Check(SystemMonitor.Priority("/intelcpu/0/temperature/3", "CPU Package", 64) == 3,
                "Intel package");
            Check(SystemMonitor.Priority("/mainboard/0/temperature/1", "CPU Package", 64) == 0 &&
                SystemMonitor.Priority("/nvidiagpu/0/temperature/1", "CPU Package", 64) == 0 &&
                SystemMonitor.Priority(id, "CCD1", 44) == 0, "reject ambiguous sensors");
            foreach (double invalid in new[] { 0, -1, 255, double.NaN, double.PositiveInfinity })
                Check(SystemMonitor.Priority(id, "CPU Package", invalid) == 0, "bad temperature");

            var pick = new SystemReading();
            foreach (var ignored in new[] { "Core Max", "Core Average", "CPU Core #1 Distance to TjMax",
                "P-Core #1 Distance to TjMax", "TZ00", "GPU Core" })
                IntegratedTemperature.Consider(pick, ignored, 91);
            Check(!pick.CpuTemperature.HasValue, "no stale max, delta or generic temperatures");
            IntegratedTemperature.Consider(pick, "CPU Package", 75);
            Check(pick.TemperatureStatus == TemperatureSource.IntegratedPackage, "package fallback");
            IntegratedTemperature.Consider(pick, "P-Core #4", 54);
            IntegratedTemperature.Consider(pick, "E-Core #12", 61);
            IntegratedTemperature.Consider(pick, "CPU Package", 79);
            IntegratedTemperature.Consider(pick, "CPU Core #1", 46);
            foreach (double invalid in new[] { 0, -1, 255, double.NaN, double.PositiveInfinity })
                IntegratedTemperature.Consider(pick, "Core #1", invalid);
            Check(pick.TemperatureStatus == TemperatureSource.IntegratedCores && pick.CpuTemperature == 61,
                "current hottest hybrid core wins");
            Check(IntegratedTemperature.Serve("bad-token") != 0, "invalid pipe ignored");
            using (var isolated = new SensorWorker(true))
            {
                var local = isolated.Read(false).System;
                Check(!local.CpuTemperature.HasValue && local.MemoryTotalBytes > 0, "no external temperature in integrated mode");
            }

            var monitor = new SystemMonitor();
            using (monitor)
            {
                var first = monitor.Read();
                Check(!first.CpuUsage.HasValue, "initial sample has no interval");
                Thread.Sleep(175);
                var reading = monitor.Read();
                Check(!String.IsNullOrWhiteSpace(reading.CpuName), "processor name");
                Check(reading.CpuUsage >= 0 && reading.CpuUsage <= 100, "native CPU");
                Check(reading.MemoryTotalBytes > 0 && reading.MemoryUsedBytes >= 0 &&
                    reading.MemoryUsedBytes <= reading.MemoryTotalBytes, "native RAM");
                Console.WriteLine("PASS CPU {0} {1:F1}% RAM {2:F2}/{3:F2} GiB CPU temperature {4}",
                    reading.CpuName, reading.CpuUsage, reading.MemoryUsedBytes / 1073741824.0,
                    reading.MemoryTotalBytes / 1073741824.0,
                    reading.CpuTemperature.HasValue ? reading.CpuTemperature.Value.ToString("F1") : "unavailable");
            }
            var stopped = monitor.Read();
            Check(!stopped.CpuUsage.HasValue && !stopped.MemoryUsedBytes.HasValue &&
                !stopped.CpuTemperature.HasValue, "no sample after disposal");
        }
    }
}
