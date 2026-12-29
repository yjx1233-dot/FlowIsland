using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Island
{
    internal class Tests
    {
        // Opt-in smoke test. No raw account data, paths or percentages in its output.
        static int CheckSources(bool desktopOnly)
        {
            int status = 0;
            foreach (bool codex in new[] {true, false})
            {
                bool desktop;
                var tools = QuotaSources.Discover(codex, "", out desktop);
                if (desktopOnly) tools.RemoveAll(t => t.Origin != QuotaSources.Desktop);
                var result = QuotaSources.ReadAvailable(codex, "", desktop, tools);
                Console.WriteLine("{0} {1}, rows {2}, source {3}", codex ? "Codex" : "AG",
                    result.Issue, result.Rows.Length, result.Origin);
                if (result.Issue != QuotaIssue.None || (desktopOnly && !codex && !result.Snapshot)) status = 1;
            }
            return status;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--sensor-worker") return SensorWorker.Serve();
            if (args.Length == 1 && args[0] == "--cpu-worker") return SensorWorker.Serve(true);
            if (args.Length == 2 && args[0] == "--check-managed-cli")
            {
                try { ComponentInstallerTests.ManagedCli(args[1]); return 0; }
                catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            }
            if (args.Length == 1 && args[0] == "--check-downloads")
            {
                try { ComponentInstallerTests.Network(); return 0; }
                catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            }
            if (args.Length == 3 && args[0] == "--component-files")
            {
                ComponentInstallerTests.Live(args[1], args[2]);
                return 0;
            }
            Program.ConfigureWindow(args);
            if (Array.IndexOf(args, "--check-sources") >= 0) return CheckSources(false);
            if (Array.IndexOf(args, "--desktop-only") >= 0) return CheckSources(true);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            try
            {
                using (var host = new Host())
                {
                    if (Array.IndexOf(args,"--perf") >= 0) host.Benchmark();
                    else if (Array.IndexOf(args,"--drag-test") >= 0) host.InteractiveDrag();
                    else if (Array.IndexOf(args,"--live-quota") >= 0) host.LiveQuotaSmoke();
                    else host.Smoke();
                }
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally
            {
                app.Shutdown();
                if (Directory.Exists(Preferences.Home))
                {
                    File.Delete(Path.Combine(Preferences.Home, "progress.txt"));
                    File.Delete(Path.Combine(Preferences.Home, "settings.xml"));
                    Directory.Delete(Preferences.Home);
                }
            }
        }
    }

    internal sealed partial class Host
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        // This checks the WPF layer. CheckBackdrop.ps1 also tests the final desktop composition.
        void CheckRegion()
        {
            var bitmap = new RenderTargetBitmap((int)window.Width,(int)window.Height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(window);
            Func<double,double,bool> contains = (x,y) =>
            {
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect((int)x,(int)y,1,1),pixel,4,0);
                return pixel[3] != 0;
            };
            var pos = shell.TranslatePoint(new Point(0,0),window);
            Check(contains(pos.X+shell.ActualWidth/2,pos.Y+shell.ActualHeight/2)
                && !contains(3,3) && !contains(pos.X+1,pos.Y+1)
                && !contains(pos.X+shell.ActualWidth/2,pos.Y+shell.ActualHeight+4), "shell clipped");
            if (satellite.IsVisible)
            {
                var p = satellite.TranslatePoint(new Point(0,0),window);
                Check(!contains(p.X-3,p.Y+20) && contains(p.X+20,p.Y+20), "separate ring and transparent gap");
            }
        }

        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("FAILED: " + name);
            Console.WriteLine("PASS " + name);
        }

        static void Capture(Window w, string name)
        {
            var frame = new DispatcherFrame();
            var end = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(470) };
            end.Tick += delegate { end.Stop(); frame.Continue = false; };
            end.Start();
            Dispatcher.PushFrame(frame);
            w.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)w.Width*2,(int)w.Height*2,192,192,PixelFormats.Pbgra32);
            bitmap.Render(w);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png")))
                png.Save(output);
        }

        void Click(string key)
        {
            Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        internal void LiveQuotaSmoke()
        {
            prefs.AvoidFullscreen = prefs.Music = false;
            OpenQuotas();
            var until = DateTime.UtcNow.AddSeconds(30);
            Check(Find<Grid>("QuotaPanel").IsVisible, "direct access to quotas");
            while ((codex.Busy || agy.Busy) && DateTime.UtcNow < until)
            {
                var frame = new DispatcherFrame();
                var step = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                step.Tick += delegate { step.Stop(); frame.Continue = false; };
                step.Start();
                Dispatcher.PushFrame(frame);
                Tick();
            }
            Capture(window, "quota");
            Navigate(PanelMode.Home);
            var waitHardware = DateTime.UtcNow.AddSeconds(6);
            while ((hardware.Latest == null || hardware.Latest.Number < 2) && DateTime.UtcNow < waitHardware) Pump(150);
            Tick();
            Capture(window, "overview");
            CheckRegion();
            Navigate(PanelMode.Quota);
            Click("QuotaFold");
            Capture(window, "quota-mini");
            Check(Find<StackPanel>("QuotaMini").IsVisible, "live summary");
            Toggle(PanelMode.Quota);
            Click("BackToMain");
            Check(panel == PanelMode.Home && Find<Border>("MusicTile").IsVisible, "quota returns to overview");
            Navigate(PanelMode.Quota);
            Check(Find<Grid>("QuotaPanel").IsVisible, "return to quota panel");
            foreach (QuotaFeed feed in new[]{codex, agy})
            {
                Check(feed.Rows.Length > 0 && !feed.Failed, "account buckets");
                foreach (var row in feed.Rows)
                {
                    Check(row.Remaining(DateTime.UtcNow).HasValue, row.Label + " " + row.Percent(DateTime.UtcNow)
                        + " " + (row.ResetUtc.HasValue ? row.ResetUtc.Value.ToLocalTime().ToString("MM/dd HH:mm") : "-"));
                }
            }
        }

        internal void Smoke()
        {
            // Ordinary desktop activity must not dismiss deterministic test panels.
            // The real hook is exercised separately by LiveOutside.ps1.
            outside.IgnoreDesktop = true;
            media.Updated -= OnMediaUpdated;
            DownloadTests.Run();
            DownloadProgressTests.Run();
            QueueTests.Run();
            DisplayTests.Run();
            SystemMonitorTests.Run();
            CoreTempTests.Run();
            CoreTempConfigTests.Run();
            ComponentInstallerTests.Run();
            GpuTests.Run();
            QuotaTests.Run();
            QuotaJsonTests.Run();
            QuotaErrorTests.Run();
            CodexDiscoveryTests.Run();
            UsageCardTests.Run();
            var now = DateTime.UtcNow;
            var buckets = AntigravityQuota.Parse(@"{""status"":""SUCCESS"",""command"":{""data"":{""groups"":[
                {""name"":""Gemini Models"",""buckets"":[{""window"":""weekly"",""remaining_fraction"":0.25},
                {""window"":""5h"",""remaining_fraction"":1},{""window"":""bad"",""remaining_fraction"":-1}]}]}}}", now);
            Check(buckets.Length == 2 && buckets[0].Percent(now) == "100%" && buckets[1].Percent(now) == "25%"
                && !buckets[0].ResetUtc.HasValue, "AG nested buckets, order, fraction, missing reset");
            var sample = QuotaJson.Parse(
                @"{""rateLimits"":{""primary"":{""windowDurationMins"":10080,""usedPercent"":35}}}");
            var limits = CodexQuota.Parse(sample, now);
            Check(limits.Length == 1 && limits[0].Label.Contains("每周") && limits[0].Percent(now) == "65%", "Codex weekly only, used to remaining");
            prefs.Quotas = false;
            prefs.MonitorDownloads = false;
            prefs.AvoidFullscreen = false;
            Switch(Scene.Idle);
            Capture(window,"idle");
            CheckRegion();
            Check(window.IsVisible && !satellite.IsVisible && shell.Width == 100, "idle");
            long flags = GetWindowLongPtr(new WindowInteropHelper(window).Handle,-20).ToInt64();
            Check((flags & 0x08000080) == 0x08000080, "no activation and tool window");
            CheckPetLayer();
            CheckPetAnimation();
            CommitGesture(new Vector(0,0),0);
            Capture(window,"clock");
            Check(panel == PanelMode.Home && Find<Border>("EmptyArt").IsVisible, "clock tap enters overview");
            Switch(Scene.Pair);
            Capture(window,"pair");
            CheckRegion();
            Capture(demoBar,"toolbar");
            Check(satellite.IsVisible && HasMusic && job.Percent > 0 && job.Percent < 100, "pair");
            CommitGesture(new Vector(1,40),2);
            Capture(window,"home-demo");
            CheckRegion();
            Check(DashboardOpen && panel == PanelMode.Home, "pull down");
            CommitGesture(new Vector(-45,4),1);
            Check(panel == PanelMode.Transfers, "left swipe downloads");
            CommitGesture(new Vector(35,35),LockAxis(new Vector(35,35)));
            Check(panel == PanelMode.Transfers, "diagonal ignored");
            Click("HomeNext");
            Check(panel == PanelMode.Messages, "page notifications");
            CommitGesture(new Vector(45,2),1);
            Check(panel == PanelMode.Transfers && notices == null, "right swipe and permissions untouched");
            CommitGesture(new Vector(0,-36),2);
            Check(panel == PanelMode.Mini,"swipe up");
            Toggle(PanelMode.Task);
            Capture(window,"task");
            Check(Find<Grid>("Meter").IsVisible && !Find<StackPanel>("Transport").IsVisible, "progress details");
            Click("Fold");
            CommitGesture(new Vector(0,0),0);
            Capture(window,"music");
            Check(Find<StackPanel>("Transport").IsVisible && panel == PanelMode.Home, "media tap enters overview");
            Click("Play");
            Check(!playing && !animateWave, "pause");
            Click("Next");
            Check(title == songs[1] && playing, "next");
            Click("Prev");
            Check(title == songs[0] && panel == PanelMode.Home && Find<Border>("HardwareTile").IsVisible, "previous in place");
            Switch(Scene.Fullscreen);
            Check(!window.IsVisible && demoBar.IsVisible, "simulated fullscreen");
            Switch(Scene.Live);
            Check(window.IsVisible && demoBar == null && track == 0, "live restored");
            title = "";
            prefs.Quotas = true;
            Render();
            Check(Find<StackPanel>("QuotaMini").IsVisible, "compact quota without polling accounts");
            CheckQuotaMini();
            CheckQuotaSelection();
            CheckQuotaSources();
            CommitGesture(new Vector(0,0),0);
            Check(panel == PanelMode.Home && Find<Button>("HomeDownloads").IsVisible, "quota tap enters overview");
            Navigate(PanelMode.Mini);
            string partial = Path.Combine(Preferences.Home, "example.zip.part");
            File.WriteAllBytes(partial, new byte[24]);
            try
            {
                using (downloads = new Downloads(Preferences.Home))
                {
                    for (int i = 0; !Downloading && i < 40; ++i)
                    {
                        downloads.Refresh();
                        Pump(40);
                    }
                    Render();
                    Check(Downloading && Find<TextBlock>("Summary").Text.Contains("example.zip"), "compact download");
                    CommitGesture(new Vector(0,0),0);
                    Check(panel == PanelMode.Home && Find<Button>("HomeDownloads").IsVisible,
                        "download tap enters overview");
                }
            }
            finally
            {
                downloads = null;
                File.Delete(partial);
            }
            prefs.Quotas = false;
            Click("TrySample");
            Click("Play");
            Check(localSample && paused && scene == Scene.Live && demoBar == null, "inline sample pause");
            Click("Next");
            Check(track == 1 && Find<TextBlock>("TrackName").Text == songs[1] && !paused, "sample next in place");
            Click("EndSample");
            Check(panel == PanelMode.Home && !localSample, "leave sample without navigation");
            Click("TrySample");
            title = "New Windows session";
            Render();
            Check(!localSample && Find<TextBlock>("TrackName").Text == title, "real session takes priority");
            CheckCloudMusic();
            media.Updated += OnMediaUpdated;
            Navigate(PanelMode.Mini);
            PublishNotice("Test","Private","Secret");
            Render();
            Check(Banner && noticeText == "" && Find<TextBlock>("PopupTitle").Text == "收到新通知" &&
                Find<TextBlock>("PopupText").Text == "正文已隐藏", "app only by default");
            preview = true;
            PublishNotice("Test","Private","Secret");
            Check(waiting.Count == 1 && noticeText == "", "private item remains until dismissed");
            Click("DismissPopup");
            Check(noticeText.Contains("Secret"), "opt-in body");
            Click("DismissPopup");
            Check(!Banner && panel == PanelMode.Mini, "dismiss popup");
            Switch(Scene.LongNotice);
            Capture(window,"notice-card");
            Check(Banner && Find<TextBlock>("PopupTitle").IsVisible, "notification sample");
            CommitGesture(new Vector(0,0),0);
            Check(panel == PanelMode.Messages, "expanded notification still opens its details");
            Switch(Scene.Burst);
            sampleStarted = DateTime.UtcNow.AddSeconds(-3);
            Tick();
            Check(noticeTitle.Contains("第一条") && waiting.Count == 1,"burst held");
            bannerUntil = DateTime.UtcNow.AddSeconds(-1);
            Tick();
            Check(noticeTitle.Contains("第二条") && Banner && waiting.Count == 0,"second toast after timeout");
            PublishNotice("Test","Third","Details");
            Navigate(PanelMode.Messages);
            Check(noticeTitle.Contains("第二条") && Find<Button>("NextNotice").IsVisible,"reading is not interrupted");
            Click("NextNotice");
            Check(noticeTitle == "Third" && !Banner, "manual next");
            Switch(Scene.Live);
            ClearNotice();
            preview = false;
            Navigate(PanelMode.Messages);
            Capture(window, "notifications");
            Check(notices == null, "no implicit consent");
            Navigate(PanelMode.Home);
            var end = DateTime.UtcNow.AddSeconds(7);
            while ((hardware.Latest == null || hardware.Latest.Number < 2) && DateTime.UtcNow < end) Pump(120);
            Tick();
            Check(Find<TextBlock>("OverviewCpuLoad").IsVisible && Find<TextBlock>("OverviewRamLoad").Text.Contains("%")
                && Find<TextBlock>("OverviewGpuName").IsVisible && !Find<Grid>("Activity").IsVisible, "overview hardware in place");
            Capture(window,"overview-hardware");
            var reader = hardware;
            Navigate(PanelMode.Hardware);
            Check(ReferenceEquals(reader,hardware), "shared hardware reader");
            Check(panel == PanelMode.Hardware && hardware.Latest != null && hardware.Latest.Number >= 2 &&
                Find<TextBlock>("RamLoad").Text.Contains("%") && Find<TextBlock>("CpuLoad").Text.Contains("%"), "live hardware sampling");
            Capture(window,"hardware");
            // Latest can advance on the worker while Capture renders the bitmap.
            // Wait for the dispatcher to publish at least that sample, then check
            // both fields against the very same snapshot the UI rendered.
            int submitted = hardware.Latest.Number;
            for (int i = 0; i < 40 && (drawn == null || drawn.Number < submitted); ++i) Pump(25);
            Check(drawn != null && drawn.Number >= submitted, "hardware sample delivered to UI");
            var latest = drawn.System;
            if (latest.TemperatureStatus == TemperatureSource.CoreTemp)
                Check(latest.CpuTemperature.HasValue &&
                    Find<TextBlock>("CpuTemp").Text == "最高核心温度  " + Degrees(latest.CpuTemperature) &&
                    Find<TextBlock>("OverviewCpuTemp").Text == Degrees(latest.CpuTemperature), "live Core Temp on both pages");
            DrawCpuTemperature(new SystemReading { TemperatureStatus = TemperatureSource.Missing },false);
            Check(Find<Button>("TempHelp").IsVisible && Find<TextBlock>("OverviewCpuTemp").Text == "未接温度源",
                "missing CPU source clears stale reading");
            Check(Find<Button>("StartTempDetail").IsVisible &&
                Find<Button>("StartTempOverview").Content.ToString() == "测温设置",
                "missing temperature source offers settings");
            var tools = Path.Combine(Preferences.Home, "Tools", "CoreTemp");
            var placeholder = Path.Combine(tools, "Core Temp.exe");
            Directory.CreateDirectory(tools);
            try
            {
                File.WriteAllText(placeholder, "not a program");
                DrawCpuTemperature(new SystemReading { TemperatureStatus = TemperatureSource.Missing },false);
                Check(Find<Button>("StartTempDetail").IsVisible &&
                    Find<Button>("StartTempOverview").Visibility == Visibility.Visible &&
                    TemperatureTool.Start() != null, "both temperature shortcuts, unverified file blocked");
            }
            finally
            {
                File.Delete(placeholder);
                Directory.Delete(tools);
                Directory.Delete(Path.GetDirectoryName(tools));
            }
            Click("TempHelp");
            Check(Find<TextBlock>("TempTip").IsVisible && !Find<TextBlock>("CpuName").IsVisible,"inline connection help");
            DrawCpuTemperature(new SystemReading { TemperatureStatus = TemperatureSource.CoreTemp, CpuTemperature = 59.5 },false);
            Check(Find<TextBlock>("CpuName").IsVisible && !Find<Button>("TempHelp").IsVisible &&
                !Find<Button>("StartTempDetail").IsVisible &&
                Find<TextBlock>("OverviewCpuTemp").Visibility == Visibility.Visible &&
                Find<TextBlock>("CpuTemp").Text.Contains("°C"),"temperature recovers automatically");
            DrawCpuTemperature(new SystemReading { TemperatureStatus = TemperatureSource.IntegratedCores, CpuTemperature = 63 },false);
            Check(Find<TextBlock>("CpuTemp").Text.Contains("最高核心温度") &&
                Find<TextBlock>("OverviewCpuTemp").ToolTip.ToString().Contains("内置"), "integrated sensor attribution");
            DrawCpuTemperature(new SystemReading { TemperatureStatus = TemperatureSource.IntegratedPackage, CpuTemperature = 53 },false);
            Check(Find<TextBlock>("CpuTemp").Text.Contains("封装温度"), "package label distinct");
            DrawCpuTemperature(hardware.Latest.System,false);
            if (hardware.Latest.Cards.Length > 1)
            {
                Click("SwapGpu");
                Check(gpuIndex == 1, "swap GPU");
                Capture(window,"hardware-2");
            }
            Click("HomeHardware");
            Check(panel == PanelMode.Home && ReferenceEquals(reader,hardware), "overview keeps live data");
            Click("HomeDownloads");
            for (int i = 0; i < 20 && !hardwareTask.IsCompleted; i++) Pump(100);
            Check(hardware == null && hardwareTask.IsCompleted && panel == PanelMode.Transfers, "hardware shutdown on leaving");
            Click("HomeHardware");
            Click("HomeNotices");
            Check(panel == PanelMode.Messages && hardware == null, "notification shortcut stops hardware");
            Navigate(PanelMode.Mini);
            HideOrRestore();
            Check(!window.IsVisible, "hidden");
            HideOrRestore();
            Check(window.IsVisible, "restored");
            Check(Job.Report(new[]{"--progress","101"}) == 2, "progress rejects invalid values");
            prefs.Music = false;
            Job.Report(new[]{"--progress","90","编译 测试"});
            Tick();
            Check(!satellite.IsVisible && Find<TextBlock>("Summary").Text.Contains("90%"), "task only");
            CommitGesture(new Vector(0,0),0);
            Check(panel == PanelMode.Home && Find<TextBlock>("HomeCaption").Text.Contains("90%"), "task tap enters overview");
            Cycle(-1);
            Check(Find<TextBlock>("TitleLine").Text == "编译 测试", "Unicode title");
            Job.Report(new[]{"--progress","100"});
            Tick();
            Check(job.Finished && Find<TextBlock>("Detail").Text == "任务完成", "completed");
            Job.Report(new[]{"--progress","-1"});
            Tick();
            Check(job.Finished && Find<TextBlock>("Detail").Text == "任务失败", "failed");
            File.SetLastWriteTimeUtc(Path.Combine(Preferences.Home, "progress.txt"), DateTime.UtcNow.AddSeconds(-8));
            Tick();
            Check(job == null && panel == PanelMode.Mini, "result expires and folds");
            prefs.Position = 2;
            prefs.Save();
            Check(Preferences.Load().Position == 2 && !Preferences.Load().Music, "persistent settings");
            prefs.Motion = false;
            Switch(Scene.Pair);
            Check(!animateWave, "reduced motion");
            for (int i = 0; i < 3; i++) { prefs.Theme = i; ApplyTheme(); Tick(); }
            Check(satellite.IsVisible, "theme switching");
            CheckFloatingIsland();
            OpenTools();
            Capture(window, "components");
            Check(Find<Grid>("ToolsPanel").IsVisible && !Find<Grid>("Dashboard").IsVisible &&
                Find<Button>("ThermalAction").Content.ToString() == "Core Temp" &&
                Find<Button>("IntegratedAction").IsEnabled && !thermal.Enabled &&
                Find<Button>("CliAction").IsEnabled, "component management in isolated profile");
            using (var stop = new System.Threading.CancellationTokenSource())
            {
                cliTool.Stop = stop;
                cliTool.Progress = 36;
                cliTool.Downloading = true;
                cliTool.Message = "正在下载  36%";
                DrawTools();
                Check(Find<Button>("CliAction").Content.ToString() == "取消下载" &&
                    Math.Abs(Find<Border>("CliMeter").RenderTransform.Value.M11 - .36) < .001,
                    "component download progress and cancel affordance");
                Click("CliAction");
                Check(stop.IsCancellationRequested && !Find<Button>("CliAction").IsEnabled,
                    "component cancel request suppresses duplicate clicks");
                cliTool.Stop = null;
                cliTool.Downloading = false;
                cliTool.Message = null;
            }
            Click("ToolsFold");
            Check(panel == PanelMode.Mini && !thermalTool.Busy && !cliTool.Busy, "management never installs on open");
        }
    }
}
