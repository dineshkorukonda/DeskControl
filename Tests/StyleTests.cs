using DeskControl;
using Xunit.Abstractions;
using System.Text.Json;

public sealed class StyleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(BarEffect.Transparent, "clear", "#00000000")]
    [InlineData(BarEffect.Translucent, "clear", "#22446680")]
    [InlineData(BarEffect.Solid, "opaque", "#224466FF")]
    [InlineData(BarEffect.Blur, "blur", "#22446680")]
    public void MapsEffectsToPortableSettings(BarEffect effect, string accent, string color)
    {
        var options = new BarOptions { Enabled = true, Effect = effect, Tint = "#224466", Opacity = 50, BlurRadius = 200 };
        using var doc = JsonDocument.Parse(PortableStyle.Configuration(options));
        var appearance = doc.RootElement.GetProperty("desktop_appearance");
        Assert.Equal(accent, appearance.GetProperty("accent").GetString());
        Assert.Equal(color, appearance.GetProperty("color").GetString());
        Assert.Equal(90, appearance.GetProperty("blur_radius").GetInt32());
        Assert.True(doc.RootElement.GetProperty("hide_tray").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("disable_saving").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("copy_dlls").GetBoolean());
    }

    [Fact]
    public void RejectsInvalidTintAndUnknownEffect()
    {
        Assert.Throws<ArgumentException>(() => PortableStyle.Configuration(new() { Effect = BarEffect.Solid, Tint = "#XYZXYZ" }));
        Assert.Throws<ArgumentOutOfRangeException>(() => PortableStyle.Configuration(new() { Effect = (BarEffect)777 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => PortableStyle.Configuration(new() { Effect = BarEffect.Acrylic }));
    }

    [Fact]
    public void UnsupportedRequestsNeverReportSuccessOrMutatePreferences()
    {
        using var service = new BarService(() => new(2, 2, true));
        Assert.Equal(BarEffect.Default, Assert.Single(service.Supported));
        foreach (var effect in Enum.GetValues<BarEffect>().Where(e => e != BarEffect.Default))
        {
            var options = new BarOptions { Enabled = true, Effect = effect };
            service.Apply(options);
            Assert.Contains($"{effect} unavailable", service.Status);
            Assert.True(options.Enabled);
            Assert.Equal(effect, options.Effect);
        }
        service.Apply(new() { Enabled = true, Effect = (BarEffect)999 });
        Assert.Contains("Custom effects unavailable", service.Status);
    }

    [Fact]
    public void RefreshesAfterExplorerRestartDisplayAndTransparencyChanges()
    {
        var state = new TaskbarSnapshot(2, 2, true);
        using var service = new BarService(() => state);
        Assert.Contains("2 XAML taskbars", service.Status);
        Assert.Contains("Transparency effects on", service.Status);
        state = new(null, 0, true);
        Assert.Contains("Unable to inspect taskbars", service.Status);
        Assert.Contains("Transparency effects on", service.Status);
        state = new(0, 0, null);
        Assert.Contains("0 taskbars detected", service.Status);
        Assert.Contains("Transparency effects unknown", service.Status);
        state = new(1, 1, false);
        Assert.Contains("1 XAML taskbar.", service.Status);
        Assert.Contains("Transparency effects off", service.Status);
        state = new(2, 1, true);
        Assert.Contains("2 taskbars", service.Status);
        Assert.DoesNotContain("2 XAML", service.Status);
        Assert.Equal(BarEffect.Default, Assert.Single(service.Supported));
        state = new(1, 0, true);
        Assert.Contains("Custom effects unavailable", service.Status);
    }

    [Fact]
    public void DisableResetAndDisposeClearRejectedRequests()
    {
        using var service = new BarService(() => new(1, 1, true));
        var initial = service.Status;
        var request = new BarOptions { Enabled = true, Effect = BarEffect.Blur };
        service.Apply(request);
        service.Apply(new() { Enabled = false, Effect = BarEffect.Blur });
        Assert.Equal(initial, service.Status);
        service.Apply(request);
        service.Apply(new() { Enabled = true, Effect = BarEffect.Default });
        Assert.Equal(initial, service.Status);
        service.Apply(request);
        service.Reset();
        service.Reset();
        Assert.Equal(initial, service.Status);
        service.Apply(request);
        service.Dispose();
        Assert.Equal(initial, service.Status);
    }

    [Fact]
    public void ReadOnlyLiveProbe()
    {
        using var service = new BarService();
        var status = service.Status;
        output.WriteLine(status);
        Assert.Contains("taskbar", status);
        Assert.Contains("Transparency effects", status);
        Assert.Contains(BarEffect.Default, service.Supported);
    }
}
