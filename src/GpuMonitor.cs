using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Island
{
    internal sealed class GpuReading
    {
        public string Name { get; internal set; }
        public double? Usage { get; internal set; }
        public double? Temperature { get; internal set; }
        public long? UsedBytes { get; internal set; }
        public long? TotalBytes { get; internal set; }
    }

    // One monitor per open hardware page. Read owns all native calls until it returns.
    internal sealed class GpuMonitor : IDisposable
    {
        readonly object gate = new object();
        bool reading, disposed, initialized, nvml;
        static readonly GpuReading[] Empty = new GpuReading[0];
        readonly List<Device> devices = new List<Device>();
        readonly Counters counters = new Counters();

        sealed class Device
        {
            internal string Name, Instance;
            internal ulong Luid;
            internal long? Dedicated;
            internal IntPtr Nvidia;
        }

        public GpuReading[] Read()
        {
            lock (gate)
            {
                if (disposed || reading || IntPtr.Size != 8) return Empty;
                reading = true;
            }
            try
            {
                if (!initialized) Initialize();
                counters.Sample();
                var rows = new GpuReading[devices.Count];
                for (int i = 0; i < devices.Count; i++)
                {
                    var device = devices[i];
                    var row = new GpuReading { Name = device.Name, TotalBytes = device.Dedicated };
                    if (device.Nvidia != IntPtr.Zero) ReadNvidia(device.Nvidia, row);
                    else
                    {
                        counters.Fill(device.Instance, row);
                        row.Temperature = WindowsTemperature(device.Luid);
                    }
                    rows[i] = row;
                }
                return rows;
            }
            finally
            {
                bool release;
                lock (gate) { reading = false; release = disposed; }
                if (release) Release();
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                if (reading) return;
            }
            Release();
        }

        void Release()
        {
            counters.Close();
            if (nvml)
            {
                try { nvmlShutdown(); }
                catch (EntryPointNotFoundException) { }
            }
            devices.Clear();
        }

        void Initialize()
        {
            initialized = true;
            try
            {
                uint count;
                nvml = nvmlInit_v2() == 0;
                if (nvml && nvmlDeviceGetCount_v2(out count) == 0)
                {
                    for (uint i = 0; i < count; i++)
                    {
                        IntPtr handle;
                        var name = new StringBuilder(256);
                        if (nvmlDeviceGetHandleByIndex_v2(i, out handle) == 0 &&
                            nvmlDeviceGetName(handle, name, (uint)name.Capacity) == 0)
                            devices.Add(new Device { Name = name.ToString(), Nvidia = handle });
                    }
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (BadImageFormatException) { }

            int nvidiaCount = devices.Count;
            try { AddWindowsDevices(nvidiaCount); }
            catch (ExternalException) { }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
            if (devices.Count > nvidiaCount)
            {
                try { counters.Open(); }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { counters.Close(); }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Memory { internal ulong Total, Free, Used; }
        [StructLayout(LayoutKind.Sequential)]
        struct Utilization { internal uint Gpu, Memory; }

        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlInit_v2();
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlShutdown();
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr handle);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetName(IntPtr handle, StringBuilder name, uint size);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetUtilizationRates(IntPtr handle, out Utilization usage);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetTemperature(IntPtr handle, uint sensor, out uint temperature);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetMemoryInfo(IntPtr handle, out Memory memory);

        static void ReadNvidia(IntPtr handle, GpuReading row)
        {
            Utilization usage;
            Memory memory;
            uint temperature;
            try
            {
                if (nvmlDeviceGetUtilizationRates(handle, out usage) == 0 && usage.Gpu <= 100)
                    row.Usage = usage.Gpu;
            }
            catch (EntryPointNotFoundException) { }
            try
            {
                if (nvmlDeviceGetTemperature(handle, 0, out temperature) == 0 && temperature > 0 && temperature <= 150)
                    row.Temperature = temperature;
            }
            catch (EntryPointNotFoundException) { }
            try
            {
                if (nvmlDeviceGetMemoryInfo(handle, out memory) == 0 && memory.Total > 0 &&
                    memory.Total <= Int64.MaxValue && memory.Used <= memory.Total)
                {
                    row.TotalBytes = (long)memory.Total;
                    row.UsedBytes = (long)memory.Used;
                }
            }
            catch (EntryPointNotFoundException) { }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Description
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string Name;
            internal uint Vendor, DeviceId, Subsystem, Revision;
            internal ulong DedicatedVideo, DedicatedSystem, Shared, Luid;
            internal uint Flags;
        }

        [DllImport("dxgi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);
        delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter);
        delegate int GetDesc1(IntPtr adapter, out Description description);

        static Delegate Method(IntPtr instance, int slot, Type type)
        {
            var table = Marshal.ReadIntPtr(instance);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), type);
        }

        void AddWindowsDevices(int nvidiaCount)
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            IntPtr factory;
            if (CreateDXGIFactory1(ref iid, out factory) < 0) return;
            try
            {
                var enumerate = (EnumAdapters1)Method(factory, 12, typeof(EnumAdapters1));
                var matched = new bool[nvidiaCount];
                IntPtr adapter;
                for (uint index = 0; enumerate(factory, index, out adapter) == 0; ++index)
                {
                    try
                    {
                        var describe = (GetDesc1)Method(adapter, 10, typeof(GetDesc1));
                        Description d;
                        if (describe(adapter, out d) < 0 || (d.Flags & 3) != 0 || d.Vendor == 0 ||
                            String.IsNullOrWhiteSpace(d.Name)) continue;
                        // An indirect display can borrow a real GPU's name and PCI ID.
                        // Exclude display-only, software and indirect WDDM adapters.
                        if (!IsRenderDevice(QueryAdapter(d.Luid, 15, 4, 0))) continue;
                        // NVML device indices and DXGI adapter indices have unrelated orders.
                        if (d.Vendor == 0x10DE)
                        {
                            int i = 0;
                            while (i < nvidiaCount && (matched[i] || devices[i].Name != d.Name)) i++;
                            if (i < nvidiaCount) { matched[i] = true; continue; }
                        }
                        devices.Add(new Device {
                            Name = d.Name, Luid = d.Luid,
                            Instance = String.Format(CultureInfo.InvariantCulture, "luid_0x{0:x8}_0x{1:x8}_phys_0",
                                d.Luid >> 32, (uint)d.Luid),
                            Dedicated = d.DedicatedVideo > 0 && d.DedicatedVideo <= Int64.MaxValue
                                ? (long?)d.DedicatedVideo : null
                        });
                    }
                    finally { Marshal.Release(adapter); }
                }
            }
            finally { Marshal.Release(factory); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct OpenAdapter { internal uint Low, High, Handle; }
        [StructLayout(LayoutKind.Sequential)]
        struct Query { internal uint Handle, Type; internal IntPtr Data; internal uint Size; }
        [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapter open);
        [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Query query);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint handle);

        internal static bool IsRenderDevice(int? flags)
        {
            return !flags.HasValue || (flags.Value & (1 | 4 | 64)) == 1;
        }

        static double? WindowsTemperature(ulong luid)
        {
            // KMTQAITYPE_ADAPTERPERFDATA, physical adapter 0, temperature in tenths of a degree.
            return TemperatureC(QueryAdapter(luid, 62, 64, 56));
        }

        internal static double? TemperatureC(int? raw)
        {
            return raw > 0 && raw <= 1500 ? raw / 10.0 : null;
        }

        static int? QueryAdapter(ulong luid, uint type, uint size, int offset)
        {
            try { return ReadAdapter(luid, type, size, offset); }
            catch (EntryPointNotFoundException) { return null; }
        }

        static int? ReadAdapter(ulong luid, uint type, uint size, int offset)
        {
            var open = new OpenAdapter { Low = (uint)luid, High = (uint)(luid >> 32) };
            if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return null;
            IntPtr data = IntPtr.Zero;
            try
            {
                data = Marshal.AllocHGlobal(64);
                for (int i = 0; i < 64; i += 8) Marshal.WriteInt64(data, i, 0);
                var query = new Query { Handle = open.Handle, Type = type, Data = data, Size = size };
                if (D3DKMTQueryAdapterInfo(ref query) != 0) return null;
                return Marshal.ReadInt32(data, offset);
            }
            finally
            {
                Marshal.FreeHGlobal(data);
                D3DKMTCloseAdapter(ref open.Handle);
            }
        }

        internal sealed class Counters
        {
            const uint MoreData = 0x800007D2;
            const uint DoubleFormat = 0x200;
            IntPtr query, engines, memory, buffer;
            uint capacity;
            bool primed;
            readonly Dictionary<string, double> values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            [DllImport("pdh.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern uint PdhOpenQueryW(IntPtr source, UIntPtr context, out IntPtr query);
            [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern uint PdhAddEnglishCounterW(IntPtr query, string path, UIntPtr context, out IntPtr counter);
            [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern uint PdhCollectQueryData(IntPtr query);
            [DllImport("pdh.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr data);
            [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern uint PdhCloseQuery(IntPtr query);

            public void Open()
            {
                IntPtr opened;
                if (PdhOpenQueryW(IntPtr.Zero, UIntPtr.Zero, out opened) != 0) return;
                query = opened;
                if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", UIntPtr.Zero, out engines) != 0)
                    engines = IntPtr.Zero;
                if (PdhAddEnglishCounterW(query, @"\GPU Adapter Memory(*)\Dedicated Usage", UIntPtr.Zero, out memory) != 0)
                    memory = IntPtr.Zero;
            }

            public void Sample()
            {
                values.Clear();
                if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) { primed = false; return; }
                if (primed) Fetch(engines, true);
                Fetch(memory, false);
                primed = true;
            }

            void Fetch(IntPtr counter, bool engine)
            {
                if (counter == IntPtr.Zero) return;
                uint bytes = capacity, count;
                uint status = PdhGetFormattedCounterArrayW(counter, DoubleFormat, ref bytes, out count, buffer);
                if (status == MoreData)
                {
                    if (bytes == 0 || bytes > 32 * 1024 * 1024) return;
                    var grown = Marshal.AllocHGlobal((int)bytes);
                    Marshal.FreeHGlobal(buffer);
                    buffer = grown;
                    capacity = bytes;
                    status = PdhGetFormattedCounterArrayW(counter, DoubleFormat, ref bytes, out count, buffer);
                }
                // PDH_FMT_COUNTERVALUE_ITEM_W on x64: name pointer, status, padding, double.
                if (status != 0 || count > capacity / 24) return;
                for (int i = 0; i < count; ++i)
                {
                    var item = IntPtr.Add(buffer, 24 * i);
                    if ((uint)Marshal.ReadInt32(item, 8) > 1) continue;
                    string instance = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                    Add(instance, BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16)), engine);
                }
            }

            internal void Add(string instance, double value, bool engine)
            {
                if (String.IsNullOrEmpty(instance) || value < 0 || Double.IsNaN(value) || Double.IsInfinity(value)) return;
                if (!engine) { values[instance] = value; return; }
                // Remove the PID prefix and engine type suffix. Sum the processes
                // on each physical engine before choosing the busiest engine.
                int start = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                int end = instance.IndexOf("_engtype_", StringComparison.OrdinalIgnoreCase);
                if (start < 0 || end <= start) return;
                int marker = instance.IndexOf("_eng_", start, StringComparison.OrdinalIgnoreCase);
                if (marker < 0 || end <= marker + 5) return;
                for (int i = marker + 5; i < end; i++)
                    if (instance[i] < '0' || instance[i] > '9') return;
                string key = instance.Substring(start, end - start);
                double previous;
                values.TryGetValue(key, out previous);
                values[key] = Math.Min(previous + value, 100);
            }

            internal void Fill(string instance, GpuReading row)
            {
                double bytes;
                if (values.TryGetValue(instance, out bytes) && bytes < Int64.MaxValue) row.UsedBytes = (long)bytes;
                string prefix = instance + "_eng_";
                foreach (var pair in values)
                    if (pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                        (!row.Usage.HasValue || pair.Value > row.Usage)) row.Usage = pair.Value;
            }

            public void Close()
            {
                if (query != IntPtr.Zero) PdhCloseQuery(query);
                Marshal.FreeHGlobal(buffer);
                query = buffer = IntPtr.Zero;
                capacity = 0;
                values.Clear();
            }
        }
    }
}
