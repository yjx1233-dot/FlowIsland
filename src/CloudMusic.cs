using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Island
{
    // Caption fallback for players without a Windows transport session. Only
    // inspect windows belonging to the named player, including hidden tray windows.
    internal static class DesktopMusic
    {
        internal const string Cloud = "网易云音乐", QQ = "QQ音乐";
        static DateTime nextQQProbe;
        static IntPtr qqWindow;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string className, string caption);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowText(IntPtr window, StringBuilder buffer, int length);
        delegate bool WindowVisitor(IntPtr window, IntPtr arg);
        [DllImport("user32.dll")]
        static extern bool EnumWindows(WindowVisitor visit, IntPtr arg);

        internal static bool Parse(string player, string caption, out string title, out string artist)
        {
            title = artist = "";
            string text = (caption ?? "").Trim();
            string suffix = " - " + player;
            if (text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                text = text.Substring(0, text.Length - suffix.Length).TrimEnd();
            int split = text.LastIndexOf(" - ", StringComparison.Ordinal);
            if (split < 1) return false;
            string name = text.Substring(0, split).TrimEnd();
            string performer = text.Substring(split + 3).TrimStart();
            if (name.Length == 0 || performer.Length == 0 ||
                name.Equals(player, StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("QQ音乐，", StringComparison.Ordinal)) return false;
            title = name;
            artist = performer;
            return true;
        }

        static int Owner(IntPtr window, string player)
        {
            int pid;
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out pid) == 0 || pid <= 0)
                return 0;
            string process = player == Cloud ? "cloudmusic" : "QQMusic";
            using (var owner = Process.GetProcessById(pid))
                return String.Equals(owner.ProcessName, process, StringComparison.OrdinalIgnoreCase) ? pid : 0;
        }

        static bool Caption(IntPtr window, string player, out string title, out string artist)
        {
            title = artist = "";
            var buffer = new StringBuilder(1024);
            int length = GetWindowText(window, buffer, buffer.Capacity);
            return length > 0 && length < buffer.Capacity - 1 &&
                Parse(player, buffer.ToString(), out title, out artist);
        }

        static IntPtr FindQQ()
        {
            if (qqWindow != IntPtr.Zero && Owner(qqWindow, QQ) != 0) return qqWindow;
            if (DateTime.UtcNow < nextQQProbe) return IntPtr.Zero;
            nextQQProbe = DateTime.UtcNow.AddSeconds(4);
            var processes = Process.GetProcessesByName("QQMusic");
            try
            {
                if (processes.Length == 0) return IntPtr.Zero;
                EnumWindows((window, unused) =>
                {
                    int pid;
                    GetWindowThreadProcessId(window, out pid);
                    foreach (var process in processes)
                    {
                        string title, artist;
                        if (process.Id != pid || !Caption(window, QQ, out title, out artist)) continue;
                        qqWindow = window;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
                return qqWindow;
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }

        internal static void ApplyActivity(Media.Track track, Media.Track previous, AudioActivity activity,
            int pauseRequested, DateTime now)
        {
            bool same = previous.DesktopPid == track.DesktopPid && previous.Title == track.Title;
            track.LastSignal = activity == AudioActivity.Signal ? now : same ? previous.LastSignal : DateTime.MinValue;
            track.StateKnown = activity != AudioActivity.Missing;
            if (activity == AudioActivity.Quiet)
            {
                // A buffered but silent client shouldn't take over from a paused
                // session. Bridge short quiet passages of an established track.
                track.Playing = same && previous.Playing && pauseRequested != track.DesktopPid &&
                    (now - track.LastSignal).TotalSeconds < 2.5;
            }
            else track.Playing = activity >= AudioActivity.Active;
            track.Controls = track.StateKnown ? PlaybackCommands.All : PlaybackCommands.None;
        }

        internal static Media.Track Read(string player, Media.Track previous, int pauseRequested)
        {
            try
            {
                IntPtr window = player == Cloud ? FindWindow("OrpheusBrowserHost", null) : FindQQ();
                int pid = Owner(window, player);
                string title, artist;
                if (pid == 0 || !Caption(window, player, out title, out artist))
                {
                    if (player == QQ) qqWindow = IntPtr.Zero;
                    return null;
                }
                var activity = AudioSessions.Observe(pid);
                int ownerId;
                if (GetWindowThreadProcessId(window, out ownerId) == 0 || ownerId != pid) return null;
                var track = new Media.Track
                {
                    Title = title, Artist = artist, Player = player, DesktopPid = pid, Window = window
                };
                ApplyActivity(track, previous, activity, pauseRequested, DateTime.UtcNow);
                return track;
            }
            catch (Exception) { return null; } // Player exited or audio service unavailable.
        }

        internal static bool Send(Media.Track track, int change)
        {
            return track.DesktopPid > 0 && Owner(track.Window, track.Player) == track.DesktopPid &&
                PlayerKeys.Send(change);
        }
    }
}
