using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Island
{
    // A no-activate island never receives Deactivated when the user clicks
    // the already-active application. Watch only press events while expanded.
    internal sealed class OutsideClick : IDisposable
    {
        const int MouseLowLevel = 14;
        const int Left = 0x201, Right = 0x204, Middle = 0x207, Extra = 0x20B;
        delegate IntPtr MouseCallback(int code, IntPtr msg, IntPtr data);
        [DllImport("user32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        static extern IntPtr SetWindowsHookEx(int kind, MouseCallback callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr handle);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr handle,int code,IntPtr msg,IntPtr data);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(long point);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string module);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();

        readonly Dispatcher dispatcher;
        readonly Action fold;
        readonly MouseCallback callback;
        readonly uint ownPid = GetCurrentProcessId();
        IntPtr hook;
        int generation;
        bool queued;
#if TEST
        internal bool IgnoreDesktop;
#endif

        internal OutsideClick(Dispatcher dispatcher, Action fold)
        {
            this.dispatcher = dispatcher;
            this.fold = fold;
            callback = OnMouse;
        }

        internal void Watch(bool open)
        {
#if TEST
            if (IgnoreDesktop) return;
#endif
            if (!open) { Dispose(); return; }
            if (hook == IntPtr.Zero)
                hook = SetWindowsHookEx(MouseLowLevel, callback, GetModuleHandle(null), 0);
        }

        IntPtr OnMouse(int code, IntPtr msg, IntPtr data)
        {
            int kind = (int)msg;
            if (code == 0 && !queued && (kind == Left || kind == Right || kind == Middle || kind == Extra))
            {
                // MSLLHOOKSTRUCT starts with a POINT. Keep no pointer data.
                uint pid;
                GetWindowThreadProcessId(WindowFromPoint(Marshal.ReadInt64(data)), out pid);
                if (pid != ownPid && !dispatcher.HasShutdownStarted)
                {
                    queued = true;
                    int current = generation;
                    dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                    {
                        if (current != generation) return;
                        queued = false;
                        fold();
                    }));
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, msg, data);
        }

        public void Dispose()
        {
            if (hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
            generation++;
            queued = false;
        }
    }
}
