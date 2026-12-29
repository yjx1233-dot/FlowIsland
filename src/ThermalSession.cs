using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Island
{
    // One consent per app session. The helper can only send temperatures.
    internal sealed class ThermalSession : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint pid);
        NamedPipeServerStream active;
        readonly object gate = new object();
        volatile bool disposed;

        internal static bool Installed
        {
            get
            {
                try
                {
                    using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"))
                        return key != null;
                }
                catch (Exception) { return false; }
            }
        }

        internal bool Enabled { get { return Volatile.Read(ref active) != null; } }

        internal string Start()
        {
            lock (gate)
            {
                if (disposed || Enabled) return null;
                var token = Guid.NewGuid().ToString("N");
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = new NamedPipeServerStream("FlowIsland.Thermal." + token, PipeDirection.InOut,
                        1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    var wait = pipe.WaitForConnectionAsync();
                    var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--thermal-worker " + token)
                    {
                        Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden,
                        WorkingDirectory = Environment.SystemDirectory
                    };
                    using (var process = Process.Start(info))
                    {
                        uint pid;
                        if (!wait.Wait(8000) || !GetNamedPipeClientProcessId(pipe.SafePipeHandle, out pid) ||
                            process == null || pid != process.Id) return "测温进程连接失败。";
                    }
                    var first = Read(pipe);
                    if (first == null) return "未读到 CPU 温度，请检查 PawnIO 和处理器支持。";
                    if (!disposed)
                    {
                        Interlocked.Exchange(ref active, pipe);
                        pipe = null;
                        if (disposed) Stop();
                    }
                    return null;
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    return ex.NativeErrorCode == 1223 ? "已取消测温授权。" : "无法启动测温进程。";
                }
                catch (Exception) { return "测温连接失败，请检查驱动。"; }
                finally { if (pipe != null) pipe.Dispose(); }
            }
        }

        static SystemReading Read(NamedPipeServerStream pipe)
        {
            var query = Task.Run(() =>
            {
                try
                {
                    pipe.WriteByte(1);
                    using (var input = new BinaryReader(pipe, System.Text.Encoding.UTF8, true))
                    {
                        var source = (TemperatureSource)input.ReadByte();
                        double value = input.ReadDouble();
                        if ((source == TemperatureSource.IntegratedCores || source == TemperatureSource.IntegratedPackage) &&
                            value > 0 && value <= 150)
                            return new SystemReading { TemperatureStatus = source, CpuTemperature = value };
                    }
                }
                catch (IOException) { }
                catch (InvalidOperationException) { }
                return null;
            });
            return query.Wait(5000) ? query.Result : null;
        }

        internal SystemReading Sample()
        {
            if (!Enabled) return null;
            lock (gate)
            {
                var pipe = Volatile.Read(ref active);
                if (pipe == null) return null;
                SystemReading reading = Read(pipe);
                if (reading == null) Stop();
                return reading;
            }
        }

        internal void Stop()
        {
            var pipe = Interlocked.Exchange(ref active, null);
            if (pipe != null) pipe.Dispose();
        }

        public void Dispose() { disposed = true; Stop(); }
    }
}
