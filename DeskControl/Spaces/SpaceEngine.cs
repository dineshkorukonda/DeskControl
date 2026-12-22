using System.Drawing;
using System.IO;
using System.Text.Json;

namespace DeskControl;

internal sealed class SpaceState
{
    public ModuleOptions Options { get; set; } = new();
    public Dictionary<string,Collection> Collections { get; set; } = new();
    public Dictionary<string,Assignment> Assignments { get; set; } = new();
    public HashSet<string> Parked { get; set; } = new();
}

internal sealed class Collection
{
    public List<SpaceInfo> Spaces { get; set; } = [];
    public string Active { get; set; } = "";
    public Dictionary<string,string> LastFocus { get; set; } = new();
    public Rectangle Area { get; set; }
}

internal sealed class Assignment
{
    public string Display { get; set; } = "";
    public string Space { get; set; } = "";
    public bool Pinned { get; set; }
    public Rectangle Bounds { get; set; }
    public bool Away { get; set; }
}

internal sealed class SpaceStore(string file)
{
    public SpaceState Read()
    {
        if (!File.Exists(file)) return new();
        var state=JsonSerializer.Deserialize<SpaceState>(File.ReadAllText(file));
        if (state?.Options?.Keys == null || state.Options.Bar == null || state.Options.Rules == null ||
            state.Assignments == null || state.Parked == null || state.Collections == null ||
            state.Collections.Values.Any(c=>c?.Spaces is not {Count: >0} || !c.Spaces.Any(s=>s.Id==c.Active)))
            throw new InvalidDataException("Invalid workspace settings. Your windows remain available through the taskbar.");
        return state;
    }

    private string? last;
    public void Write(SpaceState state)
    {
        var json=JsonSerializer.Serialize(state);
        if (json == last) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file+".tmp",json);
        File.Move(file+".tmp",file,true);
        last=json;
    }
}

internal sealed class SpaceEngine(IWindowPlatform platform, SpaceState state, Action persist, Action<SpaceNotice> notify)
{
    private Dictionary<string,AppWindow> windows = new();
    private Dictionary<string,DisplayInfo> displays = new();
    private Dictionary<string,Assignment> Assignments => state.Assignments;
    private HashSet<string> Parked => state.Parked;
    private ModuleOptions Options => state.Options;
    private Collection Group(string display) => state.Collections[display];
    private static SpaceInfo NewSpace(string name) => new(Guid.NewGuid().ToString("N"),name);
    private static string Clean(string name) => string.IsNullOrWhiteSpace(name) ? "Workspace" : name.Trim()[..Math.Min(60,name.Trim().Length)];

    public IReadOnlyList<MonitorView> Views => displays.Values.Select(d =>
    {
        var group=Group(d.Id);
        var cards=windows.Values.Where(w=>Assignments.TryGetValue(w.Key,out var a) && a.Display==d.Id)
            .Select(w=>new WindowCard(w,Assignments[w.Key].Space,Assignments[w.Key].Pinned)).ToArray();
        return new MonitorView(d,group.Spaces.ToArray(),group.Active,cards);
    }).ToArray();

    private void AddDisplay(DisplayInfo display)
    {
        if (state.Collections.ContainsKey(display.Id)) return;
        string[] names = state.Collections.Count switch
        {
            0 => ["Reference","Communication"],
            1 => ["Development","Testing","Utilities"],
            _ => ["Workspace 1","Workspace 2"]
        };
        var spaces=names.Select(NewSpace).ToList();
        state.Collections.Add(display.Id,new(){Spaces=spaces,Active=spaces[0].Id,Area=display.WorkArea});
    }

