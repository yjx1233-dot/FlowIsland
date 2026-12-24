using System;
using System.Windows;
using System.Windows.Controls;

namespace Island
{
    internal sealed partial class Host
    {
        // Exercise presentation with isolated quota rows, without polling either CLI.
        void CheckQuotaMini()
        {
            var strip = Find<StackPanel>("QuotaMini");
            var summary = Find<TextBlock>("Summary");
            var originalCodex = codex.Rows;
            var originalAgy = agy.Rows;
            var now = DateTime.UtcNow;
            codex.Rows = new[] { new QuotaRow("Codex  每周", 83, null, now, "test") };
            agy.Rows = new[] { new QuotaRow("Gemini  5 小时", 100, null, now, "test") };
            title = "测试曲目";
            artist = "测试歌手";
            playing = true;
            Render();
            Check(strip.IsVisible && !summary.IsVisible && !animateWave &&
                Find<TextBlock>("CodexMini").Text == "Codex 周 83%" &&
                Find<TextBlock>("AgyMini").Text == "AG Gemini 5h 100%", "quotas stay visible during playback");
            title = "第二首";
            playing = false;
            CommitGesture(new Vector(0,0), 0);
            Check(panel == PanelMode.Home && Find<TextBlock>("TrackName").Text == title,
                "quota tap shows latest music metadata");
            Click("HomeFold");
            Check(strip.IsVisible && !summary.IsVisible && !animateWave, "paused music keeps quota strip");

            job = new Job { Percent = 42, Title = "测试任务" };
            Render();
            Check(strip.IsVisible && satellite.IsVisible, "music and task keep quotas with side ring");
            title = artist = "";
            Render();
            Capture(window, "quota-with-task");
            Check(strip.IsVisible && satellite.IsVisible, "task without music keeps quotas with side ring");
            CheckRegion();
            Toggle(PanelMode.Task);
            Check(Find<TextBlock>("Percent").Text == "42%" && !strip.IsVisible, "ring still opens task");
            Click("Fold");
            job = null;
            alert = "测试音量";
            alertUntil = DateTime.UtcNow.AddSeconds(2);
            Render();
            Check(!strip.IsVisible && summary.IsVisible && summary.Text == alert && !satellite.IsVisible,
                "temporary alert replaces quota strip");
            alertUntil = DateTime.MinValue;
            PublishNotice("测试", "测试通知", "");
            Render();
            Check(!strip.IsVisible && Find<Grid>("Popup").IsVisible, "popup replaces quotas");
            DismissNotice();
            ClearNotice();
            Check(strip.IsVisible, "quotas return after temporary notices");

            prefs.Quotas = false;
            title = "测试曲目";
            playing = true;
            Render();
            Check(!strip.IsVisible && summary.IsVisible && summary.Text == title,
                "disabling quotas restores compact player");
            codex.Rows = originalCodex;
            agy.Rows = originalAgy;
            title = artist = "";
            playing = false;
            prefs.Quotas = true;
            Render();
        }
    }
}
