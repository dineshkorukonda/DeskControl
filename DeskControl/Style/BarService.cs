namespace DeskControl;

internal sealed class BarService : IBarService
{
    private readonly Func<TaskbarSnapshot> probe;
    private BarEffect requested;
    private readonly PortableStyle? helper;
    private string? failure;
    public bool Ready => failure == null && helper?.Ready == true;
    public bool WaitingForShell { get; private set; }
    public bool Starting => helper?.Running == true && !helper.Ready;
    // Acrylic rendered exactly like clear at multiple tint levels on Windows build 26300.
    private static readonly IReadOnlyList<BarEffect> Custom = Array.AsReadOnly(new[]
        {BarEffect.Default,BarEffect.Transparent,BarEffect.Translucent,BarEffect.Blur,BarEffect.Solid});
    private static readonly IReadOnlyList<BarEffect> Stock = Array.AsReadOnly(new[] { BarEffect.Default });

    public BarService() : this(TaskbarProbe.Read) { helper = new(); }
    internal BarService(Func<TaskbarSnapshot> probe) => this.probe = probe;

    public IReadOnlyList<BarEffect> Supported
    {
        get
        {
            if (helper?.Available != true) return Stock;
            if (helper.Running) return Custom;
            return Effects(probe());
        }
    }

    private IReadOnlyList<BarEffect> Effects(TaskbarSnapshot state) =>
        helper?.Available == true && (helper.Running || (state.Count > 0 && state.Count == state.XamlCount)) ? Custom : Stock;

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
            string detail = failure ?? helper?.DependencyError ?? (Effects(state).Count == 1
                ? $"{effect} unavailable. Requires the DeskStyle package and Windows 11 XAML taskbars."
                : requested == BarEffect.Default ? "Windows default."
                : helper!.Ready ? $"{effect} · TranslucentTB running."
                : helper.Running ? "TranslucentTB starting."
                : "TranslucentTB stopped. Check Windows dependencies and try again.");
            return $"{bars}. Windows Transparency effects {transparency}. {detail}";
        }
    }

    public void Apply(BarOptions options)
    {
        if (!options.Enabled || options.Effect == BarEffect.Default) { Reset(); return; }
        requested = options.Effect;
        failure = null;
        WaitingForShell = false;
        if (!Supported.Contains(requested))
        {
            helper?.Dispose();
            WaitingForShell = helper?.Available == true && Custom.Contains(requested);
            if (WaitingForShell) failure = $"{requested} unavailable. Using Windows default.";
            return;
        }
        try { helper!.Apply(options); }
        catch (Exception ex) { failure = ex.Message; throw; }
    }
    public void Reset()
    {
        helper?.Dispose();
        requested = BarEffect.Default;
        failure = null;
        WaitingForShell = false;
    }
    public void Dispose() => Reset();
}
