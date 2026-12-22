using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DeskControl;

internal sealed partial class WindowPlatform : IWindowPlatform
{
    private const int ShowMaximized = 3, ShowNoActivate = 4, ShowMinNoActive = 7;
    private const int RestoreToMaximized = 2;
    private const uint Child = 0x40000000, MinimizeBox = 0x20000, Disabled = 0x08000000;
    private const uint ToolWindow = 0x80, NoActivate = 0x08000000;
    private readonly SecurityIdentifier? user;
    private static readonly HashSet<string> ExcludedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "DeskControl", "csrss", "dwm", "winlogon", "LogonUI", "LockApp", "consent", "CredentialUIBroker",
        "SecurityHealthHost", "SecurityHealthSystray", "SecHealthUI", "SmartScreen", "UserOOBEBroker",
        "ShellExperienceHost", "ShellHost", "StartMenuExperienceHost", "SearchHost", "SearchApp",
        "TextInputHost", "Widgets", "WidgetService", "SystemSettingsBroker", "RuntimeBroker", "sihost",
        "Taskmgr", "TaskHostW", "System", "svchost", "WerFault", "Windows.UI.Logon"
    };

    public long Foreground => GetForegroundWindow();

    public IReadOnlyList<AppWindow> Windows()
    {
        RefreshDisplays();
        var windows = new List<AppWindow>();
        EnumWindows((hwnd, data) =>
        {
            if (Read(hwnd, out _) is { } window) windows.Add(window);
            return true;
        }, 0);
        return windows;
    }

    private AppWindow? Read(nint hwnd, out Placement placement)
    {
        placement = new Placement { Size = Marshal.SizeOf<Placement>() };
        if (GetWindowThreadProcessId(hwnd, out int pid) == 0 || pid == Environment.ProcessId ||
            !IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != 0 || GetAncestor(hwnd, 2) != hwnd ||
            (GetWindowLong(hwnd, -16) & (Child | Disabled | MinimizeBox)) != MinimizeBox ||
            (GetWindowLong(hwnd, -20) & (ToolWindow | NoActivate)) != 0 ||
            DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) != 0 || cloaked != 0) return null;

        var text = new StringBuilder(512);
        if (GetClassName(hwnd, text, text.Capacity) == 0) return null;
        var className = text.ToString();
        if (className is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or
            "#32770" or "Windows.UI.Core.CoreWindow" or "MultitaskingViewFrame" or "TaskSwitcherWnd" ||
            GetWindowText(hwnd, text, text.Capacity) == 0) return null;
        var title = text.ToString();
        if (string.IsNullOrWhiteSpace(title)) return null;

        using var process = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (process.IsInvalid || !GetProcessTimes(process, out long started, out _, out _, out _) ||
            !OpenProcessToken(process, 8 /* TOKEN_QUERY */, out var token)) return null;
        using (token)
        {
            if (!GetTokenInformation(token, 20 /* TokenElevation */, out int elevated, sizeof(int), out _) ||
                elevated != 0 || !OwnedByUser(token)) return null;
        }

        int length = text.EnsureCapacity(1024);
        if (!QueryFullProcessImageName(process, 0, text, ref length)) return null;
        var path = text.ToString();
        var app = Path.GetFileNameWithoutExtension(path);
        if (ExcludedProcesses.Contains(app) || (app.Equals("explorer", StringComparison.OrdinalIgnoreCase)
            && className is not ("CabinetWClass" or "ExploreWClass"))) return null;
        length = text.Capacity;
        var identity = GetApplicationUserModelId(process, ref length, text) == 0 ? text.ToString() : app;

        if (!monitors.TryGetValue(MonitorFromWindow(hwnd, 2), out var monitor) ||
            !GetWindowPlacement(hwnd, ref placement) || !GetWindowRect(hwnd, out var rect)) return null;
        bool minimized = IsIconic(hwnd);
        bool maximized = minimized ? (placement.Flags & RestoreToMaximized) != 0 : IsZoomed(hwnd);
        var bounds = rect.Rectangle;
        if (minimized || maximized)
        {
            // WINDOWPLACEMENT uses workspace coordinates. Keep the underlying restore rect for
            // maximized windows so moving one doesn't overwrite its previous normal size.
            bounds = placement.Normal.Rectangle;
            bounds.Offset(monitor.Offset);
        }
        if (bounds.Width <= 0 || bounds.Height <= 0 || GetWindowThreadProcessId(hwnd, out var current) == 0 ||
            current != pid) return null;
        return new AppWindow(hwnd, pid, started, title, path, identity, className,
            monitor.Display.Id, bounds, minimized, maximized);
    }

    private bool OwnedByUser(SafeAccessTokenHandle token)
    {
        try
        {
            using var owner = new WindowsIdentity(token.DangerousGetHandle());
            return user != null && owner.User is { } sid && user.Equals(sid);
        }
        catch (Exception ex) when (ex is SecurityException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private AppWindow? Verify(AppWindow expected, out Placement placement)
    {
        RefreshDisplays();
        var current = Read((nint)expected.Handle, out placement);
        return current != null && current.Pid == expected.Pid && current.Started == expected.Started &&
            current.ClassName == expected.ClassName && current.Identity == expected.Identity &&
            string.Equals(current.Path, expected.Path, StringComparison.OrdinalIgnoreCase) &&
            !IsHungAppWindow((nint)expected.Handle) ? current : null;
    }

    public bool Exists(string key)
    {
        var parts=key.Split(':');
        if (parts.Length!=3 || !int.TryParse(parts[0],out int pid) || !long.TryParse(parts[1],out long started) ||
            !long.TryParse(parts[2],out long handle)) return false;
        try
        {
            using var process=System.Diagnostics.Process.GetProcessById(pid);
            return process.StartTime.ToFileTimeUtc()==started && GetWindowThreadProcessId((nint)handle,out var owner)!=0 && owner==pid;
        }
        catch(ArgumentException) { return false; }
        catch(InvalidOperationException) { return false; }
        catch(System.ComponentModel.Win32Exception) { return true; }
    }

    private readonly HashSet<string> pending = [];
    public bool MinimizePending(AppWindow window)
    {
        if (window.Minimized) pending.Remove(window.Key);
        return pending.Contains(window.Key);
    }

    public bool Minimize(AppWindow window)
    {
        if (Verify(window, out _) is not { Minimized: false } current || current.DisplayId != window.DisplayId)
            return false;
        var hwnd = (nint)window.Handle;
        if (!ShowWindowAsync(hwnd, ShowMinNoActive)) return false;
        // The journal remains authoritative if the target is slow to process the request.
        if (!WaitUntil(() => IsIconic(hwnd))) pending.Add(window.Key);
        else pending.Remove(window.Key);
        return true;
    }

    public bool Restore(AppWindow window)
    {
        if (Verify(window, out _) is not { } current) return false;
        // Even a visible journaled window can have a minimize waiting in its queue.
        // Enqueue the inverse operation on that same thread before retiring the entry.
        var hwnd = (nint)window.Handle;
        bool confirmed = current.Minimized || !pending.Contains(window.Key) || WaitUntil(() => IsIconic(hwnd));
        if (!ShowWindowAsync(hwnd, ShowNoActivate)) return false;
        pending.Remove(window.Key);
        return confirmed && WaitUntil(() => !IsIconic(hwnd) && IsWindowVisible(hwnd));
    }

    private static bool WaitUntil(Func<bool> ready)
    {
        long end = Environment.TickCount64 + 120;
        while (!ready())
        {
            if (Environment.TickCount64 >= end) return false;
            Thread.Sleep(2);
        }
        return true;
    }

    public bool Move(AppWindow window, DisplayInfo target, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || Verify(window, out var placement) is not { } current ||
            monitors.Values.FirstOrDefault(m => m.Display.Id == target.Id) is not { } monitor ||
            !monitor.Display.WorkArea.IntersectsWith(bounds)) return false;
        var hwnd = (nint)window.Handle;
        // The workspace engine passes the destination rectangle in screen pixels.
        const uint noZOrder = 4, noActivate = 16, noOwnerZOrder = 512;
        if (!current.Minimized)
        {
            var position = bounds;
            if (current.Maximized)
            {
                // SetWindowPlacement alone updates only the restore rect of a maximized window.
                if (!GetWindowRect(hwnd, out var rect) ||
                    !monitors.TryGetValue(MonitorFromWindow(hwnd, 2), out var origin)) return false;
                var from = origin.Display.WorkArea;
                var to = monitor.Display.WorkArea;
                int ScaleBorder(int pixels) => (int)Math.Round(pixels * (double)monitor.Dpi / origin.Dpi);
                position = Rectangle.FromLTRB(to.Left + ScaleBorder(rect.Left - from.Left),
                    to.Top + ScaleBorder(rect.Top - from.Top), to.Right + ScaleBorder(rect.Right - from.Right),
                    to.Bottom + ScaleBorder(rect.Bottom - from.Bottom));
            }
            if (!SetWindowPos(hwnd, 0, position.X, position.Y, position.Width, position.Height,
                    noZOrder | noActivate | noOwnerZOrder | 0x4000)) return false;
            if (!WaitUntil(() => MonitorFromWindow(hwnd, 2) == monitor.Handle)) return false;
            if (!current.Maximized) return true;
            if (Verify(window, out placement) is not { Maximized: true, Minimized: false }) return false;
        }

        bounds.Offset(-monitor.Offset.X, -monitor.Offset.Y);
        placement.Normal = new Rect(bounds);
        placement.MaxPosition = new Point(-1, -1);
        placement.Show = current.Minimized ? ShowMinNoActive : ShowMaximized;
        placement.Flags = 4 | (current.Minimized && current.Maximized ? RestoreToMaximized : 0);
        return SetWindowPlacement(hwnd, ref placement) && WaitUntil(() => MonitorFromWindow(hwnd, 2) == monitor.Handle);
    }

    public bool Focus(AppWindow window)
    {
        if (Verify(window, out _) is not { Minimized: false }) return false;
        var hwnd = (nint)window.Handle;
        return GetForegroundWindow()==hwnd ||
            (SetForegroundWindow(hwnd) && WaitUntil(()=>GetForegroundWindow()==hwnd && !IsIconic(hwnd)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect(Rectangle bounds)
    {
        public int Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom;
        public readonly Rectangle Rectangle => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Size, Flags, Show;
        public Point MinPosition, MaxPosition;
        public Rect Normal;
    }

    private delegate bool WindowCallback(nint hwnd, nint data);
    [DllImport("user32")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32")] private static extern nint GetWindow(nint hwnd, int command);
    [DllImport("user32")] private static extern nint GetAncestor(nint hwnd, int flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint GetWindowLong(nint hwnd, int index);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, StringBuilder text, int length);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder text, int length);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("kernel32")] private static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32")] private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
    [DllImport("advapi32")] private static extern bool OpenProcessToken(SafeProcessHandle process, int access, out SafeAccessTokenHandle token);
    [DllImport("advapi32")] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type, out int value, int size, out int length);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder text, ref int length);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int GetApplicationUserModelId(SafeProcessHandle process, ref int length, StringBuilder text);
    [DllImport("user32")] private static extern bool GetWindowPlacement(nint hwnd, ref Placement placement);
    [DllImport("user32")] private static extern bool SetWindowPlacement(nint hwnd, ref Placement placement);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32")] private static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
}
