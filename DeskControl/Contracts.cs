global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace DeskControl;

public record Endpoint(string Id, string Name, bool Input, string State, bool Default, int Volume, bool Muted)
{
    public bool Communications { get; init; }
    public bool Available => State == "Active";
}
public record Camera(string Id, string Name, bool External);
public record Peripheral(string Id, string Name, string Category, string Connection, bool Connected,
    int? Battery = null, bool? Charging = null, string Hardware = "", DateTime? Updated = null);
public class Preference
{
    public string Alias { get; set; } = "";
    public bool Hidden { get; set; }
    public bool Pinned { get; set; }
}
public class Profile
{
    public string Name { get; set; } = "";
    public int Preset { get; set; } = -1;
    public string? OutputId { get; set; }
    public string? InputId { get; set; }
    public string? CameraId { get; set; }
    public int? Volume { get; set; }
    public string Shortcut { get; set; } = "";
}
public class Settings
{
    public bool Startup { get; set; }
    public bool Topmost { get; set; }
    public bool Mirror { get; set; } = true;
    public bool PreferExternal { get; set; } = true;
    public string? CameraId { get; set; }
    public string Theme { get; set; } = "Dark";
    public int LowBattery { get; set; } = 20;
    public int RefreshMinutes { get; set; } = 10;
    public Dictionary<string,Preference> Devices { get; set; } = new();
    public List<Profile> Profiles { get; set; } = [new(){ Name="Work", Preset=0 },new(){ Name="Meeting", Preset=1 },new(){ Name="Laptop", Preset=2 }];
}
public interface IAudio : IDisposable
{
    event Action? Changed;
    IReadOnlyList<Endpoint> List();
    void Select(string id);
    void SelectPair(string output, string input);
    void Volume(string id, int value);
    void Mute(string id, bool muted);
    float Peak(string id);
    void StopMeter();
}
public interface IDiscovery : IDisposable
{
    event Action? Changed;
    Task<IReadOnlyList<Peripheral>> ScanAsync(CancellationToken token);
}
public interface IPreview : IDisposable
{
    event Action<string>? Failed;
    Task<IReadOnlyList<Camera>> ListAsync();
    Task StartAsync(string id, Action<BitmapSource> frame);
    void Stop();
}
public interface IDesk
{
    IModules? Modules => null;
    Settings Config { get; }
    Profile? ActiveProfile => null;
    IReadOnlyList<Endpoint> Audio { get; }
    IReadOnlyList<Camera> Cameras { get; }
    IReadOnlyList<Peripheral> Devices { get; }
    event Action? Changed;
    event Action<string>? Message;
    event Action? MediaStopped;
    string Name(string id, string original);
    void Select(string id);
    void Volume(string id, int value);
    void Mute(string id, bool muted);
    float Peak(string id);
    void StopMeter();
    void Apply(Profile profile);
    bool Save();
    void Refresh();
    Task StartAsync(string cameraId, Action<BitmapSource> frame);
    void Stop();
}
