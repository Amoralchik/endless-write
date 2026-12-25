using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Endless
{
    internal static class Native
    {
        internal const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_HOTKEY = 0x312, WM_INPUTLANGCHANGEREQUEST = 0x50;
        internal const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        internal const uint EVENT_SYSTEM_FOREGROUND = 3, EVENT_OBJECT_FOCUS = 0x8005;

        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyInfo { internal uint Vk, Scan, Flags, Time; internal UIntPtr Extra; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MonitorInfo { internal int Size; internal RECT Whole, Work; internal uint Flags; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT { internal int X, Y; internal POINT(int x, int y) { X = x; Y = y; } }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SIZE { internal int W, H; internal SIZE(int w, int h) { W = w; H = h; } }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MSG { internal IntPtr Window; internal uint Id; internal IntPtr W, L; internal uint Time; internal POINT Point; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct GuiThreadInfo
        {
            internal int Size, Flags;
            internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            internal RECT CaretRect;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyboardInput { internal ushort Vk, Scan; internal uint Flags, Time; internal UIntPtr Extra; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseInput { internal int X, Y; internal uint Data, Flags, Time; internal UIntPtr Extra; }

        [StructLayout(LayoutKind.Explicit)]
        internal struct InputUnion
        {
            [FieldOffset(0)] internal MouseInput Mouse; // Largest member: gives the union its real size.
            [FieldOffset(0)] internal KeyboardInput Key;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct INPUT { internal uint Type; internal InputUnion Data; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        internal struct BlendFunction { internal byte Op, Flags, Alpha, Format; }

        internal delegate IntPtr HookProc(int code, IntPtr message, ref KeyInfo info);
        internal delegate void WinEventProc(IntPtr hook, uint evt, IntPtr window, int obj, int child, uint thread, uint time);

        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, ref KeyInfo info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] internal static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", SetLastError = true)] internal static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] internal static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] internal static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] internal static extern int GetKeyboardLayoutList(int size, [Out] IntPtr[] layouts);
        [DllImport("user32.dll")] internal static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr layout);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out] char[] text, int size, uint flags, IntPtr layout);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll")] internal static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr window, ref POINT point);
        [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromPoint(POINT point, uint flags);
        [DllImport("shcore.dll")] internal static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll")] internal static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] internal static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] internal static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref POINT position, ref SIZE size, IntPtr source, ref POINT from, uint key, ref BlendFunction blend, uint flags);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int size);
        [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] internal static extern IntPtr GetTextTimeout(IntPtr window, uint message, IntPtr size, System.Text.StringBuilder text, uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] internal static extern IntPtr GetOpenClipboardWindow();
        [DllImport("user32.dll")] internal static extern bool PeekMessage(out MSG message, IntPtr window, uint min, uint max, uint remove);

        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window, out RECT area);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("shell32.dll")] internal static extern int SHQueryUserNotificationState(out int state);
        [DllImport("kernel32.dll")] internal static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] internal static extern bool QueryFullProcessImageName(IntPtr process, uint flags, System.Text.StringBuilder path, ref int size);
        [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);

        internal static GuiThreadInfo Gui()
        {
            GuiThreadInfo info = new GuiThreadInfo();
            info.Size = Marshal.SizeOf(typeof(GuiThreadInfo));
            GetGUIThreadInfo(0, ref info);
            return info;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HighContrastInfo { internal int Size; internal uint Flags; internal IntPtr Scheme; }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint action, int size, ref HighContrastInfo info, uint change);
        [DllImport("user32.dll")] private static extern int GetSysColor(int index);

        /// <summary>Whether a contrast theme is on. Asked anew each time, because .NET remembers old answers for a while.</summary>
        internal static bool HighContrast()
        {
            HighContrastInfo info = new HighContrastInfo();
            info.Size = Marshal.SizeOf(typeof(HighContrastInfo));
            return SystemParametersInfo(0x42, info.Size, ref info, 0) && (info.Flags & 1) != 0;
        }

        internal static Color SystemColour(int index)
        {
            int value = GetSysColor(index); // Blue, green, red.
            return Color.FromArgb(value & 255, value >> 8 & 255, value >> 16 & 255);
        }

        internal static float ScaleAt(Point point)
        {
            uint x, y;
            try
            {
                if (GetDpiForMonitor(MonitorFromPoint(new POINT(point.X, point.Y), 2), 0, out x, out y) == 0) return x / 96f;
            }
            catch (DllNotFoundException) { }
            return 1f;
        }
    }
}
