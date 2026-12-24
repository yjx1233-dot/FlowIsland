using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Island
{
    internal sealed class QuotaResult
    {
        public QuotaRow[] Rows = new QuotaRow[0];
        public QuotaIssue Issue;
        public string Origin = "", File = "";
        public bool Snapshot;

        internal QuotaResult(QuotaIssue issue) { Issue = issue; }
        internal QuotaResult(QuotaRow[] rows)
        {
            Rows = rows;
            Issue = rows.Length == 0 ? QuotaIssue.NoQuota : QuotaIssue.None;
        }
    }

    internal sealed class QuotaTool
    {
        internal readonly string Path, Origin;
        internal QuotaTool(string path, string origin) { Path = path; Origin = origin; }
    }

    internal static class QuotaSources
    {
        internal const string Desktop = "桌面版内置", Installed = "安装目录", Manual = "手动指定";
        internal const string Usage = "桌面用量页";
        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        static bool Absolute(string path)
        {
            return path.Length >= 3 && Char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\' &&
                path.IndexOfAny(Path.GetInvalidPathChars()) < 0 && path.IndexOf(':', 2) < 0;
        }

        internal static IEnumerable<string> AgyFiles(string path)
        {
            string name = Path.GetFileName(path).ToLowerInvariant();
            string dir = Path.GetDirectoryName(path);
            if (name == "agy.exe") yield return path;
            else if (name == "agy.cmd" || name == "agy.ps1" || name == "agy" || name == "antigravity.exe")
            {
                yield return Path.Combine(dir, "agy.exe");
                yield return Path.Combine(dir, @"bin\agy.exe");
                yield return Path.Combine(dir, @"resources\bin\agy.exe");
            }
        }

        static IEnumerable<string> AgyInstallations()
        {
            yield return ComponentInstaller.AgyExe;
            yield return Path.Combine(Local, @"agy\bin\agy.exe");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".local\bin\agy.exe");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"agy\bin\agy.exe");
        }

        static List<string> AgyDesktops()
        {
            var files = new List<string> {
                Path.Combine(Local, @"Programs\Antigravity\Antigravity.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Antigravity\Antigravity.exe")
            };
            foreach (var root in new[]{ Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (var apps = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (apps == null) continue;
                        foreach (var key in apps.GetSubKeyNames())
                        using (var app = apps.OpenSubKey(key))
                        {
                            if (app == null) continue;
                            string name = app.GetValue("DisplayName") as string ?? "";
                            if (!name.StartsWith("Antigravity", StringComparison.OrdinalIgnoreCase)) continue;
                            string icon = (app.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim().Trim('"');
                            if (Absolute(icon) && Path.GetFileName(icon).Equals("Antigravity.exe", StringComparison.OrdinalIgnoreCase))
                                files.Add(icon);
                        }
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
                catch (IOException) { }
            }
            return files;
        }

        static void Add(List<QuotaTool> tools, HashSet<string> seen, IEnumerable<string> files, string origin)
        {
            foreach (string file in files)
            {
                if (!Absolute(file) || !seen.Add(file) || !File.Exists(file)) continue;
                if (!CodexDiscovery.IsConsole(file)) continue;
                if (String.Equals(file, ComponentInstaller.AgyExe, StringComparison.OrdinalIgnoreCase) &&
                    !ComponentInstaller.ValidManagedCli()) continue;
                tools.Add(new QuotaTool(file, origin));
            }
        }

        static void ResolveFile(List<QuotaTool> tools, HashSet<string> seen, bool codex, string path, string origin)
        {
            if (!Absolute(path) || !File.Exists(path)) return;
            Add(tools, seen, codex ? CodexDiscovery.FromPath(path) : AgyFiles(path), origin);
        }

        internal static List<QuotaTool> Discover(bool codex, string manual, out bool desktop)
        {
            desktop = false;
            var tools = new List<QuotaTool>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!String.IsNullOrEmpty(manual))
            {
                ResolveFile(tools, seen, codex, manual, Manual);
                return tools;
            }
            if (codex)
            {
                foreach (string file in CodexDiscovery.DesktopFiles())
                {
                    if (File.Exists(file) || File.Exists(Path.Combine(Path.GetDirectoryName(file), "app.asar"))) desktop = true;
                    Add(tools, seen, new[]{file}, Desktop);
                }
                Add(tools, seen, CodexDiscovery.InstalledFiles(), Installed);
            }
            else
            {
                Add(tools, seen, AgyInstallations(), Installed);
                if (tools.Count == 0)
                    foreach (string file in AgyDesktops())
                    {
                        if (!File.Exists(file)) continue;
                        desktop = true;
                        ResolveFile(tools, seen, false, file, Desktop);
                    }
            }
            foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                string dir = entry.Trim().Trim('"').Replace('/', '\\');
                if (!Absolute(dir)) continue;
                foreach (string ext in new[]{ ".exe", ".cmd", ".ps1", "" })
                {
                    string file = Path.Combine(dir, (codex ? "codex" : "agy") + ext);
                    ResolveFile(tools, seen, codex, file, ext == ".exe" ? "PATH" : "命令入口");
                }
            }
            return tools;
        }

        internal static QuotaResult Read(bool codex, string manual, CancellationToken token = default(CancellationToken))
        {
            token.ThrowIfCancellationRequested();
            bool desktop;
            var tools = Discover(codex, manual, out desktop);
            return ReadAvailable(codex, manual, desktop, tools, token);
        }

        internal static QuotaResult ReadAvailable(bool codex, string manual, bool desktop, List<QuotaTool> tools,
            CancellationToken token = default(CancellationToken))
        {
            bool automatic = String.IsNullOrEmpty(manual);
            if (!automatic && tools.Count == 0)
                return new QuotaResult(QuotaIssue.BadPath) { Origin = Manual, File = manual };
            var result = TryTools(tools, tool =>
            {
                token.ThrowIfCancellationRequested();
                return Query(codex, tool.Path);
            });
            if (result != null && result.Issue == QuotaIssue.None) return result;
            if (!codex && automatic && (result == null || result.Issue == QuotaIssue.Unsupported ||
                result.Issue == QuotaIssue.Login || result.Issue == QuotaIssue.NoQuota))
            {
                token.ThrowIfCancellationRequested();
                var page = DesktopUsage.Read();
                if (page.Rows.Length != 0 || (result == null && page.Issue != QuotaIssue.Missing)) return page;
            }
            return result ?? new QuotaResult(desktop ? QuotaIssue.DesktopOnly : QuotaIssue.Missing);
        }

        internal static QuotaResult TryTools(IEnumerable<QuotaTool> tools, Func<QuotaTool, QuotaResult> query)
        {
            QuotaResult last = null;
            int attempts = 0;
            foreach (var tool in tools)
            {
                last = query(tool);
                last.File = tool.Path;
                last.Origin = tool.Origin;
                // Don't retry a transient network error or switch accounts after an auth failure.
                if (++attempts >= 3 || (last.Issue != QuotaIssue.Unsupported && last.Issue != QuotaIssue.Failed &&
                    last.Issue != QuotaIssue.Denied && last.Issue != QuotaIssue.BadPath)) break;
            }
            return last;
        }

        // Both clients own their sign-in and network calls. Never start a shell,
        // interpret scripts, or surface the contents of their diagnostic streams.
        static QuotaResult Query(bool codex, string file)
        {
            var info = new ProcessStartInfo(file, codex ? "app-server" : "usage --json") {
                WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            try
            {
                using (var process = new Process { StartInfo = info })
                {
                    var stderr = new TaskCompletionSource<QuotaIssue>();
                    QuotaIssue warning = QuotaIssue.Failed;
                    process.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data == null) stderr.TrySetResult(warning);
                        else if (e.Data.Length <= 8192)
                            warning = QuotaErrors.Classify(e.Data, warning);
                    };
                    process.Start();
                    process.BeginErrorReadLine();
                    QuotaResult result;
                    try
                    {
                        result = codex ? CodexQuota.Query(process) : AntigravityQuota.Query(process);
                    }
                    catch (IOException) { result = new QuotaResult(QuotaIssue.Failed); }
                    finally
                    {
                        try { process.StandardInput.Close(); } catch (IOException) { }
                        if (!process.WaitForExit(750)) process.Kill();
                    }
                    if (result.Issue == QuotaIssue.Failed && stderr.Task.Wait(300))
                        result.Issue = stderr.Task.Result;
                    return result;
                }
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                return new QuotaResult(e.NativeErrorCode == 5 ? QuotaIssue.Denied :
                    e.NativeErrorCode == 193 ? QuotaIssue.Unsupported : QuotaIssue.Failed);
            }
            catch (UnauthorizedAccessException) { return new QuotaResult(QuotaIssue.Denied); }
            catch (InvalidOperationException) { return new QuotaResult(QuotaIssue.Failed); }
            catch (IOException) { return new QuotaResult(QuotaIssue.Failed); }
        }
    }
}
