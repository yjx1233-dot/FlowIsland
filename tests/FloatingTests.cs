using System;
using System.Windows;
using PixelPoint = System.Drawing.Point;

namespace Island
{
    internal sealed partial class Host
    {
        // Opt-in: allow an actual mouse drag on an isolated, discoverable
        // taskbar window. The normal smoke run also tests no-activate styling.
        internal void InteractiveDrag()
        {
            window.ShowInTaskbar = true;
            window.Title = "FlowIsland · 浮动测试";
            prefs.Music = prefs.Quotas = prefs.Alerts = prefs.MonitorDownloads = prefs.AvoidFullscreen = false;
            SetPosition(Preferences.Floating);
            prefs.FloatY = .25;
            Switch(Scene.Live);
            Pump(300);
            var before = FloatGrip();
            var end = DateTime.UtcNow.AddSeconds(90);
            while (DateTime.UtcNow < end && Preferences.Load().Position != Preferences.Floating)
            {
                Pump(250);
                Tick();
            }
            var after = FloatGrip();
            Check(!dragging && !movingIsland && panel == PanelMode.Mini && before != after &&
                Preferences.Load().Position == Preferences.Floating, "physical drag moves and saves without opening");
            Pump(2400);
            Tick();
            Check(FloatGrip() == after, "released position survives refresh");
        }

        // Drive the same gesture methods as the capture handlers without
        // moving the user's mouse or changing their real preferences.
        PixelPoint FloatGrip()
        {
            window.UpdateLayout();
            Point p = shell.PointToScreen(new Point(shell.ActualWidth * .3, 12));
            return new PixelPoint((int)Math.Round(p.X), (int)Math.Round(p.Y));
        }

        void CheckFloatingIsland()
        {
            var root = (FrameworkElement)window.Content;
            var work = displays.Target.Work;
            var start = FloatGrip();
            using (var options = PositionMenu())
            {
                Check(options.Text == "顶部位置" && options.DropDownItems.Count == 4 &&
                    options.DropDownItems[3].Text == "浮动", "floating option follows fixed anchors");
                options.DropDownItems[3].PerformClick();
            }
            using (var options = PositionMenu())
                Check(((System.Windows.Forms.ToolStripMenuItem)options.DropDownItems[3]).Checked &&
                    !((System.Windows.Forms.ToolStripMenuItem)options.DropDownItems[2]).Checked,
                    "position menu marks only the current selection");
            var grip = FloatGrip();
            Check(Math.Abs(grip.X - start.X) <= 2 && Math.Abs(grip.Y - start.Y) <= 2,
                "first float keeps fixed side position");
            var corner = new PixelPoint(work.Right - 1, work.Bottom - 1);
            pressedTile = null;
            BeginFloat(grip);
            MoveFloat(corner);
            Tick();
            Check(movingIsland && Preferences.Load().FloatY == 0, "drag survives tick without writing settings");
            EndFloat(corner);
            var mini = FloatGrip();
            var saved = Preferences.Load();
            Check(!movingIsland && panel == PanelMode.Mini && saved.Position == Preferences.Floating &&
                saved.FloatX > .9 && saved.FloatY > .8, "drag persists on release without activating overview");
            double gap = 6 * displays.ScaleFor(window, displays.Target);
            Action<string> atCorner = test =>
            {
                window.UpdateLayout();
                var edge = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
                Check(Math.Abs(work.Right - edge.X - gap) <= 2 && Math.Abs(work.Bottom - edge.Y - gap) <= 2, test);
            };
            atCorner("compact dual island can reach the bottom right");
            prefs.Motion = true;
            BeginFloat(mini);
            EndFloat(new PixelPoint(mini.X + 1, mini.Y + 1));
            Pump(390);
            Check(panel == PanelMode.Home, "slight pointer jitter still opens overview");
            atCorner("expanded panel and satellite stay clear of taskbar");
            Click("HomeFold");
            Pump(330);
            Check(FloatGrip() == mini, "fold restores the compact point after expansion");
            HideOrRestore();
            HideOrRestore();
            Check(FloatGrip() == mini, "hide and restore retain floating coordinates");
            BeginFloat(mini);
            MoveFloat(new PixelPoint(mini.X - 60, mini.Y - 75));
            EndFloat(mini);
            Check(panel == PanelMode.Mini, "drag returning to its origin cannot become a click");
            Navigate(PanelMode.Home);
            Pump(380);
            var page = FloatGrip();
            var next = new PixelPoint(work.Left + work.Width / 2, work.Top + work.Height / 3);
            BeginFloat(page);
            EndFloat(next);
            var after = FloatGrip();
            Check(panel == PanelMode.Home && Math.Abs(after.X - next.X) <= 2 && Math.Abs(after.Y - next.Y) <= 2,
                "expanded drag tracks actual grab point from clamped edge");
            using (var options = PositionMenu()) options.DropDownItems[0].PerformClick();
            Click("HomeFold");
            Pump(320);
            var fixedTop = root.PointToScreen(new Point(root.ActualWidth * .5, 0));
            Check(Math.Abs(fixedTop.X - work.Left - work.Width * .5) <= 2 &&
                Math.Abs(fixedTop.Y - work.Top - gap) <= 2, "fixed mode removes floating offsets");
            Change(() => SetPosition(Preferences.Floating));
            Navigate(PanelMode.Home);
            Pump(380);
            Check(FloatGrip() == after, "floating resumes last position after switching modes");
        }
    }
}
