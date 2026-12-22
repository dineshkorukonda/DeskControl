using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using System.Runtime.InteropServices;

namespace DeskControl;

internal sealed class AudioService : IAudio, IMMNotificationClient
{
    private readonly MMDeviceEnumerator enumerator = new();
    private readonly Dictionary<string, MMDevice> watched = new();
    private MMDevice? meter;
    private WasapiCapture? stream;
    public event Action? Changed;

    public AudioService() => Marshal.ThrowExceptionForHR(enumerator.RegisterEndpointNotificationCallback(this));

    public IReadOnlyList<Endpoint> List()
    {
        using var policy = new WindowsPolicy(enumerator);
        var results = new List<Endpoint>();
        foreach (var input in new[] { false, true })
        {
            var current = policy.Current(input, Role.Multimedia);
            var communication = policy.Current(input, Role.Communications);
            var devices = enumerator.EnumerateAudioEndPoints(input ? DataFlow.Capture : DataFlow.Render, DeviceState.All);
            foreach (var device in devices)
            {
                using (device)
                {
                    try
                    {
                        var id = device.ID;
                        var state = device.State;
                        var volume = 0;
                        var mute = false;
                        if (state == DeviceState.Active)
                        {
                            try
                            {
                                var control = device.AudioEndpointVolume;
                                volume = (int)Math.Round(control.MasterVolumeLevelScalar * 100);
                                mute = control.Mute;
                                if (current == id && !watched.ContainsKey(id)) Watch(id);
                            }
                            catch (COMException) { /* Some drivers only support switching. */ }
                        }
                        results.Add(new(id, device.FriendlyName, input, state.ToString(), current == id, volume, mute) { Communications = communication == id });
                    }
                    catch (COMException) { /* Removed between enumeration and query. */ }
                }
            }
        }
        foreach (var id in watched.Keys.Where(id => !results.Any(e => e.Default && e.Available && e.Id == id)).ToArray())
        {
            watched[id].Dispose();
            watched.Remove(id);
        }
        if (meter != null && !results.Any(e => e.Id == meter.ID && e.Available && e.Default)) StopMeter();
        return results.OrderByDescending(e => e.Default).ThenByDescending(e => e.Available).ToList();
    }

    private void Watch(string id)
    {
        var device = enumerator.GetDevice(id);
        try
        {
            device.AudioEndpointVolume.OnVolumeNotification += _ => Changed?.Invoke();
            watched.Add(id, device);
        }
        catch { device.Dispose(); throw; }
    }

    private MMDevice Active(string id)
    {
        var device = enumerator.GetDevice(id);
        if (device.State == DeviceState.Active) return device;
        device.Dispose();
        throw new InvalidOperationException("Connect this audio device in Windows first.");
    }

    public void Select(string id)
    {
        using var device = Active(id);
        using var policy = new WindowsPolicy(enumerator);
        Switching.Apply(policy, id, device.DataFlow == DataFlow.Capture);
    }

    public void SelectPair(string output, string input)
    {
        using var speaker = Active(output);
        using var mic = Active(input);
        using var policy = new WindowsPolicy(enumerator);
        Switching.ApplyPair(policy, speaker.ID, mic.ID);
    }

    public void Volume(string id, int value)
    {
        using var device = Active(id);
        device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(value, 0, 100) / 100f;
    }

    public void Mute(string id, bool muted)
    {
        using var device = Active(id);
        device.AudioEndpointVolume.Mute = muted;
    }

    public float Peak(string id)
    {
        if (meter?.ID != id)
        {
            StopMeter();
            try
            {
                meter = Active(id);
                if (meter.DataFlow != DataFlow.Capture) throw new InvalidOperationException("Select a microphone.");
                // A shared stream wakes software meters on otherwise idle inputs.
                // No data handler is attached and no samples leave the capture buffer.
                stream = new WasapiCapture(meter);
                stream.StartRecording();
            }
            catch { StopMeter(); throw; }
        }
        return meter.AudioMeterInformation.MasterPeakValue;
    }

    public void StopMeter()
    {
        stream?.Dispose();
        stream = null;
        meter?.Dispose();
        meter = null;
    }

    public void OnDeviceStateChanged(string id, DeviceState state) => Changed?.Invoke();
    public void OnDeviceAdded(string id) => Changed?.Invoke();
    public void OnDeviceRemoved(string id) => Changed?.Invoke();
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id) => Changed?.Invoke();
    public void OnPropertyValueChanged(string id, PropertyKey key) => Changed?.Invoke();

    public void Dispose()
    {
        enumerator.UnregisterEndpointNotificationCallback(this);
        StopMeter();
        foreach (var device in watched.Values) device.Dispose();
        watched.Clear();
        enumerator.Dispose();
    }
}
