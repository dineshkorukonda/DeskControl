using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Windows.Management.Deployment;

namespace DeskControl;

// The unmodified portable application owns all Explorer interaction. Its settings
// watcher reads JSON beside its executable, separate from any Store installation.
internal sealed class PortableStyle : IDisposable
{
    internal const string Archive = "TranslucentTB-portable-x64.zip";
    private const string Digest = "7C0007CC1A1A1F6A3124FEE3551FC3653A301D3162AEBA78ED9ECF4CDD16AEA3";
    private readonly string archive = Path.Combine(AppContext.BaseDirectory, "DeskStyle", Archive);
    private readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeskControl", "DeskStyle", "2026.4");
    private Process? child;
    private SafeFileHandle? job;
    private string? last;

    private readonly Lazy<string?> dependencyCheck = new(CheckDependencies);
    public string? DependencyError => File.Exists(archive) ? dependencyCheck.Value : null;
    public bool Available => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) &&
        RuntimeInformation.ProcessArchitecture == Architecture.X64 && File.Exists(archive) && DependencyError == null;

    private static string? CheckDependencies()
    {
        try
        {
            var manager = new PackageManager();
            bool Found(string family, Version minimum) =>
                manager.FindPackagesForUser("", family + "_8wekyb3d8bbwe").Any(p =>
                {
                    var v = p.Id.Version;
                    return p.Id.Architecture == Windows.System.ProcessorArchitecture.X64 &&
                        new Version(v.Major, v.Minor, v.Build, v.Revision) >= minimum;
                });
            if (!Found("Microsoft.UI.Xaml.2.8", new(8, 2501, 31001, 0)))
                return "Install Microsoft.UI.Xaml.2.8 x64 and restart DeskControl.";
            if (!Found("Microsoft.VCLibs.140.00", new(14, 0, 33519, 0)))
                return "Install Microsoft.VCLibs.140.00 x64 and restart DeskControl.";
            return null;
        }
        catch (Exception ex) { return "Could not check taskbar dependencies. " + ex.Message; }
    }
    public bool Running => child is { HasExited: false };
    public bool Ready => Running && Tray(child!) != 0;

    internal static string Configuration(BarOptions options)
    {
        string accent = options.Effect switch
        {
            BarEffect.Transparent or BarEffect.Translucent => "clear",
            BarEffect.Solid => "opaque",
            BarEffect.Blur => "blur",
            _ => throw new ArgumentOutOfRangeException(nameof(options))
        };
        var tint = options.Effect == BarEffect.Transparent ? "#000000" : options.Tint;
        if (tint is not { Length: 7 } || tint[0] != '#' || !tint.Skip(1).All(Uri.IsHexDigit))
            throw new ArgumentException("Enter a six-digit tint such as #101010.");
        int alpha = options.Effect switch
        {
            BarEffect.Transparent => 0,
            BarEffect.Solid => 255,
            _ => (Math.Clamp(options.Opacity, 0, 100) * 255 + 50) / 100
        };
        return JsonSerializer.Serialize(new
        {
            desktop_appearance = new
            {
                accent,
                color = $"{tint}{alpha:X2}",
                show_line = false,
                show_peek = true,
                blur_radius = Math.Clamp(options.BlurRadius, 0, 90)
            },
            task_view_opened_appearance = new { enabled = false },
            hide_tray = true,
            disable_saving = true,
            copy_dlls = false
        });
    }

    public void Apply(BarOptions options)
    {
        var config = Configuration(options);
        if (Running && last == config) return;
        if (!Running)
        {
            Dispose();
            if (Mutex.TryOpenExisting("344635E9-9AE4-4E60-B128-D53E25AB70A7", out var existing) ||
                FindWindow("TrayWindow", "TranslucentTB") != 0)
            {
                existing?.Dispose();
                throw new InvalidOperationException("Exit the other TranslucentTB instance before enabling DeskStyle.");
            }
            using var input = File.OpenRead(archive);
            if (Convert.ToHexString(SHA256.HashData(input)) != Digest)
                throw new InvalidDataException("DeskStyle package verification failed. Reinstall DeskControl.");
            input.Position = 0;
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                // Explorer may still have the matching, versioned library open.
                var file = Path.Combine(folder, entry.FullName);
                if (File.Exists(file))
                {
                    using var original = entry.Open();
                    using var current = File.OpenRead(file);
                    if (SHA256.HashData(original).SequenceEqual(SHA256.HashData(current))) continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                entry.ExtractToFile(file, true);
            }
        }

        string path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path + ".tmp", config);
        File.Move(path + ".tmp", path, true);
        if (!Running)
        {
            job = CreateLifetimeJob();
            try
            {
                child = StartInJob(job, folder);
            }
            catch { Dispose(); throw; }
        }
        last = config;
    }

    private static nint Tray(Process process)
    {
        var window = FindWindow("TrayWindow", "TranslucentTB");
        return window != 0 && GetWindowThreadProcessId(window, out var owner) != 0 && owner == process.Id ? window : 0;
    }

    public void Dispose()
    {
        try
        {
            if (child is { HasExited: false } process)
            {
                var window = Tray(process);
                if (window == 0 && !process.WaitForExit(150)) window = Tray(process);
                if (window != 0 && PostMessage(window, 0x10, 0, 0)) process.WaitForExit(1200);
            }
        }
        finally
        {
            job?.Dispose();
            job = null;
            child?.Dispose();
            child = null;
            last = null;
        }
    }

    // Closing the last job handle also ends our child if DeskControl crashes.
    private static SafeFileHandle CreateLifetimeJob()
    {
        var handle = CreateJobObjectW(0, null);
        var limits = new ExtendedLimits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (!handle.IsInvalid && SetInformationJobObject(handle, 9, ref limits, Marshal.SizeOf<ExtendedLimits>()))
            return handle;
        handle.Dispose();
        throw new InvalidOperationException("Taskbar helper lifetime protection is unavailable.");
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION layout for the x64 portable release.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct ExtendedLimits { [FieldOffset(16)] public uint Flags; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(SafeFileHandle job, int info, ref ExtendedLimits limits, int length);
    // Assign the lifetime job during creation, before the child can run.
    private static Process StartInJob(SafeFileHandle handle, string directory)
    {
        nuint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size);
        var attributes = Marshal.AllocHGlobal(checked((int)size));
        bool initialized = false;
        try
        {
            initialized = InitializeProcThreadAttributeList(attributes, 1, 0, ref size);
            var jobHandle = handle.DangerousGetHandle();
            if (!initialized || !UpdateProcThreadAttribute(attributes, 0, 0x2000D, ref jobHandle, IntPtr.Size, 0, 0))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var startup = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), Attributes = attributes };
            if (!CreateProcessW(Path.Combine(directory, "TranslucentTB.exe"), 0, 0, 0, false,
                0x80000, 0, directory, ref startup, out var info))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            using var thread = new SafeFileHandle(info.Thread, true);
            using var process = new SafeFileHandle(info.Process, true);
            return Process.GetProcessById(info.Id);
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(attributes);
            GC.KeepAlive(handle);
        }
    }
    [StructLayout(LayoutKind.Explicit, Size = 112)]
    private struct StartupInfoEx { [FieldOffset(0)] public int Size; [FieldOffset(104)] public nint Attributes; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public nint Process, Thread; public int Id, ThreadId; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nuint size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(nint list, int flags, nint key, ref nint value, int size, nint oldValue, nint returned);
    [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateProcessW(string app, nint command, nint processSecurity, nint threadSecurity, bool inherit,
        int flags, nint environment, string directory, ref StartupInfoEx startup, out ProcessInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string cls, string title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, int message, nint w, nint l);
}
