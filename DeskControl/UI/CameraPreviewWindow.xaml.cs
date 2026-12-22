using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DeskControl.UI;

internal partial class CameraPreviewWindow : Window
{
    private readonly IDesk _desk;
    private readonly Action<string> _notify;
    private readonly Action _onWillStartCamera;

    private bool _isUpdatingUi;
    private bool _isStreaming;
    private bool _isStarting;
    private bool _isClosing;
    private bool _isClosed;
    private string? _activeCameraId;

    internal bool IsClosing => _isClosing;
    internal bool IsClosed => _isClosed;
    private int _sessionToken;
    private BitmapSource? _pendingFrame;
    private int _frameDispatchQueued;

    private sealed record CameraOption(string Id, string Label);

    public CameraPreviewWindow(IDesk desk, Action<string> notify, Action onWillStartCamera)
    {
        _desk = desk;
        _notify = notify;
        _onWillStartCamera = onWillStartCamera;

        _isUpdatingUi = true;
        ThemeManager.EnsureStylesLoaded(Resources);
        InitializeComponent();
        _isUpdatingUi = false;

        PreviewKeyDown += OnPreviewKeyDown;
        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
        SourceInitialized += OnSourceInitialized;

        ApplyTheme(ThemeManager.ResolveIsDark(_desk.Config.Theme));
        RefreshCameras();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        NativeMethods.DisableMinimizeBox(this);
        ApplyChrome();
    }

    public void ApplyTheme(bool isDark)
    {
        ThemeManager.ApplyPalette(Resources, isDark);
        Icon = IconFactory.CreateWindowIcon(isDark);
        ApplyChrome();
    }

    private void ApplyChrome()
    {
        NativeMethods.ApplyWindowChromeAttributes(this, ThemeManager.ResolveIsDark(_desk.Config.Theme));
    }

