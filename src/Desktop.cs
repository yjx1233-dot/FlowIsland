using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace Island
{
    internal static class Desktop
    {
        private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        private const long WS_CAPTION = 0x00C00000;
        private const long WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;

        internal static bool Fullscreen(Rectangle display)
        {
            IntPtr hwnd = GetForegroundWindow();
            uint owner;
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd) ||
                GetWindowThreadProcessId(hwnd, out owner) == 0 || owner == GetCurrentProcessId())
                return false;

            // Maximized frames can extend past the screen. Compare the client
            // area against the selected physical display, including the taskbar.
            Rect area;
            if (!GetClientRect(hwnd, out area)) return false;
            if (area.Right < display.Width || area.Bottom < display.Height)
                return false;

            // A zero displacement is expected at the primary origin (0, 0).
            SetLastError(0);
            if (MapWindowPoints(hwnd, IntPtr.Zero, ref area, 2) == 0 &&
                Marshal.GetLastWin32Error() != 0) return false;
            if (!Covers(Rectangle.FromLTRB(area.Left, area.Top, area.Right, area.Bottom), display))
                return false;

            // Custom title bars may use the entire client area when maximized.
            if (IsZoomed(hwnd) && (GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64() & WS_CAPTION) == WS_CAPTION)
                return false;

            var name = new StringBuilder(256);
            if (GetClassName(hwnd, name, name.Capacity) == 0) return false;
            switch (name.ToString())
            {
                case "Progman":
                case "WorkerW":
                case "Shell_TrayWnd":
                case "Shell_SecondaryTrayWnd":
                    return false;
                default:
                    return true;
            }
        }

        internal static bool Covers(Rectangle client, Rectangle display)
        {
            return display.Width > 0 && display.Height > 0 && client.Contains(display);
        }

        internal static void NoActivate(IntPtr hwnd)
        {
            uint owner;
            if (hwnd == IntPtr.Zero || GetWindowThreadProcessId(hwnd, out owner) == 0 ||
                owner != GetCurrentProcessId()) return;

            SetLastError(0);
            long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if (style == 0 && Marshal.GetLastWin32Error() != 0) return;
            long updated = style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            if (updated != style)
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(updated));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Rect rect, uint points);
        [DllImport("kernel32.dll")]
        private static extern void SetLastError(uint error);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    }
}
