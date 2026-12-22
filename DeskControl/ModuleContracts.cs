using System.Drawing;

namespace DeskControl;

public sealed record DisplayInfo(string Id, string Name, Rectangle WorkArea, bool Primary);
public sealed record AppWindow(long Handle, int Pid, long Started, string Title, string Path, string Identity,
    string ClassName, string DisplayId, Rectangle Bounds, bool Minimized, bool Maximized)
{
    public string Key => $"{Pid}:{Started}:{Handle}";
}
public sealed record SpaceInfo(string Id, string Name);
public sealed record WindowCard(AppWindow Window, string SpaceId, bool Pinned);
public sealed record MonitorView(DisplayInfo Display, IReadOnlyList<SpaceInfo> Spaces, string ActiveId, IReadOnlyList<WindowCard> Windows);
public sealed record SpaceNotice(DisplayInfo Display, string Name, int Position, int Total, int Milliseconds);
public sealed class AppRule
{
    public string Path { get; set; } = "";
    public string Identity { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string TitleContains { get; set; } = "";
    public string DisplayId { get; set; } = "";
    public string SpaceId { get; set; } = "";
}
public enum BarEffect { Default, Transparent, Translucent, Blur, Acrylic, Solid }
public sealed class BarOptions
{
    public bool Enabled { get; set; }
    public BarEffect Effect { get; set; }
    public string Tint { get; set; } = "#101010";
    public int Opacity { get; set; } = 60;
    public int BlurRadius { get; set; } = 18;
    public string Theme { get; set; } = "System";
}
public sealed class ModuleOptions
{
    public bool CoreEnabled { get; set; } = true;
    public bool SpacesEnabled { get; set; }
    public bool Cycle { get; set; } = true;
    public bool FollowActivation { get; set; }
    public bool Overlay { get; set; } = true;
    public int OverlayMs { get; set; } = 1050;
    public bool NativeMouse { get; set; }
    public bool KeepMouseNavigation { get; set; } = true;
    public Dictionary<string,string> Keys { get; set; } = new();
    public List<AppRule> Rules { get; set; } = [];
    public BarOptions Bar { get; set; } = new();
}
public interface IModules
{
    ModuleOptions Options { get; }
    IReadOnlyList<MonitorView> Monitors { get; }
    IReadOnlyList<BarEffect> SupportedEffects { get; }
    string StyleStatus { get; }
    bool StyleReady { get; }
    string Status { get; }
    string CursorDisplay { get; }
    event Action? Changed;
    event Action<string>? OverviewRequested;
    event Action? NavigationRequested;
    event Action<SpaceNotice>? Switched;
    void Save();
    void Refresh();
    void Overview();
    void Activate(AppWindow window);
    void Switch(string display, string space);
    void Step(string display, int delta);
    void Create(string display, string name);
    void Rename(string display, string space, string name);
    void Reorder(string display, string space, int delta);
    void Close(string display, string space);
    void Move(AppWindow window, string display, string space);
    void Pin(AppWindow window, bool pinned);
    void RestoreAll();
    void ResetStyle();
}
internal interface IWindowPlatform : IDisposable
{
    event Action? WindowsChanged;
    event Action<long>? ForegroundChanged;
    event Action? DisplaysChanged;
    IReadOnlyList<DisplayInfo> Displays();
    IReadOnlyList<AppWindow> Windows();
    string CursorDisplay { get; }
    long Foreground { get; }
    string DisplayAt(Point point) => CursorDisplay;
    bool Exists(string key);
    bool Minimize(AppWindow window);
    bool MinimizePending(AppWindow window) => false;
    bool Restore(AppWindow window);
    bool Move(AppWindow window, DisplayInfo target, Rectangle bounds);
    bool Focus(AppWindow window);
}
internal interface IBarService : IDisposable
{
    bool Ready { get; }
    bool Starting { get; }
    IReadOnlyList<BarEffect> Supported { get; }
    string Status { get; }
    void Apply(BarOptions options);
    void Reset();
}
