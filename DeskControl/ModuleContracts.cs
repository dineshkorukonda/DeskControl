namespace DeskControl;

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
    public BarOptions Bar { get; set; } = new();
}

public interface IModules
{
    ModuleOptions Options { get; }
    IReadOnlyList<BarEffect> SupportedEffects { get; }
    string StyleStatus { get; }
    bool StyleReady { get; }
    event Action? Changed;
    void Save();
    void ResetStyle();
}

internal interface IBarService : IDisposable
{
    bool Ready { get; }
    bool Starting { get; }
    bool WaitingForShell { get; }
    IReadOnlyList<BarEffect> Supported { get; }
    string Status { get; }
    void Apply(BarOptions options);
    void Reset();
}
