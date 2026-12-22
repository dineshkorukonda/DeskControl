using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeskControl.UI;

internal static class NativeMethods
{
    public const int MonitorDefaultToNearest = 0x00000002;
    public const int MdtEffectiveDpi = 0;

    public const int DwmwaUseImmersiveDarkMode = 20;
    public const int DwmwaWindowCornerPreference = 33;
    public const int DwmwcpRound = 2;

    private const int GwlStyle = -16;
    private const int WsMinimizeBox = 0x00020000;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    [StructLayout(LayoutKind.Sequential)]
    public struct PointNative
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RectNative
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MonitorInfoNative
    {
        public int Size;
        public RectNative Monitor;
        public RectNative Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out PointNative lpPoint);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(PointNative pt, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoNative lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    public static void DisableMinimizeBox(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            nint style = IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, GwlStyle) : GetWindowLong32(hwnd, GwlStyle);
            nint updated = style & ~(nint)WsMinimizeBox;
            if (updated == style) return;

            if (IntPtr.Size == 8)
                SetWindowLongPtr64(hwnd, GwlStyle, updated);
            else
                SetWindowLong32(hwnd, GwlStyle, (int)updated);

            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
        catch
        {
            // Ignore non-client style adjustment failures.
        }
    }

    public static void ApplyWindowChromeAttributes(Window window, bool dark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int useDark = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));

            int cornerPref = DwmwcpRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));
        }
        catch
        {
            // Older Windows builds ignore unsupported DWM attributes.
        }
    }

    public readonly record struct MonitorPlacement(
        Rect WorkAreaDip,
        Rect MonitorAreaDip,
        Point CursorDip,
        double ScaleX,
        double ScaleY);

    public static MonitorPlacement GetMonitorAtCursor()
    {
        if (!GetCursorPos(out var pt))
        {
            var fallback = SystemParameters.WorkArea;
            return new MonitorPlacement(fallback, fallback, new Point(fallback.Right - 24, fallback.Bottom - 24), 1.0, 1.0);
        }

        return BuildMonitorPlacement(MonitorFromPoint(pt, MonitorDefaultToNearest), pt);
    }

    public static MonitorPlacement GetMonitorForWindow(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return GetMonitorAtCursor();

        GetCursorPos(out var pt);
        return BuildMonitorPlacement(MonitorFromWindow(hwnd, MonitorDefaultToNearest), pt);
    }

    private static MonitorPlacement BuildMonitorPlacement(IntPtr hMon, PointNative pt)
    {
        var info = new MonitorInfoNative { Size = Marshal.SizeOf<MonitorInfoNative>() };
        if (hMon == IntPtr.Zero || !GetMonitorInfo(hMon, ref info))
        {
            var fallback = SystemParameters.WorkArea;
            return new MonitorPlacement(fallback, fallback, new Point(fallback.Right - 24, fallback.Bottom - 24), 1.0, 1.0);
        }

        double scaleX = 1.0;
        double scaleY = 1.0;
        try
        {
            if (GetDpiForMonitor(hMon, MdtEffectiveDpi, out uint dpiX, out uint dpiY) == 0 && dpiX > 0 && dpiY > 0)
            {
                scaleX = dpiX / 96.0;
                scaleY = dpiY / 96.0;
            }
        }
        catch
        {
            // Fallback to 1.0 when shcore is unavailable.
        }

        var workDip = new Rect(
            info.Work.Left / scaleX,
            info.Work.Top / scaleY,
            (info.Work.Right - info.Work.Left) / scaleX,
            (info.Work.Bottom - info.Work.Top) / scaleY);

        var monitorDip = new Rect(
            info.Monitor.Left / scaleX,
            info.Monitor.Top / scaleY,
            (info.Monitor.Right - info.Monitor.Left) / scaleX,
            (info.Monitor.Bottom - info.Monitor.Top) / scaleY);

        var cursorDip = new Point(pt.X / scaleX, pt.Y / scaleY);
        return new MonitorPlacement(workDip, monitorDip, cursorDip, scaleX, scaleY);
    }

    public static string DescribeMonitors()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (screens.Length == 0) return "No displays reported";

        var lines = new List<string>(screens.Length);
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            var pt = new PointNative
            {
                X = s.Bounds.Left + s.Bounds.Width / 2,
                Y = s.Bounds.Top + s.Bounds.Height / 2
            };
            var hMon = MonitorFromPoint(pt, MonitorDefaultToNearest);
            int dpi = 96;
            try
            {
                if (hMon != IntPtr.Zero && GetDpiForMonitor(hMon, MdtEffectiveDpi, out uint dx, out _) == 0 && dx > 0)
                    dpi = (int)dx;
            }
            catch
            {
                // Ignore DPI probe failures.
            }

            string primary = s.Primary ? "Primary" : "Secondary";
            int pct = (int)Math.Round(dpi * 100.0 / 96.0);
            lines.Add($"Display {i + 1} ({primary}): {s.Bounds.Width}x{s.Bounds.Height} @ {pct}%, Work {s.WorkingArea.Width}x{s.WorkingArea.Height}");
        }

        return string.Join(Environment.NewLine, lines);
    }
}
