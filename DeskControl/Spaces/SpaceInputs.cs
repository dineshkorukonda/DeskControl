using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace DeskControl;

internal sealed class SpaceInputs : IDisposable
{
    internal const string Previous="Previous workspace", Next="Next workspace", Add="Create workspace",
        Close="Close workspace", Overview="Workspace overview", Back="Move window left",
        Forward="Move window right", Recover="Restore all windows", Jump="Workspace ";
    internal static Dictionary<string,string> Defaults()
    {
        Dictionary<string,string> keys=new()
        {
            [Previous]="Ctrl+Alt+Left", [Next]="Ctrl+Alt+Right", [Add]="Ctrl+Alt+D",
            [Close]="Ctrl+Alt+F4", [Overview]="Ctrl+Alt+Space", [Back]="Ctrl+Alt+Shift+Left",
            [Forward]="Ctrl+Alt+Shift+Right", [Recover]="Ctrl+Alt+Shift+R"
        };
        for(int i=1;i<=9;i++) keys.Add(Jump+i,"Ctrl+Alt+"+i);
        return keys;
    }

    private readonly HwndSource source=new(new HwndSourceParameters("DeskSpaces.Commands"){ParentWindow=-3});
    private readonly Dictionary<int,string> registered=[];
    private readonly Action<string,System.Drawing.Point> dispatch;
    private readonly MouseProc callback;
    private nint hook;
    private bool keep;
    private bool disposed;

    public SpaceInputs(Action<string,System.Drawing.Point> dispatch)
    {
        this.dispatch=dispatch;
        callback=Mouse;
        source.AddHook(Receive);
    }

    internal static (uint Mods,uint Key) Parse(string chord)
    {
        var parts=chord.Split('+',StringSplitOptions.TrimEntries);
        uint mods=0;
        foreach(var part in parts[..^1])
            mods|=part.ToLowerInvariant() switch
            {
                "ctrl" or "control"=>2u,"alt"=>1u,"shift"=>4u,
                "win" or "windows"=>throw new FormatException("Windows shortcuts are reserved."),
                _=>throw new FormatException("Unknown modifier.")
            };
        if ((mods & 3)==0) throw new FormatException("Use Ctrl or Alt.");
        var key=(Key)new KeyConverter().ConvertFromInvariantString(parts[^1])!;
        int vk=KeyInterop.VirtualKeyFromKey(key);
        if (vk is 0 or 0x5B or 0x5C or >=0xA0 and <=0xA5) throw new FormatException("Invalid key.");
        return (mods,(uint)vk);
    }

    public string Apply(ModuleOptions options)
    {
        Clear();
        List<string> errors=[];
        var defaults=Defaults();
        foreach(var action in defaults.Keys.OrderByDescending(x=>x==Recover))
        {
            string? chord=options.Keys.GetValueOrDefault(action);
            if (string.IsNullOrWhiteSpace(chord)) continue;
            try
            {
                var (mods,key)=Parse(chord);
                int id=registered.Count+1;
                if(!RegisterHotKey(source.Handle,id,mods|0x4000,key))
                    errors.Add($"{action} ({chord}) already in use");
                else registered.Add(id,action);
            }
            catch(Exception e) { errors.Add($"{action} ({chord}) {e.Message}"); }
        }
        if(options.NativeMouse)
        {
            keep=options.KeepMouseNavigation;
            hook=SetWindowsHookExW(14,callback,GetModuleHandleW(null),0);
            if(hook==0) errors.Add("Side buttons unavailable. Use X-Mouse shortcuts.");
        }
        return string.Join(" · ",errors);
    }

    private nint Receive(nint hwnd,int message,nint w,nint l,ref bool handled)
    {
        if(message==0x312 && registered.TryGetValue((int)w,out var action))
        {
            handled=true;
            int position=GetMessagePos();
            Queue(action,new((short)position,(short)(position>>16)));
        }
        return 0;
    }

    private void Queue(string action,System.Drawing.Point point)=>source.Dispatcher.InvokeAsync(()=>{if(!disposed) dispatch(action,point);});

    private nint Mouse(int code,nint message,nint data)
    {
        if(code>=0 && (message==0x20B || message==0x20C) && (Marshal.ReadInt32(data,12)&1)==0)
        {
            int side=(int)((uint)Marshal.ReadInt32(data,8)>>16);
            if(side is 1 or 2)
            {
                if(message==0x20B) Queue(side==1?Previous:Next,new(Marshal.ReadInt32(data),Marshal.ReadInt32(data,4)));
                if(!keep) return 1;
            }
        }
        return CallNextHookEx(0,code,message,data);
    }

    private void Clear()
    {
        if(hook!=0) { UnhookWindowsHookEx(hook); hook=0; }
        foreach(int id in registered.Keys) UnregisterHotKey(source.Handle,id);
        registered.Clear();
    }
    public void Dispose()
    {
        disposed=true;
        Clear();
        source.RemoveHook(Receive);
        source.Dispose();
    }

    private delegate nint MouseProc(int code,nint message,nint data);
    [DllImport("user32.dll")] private static extern int GetMessagePos();
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd,int id);
    [DllImport("user32.dll")] private static extern nint SetWindowsHookExW(int type,MouseProc callback,nint module,uint thread);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook,int code,nint message,nint data);
}
