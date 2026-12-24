using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Island
{
    // Polling and publication run on the UI thread. Only the CLI calls run on workers.
    internal sealed class QuotaFeed
    {
        internal readonly bool Codex;
        readonly Func<bool, string, CancellationToken, QuotaResult> read;
        CancellationTokenSource selection = new CancellationTokenSource();
        internal CancellationToken Selection { get { return selection.Token; } }
        Task<QuotaResult> pending;
        DateTime next;
        public QuotaRow[] Rows = new QuotaRow[0];
        public bool Busy { get { return pending != null; } }
        public QuotaResult Latest = new QuotaResult(QuotaIssue.None);
        public bool Failed { get { return Latest.Issue != QuotaIssue.None; } }
        public DateTime Updated;
        public int Version;

        public QuotaFeed(bool codex, Func<bool, string, CancellationToken, QuotaResult> reader = null)
        {
            Codex = codex;
            read = reader ?? QuotaSources.Read;
        }

        public void Reset()
        {
            // Stop follow-up probes and forget the old result without blocking the UI.
            selection.Cancel();
            selection.Dispose();
            selection = new CancellationTokenSource();
            pending = null;
            Rows = new QuotaRow[0];
            Updated = next = DateTime.MinValue;
            Latest = new QuotaResult(QuotaIssue.None);
            ++Version;
        }

        internal void Publish(QuotaResult result, DateTime now)
        {
            Latest = result;
            if (!Failed) { Rows = Latest.Rows; Updated = now; }
            else if (Latest.Issue == QuotaIssue.Login || Latest.Issue == QuotaIssue.Denied ||
                Latest.Issue == QuotaIssue.BadPath || Latest.Issue == QuotaIssue.NoQuota)
            {
                Rows = new QuotaRow[0];
                Updated = DateTime.MinValue;
            }
            next = now.AddMinutes(5);
            ++Version;
        }

        public void Poll(DateTime now, bool force, string manual)
        {
            if (pending != null)
            {
                if (!pending.IsCompleted) return;
                Publish(pending.Result, now);
                pending = null;
                return;
            }
            if (!force && now < next) return;
            var token = Selection;
            pending = Task.Run(() =>
            {
                try { return read(Codex, manual, token); }
                catch (Exception) { return new QuotaResult(QuotaIssue.Failed); }
            }, token);
            ++Version;
        }
    }

    internal sealed partial class Host
    {
        readonly QuotaFeed codex = new QuotaFeed(true);
        readonly QuotaFeed agy = new QuotaFeed(false);
        string quotaKey;
        bool showDiagnostics;
        bool QuotaEnabled { get { return scene == Scene.Live && prefs.Quotas && (prefs.DetectCodex || prefs.DetectAgy); } }

        bool Detecting(QuotaFeed feed)
        {
            return QuotaEnabled && (feed.Codex ? prefs.DetectCodex : prefs.DetectAgy);
        }

        void SetupDetection(string name, QuotaFeed feed)
        {
            var toggle = Find<ToggleButton>(name);
            toggle.IsChecked = feed.Codex ? prefs.DetectCodex : prefs.DetectAgy;
            toggle.Click += delegate
            {
                bool enabled = toggle.IsChecked == true;
                if (feed.Codex) prefs.DetectCodex = enabled;
                else
                {
                    prefs.DetectAgy = enabled;
                    if (!cliTool.Busy) cliTool.Message = null;
                }
                prefs.Save();
                miniView = 0;
                feed.Reset();
                PollSource(feed, true);
                Find<ScrollViewer>("QuotaScroll").ScrollToTop();
                Render();
            };
        }

        void ToggleQuotaModule()
        {
            prefs.Quotas = !prefs.Quotas;
            miniView = 0;
            if (!prefs.Quotas)
            {
                codex.Reset();
                agy.Reset();
            }
        }

        public void OpenQuotas()
        {
            if (!prefs.Quotas) { prefs.Quotas = true; miniView = 0; prefs.Save(); }
            Switch(Scene.Live);
            panel = PanelMode.Quota;
            Render();
        }

        void PollQuota(bool force)
        {
            PollSource(codex, force);
            PollSource(agy, force);
        }

        void PollSource(QuotaFeed feed, bool force)
        {
            if (!Detecting(feed) || (!feed.Codex && cliTool.Busy)) return;
            feed.Poll(DateTime.UtcNow, force, feed.Codex ? prefs.CodexPath : prefs.AgyPath);
        }

        string Compact(QuotaFeed feed, DateTime now, bool brief = false)
        {
            var row = MiniRow(feed);
            string label = row == null ? MiniRowLabel(feed) : row.Label;
            string name = ShortRow(label);
            if (feed.Codex) name = "Codex " + name;
            else if (label.Length == 0) name = brief ? "AG" : "AG Gemini";
            else if (!brief && label.StartsWith("Gemini", StringComparison.Ordinal)) name = "AG " + name;
            string percent = row == null ? (feed.Busy && label.Length == 0 ? "…" : "—") :
                row.Percent(now) + (feed.Failed ? "*" : "");
            return name.TrimEnd() + " " + percent;
        }

        void RenderQuota(bool expanded)
        {
            var now = DateTime.UtcNow;
            bool showCodex = expanded ? Detecting(codex) : (VisibleMiniMask & CodexBit) != 0;
            bool showAgy = expanded ? Detecting(agy) : (VisibleMiniMask & AgyBit) != 0;
            ShowPart("CodexDot", showCodex);
            ShowPart("CodexMini", showCodex);
            ShowPart("QuotaDivider", showCodex && showAgy);
            ShowPart("AgyDot", showAgy);
            ShowPart("AgyMini", showAgy);
            SetMiniQuota(Find<TextBlock>("CodexMini"), showCodex ? Compact(codex,now) : "", 110);
            SetMiniQuota(Find<TextBlock>("AgyMini"), showAgy ? Compact(agy,now) : "", 132);
            if (!expanded) return;
            bool any = showCodex || showAgy;
            if (!any) showDiagnostics = showMiniChoices = false;
            bool customize = showMiniChoices || !any;
            string key = codex.Version + "/" + agy.Version + "/" + prefs.Theme + "/" + showDiagnostics
                + "/" + showCodex + "/" + showAgy + "/" + SelectedMiniMask + "/" + customize
                + "/" + prefs.MiniCodexRow + "/" + prefs.MiniAgyRow;
            if (showCodex) foreach (var row in codex.Rows) key += row.Remaining(now).HasValue ? "+" : "-";
            if (showAgy) foreach (var row in agy.Rows) key += row.Remaining(now).HasValue ? "+" : "-";
            if (quotaKey == key) return;
            quotaKey = key;
            Find<ToggleButton>("DetectCodex").IsChecked = prefs.DetectCodex;
            Find<ToggleButton>("DetectAgy").IsChecked = prefs.DetectAgy;
            var rows = Find<StackPanel>("QuotaRows");
            rows.Children.Clear();
            bool busy = (showCodex && codex.Busy) || (showAgy && agy.Busy);
            bool failed = (showCodex && codex.Failed) || (showAgy && agy.Failed);
            Label("QuotaTitle", showDiagnostics ? "额度检测" : "剩余额度");
            Label("QuotaStamp", !any ? "检测已关闭" : showDiagnostics ? (busy ? "正在检测…" : failed ? "需要处理" : "检测完成") :
                busy ? "正在刷新…" : failed ? "刷新未完成" : "每 5 分钟更新");
            ShowPart("QuotaCustomize", any && !showDiagnostics);
            Find<Button>("QuotaCustomize").Content = customize ? "返回额度" : "收起时显示";
            ShowPart("QuotaNote", showDiagnostics);
            Label("QuotaNote", showDiagnostics ? "选择可信程序" : "");
            var detect = Find<Button>("QuotaDetect");
            detect.Content = showDiagnostics ? "返回额度" : "环境检测";
            detect.IsEnabled = any;
            detect.Opacity = any ? 1 : .4;
            var refresh = Find<Button>("QuotaRefresh");
            refresh.ToolTip = showDiagnostics ? "重新检测" : "刷新额度";
            refresh.IsEnabled = any && !busy;
            refresh.Opacity = refresh.IsEnabled ? 1 : .4;
            if (customize) AddMiniChoices(rows);
            else
            {
                if (showCodex) AddGroup(rows, "Codex", codex, (Brush)window.Resources["Accent"], now);
                if (showAgy) AddGroup(rows, "Antigravity", agy, (Brush)window.Resources["Task"], now);
            }
            // Keep the switches in place and size the scroll area to the visible groups.
            var page = Find<Grid>("QuotaPanel");
            rows.Measure(new Size(page.Width, Double.PositiveInfinity));
            page.Height = 122 + Math.Max(70, Math.Min(234, rows.DesiredSize.Height + 6));
        }

        static TextBlock TextCell(string text, Brush brush, double size, double width, bool strong)
        {
            return new TextBlock
            {
                Text = text, Foreground = brush, FontSize = size, Width = width,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        void AddGroup(StackPanel container, string name, QuotaFeed feed, Brush accent, DateTime now)
        {
            var muted = (Brush)window.Resources["Subtle"];
            if (showDiagnostics)
            {
                AddDiagnostics(container, name, feed, accent, muted);
                return;
            }
            var heading = new DockPanel { Height = 31 };
            string age = feed.Updated == DateTime.MinValue ? "" : feed.Updated.ToLocalTime().ToString("HH:mm");
            if (feed.Failed && age.Length != 0) age = "上次成功 " + age;
            else if (age.Length != 0) age += " 更新";
            var stamp = TextCell(age, muted, 11, double.NaN, false);
            DockPanel.SetDock(stamp, Dock.Right);
            heading.Children.Add(stamp);
            bool snapshot = feed.Rows.Length > 0 && feed.Rows[0].Snapshot;
            heading.Children.Add(TextCell(name + (snapshot ? " · 页面快照" : ""), accent, 14, double.NaN, true));
            container.Children.Add(heading);
            if (feed.Rows.Length == 0 || (feed.Failed && !feed.Busy))
            {
                string hint = feed.Busy || !feed.Failed ? "正在查询…" : QuotaErrors.Hint(feed.Latest.Issue, feed.Codex);
                container.Children.Add(QuotaHint(hint, muted));
                if (feed.Rows.Length == 0) return;
            }
            foreach (var row in feed.Rows)
            {
                var line = new DockPanel { Height = 29, ToolTip = row.Source + " · " + row.Label };
                string label = row.Label.Replace("Codex  ", "");
                double? left = row.Remaining(now);
                string reset = !left.HasValue ? "等待更新" : row.Snapshot ? "见用量页" : !row.ResetUtc.HasValue ? "未给出时间" :
                    row.ResetUtc.Value.ToLocalTime().ToString("MM/dd HH:mm");
                var when = TextCell(reset, muted, 12, 87, false);
                when.TextAlignment = TextAlignment.Right;
                DockPanel.SetDock(when, Dock.Right);
                line.Children.Add(when);
                var value = TextCell(row.Percent(now), left <= 10 ? Ink("#FFAF75") : Brushes.White, 13, 48, true);
                value.TextAlignment = TextAlignment.Right;
                DockPanel.SetDock(value, Dock.Right);
                line.Children.Add(value);
                line.Children.Add(TextCell(label, Brushes.White, 12, 135, false));
                var bar = new Border { Height = 5, CornerRadius = new CornerRadius(3), Background = Ink("#32FFFFFF") };
                bar.Child = new Border
                {
                    CornerRadius = new CornerRadius(3), Background = accent,
                    RenderTransform = new ScaleTransform((left ?? 0) / 100, 1)
                };
                line.Children.Add(bar);
                container.Children.Add(line);
            }
        }
    }
}
