using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Island
{
    internal static class DisplayTests
    {
        [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

        static void Require(bool ok, string test)
        {
            if (!ok) throw new Exception("Display test failed: " + test);
        }

        static Rectangle CheckFloating(DisplayInfo screen, int width, int height, double x, double y)
        {
            double fit;
            var frame = screen.Frame(512,432,0,false,out fit);
            double scale = screen.Dpi / 96.0 * fit;
            int gap = (int)Math.Round(6 * scale);
            width = (int)Math.Round(width * scale);
            height = (int)Math.Round(height * scale);
            Rectangle visible;
            var moved = screen.FloatFrame(frame, width, height, gap, x, y, out visible);
            var safe = Rectangle.Inflate(screen.Work, -gap, -gap);
            Require(moved.Size == frame.Size && screen.Work.Contains(moved) && moved.Contains(visible),
                "floating window contains island on " + screen.Name);
            Require(visible.Size == new Size(width,height) && safe.Contains(visible),
                "floating content clears work area edges on " + screen.Name);
            if (x == 0) Require(visible.Left == safe.Left && visible.Top == safe.Top, "reach top left");
            else if (y == 1) Require(visible.Right == safe.Right && visible.Bottom == safe.Bottom, "reach bottom right");
            else Require(Math.Abs(visible.Left + width * .5 - screen.Work.Left - screen.Work.Width * x) <= 1 &&
                Math.Abs(visible.Top - screen.Work.Top - screen.Work.Height * y) <= 1, "floating center and top");
            return visible;
        }

        // No visible window, no changes to Windows' resolution or scaling.
        static void CheckNative(DisplayInfo[] hardware)
        {
            var primary = DisplayLayout.Resolve(hardware, "");
            var tiny = new DisplayInfo { Name = "fit-test", Bounds = primary.Bounds, Dpi = primary.Dpi,
                Work = new Rectangle(primary.Work.X, primary.Work.Y, 410, 300) };
            var candidates = new DisplayInfo[hardware.Length + 1];
            hardware.CopyTo(candidates, 1);
            candidates[0] = tiny;
            var layout = new DisplayLayout(() => candidates);
            var window = new System.Windows.Window { Width = 512, Height = 432,
                WindowStyle = System.Windows.WindowStyle.None, ResizeMode = System.Windows.ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, AllowsTransparency = true,
                Content = new System.Windows.Controls.StackPanel() };
            try
            {
                int changes = 0;
                var handle = new WindowInteropHelper(window).EnsureHandle();
                HwndSource.FromHwnd(handle).AddHook(delegate(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
                {
                    if (message == 3 || message == 5) changes++; // WM_MOVE or WM_SIZE
                    return IntPtr.Zero;
                });
                foreach (var screen in candidates)
                {
                    layout.Select(screen.Name);
                    for (int anchor = 0; anchor < 3; anchor++)
                    {
                        layout.Place(window, anchor, false);
                        window.Dispatcher.Invoke(new Action(window.UpdateLayout), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        layout.Place(window, anchor, false);
                        int settled = changes;
                        for (int i = 0; i < 100; i++) layout.Place(window, anchor, false);
                        Require(changes == settled, "no repeated WM_SIZE or WM_MOVE");
                        double fit;
                        var frame = screen.Frame(512, 432, anchor, false, out fit);
                        Rect actual;
                        Require(!window.IsVisible && GetDpiForWindow(handle) == screen.Dpi, "hidden HWND DPI");
                        Require(GetWindowRect(handle, out actual) && Math.Abs(frame.X - actual.Left) <= 1 &&
                            Math.Abs(frame.Y - actual.Top) <= 1 && Math.Abs(frame.Width - actual.Right + actual.Left) <= 1 &&
                            Math.Abs(frame.Height - actual.Bottom + actual.Top) <= 1, "hidden HWND " + screen.Name);
                        Require(((System.Windows.FrameworkElement)window.Content).LayoutTransform.Value.M11 == fit,
                            "stable content scaling after resize");
                    }
                }
            }
            finally { window.Close(); }
            Console.WriteLine("PASS hidden HWND, small work area fit and restore, 100 stable ticks per anchor");
        }

        internal static void Run()
        {
            var primary = new DisplayInfo { Name = "A", Dpi = 96, Primary = true,
                Bounds = new Rectangle(0,0,1920,1080), Work = new Rectangle(0,0,1920,1040) };
            var left = new DisplayInfo { Name = "B", Dpi = 120,
                Bounds = new Rectangle(-2560,-200,2560,1440), Work = new Rectangle(-2480,-200,2480,1440) };
            var above = new DisplayInfo { Name = "C", Dpi = 144,
                Bounds = new Rectangle(0,-2160,3840,2160), Work = new Rectangle(0,-2088,3840,2088) };
            var portrait = new DisplayInfo { Name = "D", Dpi = 192,
                Bounds = new Rectangle(1920,0,2160,3840), Work = new Rectangle(1920,0,2160,3744) };
            var tiny = new DisplayInfo { Name = "E", Dpi = 192,
                Bounds = new Rectangle(4080,0,800,600), Work = new Rectangle(4080,0,800,552) };
            var screens = new[] { left, primary, above, portrait, tiny };
            Require(DisplayLayout.Resolve(screens, "") == primary, "primary is not necessarily first");
            Require(DisplayLayout.Resolve(screens, "b") == left, "preferred monitor");
            Require(DisplayLayout.Resolve(new[] { above, primary }, "B") == primary, "unplug fallback");
            Require(DisplayLayout.Resolve(screens, "B") == left, "reconnect restores target");
            var floating = new DisplayLayout(() => screens);
            floating.Select("");
            Require(floating.At(new Point(-500,-10)) == left && floating.At(new Point(25,-10)) == above &&
                floating.At(new Point(1920,0)) == portrait && floating.At(new Point(100,200)) == primary,
                "floating cursor can select adjacent monitors");
            Require(floating.At(new Point(-4000,4500)) == primary, "retain monitor across desktop gaps");
            Require(!Desktop.Covers(primary.Bounds, left.Bounds), "fullscreen elsewhere");
            Require(!Desktop.Covers(above.Work, above.Bounds), "maximized non-fullscreen");
            Require(Desktop.Covers(left.Bounds, left.Bounds), "negative origin fullscreen");
            Require(Desktop.Covers(Rectangle.Union(primary.Bounds, left.Bounds), left.Bounds), "spanning fullscreen");
            double fit;
            Require(left.Frame(512,432,0,false,out fit) == new Rectangle(-1560,-200,640,540), "125% absolute pixels");
            Require(above.Frame(512,432,0,false,out fit) == new Rectangle(1536,-2088,768,648), "150% top taskbar");
            Require(portrait.Frame(470,56,0,true,out fit) == new Rectangle(2530,3576,940,112), "200% demo inset");
            foreach (var screen in screens)
            {
                var center = screen.Frame(512,432,0,false,out fit);
                Require((screen == tiny) == (fit < 1), "scale only on small screens");
                var near = screen.Frame(512,432,1,false,out fit);
                var far = screen.Frame(512,432,2,false,out fit);
                var demo = screen.Frame(470,56,0,true,out fit);
                Require(near.X <= center.X && center.X <= far.X && screen.Work.Contains(near) &&
                    screen.Work.Contains(far) && screen.Work.Contains(demo), "all anchors inside " + screen.Name);
            }
            Console.WriteLine("PASS simulated 100/125/150/200% displays, hotplug, offsets, anchors, fit and fullscreen");
            foreach (var screen in screens)
            {
                CheckFloating(screen, 322, 34, .5, .25);
                CheckFloating(screen, 100, 30, 0, 0);
                var mini = CheckFloating(screen, 322, 34, .99, 1);
                var dual = CheckFloating(screen, 396 + 46, 390, .99, 1);
                Require(dual.Contains(mini) && CheckFloating(screen, 322, 34, .99, 1) == mini,
                    "floating expansion and collapse on " + screen.Name);
            }
            Console.WriteLine("PASS floating anchors, reachable corners, dual island and collapse at mixed DPI");

            var hardware = DisplayLayout.List();
            Require(AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), new IntPtr(-4)), "PerMonitorV2 manifest");
            Require(DisplayLayout.Resolve(hardware, "").Primary, "physical primary");
            foreach (var screen in hardware)
            {
                Require(screen.Bounds.Contains(screen.Work) && screen.Dpi > 0, "physical geometry");
                Console.WriteLine("PASS live PerMonitorV2 " + screen.Label + " " + screen.Work);
            }
            CheckNative(hardware);
        }
    }
}
