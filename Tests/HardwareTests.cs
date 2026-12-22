using DeskControl;
using NAudio.CoreAudioApi;

public class HardwareTests
{
    [ScanFact]
    [Trait("Category", "Hardware")]
    public async Task ResolveLocalModesWithoutChangingWindows()
    {
        using var audio = new AudioService();
        using var preview = new Preview();
        var endpoints = audio.List();
        var cameras = await preview.ListAsync();
        foreach (var profile in new Settings().Profiles)
        {
            var selected = new List<string>();
            var result = Profiles.Run(profile,profile.Preset,endpoints,cameras,
                id => selected.Add(endpoints.Single(e => e.Available && e.Id == id).Name),
                (_,_) => Assert.Fail(), id => selected.Add(cameras.Single(c => c.Id == id).Name));
            Console.WriteLine($"{profile.Name} | {result.Message} | {string.Join(", ", selected)}");
            if (profile.Preset == 1 && !result.Success) Assert.Empty(selected);
        }
    }

    [HardwareFact]
    [Trait("Category", "Hardware")]
    public void EnumerateAndRoundTrip()
    {
        using var audio = new AudioService();
        using var enumerator = new MMDeviceEnumerator();
        using var policy = new WindowsPolicy(enumerator);
        foreach (var input in new[] { false, true })
        {
            var devices = audio.List().Where(e => e.Input == input && e.Available).ToList();
            var before = Enum.GetValues<Role>().ToDictionary(role => role, role => policy.Current(input, role));
            Assert.All(before.Values, id => Assert.Contains(devices, e => e.Id == id));
            var other = devices.First(e => !e.Default);
            Console.WriteLine($"{devices.Count} active. Switching {devices.First(e => e.Default).Name} to {other.Name}");
            try
            {
                audio.Select(other.Id);
                Assert.All(before.Keys, role => Assert.Equal(other.Id, policy.Current(input, role)));
            }
            finally
            {
                foreach (var pair in before)
                    if (policy.Current(input, pair.Key) != pair.Value) policy.Set(pair.Value!, pair.Key);
                Assert.All(before.Keys, role => Assert.Equal(before[role], policy.Current(input, role)));
            }
        }
    }
}

public sealed class HardwareFactAttribute : FactAttribute
{
    public HardwareFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DESKCONTROL_SWITCH_TEST") != "1")
            Skip = "Opt in to changing live Windows audio routes.";
    }
}
