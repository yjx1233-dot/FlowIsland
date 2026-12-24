using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace Island
{
    // Pinned Windows x64 releases. Never run a downloaded shell script.
    internal static class ComponentInstaller
    {
        internal const string CoreUrl = "https://www.alcpu.com/CoreTemp/CoreTemp64.zip";
        const string CoreZipHash = "407A5DFFBCAF43098200B7F6AE7875974CB7F1891B535837055DE09A1F3D154F";
        const string CoreHash = "51CC7C7B5A81B062824BE30EB5877601A7E1D9E7E8E7DB9851D8C7291797F187";
        // SHA-512 from Google's Windows amd64 release manifest, version 1.6.3.
        internal const string AgyUrl = "https://storage.googleapis.com/antigravity-public/antigravity-cli/" +
            "1.6.3-6436761342181376/windows-x64/cli_windows_x64.exe";
        const string AgyHash = "B9948976BC16B9AFD21D15C049C57402741EABF16510ED892760C706E2474D82" +
            "004BDF1F72A9ADF730B9ACE56E01FFFD60005A4F11E00F691210C0D87D1B06F8";
        internal const int CoreSize = 809107, AgySize = 333421112;
        internal static readonly string AgyExe = Path.Combine(Preferences.Home, "Tools", "Antigravity", "agy.exe");
        internal static readonly string CoreExe = Path.Combine(Preferences.Home, "Tools", "CoreTemp", "Core Temp.exe");
        static readonly object verificationGate = new object();
        static DateTime checkedWriteTime;

        // An existing file in the managed directory must also match the release.
        // Avoid hashing 318 MiB on every automatic quota refresh.
        internal static bool ValidManagedCli()
        {
            lock (verificationGate)
            {
                try
                {
                    var file = new FileInfo(AgyExe);
                    if (!file.Exists || file.Length != AgySize) return false;
                    if (file.LastWriteTimeUtc == checkedWriteTime && checkedWriteTime != DateTime.MinValue) return true;
                    using (var input = File.OpenRead(AgyExe)) Verify(input, false, false);
                    checkedWriteTime = file.LastWriteTimeUtc;
                    return true;
                }
                catch (InvalidDataException) { return false; }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        internal static void Verify(Stream input, bool cpu, bool archive)
        {
            long length = cpu ? (archive ? CoreSize : 1980432) : AgySize;
            string expected = cpu ? (archive ? CoreZipHash : CoreHash) : AgyHash;
            if (input.Length != length) throw new InvalidDataException();
            input.Position = 0;
            using (HashAlgorithm hash = cpu ? (HashAlgorithm)SHA256.Create() : SHA512.Create())
                if (BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "") != expected)
                    throw new InvalidDataException();
            input.Position = 0;
        }

        internal static void CopyPayload(Stream source, Stream target, long size,
            CancellationToken token, Action<int> report)
        {
            var block = new byte[131072];
            long total = 0;
            int previous = -1;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = source.Read(block, 0, block.Length);
                if (count == 0) break;
                total += count;
                if (total > size) throw new InvalidDataException();
                target.Write(block, 0, count);
                int percent = (int)(total * 100 / size);
                if (previous != percent) { previous = percent; report(percent); }
            }
            if (total != size) throw new InvalidDataException();
        }

        internal static void Fetch(bool cpu, Stream output, CancellationToken token, Action<int> report)
        {
            long size = cpu ? CoreSize : AgySize;
            if (ServicePointManager.SecurityProtocol != SecurityProtocolType.SystemDefault)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(cpu ? CoreUrl : AgyUrl);
            request.AllowAutoRedirect = false;
            request.UserAgent = "FlowIsland/1.0 (Windows x64)";
            request.Timeout = 90000;
            request.ReadWriteTimeout = 45000;
            using (token.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK ||
                    (response.ContentLength >= 0 && response.ContentLength != size)) throw new InvalidDataException();
                using (var input = response.GetResponseStream())
                    CopyPayload(input, output, size, token, report);
            }
        }

        // Only known files from the verified archive, never paths supplied by a ZIP.
        static void ExtractCore(Stream zipFile, string folder, string program)
        {
            using (var zip = new ZipArchive(zipFile, ZipArchiveMode.Read, true))
            {
                foreach (var name in new[] { "Core Temp.exe", "License.txt", "Readme.txt", "Changes.txt" })
                {
                    var entry = zip.GetEntry(name);
                    if (entry == null || entry.Length > 2000000) throw new InvalidDataException();
                    bool executable = name == "Core Temp.exe";
                    string file = executable ? program : Path.Combine(folder, name);
                    if (!executable && File.Exists(file)) continue;
                    using (var src = entry.Open())
                    using (var dest = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    {
                        src.CopyTo(dest);
                        if (executable) Verify(dest, true, false);
                    }
                }
            }
        }

        internal static void Install(bool cpu, CancellationToken token, Action<int> report)
        {
            Install(cpu, cpu ? CoreExe : AgyExe, token, output => Fetch(cpu, output, token, report));
        }

        // Transfer, validation and atomic publication are shared with the offline
        // tests. A failed or cancelled download can never become a runnable tool.
        internal static void Install(bool cpu, string exe, CancellationToken token, Action<Stream> transfer)
        {
            token.ThrowIfCancellationRequested();
            string folder = Path.GetDirectoryName(exe);
            Directory.CreateDirectory(folder);
            if (File.Exists(exe))
            {
                using (var installed = File.OpenRead(exe)) Verify(installed, cpu, false);
                return;
            }
            string payload = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
            string program = cpu ? payload + ".bin" : payload;
            try
            {
                using (var temp = new FileStream(payload, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    transfer(temp);
                    token.ThrowIfCancellationRequested();
                    Verify(temp, cpu, cpu);
                    if (cpu) ExtractCore(temp, folder, program);
                }
                token.ThrowIfCancellationRequested();
                File.Move(program, exe);
            }
            finally
            {
                if (File.Exists(payload)) File.Delete(payload);
                if (cpu && File.Exists(program)) File.Delete(program);
            }
        }
    }
}
