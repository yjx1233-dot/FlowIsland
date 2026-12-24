using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Island
{
    // Launched only by a registered Native Messaging client. No listener, disk
    // queue or browser profile access. Windows supplies the binary stdin pipe.
    internal static class NativeHost
    {
        private const string Origin = "chrome-extension://oonbkkhoilgajenobkleepnakhclonlg/";

        private static int Main(string[] args)
        {
            if (args.Length == 0 || args[0] != Origin) return 1;
            try
            {
                using (var input = new BinaryReader(Console.OpenStandardInput()))
                {
                    var serializer = new JavaScriptSerializer { MaxJsonLength = DownloadChannel.MaxBytes, RecursionLimit = 3 };
                    while (true)
                    {
                        int length = input.ReadInt32();
                        if (length < 1 || length > DownloadChannel.MaxBytes) return 2;
                        byte[] bytes = input.ReadBytes(length);
                        if (bytes.Length != length) return 2;
                        string json = new UTF8Encoding(false, true).GetString(bytes);
                        var state = DownloadProgress.Parse(serializer.DeserializeObject(json) as object[]);
                        if (state == null) return 2;
                        try
                        {
                            using (var channel = new DownloadChannel(DownloadChannel.DefaultName, true))
                                channel.Publish(state, DateTime.UtcNow.Ticks);
                        }
                        catch (FileNotFoundException) { } // App closed or monitor disabled.
                        catch (WaitHandleCannotBeOpenedException) { }
                    }
                }
            }
            catch (EndOfStreamException) { return 0; }
            catch (Exception) { return 2; }
        }
    }
}
