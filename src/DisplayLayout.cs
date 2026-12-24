using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Island
{
    // Native monitor rectangles are absolute physical pixels. Only DIP sizes
    // (including the demo toolbar's bottom margin) need a DPI conversion.
    internal sealed class DisplayInfo
    {
        internal string Name;
        internal Rectangle Bounds, Work;
        internal bool Primary;
        internal int Dpi;

        internal string Label
        {
            get
            {
                return Name.Replace(@"\\.\DISPLAY", "显示器 ") + (Primary ? " (主屏)" : "") +
                    "  " + Bounds.Width + "×" + Bounds.Height + " · " + Math.Round(Dpi * 100.0 / 96) + "%";
            }
        }

        internal static double Anchor(int index) { return index == 1 ? .26 : index == 2 ? .74 : .5; }

        internal Rectangle Frame(double width, double height, int anchor, bool bottom, out double fit)
        {
            double scale = Dpi / 96.0;
            fit = Math.Min(1, Math.Min(Work.Width / (width * scale), Work.Height / (height * scale)));
            int w = (int)Math.Round(width * scale * fit);
            int h = (int)Math.Round(height * scale * fit);
            double center = bottom ? .5 : Anchor(anchor);
            int x = (int)Math.Round(Work.Width * center - w * .5);
            int y = bottom ? Work.Height - h - (int)Math.Round(28 * scale) : 0;
            return new Rectangle(Work.Left + Math.Max(0, Math.Min(x, Work.Width - w)),
                Work.Top + Math.Max(0, y), w, h);
        }

        static int Clamp(int value, int min, int max)
        {
            return Math.Max(min, Math.Min(max, value));
        }

        // The transparent HWND is much larger than the compact island. Keep
        // both on-screen, letting the content move within the HWND at edges.
        internal Rectangle FloatFrame(Rectangle frame, int width, int height, int gap,
            double x, double y, out Rectangle visible)
        {
            if (!(x >= 0 && x <= 1)) x = .5;
            if (!(y >= 0 && y <= 1)) y = 0;
            double center = Work.Left + Work.Width * x;
            int top = Work.Top + (int)Math.Round(Work.Height * y);
            frame.X = Clamp((int)Math.Round(center - frame.Width * .5), Work.Left, Work.Right - frame.Width);
            frame.Y = Clamp(top - gap, Work.Top, Work.Bottom - frame.Height);
            int left = Clamp((int)Math.Round(center - width * .5), Work.Left + gap, Work.Right - gap - width);
            top = Clamp(top, Work.Top + gap, Work.Bottom - gap - height);
            visible = new Rectangle(left, top, width, height);
            return frame;
        }
    }

    internal sealed class DisplayLayout
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Rect
        {
            internal int Left, Top, Right, Bottom;
            internal Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfo
        {
            internal int Size;
            internal Rect Display, Work;
            internal int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] internal string Device;
        }

        delegate bool Visitor(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Visitor callback, IntPtr data);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);

        internal static void EnableDpi()
        {
            // The stand-alone .NET Framework compiler emits no target-framework attribute.
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            AppContext.SetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier2OrGreater", false);
            AppContext.SetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier3OrGreater", false);
        }

        internal static DisplayInfo[] List()
        {
            var displays = new List<DisplayInfo>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, dc, rect, data) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                if (!GetMonitorInfo(monitor, ref info)) return true;
                uint dpi, y;
                if (GetDpiForMonitor(monitor, 0, out dpi, out y) != 0 || dpi == 0) dpi = 96;
                var work = info.Work.Bounds;
                displays.Add(new DisplayInfo {
                    Name = info.Device, Primary = (info.Flags & 1) != 0, Dpi = (int)dpi,
                    Bounds = info.Display.Bounds,
                    Work = work.Width > 0 && work.Height > 0 ? work : info.Display.Bounds
                });
                return true;
            }, IntPtr.Zero);
            if (displays.Count == 0)
            {
                var primary = System.Windows.Forms.Screen.PrimaryScreen;
                displays.Add(new DisplayInfo { Name = primary.DeviceName, Primary = true, Dpi = 96,
                    Bounds = primary.Bounds, Work = primary.WorkingArea });
            }
            return displays.ToArray();
        }

        internal static DisplayInfo Resolve(DisplayInfo[] screens, string preference)
        {
            var primary = screens[0];
            foreach (var screen in screens)
            {
                if (screen.Primary) primary = screen;
                if (String.Equals(screen.Name, preference, StringComparison.OrdinalIgnoreCase)) return screen;
            }
            return primary;
        }

        DisplayInfo target;
        DisplayInfo[] screens;
        // WPF writes the physical, rounded window size back to Width and Height.
        // Keep the requested DIP dimensions while fitted to a small work area.
        sealed class View
        {
            internal IntPtr Handle;
            internal double Width, Height, Fit = 1;
            internal TranslateTransform Shift;
        }
        readonly ConditionalWeakTable<Window, View> views = new ConditionalWeakTable<Window, View>();
        readonly Func<DisplayInfo[]> enumerate;
        string requested;
        int lastCheck;
        bool stale;
        internal Rectangle Bounds { get { return target.Bounds; } }
        internal DisplayInfo Target { get { return target; } }

        internal DisplayInfo At(System.Drawing.Point cursor)
        {
            foreach (var screen in screens)
                if (screen.Bounds.Contains(cursor)) return screen;
            return target;
        }

        internal double ScaleFor(Window window, DisplayInfo screen)
        {
            View view;
            if (!views.TryGetValue(window, out view)) return screen.Dpi / 96.0;
            double fit;
            screen.Frame(view.Width, view.Height, 0, false, out fit);
            return screen.Dpi / 96.0 * fit;
        }

        internal DisplayLayout(Func<DisplayInfo[]> enumerate = null)
        {
            this.enumerate = enumerate ?? List;
        }

        internal void Select(string preference)
        {
            // The first window might not yet exist during fullscreen avoidance.
            // A slow fallback also covers missed system broadcasts during sleep.
            int now = Environment.TickCount;
            if (target != null && !stale && preference == requested && unchecked((uint)(now - lastCheck)) < 10000) return;
            screens = enumerate();
            target = Resolve(screens, preference);
            requested = preference;
            lastCheck = now;
            stale = false;
        }

        IntPtr Observe(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            // WM_DISPLAYCHANGE, WM_SETTINGCHANGE, WM_DPICHANGED. Allow WPF to apply
            // its own DPI transform before the next tick recenters the window.
            if (message == 0x007E || message == 0x001A || message == 0x02E0) stale = true;
            return IntPtr.Zero;
        }

        internal void Place(Window window, int position, bool bottom, double x = .5, double y = 0)
        {
            View view;
            if (!views.TryGetValue(window, out view))
            {
                view = new View { Width = window.Width, Height = window.Height };
                view.Handle = new WindowInteropHelper(window).EnsureHandle();
                HwndSource.FromHwnd(view.Handle).AddHook(Observe);
                views.Add(window, view);
            }
            if (Math.Abs(view.Width * view.Fit - window.Width) > 1) view.Width = window.Width;
            if (Math.Abs(view.Height * view.Fit - window.Height) > 1) view.Height = window.Height;
            double fit;
            Rectangle frame = target.Frame(view.Width, view.Height, position, bottom, out fit);
            if (view.Fit != fit)
            {
                view.Fit = fit;
                window.Width = view.Width * fit;
                window.Height = view.Height * fit;
            }
            var root = (FrameworkElement)window.Content;
            if (root.LayoutTransform.Value.M11 != fit)
                root.LayoutTransform = fit < 1 ? new ScaleTransform(fit, fit) : Transform.Identity;
            if (!bottom && position == Preferences.Floating)
            {
                double scale = target.Dpi / 96.0 * fit;
                int width = (int)Math.Round(root.ActualWidth * scale);
                int height = (int)Math.Round(root.ActualHeight * scale);
                Rectangle visible;
                frame = target.FloatFrame(frame, width, height, (int)Math.Round(6 * scale), x, y, out visible);
                if (view.Shift == null) root.RenderTransform = view.Shift = new TranslateTransform();
                view.Shift.X = (visible.X - frame.X + (width - frame.Width) * .5) / scale;
                view.Shift.Y = (visible.Y - frame.Y) / scale - root.Margin.Top / fit;
            }
            else if (view.Shift != null)
            {
                root.RenderTransform = Transform.Identity;
                view.Shift = null;
            }
            Rect current;
            if (GetWindowRect(view.Handle, out current) && (current.Left != frame.X || current.Top != frame.Y))
            {
                const int noSize = 1, noZOrder = 4, noActivate = 16;
                SetWindowPos(view.Handle, IntPtr.Zero, frame.X, frame.Y, 0, 0, noSize | noZOrder | noActivate);
            }
        }
    }
}
