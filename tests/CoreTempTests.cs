using System;
using System.IO.MemoryMappedFiles;

namespace Island
{
    internal static class CoreTempTests
    {
        const int CoreCount = 1536, CpuCount = 1540, Temperatures = 1544;
        const int Fahrenheit = 2684, Delta = 2685, Version = 2688;

        static void Expect(string name, double? expected, string test)
        {
            double? actual = CoreTempSource.Read(name);
            if (actual.HasValue != expected.HasValue || (actual.HasValue &&
                !(Math.Abs(actual.Value - expected.Value) < 0.001)))
                throw new InvalidOperationException("FAILED Core Temp " + test);
        }

        internal static void Run()
        {
            string name = @"Local\FlowIsland.Test.CoreTemp." + Guid.NewGuid().ToString("N");
            Expect(name, null, "missing mapping");
            using (var map = MemoryMappedFile.CreateNew(name, 8192))
            using (var data = map.CreateViewAccessor())
            {
                data.Write(Version, 2u);
                data.Write(CoreCount, 3u);
                data.Write(CpuCount, 1u);
                data.Write(Temperatures, 40.5f);
                data.Write(Temperatures + 4, 72.25f);
                data.Write(Temperatures + 8, 54f);
                data.Write(Temperatures + 12, 120f); // Unused slot must not be included.
                Expect(name, 72.25, "hottest reported core");
                data.Write(Temperatures + 8, 150f);
                Expect(name, 150, "inclusive limit");
                foreach (float invalid in new[] { 0f, -1f, 150.5f, float.NaN,
                    float.PositiveInfinity, float.NegativeInfinity })
                {
                    data.Write(Temperatures + 8, invalid);
                    Expect(name, null, "invalid reading among valid cores");
                }
                data.Write(Temperatures + 8, 176f);
                data.Write(Fahrenheit, (byte)1);
                Expect(name, 80, "Fahrenheit before range validation");
                data.Write(Temperatures + 8, 32f);
                Expect(name, null, "zero Celsius from Fahrenheit");
                data.Write(Temperatures + 8, 55f);
                data.Write(Fahrenheit, (byte)2);
                Expect(name, null, "invalid Fahrenheit flag");
                data.Write(Fahrenheit, (byte)0);
                data.Write(Delta, (byte)1);
                Expect(name, null, "delta to TjMax");
                data.Write(Delta, (byte)2);
                Expect(name, null, "invalid delta flag");
                data.Write(Delta, (byte)0);
                foreach (uint invalid in new[] { 0u, 257u, UInt32.MaxValue })
                {
                    data.Write(CoreCount, invalid);
                    Expect(name, null, "invalid core count");
                    data.Write(CoreCount, 3u);
                    data.Write(CpuCount, invalid);
                    Expect(name, null, "invalid CPU count");
                    data.Write(CpuCount, 1u);
                }
                data.Write(CoreCount, 129u);
                data.Write(CpuCount, 2u);
                Expect(name, null, "combined core count exceeds array");
                data.Write(CoreCount, 3u);
                data.Write(CpuCount, 1u);
                Expect(name, 72.25, "recovery after invalid input");
            }
            Expect(name, null, "mapping released");
            Console.WriteLine("PASS isolated Core Temp memory mapping and validation");
        }
    }
}
