using System;
using System.IO;
using System.Threading;

namespace Island
{
    internal static class ComponentInstallerTests
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("FAILED component installer " + name);
        }

        static void Reject<T>(Action action, string name) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException("FAILED component installer accepted " + name);
        }

        static void InFolder(Action<string> test)
        {
            string folder = Path.Combine(Path.GetTempPath(), "FlowIsland.Install." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try { test(folder); }
            finally
            {
                foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
                Directory.Delete(folder);
            }
        }

        static void Transfer(Stream input, Stream output, long size)
        {
            int previous = -1;
            ComponentInstaller.CopyPayload(input, output, size, CancellationToken.None, value =>
            {
                Check(value > previous && value <= 100, "monotonic progress");
                previous = value;
            });
            Check(previous == 100 && output.Length == size, "complete transfer");
        }

        internal static void Run()
        {
            var data = new byte[300001];
            data[0] = 12;
            data[data.Length - 1] = 34;
            using (var input = new MemoryStream(data))
            using (var output = new MemoryStream())
            {
                Transfer(input, output, data.Length);
                Check(output.GetBuffer()[0] == 12 && output.GetBuffer()[data.Length - 1] == 34, "byte order");
            }
            foreach (int length in new[] { 0, 1, data.Length - 1, data.Length + 1 })
            using (var input = new MemoryStream(new byte[length]))
            using (var output = new MemoryStream())
            {
                Reject<InvalidDataException>(() => Transfer(input, output, data.Length), "invalid stream length");
                Check(output.Length <= data.Length, "bounded output");
            }
            Console.WriteLine("PASS component transfer, progress, empty, short, truncated and oversized streams");

            InFolder(folder =>
            {
                string exe = Path.Combine(folder, "Core Temp.exe");
                var none = CancellationToken.None;
                Reject<InvalidDataException>(() => ComponentInstaller.Install(true, exe, none,
                    stream => stream.SetLength(ComponentInstaller.CoreSize)), "incorrect hash at expected length");
                Check(Directory.GetFiles(folder).Length == 0, "cleanup after hash error");
                Reject<InvalidDataException>(() => ComponentInstaller.Install(false, exe, none,
                    stream => stream.WriteByte(1)), "truncated CLI");
                Reject<IOException>(() => ComponentInstaller.Install(true, exe, none, stream =>
                {
                    stream.WriteByte(1);
                    throw new IOException("simulated interruption");
                }), "interrupted transfer");
                Check(Directory.GetFiles(folder).Length == 0, "cleanup after broken transfer");
                using (var cancel = new CancellationTokenSource())
                using (var input = new MemoryStream(data))
                {
                    Reject<OperationCanceledException>(() => ComponentInstaller.Install(true, exe, cancel.Token,
                        output => ComponentInstaller.CopyPayload(input, output, input.Length, cancel.Token,
                            value => cancel.Cancel())), "cancel during transfer");
                    Check(input.Position > 0 && input.Position < input.Length, "early termination");
                    Reject<OperationCanceledException>(() => ComponentInstaller.Install(false, exe, cancel.Token,
                        stream => Check(false, "transfer after prior cancellation")), "cancel before start");
                }
                using (var cancel = new CancellationTokenSource())
                    Reject<OperationCanceledException>(() => ComponentInstaller.Install(true, exe, cancel.Token,
                        stream => cancel.Cancel()), "cancel before verification");
                Check(Directory.GetFiles(folder).Length == 0, "cleanup after cancellation");
                File.WriteAllText(exe, "preserve me");
                Reject<InvalidDataException>(() => ComponentInstaller.Install(true, exe, none,
                    stream => Check(false, "replaced existing file")), "unverified existing program");
                Check(File.ReadAllText(exe) == "preserve me" && Directory.GetFiles(folder).Length == 1,
                    "preserve original on failure");
            });
            Console.WriteLine("PASS component rejection, cancellation, staging cleanup and existing file protection");
        }

        // Optional: copy the already installed CLI into an isolated FlowIsland
        // profile and exercise the same verified path as a new installation.
        internal static void ManagedCli(string binary)
        {
            var exe = ComponentInstaller.AgyExe;
            var home = Preferences.Home;
            if (Directory.Exists(home)) throw new InvalidOperationException("Expected a fresh test profile");
            try
            {
                ComponentInstaller.Install(false, exe, CancellationToken.None, output =>
                {
                    using (var input = File.OpenRead(binary)) Transfer(input, output, ComponentInstaller.AgySize);
                });
                bool desktop;
                var list = QuotaSources.Discover(false, "", out desktop);
                Check(list.Count > 0 && list[0].Path == exe, "managed CLI discovery");
                list.RemoveAll(t => t.Path != exe);
                var result = QuotaSources.ReadAvailable(false, "", false, list);
                Check(result.Issue == QuotaIssue.None && !result.Snapshot && result.File == exe &&
                    result.Rows.Length > 0, "managed CLI account quota: " + result.Issue);
                Console.WriteLine("PASS managed CLI, silent account access, {0} quota entries", result.Rows.Length);
            }
            finally
            {
                if (File.Exists(exe)) File.Delete(exe);
                foreach (var dir in new[] { Path.GetDirectoryName(exe), Path.Combine(home, "Tools"), home })
                    if (Directory.Exists(dir)) Directory.Delete(dir);
            }
        }

        // Opt-in HTTPS smoke. Check the entire small archive and stop the CLI
        // transfer after the first chunk. Neither binary is ever launched.
        internal static void Network()
        {
            InFolder(folder =>
            {
                string exe = Path.Combine(folder, "Core Temp.exe");
                var token = CancellationToken.None;
                ComponentInstaller.Install(true, exe, token,
                    stream => ComponentInstaller.Fetch(true, stream, token, n => { }));
                Check(File.Exists(exe), "core HTTPS download");
                Console.WriteLine("PASS live Core Temp HTTPS download, ZIP and executable hashes");
            });
            InFolder(folder =>
            {
                using (var cancel = new CancellationTokenSource())
                {
                    string exe = Path.Combine(folder, "agy.exe");
                    try
                    {
                        ComponentInstaller.Install(false, exe, cancel.Token,
                            stream => ComponentInstaller.Fetch(false, stream, cancel.Token, n => cancel.Cancel()));
                    }
                    catch (OperationCanceledException) { }
                    Check(cancel.IsCancellationRequested && Directory.GetFiles(folder).Length == 0,
                        "CLI HTTPS download cancelled");
                    Console.WriteLine("PASS live Google HTTPS binary headers, stream start and cancellation cleanup");
                }
            });
        }

        // Opt-in full-size test using local files only. Never starts either tool.
        internal static void Live(string coreZip, string agyBinary)
        {
            foreach (bool cpu in new[] { true, false })
            {
                InFolder(folder =>
                {
                    string exe = Path.Combine(folder, cpu ? "Core Temp.exe" : "agy.exe");
                    int downloads = 0;
                    Action<Stream> transfer = output =>
                    {
                        ++downloads;
                        using (var input = File.OpenRead(cpu ? coreZip : agyBinary))
                            Transfer(input, output, cpu ? ComponentInstaller.CoreSize : ComponentInstaller.AgySize);
                    };
                    ComponentInstaller.Install(cpu, exe, CancellationToken.None, transfer);
                    Check(File.Exists(exe) && downloads == 1, "published program");
                    if (cpu)
                    {
                        foreach (string name in new[] { "License.txt", "Readme.txt", "Changes.txt" })
                            Check(new FileInfo(Path.Combine(folder, name)).Length > 0, "missing " + name);
                        CoreTempConfig.Apply(folder);
                        string ini = File.ReadAllText(Path.Combine(folder, "CoreTemp.ini"));
                        Check(ini.Contains("Sensor_Core #0=d8ff,0,0;") && ini.Contains("Sensor_Core #255=d8ff,0,0;") &&
                            ini.Contains("Sensor_Highest temperature=d8ff,0,0;") && ini.Contains("Minimized=1;"),
                            "single tray icon configuration");
                    }
                    ComponentInstaller.Install(cpu, exe, CancellationToken.None, transfer);
                    using (var installed = File.OpenRead(exe))
                        ComponentInstaller.Verify(installed, cpu, false);
                    Check(downloads == 1 && Directory.GetFiles(folder).Length == (cpu ? 5 : 1),
                        "verified re-use, allowlisted files and cleanup");
                });
                Console.WriteLine("PASS isolated install, hash and repeat without download: " +
                    (cpu ? "Core Temp with license and single tray icon settings" : "Antigravity CLI"));
            }
        }
    }
}
