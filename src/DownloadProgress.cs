using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace Island
{
    // One self-contained browser observation. Never pair it with a disk entry
    // by name: different profiles and folders can download the same basename.
    internal sealed class DownloadProgress
    {
        internal string Id, Name;
        internal long Received, Total;
        internal int Count;
        internal bool Complete, Cancelled;
        internal long Ticks;

        internal static int Percent(long received, long total, bool completed)
        {
            if (completed) return 100;
            if (received < 0 || total <= 0 || received > total) return -1;
            return Math.Min(99, (int)(100m * received / total));
        }

        private static long Number(object value)
        {
            if (value is int) return (int)value;
            if (value is long) return (long)value;
            return -2;
        }

        internal static DownloadProgress Parse(params object[] fields)
        {
            if (fields == null || fields.Length != 6) return null;
            string id = fields[0] as string, name = fields[1] as string, state = fields[5] as string;
            if (String.IsNullOrEmpty(id) || id.Length > 64 || String.IsNullOrWhiteSpace(name)
                || name.Length > 255 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || name == "." || name == "..") return null;
            foreach (char c in id)
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c == '-')) return null;
            long received = Number(fields[2]), total = Number(fields[3]), count = Number(fields[4]);
            const long maxSafe = 9007199254740991L;
            if (received < 0 || received > maxSafe || count < 0 || count > 100000) return null;
            if (state != "active" && state != "complete" && state != "cancel") return null;
            if ((state == "active") != (count > 0)) return null;
            if (total <= 0 || total < received || total > maxSafe) total = -1;
            if (state == "complete" && total != received) total = -1;
            return new DownloadProgress { Id = id, Name = name, Received = received, Total = total,
                Count = (int)count, Complete = state == "complete", Cancelled = state == "cancel" };
        }
    }

    // The app owns a page-file-backed slot only while monitoring is enabled.
    // Native hosts may open the existing slot; nothing is written to the profile.
    internal sealed class DownloadChannel : IDisposable
    {
        internal const int MaxBytes = 4096;
        internal const string DefaultName = "FlowIsland.Downloads.v1";
        private readonly MemoryMappedFile file;
        private readonly Mutex gate;
        private readonly MemoryMappedViewAccessor view;

        internal DownloadChannel(string name, bool publisher)
        {
            SecurityIdentifier sid;
            using (var identity = WindowsIdentity.GetCurrent()) sid = identity.User;
            string key = @"Local\" + name + "." + sid.Value;
            try
            {
                if (publisher)
                {
                    file = MemoryMappedFile.OpenExisting(key, MemoryMappedFileRights.ReadWrite |
                        MemoryMappedFileRights.ReadPermissions);
                    gate = Mutex.OpenExisting(key + ".lock");
                }
                else
                {
                    var access = new MemoryMappedFileSecurity();
                    access.SetAccessRuleProtection(true, false);
                    access.SetOwner(sid);
                    access.AddAccessRule(new AccessRule<MemoryMappedFileRights>(sid,
                        MemoryMappedFileRights.FullControl, AccessControlType.Allow));
                    file = MemoryMappedFile.CreateNew(key, MaxBytes + 12, MemoryMappedFileAccess.ReadWrite,
                        MemoryMappedFileOptions.None, access, HandleInheritability.None);
                    var lockAccess = new MutexSecurity();
                    lockAccess.SetAccessRuleProtection(true, false);
                    lockAccess.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));
                    bool created;
                    gate = new Mutex(false, key + ".lock", out created, lockAccess);
                }
                if (!sid.Equals(file.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))
                    throw new UnauthorizedAccessException();
                view = file.CreateViewAccessor(0, MaxBytes + 12);
            }
            catch { Dispose(); throw; }
        }

        private bool Enter()
        {
            try { return gate.WaitOne(25); }
            catch (AbandonedMutexException) { return true; }
        }

        internal void Publish(DownloadProgress state, long ticks)
        {
            if (state == null || !Enter()) return;
            try
            {
                var payload = new MemoryStream();
                using (var writer = new BinaryWriter(payload))
                {
                    writer.Write(state.Id);
                    writer.Write(state.Name);
                    writer.Write(state.Received);
                    writer.Write(state.Total);
                    writer.Write(state.Count);
                    writer.Write(state.Complete ? "complete" : state.Cancelled ? "cancel" : "active");
                }
                byte[] bytes = payload.ToArray();
                if (bytes.Length > MaxBytes) return;
                view.Write(0, 0);
                view.Write(4, ticks);
                view.WriteArray(12, bytes, 0, bytes.Length);
                view.Write(0, bytes.Length);
            }
            finally { gate.ReleaseMutex(); }
        }

        internal DownloadProgress Read(long now)
        {
            if (!Enter()) return null;
            try
            {
                int length = view.ReadInt32(0);
                if (length <= 0 || length > MaxBytes) return null;
                long ticks = view.ReadInt64(4);
                // A publisher can commit while this reader is waiting for the mutex.
                if (ticks > now) return null;
                if (ticks <= now - 5 * TimeSpan.TicksPerSecond)
                {
                    view.Write(0, 0);
                    view.WriteArray(12, new byte[length], 0, length);
                    return null;
                }
                var bytes = new byte[length];
                view.ReadArray(12, bytes, 0, length);
                using (var reader = new BinaryReader(new MemoryStream(bytes), new UTF8Encoding(false, true)))
                {
                    var state = DownloadProgress.Parse(reader.ReadString(), reader.ReadString(),
                        reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt32(), reader.ReadString());
                    if (state != null) state.Ticks = ticks;
                    return state;
                }
            }
            catch (FormatException) { return null; }
            finally { gate.ReleaseMutex(); }
        }

        public void Dispose()
        {
            if (view != null) view.Dispose();
            if (file != null) file.Dispose();
            if (gate != null) gate.Dispose();
        }
    }
}
