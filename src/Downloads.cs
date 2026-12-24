using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Island
{
    internal sealed class Downloads : IDisposable
    {
        private sealed class Item
        {
            internal long Size = -1;
            internal double Sample, Active = double.NaN;
        }

        private sealed class Snapshot
        {
            internal string Name = "";
            internal long Bytes, Total = -1;
            internal double Speed;
            internal int Count;
            internal bool Completed;
            internal double Expires;
        }

        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Dictionary<string, Item> files =
            new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentQueue<Tuple<double, FileSystemEventArgs>> events =
            new ConcurrentQueue<Tuple<double, FileSystemEventArgs>>();
        private readonly string directory;
        private readonly string channelName;
        private DownloadChannel channel;
        private DownloadProgress previous;
        private double browserSpeed;
        private FileSystemWatcher watcher;
        private volatile bool disposed, restart;
        private int busy;
        private Snapshot finished;
        private double finishedUntil;
        private volatile Snapshot next = new Snapshot();
        private Snapshot current = new Snapshot();

        internal Downloads() : this(null, DownloadChannel.DefaultName) { }
        internal Downloads(string directory, string channelName = null)
        {
            this.directory = directory;
            this.channelName = channelName;
        }

        internal string Name { get { return current.Name; } }
        internal long Bytes { get { return current.Bytes; } }
        internal long TotalBytes { get { return current.Total; } }
        internal int Percent { get { return DownloadProgress.Percent(current.Bytes, current.Total, current.Completed); } }
        internal double BytesPerSecond { get { return current.Speed; } }
        internal int Count { get { return current.Count; } }
        internal bool Completed { get { return current.Completed; } }

        internal void Refresh()
        {
            if (disposed) return;
            Snapshot snapshot = next;
            current = snapshot.Name != "" && clock.Elapsed.TotalSeconds >= snapshot.Expires
                ? new Snapshot() : snapshot;
            if (Interlocked.CompareExchange(ref busy, 1, 0) == 0)
                ThreadPool.QueueUserWorkItem(Poll);
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

        private static string DownloadFolder()
        {
            Guid id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            IntPtr path;
            int hr = SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out path);
            try { return hr == 0 ? Marshal.PtrToStringUni(path) : null; }
            finally { Marshal.FreeCoTaskMem(path); }
        }

        private static bool Partial(string path)
        {
            return path != null && (path.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".partial", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".download", StringComparison.OrdinalIgnoreCase));
        }

        private void Changed(object sender, FileSystemEventArgs e)
        {
            var rename = e as RenamedEventArgs;
            if (disposed || restart || (!Partial(e.Name) && (rename == null || !Partial(rename.OldName)))) return;
            // Refresh can pause while the island is hidden. Bound pending work and
            // rebuild from metadata if notifications overflow during that time.
            if (events.Count >= 512) { restart = true; return; }
            events.Enqueue(Tuple.Create(clock.Elapsed.TotalSeconds, e));
        }

        private void Start()
        {
            if (watcher != null) watcher.Dispose();
            watcher = null;
            files.Clear();
            Tuple<double, FileSystemEventArgs> ignored;
            while (events.TryDequeue(out ignored)) { }
            restart = false;
            string folder = directory ?? DownloadFolder();
            if (!Directory.Exists(folder)) return;
            watcher = new FileSystemWatcher(folder);
            watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite;
            watcher.Created += Changed;
            watcher.Changed += Changed;
            watcher.Deleted += Changed;
            watcher.Renamed += Changed;
            watcher.Error += delegate { restart = true; };
            watcher.EnableRaisingEvents = true;
            foreach (string path in Directory.EnumerateFiles(folder))
            {
                if (disposed) return;
                if (Partial(path)) files[path] = new Item();
            }
        }

        private void Poll(object state)
        {
            Snapshot browser = null;
            try
            {
                if (disposed) return;
                browser = ReadBrowser();
                if (watcher == null || restart) Start();
                double now = clock.Elapsed.TotalSeconds;
                Tuple<double, FileSystemEventArgs> change;
                while (events.TryDequeue(out change))
                {
                    FileSystemEventArgs e = change.Item2;
                    var rename = e as RenamedEventArgs;
                    if (rename != null && Partial(rename.OldName))
                    {
                        files.Remove(rename.OldFullPath);
                        // A delete alone may be cancellation, even when a placeholder exists.
                        if (!String.IsNullOrEmpty(e.Name) && !Partial(e.Name) &&
                            change.Item1 + 5 > now && File.Exists(e.FullPath))
                        {
                            finishedUntil = change.Item1 + 5;
                            finished = new Snapshot { Name = e.Name, Completed = true,
                                Bytes = new FileInfo(e.FullPath).Length, Expires = finishedUntil };
                        }
                    }
                    if (e.ChangeType == WatcherChangeTypes.Deleted) files.Remove(e.FullPath);
                    else if (Partial(e.Name) && !files.ContainsKey(e.FullPath))
                        files[e.FullPath] = new Item { Active = change.Item1 };
                }
                Snapshot disk = Sample(now);
                next = browser != null && (!browser.Completed || disk.Count == 0) ? browser : disk;
            }
            catch (IOException) { Reset(); }
            catch (UnauthorizedAccessException) { Reset(); }
            catch (ArgumentException) { Reset(); }
            catch (System.ComponentModel.Win32Exception) { Reset(); }
            catch (System.Security.SecurityException) { Reset(); }
            finally
            {
                if (restart && browser != null) next = browser;
                Interlocked.Exchange(ref busy, 0);
                if (disposed) Stop();
            }
        }

        private Snapshot ReadBrowser()
        {
            if (channelName == null) return null;
            DownloadProgress update;
            long ticks = DateTime.UtcNow.Ticks;
            try
            {
                if (channel == null) channel = new DownloadChannel(channelName, false);
                update = channel.Read(ticks);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (WaitHandleCannotBeOpenedException) { return null; }
            catch (System.Security.SecurityException) { return null; }
            if (update == null || update.Cancelled)
            {
                previous = null;
                return null;
            }
            if (previous == null || previous.Id != update.Id || update.Complete ||
                update.Received < previous.Received || previous.Ticks > update.Ticks)
                browserSpeed = 0;
            else if (previous.Ticks < update.Ticks)
                browserSpeed = (update.Received - previous.Received) *
                    (double)TimeSpan.TicksPerSecond / (update.Ticks - previous.Ticks);
            previous = update;
            return new Snapshot { Name = update.Name, Bytes = update.Received, Total = update.Total,
                Count = update.Count, Completed = update.Complete, Speed = browserSpeed,
                Expires = clock.Elapsed.TotalSeconds + 5 - (ticks - update.Ticks) / (double)TimeSpan.TicksPerSecond };
        }

        private Snapshot Sample(double now)
        {
            var snapshot = new Snapshot();
            var remove = new List<string>();
            double latest = double.NegativeInfinity;
            foreach (var pair in files)
            {
                var info = new FileInfo(pair.Key);
                if (!info.Exists) { remove.Add(pair.Key); continue; }
                Item item = pair.Value;
                long size = info.Length;
                double speed = 0;
                if (item.Size < 0 && double.IsNaN(item.Active))
                    item.Active = now - Math.Abs((DateTime.UtcNow - info.LastWriteTimeUtc).TotalSeconds);
                if (item.Size >= 0 && size != item.Size)
                {
                    if (now > item.Sample) speed = Math.Max(0, size - item.Size) / (now - item.Sample);
                    item.Active = now;
                }
                item.Size = size;
                item.Sample = now;
                if (now - item.Active > 15) { remove.Add(pair.Key); continue; }
                snapshot.Count++;
                if (item.Active < latest) continue;
                latest = item.Active;
                snapshot.Name = Path.GetFileNameWithoutExtension(info.Name);
                if (snapshot.Name.Length == 0) snapshot.Name = info.Name;
                snapshot.Bytes = size;
                snapshot.Speed = speed;
                snapshot.Expires = item.Active + 15;
            }
            foreach (string path in remove) files.Remove(path);
            if (now >= finishedUntil) finished = null;
            if (snapshot.Count != 0) finished = null;
            return finished ?? snapshot;
        }

        private void Reset()
        {
            restart = true;
            next = new Snapshot();
        }

        private void Stop()
        {
            var bridge = Interlocked.Exchange(ref channel, null);
            if (bridge != null) bridge.Dispose();
            var old = Interlocked.Exchange(ref watcher, null);
            if (old != null) old.Dispose();
        }

        public void Dispose()
        {
            disposed = true;
            if (Interlocked.CompareExchange(ref busy, 1, 0) == 0) Stop();
        }
    }
}
