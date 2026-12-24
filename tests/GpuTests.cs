using System;

namespace Island
{
    internal static class GpuTests
    {
        const string A = "luid_0x00000000_0x00012473_phys_0";
        const string B = "luid_0x00000000_0x000139ac_phys_0";

        static void Check(bool success, string name)
        {
            if (!success) throw new InvalidOperationException("FAILED GPU: " + name);
        }

        // Deterministic, without starting a driver session in the regular smoke test.
        internal static void Run()
        {
            var counters = new GpuMonitor.Counters();
            var empty = new GpuReading();
            counters.Add("pid_1_" + A + "_eng_0_engtype_3D", Double.NaN, true);
            counters.Add("pid_2_" + A + "_eng_3_engtype_Copy", -1, true);
            counters.Add("pid_2_" + A + "_eng_bad_engtype_Copy", 25, true);
            counters.Add(A, Double.PositiveInfinity, false);
            counters.Fill(A, empty);
            Check(empty.Usage == null && empty.UsedBytes == null, "invalid or absent readings remain unknown");
            counters.Add("pid_1_" + A + "_eng_1_engtype_3D", 24.5, true);
            counters.Add("pid_2_" + A + "_eng_1_engtype_3D", 30, true);
            counters.Add("pid_1_" + A + "_eng_2_engtype_3D", 52, true);
            counters.Add("pid_1_" + B + "_eng_1_engtype_3D", 0, true);
            counters.Add(A, 5L << 30, false);
            counters.Add(B, 0, false);
            var first = new GpuReading();
            var second = new GpuReading();
            counters.Fill(A, first);
            counters.Fill(B.ToUpperInvariant(), second);
            Check(first.Usage == 54.5 && first.UsedBytes == (5L << 30), "sum per engine, busiest engine and 64-bit bytes");
            Check(second.Usage == 0 && second.UsedBytes == 0, "separate adapters and genuine idle values");
            counters.Add("pid_5_" + A + "_eng_1_engtype_3D", 50, true);
            var saturated = new GpuReading();
            counters.Fill(A, saturated);
            Check(saturated.Usage == 100 && first.Usage == 54.5, "bounded load and stable snapshots");
            counters.Sample();
            var stale = new GpuReading();
            counters.Fill(A, stale);
            Check(stale.Usage == null && stale.UsedBytes == null, "no stale metrics after failed sample");
            Check(GpuMonitor.IsRenderDevice(3) && !GpuMonitor.IsRenderDevice(322) &&
                !GpuMonitor.IsRenderDevice(261), "exclude indirect displays and software rendering");
            Check(GpuMonitor.TemperatureC(347) == 34.7 && GpuMonitor.TemperatureC(null) == null &&
                GpuMonitor.TemperatureC(0) == null && GpuMonitor.TemperatureC(-1) == null &&
                GpuMonitor.TemperatureC(Int32.MaxValue) == null, "WDDM temperature units and invalid values");
            var unused = new GpuMonitor();
            unused.Dispose();
            unused.Dispose();
            Check(unused.Read().Length == 0, "safe repeated disposal");
            Console.WriteLine("PASS GPU aggregation, adapter identity, missing metrics and lifetime");
        }
    }
}
