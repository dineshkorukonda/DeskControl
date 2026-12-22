using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Devices.Enumeration;

namespace DeskControl;

internal sealed class HidBattery
{
    private const string Interfaces = "System.Devices.InterfaceClassGuid:=\"{4D1E55B2-F16F-11CF-88CB-001111000030}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True";
    private const int Success = 0x00110000;
    private enum Report { Input = 0, Feature = 2 }
    private Task<int?>? _pending;

    internal async Task<int?> ReadAsync(DeviceNode[] nodes, CancellationToken token)
    {
        // A driver can block inside HidD_GetFeature. Keep at most one native operation in flight.
        if (_pending is { IsCompleted: false } || nodes[0].PhysicalId is not Guid container) return null;
        var interfaces = await Discovery.FindAsync(Interfaces, [DeviceNode.Container], DeviceInformationKind.DeviceInterface, token);
        var paths = interfaces.Where(i => container.Equals(i.Properties.GetValueOrDefault(DeviceNode.Container)))
            .Select(i => i.Id).ToArray();
        token.ThrowIfCancellationRequested();
        _pending = Task.Run(() => Read(paths, token), token);
        return await _pending.ConfigureAwait(false);
    }

    private static int? Read(string[] paths, CancellationToken token)
    {
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            // Metadata access only. Never subscribe to input or send output reports.
            using var file = CreateFileW(path, 0, 3, 0, 3, 0, 0);
            if (file.IsInvalid || !HidD_GetPreparsedData(file, out var descriptor)) continue;
            try
            {
                if (HidP_GetCaps(descriptor, out var caps) != Success) continue;
                var level = ReadReport(file, descriptor, Report.Feature, caps.FeatureValues, caps.FeatureBytes)
                    ?? ReadReport(file, descriptor, Report.Input, caps.InputValues, caps.InputBytes);
                if (level != null) return level;
            }
            finally { HidD_FreePreparsedData(descriptor); }
        }
        return null;
    }

    private static int? ReadReport(SafeFileHandle file, nint descriptor, Report type, ushort count, ushort size)
    {
        if (count == 0 || size == 0) return null;
        var values = new ValueCaps[count];
        if (HidP_GetValueCaps(type, values, ref count, descriptor) != Success) return null;
        foreach (var field in values.AsSpan(0, count))
        {
            // Generic Device Controls / Battery Strength, Battery System / Relative State of Charge.
            ushort usage = field.Page switch { 0x06 => 0x20, 0x85 => 0x64, _ => 0 };
            if (usage == 0 || field.First > usage || (field.IsRange == 0 ? field.First : field.Last) < usage) continue;
            if (field.Minimum != 0 || field.Maximum <= 0 || (field.Page == 0x85 && field.Maximum != 100)) continue;
            var report = new byte[size];
            report[0] = field.ReportId;
            var ok = type == Report.Feature ? HidD_GetFeature(file, report, size) : HidD_GetInputReport(file, report, size);
            if (!ok || HidP_GetUsageValue(type, field.Page, field.Collection, usage, out var raw, descriptor, report, size) != Success)
                continue;
            if (raw <= field.Maximum) return (int)Math.Round(raw * 100.0 / field.Maximum);
        }
        return null;
    }

    // Relevant fields from HIDP_CAPS and HIDP_VALUE_CAPS in hidpi.h, including the usage union.
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct Caps
    {
        [FieldOffset(4)] internal ushort InputBytes;
        [FieldOffset(8)] internal ushort FeatureBytes;
        [FieldOffset(48)] internal ushort InputValues;
        [FieldOffset(60)] internal ushort FeatureValues;
    }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct ValueCaps
    {
        [FieldOffset(0)] internal ushort Page;
        [FieldOffset(2)] internal byte ReportId;
        [FieldOffset(6)] internal ushort Collection;
        [FieldOffset(12)] internal byte IsRange;
        [FieldOffset(40)] internal int Minimum;
        [FieldOffset(44)] internal int Maximum;
        [FieldOffset(56)] internal ushort First;
        [FieldOffset(58)] internal ushort Last;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle file, out nint descriptor);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint descriptor);
    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint descriptor, out Caps caps);
    [DllImport("hid.dll")]
    private static extern int HidP_GetValueCaps(Report type, [Out] ValueCaps[] values, ref ushort count, nint descriptor);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle file, [In, Out] byte[] report, uint size);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetInputReport(SafeFileHandle file, [In, Out] byte[] report, uint size);
    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(Report type, ushort page, ushort collection, ushort usage,
        out uint value, nint descriptor, byte[] report, uint size);
}
