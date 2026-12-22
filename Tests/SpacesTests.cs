using DeskControl;
using System.Drawing;

public sealed class SpacesTests
{
    private readonly FakeDesktop native = new();
    private readonly SpaceState state = new();
    private SpaceEngine Start()
    {
        var engine = new SpaceEngine(native,state,() => {}, _ => {});
        engine.Scan();
        return engine;
    }

    [Fact]
    public void IndependentSwitchRestoresFocusAndLeavesUserMinimizedAlone()
    {
        var engine = Start();
        engine.Foreground(1);
        engine.Step("a",1);
        Assert.True(native.Items[1].Minimized);
        Assert.False(native.Items[2].Minimized);
        Assert.Single(native.Operations);
        engine.Step("a",-1);
        Assert.False(native.Items[1].Minimized);
        Assert.True(native.Items[3].Minimized);
        Assert.Equal(1,native.Foreground);
        Assert.Equal("Development", engine.Views.Single(x=>x.Display.Id=="b").Spaces.First().Name);
    }

    [Fact]
    public void ExplicitMovePinReorderRenameCloseAndRecovery()
    {
        var engine = Start();
        var second = engine.Views.First().Spaces[1].Id;
        engine.Move(1,"a",second);
        Assert.True(native.Items[1].Minimized);
        engine.Pin(1,true);
        Assert.False(native.Items[1].Minimized);
        engine.Pin(1,false);
        engine.Rename("a",second,"Social");
        engine.Reorder("a",second,-1);
        Assert.Equal("Social",engine.Views.First().Spaces[0].Name);
        engine.Close("a",second);
        Assert.False(native.Items[1].Minimized);
        engine.Create("a","Chat");
        engine.RestoreAll();
        Assert.False(native.Items[1].Minimized);
        Assert.True(native.Items[3].Minimized);
    }

    [Fact]
    public void DisconnectRestoresManagedWindowsAndReconnectReturnsThem()
    {
        var engine = Start();
        engine.Step("b",1);
        native.Connected=false;
        native.Items[2]=native.Items[2] with {DisplayId="a", Bounds=new(2,2,200,120)};
        engine.Scan();
        Assert.False(native.Items[2].Minimized);
        native.Connected=true;
        engine.Scan();
        Assert.Equal("b",native.Items[2].DisplayId);
        Assert.True(native.Items[2].Minimized);
        engine.RestoreAll();
        Assert.False(native.Items[2].Minimized);
    }

    [Fact]
    public void CrashJournalChecksProcessLifetimeAndNeverRestoresOtherWindows()
    {
        var engine = Start();
        engine.Step("a",1);
        engine.Step("b",1);
        native.Items[2]=native.Items[2] with {Started=999};
        new SpaceEngine(native,state,()=>{},_=>{}).RestoreAll();
        Assert.False(native.Items[1].Minimized);
        Assert.True(native.Items[2].Minimized);
        Assert.True(native.Items[3].Minimized);
    }

    [Fact]
    public void TitleRuleTargetsOneWindowAndNoNotificationSwitchesWorkspace()
    {
        var engine = Start();
        var monitor = engine.Views.First();
        var next = monitor.Spaces[1].Id;
        state.Options.Rules.Add(new(){Path="browser.exe",TitleContains="Chat",DisplayId="a",SpaceId=next});
        native.Items[4]=native.Items[1] with {Handle=4,Title="Team Chat"};
        engine.Scan();
        Assert.True(native.Items[4].Minimized);
        Assert.False(native.Items[1].Minimized);
        Assert.Equal(monitor.ActiveId,engine.Views.First().ActiveId);
    }

    [Fact]
    public void RapidSwitchAndBoundaries()
    {
        var engine=Start();
        state.Options.Cycle=false;
        engine.Step("a",-1);
        Assert.Empty(native.Operations);
        state.Options.Cycle=true;
        for(int i=0;i<50;i++) engine.Step("a",1);
        Assert.False(native.Items[1].Minimized);
        Assert.DoesNotContain(2L,native.Operations);
    }

    private sealed class FakeDesktop : IWindowPlatform
    {
        public bool Connected=true;
        public List<long> Operations=[];
        public Dictionary<long,AppWindow> Items = new()
        {
            [1]=new(1,10,1,"Docs","browser.exe","Browser","App","a",new(10,10,200,180),false,true),
            [2]=new(2,11,2,"Code","dev.exe","Dev","App","b",new(-800,40,300,300),false,false),
            [3]=new(3,10,1,"Hidden","browser.exe","Browser","App","a",new(30,40,200,100),true,false)
        };
        public IReadOnlyList<DisplayInfo> Displays()
        {
            var displays=new List<DisplayInfo>{new("a","First",new(0,0,1200,900),true)};
            if(Connected) displays.Add(new("b","Second",new(-900,0,900,1200),false));
            return displays;
        }
        public string CursorDisplay => "a";
        public long Foreground {get;private set;}
        public event Action? WindowsChanged {add{} remove{}}
        public event Action<long>? ForegroundChanged {add{} remove{}}
        public event Action? DisplaysChanged {add{} remove{}}
        public IReadOnlyList<AppWindow> Windows()=>Items.Values.ToList();
        public bool Minimize(AppWindow w) {Operations.Add(w.Handle); Items[w.Handle]=w with{Minimized=true};return true;}
        public bool Restore(AppWindow w) {Operations.Add(w.Handle); Items[w.Handle]=w with{Minimized=false};return true;}
        public bool Move(AppWindow w, DisplayInfo d,Rectangle bounds){Items[w.Handle]=w with{DisplayId=d.Id,Bounds=bounds};return true;}
        public void Focus(AppWindow w)=>Foreground=w.Handle;
        public void Dispose(){}
    }
}
