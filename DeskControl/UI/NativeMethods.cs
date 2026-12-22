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

    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExNoActivate = 0x08000000L;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private static readonly IntPtr HwndTopMost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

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

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    private static IntPtr GetWindowLongPtrSafe(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static void SetWindowLongPtrSafe(IntPtr hWnd, int nIndex, IntPtr value)
    {
        if (IntPtr.Size == 8)
            SetWindowLongPtr64(hWnd, nIndex, value);
        else
            SetWindowLong32(hWnd, nIndex, value.ToInt32());
    }

    public static void MakeNonActivatingOverlay(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            long exStyle = GetWindowLongPtrSafe(hwnd, GwlExStyle).ToInt64();
            exStyle |= WsExNoActivate | WsExToolWindow | WsExTransparent;
            SetWindowLongPtrSafe(hwnd, GwlExStyle, new IntPtr(exStyle));

            if (HwndSource.FromHwnd(hwnd) is { } src)
                src.AddHook(NonActivatingWndProc);
        }
        catch
        {
            // Ignore extended style failures in headless/restricted hosts.
        }
    }

    private static IntPtr NonActivatingWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }
        return IntPtr.Zero;
    }

    public static (double ScaleX, double ScaleY) GetDpiScaleForRect(System.Drawing.Rectangle physicalRect)
    {
        try
        {
            var pt = new PointNative
            {
                X = physicalRect.Left + physicalRect.Width / 2,
                Y = physicalRect.Top + physicalRect.Height / 2
            };
            var hMon = MonitorFromPoint(pt, MonitorDefaultToNearest);
            if (hMon != IntPtr.Zero && GetDpiForMonitor(hMon, MdtEffectiveDpi, out uint dpiX, out uint dpiY) == 0 && dpiX > 0 && dpiY > 0)
                return (dpiX / 96.0, dpiY / 96.0);
        }
        catch
        {
            // Fallback to 1.0 when shcore is unavailable.
        }
        return (1.0, 1.0);
    }

    public static Rect PhysicalRectToDip(System.Drawing.Rectangle physicalRect)
    {
        var (scaleX, scaleY) = GetDpiScaleForRect(physicalRect);
        return new Rect(
            physicalRect.Left / scaleX,
            physicalRect.Top / scaleY,
            physicalRect.Width / scaleX,
            physicalRect.Height / scaleY);
    }

    public static void PositionOverlayInWorkArea(Window window, System.Drawing.Rectangle physicalWorkArea, int bottomMarginDip = 24)
    {
        var (scaleX, scaleY) = GetDpiScaleForRect(physicalWorkArea);
        if (physicalWorkArea.Width <= 0 || physicalWorkArea.Height <= 0)
            return;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            double w = window.ActualWidth > 1 ? window.ActualWidth : 220;
            double h = window.ActualHeight > 1 ? window.ActualHeight : 56;
            var dipWork = PhysicalRectToDip(physicalWorkArea);
            window.Left = dipWork.Left + Math.Max(0, (dipWork.Width - w) / 2.0);
            window.Top = Math.Max(dipWork.Top + 12, dipWork.Bottom - h - bottomMarginDip);
            return;
        }

        // First move onto target monitor without activating so PerMonitorV2 updates DPI scale if needed.
        SetWindowPos(hwnd, HwndTopMost, physicalWorkArea.Left + 8, physicalWorkArea.Top + 8, 0, 0, SwpNoSize | SwpNoActivate);

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        double effectiveX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : scaleX;
        double effectiveY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : scaleY;

        window.UpdateLayout();
        int physW = (int)Math.Round((window.ActualWidth > 1 ? window.ActualWidth : 220) * effectiveX);
        int physH = (int)Math.Round((window.ActualHeight > 1 ? window.ActualHeight : 56) * effectiveY);
        int marginPhys = (int)Math.Round(bottomMarginDip * effectiveY);
        int topPadPhys = (int)Math.Round(12 * effectiveY);

        int physX = physicalWorkArea.Left + Math.Max(0, (physicalWorkArea.Width - physW) / 2);
        int physY = Math.Max(physicalWorkArea.Top + topPadPhys, physicalWorkArea.Bottom - physH - marginPhys);

        SetWindowPos(hwnd, HwndTopMost, physX, physY, 0, 0, SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    public static void CenterWindowInWorkArea(Window window, System.Drawing.Rectangle physicalWorkArea)
    {
        if (physicalWorkArea.Width <= 0 || physicalWorkArea.Height <= 0)
            return;

        var dipWork = PhysicalRectToDip(physicalWorkArea);
        double w = window.ActualWidth > 1 ? window.ActualWidth : window.Width;
        double h = window.ActualHeight > 1 ? window.ActualHeight : window.Height;
        if (double.IsNaN(w) || w <= 1) w = 820;
        if (double.IsNaN(h) || h <= 1) h = 520;

        window.Left = dipWork.Left + Math.Max(12, (dipWork.Width - w) / 2.0);
        window.Top = dipWork.Top + Math.Max(12, (dipWork.Height - h) / 2.0);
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
