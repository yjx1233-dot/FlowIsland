using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PixelPoint = System.Drawing.Point;
using Forms = System.Windows.Forms;

namespace Island
{
    internal sealed partial class Host
    {
        bool dragging;
        bool movingIsland;
        PixelPoint pressPixel;
        Vector grabOffset;
        double dragThreshold;
        Point origin;
        int axis;
        PanelMode? pressedTile;
        readonly TranslateTransform offset = new TranslateTransform();
        DateTime lastWheel;

        void SetupGestures()
        {
            shell.RenderTransform = offset;
            shell.PreviewMouseLeftButtonDown += (s,e) =>
            {
                pressedTile = null;
                for (var node = e.OriginalSource as DependencyObject; node != null && node != shell; node = VisualTreeHelper.GetParent(node))
                {
                    if (node is ButtonBase || node is Thumb || node is ScrollBar) return;
                    var hit = node as FrameworkElement;
                    if (hit == null) continue;
                    if (hit.Name == "CodexTile" || hit.Name == "GeminiTile")
                        pressedTile = QuotaEnabled ? PanelMode.Quota : PanelMode.Home;
                    if (hit.Name == "HardwareTile" && scene == Scene.Live) pressedTile = PanelMode.Hardware;
                }
                origin = e.GetPosition(window);
                axis = 0;
                if (prefs.Position == Preferences.Floating) BeginFloat(Forms.Cursor.Position);
                dragging = shell.CaptureMouse();
                e.Handled = dragging;
            };
            shell.MouseMove += (s,e) =>
            {
                if (!dragging)
                {
                    if (prefs.Theme == 1 && Motion)
                    {
                        var spot = (RadialGradientBrush)Find<Border>("Glint").Background;
                        if (spot.IsFrozen) Find<Border>("Glint").Background = spot = spot.Clone();
                        spot.GradientOrigin = spot.Center = new Point(e.GetPosition(shell).X / Math.Max(1,shell.ActualWidth),0);
                    }
                    return;
                }
                if (e.LeftButton != MouseButtonState.Pressed) { CancelDrag(); return; }
                if (prefs.Position == Preferences.Floating)
                {
                    MoveFloat(Forms.Cursor.Position);
                    return;
                }
                Vector delta = e.GetPosition(window) - origin;
                if (axis == 0) axis = LockAxis(delta);
                if (Motion && axis == 1) offset.X = 20 * Math.Tanh(delta.X/55);
                if (Motion && axis == 2) offset.Y = Math.Max(-5, 24 * Math.Tanh(delta.Y/60));
            };
            shell.PreviewMouseLeftButtonUp += (s,e) =>
            {
                if (!dragging) return;
                e.Handled = true;
                if (prefs.Position == Preferences.Floating)
                {
                    EndFloat(Forms.Cursor.Position);
                    return;
                }
                var delta = e.GetPosition(window) - origin;
                int locked = axis == 0 ? LockAxis(delta) : axis;
                CancelDrag();
                CommitGesture(delta, locked);
            };
            shell.LostMouseCapture += delegate { if (dragging) CancelDrag(); };
            shell.PreviewMouseWheel += (s,e) =>
            {
                if (dragging) { e.Handled = true; return; }
                if (panel == PanelMode.Quota && Find<ScrollViewer>("QuotaScroll").ScrollableHeight > 0) return;
                if (panel == PanelMode.Messages)
                {
                    var scroll = Find<ScrollViewer>("ActivityScroll");
                    if (scroll.IsMouseOver && scroll.ScrollableHeight > 0) return;
                }
                e.Handled = true;
                if ((DateTime.UtcNow-lastWheel).TotalMilliseconds < 200) return;
                lastWheel = DateTime.UtcNow;
                int step = e.Delta > 0 ? -1 : 1;
                if (panel == PanelMode.Mini && CanCycleMini && !Banner) CycleMini(step);
                else Cycle(step);
            };
        }

        void BeginFloat(PixelPoint cursor)
        {
            pressPixel = cursor;
            var root = (FrameworkElement)window.Content;
            // Grab the rendered point, including any shift imposed by screen edges.
            var point = root.PointFromScreen(new Point(cursor.X, cursor.Y));
            grabOffset = new Vector(point.X - root.ActualWidth / 2, point.Y);
            dragThreshold = Math.Max(3, SystemParameters.MinimumHorizontalDragDistance *
                displays.Target.Dpi / 96.0);
        }

