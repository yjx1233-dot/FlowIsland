using System;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Island
{
    internal sealed class SystemReading
    {
        internal string CpuName { get; set; }
        internal double? CpuUsage { get; set; }
        internal double? CpuTemperature { get; set; }
        internal TemperatureSource TemperatureStatus { get; set; }
        internal long? MemoryUsedBytes { get; set; }
        internal long? MemoryTotalBytes { get; set; }
    }

    // Single background reader owned by the hardware page. No timer or subscriptions.
    internal sealed class SystemMonitor : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            internal uint Length, Load;
            internal long Total, Available, PageFile, AvailablePageFile, Virtual, AvailableVirtual, Extended;
        }

        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("kernel32.dll")]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        readonly Stopwatch clock = Stopwatch.StartNew();
        string cpuName;
        bool baseline;
        long lastIdle, lastKernel, lastUser;
        long nextProbe;
        TemperatureSource wmiStatus = TemperatureSource.Missing;
        volatile bool disposed;

        static string ProcessorName()
        {
            try
            {
                var name = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                    "ProcessorNameString", "") as string;
                if (!String.IsNullOrWhiteSpace(name)) return name.Trim();
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.IO.IOException) { }
            return "CPU";
        }

        internal static double? Usage(long idle, long kernel, long user)
        {
            // The kernel counter already includes idle time.
            double total = (double)kernel + user;
            if (idle < 0 || kernel < 0 || user < 0 || total <= 0 || idle > total) return null;
            return 100.0 * (total - idle) / total;
        }

        // Local CPU/RAM path never opens WMI or waits for a graphics driver.
        internal SystemReading ReadFast()
        {
            var result = new SystemReading { CpuName = cpuName ?? "CPU" };
            if (disposed) return result;
            if (cpuName == null) cpuName = ProcessorName();
            result.CpuName = cpuName;
            long idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                if (baseline) result.CpuUsage = Usage(idle - lastIdle, kernel - lastKernel, user - lastUser);
                lastIdle = idle;
                lastKernel = kernel;
                lastUser = user;
                baseline = true;
            }
            else baseline = false;

            ReadMemory(result);
            return result;
        }

        internal static void ReadMemory(SystemReading result)
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (GlobalMemoryStatusEx(ref status) && status.Total > 0 &&
                status.Available >= 0 && status.Available <= status.Total)
            {
                result.MemoryTotalBytes = status.Total;
                result.MemoryUsedBytes = status.Total - status.Available;
            }
        }

        internal SystemReading Read(bool externalTemperature = true)
        {
            var result = ReadFast();
            if (disposed || !externalTemperature) return result;
            var status = TemperatureSource.Missing;
            result.CpuTemperature = CoreTempSource.Read(CoreTempSource.Mapping, ref status);
            if (!result.CpuTemperature.HasValue && clock.ElapsedMilliseconds >= nextProbe)
            {
                wmiStatus = TemperatureSource.Missing;
                foreach (string path in Providers)
                {
                    if (disposed) break;
                    result.CpuTemperature = Probe(path, ref wmiStatus);
                    if (result.CpuTemperature.HasValue)
                    {
                        wmiStatus = path == Providers[0] ? TemperatureSource.Libre : TemperatureSource.Open;
                        break;
                    }
                }
                if (!result.CpuTemperature.HasValue) nextProbe = clock.ElapsedMilliseconds + 10000;
            }
            result.TemperatureStatus = status == TemperatureSource.CoreTemp ||
                (status != TemperatureSource.Missing && !result.CpuTemperature.HasValue) ? status : wmiStatus;
            return result;
        }

        static readonly string[] Providers = { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" };

        // Require both a CPU hardware identifier and a known temperature label.
        // Generic ACPI thermal zones, mainboard sockets and GPU sensors are ambiguous.
        internal static int Priority(string id, string label, double value)
        {
            if (!(value > 0 && value <= 150) || id == null || label == null) return 0;
            if (!id.StartsWith("/amdcpu/", StringComparison.OrdinalIgnoreCase) &&
                !id.StartsWith("/intelcpu/", StringComparison.OrdinalIgnoreCase) &&
                !id.StartsWith("/cpu/", StringComparison.OrdinalIgnoreCase)) return 0;
            switch (label.Trim().ToLowerInvariant())
            {
                case "cpu package": case "cpu (tctl/tdie)": case "core (tctl/tdie)":
                case "tctl/tdie": case "core (tdie)": case "tdie": return 3;
                case "core max": case "cpu core max": return 2;
                case "cpu cores": case "cpu core": return 1;
            }
            return label.StartsWith("CPU Core #", StringComparison.OrdinalIgnoreCase) ||
                label.StartsWith("Core #", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        static double? Probe(string path, ref TemperatureSource status)
        {
            try
            {
                var timeout = TimeSpan.FromMilliseconds(800);
                var scope = new ManagementScope(path, new ConnectionOptions { Timeout = timeout });
                var query = new ObjectQuery("SELECT Identifier, Name, Value FROM Sensor WHERE SensorType='Temperature'");
                var options = new EnumerationOptions { Timeout = timeout, Rewindable = false };
                int rank = 0;
                double? best = null;
                using (var searcher = new ManagementObjectSearcher(scope, query, options))
                using (var rows = searcher.Get())
                {
                    status = TemperatureSource.NoReading;
                    foreach (ManagementBaseObject row in rows)
                    using (row)
                    {
                        double value;
                        if (!Double.TryParse(Convert.ToString(row["Value"], CultureInfo.InvariantCulture),
                            NumberStyles.Float, CultureInfo.InvariantCulture, out value)) continue;
                        int candidate = Priority(row["Identifier"] as string, row["Name"] as string, value);
                        if (candidate > rank || (candidate == rank && candidate > 0 && value > best))
                        {
                            best = value;
                            rank = candidate;
                        }
                    }
                }
                return best;
            }
            catch (ManagementException ex)
            {
                if (ex.ErrorCode == ManagementStatus.AccessDenied) status = TemperatureSource.Denied;
            }
            catch (COMException) { }
            catch (TimeoutException) { }
            catch (InvalidOperationException) { }
            catch (System.Security.SecurityException) { status = TemperatureSource.Denied; }
            catch (UnauthorizedAccessException) { status = TemperatureSource.Denied; }
            return null;
        }

        public void Dispose() { disposed = true; }
    }
}
