using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Island
{
    internal enum Scene { Live, Idle, Pair, Fullscreen, PrivateNotice, LongNotice, Burst }
    internal enum PanelMode { Mini, Task, Quota, Home, Transfers, Messages, Hardware, Tools }

    internal sealed partial class Host : IDisposable
    {
        internal readonly Window window;
        readonly Preferences prefs = Preferences.Load();
        readonly SystemStatus system = new SystemStatus();
        readonly DisplayLayout displays = new DisplayLayout();
        readonly Forms.NotifyIcon tray;
        readonly Border shell, satellite;
        readonly OutsideClick outside;
        readonly Media media;
        Media.Track trackInfo;
        Media.Track pendingTrack;
        DateTime responseDeadline;
        int requestedChange;
        Window demoBar;
        Scene scene;
        PanelMode panel;
        Job job;
        bool hidden, playing, paused, animateWave, localSample;
        bool fullscreen;
        Func<System.Drawing.Rectangle, bool> detectFullscreen = Desktop.Fullscreen;
        int track, ticks, demoStep;
        DateTime alertUntil;
        string alert, title, artist;
        readonly string[] songs = { "暮色航线", "Midnight Sun", "直到星光落在海面上" };
        readonly string[] artists = { "林屿  ·  Sunset Radio", "Nova  ·  After Hours", "南岸  ·  海风来信" };

        internal T Find<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
        void ShowPart(string name, bool visible)
        {
            var element = Find<FrameworkElement>(name);
            var next = visible ? Visibility.Visible : Visibility.Collapsed;
            if (element.Visibility != next) element.Visibility = next;
        }
        void Label(string name, string value)
        {
            var label = Find<TextBlock>(name);
            if (label.Text != value) label.Text = value;
        }

        public Host()
        {
            window = (Window)Application.LoadComponent(new Uri("/Island.xaml", UriKind.Relative));
            shell = Find<Border>("Shell");
            satellite = Find<Border>("Satellite");
            // A panel expanding near the bottom must grow upwards. Keep the
            // user's preferred point intact for when the island folds again.
            ((FrameworkElement)window.Content).SizeChanged += delegate
            {
                if (prefs.Position == Preferences.Floating && displays.Target != null) PlaceIsland();
            };
            outside = new OutsideClick(window.Dispatcher, delegate
            {
                if (dragging) return;
                if (menu != null && menu.Visible) menu.Close();
                if (panel == PanelMode.Mini) DismissNotice();
                else Navigate(PanelMode.Mini);
            });
            window.SourceInitialized += delegate
            {
                if (!window.ShowInTaskbar) Desktop.NoActivate(new WindowInteropHelper(window).Handle);
            };
            window.MouseRightButtonUp += delegate { OpenMenu(); };
            SetupGestures();
            SetupDashboard();
            SetupTools();
            SetupDetection("DetectCodex", codex);
            SetupDetection("DetectAgy", agy);
            satellite.MouseLeftButtonUp += delegate { Toggle(PanelMode.Task); };
            Find<Button>("Fold").Click += delegate { panel = PanelMode.Mini; Render(); };
            Find<Button>("TrySample").Click += delegate
            {
                if (scene != Scene.Live || HasMusic || !prefs.Music) return;
                localSample = true;
                paused = false;
                track = 0;
                Render();
            };
            Find<Button>("EndSample").Click += delegate { localSample = false; Render(); };
            Find<Button>("Settings").Click += delegate { OpenMenu(); };
            Find<Button>("QuotaSettings").Click += delegate { OpenMenu(); };
            Find<Button>("OpenQuota").Click += delegate { Toggle(PanelMode.Quota); };
            Find<Button>("QuotaFold").Click += delegate { Toggle(PanelMode.Quota); };
            Find<Button>("BackToMain").Click += delegate { Navigate(PanelMode.Home); };
            Find<Button>("QuotaRefresh").Click += delegate { PollQuota(true); Render(); };
            Find<Button>("QuotaCustomize").Click += delegate
            {
                showMiniChoices = !showMiniChoices;
                Find<ScrollViewer>("QuotaScroll").ScrollToTop();
                Render();
            };
            Find<Button>("QuotaDetect").Click += delegate
            {
                showMiniChoices = false;
                showDiagnostics = !showDiagnostics;
                Find<ScrollViewer>("QuotaScroll").ScrollToTop();
                if (showDiagnostics) PollQuota(true);
                Render();
            };
            Find<Button>("Prev").Click += delegate { Control(-1); };
            Find<Button>("Play").Click += delegate { Control(0); };
            Find<Button>("Next").Click += delegate { Control(1); };
            media = new Media();
            media.Updated += OnMediaUpdated;
            tray = new Forms.NotifyIcon();
            tray.Text = "FlowIsland · 单击显示 / 隐藏，右键设置";
            using (var icon = Program.Resource("app.ico")) tray.Icon = new System.Drawing.Icon(icon,16,16);
            tray.MouseUp += (s,e) =>
            {
                if (e.Button == Forms.MouseButtons.Right) OpenMenu();
                else if (e.Button == Forms.MouseButtons.Left) HideOrRestore();
            };
            tray.Visible = true;
            InitWave();
            if (!prefs.GlassVersion)
            {
                prefs.Theme = 1;
                prefs.GlassVersion = true;
                prefs.Save();
            }
            ApplyTheme();
        }

        bool HasMusic { get { return !String.IsNullOrWhiteSpace(title); } }
        bool Motion { get { return prefs.Motion && SystemParameters.ClientAreaAnimation; } }

        public void Switch(Scene next)
        {
            if (NoticeDemo || scene != next) ClearNotice();
            scene = next;
            sampleStarted = DateTime.UtcNow;
            panel = PanelMode.Mini;
            if (NoticeDemo) StartNoticeSample();
            localSample = hidden = paused = false;
            demoStep = 0;
            alertUntil = DateTime.MinValue;
            track = 0;
            if (scene == Scene.Live)
            {
                if (demoBar != null) demoBar.Close();
                demoBar = null;
                system.Refresh();
            }
            else ShowDemoBar();
            ticks = 0;
            Tick();
        }

        void Toggle(PanelMode next)
        {
            panel = panel == next ? PanelMode.Mini : next;
            Render();
        }

        void Control(int change)
        {
            if (scene == Scene.Pair || localSample)
            {
                if (change == 0) paused = !paused;
                else { track = (track + change + songs.Length) % songs.Length; paused = false; }
                if (localSample) Render();
                else Tick();
            }
            else if (scene == Scene.Live && prefs.Music && trackInfo != null &&
                     (trackInfo.Controls & Media.Command(change)) != 0)
            {
                pendingTrack = trackInfo;
                requestedChange = change;
                responseDeadline = DateTime.UtcNow.AddMilliseconds(1800);
                media.Control(trackInfo, change);
                DrawPlayer();
            }
        }

        string Volume
        {
            get
            {
                if (system.Volume < 0) return "";
                return system.Muted ? "已静音" : "音量 " + system.Volume + "%";
            }
        }

        string Power
        {
            get
            {
                if (system.Battery < 0) return "";
                return (system.Charging ? "充电中 " : system.PluggedIn ? "已接电 " : "电量 ") + system.Battery + "%";
            }
        }

        void OnMediaUpdated()
        {
            if (window.Dispatcher.HasShutdownStarted) return;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!prefs.Music || scene != Scene.Live || hidden || !window.IsVisible) return;
                ReadMedia();
                if (panel == PanelMode.Home || (panel == PanelMode.Mini && (VisibleMiniMask & MusicBit) != 0)) Render();
            }));
        }

        void ReadMedia()
        {
            trackInfo = media.Snapshot;
            title = trackInfo.Title;
            artist = trackInfo.Artist;
            playing = trackInfo.Playing;
        }

        void Live()
        {
            int oldVolume = system.Volume;
            bool muted = system.Muted;
            var pluggedIn = system.PluggedIn;
            system.Refresh();
            if (prefs.Alerts && panel == PanelMode.Mini && window.IsVisible)
            {
                string notice = null;
                if (oldVolume >= 0 && system.Volume >= 0 && (oldVolume != system.Volume || muted != system.Muted)) notice = Volume;
                if (system.Battery >= 0 && pluggedIn != system.PluggedIn) notice = Power;
                if (notice != null) { alert = notice; alertUntil = DateTime.UtcNow.AddSeconds(2); }
            }
            if (prefs.Music)
            {
                if (ticks % 2 == 0) media.Refresh();
                ReadMedia();
            }
            job = prefs.Tasks ? Job.Read() : null;
            RefreshActivities();
        }

        void SetPosition(int position)
        {
            if (dragging) CancelDrag();
            if (position == Preferences.Floating && prefs.FloatX == .5 && prefs.FloatY == 0)
                prefs.FloatX = DisplayInfo.Anchor(prefs.Position);
            prefs.Position = position;
        }

        void PlaceIsland()
        {
            displays.Place(window, prefs.Position, false, prefs.FloatX, prefs.FloatY);
        }

        public void Tick()
        {
            displays.Select(prefs.Display);
            if (demoBar != null) displays.Place(demoBar, 0, true);
            // Both windows share one foreground probe, including when only the pet opts out.
            bool previousFullscreen = fullscreen;
            fullscreen = !hidden && (prefs.AvoidFullscreen || (prefs.Pets && prefs.PetAvoidFullscreen))
                && detectFullscreen(displays.Bounds);
            bool avoid = hidden || (prefs.AvoidFullscreen && fullscreen);
            if (demoBar != null && demoBar.IsVisible == avoid)
            {
                if (avoid) demoBar.Hide();
                else demoBar.Show();
            }
            if (avoid || scene == Scene.Fullscreen)
            {
                StopHardware();
                outside.Watch(false);
                if (dragging) CancelDrag();
                if (window.IsVisible) window.Hide();
                SyncPets();
                localSample = false;
                panel = PanelMode.Mini;
                SetWave(false);
                return;
            }
            title = artist = "";
            trackInfo = null;
            playing = false;
            job = null;
            if (scene == Scene.Live) Live();
            if (scene == Scene.Burst && !secondSample && (DateTime.UtcNow - sampleStarted).TotalSeconds >= 2)
            {
                secondSample = true;
                PublishNotice("演示 · 消息", "第二条  ·  收到反馈", "评审意见已收到，下午一起讨论。");
            }
            if (scene == Scene.Live && prefs.Quotas) PollQuota(false);
            else if (panel == PanelMode.Quota) panel = PanelMode.Mini;
            if (scene == Scene.Pair)
            {
                title = songs[track];
                artist = artists[track];
                playing = !paused;
                job = new Job { Title = "FlowIsland.sln", Percent = 36 + demoStep / 2 };
                demoStep = (demoStep + 1) % 140;
                if (job.Percent > 100) job.Percent = 100;
            }
            if (panel == PanelMode.Task && job == null) panel = PanelMode.Mini;
            PlaceIsland();
            AdvanceNotices();
            if (!UnchangedMini()) Render();
            else if (previousFullscreen != fullscreen) SyncPets();
            if (!window.IsVisible)
            {
                window.Show();
                SyncPets();
            }
            ++ticks;
        }

        void AddDisplayMenu(Forms.ToolStripItemCollection items)
        {
            var display = new Forms.ToolStripMenuItem("显示器");
            var screens = DisplayLayout.List();
            bool found = Array.Exists(screens, s => s.Name == prefs.Display);
            display.DropDownItems.Add(Item("跟随主屏", () => Change(() => prefs.Display = ""), !found));
            foreach (var screen in screens)
            {
                string name = screen.Name;
                display.DropDownItems.Add(Item(screen.Label, () => Change(() => prefs.Display = name), prefs.Display == name));
            }
            items.Add(display);
        }

        public void Dispose()
        {
            if (pets != null) pets.Dispose();
            CancelInstallations();
            thermal.Dispose();
            StopHardware();
            outside.Dispose();
            SetWave(false);
            tray.Visible = false;
            if (menu != null) menu.Dispose();
            tray.Icon.Dispose();
            tray.Dispose();
            media.Updated -= OnMediaUpdated;
            media.Dispose();
            system.Dispose();
            if (downloads != null) downloads.Dispose();
            if (notices != null) notices.Dispose();
        }
    }
}
