# Exercise only windows created by this process. No desktop or shell changes.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SpaceProbe {
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex,string cls,string text,int style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int code);
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
 [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h,int flags);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect r);
 [StructLayout(LayoutKind.Sequential)] struct Rect {public int x,y,r,b;}
 public static string Bounds(IntPtr h){ Rect r;GetWindowRect(h,out r);return r.x+","+r.y+","+r.r+","+r.b;}
 public static IntPtr Make(int x,int y) {
  var h=CreateWindowExW(0,"STATIC","DeskSpaces disposable test window",0x00CF0000,x,y,340,220,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
  if(h==IntPtr.Zero) throw new Exception("CreateWindow failed");
  ShowWindow(h,4); return h;
 }
}
"@
$monitors = [Windows.Forms.Screen]::AllScreens
if ($monitors.Count -lt 2) {throw "Two monitors required"}
$windows=@()
try {
    foreach ($m in $monitors[0..1]) {
        $windows += [SpaceProbe]::Make(($m.WorkingArea.X+75),($m.WorkingArea.Y+75))
    }
    if ([SpaceProbe]::MonitorFromWindow($windows[0],2) -eq [SpaceProbe]::MonitorFromWindow($windows[1],2)) {throw 'Expected separate monitors'}
    foreach ($index in 0,1) {
        $target=$windows[$index]
        $other=$windows[1-$index]
        $control=[SpaceProbe]::Bounds($other)
        foreach ($max in $false,$true) {
            if ($max) { [void][SpaceProbe]::ShowWindow($target,3) }
            $start=[SpaceProbe]::Bounds($target)
            [void][SpaceProbe]::ShowWindow($target,7)
            if (![SpaceProbe]::IsIconic($target) -or [SpaceProbe]::IsIconic($other) -or $control -ne [SpaceProbe]::Bounds($other)){ throw "Isolation failed" }
            [void][SpaceProbe]::ShowWindow($target,9)
            if ([SpaceProbe]::IsIconic($target) -or [SpaceProbe]::IsZoomed($target) -ne $max -or $start -ne [SpaceProbe]::Bounds($target) -or $control -ne [SpaceProbe]::Bounds($other)){ throw "Restore failed on $index maximized=$max" }
            Write-Output "Display $index maximized=$max restored $start. Other window unchanged."
        }
    }
} finally { foreach ($h in $windows) { [void][SpaceProbe]::DestroyWindow($h) } }