    public void RefreshCameras()
    {
        _isUpdatingUi = true;
        try
        {
            var cameras = _desk.Cameras;
            var options = cameras
                .Select(c => new CameraOption(
                    c.Id,
                    c.External ? $"{_desk.Name(c.Id, c.Name)} (External)" : _desk.Name(c.Id, c.Name)))
                .ToList();

            CameraSelector.ItemsSource = options;
            CameraSelector.DisplayMemberPath = nameof(CameraOption.Label);

            SyncIdleCameraSelection(options);

            MirrorToggle.IsChecked = _desk.Config.Mirror;
            MirrorTransform.ScaleX = _desk.Config.Mirror ? -1 : 1;
            UpdateOverlayState();
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void SyncIdleCameraSelection(IReadOnlyList<CameraOption>? existingOptions = null)
    {
        var options = existingOptions ?? (CameraSelector.ItemsSource as IReadOnlyList<CameraOption>);
        if (options is null || options.Count == 0)
        {
            bool prevEmpty = _isUpdatingUi;
            _isUpdatingUi = true;
            CameraSelector.SelectedItem = null;
            _isUpdatingUi = prevEmpty;
            return;
        }

        CameraOption? match = null;
        if ((_isStreaming || _isStarting) && !string.IsNullOrWhiteSpace(_activeCameraId))
        {
            match = options.FirstOrDefault(o => string.Equals(o.Id, _activeCameraId, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(_desk.Config.CameraId))
                match = options.FirstOrDefault(o => string.Equals(o.Id, _desk.Config.CameraId, StringComparison.OrdinalIgnoreCase));
            match ??= options.FirstOrDefault(o => string.Equals(o.Id, UiHelpers.ResolvePreferredCamera(_desk)?.Id, StringComparison.OrdinalIgnoreCase));
        }

        bool prev = _isUpdatingUi;
        _isUpdatingUi = true;
        try
        {
            CameraSelector.SelectedItem = match ?? options[0];
        }
        finally
        {
            _isUpdatingUi = prev;
        }
    }

    public void StopPreviewImmediate() => StopPreviewImmediate(syncSelector: true);

    private void StopPreviewImmediate(bool syncSelector)
    {
        unchecked { _sessionToken++; }
        bool wasActive = _isStreaming || _isStarting;
        _isStreaming = false;
        _isStarting = false;
        _activeCameraId = null;
        Interlocked.Exchange(ref _pendingFrame, null);
        PreviewImage.Source = null;
        if (wasActive)
        {
            try
            {
                _desk.Stop();
            }
            catch
            {
                // Ignore stop errors during teardown.
            }
        }
        if (syncSelector && !_isClosing && !_isClosed)
            SyncIdleCameraSelection();
        if (!_isClosing && !_isClosed)
            UpdateOverlayState();
    }

    public void SelectCamera(string? cameraId, bool startImmediately)
    {
        RefreshCameras();
        if (!string.IsNullOrWhiteSpace(cameraId) && CameraSelector.ItemsSource is IEnumerable<CameraOption> items)
        {
            var target = items.FirstOrDefault(o => string.Equals(o.Id, cameraId, StringComparison.OrdinalIgnoreCase));
            if (target is not null)
            {
                _isUpdatingUi = true;
                CameraSelector.SelectedItem = target;
                _isUpdatingUi = false;
            }
        }
        if (startImmediately)
            _ = StartPreviewAsync();
    }

    private async Task StartPreviewAsync()
    {
        if (CameraSelector.SelectedItem is not CameraOption selected)
        {
            StatusText.Text = "No camera available.";
            UpdateOverlayState("No camera detected", "Connect a camera and refresh DeskControl.");
            return;
        }

        _onWillStartCamera();
        StopPreviewImmediate(syncSelector: false);

        int token = unchecked(++_sessionToken);
        _isStarting = true;
        _activeCameraId = selected.Id;
        UpdateOverlayState("Starting camera...", $"Connecting to {selected.Label}");
        StatusText.Text = $"Starting {selected.Label}...";

        try
        {
            await _desk.StartAsync(selected.Id, frame => OnFrameReceived(frame, token));

            if (token != _sessionToken || _isClosing || _isClosed)
                return;

            _isStarting = false;
            _isStreaming = true;
            StatusText.Text = $"Live — {selected.Label}";
            UpdateOverlayState();
        }
        catch (Exception ex)
        {
            if (token != _sessionToken || _isClosing || _isClosed) return;
            _isStarting = false;
            _isStreaming = false;
            _activeCameraId = null;
            PreviewImage.Source = null;
            try { _desk.Stop(); } catch { }
            StatusText.Text = $"Camera error: {ex.Message}";
            UpdateOverlayState("Unable to start camera", ex.Message);
        }
    }

    private void OnFrameReceived(BitmapSource frame, int token)
    {
        if (frame is null || token != _sessionToken || _isClosing || _isClosed) return;

        Volatile.Write(ref _pendingFrame, frame);
        if (Interlocked.Exchange(ref _frameDispatchQueued, 1) == 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                Interlocked.Exchange(ref _frameDispatchQueued, 0);
                if (token != _sessionToken || _isClosing || _isClosed || !_isStreaming || !IsVisible || WindowState == WindowState.Minimized)
                {
                    Interlocked.Exchange(ref _pendingFrame, null);
                    return;
                }

                var next = Interlocked.Exchange(ref _pendingFrame, null);
                if (next is not null)
                    PreviewImage.Source = next;
            });
        }
    }

    private void UpdateOverlayState(string? title = null, string? subtitle = null)
    {
        bool hasCameras = CameraSelector.Items.Count > 0;
        StartStopButton.IsEnabled = hasCameras && !_isStarting;
        OverlayStartButton.IsEnabled = hasCameras && !_isStarting;
        StartStopButton.Content = _isStreaming ? "Stop Preview" : (_isStarting ? "Starting..." : "Start Preview");

        if (_isStreaming)
        {
            IdleOverlay.Visibility = Visibility.Collapsed;
        }
        else
        {
            IdleOverlay.Visibility = Visibility.Visible;
            OverlayTitle.Text = title ?? (hasCameras ? "Camera preview is off" : "No camera detected");
            OverlaySubtitle.Text = subtitle ?? (hasCameras
                ? "Preview starts only on explicit action and releases immediately when closed."
                : "Connect a camera device and click Refresh in DeskControl.");
            OverlayStartButton.Visibility = _isStarting || !hasCameras ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void StartStopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isStreaming || _isStarting)
        {
            StopPreviewImmediate();
            StatusText.Text = "Camera stopped";
        }
        else
        {
            _ = StartPreviewAsync();
        }
    }

    private void CameraSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (CameraSelector.SelectedItem is CameraOption opt)
        {
            _desk.Config.CameraId = opt.Id;
            _desk.Save();
            if (_isStreaming || _isStarting)
                _ = StartPreviewAsync();
        }
    }

    private void MirrorToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        bool mirror = MirrorToggle.IsChecked == true;
        _desk.Config.Mirror = mirror;
        MirrorTransform.ScaleX = mirror ? -1 : 1;
        _desk.Save();
    }

    private void CameraSettingsButton_Click(object sender, RoutedEventArgs e) =>
        UiHelpers.OpenWindowsSettings("ms-settings:camera", _notify);

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            if (_isStreaming || _isStarting)
            {
                StopPreviewImmediate(syncSelector: !_isClosing && !_isClosed);
                if (!_isClosing && !_isClosed)
                    StatusText.Text = "Camera stopped";
            }

            if (IsVisible && !_isClosing && !_isClosed)
            {
                _isClosing = true;
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_isClosed)
                        Close();
                });
            }
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        _isClosing = true;
        StopPreviewImmediate(syncSelector: false);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosing = true;
        _isClosed = true;
        StopPreviewImmediate(syncSelector: false);

        PreviewKeyDown -= OnPreviewKeyDown;
        StateChanged -= OnWindowStateChanged;
        Closing -= OnWindowClosing;
        Closed -= OnWindowClosed;
        SourceInitialized -= OnSourceInitialized;

        CameraSelector.ItemsSource = null;
        PreviewImage.Source = null;
        Icon = null;
    }
}
