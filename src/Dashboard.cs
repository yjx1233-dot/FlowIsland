using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Island
{
    internal sealed partial class Host
    {
        Downloads downloads;
        Notifications notices;
        bool preview;
        string noticeApp = "", noticeText = "";
        DateTime bannerUntil, clearAt;
        internal void OpenHome()
        {
            Switch(Scene.Live);
            Navigate(PanelMode.Home);
        }
        bool DashboardOpen { get { return panel == PanelMode.Home || panel == PanelMode.Transfers || panel == PanelMode.Messages || panel == PanelMode.Hardware; } }
        bool Downloading { get { return scene == Scene.Live && downloads != null && downloads.Name.Length > 0; } }
        bool Banner { get { return (NoticeDemo || scene == Scene.Live && prefs.AutoPopup) && DateTime.UtcNow < bannerUntil && noticeApp != ""; } }
        string DownloadStatus
        {
            get
            {
                if (!Downloading) return prefs.MonitorDownloads ? "正在留意系统下载文件夹" : "监测已关闭";
                if (downloads.Completed) return "下载完成  ·  100%  ·  " + SizeText(downloads.Bytes);
                string ratio = downloads.Percent < 0 ? "" : downloads.Percent + "%  ·  ";
                return ratio + (downloads.Count > 1 ? downloads.Count + " 项  ·  " : "") + SizeText(downloads.Bytes)
                    + (downloads.BytesPerSecond > 0 ? "  ·  " + SizeText(downloads.BytesPerSecond) + "/s" : "  ·  等待写入");
            }
        }

        static string SizeText(double n)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (n >= 1024 && i < units.Length-1) { n /= 1024; ++i; }
            return n.ToString(i == 0 ? "0" : "0.#") + " " + units[i];
        }

        void SetupDashboard()
        {
            Find<Button>("DismissPopup").Click += delegate { DismissNotice(); };
            Find<Button>("NextNotice").Click += delegate { NextNotice(); Render(); };
            Find<Button>("PopupAction").Click += delegate
            {
                prefs.AutoPopup = !prefs.AutoPopup;
                prefs.Save();
                DismissNotice();
            };
            Find<Button>("PreviewNotices").Click += delegate { Switch(Scene.LongNotice); };
            Find<Button>("HomeFold").Click += delegate { Navigate(PanelMode.Mini); };
            Find<Button>("HomeSettings").Click += delegate { OpenMenu(); };
            Find<Button>("HomeHardware").Click += delegate { Navigate(PanelMode.Home); };
            Find<Button>("HomeDownloads").Click += delegate { Navigate(PanelMode.Transfers); };
            Find<Button>("HomeNotices").Click += delegate { Navigate(PanelMode.Messages); };
            RoutedEventHandler swap = delegate
            {
                if (hardware == null) return;
                ++gpuIndex;
                drawn = null;
                DrawHardware();
            };
            Find<Button>("SwapGpu").Click += swap;
            Find<Button>("OverviewSwapGpu").Click += swap;
            Find<Button>("TempHelp").Click += delegate
            {
                ToggleTemperatureHelp(Find<TextBlock>("TempTip").Visibility != Visibility.Visible);
            };
            Find<Button>("StartTempOverview").Click += StartTemperatureTool;
            Find<Button>("StartTempDetail").Click += StartTemperatureTool;
            Find<Button>("HomePrev").Click += delegate { Cycle(-1); };
            Find<Button>("HomeNext").Click += delegate { Cycle(1); };
            Find<Button>("ActivityAction").Click += delegate
            {
                if (scene != Scene.Live) { Switch(Scene.Live); Navigate(PanelMode.Home); return; }
                if (panel == PanelMode.Transfers) Change(() => prefs.MonitorDownloads = !prefs.MonitorDownloads);
                else if (panel == PanelMode.Messages)
                {
                    if (notices != null) { notices.Dispose(); notices = null; ClearNotice(); preview = false; }
                    else { notices = new Notifications(); notices.SetPreview(false); notices.Enable(); }
                    Render();
                }
            };
            Find<Button>("PreviewAction").Click += delegate
            {
                if (panel == PanelMode.Messages && notices != null && notices.State == "已开启")
                {
                    preview = !preview;
                    notices.SetPreview(preview);
                    if (!preview) ClearNotice();
                    Render();
                }
                else Navigate(PanelMode.Home);
            };
        }

        void ClearNotice()
        {
            waiting.Clear();
            EmptyCurrent();
        }

        void EmptyCurrent()
        {
            if (noticeApp.Length != 0)
            {
                Label("ActivityName","");
                Label("ActivityText","");
                Label("Summary","");
            }
            noticeApp = noticeText = noticeTitle = noticeBody = "";
            currentKey = "";
            pendingRead = false;
            bannerUntil = DateTime.MinValue;
        }

        void RefreshActivities()
        {
            if (prefs.MonitorDownloads)
            {
                if (downloads == null) downloads = new Downloads();
                downloads.Refresh();
            }
            else if (downloads != null) { downloads.Dispose(); downloads = null; }
            if (notices == null) return;
            if (notices.State != "已开启") { ClearNotice(); return; }
            foreach (var item in notices.Drain()) Receive(item);
            if (ticks % 2 == 0) notices.Refresh(preview);
        }

        void Metric(string key, QuotaFeed feed, string fallback, string alt)
        {
            var row = feed.Rows.Length == 0 ? null : feed.Rows[0];
            bool enabled = Detecting(feed);
            bool single = QuotaEnabled && prefs.DetectCodex != prefs.DetectAgy;
            var tile = Find<Border>(key+"Tile");
            ShowPart(key+"Tile", !QuotaEnabled || enabled);
            if (single && !enabled) return;
            Grid.SetColumn(tile, single || feed.Codex ? 0 : 1);
            Grid.SetColumnSpan(tile, single ? 2 : 1);
            tile.Margin = single ? new Thickness(0) :
                feed.Codex ? new Thickness(0,0,4,0) : new Thickness(4,0,0,0);
            Label(key+"Cycle", !enabled ? fallback : row == null ? key : row.Label);
            Label(key+"Left", !enabled ? alt : row == null ? feed.Busy ? "…" : "—" : row.Percent(DateTime.UtcNow) + (feed.Failed ? "*" : ""));
            double scale = !enabled || row == null ? 0 : (row.Remaining(DateTime.UtcNow) ?? 0)/100;
            var bar = Find<Border>(key+"Bar");
            var transform = bar.RenderTransform as ScaleTransform;
            if (transform == null || transform.ScaleX != scale) bar.RenderTransform = new ScaleTransform(scale,1);
        }

        void DrawPlayer()
        {
            bool session = HasMusic || localSample;
            bool running = localSample ? !paused : playing;
            var live = HasMusic && !localSample && scene == Scene.Live ? trackInfo : null;
            if (pendingTrack != null && (live == null || live.DesktopPid != pendingTrack.DesktopPid ||
                live.Session != pendingTrack.Session || live.Title != pendingTrack.Title ||
                live.Playing != pendingTrack.Playing || DateTime.UtcNow >= responseDeadline)) pendingTrack = null;
            bool pendingToggle = pendingTrack != null && requestedChange == 0;
            var commands = live == null ? PlaybackCommands.All : live.Controls;
            string player = live == null ? "" : live.Player;
            ShowPart("Art",session);
            ShowPart("EmptyArt",!session);
            bool readOnly = session && commands == PlaybackCommands.None;
            ShowPart("Transport",session && !readOnly);
            ShowPart("PlayerSource",readOnly);
            Label("PlayerSourceName",player == "" ? "仅显示" : player);
            ShowPart("PlayerBadge",!readOnly && player != "");
            Label("PlayerBadgeName",player);
            ShowPart("Prev",(commands & PlaybackCommands.Previous) != 0);
            ShowPart("Play",(commands & PlaybackCommands.Toggle) != 0);
            ShowPart("Next",(commands & PlaybackCommands.Next) != 0);
            ShowPart("TrySample",!session && scene == Scene.Live && prefs.Music);
            ShowPart("EndSample",localSample);
            var play = Find<Button>("Play");
            if (pendingToggle) running = !pendingTrack.Playing;
            play.Content = running ? "\uE769" : "\uE768";
            play.ToolTip = running ? "暂停" : "播放";
            play.IsEnabled = !pendingToggle;
            play.Opacity = pendingToggle ? .68 : 1;
            string name = localSample ? songs[track] : HasMusic ? title : prefs.Music ? "暂无播放" : "媒体显示已关闭";
            string subtitle = localSample ? "模拟 · " + artists[track] : HasMusic ?
                String.IsNullOrWhiteSpace(artist) ? "系统媒体" : artist :
                prefs.Music ? "开始播放后自动显示" : "可在实时信息中开启";
            Label("TrackName",name);
            string state = live != null && !live.StateKnown ? "" :
                session && !running ? "已暂停 · " : player != "" ? "播放中 · " : "";
            if (pendingTrack != null) state = pendingToggle ? (running ? "正在播放… · " : "正在暂停… · ") : "切歌中… · ";
            if (!readOnly && player != "" && String.IsNullOrWhiteSpace(artist)) subtitle = player;
            Label("TrackInfo",state + subtitle);
            Find<TextBlock>("TrackName").ToolTip = name;
            Find<TextBlock>("TrackInfo").ToolTip = state + subtitle;
        }

        void DrawDashboard()
        {
            bool home = panel == PanelMode.Home;
            bool transfer = panel == PanelMode.Transfers;
            bool demo = scene != Scene.Live;
            ShowPart("MusicTile",home);
            ShowPart("StatsTiles",home);
            ShowPart("HardwareTile",home);
            ShowPart("HomeDownloads",home);
            ShowPart("HomeNotices",home);
            ShowPart("DownloadsDot",home && Downloading);
            ShowPart("NoticesDot",home && !demo && (waiting.Count != 0 || pendingRead));
            bool monitor = panel == PanelMode.Hardware;
            if (!monitor) ToggleTemperatureHelp(false);
            ShowPart("Activity", !home && !monitor);
            ShowPart("HardwarePanel",monitor);
            ShowPart("HomeHardware", !home);
            ShowPart("PopupSettings",!demo && panel == PanelMode.Messages);
            Label("HomeTitle", monitor ? "硬件" : home ? "总览" : transfer ? "下载" : "Windows 通知");
            Label("HomeTime", (demo ? "模拟演示  ·  " : DateTime.Now.ToString("M/d   ")) + DateTime.Now.ToString("HH:mm"));
            if (monitor)
            {
                Label("HomeCaption", "CPU 和内存每 0.5 秒更新");
                DrawHardware();
                return;
            }
            string app = demo && !NoticeDemo ? "日历" : noticeApp;
            string detail = demo && !NoticeDemo ? "模拟提醒  ·  项目讨论即将开始" : noticeText.Length > 0 ? noticeText :
                app != "" ? "收到新通知  ·  正文已隐藏" : notices == null ? "点此设置  ·  默认隐藏正文" : notices.State + "  ·  仅提示新通知";
            string file = demo ? "FlowIsland.zip" : Downloading ? downloads.Name : "暂无下载";
            string info = demo ? "演示  ·  28 MB  ·  3.2 MB/s" : DownloadStatus;
            if (home)
            {
                DrawPlayer();
                Metric("Codex",codex,"系统音量",system.Volume < 0 ? "—" : system.Muted ? "静音" : system.Volume + "%");
                Metric("Gemini",agy,"媒体",HasMusic ? playing ? "播放中" :
                    trackInfo != null && !trackInfo.StateKnown ? trackInfo.Player : "已暂停" : "空闲");
                DrawHardware();
            }
            else
            {
                bool active = notices != null && notices.State == "已开启";
                ShowPart("NextNotice", !transfer && waiting.Count > 0);
                Find<Button>("NextNotice").Content = "下一条  ·  " + waiting.Count;
                bool measured = transfer && !demo && Downloading && downloads.Percent >= 0;
                ShowPart("DownloadMeter",measured);
                if (measured)
                {
                    Label("DownloadTotal", downloads.TotalBytes > 0 ?
                        SizeText(downloads.Bytes) + " / " + SizeText(downloads.TotalBytes) : SizeText(downloads.Bytes));
                    var progress = Find<Border>("DownloadFill");
                    progress.Width = 284 * downloads.Percent / 100.0;
                }
                Label("ActivityIcon", transfer ? "\uE896" : "\uEA8F");
                Label("ActivityName", transfer ? file : app == "" ? notices == null ? "通知未开启" : notices.State : app);
                Label("ActivityText", transfer ? info + (Downloading || demo ? "" : "。安装可选浏览器扩展后，已知总大小的下载会显示百分比。") :
                    notices == null && !demo ? "默认只显示应用名，允许预览后才读取新通知正文。退出程序后自动关闭。" :
                    noticeText.Length == 0 ? detail : (noticeTitle + "  " + noticeBody).Trim());
                Find<Button>("ActivityAction").Content = demo ? "返回实时" : transfer ? prefs.MonitorDownloads ? "暂停监测" : "开启监测" :
                    notices == null ? "开启 Windows 通知" : "关闭通知";
                Find<Button>("PreviewAction").Content = !demo && !transfer && active ? preview ? "隐藏正文" : "显示后续正文" : "返回总览";
                Find<Button>("PopupAction").Content = prefs.AutoPopup ? "自动弹出 · 开" : "自动弹出 · 关";
                Find<Button>("PopupAction").Foreground = prefs.AutoPopup ? (Brush)window.Resources["Accent"] : Brushes.White;
            }
            string status = (Volume + "    " + Power).Trim();
            Label("HomeCaption", !demo && panel == PanelMode.Messages ?
                prefs.AutoPopup ? "收起时弹出，5 秒后自动收回" : "只在通知页查看" :
                home && job != null ? job.Title + (job.Percent < 0 ? "   失败" : "   " + job.Percent + "%") :
                home ? status == "" ? "左右滑动切换  ·  向上收起" : status : "下拉返回总览  ·  向上收起");
        }
    }
}
