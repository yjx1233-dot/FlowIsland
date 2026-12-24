using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Island
{
    internal static class DownloadProgressTests
    {
        private static void Check(bool ok, string test)
        {
            if (!ok) throw new Exception("FAILED download progress " + test);
        }

        private static void Until(Downloads d, Func<bool> condition, string test)
        {
            var sw = Stopwatch.StartNew();
            do
            {
                d.Refresh();
                if (condition()) return;
                Thread.Sleep(25);
            } while (sw.ElapsedMilliseconds < 3000);
            Check(false, test);
        }

        internal static void Run()
        {
            Check(DownloadProgress.Percent(0, 90, false) == 0, "empty");
            Check(DownloadProgress.Percent(1, 3, false) == 33, "floor");
            Check(DownloadProgress.Percent(100, 100, false) == 99, "pending finalization");
            Check(DownloadProgress.Percent(2, 1, false) == -1, "inconsistent");
            Check(DownloadProgress.Percent(1, 0, false) == -1, "unknown");
            Check(DownloadProgress.Percent(1, -1, true) == 100, "confirmed complete");
            Check(DownloadProgress.Parse("b","C:/private",1,2,1,"active") == null, "path");
            Check(DownloadProgress.Parse("b","x",-1,2,1,"active") == null, "negative");
            Check(DownloadProgress.Parse("b","x",4,2,1,"active").Total == -1, "invalid total");

            string key = "IslandTest-" + Guid.NewGuid().ToString("N");
            string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), key)).FullName;
            string partial = Path.Combine(folder, "sample.txt.crdownload");
            try
            {
                File.WriteAllBytes(partial, new byte[12]);
                using (var d = new Downloads(folder, key))
                {
                    Until(d, () => d.Bytes == 12 && d.Percent == -1 && d.TotalBytes == -1, "disk");
                    using (var sender = new DownloadChannel(key, true))
                    {
                        Action<DownloadProgress> send = s => sender.Publish(s, DateTime.UtcNow.Ticks);
                        send(DownloadProgress.Parse("b-1","sample.txt",40,200,2,"active"));
                        Until(d, () => d.Name == "sample.txt" && d.Bytes == 40 && d.TotalBytes == 200
                            && d.Percent == 20 && d.Count == 2 && !d.Completed, "no double count");
                        send(DownloadProgress.Parse("b-1","sample.txt",120,200,2,"active"));
                        Until(d, () => d.Percent == 60 && d.BytesPerSecond > 0, "speed");
                        send(DownloadProgress.Parse("b-2","another.txt",150,-1,1,"active"));
                        Until(d, () => d.Bytes == 150 && d.Percent == -1 && d.BytesPerSecond == 0, "new ID");
                        send(DownloadProgress.Parse("b-2","another.txt",150,-1,0,"cancel"));
                        Until(d, () => d.Bytes == 12 && d.Percent == -1 && !d.Completed, "cancel");
                        File.Delete(partial);
                        send(DownloadProgress.Parse("b-1","sample.txt",200,200,0,"complete"));
                        Until(d, () => d.Completed && d.Percent == 100 && d.Bytes == 200, "completion");
                        sender.Publish(DownloadProgress.Parse("a","stale",1,2,1,"active"),
                            DateTime.UtcNow.AddSeconds(-6).Ticks);
                        Until(d, () => d.Name == "" && !d.Completed && d.Percent == -1, "expiry");
                    }
                }
            }
            finally { File.Delete(partial); Directory.Delete(folder); }
            Console.WriteLine("PASS browser byte totals, speed, isolation, expiry and disk fallback");
        }
    }
}
