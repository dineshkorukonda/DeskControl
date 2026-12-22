using System.IO;
using DeskControl;

public class ProfileTests
{
    private static Endpoint Device(string id, string name, bool input = false, string state = "Active") =>
        new(id, name, input, state, false, 50, false);

    [Fact]
    public void WorkUsesEarPodsForFocusOtherwiseEchoWithoutChangingMicOrCamera()
    {
        var p = new Profile { Name="Work" };
        var calls = new List<string>();
        foreach (var state in new[] {"Unplugged","Active"})
            Profiles.Run(p, 0, [Device("echo","Speakers (Echo Dot-6VW)"), Device("ear","Headset (EarPods)",false,state),
                Device("mic","C505e",true)], [new("cam","Logitech",true)], calls.Add, (_,_) => { }, calls.Add);
        Assert.Equal(["echo","ear"],calls);
    }

    [Fact]
    public void MissingWorkOutputsLeaveAllDevicesUntouched()
    {
        var calls = new List<string>();
        var report = Profiles.Run(new() {Name="Work",Volume=80}, 0, [Device("a","Echo Dot",false,"Unplugged"),
            Device("b","Speakers"), Device("c","Microphone (C505e HD Webcam)",true)],
            [new("d","C505e HD Webcam",true)], calls.Add, (_,_) => calls.Add("volume"), calls.Add);
        Assert.Empty(calls);
        Assert.Contains("Echo",report.Message);
    }

    [Fact]
    public void MeetingRequiresBothEarPodsEndpointsBeforeChangingAnything()
    {
        foreach (var missing in new[] {"input","output"})
        {
            var calls = new List<string>();
            var result = Profiles.Run(new() { Name="Meeting" }, 1,
                [Device("echo","Echo Dot"),Device("web","Logitech",true),
                Device("ear","EarPods",false,missing=="output" ? "Disabled":"Active"),
                Device("mic","EarPods",true,missing=="input" ? "Unplugged":"Active")],
                [new("cam","C505e",true)], calls.Add, (_,_) => { }, calls.Add);
            Assert.Empty(calls);
            Assert.False(result.Success);
            Assert.Contains("EarPods",result.Message);
        }
    }

    [Fact]
    public void MeetingWorksWithoutWebcamAndPrefersLogitechWhenPresent()
    {
        var calls = new List<string>();
        foreach (bool plugged in new[] {false,true})
        {
            var result = Profiles.Run(new() {Name="Meeting"}, 1,
                [Device("out","EarPods"), Device("mic","EarPods",true), Device("other","C505e",true)],
                plugged ? [new("cam","C505e HD Webcam",true)] : [new("internal","USB FHD UVC WebCam",false)],
                calls.Add, (_,_) => { }, calls.Add);
            Assert.True(result.Success);
        }
        Assert.Equal(["out","mic","out","mic","cam"],calls);
    }

    [Fact]
    public void LaptopIgnoresDockAndWiredDevices()
    {
        var calls = new List<string>();
        Profiles.Run(new(){Name="Laptop"},2,[Device("ear","EarPods"),Device("echo","Echo Dot"),
            Device("speakers","Speakers (Realtek(R) Audio)"),Device("earmic","EarPods",true),
            Device("array","Microphone Array (Intel)",true)],
            [new("web","C505e HD Webcam",true),new("internal","USB FHD UVC WebCam",false)],
            calls.Add,(_,_)=>{},calls.Add);
        Assert.Equal(["speakers","array","internal"],calls);
    }
    [Fact]
    public void ExplicitIdWinsOverIdenticalFriendlyName()
    {
        var p = new Profile { Name="Work", OutputId="2", Volume=10 };
        var calls = new List<string>();
        Profiles.Run(p, 0, [Device("1","EarPods"), Device("2","EarPods")], [],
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
