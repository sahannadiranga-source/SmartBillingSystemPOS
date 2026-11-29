using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace POSGardenia.Services
{
    // One screen, in device pixels.
    public record ScreenArea(int Left, int Top, int Width, int Height, bool IsPrimary);

    // Lists the screens connected to this computer (the customer display uses the one that is not the main screen).
    public static class ScreenInfo
    {
        public static List<ScreenArea> GetScreens()
        {
            var screens = new List<ScreenArea>();

            MonitorEnumProc callback = (IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfo(monitor, ref info))
                {
                    screens.Add(new ScreenArea(
                        info.Monitor.Left, info.Monitor.Top,
                        info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top,
                        (info.Flags & MonitorInfoPrimary) != 0));
                }
                return true;
            };

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            return screens;
        }

        // Puts a window exactly over a screen.
        public static void PlaceWindow(IntPtr handle, ScreenArea screen)
        {
            SetWindowPos(handle, IntPtr.Zero, screen.Left, screen.Top, screen.Width, screen.Height, SwpNoZOrder | SwpNoActivate);
        }

        // The customer display must never take a tap or the focus: touches go straight through it.
        public static void MakeUntouchable(IntPtr handle)
        {
            int style = GetWindowLong(handle, GwlExStyle);
            SetWindowLong(handle, GwlExStyle, style | WsExTransparent | WsExToolWindow | WsExNoActivate);
        }

        private const int GwlExStyle = -20;
        private const int WsExTransparent = 0x00000020;
        private const int WsExToolWindow = 0x00000080;
        private const int WsExNoActivate = 0x08000000;
        private const int MonitorInfoPrimary = 1;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Monitor;
            public Rect Work;
            public int Flags;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr window, int index, int value);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
