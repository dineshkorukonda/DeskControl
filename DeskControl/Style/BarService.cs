namespace DeskControl;

internal sealed class BarService : IBarService
{
    private readonly Func<TaskbarSnapshot> probe;
    private BarEffect requested;

    public BarService() : this(TaskbarProbe.Read) { }
    internal BarService(Func<TaskbarSnapshot> probe) => this.probe = probe;

    // A window backdrop cannot verify or restore Explorer's XAML background.
    public IReadOnlyList<BarEffect> Supported { get; } = Array.AsReadOnly(new[] { BarEffect.Default });

    public string Status
    {
        get
        {
            var state = probe();
            var kind = state.Count > 0 && state.XamlCount == state.Count ? "XAML " : "";
            var bars = state.Count switch
            {
                null => "Unable to inspect taskbars",
                0 => "0 taskbars detected",
                1 => $"1 {kind}taskbar",
                _ => $"{state.Count} {kind}taskbars"
            };
            var transparency = state.Transparency switch { true => "on", false => "off", null => "unknown" };
            var effect = requested != BarEffect.Default && Enum.IsDefined(requested)
                ? requested.ToString() : "Custom effects";
            return $"{bars}. Windows Transparency effects {transparency}. {effect} unavailable.";
        }
    }

    public void Apply(BarOptions options) => requested = options.Enabled ? options.Effect : BarEffect.Default;
    public void Reset() => requested = BarEffect.Default;
    public void Dispose() => Reset();
}
