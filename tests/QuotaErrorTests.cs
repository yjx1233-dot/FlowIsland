using System;

namespace Island
{
    internal static class QuotaErrorTests
    {
        static void Check(QuotaIssue expected, params string[] messages)
        {
            for (int i = 0; i < messages.Length; ++i)
            {
                if (QuotaErrors.Classify(messages[i], QuotaIssue.Failed) != expected)
                    throw new InvalidOperationException("FAILED quota diagnostic " + expected + " case " + i);
            }
        }

        internal static void Run()
        {
            Check(QuotaIssue.Login, "401", "HTTP/2 401", "unexpected status 401 Unauthorized",
                @"{""id"":2,""error"":{""code"":401}}", "UNAUTHENTICATED", "not logged in",
                "invalid_grant", "session has expired", "请重新登录", "登录已过期");
            Check(QuotaIssue.Denied, "Access is denied", "PERMISSION_DENIED", "status_code = 403", "权限不足");
            Check(QuotaIssue.Network, "network error", "failed to connect", "ECONNREFUSED", "HTTP 502",
                "please log in again: error sending request", "网络连接失败");
            Check(QuotaIssue.Timeout, "DEADLINE_EXCEEDED", "TLS handshake timeout", "HTTP Error 504", "查询超时");
            Check(QuotaIssue.Unsupported, @"{""error"":{""code"":-32601}}", "Method not found",
                "error: unexpected argument '--stdio' found", "unknown flag: --json", "unknown option --json",
                "rate limits are only available for ChatGPT accounts", "rate limits unavailable for api_key mode");
            Check(QuotaIssue.NoQuota, "No quota data", "no quota buckets", "未返回额度");
            Check(QuotaIssue.Failed, null, "", "request id 401", "connecting to localhost:504",
                @"{""id"":401,""status"":""ERROR""}", "status 4010", "code 50401", "unknown error");
            if (QuotaErrors.Classify("unrecognized response", QuotaIssue.NoQuota) != QuotaIssue.NoQuota)
                throw new InvalidOperationException("FAILED provider-specific fallback");
            foreach (QuotaIssue issue in Enum.GetValues(typeof(QuotaIssue)))
                foreach (bool codex in new[] { true, false })
                    if (String.IsNullOrWhiteSpace(QuotaErrors.Hint(issue, codex)))
                        throw new InvalidOperationException("FAILED missing quota hint " + issue);
            Console.WriteLine("PASS quota errors, login, network, CLI compatibility, safe fallback and hints");
        }
    }
}
