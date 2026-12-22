using System.Windows;
using System.Windows.Threading;
using DeskControl.UI;
using Microsoft.Win32;

namespace DeskControl;

public sealed class Shell : IDisposable
{
    private readonly IDesk _desk;
    private readonly IModules? _modules;
    private readonly Action _exit;
    private readonly Dispatcher _dispatcher;

    private FlyoutWindow? _flyout;
    private TrayController? _tray;
    private SettingsWindow? _settingsWindow;
    private CameraPreviewWindow? _cameraWindow;
    private WorkspaceOverviewWindow? _overviewWindow;
    private readonly Dictionary<string, SpaceOverlayWindow> _spaceOverlays = new(StringComparer.OrdinalIgnoreCase);

    internal WorkspaceOverviewWindow? OverviewWindow => _overviewWindow;
    internal IReadOnlyDictionary<string, SpaceOverlayWindow> SpaceOverlays => _spaceOverlays;

    private string? _lastNotification;
    private DateTime _lastNotificationUtc = DateTime.MinValue;
    private int _disposed;

    public Shell(IDesk desk, Action exit)
    {
        ArgumentNullException.ThrowIfNull(desk);
        ArgumentNullException.ThrowIfNull(exit);

        _desk = desk;
        _modules = desk.Modules;
        _exit = exit;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _desk.Changed += OnDeskChanged;
        _desk.Message += OnDeskMessage;
        _desk.MediaStopped += OnMediaStopped;
        if (_modules is not null)
        {
            _modules.OverviewRequested += OnModulesOverviewRequested;
            _modules.NavigationRequested += OnModulesNavigationRequested;
            _modules.Switched += OnModulesSwitched;
            _modules.Changed += OnModulesChanged;
        }
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        if (_dispatcher.CheckAccess())
            InitializeUi();
        else
            _dispatcher.Invoke(InitializeUi);
    }

    private void InitializeUi()
    {
        _tray = new TrayController(
            _desk,
            () => _flyout,
            Open,
            OpenSettingsWindow,
            _exit);
    }

    private FlyoutWindow EnsureFlyout()
    {
        return _flyout ??= new FlyoutWindow(
            _desk,
            OpenSettingsWindow,
            OpenLargerCameraWindow,
            Notify,
            _exit,
            onWillStartCamera: () => _cameraWindow?.StopPreviewImmediate());
    }

