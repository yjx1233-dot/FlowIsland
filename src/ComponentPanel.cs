using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;

namespace Island
{
    internal sealed partial class Host
    {
        sealed class ToolState
        {
            internal CancellationTokenSource Stop;
            internal bool Busy { get { return Stop != null; } }
            internal bool Downloading;
            internal int Progress;
            internal string Message;
        }

        readonly ToolState thermalTool = new ToolState(), cliTool = new ToolState();

        readonly ThermalSession thermal = new ThermalSession();
        bool authorizing;
        string thermalError;

        async void ToggleIntegrated()
        {
            if (authorizing || thermalTool.Busy) return;
            thermalError = null;
            if (thermal.Enabled) thermal.Stop();
            else if (!ThermalSession.Installed)
            {
                try { System.Diagnostics.Process.Start("https://pawnio.eu/"); }
                catch (Exception) { thermalError = "请从 https://pawnio.eu/ 安装官方签名驱动。"; }
            }
            else
            {
                authorizing = true;
                DrawTools();
                try { thermalError = await Task.Run(() => thermal.Start()); }
                finally { authorizing = false; }
            }
            if (!window.Dispatcher.HasShutdownStarted) DrawTools();
        }

        void SetupTools()
        {
            Find<Button>("ToolsHome").Click += delegate { Navigate(PanelMode.Home); };
            Find<Button>("ToolsFold").Click += delegate { Navigate(PanelMode.Mini); };
            Find<Button>("ToolsQuotas").Click += delegate { OpenQuotas(); };
            Find<Button>("IntegratedAction").Click += delegate { ToggleIntegrated(); };
            Find<Button>("ThermalAction").Click += delegate { thermalError = null; ToolClick(true); };
            Find<Button>("CliAction").Click += delegate { ToolClick(false); };
        }

        void OpenTools()
        {
            if (scene != Scene.Live || hidden) Switch(Scene.Live);
            Navigate(PanelMode.Tools);
        }

        void CancelInstallations()
        {
            if (thermalTool.Busy) thermalTool.Stop.Cancel();
            if (cliTool.Busy) cliTool.Stop.Cancel();
        }

        string CliActionText()
        {
            if (File.Exists(ComponentInstaller.AgyExe)) return "重新检测";
            if (agy.Latest.Issue == QuotaIssue.Unsupported) return "安装新版";
            if (File.Exists(agy.Latest.File) || File.Exists(prefs.AgyPath)) return "重新检测";
#if !TEST
            if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"agy\bin\agy.exe"))) return "自动配置";
