using System;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Island
{
    internal static class QuotaJsonTests
    {
        static void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException("FAILED quota JSON " + name);
        }

        internal static void Run()
        {
            var now = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            Json result;
            Check(!CodexQuota.TryResponse(@"{""method"":""update""}", 2, out result) &&
                !CodexQuota.TryResponse(@"{""id"":""2""}", 2, out result) &&
                !CodexQuota.TryResponse(@"{""id"":1}", 2, out result), "skip unrelated responses");
            Check(CodexQuota.TryResponse(@"{""id"":2,""error"":{},""result"":{}}", 2, out result) &&
                result == null, "reject error response");
            Check(CodexQuota.TryResponse(@"{""id"":2,""result"":{""rateLimitsByLimitId"":{""codex"":{
                ""limitId"":""codex"",""primary"":{""usedPercent"":20.5,""windowDurationMins"":10080},
                ""secondary"":{""usedPercent"":0,""windowDurationMins"":300,""resetsAt"":1893459600}}}}}",
                2, out result), "numeric RPC id");
            var rows = CodexQuota.Parse(result, now);
            Check(rows.Length == 2 && rows[0].Remaining(now) == 100 && rows[0].ResetUtc == now.AddHours(1) &&
                rows[1].Remaining(now) == 79.5, "typed Codex numbers and UTC reset");
            foreach (string invalid in new[] { "false", "null", "\"20\"", "-1", "101" })
            {
                var data = QuotaJson.Parse(@"{""rateLimits"":{""primary"":{""usedPercent"":" + invalid + "}}}");
                Check(CodexQuota.Parse(data, now).Length == 0, "invalid usedPercent");
            }
            foreach (var malformed in new[] { null, "", "{", "[]", "{}", @"{""status"":""SUCCESS""}" })
                Check(AntigravityQuota.Parse(malformed, now).Length == 0, "malformed AG result");
            var ag = AntigravityQuota.Parse(@"{""status"":""SUCCESS"",""command"":{""data"":{""groups"":[
                null, {""name"":""Gemini Models"",""buckets"":[false, {}, {""window"":""5h"",""remaining_fraction"":true},
                {""window"":""weekly"",""remaining_fraction"":0.25,""reset_time"":""2030-01-01T09:00:00+08:00""},
                {""window"":""5h"",""remaining_fraction"":1,""reset_time"":null}]}]}}}", now);
            Check(ag.Length == 2 && ag[0].Remaining(now) == 100 && !ag[0].ResetUtc.HasValue &&
                ag[1].Remaining(now) == 25 && ag[1].ResetUtc == now.AddHours(1), "AG mixed buckets and reset");
            Console.WriteLine("PASS native quota JSON, RPC filtering, values and malformed responses");
        }
    }
}
