using System;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace Island
{
    // Only this entry point runs elevated. No settings, downloads or UI.
    internal static class IntegratedTemperature
    {
        internal static bool IsCore(string label)
        {
            if (label == null) return false;
            foreach (string prefix in new[] { "P-Core #", "E-Core #", "CPU Core #", "Core #" })
            {
                int number;
                if (label.StartsWith(prefix, StringComparison.Ordinal) &&
                    int.TryParse(label.Substring(prefix.Length), out number) && number > 0) return true;
            }
            return label == "CPU Core";
        }

        internal static void Consider(SystemReading result, string name, double value)
        {
            if (!(value > 0 && value <= 150)) return;
            bool core = IsCore(name);
            if (!core && name != "CPU Package" && name != "Core (Tctl/Tdie)" &&
                name != "CPU (Tctl/Tdie)" && name != "Core (Tdie)") return;
            bool hasCore = result.TemperatureStatus == TemperatureSource.IntegratedCores;
            if (hasCore && !core) return;
            if (core == hasCore && result.CpuTemperature >= value) return;
            result.CpuTemperature = value;
            result.TemperatureStatus = core ? TemperatureSource.IntegratedCores : TemperatureSource.IntegratedPackage;
        }

        internal static int Serve(string token)
        {
            Guid id;
            if (!Guid.TryParseExact(token, "N", out id)) return 1;
            try
            {
                using (var pipe = new NamedPipeClientStream(".", "FlowIsland.Thermal." + id.ToString("N"),
                    PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification))
                {
                    pipe.Connect(5000);
                    AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                    MonitorCpu(pipe);
                }
                return 0;
            }
            catch (Exception) { return 1; }
        }

        static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            using (var source = Program.Resource("thermal." + name + ".dll"))
            {
                if (source == null) return null;
                using (var reader = new BinaryReader(source))
                    return Assembly.Load(reader.ReadBytes((int)source.Length));
            }
        }

        // Resolve the embedded assemblies before the JIT needs the Computer type.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void MonitorCpu(Stream pipe)
        {
            var computer = new Computer { IsCpuEnabled = true };
            using (var watchdog = new Timer(_ => Environment.Exit(2), null, 10000, Timeout.Infinite))
            using (var output = new BinaryWriter(pipe))
            try
            {
                computer.Open();
                watchdog.Change(Timeout.Infinite, Timeout.Infinite);
                while (pipe.ReadByte() == 1)
                {
                    watchdog.Change(8000, Timeout.Infinite);
                    var sample = new SystemReading();
                    foreach (var cpu in computer.Hardware)
                    {
                        if (cpu.HardwareType != HardwareType.Cpu) continue;
                        cpu.Update();
                        // Compute the maximum from this tick. Core Max can retain an old
                        // value after a failed update. Never use Distance to TjMax.
                        foreach (var sensor in cpu.Sensors)
                            if (sensor.SensorType == SensorType.Temperature && sensor.Value.HasValue)
                                Consider(sample, sensor.Name, sensor.Value.Value);
                    }
                    output.Write((byte)sample.TemperatureStatus);
                    output.Write(sample.CpuTemperature ?? double.NaN);
                    output.Flush();
                    watchdog.Change(Timeout.Infinite, Timeout.Infinite);
                }
            }
            finally
            {
                watchdog.Change(5000, Timeout.Infinite);
                computer.Close();
            }
        }
    }
}
