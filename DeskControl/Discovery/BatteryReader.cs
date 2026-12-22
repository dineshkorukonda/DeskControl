using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace DeskControl;

internal static class WindowsBattery
{
    private const string BluetoothLevel = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string Life = "System.Devices.BatteryLife";
    private const string Charging = "System.Devices.ChargingState";
    internal static readonly string[] Properties = [BluetoothLevel, Life, Charging];

    internal static (int? Level, bool? Charging) Read(DeviceNode[] nodes)
    {
        int? level = null;
        bool? charging = null;
        foreach (var node in nodes)
        {
            if (node.Value(BluetoothLevel) is byte bt and <= 100) level ??= bt;
            if (node.Value(Life) is byte percent and <= 100) level ??= percent;
            if (node.Value(Charging) is byte flag and <= 1) charging ??= flag == 1;
            if (node.Value(Charging) is bool state) charging ??= state;
        }
        return (level, charging);
    }
}

internal sealed class BatteryReader
{
    private readonly Dictionary<string, (DateTime Time, int? Level)> _attempts = [];
    private readonly HidBattery _hid = new();

    internal async Task<Peripheral> EnrichAsync(DeviceGroup group, CancellationToken token)
    {
        var (device, nodes) = group;
        if (!device.Connected)
        {
            _attempts.Remove(device.Id);
            return device;
        }

        var (level, charging) = WindowsBattery.Read(nodes);
        var time = DateTime.UtcNow;
        var le = nodes.FirstOrDefault(n => n.Le && n.IsConnected);
        var usbHid = nodes.Any(n => n.Bus("USB") && n.Class == "HIDClass") &&
            device.Category is "Mouse" or "Keyboard" or "Receiver" or "Headphones" or "Speakers";
        if (level == null && (le != null || usbHid))
        {
            // Debounced hotplug events can still arrive in bursts. Throttle failed attempts too.
            if (_attempts.TryGetValue(device.Id, out var cached) && time - cached.Time < TimeSpan.FromMinutes(1))
                (time, level) = cached;
            else
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
                budget.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    var read = le != null ? GattBattery.ReadAsync(le.Info.Id, budget.Token)
                                          : _hid.ReadAsync(nodes, budget.Token);
                    level = await read.WaitAsync(budget.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception ex) when (Discovery.Unavailable(ex)) { }
                token.ThrowIfCancellationRequested();
                _attempts[device.Id] = (time, level);
            }
        }
        return device with { Battery = level, Charging = charging, Updated = level == null ? device.Updated : time };
    }
}

internal static class GattBattery
{
    internal static async Task<int?> ReadAsync(string id, CancellationToken token)
    {
        using var device = await BluetoothLEDevice.FromIdAsync(id).AsTask(token);
        if (device?.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
        var result = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached).AsTask(token);
        if (result.Status != GattCommunicationStatus.Success) return null;
        try
        {
            foreach (var service in result.Services)
            {
                if (device.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
                var chars = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel,
                    BluetoothCacheMode.Cached).AsTask(token);
                if (chars.Status != GattCommunicationStatus.Success) continue;
                foreach (var characteristic in chars.Characteristics)
                {
                    if (!characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read)) continue;
                    if (device.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
                    var value = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
                    if (value.Status != GattCommunicationStatus.Success || value.Value?.Length != 1) continue;
                    using var reader = DataReader.FromBuffer(value.Value);
                    var level = reader.ReadByte();
                    if (level <= 100) return level;
                }
            }
            return null;
        }
        finally
        {
            foreach (var service in result.Services) service.Dispose();
        }
    }
}
