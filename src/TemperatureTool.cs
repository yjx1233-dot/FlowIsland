using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace Island
{
    internal static class TemperatureTool
    {
        static readonly string Exe = ComponentInstaller.CoreExe;
        internal static bool Available { get { return File.Exists(Exe); } }
        internal static bool Running
        {
            get
            {
                var found = Process.GetProcessesByName("Core Temp");
                foreach (var process in found) process.Dispose();
                return found.Length > 0;
            }
        }

        // Called only on an explicit button click. Keep the verified file open
        // while Windows displays the normal elevation prompt for Core Temp.
        internal static string Start()
        {
            try
            {
                using (var file = File.Open(Exe, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    ComponentInstaller.Verify(file, true, false);
                    if (Running) return "Core Temp 已运行，请先退出原实例再开启测温。";
                    CoreTempConfig.Apply(Path.GetDirectoryName(Exe));
                    var start = new ProcessStartInfo(Exe)
                    {
                        WorkingDirectory = Path.GetDirectoryName(Exe),
                        WindowStyle = ProcessWindowStyle.Minimized,
                        UseShellExecute = true, Verb = "runas"
                    };
                    using (Process.Start(start)) { }
                }
                return null;
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                return e.NativeErrorCode == 1223 ? "已取消授权。点击开启测温可重试。" : "Core Temp 启动失败，请检查系统权限。";
            }
            catch (InvalidDataException) { return "Core Temp 文件校验不符，已阻止启动。"; }
            catch (IOException) { return "无法读取 Core Temp，请检查便携版文件。"; }
            catch (UnauthorizedAccessException) { return "没有权限打开 Core Temp。"; }
            catch (CryptographicException) { return "Core Temp 文件校验失败。"; }
        }
    }
}
