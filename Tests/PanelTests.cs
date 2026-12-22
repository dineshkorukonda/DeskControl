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
                var panel = new FlyoutWindow(desk, () => {}, (_,_) => {}, _ => {}, () => {}, sessionState: session);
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
                panel.ShowActivated = false;
                panel.Left = -10000;
                panel.MaxHeight = 880;
                stage = "show panel";
                panel.Show();
                panel.UpdateLayout();
                Assert.False(panel.ShowInTaskbar);
                Assert.NotNull(panel.Icon);
                foreach (var window in new Window[] { panel, settings, larger })
                {
                    var color = Assert.IsType<System.Windows.Media.SolidColorBrush>(
                        window.FindResource(window == panel ? "ShellBackgroundBrush" : "WindowBackgroundBrush"));
                    Assert.Equal(System.Windows.Media.Colors.Black, color.Color);
                }
                if (Environment.GetEnvironmentVariable("DESKCONTROL_RENDER") is string file)
                {
                    var bitmap = new RenderTargetBitmap(420,900,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(panel.RootShell);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = System.IO.File.Create(file);
                    png.Save(output);
                }
                Assert.InRange(panel.ActualHeight, 350, 600);
                foreach (var (button, section) in new[]
                {
                    (panel.OutputChooserButton, panel.OutputEndpointsStack),
                    (panel.InputChooserButton, panel.InputEndpointsStack),
                    (panel.PeripheralsExpandButton, panel.PeripheralsBodyPanel)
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
                bool closed = false;
                panel.Closed += (_, _) => closed = true;
                stage = "dismiss";
                panel.Dismiss();
                Assert.False(desk.Previewing);
                Assert.True(desk.MeterStopped);
                Assert.True(closed);
                Assert.False(panel.IsVisible);
                stage = "recreate panel";
                panel = new FlyoutWindow(desk, () => {}, (_,_) => {}, _ => {}, () => {}, sessionState: session)
                {
                    ShowActivated = false, Left = -10000, MaxHeight = 880
                };
                stage = "show panel";
                panel.Show();
                Assert.False(desk.Previewing);
                Assert.False(panel.ShowInTaskbar);
                Assert.True(session.IsCameraExpanded);
                Assert.Equal(Visibility.Visible, panel.PeripheralsBodyPanel.Visibility);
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
