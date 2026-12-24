using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Island
{
    internal static class CodexDiscovery
    {
        const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
        const int InsufficientBuffer = 122;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetPackagesByPackageFamily(string family, ref int count,
            [Out] IntPtr[] names, ref int size, IntPtr buffer);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetPackagePathByFullName(string name, ref int size, StringBuilder path);

        // Ask Windows for this user's installation, including Store updates on
        // other drives. Never enumerate the protected WindowsApps directory.
        internal static IEnumerable<string> StoreFiles()
        {
            int count = 0, size = 0;
            if (GetPackagesByPackageFamily(Family, ref count, null, ref size, IntPtr.Zero) != InsufficientBuffer ||
                count < 1 || count > 1024 || size < 1 || size > 1048576) yield break;
            var names = new IntPtr[count];
            IntPtr buffer = Marshal.AllocHGlobal(size * sizeof(char));
            try
            {
                if (GetPackagesByPackageFamily(Family, ref count, names, ref size, buffer) != 0) yield break;
                for (int i = 0; i < count; i++)
                {
                    string name = Marshal.PtrToStringUni(names[i]);
                    int length = 0;
                    if (GetPackagePathByFullName(name, ref length, null) != InsufficientBuffer ||
                        length < 1 || length > 32768) continue;
                    var root = new StringBuilder(length);
                    if (GetPackagePathByFullName(name, ref length, root) == 0)
                        yield return Path.Combine(root.ToString(), @"app\resources\codex.exe");
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string Programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        static IEnumerable<string> InstallRoots()
        {
            foreach (string dir in new[] { Path.Combine(Local, "Programs"), Programs })
            {
                yield return Path.Combine(dir, @"OpenAI\Codex");
                yield return Path.Combine(dir, "Codex");
            }
        }

        internal static IEnumerable<string> DesktopFiles()
        {
            foreach (var file in StoreFiles()) yield return file;
            foreach (string root in InstallRoots())
            {
                yield return Path.Combine(root, @"resources\codex.exe");
                yield return Path.Combine(root, @"app\resources\codex.exe");
            }
            // Custom install path. Accept only an app's bundled executable,
            // never a process just because its name happens to be Codex.
            var running = Process.GetProcessesByName("Codex");
            try
            {
                foreach (var process in running)
                {
                    string dir;
                    try { dir = Path.GetDirectoryName(process.MainModule.FileName); }
                    catch (System.ComponentModel.Win32Exception) { continue; }
                    catch (InvalidOperationException) { continue; }
                    if (String.Equals(Path.GetFileName(dir), "resources", StringComparison.OrdinalIgnoreCase))
                        dir = Path.GetDirectoryName(dir);
                    if (File.Exists(Path.Combine(dir, @"resources\app.asar")))
                        yield return Path.Combine(dir, @"resources\codex.exe");
                }
            }
            finally { foreach (var process in running) process.Dispose(); }
        }

        internal static IEnumerable<string> InstalledFiles()
        {
            foreach (string root in InstallRoots()) yield return Path.Combine(root, @"bin\codex.exe");
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.Combine(home, @".local\bin\codex.exe");
            yield return Path.Combine(home, @".cargo\bin\codex.exe");
            yield return Path.Combine(Local, @"Microsoft\WinGet\Links\codex.exe");
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (var prefix in new[] { Path.Combine(roaming, "npm"), Path.Combine(Programs, "nodejs") })
                foreach (var file in NpmFiles(Path.Combine(prefix, @"node_modules\@openai"))) yield return file;
        }

        // npm can install the optional Windows package nested or hoisted.
        // Older versions included vendor directly in the codex package.
        static IEnumerable<string> NpmFiles(string scope)
        {
            foreach (string arch in new[] { "x64", "arm64" })
            {
                string package = "codex-win32-" + arch;
                string target = (arch == "x64" ? "x86_64" : "aarch64") + "-pc-windows-msvc";
                foreach (string sub in new[] { @"codex\node_modules\@openai\" + package, package, "codex" })
                    foreach (string folder in new[] { "bin", "codex" })
                        yield return Path.Combine(scope, sub, "vendor", target, folder, "codex.exe");
            }
        }

        // Windows does not distinguish the GUI's Codex.exe from codex.exe by
        // case. Follow known layout only, without evaluating a user's scripts.
        internal static IEnumerable<string> FromPath(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) yield break;
            path = path.Trim().Trim('"').Replace('/', '\\');
            if (path.Length < 4 || !Char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOf(':', 2) >= 0) yield break;
            string dir = Path.GetDirectoryName(path);
            string name = Path.GetFileName(path).ToLowerInvariant();
            if (name == "codex.exe")
            {
                if (dir.EndsWith(@"\Microsoft\WindowsApps", StringComparison.OrdinalIgnoreCase)) yield break;
                string embedded = Path.Combine(dir, @"resources\codex.exe");
                if (File.Exists(embedded) || File.Exists(Path.Combine(dir, @"resources\app.asar")))
                    yield return embedded;
                else if (!File.Exists(path) || IsConsole(path)) yield return path;
            }
            else if (name == "codex.cmd" || name == "codex.ps1" || name == "codex")
            {
                string sibling = Path.Combine(dir, "codex.exe");
                if (File.Exists(sibling) && IsConsole(sibling)) yield return sibling;
                string modules = dir.EndsWith(@"\node_modules\.bin", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetDirectoryName(dir) : Path.Combine(dir, "node_modules");
                foreach (var file in NpmFiles(Path.Combine(modules, "@openai"))) yield return file;
            }
        }

        // Check PE headers without launching the file. The Subsystem field is
        // at the same offset within both PE32 and PE32+ optional headers.
        internal static bool IsConsole(string path)
        {
            try
            {
                using (var reader = new BinaryReader(File.Open(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete)))
                {
                    var file = reader.BaseStream;
                    if (reader.ReadUInt16() != 0x5A4D) return false;
                    file.Position = 60;
                    long pe = reader.ReadUInt32();
                    if (pe < 64 || pe + 94 > file.Length) return false;
                    file.Position = pe;
                    if (reader.ReadUInt32() != 0x4550) return false;
                    file.Position = pe + 20;
                    if (reader.ReadUInt16() < 70 || (reader.ReadUInt16() & 0x2000) != 0) return false;
                    ushort magic = reader.ReadUInt16();
                    if (magic != 0x10b && magic != 0x20b) return false;
                    file.Position = pe + 24 + 68;
                    return reader.ReadUInt16() == 3;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }
    }
}
