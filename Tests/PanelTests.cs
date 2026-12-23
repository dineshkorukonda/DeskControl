using DeskControl;
using DeskControl.UI;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

public class PanelTests
{
    [Fact]
    public async Task LoadAllWindowsAndDismissExplicitPreview()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string stage = "initializing";
        var thread = new Thread(() =>
        {
            try
            {
                var desk = new FakeDesk();
                var session = new FlyoutSessionState();
                var monitor = new FakeSystemMonitor();
                var panel = new FlyoutWindow(desk, () => {}, (_,_) => {}, _ => {}, () => {}, sessionState: session, systemMonitor: monitor);
                var settings = new SettingsWindow(desk, () => {}, () => {}, _ => {});
                var larger = new CameraPreviewWindow(desk, _ => {}, () => {});
                foreach (Window window in new Window[] { panel, settings, larger })
                {
                    Assert.False(window.ShowInTaskbar);
                    window.ApplyTemplate();
                    window.Measure(new Size(1000,900));
                    window.Arrange(new Rect(window.DesiredSize));
                    window.UpdateLayout();
                }
                Assert.Equal(0, monitor.Starts);
                Assert.Equal(Visibility.Collapsed, panel.SystemBodyPanel.Visibility);
                panel.ShowActivated = false;
                panel.Left = -10000;
                panel.MaxHeight = 880;
                stage = "show panel";
                panel.Show();
                panel.UpdateLayout();
                Assert.Equal(1, monitor.Starts);
                Assert.Equal("CPU 23%   RAM 61%", panel.SystemSummaryText.Text);
                Assert.False(panel.ShowInTaskbar);
                Assert.NotNull(panel.Icon);
                foreach (var window in new Window[] { panel, settings, larger })
                {
                    var color = Assert.IsType<System.Windows.Media.SolidColorBrush>(
                        window.FindResource(window == panel ? "ShellBackgroundBrush" : "WindowBackgroundBrush"));
                    Assert.Equal(System.Windows.Media.Colors.Black, color.Color);
                }
                if (Environment.GetEnvironmentVariable("DESKCONTROL_RENDER") is string file)
                    RenderShell(panel.RootShell, file, 420, 900);
                Assert.InRange(panel.ActualHeight, 350, 600);
                if (Environment.GetEnvironmentVariable("DESKCONTROL_RENDER_DIR") is string renderDir)
                {
                    System.IO.Directory.CreateDirectory(renderDir);
                    RenderShell(panel.RootShell, System.IO.Path.Combine(renderDir, "collapsed-dark.png"));
                    panel.SystemExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.UpdateLayout();
                    RenderShell(panel.RootShell, System.IO.Path.Combine(renderDir, "expanded-dark.png"));
                    panel.ApplyTheme(false);
                    panel.UpdateLayout();
                    RenderShell(panel.RootShell, System.IO.Path.Combine(renderDir, "expanded-light.png"));
                    panel.SystemExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.UpdateLayout();
                    RenderShell(panel.RootShell, System.IO.Path.Combine(renderDir, "collapsed-light.png"));
                    panel.ApplyTheme(true);
                    panel.UpdateLayout();
                }
                foreach (var (button, section) in new[]
                {
                    (panel.OutputChooserButton, panel.OutputEndpointsStack),
                    (panel.InputChooserButton, panel.InputEndpointsStack),
                    (panel.PeripheralsExpandButton, panel.PeripheralsBodyPanel),
                    (panel.SystemExpandButton, panel.SystemBodyPanel)
                })
                {
                    Assert.Equal(Visibility.Collapsed, section.Visibility);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(Visibility.Visible, section.Visibility);
                    Assert.True(section.Children.Count > 0);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(Visibility.Collapsed, section.Visibility);
                }
                Assert.False(desk.Previewing);
                Assert.False(desk.MeterStopped);
                panel.CameraExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!desk.Previewing)
                    panel.CameraStartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(desk.Previewing);
                panel.MicTestButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                panel.PeripheralsExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                panel.SystemExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("Northwind", panel.TopCpuName0.Text);
                Assert.Equal("Contoso Studio", panel.TopMemName0.Text);
                bool closed = false;
                panel.Closed += (_, _) => closed = true;
                stage = "dismiss";
                panel.Dismiss();
                Assert.True(monitor.WaitCancelled(TimeSpan.FromSeconds(2)));
                Assert.False(desk.Previewing);
                Assert.True(desk.MeterStopped);
                Assert.True(closed);
                Assert.False(panel.IsVisible);
                stage = "recreate panel";
                panel = new FlyoutWindow(desk, () => {}, (_,_) => {}, _ => {}, () => {}, sessionState: session, systemMonitor: monitor)
                {
                    ShowActivated = false, Left = -10000, MaxHeight = 880
                };
                Assert.Equal(1, monitor.Starts);
                Assert.Equal(Visibility.Visible, panel.SystemBodyPanel.Visibility);
                stage = "show panel";
                panel.Show();
                Assert.Equal(2, monitor.Starts);
                Assert.False(desk.Previewing);
                Assert.False(panel.ShowInTaskbar);
                Assert.True(session.IsCameraExpanded);
                Assert.True(session.IsSystemExpanded);
                Assert.Equal(Visibility.Visible, panel.PeripheralsBodyPanel.Visibility);
                Assert.Equal(Visibility.Visible, panel.SystemBodyPanel.Visibility);
                desk.Config.Devices["speaker"] = new Preference { Hidden = true };
                panel.RefreshAll();
                panel.OutputChooserButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("Speakers (Realtek Audio)", panel.ActiveOutputStatusText.Text);
                Assert.Equal(65, panel.OutputVolumeSlider.Value);
                stage = "close panel";
                panel.Close();
                Assert.False(panel.IsVisible);
                larger.WindowStartupLocation = WindowStartupLocation.Manual;
                larger.Left = -10000;
                larger.ShowActivated = false;
                stage = "show preview";
                larger.Show();
                larger.SelectCamera("test", true);
                Assert.True(desk.Previewing);
                bool previewClosed = false;
                larger.Closed += (_, _) => previewClosed = true;
                larger.WindowState = WindowState.Minimized;
                Assert.False(desk.Previewing);
                stage = "drain preview close";
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                Assert.True(previewClosed);
                Assert.False(desk.Previewing);
                stage = "close settings";
                settings.Close();
                result.SetResult();
            }
            catch (Exception ex) { result.SetException(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try { await result.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
        catch (TimeoutException ex) { throw new TimeoutException($"Panel test stalled at {stage}", ex); }
    }

    [Fact]
    public async Task SystemMonitorStopsOnCoreDisableMinimizeAndHidesNullBattery()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var modules = new FakeModules();
                var desk = new FakeDesk { Modules = modules };
                var desktopSnapshot = new SystemSnapshot(
                    Cpu: null,
                    MemoryUsed: 8L << 30,
                    MemoryTotal: 16L << 30,
                    DriveName: "C:",
                    DiskFree: null,
                    DiskTotal: null,
                    DownloadBytesPerSecond: null,
                    UploadBytesPerSecond: null,
                    BatteryPercent: null,
                    Charging: false,
                    Uptime: TimeSpan.FromHours(5) + TimeSpan.FromMinutes(12),
                    TopCpu: [],
                    TopMemory: [new("Northwind", 0.0, 256L << 20)]);
                var monitor = new FakeSystemMonitor(desktopSnapshot);
                var panel = new FlyoutWindow(desk, () => {}, (_,_) => {}, _ => {}, () => {}, systemMonitor: monitor)
                {
                    ShowActivated = false,
                    Left = -10000,
                    MaxHeight = 880
                };

                panel.RefreshAll();
                Assert.Equal(0, monitor.Starts);

                panel.Show();
                panel.UpdateLayout();
                Assert.Equal(1, monitor.Starts);
                Assert.Equal("CPU \u2014   RAM 50%", panel.SystemSummaryText.Text);
                Assert.Equal(Visibility.Collapsed, panel.SystemBatteryPanel.Visibility);
                Assert.Equal(Visibility.Visible, panel.SystemUptimePanel.Visibility);
                Assert.Equal("5h 12m", panel.SystemUptimeText.Text);
                Assert.Equal("\u2014", panel.TopCpuName0.Text);
                Assert.Equal(Visibility.Hidden, panel.TopCpuRow1.Visibility);
                Assert.Equal("Northwind", panel.TopMemName0.Text);
                Assert.Equal(Visibility.Hidden, panel.TopMemRow1.Visibility);

                modules.Options.CoreEnabled = false;
                panel.RefreshAll();
                Assert.Equal(Visibility.Collapsed, panel.SystemCard.Visibility);
                Assert.True(monitor.WaitCancelled(TimeSpan.FromSeconds(2)));

                modules.Options.CoreEnabled = true;
                panel.RefreshAll();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
                Assert.Equal(Visibility.Visible, panel.SystemCard.Visibility);
                Assert.Equal(2, monitor.Starts);

                panel.WindowState = WindowState.Minimized;
                Assert.True(monitor.WaitCancelled(TimeSpan.FromSeconds(2)));
                result.SetResult();
            }
            catch (Exception ex) { result.SetException(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private static void RenderShell(FrameworkElement root, string path, int? width = null, int? height = null)
    {
        int w = width ?? Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
        int h = height ?? Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = System.IO.File.Create(path);
        png.Save(output);
    }

    internal sealed class FakeModules : IModules
    {
        public ModuleOptions Options { get; } = new();
        public IReadOnlyList<BarEffect> SupportedEffects => [BarEffect.Default];
        public string StyleStatus => string.Empty;
        public bool StyleReady => false;
        public event Action? Changed { add {} remove {} }
        public void Save() {}
        public void ResetStyle() {}
    }

    internal sealed class FakeSystemMonitor(SystemSnapshot? snapshot = null) : ISystemMonitor
    {
        private ManualResetEventSlim? _cancelledEvent;
        public int Starts { get; private set; }
        private readonly SystemSnapshot _snapshot = snapshot ?? FixedSnapshot;

        private static readonly SystemSnapshot FixedSnapshot = new(
            Cpu: 23.4,
            MemoryUsed: (long)(9.8 * 1024 * 1024 * 1024),
            MemoryTotal: 16L * 1024 * 1024 * 1024,
            DriveName: "C:",
            DiskFree: 142L * 1024 * 1024 * 1024,
            DiskTotal: 500L * 1024 * 1024 * 1024,
            DownloadBytesPerSecond: 2.1 * 1024 * 1024,
            UploadBytesPerSecond: 0.3 * 1024 * 1024,
            BatteryPercent: 84,
            Charging: true,
            Uptime: TimeSpan.FromDays(3) + TimeSpan.FromHours(4),
            TopCpu:
            [
                new("Northwind", 14.2, 512L << 20),
                new("Contoso Studio", 6.1, 1024L << 20),
                new("FabrikamHelper", 1.8, 128L << 20)
            ],
            TopMemory:
            [
                new("Contoso Studio", 6.1, (long)(1.8 * 1024 * 1024 * 1024)),
                new("Northwind", 14.2, 512L << 20),
                new("Tailspin", 0.3, 210L << 20)
            ]);

        public async Task RunAsync(Action<SystemSnapshot> report, CancellationToken cancellation)
        {
            Starts++;
            var cancelledEvent = new ManualResetEventSlim(false);
            _cancelledEvent = cancelledEvent;
            report(_snapshot);
            try { await Task.Delay(Timeout.Infinite, cancellation); }
            catch (OperationCanceledException) { }
            finally { cancelledEvent.Set(); }
        }

        public bool WaitCancelled(TimeSpan timeout) =>
            _cancelledEvent is not null && _cancelledEvent.Wait(timeout);
    }

    internal sealed class FakeDesk : IDesk
    {
        public IModules? Modules { get; init; }
        public Settings Config { get; } = new();
        public IReadOnlyList<Endpoint> Audio => [new("speaker","Speakers (Realtek Audio)",false,"Active",true,65,false),new("extra","HDMI",false,"Active",false,90,false),new("mic","Mic",true,"Active",true,30,false)];
        public IReadOnlyList<Camera> Cameras => [new("test","Webcam",true)];
        public IReadOnlyList<Peripheral> Devices => [new("usb","Mouse","Mouse","USB",true)];
        public event Action? MediaStopped { add {} remove {} }
        public event Action? Changed { add {} remove {} }
        public event Action<string>? Message { add {} remove {} }
        public string Name(string id,string original) => original;
        public void Select(string id) => throw new InvalidOperationException();
        public void Volume(string id,int value) => throw new InvalidOperationException();
        public void Mute(string id,bool muted) => throw new InvalidOperationException();
        public bool Previewing, MeterStopped;
        public float Peak(string id) => 0.1f;
        public void StopMeter() => MeterStopped = true;
        public void Apply(Profile profile) => throw new InvalidOperationException();
        public bool Save() => true;
        public void Refresh() {}
        public Task StartAsync(string id, Action<BitmapSource> frame)
        {
            Previewing = true;
            return Task.CompletedTask;
        }
        public void Stop() => Previewing = false;
    }
}
