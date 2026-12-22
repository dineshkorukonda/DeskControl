using System.IO;
using System.Windows.Threading;

namespace DeskControl;

internal sealed class Modules : IModules, IDisposable
{
    private readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer delay=new(){Interval=TimeSpan.FromMilliseconds(280)};
    private readonly Action<string> alert;
    private readonly SpaceStore store;
    private readonly Func<IWindowPlatform> createPlatform;
    private readonly SpaceState state;
    private readonly IBarService bar=new BarService();
    private SpaceInputs? inputs;
    private IWindowPlatform? platform;
    private SpaceEngine? engine;
    public event Action<bool>? CoreChanged;
    private bool disposed;
    private bool busy;
    private bool invalid;
    private long foreground;
    private string warning="";
    public ModuleOptions Options=>state.Options;
    public string Status=>invalid ? warning : string.IsNullOrEmpty(warning) ?
        (engine==null ? "DeskSpaces is off" : $"DeskSpaces on · {Monitors.Count} displays") : warning;
    public IReadOnlyList<MonitorView> Monitors=>engine?.Views ?? [];
    public IReadOnlyList<BarEffect> SupportedEffects=>bar.Supported;
    public bool StyleReady=>bar.Ready;
    private readonly DispatcherTimer styleCheck=new(){Interval=TimeSpan.FromMilliseconds(500)};
    private int styleChecks;
    public string StyleStatus
    {
        get { try {return bar.Status;} catch {return "Windows taskbar appearance unavailable.";} }
    }
    public string CursorDisplay
    {
        get { try {return platform?.CursorDisplay ?? "";} catch {return "";} }
    }
    public event Action? Changed;
    public event Action<string>? OverviewRequested;
    public event Action? NavigationRequested;
    public event Action<SpaceNotice>? Switched;

    public Modules(string folder,Action<string> alert,Func<IWindowPlatform>? createPlatform=null)
    {
        this.alert=alert;
        this.createPlatform=createPlatform ?? (()=>new WindowPlatform());
        store=new(Path.Combine(folder,"workspaces.json"));
        try { state=store.Read(); }
        catch(Exception e)
        {
            state=new();
            invalid=true;
            warning="Unable to load workspaces.json. "+e.Message;
        }
        foreach(var pair in SpaceInputs.Defaults()) Options.Keys.TryAdd(pair.Key,pair.Value);
        delay.Tick+=(_,_)=>{delay.Stop();Refresh();};
        styleCheck.Tick+=(_,_)=>
        {
            if (bar.Starting && ++styleChecks<12) return;
            styleCheck.Stop();
            Guard(()=>{});
        };
    }

    private void Persist()
    {
        if(!invalid) store.Write(state);
    }

    private void Guard(Action action,bool scanOnly=false)
    {
        if(disposed || busy) return;
        var before=scanOnly ? Monitors : null;
        busy=true;
        try
        {
            action();
            // Foreground and location events often leave the cards identical.
            // Rebuilding them mid-click can discard the pending pointer event.
            if(before!=null && SameOverview(before,Monitors)) return;
        }
        catch(Exception e) { warning="DeskSpaces · "+e.Message; alert(warning); }
        finally { busy=false; }
        try { Changed?.Invoke(); }
        catch(Exception e) { alert("Workspace display unavailable. "+e.Message); }
    }

    internal static bool SameOverview(IReadOnlyList<MonitorView> before,IReadOnlyList<MonitorView> after) =>
        before.Count==after.Count && before.Zip(after).All(pair=>
            pair.First.Display==pair.Second.Display && pair.First.ActiveId==pair.Second.ActiveId &&
            pair.First.Spaces.SequenceEqual(pair.Second.Spaces) && pair.First.Windows.SequenceEqual(pair.Second.Windows));

    public void Start()=>Guard(()=>
    {
        if(invalid) {alert(warning);return;}
        if(state.Parked.Count>0)
        {
            // Recover first, even if the previous session crashed during shutdown.
            using var recovery=createPlatform();
            new SpaceEngine(recovery,state,Persist,_=>{}).RestoreAll();
            Options.SpacesEnabled=false;
            Persist();
            alert("DeskSpaces recovery ran. Check the taskbar and re-enable workspaces in Settings.");
        }
        Configure();
    });

    private void Configure()
    {
        CoreChanged?.Invoke(Options.CoreEnabled);
        try
        {
            if(Options.Bar.Enabled) bar.Apply(Options.Bar); else bar.Reset();
            if(bar.Starting)
            {
                styleChecks=0;
                styleCheck.Start();
            }
            else styleCheck.Stop();
        }
        catch(Exception e) { alert("DeskStyle · "+e.Message); }
        if(!Options.SpacesEnabled)
        {
            StopSpaces();
            warning="";
            return;
        }

        if(platform==null)
        {
            platform=createPlatform();
            platform.WindowsChanged+=QueueScan;
            platform.DisplaysChanged+=QueueScan;
            platform.ForegroundChanged+=OnForeground;
            engine=new SpaceEngine(platform,state,Persist,notice=>Switched?.Invoke(notice));
            engine.Scan();
            engine.Foreground(platform.Foreground);
        }
        inputs??=new SpaceInputs(Command);
        warning=inputs.Apply(Options);
        if(warning.Length>0) warning="Shortcut conflict or unavailable binding · "+warning;
        if(warning.Length>0) alert(warning);
    }

