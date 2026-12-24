using System;

namespace Island
{
    internal static class UsageCardTests
    {
        static void Check(bool ok, string test)
        {
            if (!ok) throw new InvalidOperationException("FAILED desktop usage " + test);
        }

        internal static void Run()
        {
            var now = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            const string weekly = "Weekly Limit Remaining", five = "Five Hour Limit Remaining";
            const string gemini = "Gemini Models", claude = "Claude and GPT models";
            const string hint = "You have used some of your 5-hour limit, it will fully refresh in 2 hours, 41 minutes.";
            var rows = UsageCards.Parse(new[] {
                "Usage", "Context", "60%", gemini, weekly, "100%", five, hint, "92%", claude, weekly,
                "You have used some of your weekly limit, it will fully refresh in 7 hours, 20 minutes.",
                "50%", five, "100%", "Overages", "80%"
            }, now);
            Check(rows.Length == 4 &&
                rows[0].Label == "Gemini  5 小时" && rows[0].Remaining(now) == 92 &&
                rows[1].Label == "Gemini  每周" && rows[1].Remaining(now) == 100 &&
                rows[2].Label == "Claude / GPT  5 小时" && rows[2].Remaining(now) == 100 &&
                rows[3].Label == "Claude / GPT  每周" && rows[3].Remaining(now) == 50, "2.43 card order");
            foreach (var row in rows)
                Check(row.Source == "Antigravity · 桌面用量页" && !row.ResetUtc.HasValue &&
                    row.ObservedUtc == now, "source without inferred reset");
            rows = UsageCards.Parse(new[] {
                "Claude 和 GPT 模型", "每周剩余限额", "0%", " Gemini 模型 ", "每周剩余额度", "32.5％",
                "5 小时剩余额度", "您已使用部分 5 小时额度，系统将在 2 小时 41 分钟后完全刷新。", " 63 % ",
                "Gemini 模型", "5 小时剩余额度", "63%"
            }, now);
            Check(rows.Length == 3 && rows[0].Remaining(now) == 63 &&
                rows[1].Remaining(now) == 32.5 && rows[2].Remaining(now) == 0, "Chinese, duplicate, zero");
            Check(UsageCards.Parse(null, now).Length == 0, "missing page");
            foreach (var labels in new[] {
                new[] {weekly, "13%"}, new[] {gemini, "13%"}, new[] {gemini, "Weekly Limit Used", "92%"},
                new[] {"Other Gemini Models", weekly, "12%"}, new[] {gemini, "Other models", weekly, "12%"},
                new[] {gemini, weekly, "Context usage", "81%"}, new[] {gemini, weekly, hint, "63%"},
                new[] {gemini, weekly, claude, "100%"}, new[] {"Gemini 模型", "每周已用额度", "20%"},
                new[] {"Gemini 模型", "本周剩余配额", "上下文", "71%"}
            })
                Check(UsageCards.Parse(labels, now).Length == 0, "reject unrelated fields");
            foreach (var bad in new[] {null, "", "101%", "100.01%", "-1%", "<1%", "1e1%", "20", "65% used", "20% 30%"})
                Check(UsageCards.Parse(new[] {gemini, five, bad}, now).Length == 0, "reject malformed percentage");
            Console.WriteLine("PASS desktop quota cards, localization, sorting and unrelated percentages");
        }
    }
}
