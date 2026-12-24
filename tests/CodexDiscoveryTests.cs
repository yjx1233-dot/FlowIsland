using System;
using System.Collections.Generic;
using System.IO;

namespace Island
{
    internal static class CodexDiscoveryTests
    {
        static void Require(bool condition, string description)
        {
            if (!condition) throw new Exception("Codex discovery: " + description);
        }

        static HashSet<string> Resolve(string path)
        {
            return new HashSet<string>(CodexDiscovery.FromPath(path), StringComparer.OrdinalIgnoreCase);
        }

        internal static void Run()
        {
            const string prefix = @"D:\Codex 兼容测试\npm\";
            const string scope = prefix + @"node_modules\@openai\";
            const string vendor = @"vendor\x86_64-pc-windows-msvc\";
            var npm = Resolve(prefix + "codex.cmd");
            Require(npm.SetEquals(Resolve(prefix + "codex.ps1")) &&
                npm.SetEquals(Resolve(prefix + @"node_modules\.bin\codex.cmd")), "shim locations");
            Require(npm.Contains(scope + @"codex\node_modules\@openai\codex-win32-x64\" + vendor + @"bin\codex.exe") &&
                npm.Contains(scope + @"codex-win32-x64\" + vendor + @"codex\codex.exe") &&
                npm.Contains(scope + @"codex\" + vendor + @"codex\codex.exe"), "native npm package layouts");
            foreach (string file in npm)
                Require(Path.GetFileName(file) == "codex.exe", "no shell or shim execution");
            foreach (string bad in new[] { null, "codex.exe", @"C:codex.cmd", @"\\server\share\codex.exe",
                @"D:\bin\other.cmd", @"D:\Microsoft\WindowsApps\codex.exe", @"C:\test\codex.exe:codex.exe" })
                Require(Resolve(bad).Count == 0, "skip unrelated or ambiguous input");
            Console.WriteLine("PASS Codex native npm discovery without executing script shims");

            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            Require(CodexDiscovery.IsConsole(Path.Combine(system, "cmd.exe")) &&
                !CodexDiscovery.IsConsole(Path.Combine(system, "user32.dll")) &&
                !CodexDiscovery.IsConsole(Path.Combine(system, "absent-codex-probe.exe")), "PE type checks");
            var desktop = new HashSet<string>(CodexDiscovery.DesktopFiles(), StringComparer.OrdinalIgnoreCase);
            foreach (string embedded in CodexDiscovery.StoreFiles())
            {
                if (!File.Exists(embedded)) continue;
                string app = Path.GetDirectoryName(Path.GetDirectoryName(embedded));
                string gui = Path.Combine(app, "Codex.exe");
                Require(desktop.Contains(embedded) && Resolve(gui).SetEquals(new[] { embedded }),
                    "Store GUI resolves to its embedded CLI");
            }
            Console.WriteLine("PASS Codex desktop package paths and executable type checks");
        }
    }
}
