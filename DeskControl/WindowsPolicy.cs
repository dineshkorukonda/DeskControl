using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("Tests")]
namespace DeskControl;

internal interface IPolicy
{
    string? Current(bool input, Role role);
    void Set(string id, Role role);
}

internal static class Switching
{
    public static void Apply(IPolicy policy, string id, bool input) => ApplyRoutes(policy, (id,input));

    public static void ApplyPair(IPolicy policy, string output, string input) =>
        ApplyRoutes(policy, (output,false), (input,true));

    private static void ApplyRoutes(IPolicy policy, params (string Id, bool Input)[] targets)
    {
        var roles = targets.SelectMany(target => Enum.GetValues<Role>().Select(role =>
            (target.Id, target.Input, Role: role, Previous: policy.Current(target.Input, role)))).ToArray();
        var changed = new Stack<(Role Role, string? Previous)>();
        try
        {
            foreach (var route in roles)
            {
                if (route.Previous == route.Id) continue;
                policy.Set(route.Id, route.Role);
                changed.Push((route.Role, route.Previous));
            }
            if (roles.Any(r => policy.Current(r.Input, r.Role) != r.Id))
                throw new InvalidOperationException("Windows did not apply all audio roles.");
        }
        catch (Exception ex)
        {
            var restored = true;
            foreach (var (role,previous) in changed)
            {
                try
                {
                    if (previous != null) policy.Set(previous, role);
                    else restored = false;
                }
                catch { restored = false; }
            }
            throw new InvalidOperationException(restored
                ? "Windows could not switch this endpoint. Try Settings > System > Sound."
                : "Some audio roles changed. Check Windows Sound settings.", ex);
        }
    }
}

// Windows has no documented desktop setter for the system default endpoint.
// Keep the undocumented policy ABI here. Unused slots preserve vtable order.
internal sealed class WindowsPolicy(MMDeviceEnumerator enumerator) : IPolicy, IDisposable
{
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, Role role);
    }

    private IPolicyConfig? client;
    public string? Current(bool input, Role role)
    {
        try
        {
            using var device = enumerator.GetDefaultAudioEndpoint(input ? DataFlow.Capture : DataFlow.Render, role);
            return device.ID;
        }
        catch (COMException e) when ((uint)e.HResult == 0x80070490) { return null; }
    }

    public void Set(string id, Role role)
    {
        client ??= (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9"), true)!)!;
        Marshal.ThrowExceptionForHR(client.SetDefaultEndpoint(id, role));
    }

    public void Dispose()
    {
        if (client != null) Marshal.ReleaseComObject(client);
        client = null;
    }
}
