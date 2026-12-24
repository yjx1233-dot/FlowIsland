using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Island
{
    internal static class DownloadTests
    {
        private static void Until(Downloads downloads, Func<bool> ready, string label)
        {
            var elapsed = Stopwatch.StartNew();
            do
            {
                downloads.Refresh();
                if (ready()) return;
                Thread.Sleep(30);
            } while (elapsed.ElapsedMilliseconds < 3000);
            throw new Exception("FAILED download " + label);
        }

        internal static void Run()
        {
            string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "Island-" + Guid.NewGuid().ToString("N"))).FullName;
            string old = Path.Combine(folder, "old.part");
            string chrome = Path.Combine(folder, "sample.bin.crdownload");
            string firefox = Path.Combine(folder, "cancel.zip.part");
            string placeholder = Path.Combine(folder, "cancel.zip");
            string final = Path.Combine(folder, "sample.bin");
            try
            {
                File.WriteAllBytes(old, new byte[2]);
                File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));
                File.WriteAllBytes(chrome, new byte[10]);
                using (var downloads = new Downloads(folder))
                {
                    Until(downloads, () => downloads.Name == "sample.bin" && downloads.Count == 1
                        && downloads.Bytes == 10 && !downloads.Completed, "initial and stale");
                    using (var stream = new FileStream(chrome, FileMode.Append, FileAccess.Write))
                        stream.WriteByte(1);
                    Until(downloads, () => downloads.Bytes == 11 && downloads.BytesPerSecond > 0,
                        "observed growth");
                    File.WriteAllBytes(placeholder, new byte[0]);
                    File.WriteAllBytes(firefox, new byte[3]);
                    Until(downloads, () => downloads.Count == 2, "parallel");
                    File.Delete(chrome);
                    Until(downloads, () => downloads.Name == "cancel.zip" && downloads.Count == 1,
                        "one cancelled");
                    File.Delete(firefox);
                    Until(downloads, () => downloads.Name == "" && downloads.Count == 0
                        && !downloads.Completed, "cancel with placeholder");
                    File.WriteAllBytes(chrome, new byte[23]);
                    Until(downloads, () => downloads.Bytes == 23 && !downloads.Completed, "restart");
                    File.Move(chrome, final);
                    Until(downloads, () => downloads.Completed && downloads.Name == "sample.bin"
                        && downloads.Count == 0 && downloads.Bytes == 23, "rename to final");
                }
                Console.WriteLine("PASS download activity, cancellation and completion");
            }
            finally
            {
                foreach (string path in new[] { old, chrome, firefox, placeholder, final })
                    File.Delete(path);
                Directory.Delete(folder);
            }
        }
    }
}
