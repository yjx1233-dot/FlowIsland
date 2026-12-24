using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Island
{
    internal sealed partial class Host
    {
        int stripMask;
        double combinedWidth;
        readonly TextBlock[] miniFields = new TextBlock[MiniLabels.Length];

        // Keep the reading visible even if a provider returns an unusually long model name.
        static void SetMiniQuota(TextBlock field, string full, double width)
        {
            if ((string)field.ToolTip == full) return;
            field.ToolTip = full;
            int split = full.LastIndexOf(' ');
            if (split < 0) { field.Text = full; return; }
            var measure = new TextBlock { FontFamily = field.FontFamily, FontSize = field.FontSize,
                FontWeight = field.FontWeight, Text = full };
            TextOptions.SetTextFormattingMode(measure, TextFormattingMode.Display);
            var bounds = new Size(Double.PositiveInfinity, Double.PositiveInfinity);
            measure.Measure(bounds);
            if (measure.DesiredSize.Width <= width - 2) { field.Text = full; return; }
            string suffix = "…" + full.Substring(split);
            int lo = 0, hi = Math.Min(32, split);
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                measure.Text = full.Substring(0, mid) + suffix;
                measure.Measure(bounds);
                if (measure.DesiredSize.Width <= width - 2) lo = mid;
                else hi = mid - 1;
            }
            if (lo > 0 && Char.IsHighSurrogate(full[lo-1])) --lo;
            field.Text = full.Substring(0, lo) + suffix;
        }

        static string MiniUsage(string name, double? usage, double? temp, bool brief)
        {
            string percent = usage.HasValue ? usage.Value.ToString(brief ? "0" : "0.#") + "%" : "—";
            return name + (brief ? " " : "  ") + percent +
                (!brief && temp.HasValue ? "  ·  " + Degrees(temp) : "");
        }

        string MiniReading(int bit, bool brief)
        {
            if (bit == RamBit)
            {
                var reading = new SystemReading();
                SystemMonitor.ReadMemory(reading);
                if (!reading.MemoryUsedBytes.HasValue || !(reading.MemoryTotalBytes > 0)) return "内存  —";
                double usage = 100.0 * reading.MemoryUsedBytes.Value / reading.MemoryTotalBytes.Value;
                return MiniUsage("内存", usage, null, brief) +
                    (brief ? "" : "  ·  " + MemorySize(reading.MemoryUsedBytes.Value));
            }
            var sample = hardware.Latest;
            if (sample == null) return (bit == CpuBit ? "CPU" : "GPU") + (brief ? " …" : "  读取中…");
            if (bit == CpuBit) return MiniUsage("CPU", sample.System.CpuUsage, sample.System.CpuTemperature, brief);
            if (sample.Cards.Length == 0) return brief ? "GPU —" : "GPU  暂无读数";
            var card = sample.Cards[gpuIndex < sample.Cards.Length ? gpuIndex : 0];
            return MiniUsage("GPU", card.Usage, card.Temperature, brief);
        }

        // Reserve the same space for changing numbers so CPU updates never move the island.
        static int FieldWidth(int bit, int count)
        {
            if (bit == MusicBit) return count == 2 ? 146 : count == 3 ? 124 : count == 4 ? 110 : 94;
            if (bit == ClockBit) return count == 5 ? 39 : 47;
            if (bit == CodexBit) return count == 5 ? 86 : 110;
            if (bit == AgyBit) return count == 5 ? 96 : 126;
            return count == 2 ? 160 : count == 3 ? 86 : count == 4 ? 76 : 65;
        }

        void BuildMiniStrip(int mask)
        {
            var strip = Find<StackPanel>("CombinedMini");
            strip.Children.Clear();
            Array.Clear(miniFields, 0, miniFields.Length);
            int count = MiniCount(mask);
            bool dense = count == 5;
            int gap = dense ? 4 : count == 4 ? 6 : 9;
            int available = 450 - 22 - (count - 1) * (2 * gap + 1);
            int total = 0;
            foreach (int index in MiniOrder)
                if ((mask & (1 << index)) != 0) total += FieldWidth(1 << index, count);
            combinedWidth = Math.Min(total, available) + (count - 1) * (2 * gap + 1) + 22;
            foreach (int index in MiniOrder)
            {
                int bit = 1 << index;
                if ((mask & bit) == 0) continue;
                if (strip.Children.Count != 0) strip.Children.Add(new Border {
                    Width = 1, Height = 14, Background = Ink("#45FFFFFF"), Margin = new Thickness(gap,0,gap,0)
                });
                int width = FieldWidth(bit, count);
                if (bit == MusicBit) width -= Math.Max(0, total - available);
                var text = TextCell("", Brushes.White, dense ? 12 : 13, width, true);
                text.TextAlignment = TextAlignment.Center;
                if (bit == CodexBit || bit == CpuBit) text.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                else if (bit == AgyBit || bit == RamBit) text.SetResourceReference(TextBlock.ForegroundProperty, "Task");
                else if (bit == GpuBit) text.Foreground = Ink("#A6DFFF");
                strip.Children.Add(text);
                miniFields[index] = text;
            }
            stripMask = mask;
        }

        double DrawCombinedMini(int mask, bool paged)
        {
            if (mask != stripMask) BuildMiniStrip(mask);
            bool brief = MiniCount(mask) > 2;
            var now = DateTime.UtcNow;
            foreach (int index in MiniOrder)
            {
                var field = miniFields[index];
                if (field == null) continue;
                int bit = 1 << index;
                string text;
                if (bit == MusicBit)
                    text = "♪ " + (HasMusic ? title : prefs.Music ? "暂无播放" : "媒体已关闭");
                else if (bit == ClockBit) text = DateTime.Now.ToString("HH:mm");
                else if ((bit & QuotaBits) != 0)
                {
                    SetMiniQuota(field, Compact(bit == CodexBit ? codex : agy, now, true), field.Width);
                    continue;
                }
                else text = MiniReading(bit, brief);
                if (field.Text == text) continue;
                field.Text = text;
                field.ToolTip = text;
            }
            ShowPart("MiniPage", paged);
            if (paged) Label("MiniPage", miniView == 0 ? "1/2" : "2/2");
            return combinedWidth + (paged ? 30 : 0);
        }
    }
}