    public void Scan()
    {
        var next=platform.Displays();
        if (next.Count==0) return;
        var previous=windows;
        displays=next.OrderByDescending(d=>d.Primary).ToDictionary(d=>d.Id);
        foreach (var display in displays.Values) AddDisplay(display);
        windows=platform.Windows().ToDictionary(w=>w.Key);
        // Keep unavailable entries until their process ends. A native desktop switch or
        // temporary cloak can remove an otherwise live window from enumeration.
        foreach (var key in Assignments.Keys.Except(windows.Keys).ToArray())
        {
            if (platform.Exists(key)) continue;
            Parked.Remove(key);
            Assignments.Remove(key);
        }
        foreach (var w in windows.Values.ToList())
        {
            if (!displays.ContainsKey(w.DisplayId)) continue;
            if (!Assignments.TryGetValue(w.Key,out var a))
            {
                a=new(){Display=w.DisplayId, Space=Group(w.DisplayId).Active, Bounds=w.Bounds};
                Assignments[w.Key]=a;
                var rule=Options.Rules.FirstOrDefault(r=>Matches(r,w) && Valid(r.DisplayId,r.SpaceId));
                if (rule!=null) Assign(w,rule.DisplayId,rule.SpaceId);
                continue;
            }
            if (!platform.MinimizePending(w) && !w.Minimized) Parked.Remove(w.Key);
            if (!displays.TryGetValue(a.Display,out var screen))
            {
                a.Away=true;
                Release(w);
                continue;
            }
            if (a.Away || Group(a.Display).Area!=screen.WorkArea)
            {
                var bounds=Scale(a.Bounds,Group(a.Display).Area,screen.WorkArea);
                if (!platform.Move(w,screen,bounds)) { a.Away=true; continue; }
                windows[w.Key]=w with {DisplayId=a.Display,Bounds=bounds};
                a.Bounds=bounds;
                a.Away=false;
                Reconcile(windows[w.Key]);
            }
            else if (!w.Minimized && w.DisplayId!=a.Display && !Parked.Contains(w.Key))
            {
                a.Display=w.DisplayId;
                a.Space=Group(a.Display).Active;
                a.Bounds=w.Bounds;
            }
            else if (!w.Minimized && !Parked.Contains(w.Key)) a.Bounds=w.Bounds;
            if (!Valid(a.Display,a.Space)) a.Space=Group(a.Display).Active;
            if (!previous.ContainsKey(w.Key)) Reconcile(windows[w.Key]);
            if (Parked.Contains(w.Key) && (a.Pinned || a.Space==Group(a.Display).Active))
                Release(windows[w.Key]);
        }
        foreach (var display in next) Group(display.Id).Area=display.WorkArea;
        persist();
    }

    private bool Valid(string display,string space) =>
        displays.ContainsKey(display) && Group(display).Spaces.Any(s=>s.Id==space);

    internal static bool Matches(AppRule r,AppWindow w)
    {
        static bool Match(string? filter,string value) => string.IsNullOrWhiteSpace(filter) ||
            string.Equals(filter.Trim(),value,StringComparison.OrdinalIgnoreCase);
        return new[]{r.Path,r.Identity,r.ClassName,r.TitleContains}.Any(v=>!string.IsNullOrWhiteSpace(v)) &&
            Match(r.Path,w.Path) && Match(r.Identity,w.Identity) && Match(r.ClassName,w.ClassName) &&
            (string.IsNullOrWhiteSpace(r.TitleContains) || w.Title.Contains(r.TitleContains.Trim(),StringComparison.OrdinalIgnoreCase));
    }

    internal static Rectangle Scale(Rectangle bounds,Rectangle from,Rectangle to)
    {
        if (from.Width<=0 || from.Height<=0) from=to;
        double x=(double)to.Width/from.Width,y=(double)to.Height/from.Height;
        int width=Math.Clamp((int)Math.Round(bounds.Width*x),Math.Min(120,to.Width),to.Width);
        int height=Math.Clamp((int)Math.Round(bounds.Height*y),Math.Min(80,to.Height),to.Height);
        return new(Math.Clamp(to.X+(int)Math.Round((bounds.X-from.X)*x),to.X,to.Right-width),
            Math.Clamp(to.Y+(int)Math.Round((bounds.Y-from.Y)*y),to.Y,to.Bottom-height),width,height);
    }

