using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Island
{
    internal sealed partial class Host
    {
        static TextBlock QuotaHint(string text, Brush brush)
        {
            return new TextBlock {
                Text = text, FontSize = 12, Foreground = brush, TextWrapping = TextWrapping.Wrap,
                LineHeight = 18, Margin = new Thickness(0, 3, 0, 5)
            };
        }

        static Button SourceButton(string text, Action click)
        {
            var button = new Button {
                Content = text, Width = 79, Height = 26, FontSize = 12,
                FontFamily = new FontFamily("Microsoft YaHei UI"), Background = Ink("#20FFFFFF"),
                Margin = new Thickness(0, 0, 7, 0)
            };
            button.Click += delegate { click(); };
            return button;
        }

        void AddDiagnostics(StackPanel container, string name, QuotaFeed feed, Brush accent, Brush muted)
        {
            var box = new StackPanel();
            container.Children.Add(new Border {
                Background = Ink("#14FFFFFF"), CornerRadius = new CornerRadius(15),
                Padding = new Thickness(12,9,12,9), Margin = new Thickness(0,3,0,5), Child = box
            });
            var header = new DockPanel();
            string selected = feed.Codex ? prefs.CodexPath : prefs.AgyPath;
            var probe = feed.Latest;
            string state = feed.Busy ? "正在检测…" : feed.Failed ? "需要处理" : "可用";
            if (probe.Origin.Length > 0) state = probe.Origin + " · " + state;
            var badge = TextCell(state, feed.Failed && !feed.Busy ? Ink("#FFCE94") : muted, 11, double.NaN, false);
            DockPanel.SetDock(badge, Dock.Right);
            header.Children.Add(badge);
            header.Children.Add(TextCell(name, accent, 14, double.NaN, true));
            box.Children.Add(header);

            string hint = feed.Busy ? (String.IsNullOrEmpty(selected) ? "正在自动查找并查询额度…" : "正在检查指定的程序…")
                : feed.Failed ? QuotaErrors.Hint(probe.Issue, feed.Codex)
                : probe.Snapshot ? "已读取用量页快照。更新时请保持该页打开。"
                : "已获取 " + feed.Rows.Length + " 项额度。悬停可查看程序路径。";
            var message = QuotaHint(hint, muted);
            if (probe.File.Length > 0) message.ToolTip = box.ToolTip = probe.File;
            box.Children.Add(message);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            if (!feed.Codex && (probe.Snapshot || feed.Failed || cliTool.Busy))
            {
                var install = SourceButton(cliTool.Busy ? "安装进度" : CliActionText(), () => StartComponent(false));
                install.Foreground = accent;
                install.ToolTip = "优先复用已有 CLI。缺少时下载约 318 MiB，配置后自动查询额度。";
                actions.Children.Add(install);
            }
            var browse = SourceButton("指定程序", () => ChooseTool(feed));
            browse.ToolTip = feed.Codex ? "选择 Codex 桌面程序、命令行工具或 npm 入口" : "选择 Antigravity 的 agy.exe";
            actions.Children.Add(browse);
            if (!feed.Codex && cliTool.Busy) browse.IsEnabled = false;
            if (!String.IsNullOrEmpty(selected)) actions.Children.Add(SourceButton("恢复自动", () => ChangeTool(feed, "")));
            else actions.Children.Add(TextCell("自动查找", muted, 11, double.NaN, false));
            actions.IsEnabled = !feed.Busy;
            if (feed.Busy) actions.Opacity = .55;
            box.Children.Add(actions);
        }

        void ChooseTool(QuotaFeed feed)
        {
            if (!Detecting(feed) || feed.Busy || (!feed.Codex && cliTool.Busy)) return;
            var dialog = new OpenFileDialog {
                Title = feed.Codex ? "选择可信的 Codex 程序或 npm 入口" : "选择可信的 Antigravity 查询工具",
                Filter = feed.Codex ? "Codex|codex.exe;codex.cmd;codex.ps1" : "Antigravity CLI|agy.exe;agy.cmd;agy.ps1",
                CheckFileExists = true, Multiselect = false, RestoreDirectory = true
            };
            if (dialog.ShowDialog(window) == true) ChangeTool(feed, dialog.FileName);
        }

        void ChangeTool(QuotaFeed feed, string path)
        {
            if (!Detecting(feed) || feed.Busy || (!feed.Codex && cliTool.Busy)) return;
            if (feed.Codex) prefs.CodexPath = path;
            else prefs.AgyPath = path;
            prefs.Save();
            feed.Reset();
            PollSource(feed, true);
            Render();
        }
    }
}
