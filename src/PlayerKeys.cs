using System;
using System.Runtime.InteropServices;

namespace Island
{
    [Flags]
    internal enum PlaybackCommands { None = 0, Previous = 1, Toggle = 2, Next = 4, All = 7 }

    // Dedicated multimedia keys only. Ctrl+Alt+P, for example, can belong to
    // an unrelated app even if it is listed as the player's usual shortcut.
    internal static class PlayerKeys
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Key
        {
            internal ushort Code, Scan;
            internal uint Flags, Time;
            internal UIntPtr ExtraInfo;
        }
        // Windows x64 INPUT has a 32-byte union aligned to 8 bytes.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct Input
        {
            [FieldOffset(0)] internal uint Type;
            [FieldOffset(8)] internal Key Data;
        }

        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]
        static extern uint SendInput(uint count, Input[] keys, int size);

        internal static ushort Code(int change)
        {
            return change < 0 ? (ushort)0xB1 : change > 0 ? (ushort)0xB0 : (ushort)0xB3;
        }

        internal static bool Send(int change)
        {
            ushort key = Code(change);
            foreach (var held in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, key })
                if (GetAsyncKeyState(held) < 0) return false;
            var down = new Input { Type = 1, Data = new Key { Code = key, Flags = 1 } };
            var up = new Input { Type = 1, Data = new Key { Code = key, Flags = 3 } };
            int size = Marshal.SizeOf(typeof(Input));
            uint sent = SendInput(2, new[] { down, up }, size);
            if (sent == 1) SendInput(1, new[] { up }, size);
            return sent == 2;
        }
    }
}