    public void Open()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        if (_dispatcher.CheckAccess())
        {
            EnsureFlyout().OpenFlyout();
        }
        else
        {
            _dispatcher.BeginInvoke(Open);
        }
    }

    public void Notify(string message)
    {
        if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrWhiteSpace(message))
            return;

        if (_dispatcher.CheckAccess())
        {
            ShowNotificationCore(message);
        }
        else
        {
            _dispatcher.BeginInvoke(() => ShowNotificationCore(message));
        }
    }

    private void ShowNotificationCore(string message)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        var now = DateTime.UtcNow;
        if (string.Equals(_lastNotification, message, StringComparison.Ordinal) &&
            (now - _lastNotificationUtc).TotalMilliseconds < 350)
        {
            return;
        }

        _lastNotification = message;
        _lastNotificationUtc = now;

        _tray?.ShowNotification(message);
        if (_flyout is { IsVisible: true, WindowState: not WindowState.Minimized })
            _flyout.ShowToast(message);
    }

    private void OpenSettingsWindow()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.ReloadAll();
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _desk,
            onConfigSaved: () =>
            {
                if (_flyout is { IsVisible: true, WindowState: not WindowState.Minimized })
                    _flyout.RefreshAll();
                if (_cameraWindow is { IsLoaded: true })
                    _cameraWindow.RefreshCameras();
            },
            onThemeChanged: ApplyThemeAll,
            notify: Notify);

        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void OpenLargerCameraWindow(string? cameraId, bool startImmediately)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        _flyout?.StopCameraImmediate();

        if (_cameraWindow is { IsLoaded: true })
        {
            if (_cameraWindow.WindowState == WindowState.Minimized)
                _cameraWindow.WindowState = WindowState.Normal;
            _cameraWindow.Activate();
            _cameraWindow.SelectCamera(cameraId, startImmediately);
            return;
        }

        _cameraWindow = new CameraPreviewWindow(
            _desk,
            Notify,
            onWillStartCamera: () => _flyout?.StopCameraImmediate());

        _cameraWindow.Closed += (_, _) => _cameraWindow = null;
        _cameraWindow.Show();
        _cameraWindow.Activate();
        _cameraWindow.SelectCamera(cameraId, startImmediately);
    }

    private void ApplyThemeAll()
    {
        bool isDark = ThemeManager.ResolveIsDark(_desk.Config.Theme);
        _flyout?.ApplyTheme(isDark);
        _settingsWindow?.ApplyTheme(isDark);
        _cameraWindow?.ApplyTheme(isDark);
        _overviewWindow?.UpdateThemeSetting(_desk.Config.Theme);
        foreach (var overlay in _spaceOverlays.Values)
            overlay.ApplyTheme(isDark);
        _tray?.ApplyTheme(isDark);
    }

    private void OnModulesOverviewRequested(string displayId)
    {
        if (Volatile.Read(ref _disposed) != 0 || _modules is null) return;

        if (_dispatcher.CheckAccess())
            OpenOverviewCore(displayId);
        else
            _dispatcher.BeginInvoke(() => OpenOverviewCore(displayId));
    }

    private void OnModulesNavigationRequested()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        if (_dispatcher.CheckAccess())
            DismissOverviewForNavigation();
        else
            _dispatcher.BeginInvoke(DismissOverviewForNavigation);
    }

    private void DismissOverviewForNavigation()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        if (_overviewWindow is { IsLoaded: true, HasPendingEditOrDrag: false })
            _overviewWindow.Close();
    }

    private void OpenOverviewCore(string? displayId)
    {
        if (Volatile.Read(ref _disposed) != 0 || _modules is null) return;

        _flyout?.Dismiss();

        if (_overviewWindow is { IsLoaded: true })
        {
            if (_overviewWindow.IsCloaked())
            {
                _overviewWindow.Close();
                _overviewWindow = null;
            }
            else
            {
                _overviewWindow.FocusDisplayAndRefresh(displayId);
                if (_overviewWindow.WindowState == WindowState.Minimized)
                    _overviewWindow.WindowState = WindowState.Normal;
                _overviewWindow.Activate();
                if (PresentationSource.FromVisual(_overviewWindow) is System.Windows.Interop.HwndSource src)
                    NativeMethods.SetForegroundWindow(src.Handle);
                return;
            }
        }

        _overviewWindow = new WorkspaceOverviewWindow(_modules, _desk.Config.Theme, Notify, displayId);
        _overviewWindow.Closed += (_, _) => _overviewWindow = null;
        _overviewWindow.Show();
        _overviewWindow.Activate();
        if (PresentationSource.FromVisual(_overviewWindow) is System.Windows.Interop.HwndSource createdSrc)
            NativeMethods.SetForegroundWindow(createdSrc.Handle);
    }

    private void OnModulesSwitched(SpaceNotice notice)
    {
        if (Volatile.Read(ref _disposed) != 0 || notice is null) return;

        if (_dispatcher.CheckAccess())
            ShowSpaceOverlayCore(notice);
        else
            _dispatcher.BeginInvoke(() => ShowSpaceOverlayCore(notice));
    }

    private void ShowSpaceOverlayCore(SpaceNotice notice)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        string key = string.IsNullOrWhiteSpace(notice.Display.Id) ? "__default" : notice.Display.Id;
        bool isDark = ThemeManager.ResolveIsDark(_desk.Config.Theme);

        if (!_spaceOverlays.TryGetValue(key, out var overlay) || !overlay.IsLoaded)
        {
            overlay = new SpaceOverlayWindow(isDark);
            overlay.Closed += (_, _) => _spaceOverlays.Remove(key);
            _spaceOverlays[key] = overlay;
        }

        overlay.ShowNotice(notice, isDark);
    }

    private void OnModulesChanged()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        if (_dispatcher.CheckAccess())
            RefreshModulesWindows();
        else
            _dispatcher.BeginInvoke(RefreshModulesWindows);
    }

    private void RefreshModulesWindows()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        if (_flyout is { IsVisible: true, WindowState: not WindowState.Minimized })
            _flyout.RefreshAll();
        if (_overviewWindow is { IsLoaded: true, IsVisible: true, WindowState: not WindowState.Minimized })
            _overviewWindow.NotifyModulesChanged();
        if (_settingsWindow is { IsLoaded: true })
            _settingsWindow.RefreshLiveModuleStatus();
    }

    private void OnDeskChanged()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        if (_dispatcher.CheckAccess())
        {
            RefreshAllWindows();
        }
        else
        {
            _dispatcher.BeginInvoke(RefreshAllWindows);
        }
    }

    private void RefreshAllWindows()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (_flyout is { IsVisible: true, WindowState: not WindowState.Minimized })
            _flyout.RefreshAll();
        if (_cameraWindow is { IsLoaded: true, IsVisible: true, WindowState: not WindowState.Minimized })
            _cameraWindow.RefreshCameras();
        if (_settingsWindow is { IsLoaded: true })
            _settingsWindow.RefreshLiveHardwareLists();
    }

    private void OnMediaStopped()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        if (_dispatcher.CheckAccess())
        {
            StopAllMediaUi();
        }
        else
        {
            _dispatcher.BeginInvoke(StopAllMediaUi);
        }
    }

    private void StopAllMediaUi()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        _flyout?.StopMicMeterImmediate();
        _flyout?.StopCameraImmediate();
        _cameraWindow?.StopPreviewImmediate();
    }

    private void OnDeskMessage(string message)
    {
        Notify(message);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                _tray?.RefreshTrayIcon();
                if (string.Equals(_desk.Config.Theme, "System", StringComparison.OrdinalIgnoreCase))
                    ApplyThemeAll();
            });
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _desk.Changed -= OnDeskChanged;
        _desk.Message -= OnDeskMessage;
        _desk.MediaStopped -= OnMediaStopped;
        if (_modules is not null)
        {
            _modules.OverviewRequested -= OnModulesOverviewRequested;
            _modules.NavigationRequested -= OnModulesNavigationRequested;
            _modules.Switched -= OnModulesSwitched;
            _modules.Changed -= OnModulesChanged;
        }
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            return;

        if (_dispatcher.CheckAccess())
            DisposeUiCore();
        else
            _dispatcher.Invoke(DisposeUiCore);
    }

    private void DisposeUiCore()
    {
        try { _desk.StopMeter(); } catch { }
        try { _desk.Stop(); } catch { }

        _cameraWindow?.StopPreviewImmediate();
        _cameraWindow?.Close();
        _cameraWindow = null;

        _overviewWindow?.Close();
        _overviewWindow = null;

        foreach (var overlay in _spaceOverlays.Values.ToList())
            overlay.CloseImmediate();
        _spaceOverlays.Clear();

        _settingsWindow?.Close();
        _settingsWindow = null;

        _flyout?.ForceClose();
        _flyout = null;

        _tray?.Dispose();
        _tray = null;
    }
}
