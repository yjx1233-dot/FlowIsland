using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Island
{
    // One isolated reader per visit. Read and Dispose run serially off the UI thread.
    internal sealed class SensorWorker : IDisposable
    {
        const int TimeoutMs = 6000;
        Process child;

        internal SensorWorker(bool cpuOnly = false)
        {
            var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, cpuOnly ? "--cpu-worker" : "--sensor-worker")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true
            };
            try { child = Process.Start(info); }
            catch (System.ComponentModel.Win32Exception) { } // Child launch unavailable.
        }

        internal HardwareSample Read(bool externalTemperature = true)
        {
            if (child == null) return new HardwareSample();
            var process = child;
            var reply = Task.Run(() =>
            {
                try
                {
                    process.StandardInput.WriteLine(externalTemperature ? "read" : "metrics");
                    return Receive(new BinaryReader(process.StandardOutput.BaseStream));
                }
                catch (Exception) { return null; } // Worker crashed or pipe closed.
            });
            if (reply.Wait(TimeoutMs) && reply.Result != null) return reply.Result;
            Dispose(); // Don't respawn a broken driver on every timer tick.
            return new HardwareSample();
        }

        public void Dispose()
        {
            if (child == null) return;
            using (var process = child)
            {
                child = null;
                try { process.StandardInput.Close(); } // EOF requests normal driver cleanup.
                catch (IOException) { }
                try
                {
                    if (!process.WaitForExit(400))
                    {
                        process.Kill();
                        process.WaitForExit(1000);
                    }
                }
                catch (InvalidOperationException) { } // Already exited.
                catch (System.ComponentModel.Win32Exception) { }
                process.StandardOutput.Close();
            }
        }

        internal static int Serve(bool cpuOnly = false)
        {
            try
            {
                using (var watchdog = new Timer(_ => Environment.Exit(2), null, Timeout.Infinite, Timeout.Infinite))
                // Process.StandardInput may write a BOM in a UTF-8 console.
                using (var input = new StreamReader(Console.OpenStandardInput()))
                using (var output = new BinaryWriter(Console.OpenStandardOutput()))
                using (var cpu = new SystemMonitor())
                using (var gpu = cpuOnly ? null : new GpuMonitor())
                {
                    string command;
                    while ((command = input.ReadLine()) == "read" || command == "metrics")
                    {
                        // Also bound a stuck native call if the parent disappears mid-read.
                        watchdog.Change(TimeoutMs * 2, Timeout.Infinite);
                        var sample = new HardwareSample();
                        try { sample.System = cpu.Read(command == "read"); } catch (Exception) { }
                        try { if (gpu != null) sample.Cards = gpu.Read(); } catch (Exception) { }
                        var system = sample.System;
                        Send(output, system.CpuName, system.CpuUsage, system.CpuTemperature,
                             system.MemoryUsedBytes, system.MemoryTotalBytes);
                        output.Write(sample.Cards.Length);
                        foreach (var card in sample.Cards)
                            Send(output, card.Name, card.Usage, card.Temperature, card.UsedBytes, card.TotalBytes);
                        output.Write((byte)system.TemperatureStatus);
                        output.Flush();
                        watchdog.Change(Timeout.Infinite, Timeout.Infinite);
                    }
                    watchdog.Change(TimeoutMs, Timeout.Infinite);
                }
                return 0;
            }
            catch (Exception) { return 1; }
        }

        // Fixed fields over private inherited pipes. NaN and -1 preserve missing readings.
        static void Send(BinaryWriter output, string name, double? usage, double? temperature, long? used, long? total)
        {
            output.Write(name ?? "");
            output.Write(usage ?? double.NaN);
            output.Write(temperature ?? double.NaN);
            output.Write(used ?? -1);
            output.Write(total ?? -1);
        }

        static string Name(BinaryReader input) { string s = input.ReadString(); return s.Length == 0 ? null : s; }
        static double? Metric(BinaryReader input) { double d = input.ReadDouble(); return double.IsNaN(d) ? (double?)null : d; }
        static long? Bytes(BinaryReader input) { long n = input.ReadInt64(); return n < 0 ? (long?)null : n; }

        static HardwareSample Receive(BinaryReader input)
        {
            var sample = new HardwareSample();
            var system = sample.System;
            system.CpuName = Name(input);
            system.CpuUsage = Metric(input);
            system.CpuTemperature = Metric(input);
            system.MemoryUsedBytes = Bytes(input);
            system.MemoryTotalBytes = Bytes(input);
            int count = input.ReadInt32();
            if (count < 0 || count > 128) throw new InvalidDataException();
            sample.Cards = new GpuReading[count];
            for (int i = 0; i < count; ++i)
                sample.Cards[i] = new GpuReading {
                    Name = Name(input), Usage = Metric(input), Temperature = Metric(input),
                    UsedBytes = Bytes(input), TotalBytes = Bytes(input)
                };
            system.TemperatureStatus = (TemperatureSource)input.ReadByte();
            return sample;
        }
    }
}
