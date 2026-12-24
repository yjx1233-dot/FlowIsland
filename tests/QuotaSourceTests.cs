using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Island
{
    internal sealed partial class Host
    {
        void CheckQuotaSources()
        {
            var sample = new[] { new QuotaRow("Gemini  5 小时", 61, null, DateTime.UtcNow, "sample", true) };
            var tools = new[] { new QuotaTool("old", "first"), new QuotaTool("new", "second") };
            int calls = 0;
            var result = QuotaSources.TryTools(tools, source => ++calls == 1
                ? new QuotaResult(QuotaIssue.Unsupported) : new QuotaResult(sample));
            Check(calls == 2 && result.Origin == "second" && result.Rows.Length == 1,
                "incompatible tool falls back to a working source");
            foreach (var issue in new[] { QuotaIssue.Login, QuotaIssue.Timeout, QuotaIssue.Network })
            {
                calls = 0;
                result = QuotaSources.TryTools(tools, source => { ++calls; return new QuotaResult(issue); });
                Check(calls == 1 && issue == result.Issue, "do not retry " + issue + " with another CLI");
            }
            Check(!sample[0].Remaining(sample[0].ObservedUtc.AddMinutes(10)).HasValue, "desktop snapshot expiry");
            var feed = new QuotaFeed(true, (codexSource, file, token) => new QuotaResult(QuotaIssue.Login));
            feed.Rows = sample;
            feed.Poll(DateTime.UtcNow, true, "");
            for (int i = 0; i < 100 && feed.Busy; i++) { Pump(10); feed.Poll(DateTime.UtcNow, false, ""); }
            Check(feed.Failed && feed.Rows.Length == 0, "login failure clears old account data");
            var bad = Path.Combine(Preferences.Home, "不可用的目录");
            prefs.CodexPath = Path.Combine(bad, "codex.exe");
            prefs.AgyPath = Path.Combine(bad, "agy.exe");
            prefs.Save();
            var read = Preferences.Load();
            Check(read.CodexPath == prefs.CodexPath && read.AgyPath == prefs.AgyPath, "source selection persists");
            var wrapper = Path.Combine(Preferences.Home, "agy.cmd");
            try
            {
                File.WriteAllText(wrapper, "exit /b 1");
                Check(QuotaSources.Read(false, wrapper).Issue == QuotaIssue.BadPath, "unresolved script is never executed");
            }
            finally { File.Delete(wrapper); }

            Navigate(PanelMode.Quota);
            Click("QuotaDetect");
            for (int i = 0; i < 100 && (codex.Busy || agy.Busy); ++i) { Pump(10); PollQuota(false); }
            Render();
            Check(showDiagnostics && codex.Latest.Issue == QuotaIssue.BadPath &&
                agy.Latest.Issue == QuotaIssue.BadPath && Find<StackPanel>("QuotaRows").Children.Count == 2,
                "diagnose both manual paths separately without silently changing sources");
            Capture(window, "source-errors");
            Check(Find<ScrollViewer>("QuotaScroll").ScrollableHeight <= 1, "two error cards fit within panel");
            Click("QuotaDetect");
            Check(!showDiagnostics && Find<Button>("QuotaDetect").Content.ToString() == "环境检测",
                "return to quotas after detection");
            codex.Latest = new QuotaResult(QuotaIssue.Missing);
            agy.Latest = new QuotaResult(QuotaIssue.DesktopOnly);
            ++codex.Version;
            ++agy.Version;
            Render();
            Capture(window, "quota-missing");
            agy.Latest = new QuotaResult(sample) { Origin = QuotaSources.Usage, Snapshot = true };
            agy.Rows = sample;
            ++agy.Version;
            Render();
            var rows = Find<StackPanel>("QuotaRows");
            Check(((TextBlock)((DockPanel)rows.Children[2]).Children[1]).Text.Contains("页面快照"),
                "desktop usage is explicitly labeled as a snapshot");
            prefs.CodexPath = prefs.AgyPath = "";
            prefs.Save();
            codex.Reset();
            agy.Reset();
            Navigate(PanelMode.Mini);
        }
    }
}
