using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;

internal static class RealPlayer
{
    static readonly ConcurrentQueue<SystemMediaTransportControlsButton> Buttons =
        new ConcurrentQueue<SystemMediaTransportControlsButton>();

    static void WriteSilence(string path)
    {
        // Mono 16 kHz signed PCM, 30 seconds of silence.
        const int size = 16000 * 2 * 30;
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + size);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(16000);
            w.Write(32000);
            w.Write((short)2);
            w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(size);
            w.Write(new byte[size]);
        }
    }

    static void Pressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        Buttons.Enqueue(args.Button);
    }

    static void Track(SystemMediaTransportControls controls, int index)
    {
        var display = controls.DisplayUpdater;
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = "FlowIsland Test " + index;
        display.MusicProperties.Artist = "Silent fixture " + Process.GetCurrentProcess().Id;
        display.Update();
        Console.WriteLine("TITLE FlowIsland Test " + index);
    }

    static void Run(MediaPlayer player, EventWaitHandle stop, int seconds)
    {
        var controls = player.SystemMediaTransportControls;
        controls.ButtonPressed += Pressed;
        try
        {
            controls.IsPlayEnabled = controls.IsPauseEnabled = true;
            controls.IsNextEnabled = controls.IsPreviousEnabled = true;
            controls.IsEnabled = true;
            int index = 1;
            Track(controls, index);
            player.Play();
            var clock = Stopwatch.StartNew();
            var state = MediaPlaybackState.None;
            bool started = false;
            while (clock.Elapsed.TotalSeconds < seconds && !stop.WaitOne(50))
            {
                SystemMediaTransportControlsButton key;
                while (Buttons.TryDequeue(out key))
                {
                    Console.WriteLine("BUTTON " + key);
                    switch (key)
                    {
                        case SystemMediaTransportControlsButton.Play: player.Play(); break;
                        case SystemMediaTransportControlsButton.Pause: player.Pause(); break;
                        case SystemMediaTransportControlsButton.Next:
                        case SystemMediaTransportControlsButton.Previous:
                            player.PlaybackSession.Position = TimeSpan.Zero;
                            index = 3 - index;
                            Track(controls, index);
                            break;
                    }
                }
                var actual = player.PlaybackSession.PlaybackState;
                if (state != actual)
                {
                    state = actual;
                    Console.WriteLine("STATE " + state);
                    if (state == MediaPlaybackState.Playing)
                    {
                        started = true;
                        controls.PlaybackStatus = MediaPlaybackStatus.Playing;
                    }
                    else if (state == MediaPlaybackState.Paused)
                        controls.PlaybackStatus = MediaPlaybackStatus.Paused;
                }
                if (!started && clock.Elapsed.TotalSeconds > 5) throw new IOException("Silent WAV did not start.");
            }
        }
        finally
        {
            controls.ButtonPressed -= Pressed;
            controls.PlaybackStatus = MediaPlaybackStatus.Closed;
            controls.IsEnabled = false;
            player.Pause();
            player.Source = null;
        }
    }

    [MTAThread]
    static int Main(string[] args)
    {
        try
        {
            bool created;
            using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\FlowIsland.RealPlayer.Stop", out created))
            {
                if (!created) throw new InvalidOperationException("Test player already running.");
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "silence.wav");
                WriteSilence(path);
                using (var source = MediaSource.CreateFromUri(new Uri(path)))
                using (var player = new MediaPlayer())
                {
                    player.CommandManager.IsEnabled = false;
                    player.IsLoopingEnabled = true;
                    player.Source = source;
                    Console.WriteLine("PID " + Process.GetCurrentProcess().Id);
                    Run(player, stop, Math.Min(600, Int32.Parse(args[0])));
                }
            }
            Console.WriteLine("CLOSED");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
