using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskControl.UI;

internal sealed class FlyoutSessionState
{
    public bool HasUserPosition { get; set; }
    public double? PhysicalLeft { get; set; }
    public double? PhysicalTop { get; set; }
    public bool IsOutputChooserExpanded { get; set; }
    public bool IsInputChooserExpanded { get; set; }
    public bool ShowUnavailableOutputs { get; set; }
    public bool ShowUnavailableInputs { get; set; }
    public bool IsCameraExpanded { get; set; }
    public bool IsPeripheralsExpanded { get; set; }
    public bool IsSystemExpanded { get; set; }
    public HashSet<string> ExpandedDevices { get; } = new(StringComparer.OrdinalIgnoreCase);
}

internal partial class FlyoutWindow : Window
{
    private readonly IDesk _desk;
    private readonly ISystemMonitor _systemMonitor;
    private readonly Action _openSettings;
    private readonly Action<string?, bool> _openLargerCamera;
    private readonly Action<string> _notify;
    private readonly Action _exit;
    private readonly Action? _onWillStartCamera;
    private readonly Action<DateTime>? _onDeactivated;
    private readonly FlyoutSessionState _session;

    private readonly DispatcherTimer _micTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly HashSet<string> _expandedDevices = new(StringComparer.OrdinalIgnoreCase);
    private readonly TopAppRow[] _topCpuRows;
    private readonly TopAppRow[] _topMemRows;

    private bool _isUpdatingUi;
    private bool _isDraggingOutput;
    private bool _isDraggingInput;
    private bool _isOutputChooserExpanded;
    private bool _isInputChooserExpanded;
    private bool _showUnavailableOutputs;
    private bool _showUnavailableInputs;
    private bool _isMicTesting;
    private string? _testingMicId;
    private bool _isCameraExpanded;
    private bool _isCameraStarting;
    private bool _isCameraStreaming;
    private bool _isPeripheralsExpanded;
    private bool _isSystemExpanded;
    private CancellationTokenSource? _systemMonitorCts;
    private Task? _systemMonitorTask;
    private int _systemRunToken;
    private string? _activeCameraId;
    private int _cameraSessionToken;
    private BitmapSource? _pendingFrame;
    private int _frameDispatchQueued;
    private bool _isClosing;
    private bool _isClosed;
    private bool _cleanedUp;
    private bool _hasPositionedOnce;
    private bool _userMovedWindow;
    private bool _pendingSavedPositionRestore;
    private bool _skipNextOpenRefresh;
    private bool _anchoredBottom;
    private bool _isAdjustingBounds;
    private DateTime _toastExpiresUtc = DateTime.MinValue;

    private sealed record CameraChoice(string Id, string Label);
    private sealed record TopAppRow(TextBlock NameText, TextBlock ValueText, Grid? Container);

    internal bool IsClosing => _isClosing;
    internal bool IsClosed => _isClosed;

    public DateTime LastDeactivatedUtc { get; private set; } = DateTime.MinValue;

    public FlyoutWindow(
        IDesk desk,
        Action openSettings,
        Action<string?, bool> openLargerCamera,
        Action<string> notify,
        Action exit,
        Action? onWillStartCamera = null,
        Action<DateTime>? onDeactivated = null,
        FlyoutSessionState? sessionState = null,
        ISystemMonitor? systemMonitor = null)
    {
        _desk = desk;
        _systemMonitor = systemMonitor ?? new SystemMonitor();
        _openSettings = openSettings;
        _openLargerCamera = openLargerCamera;
        _notify = notify;
        _exit = exit;
        _onWillStartCamera = onWillStartCamera;
        _onDeactivated = onDeactivated;
        _session = sessionState ?? new FlyoutSessionState();

        _isUpdatingUi = true;
        ThemeManager.EnsureStylesLoaded(Resources);
        InitializeComponent();
        _topCpuRows =
        [
            new TopAppRow(TopCpuName0, TopCpuVal0, null),
            new TopAppRow(TopCpuName1, TopCpuVal1, TopCpuRow1),
            new TopAppRow(TopCpuName2, TopCpuVal2, TopCpuRow2)
        ];
        _topMemRows =
        [
            new TopAppRow(TopMemName0, TopMemVal0, null),
            new TopAppRow(TopMemName1, TopMemVal1, TopMemRow1),
            new TopAppRow(TopMemName2, TopMemVal2, TopMemRow2)
        ];
        _isUpdatingUi = false;

        _micTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _micTimer.Tick += MicTimer_Tick;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _toastTimer.Tick += ToastTimer_Tick;

        SourceInitialized += OnSourceInitialized;
        IsVisibleChanged += OnIsVisibleChanged;
        StateChanged += OnWindowStateChanged;
        SizeChanged += OnWindowSizeChanged;
        Deactivated += OnWindowDeactivated;
        PreviewKeyDown += OnWindowPreviewKeyDown;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;

        RestoreSessionState();
        ApplyTheme(ThemeManager.ResolveIsDark(_desk.Config.Theme));
        RefreshAll();
        _skipNextOpenRefresh = true;
    }

    private void OnSourceInitialized(object? sender, EventArgs e) => ApplyChrome();

