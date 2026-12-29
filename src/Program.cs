using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Island
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 2 && args[0] == "--thermal-worker") return IntegratedTemperature.Serve(args[1]);
                if (args.Length == 1 && args[0] == "--sensor-worker") return SensorWorker.Serve();
                if (args.Length == 1 && args[0] == "--cpu-worker") return SensorWorker.Serve(true);
                if (args.Length > 0 && args[0] == "--progress")
                    return Job.Report(args);
                ConfigureWindow(args);
                bool demo = args.Length > 0 && args[0] == "--demo";
                bool quota = args.Length > 0 && args[0] == "--quota";
                bool home = args.Length > 0 && args[0] == "--home";
                bool hardware = args.Length > 0 && args[0] == "--hardware";
                bool notices = args.Length > 0 && args[0] == "--notice-demo";
                bool first;
                using (var mutex = new Mutex(true, @"Local\FlowIsland.UI", out first))
                using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FlowIsland.Show"))
                using (var preview = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FlowIsland.Demo"))
                using (var details = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FlowIsland.Quota"))
                using (var dashboard = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FlowIsland.Home"))
                using (var sensors = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FlowIsland.Hardware"))
                using (var samples = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FlowIsland.NoticeDemo"))
                {
                    if (!first)
                    {
                        (hardware ? sensors : notices ? samples : home ? dashboard : quota ? details : demo ? preview : show).Set();
                        return 0;
                    }
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    using (var host = new Host())
                    {
                        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                        timer.Tick += delegate
                        {
                            if (show.WaitOne(0)) host.Switch(Scene.Live);
                            else if (preview.WaitOne(0)) host.Switch(Scene.Pair);
                            else if (details.WaitOne(0)) host.OpenQuotas();
                            else if (dashboard.WaitOne(0)) host.OpenHome();
                            else if (sensors.WaitOne(0)) host.OpenHardware();
                            else if (samples.WaitOne(0)) host.Switch(Scene.LongNotice);
                            else host.Tick();
                        };
                        if (notices) host.Switch(Scene.LongNotice);
                        else if (hardware) { host.Switch(Scene.Live); host.OpenHardware(); }
                        else if (home) host.OpenHome();
                        else if (quota) host.OpenQuotas();
                        else host.Switch(demo ? Scene.Pair : Scene.Live);
                        timer.Start();
                        app.Run();
                        timer.Stop();
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (args.Length > 0 && args[0] == "--progress") return 1;
                MessageBox.Show(ex.GetBaseException().Message, "FlowIsland");
                return 1;
            }
        }

        internal static void ConfigureWindow(string[] args)
        {
            DisplayLayout.EnableDpi();
            // The small transparent window otherwise retains a D3D device, even
            // while the compact view has no moving content. Opt in at cold start.
            if (Array.IndexOf(args, "--accelerated") < 0)
                System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }

        public static Stream Resource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

    }

    public sealed class Preferences
    {
        internal const int Floating = 3;
        public int Theme = 1, Position;
        // Work-area fractions survive changes in resolution and taskbar placement.
        public double FloatX = .5, FloatY;
        public bool ShouldSerializeFloatX() { return FloatX != .5; }
        public bool ShouldSerializeFloatY() { return FloatY != 0; }
        public string Display = "";
        public bool ShouldSerializeDisplay() { return !String.IsNullOrEmpty(Display); }
        public bool GlassVersion, MonitorDownloads = true;
        public bool Quotas = true;
        public bool DetectCodex = true, DetectAgy = true;
        public bool ShouldSerializeDetectCodex() { return !DetectCodex; }
        public bool ShouldSerializeDetectAgy() { return !DetectAgy; }
        public int MiniContent;
        public bool ShouldSerializeMiniContent() { return MiniContent != 0; }
        public int MiniMask;
        public bool ShouldSerializeMiniMask() { return MiniMask != 0; }
        public int QuotaMiniMask = 96; // Codex and Antigravity, separate from the no-quota profile.
        public bool ShouldSerializeQuotaMiniMask() { return QuotaMiniMask != 96; }
        public string MiniCodexRow = "", MiniAgyRow = "";
        public bool ShouldSerializeMiniCodexRow() { return !String.IsNullOrEmpty(MiniCodexRow); }
        public bool ShouldSerializeMiniAgyRow() { return !String.IsNullOrEmpty(MiniAgyRow); }
        public string CodexPath = "", AgyPath = "";
        public bool ShouldSerializeCodexPath() { return !String.IsNullOrEmpty(CodexPath); }
        public bool ShouldSerializeAgyPath() { return !String.IsNullOrEmpty(AgyPath); }
        public bool AutoPopup = true;
        public bool Music = true, Alerts = true, Tasks = true, AvoidFullscreen = true, Motion = true;
        public bool Pets;
        public string PetId = PetCatalog.DefaultId;
        public bool ShouldSerializePets() { return Pets; }
        public bool ShouldSerializePetId() { return Pets || PetId != PetCatalog.DefaultId; }
        [System.ComponentModel.DefaultValue(false)]
        public bool PetSolo, PetEco;
        [System.ComponentModel.DefaultValue(true)]
        public bool PetAvoidFullscreen = true;
        [System.ComponentModel.DefaultValue(100)]
        public int PetSize = 100, PetSpeed = 100, PetFrequency = 100;
        internal static readonly int[] PetPercents = { 60, 80, 100, 120, 140 };

        static int PetPercent(int value)
        {
            return Array.IndexOf(PetPercents, value) >= 0 ? value : 100;
        }
#if TEST
        internal static readonly string Home = Path.Combine(Path.GetTempPath(), "FlowIsland.Test." + Guid.NewGuid().ToString("N"));
#else
        internal static readonly string Home = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "FlowIsland");
#endif
        private static readonly string FileName = Path.Combine(Home, "settings.xml");

        internal static Preferences Load()
        {
            try
            {
                if (File.Exists(FileName))
                    using (var input = File.OpenRead(FileName))
                    {
                        var value = (Preferences)new System.Xml.Serialization.XmlSerializer(typeof(Preferences)).Deserialize(input);
                        value.PetSize = PetPercent(value.PetSize);
                        value.PetSpeed = PetPercent(value.PetSpeed);
                        value.PetFrequency = PetPercent(value.PetFrequency);
                        return value;
                    }
            }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine(e.Message); }
            return new Preferences();
        }

        internal void Save()
        {
            try
            {
                Directory.CreateDirectory(Home);
                using (var output = File.Create(FileName))
                    new System.Xml.Serialization.XmlSerializer(typeof(Preferences)).Serialize(output, this);
            }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine(e.Message); }
        }
    }

    // One user-local progress slot. Long builds send a heartbeat at least every five minutes.
    internal sealed class Job
    {
        static readonly string FileName = Path.Combine(Preferences.Home, "progress.txt");
        public string Title;
        public int Percent;
        public bool Finished { get { return Percent == 100 || Percent == -1; } }

        public static int Report(string[] args)
        {
            int percent;
            if (args.Length < 2 || !int.TryParse(args[1], out percent) || percent < -1 || percent > 100)
                return 2;
            string name = args.Length > 2 ? args[2].Replace('\r',' ').Replace('\n',' ').Trim() : "";
            if (name.Length == 0) name = "编译项目";
            if (name.Length > 100) name = name.Substring(0,100);
            Directory.CreateDirectory(Preferences.Home);
            File.WriteAllLines(FileName, new[] { percent.ToString(), name });
            return 0;
        }

        public static Job Read()
        {
            try
            {
                var file = new FileInfo(FileName);
                if (!file.Exists || file.Length > 1024) return null;
                double age = (DateTime.UtcNow - file.LastWriteTimeUtc).TotalSeconds;
                if (age > 300 || age < -1) return null;
                var lines = File.ReadAllLines(FileName);
                int value;
                if (lines.Length != 2 || !int.TryParse(lines[0], out value) || value < -1 || value > 100) return null;
                var job = new Job { Percent = value, Title = lines[1] };
                return job.Finished && age > 6 ? null : job;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
