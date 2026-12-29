using System;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace Island
{
    internal enum TemperatureSource : byte
    {
        ReaderError, Missing, NoReading, Denied, CoreTemp, Libre, Open,
        IntegratedCores, IntegratedPackage
    }

    // Public CoreTempSharedDataEx layout, 4-byte alignment.
    // https://www.alcpu.com/CoreTemp/developers.html
    internal static class CoreTempSource
    {
        internal const string Mapping = "CoreTempMappingObjectEx";
        const int Cores = (256 + 128) * 4;
        const int Temperatures = Cores + 8;
        const int Fahrenheit = Temperatures + (256 + 4) * 4 + 100;

        internal static double? Read(string name)
        {
            TemperatureSource status = TemperatureSource.Missing;
            return Read(name, ref status);
        }

        internal static double? Read(string name, ref TemperatureSource status)
        {
            // Never keep the mapping alive after the producer closes.
            try
            {
                using (var map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read))
                using (var view = map.CreateViewAccessor(0, Fahrenheit + 2, MemoryMappedFileAccess.Read))
                {
                    status = TemperatureSource.NoReading;
                    uint cores = view.ReadUInt32(Cores), cpus = view.ReadUInt32(Cores + 4);
                    int units = view.ReadByte(Fahrenheit);
                    // A delta is not an absolute temperature. Don't guess a model's TjMax.
                    if (cpus == 0 || cpus > 128 || cores == 0 || cores > 256 / cpus ||
                        units > 1 || view.ReadByte(Fahrenheit + 1) != 0) return null;
                    double? max = null;
                    for (int i = 0; i < cores * cpus; ++i)
                    {
                        double value = view.ReadSingle(Temperatures + 4 * i);
                        if (units == 1) value = (value - 32) / 1.8;
                        if (!(value > 0 && value <= 150)) return null;
                        if (!max.HasValue || value > max) max = value;
                    }
                    // Discard the sample if units changed during the read.
                    if (!max.HasValue || view.ReadByte(Fahrenheit) != units ||
                        view.ReadByte(Fahrenheit + 1) != 0) return null;
                    status = TemperatureSource.CoreTemp;
                    return max;
                }
            }
            catch (FileNotFoundException) { }
            catch (IOException) { status = TemperatureSource.NoReading; }
            catch (UnauthorizedAccessException) { status = TemperatureSource.Denied; }
            catch (System.Security.SecurityException) { status = TemperatureSource.Denied; }
            return null;
        }
    }
}
