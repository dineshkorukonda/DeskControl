using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace DeskControl;

internal sealed partial class WindowPlatform
{
    public event Action? WindowsChanged;
    public event Action<long>? ForegroundChanged;
    public event Action? DisplaysChanged;

    private readonly WinEvent callback;
    private readonly List<nint> hooks = [];
    private volatile bool disposed;

    public WindowPlatform()
    {
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        user = identity.User;
        callback = OnEvent;
        Hook(3, 3);             // foreground
        Hook(0x0b, 0x0b);       // move/size end
        Hook(0x16, 0x17);       // minimize start/end
        Hook(0x8001, 0x8003);   // destroy, show, hide
        Hook(0x800b, 0x800c);   // location and name
        Hook(0x8017, 0x8018);   // cloak/uncloak
        SystemEvents.DisplaySettingsChanged += OnDisplayChange;
        SystemEvents.PowerModeChanged += OnPowerChange;
    }

    private void Hook(uint first, uint last)
    {
        const uint skipOwnProcess = 2; // Out-of-context delivery to the installing dispatcher.
        nint hook = SetWinEventHook(first, last, 0, callback, 0, 0, skipOwnProcess);
        if (hook != 0) hooks.Add(hook);
    }

    private void OnEvent(nint hook, uint type, nint hwnd, int objectId, int childId, uint thread, uint time)
    {
        if (disposed || hwnd == 0 || objectId != 0 || childId != 0) return;
        if (type == 3) ForegroundChanged?.Invoke(hwnd);
        else if (type == 0x8001 || (GetWindowLong(hwnd, -16) & (Child | MinimizeBox)) == MinimizeBox)
            WindowsChanged?.Invoke();
    }

    private void OnPowerChange(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume) OnDisplayChange(sender, EventArgs.Empty);
    }

    private void OnDisplayChange(object? sender, EventArgs args)
    {
        if (disposed) return;
        displaysDirty = true;
        DisplaysChanged?.Invoke();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChange;
        SystemEvents.PowerModeChanged -= OnPowerChange;
        foreach (var hook in hooks) UnhookWinEvent(hook);
        hooks.Clear();
        GC.KeepAlive(callback);
    }

    private delegate void WinEvent(nint hook, uint type, nint hwnd, int objectId, int childId, uint thread, uint time);
    [DllImport("user32")] private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(nint hook);
}
