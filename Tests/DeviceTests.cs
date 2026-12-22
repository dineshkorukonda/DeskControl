using DeskControl;


public class DeviceTests
{
    [Fact]
    public async Task UnknownCameraNeverStartsDefault()
    {
        using var preview = new Preview();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            preview.StartAsync("nonexistent-camera-48c09968", _ => Assert.Fail("Unexpected frame")));
        Assert.Contains("unavailable",error.Message);
        preview.Stop();
        preview.Stop();
    }

    [ScanFact]
    [Trait("Category","Hardware")]
    public async Task ReadOnlyHardwareScan()
    {

        using var preview = new Preview();
        var cameras = await preview.ListAsync();
        Assert.Distinct(cameras.Select(c => c.Id));
        Console.WriteLine($"Cameras {cameras.Count}, external {cameras.Count(c => c.External)}");
        using var discovery = new Discovery();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var devices = await discovery.ScanAsync(timeout.Token);
        Assert.NotEmpty(devices);
        Assert.Distinct(devices.Select(d => d.Id));
        foreach (var device in devices)
        {
            Console.WriteLine($"{device.Category} {device.Connection} connected={device.Connected} battery={device.Battery.HasValue}");
            if (!device.Connected) Assert.Null(device.Battery);
            if (device.Battery != null) Assert.InRange(device.Battery.Value,0,100);
        }
        var again = await discovery.ScanAsync(timeout.Token);
        Assert.Equal(devices.Select(d => d.Id),again.Select(d => d.Id));
    }
}

public sealed class ScanFactAttribute : FactAttribute
{
    public ScanFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DESKCONTROL_SCAN_TEST") != "1")
            Skip = "Opt in to comparing two live peripheral scans.";
    }
}
