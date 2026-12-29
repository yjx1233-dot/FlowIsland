using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Island
{
    internal sealed partial class Host
    {
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hwnd);

        Forms.ContextMenuStrip menu;
        bool closingMenu;

        void HideOrRestore()
        {
            hidden = !hidden;
            Tick();
        }

        static Forms.ToolStripMenuItem Item(string name, Action action, bool selected = false)
        {
            var item = new Forms.ToolStripMenuItem(name) { Checked = selected };
            item.Click += delegate { action(); };
            return item;
        }

        void Change(Action change)
        {
            change();
            idleCached = false;
            prefs.Save();
            ApplyTheme();
            Tick();
        }

        Forms.ToolStripMenuItem PetPercentMenu(string title, int current, Action<int> assign)
        {
            var options = new Forms.ToolStripMenuItem(title);
            foreach (int percent in Preferences.PetPercents)
                options.DropDownItems.Add(Item(percent + "%", () => Change(() => assign(percent)), current == percent));
            return options;
        }

        void AddPetMenu(Forms.ToolStripItemCollection items)
        {
            items.Add(Item("萌宠", () => Change(() => prefs.Pets = !prefs.Pets), prefs.Pets));
            var settings = new Forms.ToolStripMenuItem("萌宠设置");
            var options = settings.DropDownItems;
            var current = PetCatalog.Resolve(prefs.PetId);
            if (PetCatalog.Names.Count > 1)
            {
                var choices = new Forms.ToolStripMenuItem("选择萌宠");
                foreach (var entry in PetCatalog.Names)
                {
                    var id = entry.Key;
                    choices.DropDownItems.Add(Item(entry.Value, () => Change(() => prefs.PetId = id), current == id));
                }
                options.Add(choices);
            }
            options.Add(Item("单人", () => Change(() => prefs.PetSolo = true), prefs.PetSolo));
            options.Add(Item("双人", () => Change(() => prefs.PetSolo = false), !prefs.PetSolo));
            options.Add(new Forms.ToolStripSeparator());
            options.Add(PetPercentMenu("大小", prefs.PetSize, n => prefs.PetSize = n));
            options.Add(PetPercentMenu("移动速度", prefs.PetSpeed, n => prefs.PetSpeed = n));
            options.Add(PetPercentMenu("动作频率", prefs.PetFrequency, n => prefs.PetFrequency = n));
            options.Add(new Forms.ToolStripSeparator());
            options.Add(Item("全屏自动隐藏", () => Change(() => prefs.PetAvoidFullscreen = !prefs.PetAvoidFullscreen),
                prefs.PetAvoidFullscreen));
            options.Add(Item("低功耗模式", () => Change(() => prefs.PetEco = !prefs.PetEco), prefs.PetEco));
            items.Add(settings);
            if (prefs.Pets && !prefs.PetSolo && current == "spider-duo") items.Add(Item("来场对打", StartPetDuel));
        }

        Forms.ToolStripMenuItem PositionMenu()
        {
            var position = new Forms.ToolStripMenuItem("顶部位置");
            string[] anchors = { "居中", "偏左", "偏右", "浮动" };
            for (int i = 0; i < anchors.Length; i++)
            {
                int index = i;
                var choice = Item(anchors[i], () => Change(() => SetPosition(index)), prefs.Position == index);
                if (index == Preferences.Floating) choice.ToolTipText = "按住主岛拖动，松开后记住位置";
                position.DropDownItems.Add(choice);
            }
            return position;
        }

        static Forms.NativeWindow CreateMenuAnchor()
        {
            var anchor = new Forms.NativeWindow();
            anchor.CreateHandle(new Forms.CreateParams
            {
                Style = unchecked((int)0x80000000),
                ExStyle = 0x00000080
            });
            return anchor;
        }

        static void ReleaseMenuAnchor(Forms.NativeWindow anchor)
        {
            if (anchor != null && anchor.Handle != IntPtr.Zero)
                anchor.DestroyHandle();
        }

        void DisposeMenu(Forms.ContextMenuStrip target, bool force)
        {
            if (target == null) return;
            if (ReferenceEquals(menu, target) && (force || !target.Visible)) menu = null;
            if (target.IsDisposed) return;
            if (!force && target.Visible) return;
            if (target.Visible)
            {
                closingMenu = true;
                try { target.Close(Forms.ToolStripDropDownCloseReason.CloseCalled); }
                finally { closingMenu = false; }
            }
            if (!target.IsDisposed) target.Dispose();
        }

        void OpenMenu()
        {
            if (window.Dispatcher.HasShutdownStarted || window.Dispatcher.HasShutdownFinished) return;
            var point = Forms.Cursor.Position;
            var previous = menu;
            menu = null;
            DisposeMenu(previous, true);

            Forms.NativeWindow anchor = null;
            Forms.ContextMenuStrip pending = null;
            try
            {
                anchor = CreateMenuAnchor();
                var strip = new Forms.ContextMenuStrip { ShowImageMargin = true };
                pending = strip;
                var menuAnchor = anchor;
                strip.Disposed += delegate
                {
                    if (ReferenceEquals(menu, strip)) menu = null;
                    ReleaseMenuAnchor(menuAnchor);
                };
                anchor = null;

                bool allowProgrammaticClose = false;
                strip.Closing += (s, e) =>
                {
                    if (!closingMenu && !allowProgrammaticClose &&
                        e.CloseReason == Forms.ToolStripDropDownCloseReason.CloseCalled)
                        e.Cancel = true;
                };
                strip.Closed += delegate
                {
                    if (window.Dispatcher.HasShutdownStarted || window.Dispatcher.HasShutdownFinished)
                    {
                        DisposeMenu(strip, true);
                        return;
                    }
                    window.Dispatcher.BeginInvoke(DispatcherPriority.Background,
                        new Action(() => DisposeMenu(strip, false)));
                };

                var items = strip.Items;
                items.Add(Item(hidden ? "显示灵动岛" : "隐藏灵动岛", HideOrRestore));
                items.Add(Item("打开总览", OpenHome));
                items.Add(Item("硬件监控", OpenHardware));
                items.Add(Item("组件管理", OpenTools));
                items.Add(Item("演示通知", () => Switch(Scene.LongNotice)));
                items.Add(Item("查看 Codex 和 Antigravity 额度", OpenQuotas));
                items.Add(Item(scene == Scene.Live ? "体验双岛演示" : "返回实时模式",
                    () => Switch(scene == Scene.Live ? Scene.Pair : Scene.Live)));
                items.Add(new Forms.ToolStripSeparator());
                var themes = new Forms.ToolStripMenuItem("外观");
                string[] colors = { "极简黑", "流光玻璃", "霓虹青" };
                for (int i = 0; i < colors.Length; i++)
                {
                    int index = i;
                    themes.DropDownItems.Add(Item(colors[i], () => Change(() => prefs.Theme = index), prefs.Theme == index));
                }
                items.Add(themes);
                AddPetMenu(items);
                items.Add(PositionMenu());
                AddDisplayMenu(items);
                var modules = new Forms.ToolStripMenuItem("实时信息");
                modules.DropDownItems.Add(Item("下载文件夹活动", () => Change(() => prefs.MonitorDownloads = !prefs.MonitorDownloads), prefs.MonitorDownloads));
                modules.DropDownItems.Add(Item("Windows 通知设置…", () => { Switch(Scene.Live); Navigate(PanelMode.Messages); }, notices != null));
                modules.DropDownItems.Add(Item("Codex 和 Antigravity 额度", () => Change(ToggleQuotaModule), prefs.Quotas));
                if (scene == Scene.Live)
                {
                    var mini = new Forms.ToolStripMenuItem("收起时显示（可多选）");
                    foreach (int index in MiniOrder)
                    {
                        if ((AvailableMiniMask & (1 << index)) == 0) continue;
                        int pick = index;
                        var item = Item(MiniLabels[pick], () => ToggleMini(pick), MiniChecked(pick));
                        item.Enabled = SelectedMiniMask != (1 << pick);
                        mini.DropDownItems.Add(item);
                    }
                    if (QuotaEnabled)
                    {
                        mini.DropDownItems.Add(new Forms.ToolStripSeparator());
                        mini.DropDownItems.Add(Item("选择额度周期和模型…", () =>
                        {
                            OpenQuotas();
                            showMiniChoices = true;
                            Render();
                        }));
                    }
                    modules.DropDownItems.Add(mini);
                }
                modules.DropDownItems.Add(Item("媒体播放", () => Change(() => prefs.Music = !prefs.Music), prefs.Music));
                modules.DropDownItems.Add(Item("任务进度", () => Change(() => prefs.Tasks = !prefs.Tasks), prefs.Tasks));
                modules.DropDownItems.Add(Item("音量和电源变化提示", () => Change(() => prefs.Alerts = !prefs.Alerts), prefs.Alerts));
                items.Add(modules);
                items.Add(Item("全屏自动隐藏", () => Change(() => prefs.AvoidFullscreen = !prefs.AvoidFullscreen), prefs.AvoidFullscreen));
                items.Add(Item("弹性动画和波形", () => Change(() => prefs.Motion = !prefs.Motion), prefs.Motion));
                items.Add(new Forms.ToolStripSeparator());
                items.Add(Item("退出 FlowIsland", () => Application.Current.Shutdown()));

                menu = strip;
                if (menuAnchor.Handle != IntPtr.Zero) SetForegroundWindow(menuAnchor.Handle);
                strip.Show(point);
                window.Dispatcher.BeginInvoke(DispatcherPriority.Input,
                    new Action(() => { allowProgrammaticClose = true; }));
                pending = null;
            }
            finally
            {
                if (pending != null) DisposeMenu(pending, true);
                ReleaseMenuAnchor(anchor);
            }
        }

        void ShowDemoBar()
        {
            if (demoBar == null)
            {
                demoBar = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = true,
                    Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false, ShowActivated = false, Topmost = true,
                    Width = 440, Height = 56, Title = "FlowIsland 演示"
                };
                demoBar.SourceInitialized += delegate { Desktop.NoActivate(new WindowInteropHelper(demoBar).Handle); };
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(new TextBlock
            {
                Text = NoticeDemo ? "通知演示" : "模拟演示", Foreground = Ink("#ADB3BE"), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4,0,14,0), FontSize = 12
            });
            string[] titles = { "返回实时", "空闲", "音乐 + 编译", "全屏", "隐藏正文", "长消息", "连续两条" };
            demoBar.Width = NoticeDemo ? 470 : 440;
            var options = NoticeDemo ? new[] { Scene.PrivateNotice, Scene.LongNotice, Scene.Burst, Scene.Live }
                                     : new[] { Scene.Idle, Scene.Pair, Scene.Fullscreen, Scene.Live };
            foreach (var option in options)
            {
                bool active = option == scene;
                var tab = new Border
                {
                    Padding = new Thickness(14,8,14,8), CornerRadius = new CornerRadius(17),
                    Background = active ? Ink("#64F2C0") : Brushes.Transparent, Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = titles[(int)option], FontSize = 13, FontWeight = FontWeights.Medium,
                        Foreground = active ? Brushes.Black : option == Scene.Live ? Ink("#64F2C0") : Brushes.White
                    }
                };
                tab.MouseLeftButtonUp += delegate { Switch(option); };
                tab.MouseEnter += delegate { if (!active) tab.Background = Ink("#2C3139"); };
                tab.MouseLeave += delegate { if (!active) tab.Background = Brushes.Transparent; };
                row.Children.Add(tab);
            }
            demoBar.Content = new Border
            {
                Background = Ink("#FA101115"), CornerRadius = new CornerRadius(28),
                BorderBrush = Ink("#42FFFFFF"), BorderThickness = new Thickness(1), Child = row
            };
        }
    }
}
