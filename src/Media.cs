using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Island
{
    public sealed class Media : IDisposable
    {
        internal sealed class Track
        {
            internal Session Session;
            internal string Title = "", Artist = "", Player = "";
            internal bool Playing;
            internal int DesktopPid;
            internal IntPtr Window;
            internal PlaybackCommands Controls;
            internal DateTime LastSignal;
            internal bool StateKnown = true;
            internal bool Desktop { get { return DesktopPid != 0; } }
        }

        static readonly Track Empty = new Track();
        volatile Track current = Empty;
        readonly object gate = new object();
        bool refreshing, again;
        volatile bool disposed;
        int commandNumber;
        int pauseRequested;
        // Only the refresh worker touches subscriptions and metadata caches.
        Manager manager;
        Session session;
        Track systemTrack = Empty;
        int metadataChanged = 1;
        DateTime recheck;
        internal event Action Updated;

        public string Title { get { return current.Title; } }
        public string Artist { get { return current.Artist; } }
        public bool Playing { get { return current.Playing; } }
        internal Track Snapshot { get { return current; } }

        static T Read<T>(IAsyncOperation<T> operation)
        {
            var completion = new TaskCompletionSource<bool>();
            operation.Completed = (sender, status) => completion.TrySetResult(true);
            if (!completion.Task.Wait(1800))
            {
                operation.Cancel();
                throw new TimeoutException();
            }
            return operation.GetResults();
        }

        public void Refresh()
        {
            lock (gate)
            {
                if (disposed) return;
                if (refreshing) { again = true; return; }
                refreshing = true;
            }
            Task.Run(() => Update());
        }

        static bool Changed(Track a, Track b)
        {
            return a.Title != b.Title || a.Artist != b.Artist || a.Playing != b.Playing ||
                a.Player != b.Player || a.StateKnown != b.StateKnown || a.Controls != b.Controls ||
                a.Session != b.Session || a.DesktopPid != b.DesktopPid;
        }

        void Update()
        {
            Track next = Empty;
            try { if (!disposed) next = ReadSystemTrack(); }
            catch (Exception) { Disconnect(); }
            if (!disposed && !next.Playing)
            {
                var cloud = DesktopMusic.Read(DesktopMusic.Cloud, current, Volatile.Read(ref pauseRequested));
                var qq = DesktopMusic.Read(DesktopMusic.QQ, current, Volatile.Read(ref pauseRequested));
                next = SelectTrack(next, cloud, qq, current);
                if (next.Desktop && manager != null)
                {
                    try { if (manager.GetSessions().Count > 0) next.Controls = PlaybackCommands.None; }
                    catch (Exception) { next.Controls = PlaybackCommands.None; }
                }
            }
            int pausing = Volatile.Read(ref pauseRequested);
            if (pausing != 0 && (next.DesktopPid != pausing || !next.Playing || current.Title != next.Title))
                Interlocked.CompareExchange(ref pauseRequested, 0, pausing);
            bool repeat, notify;
            lock (gate)
            {
                refreshing = false;
                notify = !disposed && Changed(next, current);
                if (!disposed) current = next;
                repeat = again;
                again = false;
            }
            if (disposed) { Disconnect(); return; }
            var listener = Updated;
            if (notify && listener != null) listener();
            if (repeat) Refresh();
        }

        // Prefer an active system session with targeted controls. If all
        // players are paused, keep the last selected player when possible.
        internal static Track SelectTrack(Track system, Track cloud, Track qq, Track previous)
        {
            if (system.Playing) return system;
            Track desktop = cloud;
            if (qq != null && (cloud == null || (qq.Playing && !cloud.Playing) ||
                (qq.Playing == cloud.Playing && previous.DesktopPid == qq.DesktopPid))) desktop = qq;
            if (desktop == null) return system;
            if (system.Title.Length > 0 && (!desktop.Playing && previous.DesktopPid != desktop.DesktopPid ||
                system.Player == desktop.Player)) return system;
            // Multimedia keys have no address. Do not blindly target either
            // client when another player could receive the same command.
            if ((cloud != null && qq != null) || system.Title.Length != 0)
                desktop.Controls = PlaybackCommands.None;
            return desktop;
        }

        internal static string PlayerName(string id)
        {
            string value = (id ?? "").ToLowerInvariant();
            if (value.Contains("qqmusic") || value.Contains("qq音乐")) return DesktopMusic.QQ;
            if (value.Contains("cloudmusic") || value.Contains("neteasemusic")) return DesktopMusic.Cloud;
            if (value.Contains("spotify")) return "Spotify";
            if (value.Contains("kugou")) return "酷狗音乐";
            if (value.Contains("kwmusic") || value.Contains("kuwo")) return "酷我音乐";
            if (value.Contains("applemusic")) return "Apple Music";
            if (value.Contains("foobar2000")) return "foobar2000";
            if (value.Contains("msedge")) return "Edge";
            if (value.Contains("chrome")) return "Chrome";
            return "";
        }

        void MetadataChanged(Session sender, MediaPropertiesChangedEventArgs args)
        {
            Interlocked.Exchange(ref metadataChanged, 1);
        }

        static int Rank(Status state, bool selected)
        {
            return (state == Status.Playing ? 6 : state == Status.Paused ? 4 :
                state == Status.Changing ? 2 : 0) + (selected ? 1 : 0);
        }

        internal static int BestSession(IList<Status> states, int selected)
        {
            int best = -1;
            for (int i = 0; i < states.Count; ++i)
            {
                if (states[i] == Status.Closed) continue;
                if (best < 0 || Rank(states[i], i == selected) > Rank(states[best], best == selected))
                    best = i;
            }
            return best;
        }

        Track ReadSystemTrack()
        {
            if (manager == null) manager = Read(Manager.RequestAsync());
            var preferred = manager.GetCurrentSession();
            var sessions = manager.GetSessions();
            var states = new List<Status>();
            var infos = new List<GlobalSystemMediaTransportControlsSessionPlaybackInfo>();
            int selected = -1;
            foreach (var candidate in sessions)
            {
                if (candidate == preferred) selected = states.Count;
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = null;
                try { info = candidate.GetPlaybackInfo(); }
                catch (Exception) { /* One closed player must not hide another. */ }
                states.Add(info == null ? Status.Closed : info.PlaybackStatus);
                infos.Add(info);
            }

            int index;
            while ((index = BestSession(states, selected)) >= 0)
            {
                var candidate = sessions[index];
                try
                {
                    if (candidate != session)
                    {
                        DetachSession();
                        session = candidate;
                        session.MediaPropertiesChanged += MetadataChanged;
                    }
                    string title = systemTrack.Title;
                    string artist = systemTrack.Artist;
                    if (Interlocked.Exchange(ref metadataChanged, 0) != 0 || title.Length == 0 ||
                        DateTime.UtcNow >= recheck)
                    {
                        var properties = Read(session.TryGetMediaPropertiesAsync());
                        if (properties == null || String.IsNullOrWhiteSpace(properties.Title))
                        {
                            DetachSession();
                            states[index] = Status.Closed;
                            continue;
                        }
                        title = properties.Title.Trim();
                        artist = (properties.Artist ?? "").Trim();
                        recheck = DateTime.UtcNow.AddSeconds(8);
                    }
                    bool playing = states[index] == Status.Playing;
                    var c = infos[index].Controls;
                    PlaybackCommands controls = PlaybackCommands.None;
                    if (c.IsPreviousEnabled) controls |= PlaybackCommands.Previous;
                    if (c.IsNextEnabled) controls |= PlaybackCommands.Next;
                    if (c.IsPlayPauseToggleEnabled || (playing ? c.IsPauseEnabled : c.IsPlayEnabled))
                        controls |= PlaybackCommands.Toggle;
                    return systemTrack = new Track
                    {
                        Session = session, Title = title, Artist = artist, Playing = playing,
                        Player = PlayerName(session.SourceAppUserModelId), Controls = controls
                    };
                }
                catch (Exception)
                {
                    DetachSession();
                    states[index] = Status.Closed;
                }
            }
            DetachSession();
            return Empty;
        }

        internal static PlaybackCommands Command(int change)
        {
            return change < 0 ? PlaybackCommands.Previous : change > 0 ? PlaybackCommands.Next : PlaybackCommands.Toggle;
        }

        // Only act on the displayed player, even if the system default changed.
        internal void Control(Track target, int change)
        {
            if (disposed || target == null || (target.Controls & Command(change)) == 0) return;
            int request = Interlocked.Increment(ref commandNumber);
            Task.Run(async () =>
            {
                var latest = current;
                if (disposed || target.Session != latest.Session || target.DesktopPid != latest.DesktopPid ||
                    (latest.Controls & Command(change)) == 0) return;
                try
                {
                    if (target.Desktop)
                    {
                        // A native transport can appear between the last poll and
                        // this click. Never send a global key into that new session.
                        if (manager != null && manager.GetSessions().Count != 0) return;
                        if (!DesktopMusic.Send(target, change)) return;
                        Interlocked.Exchange(ref pauseRequested,
                            change == 0 && target.Playing ? target.DesktopPid : 0);
                    }
                    else if (change < 0) Read(target.Session.TrySkipPreviousAsync());
                    else if (change > 0) Read(target.Session.TrySkipNextAsync());
                    else
                    {
                        var c = target.Session.GetPlaybackInfo().Controls;
                        if (c.IsPlayPauseToggleEnabled) Read(target.Session.TryTogglePlayPauseAsync());
                        else if (target.Playing) Read(target.Session.TryPauseAsync());
                        else Read(target.Session.TryPlayAsync());
                    }
                }
                catch (Exception) { /* The player closed. Never redirect a command. */ }
                // Short burst only after input, with early exit on acknowledgement.
                foreach (int delay in new[] { 25, 45, 70, 85, 90, 100, 100, 110, 130, 150, 180, 210, 260 })
                {
                    await Task.Delay(delay).ConfigureAwait(false);
                    if (disposed || request != Volatile.Read(ref commandNumber)) return;
                    if (change == 0 ? current.Playing != target.Playing : current.Title != target.Title) return;
                    Refresh();
                }
            });
        }

        public void Toggle() { Control(current, 0); }
        public void Next() { Control(current, 1); }
        public void Previous() { Control(current, -1); }

        void DetachSession()
        {
            systemTrack = Empty;
            if (session == null) return;
            try { session.MediaPropertiesChanged -= MetadataChanged; }
            catch (Exception) { /* Player disconnected. */ }
            session = null;
        }

        void Disconnect()
        {
            DetachSession();
            manager = null;
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                current = Empty;
                if (!refreshing) Task.Run(() => Disconnect());
            }
        }
    }
}