    private void Reconcile(AppWindow w)
    {
        var a=Assignments[w.Key];
        if (a.Away || a.Pinned || a.Space==Group(a.Display).Active) { Release(w); return; }
        if (w.Minimized || Parked.Contains(w.Key)) return;
        Parked.Add(w.Key);
        try { persist(); }
        catch { Parked.Remove(w.Key); throw; }
        if (!platform.Minimize(w)) { Parked.Remove(w.Key); return; }
        windows[w.Key]=w with {Minimized=true};
    }

    private void Release(AppWindow w)
    {
        if (!Parked.Contains(w.Key)) return;
        if (!platform.Restore(w)) return;
        Parked.Remove(w.Key);
        windows[w.Key]=w with {Minimized=false};
    }

    public void RestoreAll()
    {
        var current=platform.Windows();
        var visible=current.Select(w=>w.Key).ToHashSet();
        Parked.RemoveWhere(key=>!visible.Contains(key) && !platform.Exists(key));
        foreach (var w in current)
            if (Parked.Contains(w.Key)) Release(w);
        persist();
    }

    public void RememberFocus(long handle)
    {
        var w=Find(handle);
        if (w==null || w.Minimized || !Assignments.TryGetValue(w.Key,out var a) || a.Away) return;
        var group=Group(a.Display);
        if (a.Pinned || group.Active==a.Space) group.LastFocus[group.Active]=w.Key;
    }

    public void Foreground(long handle)
    {
        var w=windows.Values.FirstOrDefault(x=>x.Handle==handle);
        if (w==null || !Assignments.TryGetValue(w.Key,out var a) || a.Away || !displays.ContainsKey(a.Display)) return;
        var group=Group(a.Display);
        if (!a.Pinned && group.Active!=a.Space)
        {
            if (w.Minimized) return;
            if (Options.FollowActivation) Switch(a.Display,a.Space,false);
            else { a.Space=group.Active; persist(); }
        }
        group.LastFocus[group.Active]=w.Key;
    }

    public bool Activate(AppWindow selection)
    {
        if (!windows.TryGetValue(selection.Key,out var window) ||
            !Assignments.TryGetValue(selection.Key,out var assignment) || assignment.Away ||
            !Valid(assignment.Display,assignment.Space)) return false;
        var group=Group(assignment.Display);
        if (!assignment.Pinned && group.Active!=assignment.Space)
            Switch(assignment.Display,assignment.Space,false);
        window=windows[selection.Key];
        // Only a direct card click may unminimize a window the user minimized.
        if (window.Minimized)
        {
            if (!platform.Restore(window)) return false;
            Parked.Remove(window.Key);
            windows[window.Key]=window=window with {Minimized=false};
        }
        if (!platform.Focus(window)) return false;
        group.LastFocus[group.Active]=window.Key;
        persist();
        return true;
    }

    public void Switch(string display,string space,bool focus=true)
    {
        if (!Valid(display,space)) return;
        var group=Group(display);
        RememberFocus(platform.Foreground);
        group.Active=space;
        var local=windows.Values.Where(w=>Assignments.TryGetValue(w.Key,out var a) && a.Display==display && !a.Away).ToArray();
        foreach (var w in local.OrderBy(w=>Assignments[w.Key].Space==space)) Reconcile(w);
        if (focus)
        {
            var candidates=local.Select(w=>windows[w.Key]).Where(w=>!w.Minimized &&
                (Assignments[w.Key].Space==space || Assignments[w.Key].Pinned)).ToArray();
            var last=group.LastFocus.GetValueOrDefault(space);
            foreach (var target in candidates.Where(w=>w.Key==last || !Assignments[w.Key].Pinned)
                         .OrderByDescending(w=>w.Key==last))
                if (platform.Focus(target)) break;
        }
        persist();
        if (Options.Overlay)
        {
            int index=group.Spaces.FindIndex(s=>s.Id==space);
            notify(new(displays[display],group.Spaces[index].Name,index+1,group.Spaces.Count,Math.Clamp(Options.OverlayMs,200,5000)));
        }
    }

