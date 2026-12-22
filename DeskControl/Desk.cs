using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DeskControl;

internal sealed class BatteryAlerts
{
    private readonly HashSet<string> warned = new();
    public bool Check(Peripheral device, int threshold)
    {
        if (!device.Connected || device.Battery is not int charge) return false;
        if (threshold > 0 && charge >= 0 && charge <= threshold && device.Charging != true)
            return warned.Add(device.Id);
        warned.Remove(device.Id);
        return false;
    }
}

internal sealed class Desk : IDesk, IDisposable
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer audioDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly DispatcherTimer scanDelay = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly DispatcherTimer periodic = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly BatteryAlerts alerts = new();
    private readonly Store store;
    private IAudio audio;
    private IPreview preview;
    private IDiscovery discovery;
    private bool enabled = true;
    private int generation;
    public void SetCoreEnabled(bool value)
    {
        if (value == enabled) return;
        ++generation;
        if (!value)
        {
            enabled = false;
            audioDelay.Stop();
            scanDelay.Stop();
            periodic.Stop();
            MediaStopped?.Invoke();
            ReleaseServices();
            Audio = [];
            Cameras = [];
            Devices = [];
            route = null;
            ActiveProfile = null;
        }
        else
        {
            audio = new AudioService();
            preview = new Preview();
            discovery = new Discovery();
            preview.Failed += CameraFailed;
            audio.Changed += AudioChanged;
            discovery.Changed += DevicesChanged;
            enabled = true;
            Refresh();
        }
        Changed?.Invoke();
        Saved?.Invoke();
    }
    private bool scanning, pending;
    public IModules? Modules { get; internal set; }
    public Settings Config { get; }
    public Profile? ActiveProfile { get; private set; }
    private ProfileResult? route;
    public IReadOnlyList<Endpoint> Audio { get; private set; } = [];
    public IReadOnlyList<Camera> Cameras { get; private set; } = [];
    public IReadOnlyList<Peripheral> Devices { get; private set; } = [];
    public event Action? Changed;
    private int mediaVersion;
    public event Action? MediaStopped;
    public event Action? Saved;
    public event Action<string>? Message;
    public event Action<string>? Alert;

    public Desk(Store store, IAudio audio, IPreview preview, IDiscovery discovery)
    {
        this.store = store;
        this.audio = audio;
        this.preview = preview;
        this.discovery = discovery;
        Config = store.Read();
        audioDelay.Tick += (_,_) => ReadAudio();
        scanDelay.Tick += (_,_) => Refresh();
        periodic.Tick += (_,_) => Refresh();
        preview.Failed += CameraFailed;
        audio.Changed += AudioChanged;
        discovery.Changed += DevicesChanged;
        SystemEvents.PowerModeChanged += Power;
    }

    private void CameraFailed(string message)
    {
        int version = Volatile.Read(ref mediaVersion);
        dispatcher.InvokeAsync(() =>
        {
            if (version != mediaVersion || lifetime.IsCancellationRequested) return;
            MediaStopped?.Invoke();
            Message?.Invoke(message);
        });
    }

    private void Power(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume) DevicesChanged();
        if (args.Mode == PowerModes.Suspend) dispatcher.InvokeAsync(() => { if(enabled) { Stop(); StopMeter(); MediaStopped?.Invoke(); } });
    }

    private void Schedule(DispatcherTimer timer) => dispatcher.InvokeAsync(() =>
    {
        if (enabled && !lifetime.IsCancellationRequested && !timer.IsEnabled) timer.Start();
    });

    private void AudioChanged() => Schedule(audioDelay);
    private void DevicesChanged() => Schedule(scanDelay);
    public string Name(string id, string original) =>
        Config.Devices.TryGetValue(id, out var item) && !string.IsNullOrWhiteSpace(item.Alias) ? item.Alias : original;

    private void Attempt(Action action)
    {
        try { action(); }
        catch (Exception ex) { Message?.Invoke(ex.Message); }
    }

    public bool Save()
    {
        try { Persist(); return true; }
        catch (Exception ex) { Message?.Invoke("Changes not saved. " + ex.Message); return false; }
    }

    private void Persist()
    {
        if (ActiveProfile != null && !Config.Profiles.Contains(ActiveProfile))
        {
            ActiveProfile = null;
            route = null;
        }
        store.Write(Config);
        periodic.Interval = TimeSpan.FromMinutes(Math.Clamp(Config.RefreshMinutes, 1, 1440));
        Saved?.Invoke();
        dispatcher.InvokeAsync(() => Changed?.Invoke());
    }

    internal void ReadAudio()
    {
        audioDelay.Stop();
        if (!enabled) return;
        var before = Audio;
        try { Audio = audio.List(); }
        catch (Exception ex) { Message?.Invoke(ex.Message); return; }

        if (ActiveProfile is { Preset: 0, OutputId: null } && route != null &&
            Profiles.EarPodsOutput(before) == null && Profiles.EarPodsOutput(Audio) is { } ear && route.Output != ear.Id)
        {
            try
            {
                audio.Select(ear.Id);
                if (ActiveProfile.Volume is int level) audio.Volume(ear.Id, level);
                Audio = audio.List();
                route = route with { Output = ear.Id };
                Message?.Invoke("Work · EarPods connected");
            }
            catch (Exception ex) { Message?.Invoke("Could not switch to EarPods. " + ex.Message); }
        }
        // If Windows already returned to Echo, keep Work ready for the next plug-in.
        // Never start loud playback ourselves when wired headphones are removed.
        if (ActiveProfile is { Preset: 0, OutputId: null } && route != null &&
            Profiles.EarPodsOutput(before)?.Id == route.Output && Profiles.EarPodsOutput(Audio) == null &&
            Profiles.WorkOutput(Audio) is { Default: true } echo)
            route = route with { Output = echo.Id };

        if (route != null && !route.Matches(Audio, ActiveProfile?.Preset == 1))
        {
            if (ActiveProfile?.Preset == 1)
                Message?.Invoke("Meeting audio changed. Check your output before continuing. Windows may be using speakers.");
            ActiveProfile = null;
            route = null;
        }
        Changed?.Invoke();
    }

    public async void Refresh()
    {
        scanDelay.Stop();
        if (!enabled || lifetime.IsCancellationRequested) return;
        if (scanning) { pending = true; return; }
        scanning = true;
        periodic.Interval = TimeSpan.FromMinutes(Math.Clamp(Config.RefreshMinutes, 1, 1440));
        periodic.Start();
        ReadAudio();
        var token = lifetime.Token;
        int session = generation;
        var reader = discovery;
        try
        {
        try
        {
            var cameras = await preview.ListAsync();
            if (token.IsCancellationRequested || session != generation) return;
            var webcam = Profiles.Webcam(cameras);
            bool webcamArrived = Profiles.Webcam(Cameras) == null;
            Cameras = cameras;
            if (webcamArrived && webcam != null && ActiveProfile is { Preset: 1, CameraId: null })
            {
                Config.CameraId = webcam.Id;
                Save();
            }
            Changed?.Invoke();
        }
        catch (Exception ex) { if (session == generation && !token.IsCancellationRequested) Message?.Invoke(ex.Message); }
        try
        {
            if (session != generation) return;
            var result = await Task.Run(() => reader.ScanAsync(token), token);
            if (token.IsCancellationRequested || session != generation) return;
            Devices = result;
            foreach (var device in result)
                if (alerts.Check(device, Config.LowBattery) && Config.Devices.GetValueOrDefault(device.Id)?.Hidden != true)
                    Alert?.Invoke($"{Name(device.Id,device.Name)} · {device.Battery}% battery remaining");
            Changed?.Invoke();
        }
        catch (Exception ex) { if (session == generation && !token.IsCancellationRequested) Message?.Invoke(ex.Message); }
        }
        finally
        {
            scanning = false;
            if (pending) { pending = false; DevicesChanged(); }
        }
    }

    public void Apply(Profile profile)
    {
        if (!enabled) return;
        try { Audio = audio.List(); }
        catch (Exception ex) { Message?.Invoke("Cannot verify audio devices. " + ex.Message); return; }
        var result = Profiles.Run(profile, profile.Preset, Audio, Cameras,
            audio.Select, audio.Volume, id => Config.CameraId = id, audio.SelectPair);
        if (!result.Success)
        {
            ReadAudio();
            Message?.Invoke(result.Message);
            return;
        }

        ActiveProfile = profile;
        route = result;
        var report = result.Message;
        try { Persist(); }
        catch (Exception ex) { report += " · Preferences not saved. " + ex.Message; }
        ReadAudio();
        if (ActiveProfile == profile) Message?.Invoke(report);
    }

    public void Select(string id) { Attempt(() => audio.Select(id)); ReadAudio(); }
    public void Volume(string id,int value) => Attempt(() => audio.Volume(id,value));
    public void Mute(string id,bool muted) { Attempt(() => audio.Mute(id,muted)); AudioChanged(); }
    public float Peak(string id) => audio.Peak(id);
    public void StopMeter() { if (enabled) audio.StopMeter(); }
    public Task StartAsync(string cameraId, Action<BitmapSource> frame)
    {
        if (!enabled) throw new InvalidOperationException("Enable DeskControl Core first.");
        Interlocked.Increment(ref mediaVersion);
        return preview.StartAsync(cameraId,frame);
    }
    public void Stop()
    {
        Interlocked.Increment(ref mediaVersion);
        if (enabled) preview.Stop();
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= Power;
        lifetime.Cancel();
        audioDelay.Stop();
        scanDelay.Stop();
        periodic.Stop();
        if (enabled) ReleaseServices();
        lifetime.Dispose();
    }

    private void ReleaseServices()
    {
        audio.Changed -= AudioChanged;
        discovery.Changed -= DevicesChanged;
        preview.Failed -= CameraFailed;
        preview.Dispose();
        audio.Dispose();
        discovery.Dispose();
    }
}
