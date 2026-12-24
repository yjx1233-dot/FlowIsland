using System;

namespace Island
{
    internal static class QuotaTests
    {
        private static readonly DateTime Now = new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        private static void Check(string name, QuotaRow row, double? expected)
        {
            double? actual = row.Remaining(Now);
            if (actual != expected)
                throw new InvalidOperationException(String.Format(
                    "FAILED quota {0}: expected {1}, got {2}", name,
                    expected.HasValue ? expected.Value.ToString("R") : "null",
                    actual.HasValue ? actual.Value.ToString("R") : "null"));
        }

        internal static void Run()
        {
            DateTime observed = Now.AddMinutes(-10);
            DateTime reset = Now.AddHours(1);
            DateTime oldest = Now.AddHours(-24);
            DateTime latest = Now.AddMinutes(5);

            Check("missing", new QuotaRow("5h", null, reset, observed, "test"), null);
            Check("negative", new QuotaRow("5h", -0.01, reset, observed, "test"), null);
            Check("above 100", new QuotaRow("5h", 100.01, reset, observed, "test"), null);
            Check("NaN", new QuotaRow("5h", double.NaN, reset, observed, "test"), null);
            Check("empty quota", new QuotaRow("5h", 0, reset, observed, "test"), 0);
            Check("full quota", new QuotaRow("7d", 100, reset, observed, "test"), 100);
            Check("fraction", new QuotaRow("7d", 23.75, reset, observed, "test"), 23.75);
            Check("unknown reset", new QuotaRow("7d", 42, null, observed, "test"), 42);

            Check("before reset", new QuotaRow("5h", 12, Now.AddTicks(1), observed, "test"), 12);
            Check("at reset", new QuotaRow("5h", 12, Now, observed, "test"), null);
            Check("after reset", new QuotaRow("5h", 12, Now.AddTicks(-1), observed, "test"), null);
            Check("24h old", new QuotaRow("7d", 38, reset, oldest, "test"), 38);
            Check("stale", new QuotaRow("7d", 38, reset, oldest.AddTicks(-1), "test"), null);
            Check("stale without reset", new QuotaRow("7d", 38, null, oldest.AddTicks(-1), "test"), null);
            Check("5m ahead", new QuotaRow("5h", 93, reset, latest, "test"), 93);
            Check("too far ahead", new QuotaRow("5h", 93, reset, latest.AddTicks(1), "test"), null);

            Console.WriteLine("PASS quota percentages, reset and observation times");
        }
    }
}
