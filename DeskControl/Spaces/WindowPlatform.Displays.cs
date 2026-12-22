using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace DeskControl;

internal sealed partial class WindowPlatform
{
    private sealed record Monitor(nint Handle, DisplayInfo Display, Point Offset, uint Dpi);
    private readonly Dictionary<nint, Monitor> monitors = [];
    private volatile bool displaysDirty = true;

    public string CursorDisplay
    {
        get
        {
            return GetCursorPos(out var point) ? DisplayAt(point) : "";
        }
    }

    public string DisplayAt(Point point)
    {
        RefreshDisplays();
        return monitors.TryGetValue(MonitorFromPoint(point, 2), out var monitor) ? monitor.Display.Id : "";
    }

    public IReadOnlyList<DisplayInfo> Displays()
    {
        RefreshDisplays();
        return monitors.Values.Select(m => m.Display).OrderBy(d => d.WorkArea.Left)
            .ThenBy(d => d.WorkArea.Top).ToArray();
    }

    private void RefreshDisplays()
    {
        if (!displaysDirty) return;
        displaysDirty = false;
        var current = new Dictionary<nint, Monitor>();
        bool success = EnumDisplayMonitors(0, 0, (handle, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(handle, ref info)) return false;
            var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            // EDD_GET_DEVICE_INTERFACE_NAME returns the PnP monitor path, independent of DISPLAYn.
            for (uint index = 0; EnumDisplayDevices(info.Device, index, ref device, 1); index++)
                if ((device.Flags & 1) != 0) break;

            var (id, name) = Identify(device.Id, info.Device);
            if (current.Values.Any(m => m.Display.Id == id)) id = device.Id + "|" + info.Device;
            var work = info.Work.Rectangle;
            var offset = new Point(work.Left - info.Bounds.Left, work.Top - info.Bounds.Top);
            if (GetDpiForMonitor(handle, 0, out uint dpi, out _) != 0 || dpi == 0) dpi = 96;
            current.Add(handle, new Monitor(handle, new DisplayInfo(id, name, work, (info.Flags & 1) != 0), offset, dpi));
            return true;
        }, 0);
        if (!success || current.Count == 0)
        {
            displaysDirty = true;
            return;
        }

        monitors.Clear();
        foreach (var (handle, monitor) in current) monitors.Add(handle, monitor);
    }

    private static (string Id, string Name) Identify(string? path, string source)
    {
        var fallback = (string.IsNullOrEmpty(path) ? source : path, source.Replace(@"\\.\DISPLAY", "Display "));
        // Model and serial survive dock/port changes. Some panels report no serial at all.
        var parts = path?.Split('#');
        if (parts is not [@"\\?\DISPLAY", var model, var instance, _]) return fallback;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{model}\{instance}\Device Parameters");
            if (key?.GetValue("EDID") is not byte[] { Length: >= 128 } edid) return fallback;
            string Descriptor(byte tag)
            {
                for (int i = 54; i <= 108; i += 18)
                    if (edid[i] == 0 && edid[i + 1] == 0 && edid[i + 3] == tag)
                        return Encoding.ASCII.GetString(edid, i + 5, 13).Trim('\0', '\n', '\r', ' ');
                return "";
            }
            string name = Descriptor(0xfc), serial = Descriptor(0xff);
            string id = serial.Trim('0').Length > 0 ? $"{model}:{serial}" : path!;
            return (id, name.Length > 0 ? name : fallback.Item2);
        }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            return fallback;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Bounds, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    private delegate bool MonitorCallback(nint handle, nint dc, nint rect, nint data);
    [DllImport("user32")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint handle, ref MonitorInfo info);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string name, uint index, ref DisplayDevice device, uint flags);
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32")] private static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("user32")] private static extern bool GetCursorPos(out Point point);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
}
