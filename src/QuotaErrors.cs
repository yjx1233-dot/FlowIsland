using System;
using System.Text.RegularExpressions;

namespace Island
{
    internal enum QuotaIssue
    {
        None, Missing, DesktopOnly, BadPath, Login, Network, Timeout, Unsupported, NoQuota, Denied, Failed
    }

    internal static class QuotaErrors
    {
        static bool Has(string text, params string[] terms)
        {
            foreach (string term in terms)
                if (text.IndexOf(term, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // Match a status or error code, not an unrelated request ID, port or timestamp.
        static bool Status(string text, string code)
        {
            return Regex.IsMatch(text,
                @"(?:^|\b(?:http(?:/\d(?:\.\d)?| error)?|status(?:code| code)?|code)[""']?\s*(?:[:=]\s*)?[""']?)" +
                "(?:" + code + @")\b");
        }

        // Only the enum crosses the boundary to the UI. A provider's error can
        // include file names, account details or the URL of a login request.
        internal static QuotaIssue Classify(string message, QuotaIssue fallback)
        {
            if (String.IsNullOrWhiteSpace(message)) return fallback;
            string text = message.Trim().ToLowerInvariant().Replace('_', ' ');
            if (Status(text, "401") || Has(text, "unauthenticated", "unauthorized", "invalid grant",
                "invalid token", "token expired", "token has expired", "refresh token revoked",
                "登录过期", "登录已过期", "登录失效", "登录已失效"))
                return QuotaIssue.Login;
            if (Status(text, "403") || Has(text, "access denied", "access is denied", "forbidden",
                "permission denied", "eacces", "拒绝访问", "权限不足", "无权访问"))
                return QuotaIssue.Denied;
            if (Status(text, "408|504") || Has(text, "timeout", "timed out", "etimedout", "deadline exceeded", "超时"))
                return QuotaIssue.Timeout;
            if (Status(text, "502|503") || Has(text, "network error", "network is unreachable", "network request failed",
                "connection refused", "connection reset", "failed to connect", "error sending request",
                "failed to fetch", "dns error", "no such host", "tls handshake", "certificate verify failed",
                "econnrefused", "econnreset", "enotfound", "eai again", "网络错误", "网络连接失败", "无法连接"))
                return QuotaIssue.Network;
            if (Status(text, "-32601") || Has(text, "method not found", "unknown method",
                "unknown option", "unknown command", "unknown flag", "unknown subcommand",
                "invalid subcommand", "unexpected argument", "unrecognized option", "unrecognized command",
                "unrecognized subcommand", "unrecognized argument", "no such command",
                "unsupported", "not supported", "only available for chatgpt", "不支持", "未知命令") ||
                (Has(text, "api key", "apikey", "api-key") && Has(text, "rate limit", "quota", "额度")))
                return QuotaIssue.Unsupported;
            if (Has(text, "not authenticated", "not logged in", "not signed in", "logged out",
                "authentication required", "authentication is required", "login required", "login expired", "auth required",
                "session expired", "session has expired", "please log in", "please login", "please sign in",
                "run codex login", "run agy auth login", "run agy login", "requires chatgpt authentication", "未登录", "请登录",
                "重新登录", "需要登录"))
                return QuotaIssue.Login;
            if (Has(text, "no quota data", "no quota information", "no quota buckets", "no quotas found",
                "no rate limit data", "no rate limits found", "未返回额度", "无额度数据", "暂无额度"))
                return QuotaIssue.NoQuota;
            return fallback;
        }

        internal static string Hint(QuotaIssue issue, bool codex)
        {
            string file = codex ? "codex.exe" : "agy.exe";
            switch (issue)
            {
                case QuotaIssue.None: return "查询正常";
                case QuotaIssue.Missing: return "未找到 " + file + "，请安装或指定路径";
                case QuotaIssue.DesktopOnly: return codex ? "已找到桌面版，请更新客户端或指定 codex.exe"
                    : "打开 Antigravity「设置 → 用量」后刷新，或指定 agy.exe";
                case QuotaIssue.BadPath: return "指定路径不可用，请重新选择 " + file;
                case QuotaIssue.Login: return "登录验证失败，请重新登录后刷新";
                case QuotaIssue.Network: return "无法连接额度服务，请检查网络或代理";
                case QuotaIssue.Timeout: return "查询超时，请检查网络后重试";
                case QuotaIssue.Unsupported: return codex
                    ? "当前方式不支持查询，请用 ChatGPT 账号登录或更新工具"
                    : "当前方式不支持查询，请检查登录方式或更新工具";
                case QuotaIssue.NoQuota: return "未返回有效额度，请确认账号和额度周期";
                case QuotaIssue.Denied: return "访问被拒绝，请检查程序或账号权限";
                default: return "额度查询失败，请检查工具路径后重试";
            }
        }
    }
}
