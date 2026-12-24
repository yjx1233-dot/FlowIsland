using System;
using System.Runtime.InteropServices;

namespace Island
{
    internal enum AudioActivity { Missing, Inactive, Quiet, Active, Signal }

    // Synchronous Core Audio queries run on the media worker. No audio is captured.
    internal static class AudioSessions
    {
        // Own the native references returned by Core Audio. Releasing one never
        // disconnects a managed COM wrapper held by SystemStatus on the UI thread.
        [DllImport("ole32.dll")]
        static extern int CoInitializeEx(IntPtr reserved, int mode);
        [DllImport("ole32.dll")]
        static extern void CoUninitialize();
        [DllImport("ole32.dll", ExactSpelling = true)]
        static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, int context,
                                           ref Guid iid, out IntPtr instance);

        delegate int EnumEndpoints(IntPtr self, int flow, int mask, out IntPtr devices);
        delegate int Activate(IntPtr self, ref Guid iid, int context, IntPtr args, out IntPtr manager);
        delegate int GetSessions(IntPtr self, out IntPtr sessions);
        delegate int ReadInt(IntPtr self, out int value);
        delegate int ReadFloat(IntPtr self, out float value);
        delegate int ReadItem(IntPtr self, int index, out IntPtr item);

        static T Method<T>(IntPtr instance, int slot) where T : class
        {
            var table = Marshal.ReadIntPtr(instance);
            var address = Marshal.ReadIntPtr(table, slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        // An inactive session is evidence of a paused player. An absent session
        // or unavailable output leaves the playback state unknown.
        internal static AudioActivity Observe(int processId)
        {
            if (processId <= 0) return AudioActivity.Missing;
            const int apartmentChanged = unchecked((int)0x80010106);
            int initialized = CoInitializeEx(IntPtr.Zero, 0);
            if (initialized < 0 && initialized != apartmentChanged) return AudioActivity.Missing;
            IntPtr enumerator = IntPtr.Zero, devices = IntPtr.Zero;
            try
            {
                var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
                var iid = new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6");
                const int inProcServer = 1, render = 0, active = 1;
                if (CoCreateInstance(ref clsid, IntPtr.Zero, inProcServer, ref iid, out enumerator) < 0)
                    return AudioActivity.Missing;
                // IMMDeviceEnumerator::EnumAudioEndpoints includes non-default outputs.
                if (Method<EnumEndpoints>(enumerator, 3)(enumerator, render, active, out devices) < 0)
                    return AudioActivity.Missing;
                return Scan(devices, processId, ReadDevice);
            }
            finally
            {
                if (devices != IntPtr.Zero) Marshal.Release(devices);
                if (enumerator != IntPtr.Zero) Marshal.Release(enumerator);
                if (initialized >= 0) CoUninitialize();
            }
        }

        // IMMDeviceCollection and IAudioSessionEnumerator both expose GetCount
        // and an indexed accessor in slots 3 and 4. Active wins across all outputs.
        static AudioActivity Scan(IntPtr collection, int processId, Func<IntPtr, int, AudioActivity> read)
        {
            int count;
            if (Method<ReadInt>(collection, 3)(collection, out count) < 0) return AudioActivity.Missing;
            var item = Method<ReadItem>(collection, 4);
            var result = AudioActivity.Missing;
            for (int i = 0; i < count; ++i)
            {
                IntPtr entry;
                if (item(collection, i, out entry) < 0 || entry == IntPtr.Zero) continue;
                try
                {
                    var state = read(entry, processId);
                    if (state == AudioActivity.Signal) return state;
                    if (state > result) result = state;
                }
                finally { Marshal.Release(entry); }
            }
            return result;
        }

        static AudioActivity ReadDevice(IntPtr device, int processId)
        {
            var iid = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
            IntPtr manager = IntPtr.Zero, sessions = IntPtr.Zero;
            try
            {
                // IMMDevice::Activate, IAudioSessionManager2::GetSessionEnumerator
                const int clsctxAll = 23;
                if (Method<Activate>(device, 3)(device, ref iid, clsctxAll, IntPtr.Zero, out manager) < 0)
                    return AudioActivity.Missing;
                if (Method<GetSessions>(manager, 5)(manager, out sessions) < 0) return AudioActivity.Missing;
                return Scan(sessions, processId, ReadSession);
            }
            finally
            {
                if (sessions != IntPtr.Zero) Marshal.Release(sessions);
                if (manager != IntPtr.Zero) Marshal.Release(manager);
            }
        }

        static AudioActivity ReadSession(IntPtr session, int processId)
        {
            var iid = new Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D");
            IntPtr control;
            if (Marshal.QueryInterface(session, ref iid, out control) < 0) return AudioActivity.Missing;
            try
            {
                // IAudioSessionControl2::GetProcessId and inherited GetState
                int owner, state;
                if (Method<ReadInt>(control, 14)(control, out owner) < 0 || owner != processId)
                    return AudioActivity.Missing;
                if (Method<ReadInt>(control, 3)(control, out state) < 0) return AudioActivity.Missing;
                if (state != 1) return AudioActivity.Inactive;
                // Some clients hold a silent stream open after pause. Query only
                // this player's peak level, never the output mix or audio samples.
                var meterId = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");
                IntPtr meter;
                if (Marshal.QueryInterface(session, ref meterId, out meter) < 0) return AudioActivity.Active;
                try
                {
                    float peak;
                    if (Method<ReadFloat>(meter, 3)(meter, out peak) < 0) return AudioActivity.Active;
                    return peak > 0 ? AudioActivity.Signal : AudioActivity.Quiet;
                }
                finally { Marshal.Release(meter); }
            }
            finally { Marshal.Release(control); }
        }
    }
}
