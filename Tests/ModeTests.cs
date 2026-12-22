using DeskControl;
using System.IO;
using System.Windows.Media.Imaging;

public class ModeTests
{
    private static Endpoint Echo => new("echo","Speakers (Echo Dot-6VW)",false,"Active",true,50,false);
    private static Endpoint Ear => new("ear","Headset (EarPods)",false,"Active",false,30,false);
    private static Endpoint Mic => new("mic","Headset (EarPods)",true,"Active",false,50,false);

    [Fact]
    public void WorkFollowsNewEarPodsAndDoesNotForceSpeakerOnUnplug()
    {
        var rig = new Rig();
        using var cleanup = rig.Desk;
        var work = rig.Desk.Config.Profiles[0];
        rig.Audio = [Echo];
        rig.Desk.Apply(work);
        Assert.Same(work, rig.Desk.ActiveProfile);
        rig.Audio = [Echo,Ear];
        rig.Desk.ReadAudio();
        rig.Desk.ReadAudio();
        Assert.Same(work, rig.Desk.ActiveProfile);
        rig.Audio = [Echo];
        rig.Desk.ReadAudio();
        Assert.Same(work, rig.Desk.ActiveProfile);
        Assert.Equal(["echo","ear"],rig.Selected);
        rig.Audio = [Echo with { Id = "speaker", Name = "Realtek" }];
        rig.Desk.ReadAudio();
        Assert.Null(rig.Desk.ActiveProfile);
    }

    [Fact]
    public void MeetingRejectsSpeakerOverrideAndWarnsOnLostEarPods()
    {
        var rig = new Rig();
        using var cleanup = rig.Desk;
        var meeting = rig.Desk.Config.Profiles[1];
        rig.Audio = [Echo,Ear,Mic];
        meeting.OutputId = "echo";
        rig.Desk.Apply(meeting);
        Assert.Null(rig.Desk.ActiveProfile);
        Assert.Empty(rig.Selected);
        meeting.OutputId = null;
        rig.Desk.Apply(meeting);
        Assert.Same(meeting,rig.Desk.ActiveProfile);
        rig.Audio = [Echo];
        rig.Desk.ReadAudio();
        Assert.Null(rig.Desk.ActiveProfile);
        Assert.Contains("speakers",rig.Messages.Last());
        Assert.Equal(["ear","mic"],rig.Selected);
    }

    [Fact]
    public void MeetingVerifiesCommunicationsMicAndDoesNotRequireSavedCamera()
    {
        var rig = new Rig();
        using var cleanup = rig.Desk;
        var meeting = rig.Desk.Config.Profiles[1];
        rig.Audio = [Echo,Ear,Mic,Mic with { Id = "web", Name = "Logitech" }];
        meeting.InputId = "web";
        rig.Desk.Apply(meeting);
        Assert.Empty(rig.Selected);
        meeting.InputId = null;
        meeting.CameraId = "unplugged";
        rig.Desk.Apply(meeting);
        Assert.Same(meeting,rig.Desk.ActiveProfile);
        rig.Audio = rig.Audio.Select(e => e.Id == "mic" ? e with { Communications = false } : e).ToList();
        rig.Desk.ReadAudio();
        Assert.Null(rig.Desk.ActiveProfile);
        Assert.Contains("speakers",rig.Messages.Last());
    }

    private sealed class Rig : IAudio, IPreview, IDiscovery
    {
        private readonly string path = Path.GetTempFileName();
        public readonly Desk Desk;
        public List<Endpoint> Audio = [];
        public List<string> Selected = [];
        public List<string> Messages = [];
        public Rig()
        {
            File.Delete(path);
            Desk = new Desk(new Store(path),this,this,this);
            Desk.Message += Messages.Add;
        }

        public event Action? Changed { add {} remove {} }
        public event Action<string>? Failed { add {} remove {} }
        public IReadOnlyList<Endpoint> List() => Audio.ToList();
        public void Select(string id)
        {
            var target = Audio.Single(e => e.Id == id && e.Available);
            Selected.Add(id);
            Audio = Audio.Select(e => e.Input == target.Input ? e with {Default = e.Id == id, Communications = e.Id == id} : e).ToList();
        }
        public void SelectPair(string output,string input) { Select(output); Select(input); }
        public void Volume(string id,int value) => Assert.Fail();
        public void Mute(string id,bool value) => Assert.Fail();
        public float Peak(string id) => throw new InvalidOperationException();
        public void StopMeter() {}
        public Task<IReadOnlyList<Peripheral>> ScanAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<Peripheral>>([]);
        public Task<IReadOnlyList<Camera>> ListAsync() => Task.FromResult<IReadOnlyList<Camera>>([]);
        public Task StartAsync(string id, Action<BitmapSource> frame) => throw new InvalidOperationException();
        public void Stop() {}
        public void Dispose() => File.Delete(path);
    }
}
