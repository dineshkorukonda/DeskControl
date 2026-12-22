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
    public void ReenableReappliesAssignmentsWithoutRestoringUserMinimizedWindows()
    {
        var engine = Start();
        engine.Step("a", 1);
        engine.RestoreAll();
        Assert.False(native.Items[1].Minimized);
        Start();
        Assert.True(native.Items[1].Minimized);
        Assert.False(native.Items[2].Minimized);
        Assert.True(native.Items[3].Minimized);
        Assert.Single(state.Parked);
    }

    [Fact]
    public void CardSelectionActivatesExactWindowEvenWhenAlreadyOnItsWorkspace()
    {
        var engine=Start();
        engine.Foreground(1);
        Assert.True(engine.Activate(native.Items[3]));
        Assert.Equal(3,native.Foreground);
        Assert.False(native.Items[3].Minimized);
        Assert.False(native.Items[2].Minimized);
        engine.Step("a",1);
        Assert.True(engine.Activate(native.Items[1]));
        Assert.Equal(1,native.Foreground);
        Assert.False(native.Items[1].Minimized);
        Assert.Empty(state.Parked);
        Assert.False(engine.Activate(native.Items[1] with {Started=980}));
    }

    [Fact]
    public void RejectedCardFocusDoesNotReplaceHistoryAndReturnTriesAnotherWindow()
    {
        native.Items[3]=native.Items[3] with {Minimized=false};
        var engine=Start();
        engine.Foreground(1);
        native.RefuseFocus=3;
        Assert.False(engine.Activate(native.Items[3]));
        var group=state.Collections["a"];
        Assert.Equal(native.Items[1].Key,group.LastFocus[group.Active]);
        native.RefuseFocus=1;
        engine.Step("a",1);
        engine.Step("a",-1);
        Assert.Equal(3,native.Foreground);
    }

    [Fact]
    public void ReturnToWorkspaceWithNoFocusHistoryFocusesRestoredWindow()
    {
        var engine=Start();
        engine.Step("a",1);
        engine.Step("a",-1);
        Assert.Equal(1,native.Foreground);
        Assert.True(native.Items[3].Minimized);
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
    public void RecoveryOrdersRestoreAfterADelayedMinimize()
    {
        var engine=Start();
        native.DelayMinimize=true;
        engine.Step("a",1);
        Assert.False(native.Items[1].Minimized);
        engine.Scan();
        Assert.Single(state.Parked);
        engine.RestoreAll();
        Assert.Equal(new long[]{1,1},native.Operations);
        Assert.Empty(state.Parked);
    }

    [Fact]
    public void InactiveAssignmentReconcilesWhenFirstAvailableAfterStartup()
    {
        var engine=Start();
        engine.Step("a",1);
        engine.RestoreAll();
        native.Cloaked=1;
        engine=Start();
        native.Cloaked=0;
        engine.Scan();
        Assert.True(native.Items[1].Minimized);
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

    [Fact]
    public void TaskbarRestoreDoesNotLeaveAWindowStuckInTheJournal()
    {
        var engine=Start();
        engine.Step("a",1);
        native.Items[1]=native.Items[1] with {Minimized=false};
        engine.Scan();
        engine.Foreground(1);
        Assert.Empty(state.Parked);
        Assert.Equal(engine.Views.First().ActiveId,engine.Views.First().Windows.Single(w=>w.Window.Handle==1).SpaceId);
        engine.Step("a",-1);
        Assert.True(native.Items[1].Minimized);
    }

    [Fact]
    public void ExplicitActivationCanFollowAParkedWindow()
    {
        var engine=Start();
        state.Options.FollowActivation=true;
        var first=engine.Views.First().ActiveId;
        engine.Step("a",1);
        native.Items[1]=native.Items[1] with {Minimized=false};
        engine.Scan();
        engine.Foreground(1);
        Assert.Equal(first,engine.Views.First().ActiveId);
        Assert.False(native.Items[1].Minimized);
    }

    [Fact]
    public void SettingsRoundTripWithoutSavingWindowTitles()
    {
        var path=System.IO.Path.GetTempFileName();
        try
        {
            var store=new SpaceStore(path);
            var engine=Start();
            engine.Step("b",1);
            store.Write(state);
            var recovered=store.Read();
            Assert.Equal(state.Parked,recovered.Parked);
            Assert.Equal(state.Assignments.Values.First().Bounds,recovered.Assignments.Values.First().Bounds);
            Assert.DoesNotContain("Docs",System.IO.File.ReadAllText(path));
        }
        finally { System.IO.File.Delete(path); }
    }

    [Fact]
    public void DefaultShortcutsHaveNoDuplicatesOrWindowsBindings()
    {
        var keys=SpaceInputs.Defaults().Values.Select(SpaceInputs.Parse).ToArray();
        Assert.Distinct(keys);
        Assert.Contains((3u,49u),keys);
        Assert.Throws<FormatException>(()=>SpaceInputs.Parse("Win+Ctrl+Left"));
    }

    [Fact]
    public void TemporaryCloakPreservesPinAndDefersRestore()
    {
        var engine=Start();
        engine.Pin(1,true);
        native.Cloaked=1;
        engine.Scan();
        native.Cloaked=0;
        engine.Scan();
        Assert.True(engine.Views[0].Windows.Single(w=>w.Window.Handle==1).Pinned);
        engine.Pin(1,false);
        engine.Step("a",1);
        native.Cloaked=1;
        engine.Scan();
        engine.Step("a",-1);
        Assert.True(native.Items[1].Minimized);
        native.Cloaked=0;
        engine.Scan();
        Assert.False(native.Items[1].Minimized);
        Assert.Empty(state.Parked);
    }

    internal sealed class FakeDesktop : IWindowPlatform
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
        public long Cloaked;
        public IReadOnlyList<AppWindow> Windows()=>Items.Values.Where(w=>w.Handle!=Cloaked).ToList();
        public bool DelayMinimize;
        public bool MinimizePending(AppWindow w)=>DelayMinimize && Operations.Contains(w.Handle);
        public bool Minimize(AppWindow w) {Operations.Add(w.Handle); if(!DelayMinimize) Items[w.Handle]=w with{Minimized=true};return true;}
        public bool Exists(string key)=>Items.Values.Any(w=>w.Key==key);
        public bool Restore(AppWindow w) {Operations.Add(w.Handle); Items[w.Handle]=w with{Minimized=false};return true;}
        public bool Move(AppWindow w, DisplayInfo d,Rectangle bounds){Items[w.Handle]=w with{DisplayId=d.Id,Bounds=bounds};return true;}
        public long RefuseFocus;
        public bool Focus(AppWindow w)
        {
            if (RefuseFocus==w.Handle) return false;
            Foreground=w.Handle;
            return true;
        }
        public void Dispose(){}
    }
}
