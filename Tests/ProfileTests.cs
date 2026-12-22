using System.IO;
using DeskControl;

public class ProfileTests
{
    private static Endpoint Device(string id, string name, bool input = false, string state = "Active") =>
        new(id, name, input, state, false, 50, false);

    [Fact]
    public void MissingEchoLeavesOutputAndVolumeUntouched()
    {
        var p = new Profile { Name = "Work", Volume = 40 };
        var calls = new List<string>();
        var report = Profiles.Run(p, 0, [Device("a","Echo Dot",false,"Unplugged"),
            Device("b","Speakers"), Device("c","Microphone (C505e HD Webcam)",true)],
            [new("d","C505e HD Webcam",true)], calls.Add, (id,v) => calls.Add("volume"), calls.Add);
        Assert.Equal(["c","d"], calls);
        Assert.Contains("output",report);
    }

    [Fact]
    public void ExplicitIdWinsOverIdenticalFriendlyName()
    {
        var p = new Profile { Name="Meeting", OutputId="2", Volume=10 };
        var calls = new List<string>();
        Profiles.Run(p, 1, [Device("1","EarPods"), Device("2","EarPods")], [],
            calls.Add, (id,v) => calls.Add(id + "=" + v), calls.Add);
        Assert.Equal(["2","2=10"], calls);
    }

    [Fact]
    public void MissingExplicitIdNeverSwitchesToLookalike()
    {
        var p = new Profile { Name="Laptop", OutputId="gone" };
        var calls = new List<string>();
        Profiles.Run(p, 2, [Device("1","Speakers")], [], calls.Add, (_,_) => { }, calls.Add);
        Assert.Empty(calls);
    }

    [Fact]
    public void MeetingFallsBackToWebcamThenPrefersReconnectedEarPods()
    {
        var p = new Profile { Name="Meeting" };
        var calls = new List<string>();
        var mic = Device("mic","Logitech",true);
        foreach (var state in new[] {"Disabled","Active"})
            Profiles.Run(p, 1, [mic,Device("ear","EarPods",true,state)], [], calls.Add, (_,_) => { }, calls.Add);
        Assert.Equal(["mic","ear"],calls);
    }

    [Fact]
    public void CustomMicOnlyLeavesOtherDevicesAlone()
    {
        var p = new Profile { Name="Voice", InputId="mic" };
        var calls = new List<string>();
        Profiles.Run(p, -1, [Device("mic","Logitech",true), Device("out","Speakers (Realtek)")],
            [new("camera","Logitech",true)], calls.Add, (_,_) => { }, calls.Add);
        Assert.Equal(["mic"], calls);
    }

    [Fact]
    public void SettingsRoundTripAndCorruptionRecovery()
    {
        var path = Path.GetTempFileName();
        try
        {
            var store = new Store(path);
            var config = new Settings();
            config.Profiles.Add(new Profile { Name="Studio" });
            config.Profiles.RemoveAt(1);
            config.Profiles.Add(new Profile { Name="Night" });
            config.Profiles[0].OutputId = "persistent";
            config.Devices["abc"] = new(){ Alias="Desk", Hidden=true };
            store.Write(config);
            Assert.Equal(4,store.Read().Profiles.Count);
            Assert.Equal(2,store.Read().Profiles[1].Preset);
            Assert.Equal("persistent",store.Read().Profiles[0].OutputId);
            Assert.Equal("Desk",store.Read().Devices["abc"].Alias);
            File.WriteAllText(path, "{");
            Assert.Equal(3, store.Read().Profiles.Count);
            Assert.Equal("{",File.ReadAllText(path + ".invalid"));
        }
        finally { File.Delete(path); File.Delete(path + ".invalid"); }
    }
}