    private void QueueScan()=>dispatcher.InvokeAsync(()=>
    {
        if(!disposed && engine!=null && !delay.IsEnabled) delay.Start();
    },DispatcherPriority.Background);

    private void OnForeground(long handle)
    {
        Interlocked.Exchange(ref foreground,handle);
        QueueScan();
    }

    public void Refresh()=>Guard(()=>
    {
        if(engine==null) return;
        engine.Scan();
        long target=Interlocked.Exchange(ref foreground,0);
        if(target!=0 && platform?.Foreground==target) engine.Foreground(target);
    },scanOnly:true);

    public void Save()
    {
        if(disposed || busy) return;
        if(invalid) throw new InvalidDataException(warning);
        busy=true;
        try { Configure(); Persist(); }
        finally { busy=false; }
        Changed?.Invoke();
    }

    public void ResetStyle()=>Guard(()=>
    {
        Options.Bar=new();
        bar.Reset();
        Persist();
    });

    public void Overview()=>Guard(()=>
    {
        if(engine==null) { alert("Enable DeskSpaces in Settings → Workspaces first."); return; }
        string display=CursorDisplay;
        engine.Scan();
        OverviewRequested?.Invoke(display);
    });

    private void Operate(Action<SpaceEngine> action)=>Guard(()=>
    {
        if(engine==null) return;
        engine.Scan();
        action(engine);
    });

    public void Step(string display,int delta)=>Operate(e=>e.Step(display,delta));
    public void Switch(string display,string space)=>Operate(e=>e.Switch(display,space));
    public void Activate(AppWindow window)=>Operate(e=>
    {
        if(!e.Activate(window)) alert("Windows couldn't bring that window forward. Select it from the taskbar or refresh the overview.");
    });
    public void Create(string display,string name)=>Operate(e=>e.Create(display,name));
    public void Close(string display,string space)=>Operate(e=>e.Close(display,space));
    public void Rename(string display,string space,string name)=>Operate(e=>e.Rename(display,space,name));
    public void Reorder(string display,string space,int delta)=>Operate(e=>e.Reorder(display,space,delta));
    public void Move(AppWindow window,string display,string space)=>Operate(e=>
    {
        if(e.Current(window)) e.Move(window.Handle,display,space);
        else alert("This window has closed or changed. Refresh the overview.");
    });
    public void Pin(AppWindow window,bool pinned)=>Operate(e=>
    {
        if(e.Current(window)) e.Pin(window.Handle,pinned);
        else alert("This window has closed or changed. Refresh the overview.");
    });

    public void RestoreAll()=>Guard(()=>
    {
        Options.SpacesEnabled=false;
        if(platform==null && state.Parked.Count>0)
        {
            using var recovery=createPlatform();
            new SpaceEngine(recovery,state,Persist,_=>{}).RestoreAll();
        }
        else StopSpaces();
        Persist();
        warning=state.Parked.Count==0 ? "Managed windows restored. DeskSpaces is off." :
            "Some windows are unavailable. Return to their Windows desktop and retry Restore All. DeskSpaces is off.";
        alert(warning);
    });

    private void Command(string action,System.Drawing.Point point)
    {
        if(action==SpaceInputs.Recover) { RestoreAll();return; }
        Operate(e=>
        {
            string display=platform!.DisplayAt(point);
            if(action==SpaceInputs.Overview) { OverviewRequested?.Invoke(display);return; }
            var view=e.Views.FirstOrDefault(v=>v.Display.Id==display);
            if(view==null) return;
            e.RememberFocus(platform!.Foreground);
            if(action is SpaceInputs.Next or SpaceInputs.Previous or SpaceInputs.Add or SpaceInputs.Close)
                NavigationRequested?.Invoke();
            switch(action)
            {
                case SpaceInputs.Next:e.Step(display,1);break;
                case SpaceInputs.Previous:e.Step(display,-1);break;
                case SpaceInputs.Add:e.Create(display,"");break;
                case SpaceInputs.Close:e.Close(display,view.ActiveId);break;
                case SpaceInputs.Back:e.MoveActive(-1);break;
                case SpaceInputs.Forward:e.MoveActive(1);break;
                default:
                    if(action.StartsWith(SpaceInputs.Jump) && int.TryParse(action[SpaceInputs.Jump.Length..],out int i)
                        && i>0 && i<=view.Spaces.Count)
                    {
                        NavigationRequested?.Invoke();
                        e.Switch(display,view.Spaces[i-1].Id);
                    }
                    break;
            }
        });
    }

    private void StopSpaces()
    {
        delay.Stop();
        inputs?.Dispose();
        inputs=null;
        if(platform==null) return;
        platform.WindowsChanged-=QueueScan;
        platform.DisplaysChanged-=QueueScan;
        platform.ForegroundChanged-=OnForeground;
        try { engine?.RestoreAll(); }
        finally { engine=null;platform.Dispose();platform=null; }
    }

    public void Dispose()
    {
        if(disposed) return;
        disposed=true;
        styleCheck.Stop();
        try { StopSpaces(); } catch(Exception e) { System.Diagnostics.Debug.WriteLine(e); }
        try { bar.Dispose(); } catch(Exception e) { System.Diagnostics.Debug.WriteLine(e); }
    }
}
