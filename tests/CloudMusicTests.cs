using System;
using System.Windows.Controls;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Island
{
    internal sealed partial class Host
    {
        void CheckCloudMusic()
        {
            string trackName, singer;
            Check(DesktopMusic.Parse(DesktopMusic.Cloud, "  现场 - 第二幕 - 示例歌手  ", out trackName, out singer) &&
                trackName == "现场 - 第二幕" && singer == "示例歌手", "NetEase title with separator");
            Check(DesktopMusic.Parse(DesktopMusic.Cloud, "测试曲 - 歌手甲 / 歌手乙 - 网易云音乐", out trackName, out singer) &&
                trackName == "测试曲" && singer == "歌手甲 / 歌手乙", "NetEase caption suffix");
            Check(DesktopMusic.Parse(DesktopMusic.QQ, "示例 - 演唱者 - QQ音乐", out trackName, out singer) &&
                trackName == "示例" && singer == "演唱者", "QQ Music title and artist");
            foreach (var text in new[] { null, "", "网易云音乐", "网易云音乐 - 首页", " - 艺术家", "标题 - " })
                Check(!DesktopMusic.Parse(DesktopMusic.Cloud, text, out trackName, out singer), "ignore non-track caption");
            Check(!DesktopMusic.Parse(DesktopMusic.QQ, "QQ音乐，听我想听", out trackName, out singer) &&
                !DesktopMusic.Parse(DesktopMusic.QQ, "QQ音乐 - 首页", out trackName, out singer), "ignore QQ home screen");
            Check(Media.PlayerName("QQMusic.exe") == DesktopMusic.QQ &&
                Media.PlayerName("SpotifyAB.SpotifyMusic!Spotify") == "Spotify" &&
                Media.PlayerName("cloudmusic.exe") == DesktopMusic.Cloud, "identify Windows music sources");
            Check(Media.BestSession(new[] { Status.Paused, Status.Playing }, 0) == 1,
                "active system session replaces paused default");
            Check(Media.BestSession(new[] { Status.Playing, Status.Playing }, 1) == 1 &&
                Media.BestSession(new[] { Status.Closed, Status.Playing }, -1) == 1 &&
                Media.BestSession(new Status[0], -1) == -1, "tie, no default and no session");
            var empty = new Media.Track();
            var native = new Media.Track { Title = "SMTC", Playing = true, Player = "Spotify" };
            var cloud = new Media.Track { Title = "测试曲", Artist = "歌手", DesktopPid = 1, Player = DesktopMusic.Cloud,
                Playing = true, Controls = PlaybackCommands.All };
            var qq = new Media.Track { Title = "第二首", Artist = "歌手", DesktopPid = 2, Player = DesktopMusic.QQ };
            Check(Media.SelectTrack(native, cloud, null, empty) == native, "active targeted session has priority");
            native.Playing = false;
            Check(Media.SelectTrack(native, cloud, null, empty) == cloud && cloud.Controls == PlaybackCommands.None,
                "active NetEase replaces paused browser without misdirecting multimedia keys");
            cloud.Playing = false;
            qq.Playing = true;
            Check(Media.SelectTrack(empty, cloud, qq, cloud) == qq, "switch to active QQ Music");
            qq.Playing = false;
            Check(Media.SelectTrack(empty, cloud, qq, qq) == qq &&
                Media.SelectTrack(native, cloud, null, empty) == native &&
                Media.SelectTrack(empty, cloud, null, empty) == cloud &&
                Media.SelectTrack(native, null, null, cloud) == native, "stable player while paused, release on exit");

            trackInfo = cloud;
            title = cloud.Title;
            artist = cloud.Artist;
            playing = false;
            Render();
            Check(Find<Border>("PlayerSource").IsVisible && !Find<StackPanel>("Transport").IsVisible &&
                Find<TextBlock>("TrackInfo").Text == "已暂停 · 歌手", "read-only desktop source");
            trackInfo.StateKnown = false;
            Render();
            Check(Find<TextBlock>("TrackInfo").Text == "歌手", "no invented playback state");
            trackInfo.StateKnown = playing = true;
            Render();
            Check(Find<TextBlock>("TrackName").Text == "测试曲" &&
                Find<TextBlock>("TrackInfo").Text == "播放中 · 歌手", "active NetEase overview");
            trackInfo.Controls = PlaybackCommands.All;
            Render();
            Check(Find<StackPanel>("Transport").IsVisible && !Find<Border>("PlayerSource").IsVisible &&
                Find<TextBlock>("PlayerBadgeName").Text == "网易云音乐", "NetEase multimedia controls");
            Check(PlayerKeys.Code(-1) == 0xB1 && PlayerKeys.Code(1) == 0xB0 &&
                PlayerKeys.Code(0) == 0xB3, "dedicated media keys only");
            var now = DateTime.UtcNow;
            DesktopMusic.ApplyActivity(qq, empty, AudioActivity.Signal, 0, now);
            DesktopMusic.ApplyActivity(qq, qq, AudioActivity.Quiet, 0, now.AddMilliseconds(500));
            Check(qq.Playing, "brief silence is not pause");
            DesktopMusic.ApplyActivity(qq, qq, AudioActivity.Quiet, 2, now.AddMilliseconds(650));
            Check(!qq.Playing, "pause confirmed during trailing silent audio session");
            DesktopMusic.ApplyActivity(qq, qq, AudioActivity.Signal, 0, now.AddSeconds(1));
            Check(qq.Playing, "audio resumes");
            trackInfo = qq;
            trackInfo.Controls = PlaybackCommands.Toggle;
            title = qq.Title;
            playing = true;
            Render();
            Check(Find<TextBlock>("PlayerBadgeName").Text == "QQ音乐" && Find<Button>("Play").IsVisible &&
                !Find<Button>("Prev").IsVisible && !Find<Button>("Next").IsVisible, "player capabilities adapt");
            pendingTrack = qq;
            requestedChange = 0;
            responseDeadline = DateTime.UtcNow.AddSeconds(1);
            Render();
            Check(!Find<Button>("Play").IsEnabled && Find<TextBlock>("TrackInfo").Text.Contains("正在暂停"),
                "immediate playback feedback");
            responseDeadline = DateTime.MinValue;
            Render();
            Check(Find<Button>("Play").IsEnabled && pendingTrack == null, "feedback expires");
            trackInfo = null;
            title = artist = "";
            playing = false;
        }
    }
}