        void MoveFloat(PixelPoint cursor)
        {
            if (!movingIsland)
            {
                if (Math.Max(Math.Abs(cursor.X - pressPixel.X), Math.Abs(cursor.Y - pressPixel.Y)) < dragThreshold)
                    return;
                movingIsland = true;
                shell.Cursor = Cursors.SizeAll;
            }
            // Mouse capture keeps working across monitors. Use desktop pixels
            // throughout so moving the window cannot feed back into the delta.
            var screen = displays.At(cursor);
            if (screen != displays.Target)
            {
                prefs.Display = screen.Name;
                displays.Select(prefs.Display);
                screen = displays.Target;
            }
            double scale = displays.ScaleFor(window, screen);
            var work = screen.Work;
            prefs.FloatX = Math.Max(0, Math.Min(1, (cursor.X - grabOffset.X * scale - work.Left) / work.Width));
            prefs.FloatY = Math.Max(0, Math.Min(1, (cursor.Y - grabOffset.Y * scale - work.Top) / work.Height));
            PlaceIsland();
        }

        void EndFloat(PixelPoint cursor)
        {
            MoveFloat(cursor);
            bool click = !movingIsland;
            CancelDrag();
            if (click) CommitGesture(new Vector(), 0);
        }

        static int LockAxis(Vector delta)
        {
            double x = Math.Abs(delta.X), y = Math.Abs(delta.Y);
            if (Math.Max(x,y) < 9) return 0;
            return x > y * 1.25 ? 1 : y > x * 1.25 ? 2 : 0;
        }

        void CommitGesture(Vector delta, int locked)
        {
            if (locked == 1 && Math.Abs(delta.X) >= 35) Cycle(delta.X < 0 ? 1 : -1);
            else if (locked == 2 && delta.Y >= 26) Navigate(PanelMode.Home);
            else if (locked == 2 && delta.Y <= -26)
            {
                if (Banner) DismissNotice();
                else Navigate(PanelMode.Mini);
            }
            else if (Math.Max(Math.Abs(delta.X),Math.Abs(delta.Y)) < 9 && locked == 0)
            {
                if (pressedTile.HasValue) Navigate(pressedTile.Value);
                else if (panel == PanelMode.Mini)
                    Navigate(Banner ? PanelMode.Messages : PanelMode.Home);
                else if (panel == PanelMode.Task) Navigate(PanelMode.Mini);
            }
        }

        void CancelDrag()
        {
            dragging = false;
            if (shell.IsMouseCaptured) shell.ReleaseMouseCapture();
            if (movingIsland)
            {
                movingIsland = false;
                shell.Cursor = Cursors.Hand;
                prefs.Save();
            }
            foreach (var property in new[]{TranslateTransform.XProperty,TranslateTransform.YProperty})
            {
                double current = (double)offset.GetValue(property);
                offset.SetValue(property,0.0);
                offset.BeginAnimation(property, Motion && current != 0 ?
                    Transition(new DoubleAnimation(current,0,TimeSpan.FromMilliseconds(235))
                    { EasingFunction = new BackEase { Amplitude = .24, EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop }) : null);
            }
        }

        void Cycle(int direction)
        {
            var pages = new List<PanelMode> { PanelMode.Home };
            if (scene == Scene.Live && prefs.Quotas) pages.Add(PanelMode.Quota);
            pages.Add(PanelMode.Transfers);
            pages.Add(PanelMode.Messages);
            if (scene == Scene.Live) pages.Add(PanelMode.Hardware);
            if (job != null) pages.Add(PanelMode.Task);
            int i = pages.IndexOf(panel);
            if (i < 0) i = direction > 0 ? -1 : 0;
            Navigate(pages[(i + direction + pages.Count) % pages.Count], direction);
        }

        void Navigate(PanelMode next, int direction = 0)
        {
            if (next == panel) return;
            panel = next;
            Render();
            if (Motion && direction != 0)
            {
                string key = DashboardOpen ? "Dashboard" : next == PanelMode.Quota ? "QuotaPanel" : "Card";
                FrameworkElement page = Find<FrameworkElement>(key);
                var translate = new TranslateTransform();
                page.RenderTransform = translate;
                translate.BeginAnimation(TranslateTransform.XProperty,
                    Transition(new DoubleAnimation(direction*32,0,TimeSpan.FromMilliseconds(245))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop }));
                Reveal(page,0);
            }
        }
    }
}
