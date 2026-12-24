using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Island
{
    // Only accept adjacent labels from a recognized model card. A percentage
    // on its own could just as easily be a context or credit usage indicator.
    internal static class UsageCards
    {
        const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Gemini = new Regex(@"^Gemini(?:\s+Models|\s*模型)$", Options);
        static readonly Regex Claude = new Regex(
            @"^Claude(?:\s+(?:and|&)\s+GPT\s+models|\s*(?:和|与|及|、|/)\s*GPT\s*模型)$", Options);
        static readonly Regex Period = new Regex(
            @"^(?:(?<period>weekly|(?:five|5)[ -]hour) limit remaining" +
            @"|(?<period>每周|本周|周|[5五]\s*小时)(?:剩余(?:额度|限额|配额)|(?:额度|限额|配额)剩余)" +
            @"|剩余(?<period>每周|本周|周|[5五]\s*小时)(?:额度|限额|配额))\s*[:：]?$", Options);
        static readonly Regex Refresh = new Regex(
            @"^(?:You have used some of your (?<period>weekly|5-hour) limit, it will fully refresh in " +
            @"[0-9]+ (?:days?|hours?|minutes?|seconds?)(?:(?:, | and )[0-9]+ (?:days?|hours?|minutes?|seconds?))*\." +
            @"|[你您]?已使用了?部分\s*(?<period>每周|本周|周|[5五]\s*小时)\s*(?:额度|限额|配额)[，,]\s*" +
            @"(?:系统)?将在[0-9\s天小时分钟秒、，,]+后(?:完全|全部)(?:刷新|恢复|重置)。?)$", Options);
        static readonly Regex Percentage = new Regex(@"^([0-9]{1,3}(?:\.[0-9]{1,4})?)\s*[%％]$");

        static int Cycle(Match match)
        {
            string name = match.Groups["period"].Value;
            return name.Contains("周") || name.Equals("weekly", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        internal static QuotaRow[] Parse(IEnumerable<string> labels, DateTime observed)
        {
            if (labels == null) return new QuotaRow[0];
            // Fixed presentation order even when the page shows weekly first.
            var slots = new QuotaRow[4];
            int group = -1, cycle = -1;
            bool hint = false;
            foreach (var label in labels)
            {
                if (String.IsNullOrWhiteSpace(label)) continue;
                if (label.Length > 256) { group = cycle = -1; continue; }
                string text = label.Trim();
                if (Gemini.IsMatch(text)) { group = 0; cycle = -1; continue; }
                if (Claude.IsMatch(text)) { group = 2; cycle = -1; continue; }
                if (group < 0) continue;
                var header = Period.Match(text);
                if (header.Success)
                {
                    cycle = Cycle(header);
                    hint = false;
                    continue;
                }
                if (cycle >= 0)
                {
                    // A human-readable countdown is approximate, never a reset timestamp.
                    var refresh = Refresh.Match(text);
                    if (!hint && refresh.Success && Cycle(refresh) == cycle)
                    {
                        hint = true;
                        continue;
                    }
                    var value = Percentage.Match(text);
                    if (value.Success)
                    {
                        double percent = double.Parse(value.Groups[1].Value, CultureInfo.InvariantCulture);
                        if (percent <= 100 && slots[group + cycle] == null)
                        {
                            string name = (group == 0 ? "Gemini" : "Claude / GPT") +
                                (cycle == 0 ? "  5 小时" : "  每周");
                            slots[group + cycle] = new QuotaRow(name, percent, null, observed,
                                "Antigravity · 桌面用量页", true);
                        }
                        cycle = -1;
                        continue;
                    }
                }
                // An unrecognized title or extra label terminates this card.
                group = cycle = -1;
            }
            return Array.FindAll(slots, row => row != null);
        }
    }
}