    private void ToastTimer_Tick(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        if (!_isClosing && !_isClosed && DateTime.UtcNow >= _toastExpiresUtc)
            ToastBanner.Visibility = Visibility.Collapsed;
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

    public void OpenFlyout()
    {
        if (_isClosing || _isClosed) return;

        if (_skipNextOpenRefresh && !IsVisible)
        {
            _skipNextOpenRefresh = false;
            Topmost = _desk.Config.Topmost;
        }
        else
        {
            _skipNextOpenRefresh = false;
            RefreshAll();
        }

        var placement = GetInitialPlacementForOpen();
        MaxHeight = Math.Max(320, placement.WorkAreaDip.Height - 24);

        if (!IsVisible)
        {
            if (_pendingSavedPositionRestore)
                PositionRestoredWindow(placement);
            else
                PositionOnMonitor(placement);
            _hasPositionedOnce = true;
            Show();
        }
        else if (!_hasPositionedOnce || !_userMovedWindow)
        {
            PositionOnMonitor(placement);
            _hasPositionedOnce = true;
        }
        else
        {
            ClampToWorkArea(NativeMethods.GetMonitorForWindow(this));
        }

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
        if (PresentationSource.FromVisual(this) is HwndSource src)
            NativeMethods.SetForegroundWindow(src.Handle);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_isClosing || _isClosed || !IsVisible || WindowState == WindowState.Minimized) return;
            var actualPlacement = NativeMethods.GetMonitorForWindow(this);
            MaxHeight = Math.Max(320, actualPlacement.WorkAreaDip.Height - 24);
            UpdateLayout();
            if (!_userMovedWindow)
            {
                PositionOnMonitor(actualPlacement);
            }
            else
            {
                if (_pendingSavedPositionRestore &&
                    _session.PhysicalLeft.HasValue &&
                    _session.PhysicalTop.HasValue &&
                    actualPlacement.ScaleX > 0 &&
                    actualPlacement.ScaleY > 0)
                {
                    _pendingSavedPositionRestore = false;
                    ApplyDipPosition(
                        _session.PhysicalLeft.Value / actualPlacement.ScaleX,
                        _session.PhysicalTop.Value / actualPlacement.ScaleY,
                        actualPlacement);
                }

                ClampToWorkArea(actualPlacement);
                SaveCurrentPhysicalPosition();
            }
        });
    }

    public void Dismiss()
    {
        if (_isClosing || _isClosed)
            return;

        SaveSessionState();
        _isClosing = true;
        StopMediaAndTimers(updateUi: false);
        try
        {
            Close();
        }
        catch (InvalidOperationException)
        {
            Cleanup();
        }
    }

    public void ForceClose() => Dismiss();

    private void StopMediaAndTimers(bool updateUi)
    {
        _toastTimer.Stop();
        StopMicMeterImmediate(updateUi);
        StopCameraImmediate(syncSelector: updateUi, updateUi: updateUi);
        StopSystemMonitor();
    }

    public void ShowToast(string message)
    {
        if (_isClosing || _isClosed || string.IsNullOrWhiteSpace(message)) return;
        ToastText.Text = message;
        ToastBanner.Visibility = Visibility.Visible;
        _toastExpiresUtc = DateTime.UtcNow.AddSeconds(3.9);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    public void StopCameraImmediate() => StopCameraImmediate(syncSelector: true, updateUi: true);

    private void StopCameraImmediate(bool syncSelector, bool updateUi = true)
    {
        unchecked { _cameraSessionToken++; }
        bool wasActive = _isCameraStreaming || _isCameraStarting;
        _isCameraStreaming = false;
        _isCameraStarting = false;
        _activeCameraId = null;
        Interlocked.Exchange(ref _pendingFrame, null);
        CameraPreviewImage.Source = null;

        if (wasActive)
        {
            try
            {
                _desk.Stop();
            }
            catch
            {
                // Ignore stop errors during dismiss.
            }
        }

        if (updateUi && !_isClosing && !_isClosed)
        {
            if (syncSelector)
                SyncIdleCameraSelection();
            UpdateCameraOverlay();
        }
    }

    public void StopMicMeterImmediate() => StopMicMeterImmediate(updateUi: true);

    private void StopMicMeterImmediate(bool updateUi)
    {
        bool wasTesting = _isMicTesting;
        _isMicTesting = false;
        _testingMicId = null;
        if (_micTimer.IsEnabled)
            _micTimer.Stop();

        if (wasTesting)
        {
            try
            {
                _desk.StopMeter();
            }
            catch
            {
                // Ignore meter stop errors during dismiss.
            }
        }

        if (updateUi && !_isClosing && !_isClosed)
        {
            MicMeterPanel.Visibility = Visibility.Collapsed;
            MicMeterFill.Width = 0;
            MicMeterValueText.Text = "0%";
            MicTestButton.Content = "Test Mic";
        }
    }

    public void RefreshAll()
    {
        _isUpdatingUi = true;
        try
        {
            Topmost = _desk.Config.Topmost;
            TopmostButton.IsChecked = _desk.Config.Topmost;

            bool coreEnabled = _desk.Modules?.Options.CoreEnabled ?? true;
            CoreDisabledCard.Visibility = coreEnabled ? Visibility.Collapsed : Visibility.Visible;
            ProfilesCard.Visibility = coreEnabled ? Visibility.Visible : Visibility.Collapsed;
            AudioCard.Visibility = coreEnabled ? Visibility.Visible : Visibility.Collapsed;
            CameraCard.Visibility = coreEnabled ? Visibility.Visible : Visibility.Collapsed;
            PeripheralsCard.Visibility = coreEnabled ? Visibility.Visible : Visibility.Collapsed;
            SystemCard.Visibility = coreEnabled ? Visibility.Visible : Visibility.Collapsed;
            RefreshHeaderButton.Visibility = coreEnabled ? Visibility.Visible : Visibility.Collapsed;
            BluetoothFooterButton.Visibility = coreEnabled ? Visibility.Visible : Visibility.Collapsed;

            if (!coreEnabled)
            {
                StopMicMeterImmediate();
                StopCameraImmediate();
                StopSystemMonitor();
                return;
            }

            BuildProfiles();
            BuildAudio();
            SyncSectionExpandChrome();
            RefreshCameraControls();
            BuildPeripherals();
            SyncSystemSampling();
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void SyncSectionExpandChrome()
    {
        CameraBodyPanel.Visibility = _isCameraExpanded ? Visibility.Visible : Visibility.Collapsed;
        CameraChevronIcon.Data = _isCameraExpanded ? UiHelpers.Icons.ChevronUp : UiHelpers.Icons.ChevronDown;
        PeripheralsBodyPanel.Visibility = _isPeripheralsExpanded ? Visibility.Visible : Visibility.Collapsed;
        PeripheralsChevronIcon.Data = _isPeripheralsExpanded ? UiHelpers.Icons.ChevronUp : UiHelpers.Icons.ChevronDown;
        SystemBodyPanel.Visibility = _isSystemExpanded ? Visibility.Visible : Visibility.Collapsed;
        SystemChevronIcon.Data = _isSystemExpanded ? UiHelpers.Icons.ChevronUp : UiHelpers.Icons.ChevronDown;
    }

    private void RestoreSessionState()
    {
        _userMovedWindow = _session.HasUserPosition;
        _pendingSavedPositionRestore = _session.HasUserPosition &&
            _session.PhysicalLeft.HasValue &&
            _session.PhysicalTop.HasValue;
        _isOutputChooserExpanded = _session.IsOutputChooserExpanded;
        _isInputChooserExpanded = _session.IsInputChooserExpanded;
        _showUnavailableOutputs = _session.ShowUnavailableOutputs;
        _showUnavailableInputs = _session.ShowUnavailableInputs;
        _isCameraExpanded = _session.IsCameraExpanded;
        _isPeripheralsExpanded = _session.IsPeripheralsExpanded;
        _isSystemExpanded = _session.IsSystemExpanded;

        _expandedDevices.Clear();
        foreach (var id in _session.ExpandedDevices)
            _expandedDevices.Add(id);
    }

    private void SaveSessionState()
    {
        if (_cleanedUp || _isClosed)
            return;

        _session.HasUserPosition = _userMovedWindow;
        if (_userMovedWindow)
            SaveCurrentPhysicalPosition();

        _session.IsOutputChooserExpanded = _isOutputChooserExpanded;
        _session.IsInputChooserExpanded = _isInputChooserExpanded;
        _session.ShowUnavailableOutputs = _showUnavailableOutputs;
        _session.ShowUnavailableInputs = _showUnavailableInputs;
        _session.IsCameraExpanded = _isCameraExpanded;
        _session.IsPeripheralsExpanded = _isPeripheralsExpanded;
        _session.IsSystemExpanded = _isSystemExpanded;

        _session.ExpandedDevices.Clear();
        foreach (var id in _expandedDevices)
            _session.ExpandedDevices.Add(id);
    }

    private void SaveCurrentPhysicalPosition()
    {
        if (_isClosed || !IsVisible || WindowState != WindowState.Normal || Left <= -30000 || Top <= -30000)
            return;

        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target &&
            target.TransformToDevice.M11 > 0 &&
            target.TransformToDevice.M22 > 0)
        {
            _session.PhysicalLeft = Left * target.TransformToDevice.M11;
            _session.PhysicalTop = Top * target.TransformToDevice.M22;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        _session.PhysicalLeft = Left * scaleX;
        _session.PhysicalTop = Top * scaleY;
    }

    private NativeMethods.MonitorPlacement GetInitialPlacementForOpen()
    {
        if (!_pendingSavedPositionRestore ||
            !_session.PhysicalLeft.HasValue ||
            !_session.PhysicalTop.HasValue)
        {
            return NativeMethods.GetMonitorAtCursor();
        }

        var pt = new NativeMethods.PointNative
        {
            X = (int)Math.Round(_session.PhysicalLeft.Value),
            Y = (int)Math.Round(_session.PhysicalTop.Value)
        };
        var hMon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MonitorDefaultToNearest);
        var info = new NativeMethods.MonitorInfoNative
        {
            Size = Marshal.SizeOf<NativeMethods.MonitorInfoNative>()
        };
        if (hMon == IntPtr.Zero || !NativeMethods.GetMonitorInfo(hMon, ref info))
            return NativeMethods.GetMonitorAtCursor();

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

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
        return new NativeMethods.MonitorPlacement(
            workDip,
            monitorDip,
            new Point(pt.X / scaleX, pt.Y / scaleY),
            scaleX,
            scaleY);
    }

    private void PositionRestoredWindow(NativeMethods.MonitorPlacement p)
    {
        if (!_session.PhysicalLeft.HasValue || !_session.PhysicalTop.HasValue)
        {
            PositionOnMonitor(p);
            return;
        }

        var work = p.WorkAreaDip;
        double w = Width;
        double h = ActualHeight > 10 ? ActualHeight : Math.Min(540, MaxHeight);
        h = Math.Min(h, Math.Max(200, work.Height - 24));
        const double margin = 12.0;

        double maxLeft = Math.Max(work.Left + margin, work.Right - w - margin);
        double maxTop = Math.Max(work.Top + margin, work.Bottom - h - margin);

        double desiredLeft = _session.PhysicalLeft.Value / (p.ScaleX > 0 ? p.ScaleX : 1.0);
        double desiredTop = _session.PhysicalTop.Value / (p.ScaleY > 0 ? p.ScaleY : 1.0);
        Left = Math.Clamp(desiredLeft, work.Left + margin, maxLeft);
        Top = Math.Clamp(desiredTop, work.Top + margin, maxTop);
    }

    private void PositionOnMonitor(NativeMethods.MonitorPlacement p)
    {
        var work = p.WorkAreaDip;
        var mon = p.MonitorAreaDip;

        double w = Width;
        double h = ActualHeight > 10 ? ActualHeight : Math.Min(540, MaxHeight);
        h = Math.Min(h, Math.Max(200, work.Height - 24));

        const double margin = 12.0;

        bool taskbarBottom = work.Bottom < mon.Bottom - 2;
        bool taskbarTop = work.Top > mon.Top + 2;
        bool taskbarLeft = work.Left > mon.Left + 2;
        bool taskbarRight = work.Right < mon.Right - 2;

        double left;
        double top;

        if (taskbarLeft)
        {
            _anchoredBottom = false;
            left = work.Left + margin;
            top = Math.Clamp(p.CursorDip.Y - h / 2.0, work.Top + margin, Math.Max(work.Top + margin, work.Bottom - h - margin));
        }
        else if (taskbarRight)
        {
            _anchoredBottom = false;
            left = work.Right - w - margin;
            top = Math.Clamp(p.CursorDip.Y - h / 2.0, work.Top + margin, Math.Max(work.Top + margin, work.Bottom - h - margin));
        }
        else if (taskbarTop)
        {
            _anchoredBottom = false;
            top = work.Top + margin;
            bool cursorNearTop = p.CursorDip.X >= work.Left && p.CursorDip.X <= work.Right && Math.Abs(p.CursorDip.Y - work.Top) < 120;
            double desiredLeft = cursorNearTop ? p.CursorDip.X - w / 2.0 : work.Right - w - margin;
            left = Math.Clamp(desiredLeft, work.Left + margin, Math.Max(work.Left + margin, work.Right - w - margin));
        }
        else
        {
            _anchoredBottom = true;
            top = Math.Max(work.Top + margin, work.Bottom - h - margin);
            bool cursorNearBottom = p.CursorDip.X >= work.Left && p.CursorDip.X <= work.Right && p.CursorDip.Y >= work.Bottom - 100;
            double desiredLeft = cursorNearBottom ? p.CursorDip.X - w / 2.0 : work.Right - w - margin;
            left = Math.Clamp(desiredLeft, work.Left + margin, Math.Max(work.Left + margin, work.Right - w - margin));
        }

        if (!taskbarBottom && !taskbarTop && !taskbarLeft && !taskbarRight)
        {
            _anchoredBottom = true;
            top = Math.Max(work.Top + margin, work.Bottom - h - margin);
        }

        ApplyDipPosition(left, top, p);
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isAdjustingBounds || !_hasPositionedOnce || !IsVisible || WindowState == WindowState.Minimized || !e.HeightChanged)
            return;

        _isAdjustingBounds = true;
        try
        {
            var p = NativeMethods.GetMonitorForWindow(this);
            var work = p.WorkAreaDip;
            const double margin = 12.0;

            double maxH = Math.Max(320, work.Height - margin * 2);
            if (Math.Abs(MaxHeight - maxH) > 0.5)
                MaxHeight = maxH;

            double h = Math.Min(e.NewSize.Height, maxH);
            double bottomLimit = work.Bottom - margin;

            if (_anchoredBottom && !_userMovedWindow)
            {
                double desiredTop = Math.Max(work.Top + margin, bottomLimit - h);
                ApplyDipTop(desiredTop, p);
            }
            else
            {
                ClampToWorkArea(p, h);
                if (_userMovedWindow)
                    SaveCurrentPhysicalPosition();
            }
        }
        finally
        {
            _isAdjustingBounds = false;
        }
    }

    private void ClampToWorkArea(NativeMethods.MonitorPlacement p, double? knownHeight = null)
    {
        var work = p.WorkAreaDip;
        double w = Width;
        double h = knownHeight ?? (ActualHeight > 10 ? ActualHeight : MinHeight);
        const double margin = 12.0;

        double maxLeft = Math.Max(work.Left + margin, work.Right - w - margin);
        double maxTop = Math.Max(work.Top + margin, work.Bottom - h - margin);

        var (curLeft, curTop) = ToDipPosition(p);
        double clampedLeft = Math.Clamp(curLeft, work.Left + margin, maxLeft);
        double clampedTop = Math.Clamp(curTop, work.Top + margin, maxTop);
        ApplyDipPosition(clampedLeft, clampedTop, p);
    }

    private (double LeftDip, double TopDip) ToDipPosition(NativeMethods.MonitorPlacement p)
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            double wpfScaleX = target.TransformToDevice.M11;
            double wpfScaleY = target.TransformToDevice.M22;
            if (wpfScaleX > 0 && wpfScaleY > 0 && p.ScaleX > 0 && p.ScaleY > 0)
                return (Left * wpfScaleX / p.ScaleX, Top * wpfScaleY / p.ScaleY);
        }

        return (Left, Top);
    }

    private void ApplyDipTop(double top, NativeMethods.MonitorPlacement p)
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            double wpfScaleY = target.TransformToDevice.M22;
            if (wpfScaleY > 0)
            {
                Top = top * p.ScaleY / wpfScaleY;
                return;
            }
        }

        Top = top;
    }

    private void ApplyDipPosition(double left, double top, NativeMethods.MonitorPlacement p)
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            double wpfScaleX = target.TransformToDevice.M11;
            double wpfScaleY = target.TransformToDevice.M22;
            if (wpfScaleX > 0 && wpfScaleY > 0)
            {
                Left = left * p.ScaleX / wpfScaleX;
                Top = top * p.ScaleY / wpfScaleY;
                return;
            }
        }

        Left = left;
        Top = top;
    }

    private void BuildProfiles()
    {
        ProfilesPanel.Children.Clear();
        var profiles = _desk.Config.Profiles;
        if (profiles.Count == 0)
        {
            ProfilesPanel.Children.Add(new TextBlock
            {
                Text = "No profiles configured",
                Style = (Style)Resources["MutedTextStyle"]
            });
            return;
        }

        foreach (var profile in profiles)
        {
            bool active = UiHelpers.IsProfileActive(_desk, profile);
            string title = string.IsNullOrWhiteSpace(profile.Name) ? "Unnamed" : profile.Name;

            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (active)
            {
                var dot = new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                dot.SetResourceReference(Shape.FillProperty, "AccentBrush");
                content.Children.Add(dot);
            }

            var textBlock = new TextBlock
            {
                Text = title,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                FontSize = 12
            };
            textBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            content.Children.Add(textBlock);

            var btn = new Button
            {
                Style = (Style)Resources["FluentButtonStyle"],
                Content = content,
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(0, 0, 6, 4),
                ToolTip = string.IsNullOrWhiteSpace(profile.Shortcut) ? $"Apply {title}" : $"Apply {title} ({profile.Shortcut})"
            };
            if (active)
            {
                btn.SetResourceReference(BackgroundProperty, "AccentSubtleBrush");
                btn.SetResourceReference(BorderBrushProperty, "AccentBorderBrush");
            }
            btn.Click += (_, _) => _desk.Apply(profile);
            ProfilesPanel.Children.Add(btn);
        }
    }

    private void BuildAudio()
    {
        bool prevUpdating = _isUpdatingUi;
        _isUpdatingUi = true;
        try
        {
            var outputs = UiHelpers.OrderedEndpoints(_desk, input: false);
            var activeOutput = ActiveOutput();

            OutputControlRow.IsEnabled = activeOutput is not null;
            OutputChooserButton.IsEnabled = outputs.Count > 0;
            if (activeOutput is not null)
            {
                ActiveOutputStatusText.Text = _desk.Name(activeOutput.Id, activeOutput.Name);
                OutputMuteIcon.Data = activeOutput.Muted ? UiHelpers.Icons.SpeakerMuted : UiHelpers.Icons.Speaker;
                OutputMuteIcon.SetResourceReference(Shape.StrokeProperty, activeOutput.Muted ? "DangerBrush" : "TextPrimaryBrush");
                if (!_isDraggingOutput)
                    OutputVolumeSlider.Value = Math.Clamp(activeOutput.Volume, 0, 100);
                OutputVolumeText.Text = activeOutput.Muted ? "Muted" : $"{activeOutput.Volume}%";
            }
            else
            {
                ActiveOutputStatusText.Text = "No output device";
                OutputMuteIcon.Data = UiHelpers.Icons.SpeakerMuted;
                OutputMuteIcon.SetResourceReference(Shape.StrokeProperty, "TextMutedBrush");
                OutputVolumeSlider.Value = 0;
                OutputVolumeText.Text = "—";
            }

            OutputChooserChevron.Data = _isOutputChooserExpanded ? UiHelpers.Icons.ChevronUp : UiHelpers.Icons.ChevronDown;
            OutputEndpointsStack.Children.Clear();
            OutputEndpointsStack.Visibility = _isOutputChooserExpanded ? Visibility.Visible : Visibility.Collapsed;
            if (_isOutputChooserExpanded)
            {
                BuildEndpointGroup(
                    OutputEndpointsStack,
                    outputs,
                    emptyMessage: "No active output devices.",
                    showUnavailable: _showUnavailableOutputs,
                    toggleUnavailable: () =>
                    {
                        _showUnavailableOutputs = !_showUnavailableOutputs;
                        BuildAudio();
                    });
            }

            var inputs = UiHelpers.OrderedEndpoints(_desk, input: true);
            var activeInput = ActiveInput();

            InputControlRow.IsEnabled = activeInput is not null;
            InputChooserButton.IsEnabled = inputs.Count > 0;
            MicTestButton.IsEnabled = activeInput is not null && activeInput.Available;
            if (_isMicTesting && (activeInput is null || !activeInput.Available || !string.Equals(activeInput.Id, _testingMicId, StringComparison.OrdinalIgnoreCase)))
                StopMicMeterImmediate();

            if (activeInput is not null)
            {
                ActiveInputStatusText.Text = _desk.Name(activeInput.Id, activeInput.Name);
                InputMuteIcon.Data = activeInput.Muted ? UiHelpers.Icons.MicMuted : UiHelpers.Icons.Mic;
                InputMuteIcon.SetResourceReference(Shape.StrokeProperty, activeInput.Muted ? "DangerBrush" : "TextPrimaryBrush");
                if (!_isDraggingInput)
                    InputVolumeSlider.Value = Math.Clamp(activeInput.Volume, 0, 100);
                InputVolumeText.Text = activeInput.Muted ? "Muted" : $"{activeInput.Volume}%";
            }
            else
            {
                StopMicMeterImmediate();
                ActiveInputStatusText.Text = "No microphone";
                InputMuteIcon.Data = UiHelpers.Icons.MicMuted;
                InputMuteIcon.SetResourceReference(Shape.StrokeProperty, "TextMutedBrush");
                InputVolumeSlider.Value = 0;
                InputVolumeText.Text = "—";
            }

            InputChooserChevron.Data = _isInputChooserExpanded ? UiHelpers.Icons.ChevronUp : UiHelpers.Icons.ChevronDown;
            InputEndpointsStack.Children.Clear();
            InputEndpointsStack.Visibility = _isInputChooserExpanded ? Visibility.Visible : Visibility.Collapsed;
            if (_isInputChooserExpanded)
            {
                BuildEndpointGroup(
                    InputEndpointsStack,
                    inputs,
                    emptyMessage: "No active microphone inputs.",
                    showUnavailable: _showUnavailableInputs,
                    toggleUnavailable: () =>
                    {
                        _showUnavailableInputs = !_showUnavailableInputs;
                        BuildAudio();
                    });
            }
        }
        finally
        {
            _isUpdatingUi = prevUpdating;
        }
    }

    private void BuildEndpointGroup(
        StackPanel host,
        IReadOnlyList<Endpoint> endpoints,
        string emptyMessage,
        bool showUnavailable,
        Action toggleUnavailable)
    {
        var available = endpoints.Where(e => e.Available).ToList();
        var unavailable = endpoints.Where(e => !e.Available).ToList();

        if (available.Count == 0)
        {
            host.Children.Add(BuildEmptyHint(emptyMessage));
        }
        else
        {
            foreach (var ep in available)
                host.Children.Add(BuildEndpointRow(ep));
        }

        if (unavailable.Count == 0)
            return;

        var toggleBtn = new Button
        {
            Style = (Style)Resources["FluentGhostButtonStyle"],
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(4, 3, 4, 3),
            Margin = new Thickness(0, 4, 0, 0)
        };
        var labelStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var chev = new Path
        {
            Width = 9,
            Height = 9,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.8,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Data = showUnavailable ? UiHelpers.Icons.ChevronUp : UiHelpers.Icons.ChevronDown
        };
        chev.SetResourceReference(Shape.StrokeProperty, "TextMutedBrush");
        var lbl = new TextBlock
        {
            Text = showUnavailable ? $"Hide unavailable ({unavailable.Count})" : $"Show unavailable ({unavailable.Count})",
            FontSize = 11
        };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        labelStack.Children.Add(chev);
        labelStack.Children.Add(lbl);
        toggleBtn.Content = labelStack;
        toggleBtn.Click += (_, _) => toggleUnavailable();
        host.Children.Add(toggleBtn);

        if (showUnavailable)
        {
            foreach (var ep in unavailable)
                host.Children.Add(BuildEndpointRow(ep));
        }
    }

    private UIElement BuildEndpointRow(Endpoint ep)
    {
        bool available = ep.Available;
        bool isDefault = ep.Default;
        string displayName = _desk.Name(ep.Id, ep.Name);
        bool pinned = UiHelpers.IsPinned(_desk.Config, ep.Id);

        var row = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 6, 8, 6),
            Margin = new Thickness(0, 2, 0, 0),
            BorderThickness = new Thickness(1),
            Cursor = available ? Cursors.Hand : Cursors.Arrow,
            Opacity = available ? 1.0 : 0.56
        };

        if (isDefault)
        {
            row.SetResourceReference(Border.BackgroundProperty, "AccentSubtleBrush");
            row.SetResourceReference(Border.BorderBrushProperty, "AccentBorderBrush");
        }
        else
        {
            row.SetResourceReference(Border.BackgroundProperty, "CardElevatedBrush");
            row.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }

        if (available)
        {
            row.MouseEnter += (_, _) =>
            {
                if (!isDefault) row.SetResourceReference(Border.BackgroundProperty, "ControlHoverBrush");
            };
            row.MouseLeave += (_, _) =>
            {
                if (!isDefault) row.SetResourceReference(Border.BackgroundProperty, "CardElevatedBrush");
            };
            row.MouseLeftButtonUp += (_, _) =>
            {
                if (ep.Input && _isMicTesting)
                    StopMicMeterImmediate();
                _desk.Select(ep.Id);
            };
        }

        if (!string.Equals(displayName, ep.Name, StringComparison.Ordinal))
            row.ToolTip = $"Hardware: {ep.Name}";

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new Ellipse
        {
            Width = 7,
            Height = 7,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        dot.SetResourceReference(Shape.FillProperty, isDefault ? "AccentBrush" : (available ? "TextMutedBrush" : "DividerBrush"));
        grid.Children.Add(dot);

        var namePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var nameText = new TextBlock
        {
            Text = displayName,
            FontSize = 12,
            FontWeight = isDefault ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 220
        };
        nameText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        namePanel.Children.Add(nameText);
        if (pinned)
        {
            var pinTag = new TextBlock
            {
                Text = "Pinned",
                FontSize = 10,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            pinTag.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            namePanel.Children.Add(pinTag);
        }
        Grid.SetColumn(namePanel, 1);
        grid.Children.Add(namePanel);

        var rightPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!available)
        {
            var statePill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1, 6, 1)
            };
            statePill.SetResourceReference(Border.BackgroundProperty, "ControlBackgroundBrush");
            var stateText = new TextBlock { Text = ep.State, FontSize = 10.5 };
            stateText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            statePill.Child = stateText;
            rightPanel.Children.Add(statePill);
        }
        else
        {
            var volText = new TextBlock
            {
                Text = ep.Muted ? "Muted" : $"{ep.Volume}%",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            volText.SetResourceReference(TextBlock.ForegroundProperty, ep.Muted ? "DangerBrush" : "TextSecondaryBrush");
            rightPanel.Children.Add(volText);

            var quickMuteBtn = new Button
            {
                Style = (Style)Resources["FluentGhostButtonStyle"],
                Width = 22,
                Height = 22,
                Padding = new Thickness(3),
                ToolTip = ep.Muted ? "Unmute" : "Mute"
            };
            var iconPath = new Path
            {
                Width = 12,
                Height = 12,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.6,
                Data = ep.Input
                    ? (ep.Muted ? UiHelpers.Icons.MicMuted : UiHelpers.Icons.Mic)
                    : (ep.Muted ? UiHelpers.Icons.SpeakerMuted : UiHelpers.Icons.Speaker)
            };
            iconPath.SetResourceReference(Shape.StrokeProperty, ep.Muted ? "DangerBrush" : "TextMutedBrush");
            quickMuteBtn.Content = iconPath;
            quickMuteBtn.Click += (_, e) =>
            {
                e.Handled = true;
                _desk.Mute(ep.Id, !ep.Muted);
            };
            rightPanel.Children.Add(quickMuteBtn);
        }
        Grid.SetColumn(rightPanel, 2);
        grid.Children.Add(rightPanel);

        row.Child = grid;
        return row;
    }

    private void RefreshCameraControls()
    {
        var cameras = _desk.Cameras.Where(c => !UiHelpers.IsHidden(_desk.Config, c.Id)).ToList();
        if (cameras.Count == 0)
            cameras = _desk.Cameras.ToList();

        var choices = cameras
            .Select(c => new CameraChoice(c.Id, c.External ? $"{_desk.Name(c.Id, c.Name)} (External)" : _desk.Name(c.Id, c.Name)))
            .ToList();

        CameraSelector.ItemsSource = choices;
        CameraSelector.DisplayMemberPath = nameof(CameraChoice.Label);

        SyncIdleCameraSelection(choices);

        CameraMirrorToggle.IsChecked = _desk.Config.Mirror;
        CameraMirrorTransform.ScaleX = _desk.Config.Mirror ? -1 : 1;

        UpdateCameraOverlay();
    }

    private void SyncIdleCameraSelection(IReadOnlyList<CameraChoice>? existingChoices = null)
    {
        var choices = existingChoices ?? (CameraSelector.ItemsSource as IReadOnlyList<CameraChoice>);
        if (choices is null || choices.Count == 0)
        {
            CameraHeaderSubtitle.Text = "No camera";
            return;
        }

        CameraChoice? selected = null;
        if ((_isCameraStreaming || _isCameraStarting) && !string.IsNullOrWhiteSpace(_activeCameraId))
        {
            selected = choices.FirstOrDefault(c => string.Equals(c.Id, _activeCameraId, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(_desk.Config.CameraId))
                selected = choices.FirstOrDefault(c => string.Equals(c.Id, _desk.Config.CameraId, StringComparison.OrdinalIgnoreCase));
            if (selected is null)
            {
                var preferred = UiHelpers.ResolvePreferredCamera(_desk);
                if (preferred is not null)
                    selected = choices.FirstOrDefault(c => string.Equals(c.Id, preferred.Id, StringComparison.OrdinalIgnoreCase));
            }
        }
        selected ??= choices[0];

        bool prevUpdating = _isUpdatingUi;
        _isUpdatingUi = true;
        try
        {
            CameraSelector.SelectedItem = selected;
            CameraHeaderSubtitle.Text = selected.Label;
        }
        finally
        {
            _isUpdatingUi = prevUpdating;
        }
    }

    private void UpdateCameraOverlay(string? errorTitle = null, string? errorHint = null)
    {
        bool hasCamera = CameraSelector.Items.Count > 0;
        CameraStartButton.IsEnabled = hasCamera && !_isCameraStarting;
        CameraLargerViewButton.IsEnabled = hasCamera;

        if (_isCameraStreaming)
        {
            CameraIdleOverlay.Visibility = Visibility.Collapsed;
            CameraStopOverlayButton.Visibility = Visibility.Visible;
        }
        else
        {
            CameraIdleOverlay.Visibility = Visibility.Visible;
            CameraStopOverlayButton.Visibility = Visibility.Collapsed;
            CameraOverlayTitle.Text = errorTitle ?? (hasCamera ? "Camera is off" : "No camera detected");
            if (!string.IsNullOrWhiteSpace(errorHint))
            {
                CameraOverlayHint.Text = errorHint;
                CameraOverlayHint.Visibility = Visibility.Visible;
            }
            else
            {
                CameraOverlayHint.Visibility = Visibility.Collapsed;
            }
            CameraStartButton.Content = errorTitle is not null ? "Retry" : "Start Preview";
            CameraStartButton.Visibility = _isCameraStarting || !hasCamera ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private async Task StartCameraPreviewAsync()
    {
        if (CameraSelector.SelectedItem is not CameraChoice choice)
        {
            UpdateCameraOverlay("No camera detected", "Connect a camera and refresh.");
            return;
        }

        _onWillStartCamera?.Invoke();
        StopCameraImmediate(syncSelector: false);
        int token = unchecked(++_cameraSessionToken);
        _isCameraStarting = true;
        _activeCameraId = choice.Id;
        UpdateCameraOverlay("Starting camera...", choice.Label);

        try
        {
            await _desk.StartAsync(choice.Id, frame => OnCameraFrameReceived(frame, token));

            if (token != _cameraSessionToken || _isClosing || _isClosed)
                return;

            _isCameraStarting = false;
            _isCameraStreaming = true;
            UpdateCameraOverlay();
        }
        catch (Exception ex)
        {
            if (token != _cameraSessionToken || _isClosing || _isClosed) return;
            _isCameraStarting = false;
            _isCameraStreaming = false;
            _activeCameraId = null;
            CameraPreviewImage.Source = null;
            try { _desk.Stop(); } catch { }
            UpdateCameraOverlay("Camera start failed", ex.Message);
        }
    }

    private void OnCameraFrameReceived(BitmapSource frame, int token)
    {
        if (frame is null || token != _cameraSessionToken || _isClosing || _isClosed) return;

        Volatile.Write(ref _pendingFrame, frame);
        if (Interlocked.Exchange(ref _frameDispatchQueued, 1) == 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                Interlocked.Exchange(ref _frameDispatchQueued, 0);
                if (token != _cameraSessionToken || _isClosing || _isClosed || !_isCameraStreaming || !IsVisible || WindowState == WindowState.Minimized)
                {
                    Interlocked.Exchange(ref _pendingFrame, null);
                    return;
                }

                var next = Interlocked.Exchange(ref _pendingFrame, null);
                if (next is not null)
                    CameraPreviewImage.Source = next;
            });
        }
    }

    private void BuildPeripherals()
    {
        var devices = UiHelpers.OrderedPeripherals(_desk);
        int connectedCount = devices.Count(d => d.Connected);
        DevicesCountText.Text = devices.Count == 0
            ? "None"
            : $"{connectedCount}/{devices.Count} connected";

        DevicesStack.Children.Clear();
        if (!_isPeripheralsExpanded)
            return;

        if (devices.Count == 0)
        {
            DevicesStack.Children.Add(BuildEmptyHint("No peripherals detected."));
            return;
        }

        var bluetooth = devices.Where(UiHelpers.IsBluetoothDevice).ToList();
        var other = devices.Where(d => !UiHelpers.IsBluetoothDevice(d)).ToList();

        if (bluetooth.Count > 0)
        {
            DevicesStack.Children.Add(BuildGroupHeader("Bluetooth"));
            foreach (var d in bluetooth)
                DevicesStack.Children.Add(BuildPeripheralRow(d, isBluetooth: true));
        }

        if (other.Count > 0)
        {
            DevicesStack.Children.Add(BuildGroupHeader("Connected Peripherals", topMargin: bluetooth.Count > 0 ? 8 : 0));
            foreach (var d in other)
                DevicesStack.Children.Add(BuildPeripheralRow(d, isBluetooth: false));
        }
    }

    private TextBlock BuildGroupHeader(string title, double topMargin = 0)
    {
        var tb = new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(2, topMargin, 0, 4)
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        return tb;
    }

    private Border BuildPeripheralRow(Peripheral dev, bool isBluetooth)
    {
        string displayName = _desk.Name(dev.Id, dev.Name);
        bool expanded = _expandedDevices.Contains(dev.Id);
        bool pinned = UiHelpers.IsPinned(_desk.Config, dev.Id);

        var container = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 0, 0, 5),
            BorderThickness = new Thickness(1)
        };
        container.SetResourceReference(Border.BackgroundProperty, "CardElevatedBrush");
        container.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");

        var stack = new StackPanel();

        var headerGrid = new Grid { Cursor = Cursors.Hand };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Path
        {
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.6,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Data = isBluetooth ? UiHelpers.Icons.Bluetooth : UiHelpers.Icons.UsbDevice
        };
        icon.SetResourceReference(Shape.StrokeProperty, dev.Connected ? "AccentBrush" : "TextMutedBrush");
        headerGrid.Children.Add(icon);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        var titleText = new TextBlock
        {
            Text = displayName,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            MaxWidth = 185,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        titleRow.Children.Add(titleText);
        if (pinned)
        {
            var pinLbl = new TextBlock
            {
                Text = "★",
                FontSize = 10,
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            pinLbl.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            titleRow.Children.Add(pinLbl);
        }
        titleStack.Children.Add(titleRow);

        string battText = UiHelpers.FormatBatteryText(dev, _desk.Config.LowBattery, out bool isLowBatt, out bool isBattUnavail);
        var subRow = new TextBlock
        {
            Text = $"{dev.Category} · {battText}",
            FontSize = 10.5,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        subRow.SetResourceReference(TextBlock.ForegroundProperty, isLowBatt ? "WarningBrush" : (isBattUnavail ? "TextMutedBrush" : "TextSecondaryBrush"));
        titleStack.Children.Add(subRow);

        Grid.SetColumn(titleStack, 1);
        headerGrid.Children.Add(titleStack);

        var rightBadges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var statusPill = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(6, 0, 6, 0)
        };
        statusPill.SetResourceReference(Border.BackgroundProperty, dev.Connected ? "SuccessSubtleBrush" : "ControlBackgroundBrush");
        var statusText = new TextBlock
        {
            Text = dev.Connected ? "Connected" : (isBluetooth ? "Paired" : "Offline"),
            FontSize = 10.5,
            FontWeight = FontWeights.Medium
        };
        statusText.SetResourceReference(TextBlock.ForegroundProperty, dev.Connected ? "SuccessBrush" : "TextMutedBrush");
        statusPill.Child = statusText;
        rightBadges.Children.Add(statusPill);

        var chevron = new Path
        {
            Width = 10,
            Height = 10,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.8,
            VerticalAlignment = VerticalAlignment.Center,
            Data = expanded ? UiHelpers.Icons.ChevronUp : UiHelpers.Icons.ChevronDown
        };
        chevron.SetResourceReference(Shape.StrokeProperty, "TextMutedBrush");
        rightBadges.Children.Add(chevron);

        Grid.SetColumn(rightBadges, 2);
        headerGrid.Children.Add(rightBadges);

        headerGrid.MouseLeftButtonUp += (_, _) =>
        {
            if (!_expandedDevices.Remove(dev.Id))
                _expandedDevices.Add(dev.Id);
            BuildPeripherals();
        };

        stack.Children.Add(headerGrid);

        if (expanded)
        {
            var details = new Border
            {
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(8, 7, 8, 4),
                BorderThickness = new Thickness(0, 1, 0, 0)
            };
            details.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");

            var detailStack = new StackPanel();
            if (!string.Equals(displayName, dev.Name, StringComparison.Ordinal))
                detailStack.Children.Add(BuildDetailLine("Hardware Name", dev.Name));
            detailStack.Children.Add(BuildDetailLine("Connection", dev.Connection));
            detailStack.Children.Add(BuildDetailLine("Battery", battText));
            detailStack.Children.Add(BuildDetailLine("Hardware", string.IsNullOrWhiteSpace(dev.Hardware) ? "Not reported" : dev.Hardware));
            detailStack.Children.Add(BuildDetailLine("Updated", dev.Updated.HasValue ? dev.Updated.Value.ToLocalTime().ToString("g") : "Not yet scanned"));
            detailStack.Children.Add(BuildDetailLine("Device ID", dev.Id));

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var pinBtn = new Button
            {
                Style = (Style)Resources["FluentButtonStyle"],
                Content = pinned ? "Unpin" : "Pin",
                FontSize = 11,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 0)
            };
            pinBtn.Click += (_, _) =>
            {
                var pref = UiHelpers.GetOrCreatePreference(_desk.Config, dev.Id);
                pref.Pinned = !pref.Pinned;
                _desk.Save();
                BuildPeripherals();
            };
            actions.Children.Add(pinBtn);

            var hideBtn = new Button
            {
                Style = (Style)Resources["FluentButtonStyle"],
                Content = "Hide",
                FontSize = 11,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 0)
            };
            hideBtn.Click += (_, _) =>
            {
                var pref = UiHelpers.GetOrCreatePreference(_desk.Config, dev.Id);
                pref.Hidden = true;
                _desk.Save();
                BuildPeripherals();
            };
            actions.Children.Add(hideBtn);

            if (isBluetooth)
            {
                var btBtn = new Button
                {
                    Style = (Style)Resources["FluentButtonStyle"],
                    Content = "Bluetooth Settings",
                    FontSize = 11,
                    Padding = new Thickness(8, 3, 8, 3)
                };
                btBtn.Click += (_, _) => UiHelpers.OpenWindowsSettings("ms-settings:bluetooth", _notify);
                actions.Children.Add(btBtn);
            }

            detailStack.Children.Add(actions);
            details.Child = detailStack;
            stack.Children.Add(details);
        }

        container.Child = stack;
        return container;
    }

    private UIElement BuildDetailLine(string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var lbl = new TextBlock { Text = label, FontSize = 10.5 };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        var val = new TextBlock
        {
            Text = value,
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap
        };
        val.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        Grid.SetColumn(val, 1);

        g.Children.Add(lbl);
        g.Children.Add(val);
        return g;
    }

    private TextBlock BuildEmptyHint(string text)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            Margin = new Thickness(4, 4, 4, 2)
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        return tb;
    }

    private Endpoint? ActiveOutput() =>
        _desk.Audio.FirstOrDefault(e => !e.Input && e.Default)
        ?? _desk.Audio.FirstOrDefault(e => !e.Input && e.Available);

    private Endpoint? ActiveInput() =>
        _desk.Audio.FirstOrDefault(e => e.Input && e.Default)
        ?? _desk.Audio.FirstOrDefault(e => e.Input && e.Available);

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed)
            return;

        if (e.OriginalSource is DependencyObject source && FindAncestorButton(source) is not null)
            return;

        _userMovedWindow = true;
        _pendingSavedPositionRestore = false;
        _session.HasUserPosition = true;
        DragMove();
        SaveCurrentPhysicalPosition();
    }

    private static ButtonBase? FindAncestorButton(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is ButtonBase button)
                return button;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void TopmostButton_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        bool topmost = TopmostButton.IsChecked == true;
        _desk.Config.Topmost = topmost;
        Topmost = topmost;
        _desk.Save();
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _desk.Refresh();
        ShowToast("Refreshing devices...");
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        Dismiss();
        _openSettings();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => Dismiss();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Dismiss();

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        Dismiss();
        _exit();
    }

    private void DismissToast_Click(object sender, RoutedEventArgs e) =>
        ToastBanner.Visibility = Visibility.Collapsed;

    private void OutputChooserButton_Click(object sender, RoutedEventArgs e)
    {
        _isOutputChooserExpanded = !_isOutputChooserExpanded;
        BuildAudio();
    }

    private void InputChooserButton_Click(object sender, RoutedEventArgs e)
    {
        _isInputChooserExpanded = !_isInputChooserExpanded;
        BuildAudio();
    }

    private void OutputMuteButton_Click(object sender, RoutedEventArgs e)
    {
        var ep = ActiveOutput();
        if (ep is not null)
            _desk.Mute(ep.Id, !ep.Muted);
    }

    private void OutputSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e) => _isDraggingOutput = true;
    private void OutputSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e) => _isDraggingOutput = false;
    private void OutputSlider_LostMouseCapture(object sender, MouseEventArgs e) => _isDraggingOutput = false;

    private void OutputVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi) return;
        var ep = ActiveOutput();
        if (ep is null) return;
        int val = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        OutputVolumeText.Text = ep.Muted ? "Muted" : $"{val}%";
        _desk.Volume(ep.Id, val);
    }

    private void InputMuteButton_Click(object sender, RoutedEventArgs e)
    {
        var ep = ActiveInput();
        if (ep is not null)
            _desk.Mute(ep.Id, !ep.Muted);
    }

    private void InputSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e) => _isDraggingInput = true;
    private void InputSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e) => _isDraggingInput = false;
    private void InputSlider_LostMouseCapture(object sender, MouseEventArgs e) => _isDraggingInput = false;

    private void InputVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi) return;
        var ep = ActiveInput();
        if (ep is null) return;
        int val = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        InputVolumeText.Text = ep.Muted ? "Muted" : $"{val}%";
        _desk.Volume(ep.Id, val);
    }

    private void MicTestButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isMicTesting)
        {
            StopMicMeterImmediate();
            return;
        }

        var ep = ActiveInput();
        if (ep is null || !ep.Available) return;

        _testingMicId = ep.Id;
        _isMicTesting = true;
        MicTestButton.Content = "Stop Test";
        MicMeterPanel.Visibility = Visibility.Visible;
        _micTimer.Start();
    }

    private void MicTimer_Tick(object? sender, EventArgs e)
    {
        if (_isClosing || _isClosed || !_isMicTesting || !IsVisible || WindowState == WindowState.Minimized || string.IsNullOrWhiteSpace(_testingMicId))
        {
            StopMicMeterImmediate();
            return;
        }

        var bound = _desk.Audio.FirstOrDefault(x => x.Input && string.Equals(x.Id, _testingMicId, StringComparison.OrdinalIgnoreCase));
        if (bound is null || !bound.Available || !bound.Default)
        {
            StopMicMeterImmediate();
            return;
        }

        float peak;
        try
        {
            peak = Math.Clamp(_desk.Peak(_testingMicId), 0f, 1f);
        }
        catch (Exception ex)
        {
            StopMicMeterImmediate();
            ShowToast($"Microphone capture error: {ex.Message}");
            return;
        }
        double trackWidth = (MicMeterFill.Parent as FrameworkElement)?.ActualWidth ?? 260;
        if (trackWidth <= 0) trackWidth = 260;

        MicMeterFill.Width = trackWidth * peak;
        int pct = (int)Math.Round(peak * 100f);
        MicMeterValueText.Text = $"{pct}%";

        string brushKey = peak >= 0.88f ? "DangerBrush" : (peak >= 0.65f ? "WarningBrush" : "SuccessBrush");
        MicMeterFill.SetResourceReference(Border.BackgroundProperty, brushKey);
    }

    private void CameraExpandButton_Click(object sender, RoutedEventArgs e)
    {
        _isCameraExpanded = !_isCameraExpanded;
        SyncSectionExpandChrome();

        if (!_isCameraExpanded)
            StopCameraImmediate();
    }

    private void PeripheralsExpandButton_Click(object sender, RoutedEventArgs e)
    {
        _isPeripheralsExpanded = !_isPeripheralsExpanded;
        SyncSectionExpandChrome();
        BuildPeripherals();
    }

    private void SystemExpandButton_Click(object sender, RoutedEventArgs e)
    {
        _isSystemExpanded = !_isSystemExpanded;
        SyncSectionExpandChrome();
    }

    private bool ShouldSampleSystem() =>
        !_isClosing &&
        !_isClosed &&
        IsVisible &&
        WindowState != WindowState.Minimized &&
        (_desk.Modules?.Options.CoreEnabled ?? true);

    private void SyncSystemSampling()
    {
        if (ShouldSampleSystem())
        {
            if (_systemMonitorCts is null)
                StartSystemMonitor();
        }
        else
        {
            StopSystemMonitor();
        }
    }

    private void StartSystemMonitor()
    {
        if (_systemMonitorCts is not null || !ShouldSampleSystem())
            return;

        int token = unchecked(++_systemRunToken);
        var cts = new CancellationTokenSource();
        var previousTask = _systemMonitorTask;
        _systemMonitorCts = cts;
        _systemMonitorTask = RunSystemMonitorLoopAsync(token, cts, previousTask);
    }

    private void StopSystemMonitor()
    {
        unchecked { _systemRunToken++; }
        var cts = _systemMonitorCts;
        _systemMonitorCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    private async Task RunSystemMonitorLoopAsync(int token, CancellationTokenSource cts, Task? previousTask)
    {
        try
        {
            if (previousTask is not null && !previousTask.IsCompleted)
            {
                try { await previousTask; }
                catch { /* Prior run handled its own errors; wait only to prevent overlapping runs. */ }

                if (!Dispatcher.CheckAccess())
                    await Dispatcher.InvokeAsync(() => { });
            }

            if (cts.IsCancellationRequested || token != _systemRunToken || !ShouldSampleSystem())
                return;

            await _systemMonitor.RunAsync(
                snapshot => OnSystemSnapshot(snapshot, token, cts.Token),
                cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"System monitor failed: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_systemMonitorCts, cts))
                _systemMonitorCts = null;
            cts.Dispose();
        }
    }

    private void OnSystemSnapshot(SystemSnapshot snapshot, int token, CancellationToken cancellationToken)
    {
        if (token != _systemRunToken || cancellationToken.IsCancellationRequested || !ShouldSampleSystem())
            return;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnSystemSnapshot(snapshot, token, cancellationToken));
            return;
        }

        ApplySystemSnapshot(snapshot);
    }

    private void ApplySystemSnapshot(SystemSnapshot snapshot)
    {
        SystemSummaryText.Text = SystemFormat.FormatSummary(snapshot);

        double cpuRatio = SystemFormat.PercentRatio(snapshot.Cpu);
        SystemCpuText.Text = SystemFormat.FormatPercent(snapshot.Cpu);
        ApplySystemBar(SystemCpuFillCol, SystemCpuRestCol, SystemCpuBarFill, cpuRatio, BarBrushKey(cpuRatio, warnAt: 0.75, dangerAt: 0.90));

        double memRatio = SystemFormat.UsageRatio(snapshot.MemoryUsed, snapshot.MemoryTotal);
        SystemMemoryText.Text = SystemFormat.FormatMemory(snapshot.MemoryUsed, snapshot.MemoryTotal);
        ApplySystemBar(SystemMemoryFillCol, SystemMemoryRestCol, SystemMemoryBarFill, memRatio, BarBrushKey(memRatio, warnAt: 0.80, dangerAt: 0.90));

        double diskRatio = SystemFormat.DiskUsedRatio(snapshot.DiskFree, snapshot.DiskTotal);
        SystemDiskLabel.Text = SystemFormat.FormatDiskLabel(snapshot.DriveName);
        SystemDiskText.Text = SystemFormat.FormatDiskFree(snapshot.DiskFree);
        ApplySystemBar(SystemDiskFillCol, SystemDiskRestCol, SystemDiskBarFill, diskRatio, BarBrushKey(diskRatio, warnAt: 0.80, dangerAt: 0.90));

        SystemNetDownText.Text = SystemFormat.FormatRate(snapshot.DownloadBytesPerSecond);
        SystemNetUpText.Text = SystemFormat.FormatRate(snapshot.UploadBytesPerSecond);

        string? battery = SystemFormat.FormatBattery(snapshot.BatteryPercent, snapshot.Charging);
        if (battery is not null)
        {
            SystemBatteryPanel.Visibility = Visibility.Visible;
            SystemBatteryText.Text = battery;
            Grid.SetColumn(SystemUptimePanel, 1);
            SystemUptimePanel.HorizontalAlignment = HorizontalAlignment.Right;
            SystemUptimeLabel.Width = double.NaN;
            SystemUptimeLabel.FontSize = 11;
            SystemUptimeLabel.Margin = new Thickness(0, 0, 5, 0);
            SetBrushResourceIfChanged(SystemUptimeLabel, TextBlock.ForegroundProperty, "TextMutedBrush");
        }
        else
        {
            SystemBatteryPanel.Visibility = Visibility.Collapsed;
            Grid.SetColumn(SystemUptimePanel, 0);
            SystemUptimePanel.HorizontalAlignment = HorizontalAlignment.Left;
            SystemUptimeLabel.Width = 58;
            SystemUptimeLabel.FontSize = 11.5;
            SystemUptimeLabel.Margin = new Thickness(0, 0, 6, 0);
            SetBrushResourceIfChanged(SystemUptimeLabel, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        }
        SystemUptimeText.Text = SystemFormat.FormatUptime(snapshot.Uptime);

        UpdateTopAppRows(snapshot.TopCpu, _topCpuRows, static a => SystemFormat.FormatAppCpu(a.Cpu));
        UpdateTopAppRows(snapshot.TopMemory, _topMemRows, static a => SystemFormat.FormatAppMemory(a.MemoryBytes));
    }

    private static string BarBrushKey(double ratio, double warnAt, double dangerAt) =>
        ratio >= dangerAt ? "DangerBrush" : (ratio >= warnAt ? "WarningBrush" : "AccentBrush");

    private static void ApplySystemBar(
        ColumnDefinition fillCol,
        ColumnDefinition restCol,
        Border fillBar,
        double ratio,
        string brushKey)
    {
        double clamped = Math.Clamp(ratio, 0.0, 1.0);
        fillCol.Width = new GridLength(clamped, GridUnitType.Star);
        restCol.Width = new GridLength(1.0 - clamped, GridUnitType.Star);
        fillBar.Visibility = clamped > 0.001 ? Visibility.Visible : Visibility.Collapsed;
        SetBrushResourceIfChanged(fillBar, Border.BackgroundProperty, brushKey);
    }

    private static void SetBrushResourceIfChanged(FrameworkElement element, DependencyProperty property, string brushKey)
    {
        if (!string.Equals(element.Tag as string, brushKey, StringComparison.Ordinal))
        {
            element.Tag = brushKey;
            element.SetResourceReference(property, brushKey);
        }
    }

    private static void UpdateTopAppRows(
        IReadOnlyList<AppUsage> apps,
        TopAppRow[] rows,
        Func<AppUsage, string> formatValue)
    {
        if (apps.Count == 0)
        {
            rows[0].NameText.Text = SystemFormat.Dash;
            SetBrushResourceIfChanged(rows[0].NameText, TextBlock.ForegroundProperty, "TextMutedBrush");
            rows[0].ValueText.Text = string.Empty;
            for (int i = 1; i < rows.Length; i++)
            {
                if (rows[i].Container is { } container)
                    container.Visibility = Visibility.Hidden;
            }
            return;
        }

        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (i < apps.Count)
            {
                var app = apps[i];
                if (row.Container is { } container)
                    container.Visibility = Visibility.Visible;
                row.NameText.Text = string.IsNullOrWhiteSpace(app.Name) ? SystemFormat.Dash : app.Name;
                SetBrushResourceIfChanged(row.NameText, TextBlock.ForegroundProperty, "TextPrimaryBrush");
                row.ValueText.Text = formatValue(app);
            }
            else
            {
                if (row.Container is { } container)
                    container.Visibility = Visibility.Hidden;
                row.NameText.Text = string.Empty;
                row.ValueText.Text = string.Empty;
            }
        }
    }

    private void CameraSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (CameraSelector.SelectedItem is CameraChoice choice)
        {
            CameraHeaderSubtitle.Text = choice.Label;
            _desk.Config.CameraId = choice.Id;
            _desk.Save();
            if (_isCameraStreaming || _isCameraStarting)
                _ = StartCameraPreviewAsync();
        }
    }

    private void CameraMirrorToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        bool mirror = CameraMirrorToggle.IsChecked == true;
        _desk.Config.Mirror = mirror;
        CameraMirrorTransform.ScaleX = mirror ? -1 : 1;
        _desk.Save();
    }

    private void CameraStartStopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isCameraStreaming || _isCameraStarting)
        {
            StopCameraImmediate();
        }
        else
        {
            _ = StartCameraPreviewAsync();
        }
    }

    private void CameraLargerViewButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedId = (CameraSelector.SelectedItem as CameraChoice)?.Id;
        bool wasStreaming = _isCameraStreaming || _isCameraStarting;
        Dismiss();
        _openLargerCamera(selectedId, wasStreaming);
    }

    private void CameraSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        Dismiss();
        UiHelpers.OpenWindowsSettings("ms-settings:camera", _notify);
    }

    private void BluetoothSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        Dismiss();
        UiHelpers.OpenWindowsSettings("ms-settings:bluetooth", _notify);
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        SyncSystemSampling();

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_isClosing || _isClosed)
            return;

        if (WindowState == WindowState.Minimized)
        {
            StopSystemMonitor();
            Dismiss();
            return;
        }

        SyncSystemSampling();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_isClosing || _isClosed)
            return;

        LastDeactivatedUtc = DateTime.UtcNow;
        _onDeactivated?.Invoke(LastDeactivatedUtc);
        Dismiss();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        SaveSessionState();
        _isClosing = true;
        StopMediaAndTimers(updateUi: false);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosing = true;
        _isClosed = true;
        Cleanup();
    }

    private void Cleanup()
    {
        if (_cleanedUp)
            return;
        _cleanedUp = true;

        StopMediaAndTimers(updateUi: false);

        _micTimer.Tick -= MicTimer_Tick;
        _toastTimer.Tick -= ToastTimer_Tick;

        SourceInitialized -= OnSourceInitialized;
        IsVisibleChanged -= OnIsVisibleChanged;
        StateChanged -= OnWindowStateChanged;
        SizeChanged -= OnWindowSizeChanged;
        Deactivated -= OnWindowDeactivated;
        PreviewKeyDown -= OnWindowPreviewKeyDown;
        Closing -= OnWindowClosing;
        Closed -= OnWindowClosed;

        ProfilesPanel.Children.Clear();
        OutputEndpointsStack.Children.Clear();
        InputEndpointsStack.Children.Clear();
        DevicesStack.Children.Clear();
        CameraSelector.ItemsSource = null;
        CameraPreviewImage.Source = null;
        Icon = null;
        _expandedDevices.Clear();
    }
}