#endif
            return "一键安装";
        }

        void DrawTools()
        {
            if (panel != PanelMode.Tools) return;
#if TEST
            double? temp = null;
#else
            double? temp = CoreTempSource.Read(CoreTempSource.Mapping);
#endif
            bool integrated = thermal.Enabled, driver = ThermalSession.Installed;
            var toggle = Find<Button>("IntegratedAction");
            toggle.Content = authorizing ? "授权中…" : integrated ? "关闭内置" : driver ? "内置测温" : "驱动官网";
            toggle.IsEnabled = !authorizing && !thermalTool.Busy;
            toggle.ToolTip = integrated ? "停止本次授权的 CPU 测温进程" : driver ?
                "仅授权 FlowIsland 测温进程，本次运行有效" : "打开 PawnIO 官网，安装签名版驱动后返回这里";
            string detail = authorizing ? "等待 Windows 授权和首次读数…" :
                integrated ? "已启用内置测温 · LibreHardwareMonitorLib\n仅在显示硬件数据时采样，退出后结束授权。" :
                thermalError ?? thermalTool.Message ??
                ((temp.HasValue ? "Core Temp 已接入 · " + Degrees(temp) : "Core Temp 为可选备用工具") +
                (driver ? "\n内置测温需 Windows 授权，无需启动 Core Temp。" : "\n内置测温需安装 PawnIO 官方签名版驱动。"));
            var fallback = Find<Button>("ThermalAction");
            fallback.ToolTip = TemperatureTool.Available ? "启动备用工具 Core Temp" : "下载并启动备用工具 Core Temp";
            DrawTool(thermalTool, "Thermal", "Core Temp", detail, integrated || temp.HasValue,
                authorizing || integrated || temp.HasValue);

            if (!prefs.DetectAgy && !cliTool.Busy)
            {
                DrawTool(cliTool, "Cli", "检测设置", "已关闭 Antigravity 额度检测。可在额度页重新开启。", false, false);
                return;
            }
            bool connected = Detecting(agy) && agy.Rows.Length > 0 && !agy.Latest.Snapshot && !agy.Failed;
            string cliDetail = connected ? "已接入后台查询，无需打开用量页。每 5 分钟刷新。"
                : agy.Busy ? "正在检查当前额度来源…" : cliTool.Message ??
                (File.Exists(agy.Latest.File) && agy.Failed ? QuotaErrors.Hint(agy.Latest.Issue, false) :
                "下载约 318 MiB · 自动配置后台同步\n优先复用已有工具和桌面登录状态。");
            DrawTool(cliTool, "Cli", connected ? "重新检测" : CliActionText(), cliDetail, connected, agy.Busy);
        }

        void DrawTool(ToolState state, string key, string action, string hint, bool ok, bool disable)
        {
            var button = Find<Button>(key + "Action");
            button.Content = state.Busy ? (state.Downloading ? "取消下载" : "处理中…") : action;
            button.IsEnabled = state.Busy ? state.Downloading && !state.Stop.IsCancellationRequested : !disable;
            button.Opacity = button.IsEnabled || ok ? 1 : .65;
            string message = state.Busy ? state.Message : hint;
            Label(key + "Status", message);
            Find<TextBlock>(key + "Status").ToolTip = message;
            var meter = Find<Border>(key + "Meter");
            double progress = state.Busy ? state.Progress / 100.0 : ok ? 1 : 0;
            if (meter.RenderTransform.Value.M11 != progress) meter.RenderTransform = new ScaleTransform(progress, 1);
        }

        void ToolClick(bool cpu)
        {
            var state = cpu ? thermalTool : cliTool;
            if (state.Busy)
            {
                if (state.Downloading) state.Stop.Cancel();
                DrawTools();
            }
            else StartComponent(cpu);
        }

        async void StartComponent(bool cpu)
        {
            if (!cpu && !prefs.DetectAgy) { OpenQuotas(); return; }
            OpenTools();
            var state = cpu ? thermalTool : cliTool;
            if (state.Busy || (!cpu && agy.Busy)) return;
            var selection = agy.Selection;
            var stop = state.Stop = new CancellationTokenSource();
            state.Progress = 0;
            state.Message = "正在检查已安装的组件…";
            DrawTools();
            try
            {
                bool useExisting = false, useAutomatic = false;
                if (!cpu)
                {
                    string manual = prefs.AgyPath;
                    bool incompatible = agy.Latest.Issue == QuotaIssue.Unsupported;
                    useExisting = await Task.Run(() =>
                    {
                        bool desktop;
                        if (!incompatible && QuotaSources.Discover(false, manual, out desktop).Count != 0) return true;
                        useAutomatic = true;
                        return !incompatible && !String.IsNullOrEmpty(manual) &&
                            QuotaSources.Discover(false, "", out desktop).Count != 0;
                    });
                }
                else if (TemperatureTool.Running)
                {
                    state.Message = "Core Temp 已运行。若没有读数，请退出原实例后重试。";
                    return;
                }

                var token = stop.Token;
                token.ThrowIfCancellationRequested();
                if (!useExisting)
                {
                    state.Downloading = !File.Exists(cpu ? ComponentInstaller.CoreExe : ComponentInstaller.AgyExe);
                    state.Message = state.Downloading ? "正在连接官方下载源…" : "正在校验已安装文件…";
                    DrawTools();
                    IProgress<int> progress = new Progress<int>(value =>
                    {
                        if (state.Stop != stop || !state.Downloading) return;
                        state.Progress = value;
                        state.Message = value == 100 ? "正在校验文件…" : "正在下载  " + value + "%";
                        DrawTools();
                    });
                    await Task.Run(() => ComponentInstaller.Install(cpu, token, progress.Report));
                    state.Downloading = false;
                }
                token.ThrowIfCancellationRequested();
                if (cpu)
                {
                    state.Message = "正在配置单图标。请确认 Windows 测温授权。";
                    DrawTools();
                    var error = await Task.Run(() => TemperatureTool.Start());
                    if (error != null) { state.Message = error; return; }
                    state.Message = "等待第一个核心温度读数…";
                    DrawTools();
                    for (int i = 0; i < 24; ++i)
                    {
                        if (CoreTempSource.Read(CoreTempSource.Mapping).HasValue)
                        {
                            state.Message = null;
                            return;
                        }
                        await Task.Delay(500, token);
                    }
                    state.Message = "尚未读到温度，请检查 Core Temp 和驱动状态。";
                }
                else
                {
                    // The user may have changed detection while the installer was running.
                    if (selection.IsCancellationRequested) { state.Message = null; return; }
                    if (useAutomatic) prefs.AgyPath = "";
                    prefs.Quotas = true;
                    prefs.Save();
                    state.Message = "正在验证登录状态和额度查询…";
                    DrawTools();
                    string path = prefs.AgyPath;
                    var result = await Task.Run(() => QuotaSources.Read(false, path, selection));
                    token.ThrowIfCancellationRequested();
                    if (selection.IsCancellationRequested) { state.Message = null; return; }
                    if (useAutomatic) agy.Reset();
                    agy.Publish(result, DateTime.UtcNow);
                    state.Message = result.Snapshot ? "当前为页面快照。请检查 CLI 的登录状态和版本。" :
                        agy.Failed ? QuotaErrors.Hint(result.Issue, false) : null;
                }
            }
            catch (OperationCanceledException) { state.Message = stop.IsCancellationRequested ? "已取消，可重新安装。" : null; }
            catch (InvalidDataException) { state.Message = "文件校验未通过，已停止安装。请检查组件版本。"; }
            catch (WebException) { state.Message = "官方下载失败，请检查网络和代理后重试。"; }
            catch (UnauthorizedAccessException) { state.Message = "没有写入组件目录的权限。"; }
            catch (IOException) { state.Message = "文件写入失败，请检查磁盘空间和文件占用。"; }
            catch (Exception) { state.Message = "组件配置未完成，请稍后重试。"; }
            finally
            {
                if (stop.IsCancellationRequested) state.Message = "已取消，可重新安装。";
                state.Stop = null;
                state.Downloading = false;
                stop.Dispose();
                if (!window.Dispatcher.HasShutdownStarted)
                {
                    quotaKey = null;
                    if (panel == PanelMode.Quota) Render();
                    else DrawTools();
                }
            }
        }
    }
}
