using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Island
{
    internal sealed class QuotaRow
    {
        public readonly string Label, Source;
        public readonly DateTime? ResetUtc;
        public readonly DateTime ObservedUtc;
        public readonly bool Snapshot;
        readonly double? value;

        public QuotaRow(string label, double? remainingPercent, DateTime? resetUtc, DateTime observedUtc, string source,
            bool snapshot = false)
        {
            Label = label;
            value = remainingPercent;
            ResetUtc = resetUtc;
            ObservedUtc = observedUtc;
            Source = source;
            Snapshot = snapshot;
        }

        public double? Remaining(DateTime nowUtc)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || value < 0 || value > 100 ||
                ObservedUtc > nowUtc.AddMinutes(5) || ObservedUtc < nowUtc.AddHours(-24) ||
                (Snapshot && ObservedUtc <= nowUtc.AddMinutes(-10)) || ResetUtc <= nowUtc)
                return null;
            return value;
        }

        public string Percent(DateTime now)
        {
            double? remaining = Remaining(now);
            if (!remaining.HasValue) return "—";
            if (remaining > 0 && remaining < 1) return "<1%";
            return remaining.Value.ToString("0", CultureInfo.InvariantCulture) + "%";
        }
    }

    internal static class AntigravityQuota
    {
        internal static QuotaResult Query(Process cli)
        {
            cli.StandardInput.Close();
            var output = cli.StandardOutput.ReadToEndAsync();
            if (!cli.WaitForExit(25000) || !output.Wait(1500)) return new QuotaResult(QuotaIssue.Timeout);
            var text = output.Result;
            if (cli.ExitCode != 0) return new QuotaResult(QuotaErrors.Classify(text, QuotaIssue.Failed));
            var rows = Parse(text, DateTime.UtcNow);
            if (rows.Length != 0) return new QuotaResult(rows);
            var data = QuotaJson.Parse(text);
            return new QuotaResult(QuotaErrors.Classify(text, data == null ? QuotaIssue.Unsupported :
                (QuotaJson.Field(data, "status") as string == "SUCCESS" ? QuotaIssue.NoQuota : QuotaIssue.Failed)));
        }

        // Only consume typed quota buckets, never the model-turn token counters.
        internal static QuotaRow[] Parse(string json, DateTime observed)
        {
            var data = QuotaJson.Parse(json);
            if (QuotaJson.Field(data, "status") as string != "SUCCESS") return new QuotaRow[0];
            var command = QuotaJson.Field(data, "command") as Json;
            var payload = QuotaJson.Field(command, "data") as Json;
            var rows = new List<QuotaRow>();
            foreach (var group in QuotaJson.Objects(payload, "groups"))
            {
                string name = QuotaJson.Field(group, "name") as string;
                if (String.IsNullOrWhiteSpace(name)) continue;
                if (name == "Gemini Models") name = "Gemini";
                if (name == "Claude and GPT models") name = "Claude / GPT";
                var groupRows = new List<QuotaRow>();
                foreach (var bucket in QuotaJson.Objects(group, "buckets"))
                {
                    object fraction;
                    if (!bucket.TryGetValue("remaining_fraction", out fraction) || fraction == null || fraction is bool) continue;
                    double value;
                    if (fraction is double) value = (double)fraction;
                    else if (!double.TryParse(fraction as string, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out value)) continue;
                    if (double.IsNaN(value) || value < 0 || value > 1) continue;
                    string period = QuotaJson.Field(bucket, "window") as string;
                    if (String.IsNullOrWhiteSpace(period)) continue;
                    DateTime? reset = null;
                    object time;
                    DateTime parsed;
                    if (bucket.TryGetValue("reset_time", out time) && time != null)
                    {
                        if (!DateTime.TryParse(time as string, CultureInfo.InvariantCulture,
                            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsed)) continue;
                        reset = parsed;
                    }
                    string label = name + "  " + (period == "weekly" ? "每周" : period == "5h" ? "5 小时" : period);
                    var row = new QuotaRow(label, value * 100, reset, observed, "agy usage");
                    if (period == "5h") groupRows.Insert(0, row);
                    else groupRows.Add(row);
                }
                if (name == "Gemini") rows.InsertRange(0, groupRows);
                else rows.AddRange(groupRows);
            }
            return rows.ToArray();
        }
    }
}
