using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Island
{
    internal static class CodexQuota
    {
        const int TimeoutMs = 15000;
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        internal static QuotaResult Query(Process cli)
        {
            // The default transport is stdio, including versions predating --stdio.
            var timer = Stopwatch.StartNew();
            cli.StandardInput.WriteLine(@"{""id"":1,""method"":""initialize"",""params"":{""clientInfo"":{""name"":""flow_island"",""version"":""1.0""}}}");
            QuotaIssue issue;
            if (Response(cli, timer, 1, out issue) == null) return new QuotaResult(issue);
            cli.StandardInput.WriteLine(@"{""method"":""initialized"",""params"":{}}");
            cli.StandardInput.WriteLine(@"{""id"":2,""method"":""account/rateLimits/read"",""params"":{}}");
            Json result = Response(cli, timer, 2, out issue);
            if (result == null) return new QuotaResult(issue);
            return new QuotaResult(Parse(result, DateTime.UtcNow));
        }

        static Json Response(Process cli, Stopwatch timer, int id, out QuotaIssue issue)
        {
            while (timer.ElapsedMilliseconds < TimeoutMs)
            {
                var line = cli.StandardOutput.ReadLineAsync();
                if (!line.Wait(Math.Max(0, TimeoutMs - (int)timer.ElapsedMilliseconds))) break;
                if (line.Result == null) { issue = QuotaIssue.Failed; return null; }
                Json result;
                if (TryResponse(line.Result, id, out result))
                {
                    issue = result == null ? QuotaErrors.Classify(line.Result, QuotaIssue.Failed) : QuotaIssue.None;
                    return result;
                }
            }
            issue = QuotaIssue.Timeout;
            return null;
        }

        // Windows.Data.Json represents every JSON number, including an RPC id, as double.
        internal static bool TryResponse(string line, int id, out Json result)
        {
            var message = QuotaJson.Parse(line);
            result = null;
            double actualId;
            if (!Number(QuotaJson.Field(message, "id"), out actualId) || actualId != id) return false;
            if (QuotaJson.Field(message, "error") == null) result = QuotaJson.Field(message, "result") as Json;
            return true;
        }

        static bool Number(object field, out double value)
        {
            value = 0;
            if (!(field is int || field is long || field is decimal || field is double)) return false;
            value = Convert.ToDouble(field, CultureInfo.InvariantCulture);
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }

        internal static QuotaRow[] Parse(Json result, DateTime observed)
        {
            var buckets = QuotaJson.Field(result, "rateLimitsByLimitId") as Json;
            var limits = QuotaJson.Field(buckets, "codex") as Json ?? QuotaJson.Field(result, "rateLimits") as Json;
            var rows = new List<QuotaRow>();
            object id = QuotaJson.Field(limits, "limitId");
            if (id != null && !Object.Equals(id, "codex")) return new QuotaRow[0];
            foreach (string key in new[] { "primary", "secondary" })
            {
                var window = QuotaJson.Field(limits, key) as Json;
                double used;
                if (!Number(QuotaJson.Field(window, "usedPercent"), out used) || used < 0 || used > 100) continue;
                DateTime? reset = null;
                object timestamp = QuotaJson.Field(window, "resetsAt");
                if (timestamp != null)
                {
                    double seconds;
                    if (!Number(timestamp, out seconds) || seconds < 0 || seconds > 253402300799) continue;
                    reset = Epoch.AddSeconds(seconds);
                    if (reset <= observed) continue;
                }

                // A weekly-only plan can return its weekly allowance in primary.
                string label = key == "primary" ? "主额度" : "次额度";
                double minutes;
                if (Number(QuotaJson.Field(window, "windowDurationMins"), out minutes) && minutes > 0)
                {
                    if (minutes == 10080) label = "每周";
                    else if (minutes % 60 == 0) label = (minutes / 60) + " 小时";
                    else label = minutes + " 分钟";
                }
                var row = new QuotaRow("Codex  " + label, 100 - used, reset, observed, "codex app-server");
                if (minutes == 300) rows.Insert(0, row);
                else rows.Add(row);
            }
            return rows.ToArray();
        }
    }
}
