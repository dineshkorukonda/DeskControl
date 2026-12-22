using System.Runtime.InteropServices;
using System.Text;
using Windows.UI.ViewManagement;

namespace DeskControl;

internal readonly record struct TaskbarSnapshot(int? Count, int XamlCount, bool? Transparency);

internal static class TaskbarProbe
{
    // Explorer class names are implementation details. Use them only for diagnostics.
    private const string Bridge = "Windows.UI.Composition.DesktopWindowContentBridge";

    public static TaskbarSnapshot Read()
    {
        var transparency = ReadTransparency();
        var shell = GetShellWindow();
        if (shell == 0) return new(0, 0, transparency);
        if (GetWindowThreadProcessId(shell, out var owner) == 0) return new(null, 0, transparency);

        var name = new StringBuilder(256);
        int count = 0, xaml = 0;
        bool Inspect(nint window, nint unused)
        {
            if (GetWindowThreadProcessId(window, out var pid) == 0 || pid != owner) return true;
            if (GetClassName(window, name, name.Capacity) == 0 ||
                name.ToString() is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return true;
            count++;
            if (FindWindowEx(window, 0, Bridge, "DesktopWindowXamlSource") != 0) xaml++;
            return true;
        }

        // A shell restart during enumeration invalidates the entire sample.
        if (!EnumWindows(Inspect, 0) || shell != GetShellWindow()) return new(null, 0, transparency);
        return new(count, xaml, transparency);
    }

    private static bool? ReadTransparency()
    {
        try { return new UISettings().AdvancedEffectsEnabled; }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException
            or InvalidCastException or TypeLoadException or NotSupportedException)
        {
            return null;
        }
    }

    private delegate bool WindowCallback(nint window, nint data);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string className, string title);
}
