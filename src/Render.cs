using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Island
{
    internal sealed partial class Host
    {
        int lastPercent = -2;
        bool wasExpanded, wasDual, wasQuota, wasDashboard;
        bool wasBanner, wasTools;
        string shownKey;
        int renderedCodex, renderedAgy;
        bool idleCached, renderedQuotas;
        DateTime validUntil;

        bool IdleMini()
        {
            int mask = VisibleMiniMask;
            if ((mask & (CpuBit | RamBit | GpuBit)) != 0) return false;
            return scene == Scene.Live && panel == PanelMode.Mini && ((mask & MusicBit) == 0 || !HasMusic) && job == null &&
                !Downloading && !Banner && (!prefs.Alerts || DateTime.UtcNow >= alertUntil);
        }

        bool UnchangedMini()
        {
            return idleCached && window.IsVisible && ticks > 0 && renderedQuotas == QuotaEnabled &&
                renderedCodex == codex.Version && renderedAgy == agy.Version && DateTime.UtcNow < validUntil && IdleMini();
        }

        void CacheMini()
        {
            idleCached = IdleMini();
            if (!idleCached) return;
            renderedQuotas = QuotaEnabled;
            renderedCodex = codex.Version;
            renderedAgy = agy.Version;
            var now = DateTime.UtcNow;
            validUntil = now.Date.AddHours(now.Hour).AddMinutes(now.Minute + 1);
            if (!QuotaEnabled) return;
            foreach (var feed in new[] { codex, agy })
            {
                if (!Detecting(feed)) continue;
                var row = MiniRow(feed);
                if (row == null) continue;
                var reset = row.ResetUtc;
                if (reset > now && reset < validUntil) validUntil = reset.Value;
                var expiry = row.Snapshot ? row.ObservedUtc.AddMinutes(10) : row.ObservedUtc.AddHours(24);
                if (expiry > now && expiry < validUntil) validUntil = expiry;
            }
        }

        static T Transition<T>(T timeline) where T : Timeline
        {
            // Let WPF synchronize short transitions to the desktop refresh rate.
            timeline.Freeze();
            return timeline;
        }

        static Brush Ink(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        void ApplyTheme()
        {
            bool glass = prefs.Theme == 1, neon = prefs.Theme == 2;
            window.Resources["Accent"] = Ink(glass ? "#87F6DE" : neon ? "#50F7FF" : "#64F2C0");
            shell.Background = satellite.Background = glass ? (Brush)window.Resources["Frost"] : Ink(neon ? "#08091C" : "#000000");
            shell.BorderBrush = satellite.BorderBrush = glass ? (Brush)window.Resources["Rim"] : Ink(neon ? "#A150F7FF" : "#30FFFFFF");
            ShowPart("Glint",glass);
        }

        void InitWave()
        {
            foreach (int h in new[]{6, 13, 18, 10, 15, 7})
            {
                var bar = new Border
                {
                    Width = 2.5, Height = h, CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(.9,0,.9,0), RenderTransformOrigin = new Point(.5,.5),
                    RenderTransform = new ScaleTransform(1,1)
                };
                bar.SetResourceReference(Border.BackgroundProperty, "Accent");
                Find<StackPanel>("Wave").Children.Add(bar);
            }
        }

        void SetWave(bool enabled)
        {
            if (enabled == animateWave) return;
            animateWave = enabled;
            int i = 0;
            foreach (Border bar in Find<StackPanel>("Wave").Children)
            {
                var transform = (ScaleTransform)bar.RenderTransform;
                DoubleAnimation pulse = null;
                if (enabled)
                {
                    pulse = new DoubleAnimation(1, .28, TimeSpan.FromMilliseconds(280 + (i * 89 % 205)))
                    {
                        AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                    };
                    Timeline.SetDesiredFrameRate(pulse, 24);
                }
                transform.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
                ++i;
            }
        }

        void Resize(DependencyProperty property, double target)
        {
            double current = (double)shell.GetValue(property);
            if ((double)shell.GetAnimationBaseValue(property) == target) return;
            shell.SetValue(property, target);
            if (!Motion || !window.IsVisible) { shell.BeginAnimation(property, null); return; }
            var transition = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(target > current ? 280 : 205))
            {
                EasingFunction = target > current
                    ? (IEasingFunction)new BackEase { Amplitude = .24, EasingMode = EasingMode.EaseOut }
                    : new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            shell.BeginAnimation(property, Transition(transition));
        }

        void Reveal(FrameworkElement node, int delay)
        {
            node.BeginAnimation(UIElement.OpacityProperty, Motion && window.IsVisible
                ? Transition(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
                  { BeginTime = TimeSpan.FromMilliseconds(delay), FillBehavior = FillBehavior.Stop }) : null);
        }

        void Render()
        {
            if (panel != PanelMode.Home || HasMusic || !prefs.Music) localSample = false;
            bool expanded = panel != PanelMode.Mini;
            if (expanded) bannerUntil = DateTime.MinValue;
            if (panel == PanelMode.Messages) pendingRead = false;
            CacheMini();
            bool dual = job != null && (HasMusic || (scene == Scene.Live && SelectedMiniMask != MusicBit));
            bool banner = !expanded && Banner;
            outside.Watch(expanded || banner);
            DrawPopup(banner);
            if (banner && (!wasBanner || shownKey != currentKey)) Reveal(Find<Grid>("Popup"),0);
            shownKey = banner ? currentKey : "";
            wasBanner = banner;
            SyncPets();
            bool download = !expanded && !banner && Downloading;
            bool notice = !expanded && (banner || download || (prefs.Alerts && DateTime.UtcNow < alertUntil));
            int mask = !expanded && !notice && scene == Scene.Live ? VisibleMiniMask : 0;
            bool paged = MiniCount(mask) > 1 && MiniCount(SelectedMiniMask) > 5;
            bool summary = mask != 0 && (mask & LocalBits) == 0 && !paged;
            bool combined = !summary && MiniCount(mask) > 1;
            bool standardMini = !expanded && !notice && !summary && !combined;
            bool meters = (mask & (CpuBit | RamBit | GpuBit)) != 0;
            bool compactWorker = (mask & (CpuBit | GpuBit)) != 0;
            bool cpuOnly = compactWorker && (mask & GpuBit) == 0;
            bool fullWorker = scene == Scene.Live && (panel == PanelMode.Hardware || panel == PanelMode.Home);
            if (hardware != null && ((!compactWorker && !fullWorker) || hardware.CpuOnly != cpuOnly)) StopHardware();
            if (compactWorker && hardware == null) StartHardware(cpuOnly);
            bool musicMode = standardMini && (mask == MusicBit || scene != Scene.Live);
            bool showMusic = musicMode && HasMusic;
            bool jobOnly = musicMode && !HasMusic && job != null && !dual;
            bool emptyMusic = musicMode && !HasMusic && !jobOnly && scene == Scene.Live && prefs.Quotas;
            bool idle = standardMini && !showMusic && !jobOnly && !meters && !emptyMusic;
            bool quota = panel == PanelMode.Quota;
            bool tools = panel == PanelMode.Tools;
            bool fullCard = quota || tools;
            if (!quota) showDiagnostics = showMiniChoices = false;
            ShowPart("Satellite", dual);
            ShowPart("Mini", !expanded && !summary && !banner && !combined);
            ShowPart("MiniStrip", combined);
            ShowPart("Card", expanded && !fullCard && !DashboardOpen);
            ShowPart("ToolsPanel", tools);
            ShowPart("Dashboard", DashboardOpen);
            ShowPart("QuotaPanel", quota);
            ShowPart("QuotaMini", summary);
            ShowPart("OpenQuota", scene == Scene.Live && prefs.Quotas);
            ShowPart("Cover", showMusic);
            ShowPart("Wave", showMusic);
            ShowPart("Mark", !showMusic);
            if (dual && !wasDual) Reveal(satellite, 0);
            if (wasExpanded != expanded || wasQuota != quota || wasDashboard != DashboardOpen || wasTools != tools)
                Reveal(Find<FrameworkElement>(DashboardOpen ? "Dashboard" : quota ? "QuotaPanel" : tools ? "ToolsPanel" : expanded ? "Card" : summary ? "QuotaMini" : combined ? "MiniStrip" : "Mini"), 0);
            wasTools = tools;
            wasDashboard = DashboardOpen;
            wasQuota = quota;
            wasExpanded = expanded;
            wasDual = dual;
            SetWave(showMusic && playing && Motion);
            if (quota || summary) RenderQuota(quota);
            double stripWidth = combined ? DrawCombinedMini(mask, paged) : mask == QuotaBits ? 322 : mask == CodexBit ? 168 : 196;
            Resize(FrameworkElement.WidthProperty, DashboardOpen ? 396 : fullCard ? 390 : expanded ? 364 : banner ? 380 : download ? 342 : summary || combined ? stripWidth : idle ? 100 : notice ? 144 : emptyMusic ? 172 : 232);
            Resize(FrameworkElement.HeightProperty, DashboardOpen ? 390 : quota ? Find<Grid>("QuotaPanel").Height + 34 : tools ? 348 : expanded ? 174 : banner ? noticeText == "" ? 100 : 120 : summary || combined ? 34 : idle ? 30 : 40);
            string time = DateTime.Now.ToString("HH:mm");
            string progress = job == null ? "" : job.Percent < 0 ? "失败" : job.Percent + "%";
            Label("Summary", banner || summary || combined ? "" :
                download ? (downloads.Completed ? "✓  " : "↓  ") + DownloadStatus + "   " + downloads.Name :
                notice ? alert : meters ? MiniReading(mask, false) : showMusic ? title : jobOnly ? progress + "   " + job.Title :
                emptyMusic ? (prefs.Music ? "暂无播放" : "媒体已关闭") : time);
            Find<TextBlock>("Summary").ToolTip = showMusic ? title : null;
            if (job != null) DrawRing(job.Percent);
            if (tools) { DrawTools(); return; }
            if (DashboardOpen) { DrawDashboard(); return; }
            if (quota) return;

            if (panel != PanelMode.Task || job == null) return;
            Label("TitleLine", job.Title);
            Find<TextBlock>("TitleLine").ToolTip = job.Title;
            Label("Detail", job.Percent < 0 ? "任务失败" : job.Finished ? "任务完成" :
                scene == Scene.Pair ? "正在编译 · Release x64" : "任务进行中");
            Label("Percent", progress);
            Find<Border>("Fill").Width = Math.Max(0,job.Percent) * 2.66;
            string status = Volume + (Power.Length > 0 && Volume.Length > 0 ? "    ·    " : "") + Power;
            Label("StatusLine", scene != Scene.Live ? "演示模式  ·  模拟数据" : status == "" ? "FlowIsland" : status);
            Label("Tag", time);
        }

        void DrawRing(int percent)
        {
            if (lastPercent == percent) return;
            lastPercent = percent;
            Label("TaskGlyph", percent < 0 ? "!" : percent == 100 ? "✓" : ">_");
            var arc = Find<Path>("Arc");
            satellite.ToolTip = "查看任务 · " + (percent < 0 ? "失败" : percent + "%");
            if (percent == 0) { arc.Data = null; return; }
            if (percent == -1 || percent == 100) { arc.Data = new EllipseGeometry(new Point(13,13),11.75,11.75); return; }
            double angle = percent * Math.PI / 50;
            var path = new StreamGeometry();
            using (var context = path.Open())
            {
                context.BeginFigure(new Point(13,1.25),false,false);
                context.ArcTo(new Point(13+11.75*Math.Sin(angle),13-11.75*Math.Cos(angle)),
                    new Size(11.75,11.75),0,percent>50,SweepDirection.Clockwise,true,false);
            }
            path.Freeze();
            arc.Data = path;
        }
    }
}
