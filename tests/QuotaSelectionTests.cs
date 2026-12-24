using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Island
{
    internal sealed partial class Host
    {
        void ClickDetection(string name)
        {
            var toggle = Find<ToggleButton>(name);
            Check(toggle.IsVisible && toggle.IsEnabled, name + " switch is available");
            toggle.IsChecked = toggle.IsChecked != true;
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        void CheckSavedDetection()
        {
            // Construct a separate host with the saved profile and no in-memory results.
            using (var fresh = new Host())
            {
                fresh.outside.IgnoreDesktop = true;
                fresh.prefs.Music = fresh.prefs.Alerts = fresh.prefs.Tasks = false;
                fresh.prefs.AvoidFullscreen = fresh.prefs.MonitorDownloads = false;
                fresh.prefs.Motion = false;
                fresh.Switch(Scene.Live);
                Check(fresh.codex.Busy && !fresh.agy.Busy &&
                    fresh.Find<TextBlock>("CodexMini").IsVisible && !fresh.Find<TextBlock>("AgyMini").IsVisible &&
                    !fresh.Find<FrameworkElement>("QuotaDivider").IsVisible, "new host starts with Codex only");
                fresh.Navigate(PanelMode.Quota);
                Check(fresh.Find<ToggleButton>("DetectCodex").IsChecked == true &&
                    fresh.Find<ToggleButton>("DetectAgy").IsChecked == false, "startup switches match saved profile");
                fresh.window.Close();
            }
        }

        void CheckSingleQuota(bool onlyCodex)
        {
            string key = onlyCodex ? "codex" : "agy";
            string active = onlyCodex ? "Codex" : "Antigravity";
            var rows = Find<StackPanel>("QuotaRows");
            Capture(window, "quota-" + key + "-only");
            Check(rows.Children.Count == (onlyCodex ? 2 : 5) &&
                ((TextBlock)((DockPanel)rows.Children[0]).Children[1]).Text == active,
                "only selected quota group " + active);
            Click("QuotaFold");
            Capture(window, "mini-" + key + "-only");
            var strip = Find<StackPanel>("QuotaMini");
            Check(strip.IsVisible && shell.Width < 250 && strip.ActualWidth <= shell.ActualWidth &&
                !Find<FrameworkElement>("QuotaDivider").IsVisible &&
                Find<TextBlock>("CodexMini").IsVisible == onlyCodex &&
                Find<TextBlock>("AgyMini").IsVisible != onlyCodex &&
                Find<TextBlock>(onlyCodex ? "CodexMini" : "AgyMini").Text ==
                    (onlyCodex ? "Codex 周 16%" : "AG Gemini 5h 83%"),
                "single compact quota with no divider " + active);
            Navigate(PanelMode.Home);
            Capture(window, "overview-" + key + "-only");
            Check(Find<Border>("CodexTile").IsVisible == onlyCodex &&
                Find<Border>("GeminiTile").IsVisible != onlyCodex &&
                Find<TextBlock>(onlyCodex ? "CodexLeft" : "GeminiLeft").Text ==
                    (onlyCodex ? "16%" : "83%"), "overview only shows " + active);

            Navigate(PanelMode.Quota);
            Click("QuotaDetect");
            var selected = onlyCodex ? codex : agy;
            var other = onlyCodex ? agy : codex;
            Check(selected.Busy && !other.Busy, "diagnostics only query " + active);
            for (int i = 0; i < 100 && selected.Busy; ++i) { Pump(10); PollQuota(false); }
            Render();
            Check(selected.Latest.Issue == QuotaIssue.BadPath && !other.Busy &&
                other.Rows.Length == 0 && rows.Children.Count == 1,
                "one diagnostic card and disabled source stays idle " + active);
            Click("QuotaDetect");
        }

        void ClickMiniChoice(int index)
        {
            // The quota page rebuilds the buttons after each selection.
            var choices = (StackPanel)Find<StackPanel>("QuotaRows").Children[1];
            var button = (Button)choices.Children[index];
            Check(button.IsVisible && button.IsEnabled, "visible compact choice " + index);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        void CheckMiniMasks()
        {
            // No renders here: checking all bit patterns must not start a sensor worker.
            for (int index = 0; index < 5; ++index)
            {
                prefs.MiniContent = index;
                foreach (int invalid in new[] { 0, -1, 32, 63 })
                {
                    prefs.MiniMask = invalid;
                    if (SelectedMiniMask != (1 << index) || VisibleMiniMask != (1 << index))
                        throw new Exception("FAILED legacy compact choice " + index + " / " + invalid);
                }
            }
            Check(hardware == null, "legacy and invalid masks restore each of five single choices");
            for (int mask = 1; mask <= 31; ++mask)
            {
                prefs.MiniMask = mask;
                if (SelectedMiniMask != mask || VisibleMiniMask != mask)
                    throw new Exception("FAILED compact mask " + mask);
            }
            Check(hardware == null, "all 31 nonempty masks take precedence over legacy preferences");
            prefs.MiniMask = prefs.MiniContent = 0;
        }

        void CheckCompactStrip(int count, string preview)
        {
            for (int i = 0; i < 90 && hardware != null &&
                (hardware.Latest == null || hardware.Latest.Number < 2); ++i) Pump(80);
            Render();
            Capture(window, preview);
            var strip = Find<StackPanel>("CombinedMini");
            Check(strip.IsVisible && strip.Children.Count == count * 2 - 1 &&
                !Find<TextBlock>("Summary").IsVisible && !Find<StackPanel>("QuotaMini").IsVisible &&
                strip.ActualWidth <= shell.ActualWidth + 1, preview + " combined row fits");
            for (int i = 0; i < strip.Children.Count; ++i)
            {
                var text = strip.Children[i] as TextBlock;
                bool ok = i % 2 == 0 ? text != null && !String.IsNullOrWhiteSpace(text.Text) :
                    strip.Children[i] is Border;
                if (!ok || !strip.Children[i].IsVisible) throw new Exception("FAILED compact item " + i);
            }
            Check(hardware != null && hardware.Latest != null, preview + " hardware sample available");
        }

        void CheckCombinedMini()
        {
            SelectMini(1);
            ClickMiniChoice(2);
            Check(SelectedMiniMask == 6 && Preferences.Load().MiniMask == 6 && hardware == null,
                "CPU and RAM saved together before folding");
            Capture(window, "quota-multi");
            Click("QuotaFold");
            CheckCompactStrip(2, "mini-combined");
            Check(hardware.CpuOnly && hardware.Latest.Cards.Length == 0,
                "combined CPU and RAM use only the CPU worker");
            CycleMini(1);
            Check(VisibleMiniMask == 2 && !Find<StackPanel>("CombinedMini").IsVisible &&
                Find<TextBlock>("Summary").Text.StartsWith("CPU"), "wheel focuses CPU first");
            CycleMini(1);
            Check(VisibleMiniMask == 4 && hardware == null && Find<TextBlock>("Summary").Text.StartsWith("内存"),
                "wheel focuses RAM and releases the CPU worker");
            CycleMini(1);
            Check(VisibleMiniMask == 6 && Find<StackPanel>("CombinedMini").IsVisible, "wheel restores combination");
            CycleMini(-1);
            Check(VisibleMiniMask == 4 && SelectedMiniMask == 6 && Preferences.Load().MiniMask == 6,
                "reverse wheel focuses last checked item without overwriting the combination");
            CycleMini(1);
            Navigate(PanelMode.Quota);
            ClickMiniChoice(0);
            ClickMiniChoice(3);
            ClickMiniChoice(4);
            Check(SelectedMiniMask == 31 && Preferences.Load().MiniMask == 31, "all compact choices persist");
            title = "测试曲目";
            job = new Job { Title = "并行任务", Percent = 49 };
            Click("QuotaFold");
            CheckCompactStrip(5, "mini-all");
            var left = shell.TranslatePoint(new Point(), window);
            var right = satellite.TranslatePoint(new Point(satellite.ActualWidth, 0), window);
            Check(!hardware.CpuOnly && satellite.IsVisible && left.X >= -1 && right.X <= window.ActualWidth + 1,
                "all five items and side task ring fit in the window");
            job = null;
            Render();
            Check(!satellite.IsVisible && VisibleMiniMask == 31, "finishing a task keeps all five choices");
            CycleMini(1);
            Check(VisibleMiniMask == 1 && SelectedMiniMask == 31, "music focus preserves the full selection");
            title = "";
            Navigate(PanelMode.Quota);
        }

        void OpenMiniChoices()
        {
            Navigate(PanelMode.Quota);
            if (!showMiniChoices) Click("QuotaCustomize");
            Check(showMiniChoices, "custom compact choices open with quota detection enabled");
        }

        void ClickMiniSource(int group, int option)
        {
            var row = (DockPanel)Find<StackPanel>("QuotaRows").Children[group];
            var button = (Button)(option < 0 ? row.Children[0] : ((WrapPanel)row.Children[1]).Children[option]);
            Check(button.IsVisible && button.IsEnabled, "compact provider control available " + group + "/" + option);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        void CheckMiniLayoutMasks()
        {
            // Exercise every possible combination without triggering any sensor reads.
            for (int mask = 1; mask <= 127; ++mask)
            {
                prefs.QuotaMiniMask = mask;
                int page = VisibleMiniMask;
                if (SelectedMiniMask != mask || (page & mask) != page || MiniCount(page) > 5)
                    throw new Exception("FAILED first compact page " + mask);
                int rest = mask ^ page;
                if (rest != 0 && (MiniCount(mask) <= 5 || (rest & (QuotaBits | MusicBit)) != 0))
                    throw new Exception("FAILED overflow compact page " + mask);
                foreach (int bits in new[] { page, rest })
                {
                    if (MiniCount(bits) < 2) continue;
                    BuildMiniStrip(bits);
                    var strip = Find<StackPanel>("CombinedMini");
                    strip.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
                    double width = combinedWidth + (rest != 0 ? 30 : 0);
                    if (strip.DesiredSize.Width > combinedWidth || width + 46 > window.Width)
                        throw new Exception("FAILED compact strip width " + mask + " / " + bits);
                }
            }
            prefs.QuotaMiniMask = 96;
            Check(hardware == null, "all 127 nonempty combinations fit with a side task and at most two pages");
        }

        void CheckQuotaCombinations()
        {
            var originalCodex = codex.Latest;
            var originalAgy = agy.Latest;
            var codexStamp = codex.Updated;
            var agyStamp = agy.Updated;
            var oldPanel = panel;
            bool oldChoices = showMiniChoices;
            int oldMask = prefs.QuotaMiniMask, oldLocalMask = prefs.MiniMask, oldContent = prefs.MiniContent;
            string oldCodexRow = prefs.MiniCodexRow, oldAgyRow = prefs.MiniAgyRow, oldTitle = title;
            try
            {
                var now = DateTime.UtcNow;
                var shortCodex = new QuotaRow("Codex  5 小时", 67, now.AddHours(2), now, "test");
                var weekCodex = originalCodex.Rows[0];
                var shortAgy = originalAgy.Rows[0];
                var weekClaude = originalAgy.Rows[3];
                var left = Find<TextBlock>("CodexMini");
                var right = Find<TextBlock>("AgyMini");
                var both = Find<StackPanel>("QuotaMini");
                var mixed = Find<StackPanel>("CombinedMini");

                Check(SelectedMiniMask == 96 && VisibleMiniMask == 96, "default compact selection is both quotas");
                CheckMiniLayoutMasks();
                codex.Publish(new QuotaResult(new[] { shortCodex, weekCodex }), now);
                OpenMiniChoices();
                ClickMiniSource(2, 2);
                ClickMiniSource(3, -1);
                ClickMiniSource(3, 4);
                var saved = Preferences.Load();
                Check(saved.MiniCodexRow == weekCodex.Label && saved.MiniAgyRow == weekClaude.Label && saved.QuotaMiniMask == 96,
                    "compact choices persist the provider-specific row labels");
                Capture(window, "quota-custom-pinned");
                Check(Find<ScrollViewer>("QuotaScroll").ScrollableHeight == 0, "common quota choices fit without scrolling");
                Click("QuotaCustomize");
                Check(!showMiniChoices && Find<StackPanel>("QuotaRows").Children.Count == 8,
                    "return from customization keeps every detected quota in details");
                Click("QuotaFold");
                Capture(window, "mini-pinned-quotas");
                Check(both.IsVisible && !mixed.IsVisible && left.Text.Contains("16%") && right.Text.Contains("50%"),
                    "quota-only strip uses both pinned rows");

                codex.Publish(new QuotaResult(new[] { weekCodex, shortCodex }), now);
                agy.Publish(new QuotaResult(new[] { weekClaude, shortAgy }), now);
                Render();
                Check(left.Text.Contains("16%") && right.Text.Contains("50%"), "pinned quota rows survive reordering");
                codex.Publish(new QuotaResult(new[] { shortCodex }), now);
                agy.Publish(new QuotaResult(new[] { shortAgy }), now);
                Render();
                Check(left.Text.Contains("—") && right.Text.Contains("—") &&
                    !left.Text.Contains("67%") && !right.Text.Contains("83%"),
                    "missing pinned rows never fall through to another quota");
                OpenMiniChoices();
                SetMiniRow(codex, "");
                SetMiniRow(agy, "");
                Click("QuotaFold");
                saved = Preferences.Load();
                Check(String.IsNullOrEmpty(saved.MiniCodexRow) && String.IsNullOrEmpty(saved.MiniAgyRow) &&
                    left.Text.Contains("67%") && right.Text.Contains("83%"), "automatic mode follows first quota rows");

                agy.Publish(new QuotaResult(new[] { new QuotaRow("Very long model name with a weekly period  每周",
                    100, now.AddHours(5), now, "test") }), now);
                Render();
                Check(right.Text.Contains("…") && right.Text.EndsWith("100%"), "long provider name preserves the numeric reading");

                codex.Publish(originalCodex, codexStamp);
                agy.Publish(originalAgy, agyStamp);
                OpenMiniChoices();
                ToggleMini(6);
                ToggleMini(5);
                saved = Preferences.Load();
                Check(SelectedMiniMask == 32 && saved.QuotaMiniMask == 32 && saved.DetectAgy && saved.DetectCodex &&
                    Detecting(agy) && Detecting(codex), "hiding AG keeps both probes and prevents empty selection");
                Click("QuotaFold");
                Check(both.IsVisible && left.IsVisible && !right.IsVisible &&
                    !Find<FrameworkElement>("QuotaDivider").IsVisible, "Codex-only display with both probes active");
                OpenMiniChoices();
                ToggleMini(6);
                SetMiniRow(agy, weekClaude.Label);
                ClickMiniChoice(4);
                Capture(window, "quota-custom-mixed");
                Click("QuotaFold");
                Capture(window, "mini-quota-clock");
                Check(VisibleMiniMask == 112 && mixed.IsVisible && !both.IsVisible && hardware == null &&
                    mixed.Children.Count == 5 && ((TextBlock)mixed.Children[0]).Text.Contains("16%") &&
                    ((TextBlock)mixed.Children[2]).Text.Contains("50%") &&
                    ((TextBlock)mixed.Children[4]).Text.Contains(":"), "quota and clock strip respects pinned order");

                OpenMiniChoices();
                ClickMiniChoice(0);
                ClickMiniChoice(1);
                title = "测试曲目";
                Capture(window, "quota-custom-five");
                Click("QuotaFold");
                CheckCompactStrip(5, "mini-quota-five");
                Check(hardware.CpuOnly && miniFields[0].Text.Contains(title) && miniFields[1].Text.StartsWith("CPU"),
                    "mixed quota, music, CPU and clock avoid GPU sampling");
                title = "第二首测试曲目（长标题）";
                Render();
                Check(miniFields[0].Text.Contains(title) && miniFields[6].Text.Contains("50%"),
                    "new media metadata updates without replacing pinned quota");
                title = "测试曲目";
                OpenMiniChoices();
                ClickMiniChoice(2);
                ClickMiniChoice(3);
                Click("QuotaFold");
                Capture(window, "mini-quota-page-one");
                Check(SelectedMiniMask == 127 && VisibleMiniMask == 97 && mixed.IsVisible && mixed.Children.Count == 5 &&
                    hardware == null, "all seven choices start with quotas and music only");
                CycleMini(1);
                CheckCompactStrip(4, "mini-quota-page-two");
                Check(VisibleMiniMask == 30 && !hardware.CpuOnly, "next page groups CPU, RAM, GPU and clock");
                foreach (int expected in new[] { 32, 64, 1, 2, 4, 8, 16, 97 })
                {
                    CycleMini(1);
                    Check(VisibleMiniMask == expected && SelectedMiniMask == 127, "compact wheel page " + expected);
                }
                CycleMini(-1);
                Check(VisibleMiniMask == 16 && Preferences.Load().QuotaMiniMask == 127,
                    "reverse wheel focuses last item and keeps all seven choices");
                CycleMini(1);
            }
            finally
            {
                title = oldTitle;
                prefs.QuotaMiniMask = oldMask;
                prefs.MiniMask = oldLocalMask;
                prefs.MiniContent = oldContent;
                prefs.MiniCodexRow = oldCodexRow;
                prefs.MiniAgyRow = oldAgyRow;
                prefs.Save();
                codex.Publish(originalCodex, codexStamp);
                agy.Publish(originalAgy, agyStamp);
                showMiniChoices = oldChoices;
                quotaKey = null;
                Navigate(oldPanel);
                Render();
            }
        }

        void CheckQuotaSelection()
        {
            string originalCodex = prefs.CodexPath, originalAgy = prefs.AgyPath;
            bool originalMusic = prefs.Music;
            Check(prefs.DetectCodex && prefs.DetectAgy && prefs.Quotas, "existing profiles default to both sources");
            // A forced refresh must never contact the tester's real accounts.
            prefs.CodexPath = Path.Combine(Preferences.Home, "absent", "codex.exe");
            prefs.AgyPath = Path.Combine(Preferences.Home, "absent", "agy.exe");
            try
            {
                var now = DateTime.UtcNow;
                var week = now.AddDays(4);
                var shortWindow = now.AddHours(2);
                var weekly = new QuotaResult(new[] { new QuotaRow("Codex  每周", 16, week, now, "test") });
                var buckets = new QuotaResult(new[] {
                    new QuotaRow("Gemini  5 小时", 83, shortWindow, now, "test"),
                    new QuotaRow("Gemini  每周", 95, week, now, "test"),
                    new QuotaRow("Claude / GPT  5 小时", 100, null, now, "test"),
                    new QuotaRow("Claude / GPT  每周", 50, week, now, "test")
                });
                codex.Publish(weekly, now);
                agy.Publish(buckets, now);
                Navigate(PanelMode.Quota);
                Capture(window, "quota-both");
                CheckQuotaCombinations();
                Check(Find<ToggleButton>("DetectCodex").IsChecked == true &&
                    Find<ToggleButton>("DetectAgy").IsChecked == true, "both detection switches start on");

                ClickDetection("DetectAgy");
                var saved = Preferences.Load();
                Check(saved.DetectCodex && !saved.DetectAgy && saved.AgyPath == prefs.AgyPath &&
                    !codex.Busy && !agy.Busy, "Codex-only persists and keeps unselected path");
                CheckSavedDetection();
                CheckSingleQuota(true);
                OpenTools();
                Check(Find<Button>("CliAction").Content.ToString() == "检测设置", "disabled AG links to detection settings");
                Click("CliAction");
                Check(panel == PanelMode.Quota && !prefs.DetectAgy && !agy.Busy && !cliTool.Busy,
                    "component management does not restart disabled detection");

                // Disable the last source during a refresh. Its delayed result must be discarded.
                var selection = codex.Selection;
                PollQuota(true);
                Check(codex.Busy && !agy.Busy, "forced refresh skips disabled Antigravity");
                ClickDetection("DetectCodex");
                Check(selection.IsCancellationRequested, "disabled provider cancels pending probes");
                foreach (var paths in new[] { new List<QuotaTool>(),
                    new List<QuotaTool> { new QuotaTool("absent", "test") } })
                {
                    bool cancelled = false;
                    try { QuotaSources.ReadAvailable(false, "", false, paths, selection); }
                    catch (OperationCanceledException) { cancelled = true; }
                    Check(cancelled, paths.Count == 0 ? "selection cancelled before desktop lookup" :
                        "selection cancelled before launching a fallback tool");
                }
                Pump(30);
                PollQuota(true);
                Render();
                saved = Preferences.Load();
                Check(!saved.DetectCodex && !saved.DetectAgy && !codex.Busy && !agy.Busy &&
                    !codex.Failed && codex.Rows.Length == 0 && !Find<Button>("QuotaRefresh").IsEnabled,
                    "both off clears pending result and suppresses forced refresh");
                Capture(window, "quota-both-off");
                var choices = (StackPanel)Find<StackPanel>("QuotaRows").Children[1];
                Check(choices.Children.Count == 5, "five compact display choices when both sources are off");
                CheckMiniMasks();
                ClickMiniChoice(1);
                Check(SelectedMiniMask == 3, "clicking CPU keeps music selected");
                ClickMiniChoice(0);
                ToggleMini(1);
                saved = Preferences.Load();
                Check(SelectedMiniMask == 2 && (saved.MiniMask == 2 || (saved.MiniMask == 0 && saved.MiniContent == 1)),
                    "CPU compact display persists and the final choice cannot be removed");
                Click("QuotaFold");
                Check(!Find<StackPanel>("QuotaMini").IsVisible && Find<TextBlock>("Summary").IsVisible,
                    "no empty strip when both sources are disabled");
                for (int i = 0; i < 90 && (hardware.Latest == null || hardware.Latest.Number < 2); ++i) Pump(80);
                Render();
                Check(hardware.CpuOnly && hardware.Latest != null && hardware.Latest.Cards.Length == 0 &&
                    Find<TextBlock>("Summary").Text.StartsWith("CPU"), "compact CPU avoids polling the GPU");
                Capture(window, "mini-cpu");
                CycleMini(1);
                Check(hardware == null && Find<TextBlock>("Summary").Text.StartsWith("内存"), "wheel to local RAM");
                CycleMini(1);
                Check(hardware != null && !hardware.CpuOnly && Find<TextBlock>("Summary").Text.StartsWith("GPU"),
                    "wheel to GPU");
                title = "测试曲目";
                CycleMini(1);
                Check(hardware == null && Find<TextBlock>("Summary").Text.Contains(":"), "clock overrides active track");
                CycleMini(1);
                Check(VisibleMiniMask == 1 && Find<TextBlock>("Summary").Text == title, "wheel wraps to music");
                title = "";
                CycleMini(-1);
                Check(VisibleMiniMask == 16, "reverse wrap to clock");
                SelectMini(0);
                job = new Job { Title = "并行任务", Percent = 49 };
                SelectMini(4);
                Check(satellite.IsVisible && Find<TextBlock>("Summary").Text.Contains(":"), "clock keeps side task ring");
                job = null;
                SelectMini(0);
                if (prefs.Music)
                {
                    prefs.Music = false;
                    Render();
                    Check(Find<TextBlock>("Summary").Text == "媒体已关闭", "compact media respects module switch");
                    prefs.Music = true;
                }
                CommitGesture(new Vector(), 0);
                Check(panel == PanelMode.Home, "compact content keeps click-to-overview");
                Navigate(PanelMode.Mini);
                // OpenQuotas performs a live tick. Keep external track metadata out of these fixtures.
                prefs.Music = false;
                OpenQuotas();
                prefs.Music = originalMusic;
                Check(panel == PanelMode.Quota && !codex.Busy && !agy.Busy,
                    "opening quota settings with both off does not resume polling");
                CheckCombinedMini();
                ClickDetection("DetectAgy");
                Check(SelectedMiniMask == 64 && VisibleMiniMask == 64 && Preferences.Load().MiniMask == 31,
                    "restoring quotas clears compact focus and retains the combination");
                Check(!codex.Busy && agy.Busy, "enabling Antigravity alone starts its query");
                for (int i = 0; i < 100 && agy.Busy; ++i) { Pump(10); PollQuota(false); }
                Check(!agy.Busy && agy.Latest.Issue == QuotaIssue.BadPath && !codex.Busy,
                    "Antigravity uses its saved path while Codex stays off");
                agy.Publish(buckets, now);
                Render();
                CheckSingleQuota(false);
                ClickDetection("DetectCodex");
                saved = Preferences.Load();
                Check(saved.DetectCodex && saved.DetectAgy && codex.Busy && !agy.Busy,
                    "restoring both only starts the newly enabled Codex query");
                Click("QuotaFold");
                Check(!Find<StackPanel>("CombinedMini").IsVisible && Find<FrameworkElement>("QuotaDivider").IsVisible &&
                    Find<TextBlock>("CodexMini").IsVisible && Find<TextBlock>("AgyMini").IsVisible,
                    "both sources and divider return");
            }
            finally
            {
                prefs.CodexPath = originalCodex;
                prefs.AgyPath = originalAgy;
                prefs.Music = originalMusic;
                prefs.DetectCodex = prefs.DetectAgy = prefs.Quotas = true;
                prefs.MiniMask = prefs.MiniContent = 0;
                prefs.Save();
                codex.Reset();
                agy.Reset();
                Navigate(PanelMode.Mini);
                Render();
            }
        }
    }
}
