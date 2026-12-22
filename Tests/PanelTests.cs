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
        var thread = new Thread(() =>
        {
            try
            {
                var desk = new FakeDesk();
                var panel = new FlyoutWindow(desk, () => {}, (_,_) => {}, _ => {}, () => {});
                var settings = new SettingsWindow(desk, () => {}, () => {}, _ => {});
                var larger = new CameraPreviewWindow(desk, _ => {}, () => {});
                foreach (Window window in new Window[] { panel, settings, larger })
                {
                    window.ApplyTemplate();
                    window.Measure(new Size(1000,900));
                    window.Arrange(new Rect(window.DesiredSize));
                    window.UpdateLayout();
                }
                Assert.False(desk.Previewing);
                Assert.False(desk.MeterStopped);
                panel.CameraExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!desk.Previewing)
                    panel.CameraStartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(desk.Previewing);
                panel.MicTestButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                panel.Dismiss();
                Assert.False(desk.Previewing);
                Assert.True(desk.MeterStopped);
                panel.ForceClose();
                larger.Close();
                settings.Close();
                result.SetResult();
            }
            catch (Exception ex) { result.SetException(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private sealed class FakeDesk : IDesk
    {
        public Settings Config { get; } = new();
        public IReadOnlyList<Endpoint> Audio => [new("mic","Mic",true,"Active",true,30,false)];
        public IReadOnlyList<Camera> Cameras => [new("test","Webcam",true)];
        public IReadOnlyList<Peripheral> Devices => [new("usb","Mouse","Mouse","USB",true)];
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
        public void Save() {}
        public void Refresh() {}
        public Task StartAsync(string id, Action<BitmapSource> frame)
        {
            Previewing = true;
            return Task.CompletedTask;
        }
        public void Stop() => Previewing = false;
    }
}
