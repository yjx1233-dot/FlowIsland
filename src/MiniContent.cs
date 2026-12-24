using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Island
{
    internal sealed partial class Host
    {
        // Keep the first five bit positions compatible with the original single-choice index.
        const int MusicBit = 1, CpuBit = 2, RamBit = 4, GpuBit = 8, ClockBit = 16;
        const int LocalBits = 31, CodexBit = 32, AgyBit = 64, QuotaBits = CodexBit | AgyBit;
        static readonly string[] MiniLabels = { "音乐", "CPU", "内存", "GPU", "时钟", "Codex", "Antigravity" };
        static readonly int[] MiniOrder = { 5, 6, 0, 1, 2, 3, 4 };
        int miniView; // A temporary page or detail, never written into the selected set.
        bool showMiniChoices;

        int AvailableMiniMask
        {
            get { return LocalBits | (Detecting(codex) ? CodexBit : 0) | (Detecting(agy) ? AgyBit : 0); }
        }

        int SelectedMiniMask
        {
            get
            {
                if (QuotaEnabled)
                {
                    int saved = prefs.QuotaMiniMask;
                    int selected = saved > 0 && saved <= (LocalBits | QuotaBits) ? saved & AvailableMiniMask : 0;
                    return selected != 0 ? selected : AvailableMiniMask & QuotaBits;
                }
                if (prefs.MiniMask > 0 && prefs.MiniMask <= LocalBits) return prefs.MiniMask;
                return prefs.MiniContent >= 0 && prefs.MiniContent < 5 ? 1 << prefs.MiniContent : MusicBit;
            }
        }

        static int MiniCount(int mask)
        {
            int count = 0;
            while (mask != 0) { ++count; mask &= mask - 1; }
            return count;
        }

        int VisibleMiniMask
        {
            get
            {
                int selected = SelectedMiniMask;
                if (miniView != 0 && (miniView & selected) == miniView) return miniView;
                return MiniCount(selected) > 5 ? selected & (QuotaBits | MusicBit) : selected;
            }
        }

        bool MiniChecked(int index) { return (SelectedMiniMask & (1 << index)) != 0; }

        void SaveMini(int mask)
        {
            if (mask == 0) return;
            if (QuotaEnabled)
            {
                // Temporarily disabling a source must not discard its display preference.
                int hidden = prefs.QuotaMiniMask & QuotaBits & ~AvailableMiniMask;
                prefs.QuotaMiniMask = mask | hidden;
            }
            else
            {
                int first = 0;
                while ((mask & (1 << first)) == 0) ++first;
                prefs.MiniContent = first;
                prefs.MiniMask = mask == (1 << first) ? 0 : mask;
            }
            miniView = 0;
            prefs.Save();
            Render();
        }

        void ToggleMini(int index)
        {
            if (scene != Scene.Live || index < 0 || index >= MiniLabels.Length ||
                (AvailableMiniMask & (1 << index)) == 0) return;
            SaveMini(SelectedMiniMask ^ (1 << index));
        }

        void SelectMini(int index)
        {
            if (!QuotaEnabled && scene == Scene.Live && index >= 0 && index < 5) SaveMini(1 << index);
        }

        bool CanCycleMini
        {
            get
            {
                int mask = SelectedMiniMask;
                return scene == Scene.Live && (!QuotaEnabled || ((mask & LocalBits) != 0 && MiniCount(mask) > 1));
            }
        }

        void CycleMini(int delta)
        {
            if (!CanCycleMini) return;
            int mask = SelectedMiniMask, count = MiniCount(mask);
            if (count == 1)
            {
                int current = 0;
                while ((mask & (1 << current)) == 0) ++current;
                SelectMini((current + delta + 5) % 5);
                return;
            }
            var views = new List<int> { 0 };
            if (count > 5) views.Add(mask & (LocalBits & ~MusicBit));
            foreach (int i in MiniOrder)
                if ((mask & (1 << i)) != 0) views.Add(1 << i);
            int pos = Math.Max(0, views.IndexOf(miniView));
            miniView = views[(pos + delta + views.Count) % views.Count];
            Render();
        }

        Button MiniChoice(string text, double width, bool selected, Action click)
        {
            var button = SourceButton(text, click);
            button.Style = (Style)window.Resources["MiniChoice"];
            button.Width = width;
            button.Height = 28;
            button.Foreground = Brushes.White;
            button.Margin = new Thickness(0, 0, 5, 4);
            if (selected)
            {
                button.Foreground = Ink("#14283A");
                button.Background = (Brush)window.Resources["Accent"];
                button.FontWeight = FontWeights.SemiBold;
            }
            return button;
        }

        Button MiniToggle(int index, double width)
        {
            bool selected = MiniChecked(index);
            var button = MiniChoice((selected ? "✓ " : "") + MiniLabels[index], width, selected, () => ToggleMini(index));
            if (selected && index == 6) button.Background = (Brush)window.Resources["Task"];
            System.Windows.Automation.AutomationProperties.SetName(button, MiniLabels[index] + (selected ? "，已选中" : "，未选中"));
            button.ToolTip = SelectedMiniMask == (1 << index) ? "至少保留一项，先勾选其他内容" :
                selected ? "从收起栏移除" : "添加到收起栏";
            return button;
        }

        void AddMiniChoices(StackPanel rows)
        {
            var muted = (Brush)window.Resources["Subtle"];
            var heading = new DockPanel();
            heading.Children.Add(TextCell("收起时显示", Brushes.White, 14, Double.NaN, true));
            var hint = TextCell("可多选  ·  至少一项", muted, 12, Double.NaN, false);
            hint.HorizontalAlignment = HorizontalAlignment.Right;
            heading.Children.Add(hint);
            rows.Children.Add(heading);
            var choices = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,8,0,2) };
            for (int index = 0; index < 5; ++index)
            {
                var button = MiniToggle(index, 66);
                button.Margin = new Thickness(0,0,index == 4 ? 0 : 5,0);
                choices.Children.Add(button);
            }
            rows.Children.Add(choices);
            if (Detecting(codex)) AddMiniSource(rows, codex, 5);
            if (Detecting(agy)) AddMiniSource(rows, agy, 6);
            string tip = MiniCount(SelectedMiniMask) > 5 ? "已分为两页，在收起的小岛上滚动翻页或查看单项。" :
                CanCycleMini && MiniCount(SelectedMiniMask) > 1 ? "在收起的小岛上滚动，可切换组合和单项详情。" :
                QuotaEnabled ? "左侧勾选来源，右侧选择额度。隐藏不会停止检测。" :
                "勾选多项可同时显示，单选时可用滚轮切换内容。";
            rows.Children.Add(QuotaHint(tip, muted));
        }

        string MiniRowLabel(QuotaFeed feed)
        {
            return (feed.Codex ? prefs.MiniCodexRow : prefs.MiniAgyRow) ?? "";
        }

        void SetMiniRow(QuotaFeed feed, string label)
        {
            if (!Detecting(feed)) return;
            if (feed.Codex) prefs.MiniCodexRow = label;
            else prefs.MiniAgyRow = label;
            SaveMini(SelectedMiniMask | (feed.Codex ? CodexBit : AgyBit));
        }

        QuotaRow MiniRow(QuotaFeed feed)
        {
            string label = MiniRowLabel(feed);
            if (label.Length == 0) return feed.Rows.Length == 0 ? null : feed.Rows[0];
            return Array.Find(feed.Rows, row => row.Label == label);
        }

        static string ShortRow(string label)
        {
            return label.Replace("Codex  ", "").Replace("Claude / GPT", "Claude")
                .Replace("  ", " ").Replace(" 小时", "h").Replace("每周", "周");
        }

        void AddMiniSource(StackPanel rows, QuotaFeed feed, int index)
        {
            var group = new DockPanel { Margin = new Thickness(0,6,0,0) };
            var toggle = MiniToggle(index, 103);
            toggle.VerticalAlignment = VerticalAlignment.Top;
            group.Children.Add(toggle);
            var options = new WrapPanel();
            string pinned = MiniRowLabel(feed);
            var labels = new List<string> { "" };
            foreach (var row in feed.Rows) if (!labels.Contains(row.Label)) labels.Add(row.Label);
            if (!labels.Contains(pinned)) labels.Add(pinned);
            foreach (var candidate in labels)
            {
                string label = candidate;
                bool missing = label.Length != 0 && !Array.Exists(feed.Rows, r => r.Label == label);
                string name = label.Length == 0 ? "自动" : label.Replace("Codex  ", "").Replace("  ", " ")
                    .Replace("Claude / GPT","Claude/GPT").Replace(" 小时","h").Replace("Claude/GPT 每周","Claude/GPT 周");
                double width = label.Length == 0 ? 46 : feed.Codex ? 73 : 90;
                bool selected = pinned == label && MiniChecked(index);
                var button = MiniChoice(name, width, selected, () => SetMiniRow(feed,label));
                if (selected && !feed.Codex) button.Background = (Brush)window.Resources["Task"];
                button.ToolTip = label.Length == 0 ? "自动选择第一项可用额度" : label + (missing ? " · 当前暂无读数" : "");
                button.Content = TextCell(name, button.Foreground, name.Length > 11 ? 11 : 12, width-5, false);
                System.Windows.Automation.AutomationProperties.SetName(button, MiniLabels[index] + " " + name);
                ((TextBlock)button.Content).TextAlignment = TextAlignment.Center;
                options.Children.Add(button);
            }
            if (labels.Count == 1) options.Children.Add(TextCell(feed.Busy ? "正在获取可选额度…" : "暂无可选额度",
                (Brush)window.Resources["Subtle"], 12, Double.NaN, false));
            group.Children.Add(options);
            rows.Children.Add(group);
        }
    }
}
