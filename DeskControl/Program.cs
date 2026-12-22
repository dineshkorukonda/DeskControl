using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace DeskControl;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        const string prefix = @"Local\DeskControl.";
        using var single = new Mutex(true, prefix + "Instance", out var first);
        bool exit = args.Contains("--exit");
        if (!first)
        {
            if (!exit && args.Contains("--tray")) return 0;
            if (EventWaitHandle.TryOpenExisting(prefix + (exit ? "Exit" : "Open"), out var signal))
                using (signal) signal.Set();
            return 0;
        }
        if (exit) return 0;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskControl");
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // A tray session can stay idle for hours after a burst of WPF allocations.
            // Collect once after the last window closes, never on a polling interval.
            var idle = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            app.Activated += (_, _) => idle.Stop();
            app.Deactivated += (_, _) => idle.Start();
            idle.Tick += (_, _) =>
            {
                idle.Stop();
                if (app.Windows.Count == 0 && GC.GetTotalMemory(false) >= 8 * 1024 * 1024)
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            };
            using var openEvent = new EventWaitHandle(false,EventResetMode.AutoReset,prefix + "Open");
            using var exitEvent = new EventWaitHandle(false,EventResetMode.AutoReset,prefix + "Exit");
            using var desk = new Desk(new Store(Path.Combine(folder,"settings.json")), new AudioService(), new Preview(), new Discovery());
            Shell? shell = null;
            using var modules = new Modules(folder, message => shell?.Notify(message));
            desk.Modules = modules;
            modules.CoreChanged += desk.SetCoreEnabled;
            void Quit()
            {
                modules.Dispose();
                shell?.Dispose();
                app.Shutdown();
            }
            using var tray = shell = new Shell(desk, Quit);
            using var shortcuts = new Shortcuts(desk, tray.Notify);
            desk.Alert += tray.Notify;
            desk.Saved += shortcuts.Apply;
            var open = ThreadPool.RegisterWaitForSingleObject(openEvent, (_,_) => app.Dispatcher.InvokeAsync(tray.Open), null,-1,false);
            var stop = ThreadPool.RegisterWaitForSingleObject(exitEvent, (_,_) => app.Dispatcher.InvokeAsync(Quit), null,-1,true);
            app.Startup += (_,_) =>
            {
                shortcuts.Apply();
                modules.Start();
                desk.Refresh();
                if (!args.Contains("--tray")) tray.Open();
            };
            app.SessionEnding += (_,_) => tray.Dispose();
            try { return app.Run(); }
            finally { open.Unregister(null); stop.Unregister(null); }
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder,"last-error.log"),ex.ToString());
            }
            catch { /* The settings folder may be inaccessible. */ }
            MessageBox.Show(ex.GetBaseException().Message, "DeskControl", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}

internal sealed class Shortcuts : IDisposable
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    private HwndSource? source;
    private readonly Dictionary<int, Profile> registered = new();
    private readonly Desk desk;
    private readonly Action<string> alert;

    public Shortcuts(Desk desk, Action<string> alert)
    {
        this.desk = desk;
        this.alert = alert;
    }

    private nint Receive(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x0312 && registered.TryGetValue((int)wParam, out var profile))
        {
            handled = true;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => desk.Apply(profile));
        }
        return 0;
    }

    public void Apply()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (desk.Config.Startup) key.SetValue("DeskControl", $"\"{Environment.ProcessPath}\" --tray");
            else key.DeleteValue("DeskControl",false);
        }
        catch (Exception e) { alert("Startup setting unavailable. " + e.Message); }

        Clear();
        if (desk.Modules?.Options.CoreEnabled == false ||
            !desk.Config.Profiles.Any(p => !string.IsNullOrWhiteSpace(p.Shortcut)))
        {
            ReleaseSource();
            return;
        }
        if (source == null)
        {
            source = new HwndSource(new HwndSourceParameters("DeskControl.Hotkeys") { ParentWindow = -3 });
            source.AddHook(Receive);
        }
        foreach (var profile in desk.Config.Profiles.Where(p => !string.IsNullOrWhiteSpace(p.Shortcut)))
        {
            try
            {
                var parts = profile.Shortcut.Split('+', StringSplitOptions.TrimEntries);
                uint mods = 0;
                foreach (var part in parts[..^1])
                    mods |= part.ToLowerInvariant() switch { "ctrl" => 2u, "alt" => 1u, "shift" => 4u, "win" => 8u, _ => throw new FormatException() };
                var key = (Key)new KeyConverter().ConvertFromInvariantString(parts[^1])!;
                int id = registered.Count + 1;
                if (mods == 0 || !RegisterHotKey(source.Handle,id,mods | 0x4000,(uint)KeyInterop.VirtualKeyFromKey(key)))
                    throw new InvalidOperationException();
                registered.Add(id,profile);
            }
            catch { alert($"Shortcut {profile.Shortcut} unavailable. Choose another key combination."); }
        }
    }

    private void Clear()
    {
        if (source == null) return;
        foreach (var id in registered.Keys) UnregisterHotKey(source.Handle, id);
        registered.Clear();
    }

    public void Dispose()
    {
        Clear();
        ReleaseSource();
    }

    private void ReleaseSource()
    {
        if (source == null) return;
        source.RemoveHook(Receive);
        source.Dispose();
        source = null;
    }
}
