using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Island
{
    // Refresh and dispose on the same thread (normally the UI timer's thread).
    internal sealed class SystemStatus : IDisposable
    {
        private readonly Stopwatch endpointAge = new Stopwatch();
        private IAudioEndpointVolume endpoint;
        private bool disposed;

        public SystemStatus()
        {
            Volume = Battery = -1;
        }

        public int Volume { get; private set; }
        public bool Muted { get; private set; }
        public int Battery { get; private set; }
        public bool Charging { get; private set; }
        public bool PluggedIn { get; private set; }

        public void Refresh()
        {
            if (disposed) return;

            PowerStatus power;
            bool valid = GetSystemPowerStatus(out power);
            PluggedIn = valid && power.ACLineStatus == 1;
            // Both "no battery" (128) and "unknown" (255) have the high bit set.
            bool hasBattery = valid && (power.BatteryFlag & 128) == 0;
            Battery = hasBattery && power.BatteryLifePercent <= 100 ? power.BatteryLifePercent : -1;
            Charging = hasBattery && (power.BatteryFlag & 8) != 0;

            Volume = -1;
            Muted = false;
            try
            {
                // Recheck periodically: the old output can remain valid after a switch.
                // Also limits activation attempts when there is no playback device.
                if (!endpointAge.IsRunning || endpointAge.ElapsedMilliseconds >= 2000)
                {
                    endpointAge.Restart();
                    ReleaseEndpoint();
                    OpenDefaultOutput();
                }
                if (endpoint == null) return;

                float scalar;
                bool muted;
                if (endpoint.GetMasterVolumeLevelScalar(out scalar) >= 0 &&
                    endpoint.GetMute(out muted) >= 0 && scalar >= 0 && scalar <= 1)
                {
                    Volume = (int)Math.Round(scalar * 100, MidpointRounding.AwayFromZero);
                    Muted = muted;
                    return;
                }
            }
            catch (COMException) { } // Audio service or device unavailable.
            catch (InvalidCastException) { } // Core Audio interface unavailable.
            ReleaseEndpoint();
        }

        private void OpenDefaultOutput()
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device = null;
            try
            {
                const int render = 0, console = 0, clsctxAll = 23;
                if (enumerator.GetDefaultAudioEndpoint(render, console, out device) < 0) return;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, clsctxAll, IntPtr.Zero, out endpoint) < 0)
                    ReleaseEndpoint();
            }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(enumerator);
            }
        }

        private void ReleaseEndpoint()
        {
            if (endpoint == null) return;
            Marshal.ReleaseComObject(endpoint);
            endpoint = null;
        }

        public void Dispose()
        {
            disposed = true;
            ReleaseEndpoint();
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemPowerStatus(out PowerStatus status);

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerStatus
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public uint BatteryLifeTime, BatteryFullLifeTime;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters,
                                       out IAudioEndpointVolume volume);
        }

        // Preserve the native vtable order through GetMute. Only the two getters
        // marked PreserveSig are called, so device loss can be handled by HRESULT.
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr callback);
            void UnregisterControlChangeNotify(IntPtr callback);
            void GetChannelCount(out uint count);
            void SetMasterVolumeLevel(float level, IntPtr context);
            void SetMasterVolumeLevelScalar(float level, IntPtr context);
            void GetMasterVolumeLevel(out float level);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel, float level, IntPtr context);
            void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
            void GetChannelVolumeLevel(uint channel, out float level);
            void GetChannelVolumeLevelScalar(uint channel, out float level);
            void SetMute(bool muted, IntPtr context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }
    }
}