    private string Neighbor(Collection group,string current,int delta)
    {
        int n=group.Spaces.Count;
        int index=group.Spaces.FindIndex(s=>s.Id==current)+delta;
        return group.Spaces[Options.Cycle ? (index%n+n)%n : Math.Clamp(index,0,n-1)].Id;
    }

    public void Step(string display,int delta)
    {
        var group=Group(display);
        var next=Neighbor(group,group.Active,delta);
        if (next!=group.Active) Switch(display,next);
    }

    public void Create(string display,string name)
    {
        var group=Group(display);
        var space=NewSpace(string.IsNullOrWhiteSpace(name) ? $"Workspace {group.Spaces.Count+1}" : Clean(name));
        group.Spaces.Add(space);
        Switch(display,space.Id);
    }

    public void Rename(string display,string space,string name)
    {
        var list=Group(display).Spaces;
        int i=list.FindIndex(s=>s.Id==space);
        if (i>=0) list[i]=new(space,Clean(name));
        persist();
    }

    public void Reorder(string display,string space,int delta)
    {
        var list=Group(display).Spaces;
        int i=list.FindIndex(s=>s.Id==space);
        if (i<0) return;
        int j=Math.Clamp(i+delta,0,list.Count-1);
        var entry=list[i];
        list.RemoveAt(i);
        list.Insert(j,entry);
        persist();
    }

    public void Close(string display,string space)
    {
        var group=Group(display);
        if (group.Spaces.Count<2 || !Valid(display,space)) return;
        int index=group.Spaces.FindIndex(s=>s.Id==space);
        group.Spaces.RemoveAt(index);
        if (group.Active==space) group.Active=group.Spaces[Math.Max(0,index-1)].Id;
        foreach (var a in Assignments.Values.Where(a=>a.Display==display && a.Space==space)) a.Space=group.Active;
        foreach (var rule in Options.Rules.Where(r=>r.DisplayId==display && r.SpaceId==space)) rule.SpaceId=group.Active;
        group.LastFocus.Remove(space);
        Switch(display,group.Active);
    }

    public bool Current(AppWindow w) => windows.ContainsKey(w.Key);
    private AppWindow? Find(long handle)=>windows.Values.FirstOrDefault(w=>w.Handle==handle);
    public void Move(long handle,string display,string space)
    {
        if (Find(handle) is { } w && Valid(display,space)) Assign(w,display,space);
        persist();
    }

    private void Assign(AppWindow w,string display,string space)
    {
        var a=Assignments[w.Key];
        if (display!=w.DisplayId)
        {
            var target=displays[display];
            var bounds=Scale(w.Bounds,displays[w.DisplayId].WorkArea,target.WorkArea);
            if (!platform.Move(w,target,bounds)) return;
            windows[w.Key]=w=w with {DisplayId=display,Bounds=bounds};
        }
        a.Display=display;
        a.Space=space;
        a.Bounds=w.Bounds;
        a.Away=false;
        Reconcile(w);
    }

    public void MoveActive(int delta)
    {
        if (Find(platform.Foreground) is not { } w || !Assignments.TryGetValue(w.Key,out var a) || a.Away) return;
        Move(w.Handle,a.Display,Neighbor(Group(a.Display),a.Space,delta));
    }

    public void Pin(long handle,bool pinned)
    {
        if (Find(handle) is not { } w || !Assignments.TryGetValue(w.Key,out var a)) return;
        a.Pinned=pinned;
        Reconcile(w);
        persist();
    }
}
