using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Island
{
    internal sealed class HardwareSample
    {
        internal SystemReading System = new SystemReading();
        internal GpuReading[] Cards = new GpuReading[0];
        internal int Number;
    }

    // A new reader owns each visit. Serialize shutdown and re-entry so a quick
    // swipe cannot open a second native driver session while the first is closing.
    internal sealed class HardwareReader
    {
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        internal volatile HardwareSample Latest;
        internal bool CpuOnly;
        internal ThermalSession Thermal;

        // Cancel may run the Task.Delay continuation and worker disposal inline.
        // Never let driver shutdown wait on the WPF dispatcher.
        internal void Cancel() { Task.Run(() => stop.Cancel()); }

        internal async Task Run(Task previous, int delay, Action publish)
        {
            var token = stop.Token;
            try
            {
                if (previous != null) await previous.ConfigureAwait(false);
                // Ignore quick swipes through the overview without starting a driver session.
                await Task.Delay(delay, token).ConfigureAwait(false);
                using (var worker = new SensorWorker(CpuOnly))
                {
                    int reads = 0;
                    while (!token.IsCancellationRequested)
                    {
                        var temperature = Thermal.Sample();
                        var sample = worker.Read(temperature == null);
                        if (temperature != null)
                        {
                            sample.System.CpuTemperature = temperature.CpuTemperature;
                            sample.System.TemperatureStatus = temperature.TemperatureStatus;
                        }
                        sample.Number = ++reads;
                        Latest = sample;
                        if (token.IsCancellationRequested) return;
                        publish();
                        await Task.Delay(reads == 1 ? 250 : 1000, token).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                Latest = new HardwareSample { Number = 2 };
                System.Diagnostics.Trace.WriteLine(error.GetType().Name);
            }
        }
    }

    internal sealed partial class Host
    {
        HardwareReader hardware;
        Task hardwareTask;
        int gpuIndex;
        HardwareSample drawn;
        SystemMonitor fastMonitor;
        DispatcherTimer fastTimer;
        DateTime previousVisit;

        void ReadLocalMeters()
        {
            if (fastMonitor == null) return;
            var reading = fastMonitor.ReadFast();
            Label("CpuName",reading.CpuName);
            LoadBar("Cpu",reading.CpuUsage,!reading.CpuUsage.HasValue);
            double? usage = reading.MemoryTotalBytes > 0 ? 100.0 * reading.MemoryUsedBytes / reading.MemoryTotalBytes : null;
            Label("RamBytes",MemoryLine(reading.MemoryUsedBytes,reading.MemoryTotalBytes));
            LoadBar("Ram",usage,false);
            OverviewData("CpuName");
            OverviewData("RamBytes");
        }

        void StartHardware(bool cpuOnly = false)
        {
            var reader = hardware = new HardwareReader { CpuOnly = cpuOnly, Thermal = thermal };
            fastMonitor = new SystemMonitor();
            ReadLocalMeters();
            fastTimer = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher);
            fastTimer.Interval = TimeSpan.FromMilliseconds(120);
            fastTimer.Tick += delegate
            {
                if (hardware != reader) return;
                if (fastTimer.Interval.TotalMilliseconds < 500) fastTimer.Interval = TimeSpan.FromMilliseconds(500);
                ReadLocalMeters();
            };
            fastTimer.Start();

            var now = DateTime.UtcNow;
            int delay = (now - previousVisit).TotalMilliseconds < 1600 ? 550 : 80;
            previousVisit = now;
            hardwareTask = reader.Run(hardwareTask, delay, delegate
            {
                window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (hardware != reader) return;
                    if (panel == PanelMode.Mini) Render();
                    else DrawHardware();
                }));
            });
        }

        internal void OpenHardware()
        {
            if (scene != Scene.Live || hidden) Switch(Scene.Live);
            Navigate(PanelMode.Hardware);
        }

        void StopHardware()
        {
            if (hardware == null) return;
            ToggleTemperatureHelp(false);
            fastTimer.Stop();
            fastTimer = null;
            fastMonitor.Dispose();
            fastMonitor = null;
            hardware.Cancel();
            hardware = null;
            drawn = null;
        }

        static string Degrees(double? value)
        {
            return value.HasValue ? value.Value.ToString("0.#") + " °C" : "温度未提供";
        }

        void ToggleTemperatureHelp(bool show)
        {
            ShowPart("CpuName", !show);
            ShowPart("TempTip", show);
            Find<Button>("TempHelp").Content = show ? "返回型号" : "如何接入";
        }

        void StartTemperatureTool(object sender, System.Windows.RoutedEventArgs args)
        {
            if (scene == Scene.Live && hardware != null) OpenTools();
        }

        void DrawCpuTemperature(SystemReading system, bool waiting)
        {
            var source = system.TemperatureStatus;
            bool ready = system.CpuTemperature.HasValue;
            string temp = waiting ? "读取中…" : ready ? Degrees(system.CpuTemperature) :
                source == TemperatureSource.Denied ? "温度无权限" :
                source == TemperatureSource.Missing ? "未接温度源" :
                source == TemperatureSource.NoReading ? "温度无读数" : "读取异常";
            string detail = temp, hint;
            if (ready)
            {
                bool cores = source == TemperatureSource.CoreTemp || source == TemperatureSource.IntegratedCores;
                bool integrated = source == TemperatureSource.IntegratedCores || source == TemperatureSource.IntegratedPackage;
                detail = (cores ? "最高核心温度  " : integrated ? "封装温度  " : "温度  ") + temp;
                hint = (integrated ? "内置 LibreHardwareMonitorLib" : cores ? "Core Temp" : source == TemperatureSource.Libre ?
                    "LibreHardwareMonitor" : "OpenHardwareMonitor") + "  ·  " + detail;
            }
            else hint = waiting ? "正在检测 CPU 温度源" :
                "组件管理中可启用内置测温，需 PawnIO 和管理员授权。\n也可运行 LibreHardwareMonitor 或 OpenHardwareMonitor 并开启 WMI。";
            bool launch = !ready && !waiting;
            if (launch)
            {
                foreach (string key in new[] { "StartTempOverview", "StartTempDetail" })
                {
                    var action = Find<Button>(key);
                    action.Content = "测温设置";
                    action.ToolTip = "打开组件管理，可启用内置测温或选择 Core Temp";
                }
            }
            ShowPart("StartTempOverview", launch);
            ShowPart("StartTempDetail", launch);
            ShowPart("OverviewCpuTemp", !launch);
            ShowPart("TempHelp", !ready && !waiting);
            if (ready || waiting) ToggleTemperatureHelp(false);
            Label("OverviewCpuTemp",temp);
            Label("CpuTemp",detail);
            Find<TextBlock>("OverviewCpuTemp").ToolTip = hint;
            Find<TextBlock>("CpuTemp").ToolTip = hint;
        }

        static string MemoryLine(long? used, long? total)
        {
            if (total <= 0 || !total.HasValue) return used.HasValue ? "已用 " + MemorySize(used.Value) : "未提供";
            return (used.HasValue ? "已用 " + MemorySize(used.Value) + "  /  " : "总计 ") + MemorySize(total.Value);
        }

        static string MemorySize(long bytes)
        {
            return bytes >= 1073741824 ? (bytes / 1073741824.0).ToString("0.#") + " GiB" :
                (bytes / 1048576.0).ToString("0.#") + " MiB";
        }

        void LoadBar(string name, double? usage, bool warming)
        {
            string load = usage.HasValue ? usage.Value.ToString("0.#") + "%" : warming ? "…" : "—";
            Label(name+"Load",load);
            Label("Overview"+name+"Load",load);
            double percent = Math.Min(100, Math.Max(0, usage ?? 0));
            var scale = new ScaleTransform(percent / 100, 1);
            scale.Freeze();
            Find<Border>(name+"Fill").RenderTransform = scale;
            Find<Border>("Overview"+name+"Fill").RenderTransform = scale;
        }

        void OverviewData(string name)
        {
            string value = Find<TextBlock>(name).Text;
            var label = Find<TextBlock>("Overview"+name);
            label.ToolTip = value;
            label.Text = value.Replace("NVIDIA GeForce ", "").Replace("(TM)", "").Replace("(R)", "")
                .Replace(" Processor", "").Replace("AMD Ryzen ", "Ryzen ").Replace("温度未提供","温度 —")
                .Replace("显存   已用 ", "显存 ").Trim();
        }

        void DrawHardware()
        {
            if (scene != Scene.Live)
            {
                ShowPart("StartTempOverview",false);
                ShowPart("OverviewCpuTemp",true);
                ShowPart("SwapMark",false);
                Find<Button>("OverviewSwapGpu").IsEnabled = false;
                Label("OverviewCpuName","模拟处理器");
                Label("OverviewCpuTemp","48 °C");
                Find<TextBlock>("OverviewCpuTemp").ToolTip = "模拟温度";
                Label("OverviewRamBytes","已用 8.2 GiB  /  16 GiB");
                Label("OverviewGpuName","模拟显卡");
                Label("OverviewGpuTemp","42 °C");
                Label("OverviewGpuBytes","显存  2.1 GiB  /  8 GiB");
                LoadBar("Cpu",24,false);
                LoadBar("Ram",51,false);
                LoadBar("Gpu",12,false);
                return;
            }
            if (hardware == null) StartHardware();
            var sample = hardware.Latest;
            if (sample != null && drawn == sample) return;
            drawn = sample;
            bool waitingForData = sample == null;
            if (waitingForData) sample = new HardwareSample();
            DrawCpuTemperature(sample.System, waitingForData);
            int count = sample.Cards.Length;
            if (count > 0 && gpuIndex >= count) gpuIndex = 0;
            var gpu = count == 0 ? new GpuReading() : sample.Cards[gpuIndex];
            ShowPart("SwapGpu", count > 1);
            Find<Button>("SwapGpu").Content = "切换 " + (gpuIndex+1) + "/" + count;
            Label("GpuName",waitingForData ? "正在读取显卡…" : gpu.Name ?? "未检测到可读取的显卡");
            Label("GpuBytes",waitingForData ? "" : "显存   " + MemoryLine(gpu.UsedBytes,gpu.TotalBytes));
            Label("GpuTemp",waitingForData ? "" : Degrees(gpu.Temperature));
            LoadBar("Gpu",gpu.Usage,sample.Number < 2);
            ShowPart("SwapMark",count > 1);
            Find<Button>("OverviewSwapGpu").IsEnabled = count > 1;
            foreach (string field in new[] { "GpuName","GpuBytes","GpuTemp" })
                OverviewData(field);
        }
    }
}
