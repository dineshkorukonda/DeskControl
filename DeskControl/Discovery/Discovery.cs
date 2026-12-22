using System.Diagnostics;
using System.Net.NetworkInformation;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using NAudio.CoreAudioApi;

namespace DeskControl;

public sealed class Discovery : IDiscovery
{
    private const string Present = "System.Devices.Present:=System.StructuredQueryType.Boolean#True";
    private static readonly string[] DeviceProperties =
    [
        DeviceNode.Container, DeviceNode.SetupClass, DeviceNode.Description, DeviceNode.Service,
        "System.Devices.DeviceHasProblem", "System.Devices.DeviceManufacturer",
        .. WindowsBattery.Properties
    ];
    private static readonly string[] BluetoothProperties =
    [
        DeviceNode.EndpointContainer, DeviceNode.Connected, DeviceNode.Paired,
        DeviceNode.Appearance, DeviceNode.Major, DeviceNode.Minor, .. WindowsBattery.Properties
    ];

    private readonly List<DeviceWatcher> _watchers = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _scan = new(1, 1);
    private readonly BatteryReader _batteries = new();
    private readonly Timer _timer;
    private readonly object _gate = new();
    private bool _disposed;

    public event Action? Changed;

    public Discovery()
    {
        _timer = new Timer(_ => Changed?.Invoke());
        Watch(Present, DeviceProperties, DeviceInformationKind.Device);
        Watch(BluetoothFilter(false), BluetoothProperties, DeviceInformationKind.AssociationEndpoint);
        Watch(BluetoothFilter(true), BluetoothProperties, DeviceInformationKind.AssociationEndpoint);
        NetworkChange.NetworkAddressChanged += OnNetworkChange;
    }

    // Both selectors suppress inquiry. Only enumerate known devices, never nearby advertisements.
    private static string BluetoothFilter(bool le)
    {
        const BluetoothConnectionStatus connected = BluetoothConnectionStatus.Connected;
        var paired = le ? BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)
                        : BluetoothDevice.GetDeviceSelectorFromPairingState(true);
        var active = le ? BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(connected)
                        : BluetoothDevice.GetDeviceSelectorFromConnectionStatus(connected);
        return $"({paired}) OR ({active})";
    }

    private void Watch(string filter, string[] properties, DeviceInformationKind kind)
    {
        try
        {
            var watcher = DeviceInformation.CreateWatcher(filter, properties, kind);
            watcher.Added += OnChange;
            watcher.Removed += OnChange;
            watcher.Updated += OnChange;
            _watchers.Add(watcher);
            watcher.Start();
        }
        catch (Exception ex) when (Unavailable(ex)) { }
    }

    private void OnChange(DeviceWatcher watcher, object update)
    {
        if (watcher.Status == DeviceWatcherStatus.EnumerationCompleted) ScheduleChange();
    }

    private void OnNetworkChange(object? sender, EventArgs args) => ScheduleChange();

    private void ScheduleChange()
    {
        lock (_gate)
            if (!_disposed) _timer.Change(750, Timeout.Infinite);
    }

    public async Task<IReadOnlyList<Peripheral>> ScanAsync(CancellationToken token)
    {
        CancellationTokenSource linked;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        }
        using (linked)
        {
            await _scan.WaitAsync(linked.Token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => CollectAsync(linked.Token), linked.Token).ConfigureAwait(false);
            }
            finally { _scan.Release(); }
        }
    }

    private static HashSet<string> ActiveRenderIds()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                using (endpoint) ids.Add(@"SWD\MMDEVAPI\" + endpoint.ID);
        }
        catch (Exception ex) when (Unavailable(ex)) { }
        return ids;
    }

    private async Task<IReadOnlyList<Peripheral>> CollectAsync(CancellationToken token)
    {
        var devices = await FindAsync(Present, DeviceProperties, DeviceInformationKind.Device, token);
        var classic = await FindAsync(BluetoothFilter(false), BluetoothProperties, DeviceInformationKind.AssociationEndpoint, token);
        var le = await FindAsync(BluetoothFilter(true), BluetoothProperties, DeviceInformationKind.AssociationEndpoint, token);
        var renderIds = ActiveRenderIds();
        var nodes = devices.Where(d => d.Properties.GetValueOrDefault("System.Devices.DeviceHasProblem") is not true)
            .Select(d => new DeviceNode(d, Render: renderIds.Contains(d.Id)))
            .Concat(classic.Select(d => new DeviceNode(d, Bluetooth: true)))
            .Concat(le.Select(d => new DeviceNode(d, Bluetooth: true, Le: true)))
            .Where(n => !n.Bluetooth || n.IsConnected || n.Value(DeviceNode.Paired) is true)
            .ToList();
        var results = new List<Peripheral>();
        var groups = DeviceGrouping.Collect(nodes);
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            results.Add(await _batteries.EnrichAsync(group, token).ConfigureAwait(false));
        }
        token.ThrowIfCancellationRequested();
        return results.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id).ToArray();
    }

    internal static async Task<IReadOnlyList<DeviceInformation>> FindAsync(string filter, string[] properties,
        DeviceInformationKind kind, CancellationToken token)
    {
        try
        {
            return await DeviceInformation.FindAllAsync(filter, properties, kind).AsTask(token).ConfigureAwait(false);
        }
        catch (Exception ex) when (Unavailable(ex)) { return []; }
    }

    internal static bool Unavailable(Exception ex)
    {
        if (ex is not (System.Runtime.InteropServices.COMException or UnauthorizedAccessException
            or System.IO.IOException or NetworkInformationException or InvalidOperationException)) return false;
        Debug.WriteLine($"Discovery: {ex.GetType().Name} ({ex.HResult:X})");
        return true;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            Changed = null;
            _timer.Dispose();
        }
        _lifetime.Cancel();
        _lifetime.Dispose();
        NetworkChange.NetworkAddressChanged -= OnNetworkChange;
        foreach (var watcher in _watchers)
        {
            watcher.Added -= OnChange;
            watcher.Removed -= OnChange;
            watcher.Updated -= OnChange;
            try
            {
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                    watcher.Stop();
            }
            catch (Exception ex) when (Unavailable(ex)) { }
        }
    }
}

