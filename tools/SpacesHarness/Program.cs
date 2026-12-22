using DeskControl;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

// A separate controller is deliberately killed while the host's test windows
// remain alive. The adapter is restricted to that host's PID and window handles.
internal static class Harness
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length>0)
        {
            try { return Child(args); }
            catch(Exception e) { File.WriteAllText(args[4]+".error",e.ToString()); return 2; }
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var screens=Screen.AllScreens;
        if(screens.Length<2) throw new InvalidOperationException("Connect two displays first.");
        using var a=Make(screens[0],"Workspace probe A");
        using var b=Make(screens[1],"Workspace probe B");
        using var c=Make(screens[0],"Workspace probe C");
        c.WindowState=FormWindowState.Minimized;
        b.WindowState=FormWindowState.Maximized;
        var ready=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
        foreach(var arg in new[]{Environment.ProcessId.ToString(),a.Handle.ToString(),b.Handle.ToString(),c.Handle.ToString(),ready})
            start.ArgumentList.Add(arg);
        var loop=Stopwatch.StartNew();
        using var worker=Process.Start(start)!;
        while(!File.Exists(ready) && !worker.HasExited && loop.Elapsed.TotalSeconds<60)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        if(!worker.HasExited) worker.Kill();
        worker.WaitForExit();
        if(!File.Exists(ready)) throw new InvalidOperationException(File.Exists(ready+".error") ?
            File.ReadAllText(ready+".error") : "Child probe failed with exit code " + worker.ExitCode);
        if(a.WindowState!=FormWindowState.Minimized) throw new InvalidOperationException("Journal test did not park A.");
        start.ArgumentList.Add("recover");
        using var recovery=Process.Start(start)!;
        loop.Restart();
        while(!recovery.HasExited && loop.Elapsed.TotalSeconds<30)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        if(!recovery.HasExited){recovery.Kill(); throw new TimeoutException();}
        if(recovery.ExitCode!=0 || a.WindowState!=FormWindowState.Normal ||
            b.WindowState!=FormWindowState.Maximized || c.WindowState!=FormWindowState.Minimized)
            throw new InvalidOperationException("Recovery mismatch.");
        File.Delete(ready);
        File.Delete(ready+".json");
        Console.WriteLine("PASS independent displays, 12 rapid switches, move, maximized and user-minimized state, forced termination, restart recovery");
        return 0;
    }

    private static Form Make(Screen screen,string title)
    {
        var f=new Form{Text=title,StartPosition=FormStartPosition.Manual,
            Bounds=new Rectangle(screen.WorkingArea.X+70,screen.WorkingArea.Y+70,360,240)};
        f.Show();
        return f;
    }

    private static int Child(string[] args)
    {
        long a=long.Parse(args[1]), b=long.Parse(args[2]), c=long.Parse(args[3]);
        using var native=new Restricted(int.Parse(args[0]),[a,b,c]);
        var file=new SpaceStore(args[4]+".json");
        var state=file.Read();
        var engine=new SpaceEngine(native,state,()=>file.Write(state),_=>{});
        if(args.Length==6)
        {
            engine.RestoreAll();
            return state.Parked.Count==0 ? 0 : 1;
        }
        AppWindow Read(long handle)=>native.Windows().Single(w=>w.Handle==handle);
        void Check(bool test,string name){if(!test) throw new InvalidOperationException(name);}
        engine.Scan();
        var first=Read(a);
        var second=Read(b);
        Check(first.DisplayId!=second.DisplayId && second.Maximized && Read(c).Minimized,"fixture");
        Console.WriteLine($"Testing {native.Displays().Count} monitors using isolated windows.");
        for(int i=0;i<12;i++)
        {
            engine.Scan();
            engine.Step(first.DisplayId,i%2==0?1:-1);
            Check(Read(a).Minimized==(i%2==0),"rapid "+i);
            Check(Read(b).Maximized && !Read(b).Minimized && Read(b).Bounds==second.Bounds,"other monitor");
            Check(Read(c).Minimized,"intentional minimize");
        }
        Check(Read(a).Bounds==first.Bounds,"bounds");
        engine.Step(second.DisplayId,1);
        Check(Read(b).Minimized && !Read(a).Minimized,"switch B");
        engine.Step(second.DisplayId,-1);
        Check(Read(b).Maximized && !Read(b).Minimized,"maximize");
        string Space(string id)=>engine.Views.Single(m=>m.Display.Id==id).ActiveId;
        engine.Move(a,second.DisplayId,Space(second.DisplayId));
        Check(Read(a).DisplayId==second.DisplayId,"move to B");
        engine.Move(a,first.DisplayId,Space(first.DisplayId));
        Check(Read(a).DisplayId==first.DisplayId,"move to A");
        engine.Create(first.DisplayId,"Crash test");
        Check(Read(a).Minimized,"park for recovery");
        File.WriteAllText(args[4],"ready");
        Thread.Sleep(Timeout.Infinite);
        return 1;
    }

    private sealed class Restricted(int pid,long[] allowed) : IWindowPlatform
    {
        private readonly WindowPlatform native=new();
        public event Action? WindowsChanged {add{} remove{}}
        public event Action<long>? ForegroundChanged {add{} remove{}}
        public event Action? DisplaysChanged {add{} remove{}}
        private bool Allowed(AppWindow w)=>w.Pid==pid && allowed.Contains(w.Handle) && w.Title.StartsWith("Workspace probe ");
        public IReadOnlyList<AppWindow> Windows()=>native.Windows().Where(Allowed).ToArray();
        public IReadOnlyList<DisplayInfo> Displays()=>native.Displays();
        public string CursorDisplay=>native.CursorDisplay;
        public long Foreground=>0;
        public bool Exists(string key)=>native.Exists(key);
        public bool Restore(AppWindow w)=>Allowed(w)&&native.Restore(w);
        public bool Minimize(AppWindow w)=>Allowed(w)&&native.Minimize(w);
        public bool Move(AppWindow w,DisplayInfo d,Rectangle r)=>Allowed(w)&&native.Move(w,d,r);
        public bool Focus(AppWindow w)=>false;
        public void Dispose()=>native.Dispose();
    }
}
