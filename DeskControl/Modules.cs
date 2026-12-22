using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace DeskControl;

internal sealed class Modules : IModules, IDisposable
{
    private readonly string file;
    private readonly IBarService bar;
    private readonly Action<string> alert;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int checks;
    private bool disposed;
    private readonly string? loadError;

    public ModuleOptions Options { get; } = new();
    public event Action<bool>? CoreChanged;
    public event Action? Changed;
    public IReadOnlyList<BarEffect> SupportedEffects => bar.Supported;
    public bool StyleReady => bar.Ready;
    public string StyleStatus
    {
        get
        {
            try { return bar.Status; }
            catch { return "Windows taskbar appearance unavailable."; }
        }
    }

    public Modules(string folder, Action<string> alert, IBarService? bar = null)
    {
        this.alert = alert;
        this.bar = bar ?? new BarService();
        file = Path.Combine(folder, "modules.json");
        timer.Tick += OnTick;
        try
        {
            // Import only the two remaining preferences from older releases.
            var legacy = Path.Combine(folder, "workspaces.json");
            if (File.Exists(file))
                Options = JsonSerializer.Deserialize<ModuleOptions>(File.ReadAllText(file)) ?? throw new JsonException();
            else if (File.Exists(legacy))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(legacy));
                Options = doc.RootElement.GetProperty("Options").Deserialize<ModuleOptions>() ?? throw new JsonException();
                Options.Bar ??= new();
                if (doc.RootElement.TryGetProperty("Parked", out var parked) && parked.ValueKind == JsonValueKind.Array)
                    foreach (var key in parked.EnumerateArray())
                        if (key.ValueKind == JsonValueKind.String) RestoreLegacyWindow(key.GetString()!);
                Persist();
            }
            Options.Bar ??= new();
        }
        catch (Exception ex)
        {
            loadError = "Unable to load module settings. " + ex.Message;
        }
    }

    // Only on upgrade after an unclean exit. Never touch a reused PID or a hidden window.
    private static void RestoreLegacyWindow(string key)
    {
        var parts = key.Split(':');
        if (parts.Length != 3 || !int.TryParse(parts[0], out int pid) || pid <= 0 ||
            !long.TryParse(parts[1], out long started) || !nint.TryParse(parts[2], out var hwnd)) return;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            if (process.StartTime.ToFileTimeUtc() == started && IsWindowVisible(hwnd) && IsIconic(hwnd) &&
                GetAncestor(hwnd, 2) == hwnd && GetWindowThreadProcessId(hwnd, out var owner) != 0 && owner == pid)
                ShowWindowAsync(hwnd, 4); // SW_SHOWNOACTIVATE
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd, int command);

    private void Persist()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(Options));
        File.Move(file + ".tmp", file, true);
    }

    public void Start()
    {
        if (loadError != null) alert(loadError);
        Configure();
    }

    private void Configure()
    {
        CoreChanged?.Invoke(Options.CoreEnabled);
        timer.Stop();
        checks = 0;
        try
        {
            if (!Options.Bar.Enabled || Options.Bar.Effect == BarEffect.Default)
                bar.Reset();
            else
            {
                bar.Apply(Options.Bar);
                // At sign-in, Explorer can create the taskbars after the tray app starts.
                if (bar.WaitingForShell || bar.Starting) timer.Start();
            }
        }
        catch (Exception ex) { alert("DeskStyle · " + ex.Message); }
        Changed?.Invoke();
    }

    private void OnTick(object? sender, EventArgs e) => CheckStyle();

    internal void CheckStyle()
    {
        if (disposed) return;
        try
        {
            if (bar.WaitingForShell) bar.Apply(Options.Bar);
            if (!bar.Ready && (bar.WaitingForShell || bar.Starting) && ++checks < 45) return;
        }
        catch (Exception ex) { alert("DeskStyle · " + ex.Message); }
        timer.Stop();
        Changed?.Invoke();
    }

    public void Save()
    {
        if (disposed) return;
        if (loadError != null) throw new InvalidDataException(loadError);
        Persist();
        Configure();
    }

    public void ResetStyle()
    {
        if (disposed) return;
        Options.Bar = new();
        Configure();
        if (loadError == null) Persist();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        timer.Tick -= OnTick;
        try { bar.Dispose(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }
}
