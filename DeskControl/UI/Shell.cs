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
    private readonly FlyoutSessionState _flyoutSession = new();
    private TrayController? _tray;
    private SettingsWindow? _settingsWindow;
    private CameraPreviewWindow? _cameraWindow;

    private string? _lastNotification;
    private DateTime _lastNotificationUtc = DateTime.MinValue;
    private DateTime _lastFlyoutDeactivatedUtc = DateTime.MinValue;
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
            _modules.Changed += OnModulesChanged;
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
            () => _lastFlyoutDeactivatedUtc,
            Open,
            OpenSettingsWindow,
            _exit);
    }

    private FlyoutWindow EnsureFlyout()
    {
        if (_flyout is { IsClosing: false, IsClosed: false })
            return _flyout;

        if (_flyout is not null)
        {
            _flyout.Closed -= OnFlyoutClosed;
            _flyout = null;
        }

        var flyout = new FlyoutWindow(
            _desk,
            OpenSettingsWindow,
            OpenLargerCameraWindow,
            Notify,
            _exit,
            onWillStartCamera: () => _cameraWindow?.StopPreviewImmediate(),
            onDeactivated: utc => _lastFlyoutDeactivatedUtc = utc,
            sessionState: _flyoutSession);

        flyout.Closed += OnFlyoutClosed;
        _flyout = flyout;
        return flyout;
    }

    private void OnFlyoutClosed(object? sender, EventArgs e)
    {
        if (sender is FlyoutWindow flyout)
            flyout.Closed -= OnFlyoutClosed;
        if (ReferenceEquals(_flyout, sender))
            _flyout = null;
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

        if (_settingsWindow is { IsLoaded: true, IsClosing: false, IsClosed: false })
        {
            _settingsWindow.ReloadAll();
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow = null;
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

        _settingsWindow.Closed += OnSettingsWindowClosed;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void OnSettingsWindowClosed(object? sender, EventArgs e)
    {
        if (sender is SettingsWindow window)
            window.Closed -= OnSettingsWindowClosed;
        if (ReferenceEquals(_settingsWindow, sender))
            _settingsWindow = null;
    }

    private void OpenLargerCameraWindow(string? cameraId, bool startImmediately)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        _flyout?.StopCameraImmediate();

        if (_cameraWindow is { IsLoaded: true, IsClosing: false, IsClosed: false })
        {
            if (_cameraWindow.WindowState == WindowState.Minimized)
                _cameraWindow.WindowState = WindowState.Normal;
            _cameraWindow.Activate();
            _cameraWindow.SelectCamera(cameraId, startImmediately);
            return;
        }

        if (_cameraWindow is not null)
        {
            _cameraWindow.Closed -= OnCameraWindowClosed;
            _cameraWindow = null;
        }

        _cameraWindow = new CameraPreviewWindow(
            _desk,
            Notify,
            onWillStartCamera: () => _flyout?.StopCameraImmediate());

        _cameraWindow.Closed += OnCameraWindowClosed;
        _cameraWindow.Show();
        _cameraWindow.Activate();
        _cameraWindow.SelectCamera(cameraId, startImmediately);
    }

    private void OnCameraWindowClosed(object? sender, EventArgs e)
    {
        if (sender is CameraPreviewWindow window)
            window.Closed -= OnCameraWindowClosed;
        if (ReferenceEquals(_cameraWindow, sender))
            _cameraWindow = null;
    }

    private void ApplyThemeAll()
    {
        bool isDark = ThemeManager.ResolveIsDark(_desk.Config.Theme);
        _flyout?.ApplyTheme(isDark);
        _settingsWindow?.ApplyTheme(isDark);
        _cameraWindow?.ApplyTheme(isDark);
        _tray?.ApplyTheme(isDark);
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
            _modules.Changed -= OnModulesChanged;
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

        var cameraWindow = _cameraWindow;
        _cameraWindow = null;
        if (cameraWindow is not null)
        {
            cameraWindow.Closed -= OnCameraWindowClosed;
            cameraWindow.StopPreviewImmediate();
            cameraWindow.Close();
        }

        var settingsWindow = _settingsWindow;
        _settingsWindow = null;
        if (settingsWindow is not null)
        {
            settingsWindow.Closed -= OnSettingsWindowClosed;
            settingsWindow.Close();
        }

        var flyout = _flyout;
        _flyout = null;
        if (flyout is not null)
        {
            flyout.Closed -= OnFlyoutClosed;
            flyout.ForceClose();
        }

        _tray?.Dispose();
        _tray = null;
    }
}
