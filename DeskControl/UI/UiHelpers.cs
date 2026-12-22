using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace DeskControl.UI;

internal static class UiHelpers
{
    public static Preference GetPreference(Settings config, string id)
    {
        return config.Devices.TryGetValue(id, out var pref) ? pref : new Preference();
    }

    public static Preference GetOrCreatePreference(Settings config, string id)
    {
        if (!config.Devices.TryGetValue(id, out var pref))
        {
            pref = new Preference();
            config.Devices[id] = pref;
        }
        return pref;
    }

    public static bool IsHidden(Settings config, string id) =>
        config.Devices.TryGetValue(id, out var pref) && pref.Hidden;

    public static bool IsPinned(Settings config, string id) =>
        config.Devices.TryGetValue(id, out var pref) && pref.Pinned;

    public static IReadOnlyList<Endpoint> OrderedEndpoints(IDesk desk, bool input)
    {
        var config = desk.Config;
        return desk.Audio
            .Where(e => e.Input == input && !IsHidden(config, e.Id))
            .OrderByDescending(e => IsPinned(config, e.Id))
            .ThenByDescending(e => e.Default)
            .ThenByDescending(e => e.Available)
            .ThenBy(e => desk.Name(e.Id, e.Name), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<Peripheral> OrderedPeripherals(IDesk desk)
    {
        var config = desk.Config;
        return desk.Devices
            .Where(d => !IsHidden(config, d.Id))
            .OrderByDescending(d => IsPinned(config, d.Id))
            .ThenByDescending(d => d.Connected)
            .ThenBy(d => desk.Name(d.Id, d.Name), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static bool IsBluetoothDevice(Peripheral device)
    {
        return device.Connection.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
            || device.Category.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase);
    }

    public static Camera? ResolvePreferredCamera(IDesk desk)
    {
        var visible = desk.Cameras.Where(c => !IsHidden(desk.Config, c.Id)).ToList();
        if (visible.Count == 0)
            visible = desk.Cameras.ToList();
        if (visible.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(desk.Config.CameraId))
        {
            var explicitCam = visible.FirstOrDefault(c => string.Equals(c.Id, desk.Config.CameraId, StringComparison.OrdinalIgnoreCase));
            if (explicitCam is not null)
                return explicitCam;
        }

        if (desk.Config.PreferExternal)
        {
            var ext = visible.FirstOrDefault(c => c.External);
            if (ext is not null)
                return ext;
        }

        return visible[0];
    }

    public static bool IsProfileActive(IDesk desk, Profile profile)
    {
        bool hasAnyTarget = false;

        if (!string.IsNullOrWhiteSpace(profile.OutputId))
        {
            hasAnyTarget = true;
            var activeOut = desk.Audio.FirstOrDefault(e => !e.Input && e.Default);
            if (activeOut is null || !string.Equals(activeOut.Id, profile.OutputId, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (!string.IsNullOrWhiteSpace(profile.InputId))
        {
            hasAnyTarget = true;
            var activeIn = desk.Audio.FirstOrDefault(e => e.Input && e.Default);
            if (activeIn is null || !string.Equals(activeIn.Id, profile.InputId, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (!string.IsNullOrWhiteSpace(profile.CameraId))
        {
            hasAnyTarget = true;
            if (!string.Equals(desk.Config.CameraId, profile.CameraId, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return hasAnyTarget;
    }

    public static void OpenWindowsSettings(string uri, Action<string>? notify = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            notify?.Invoke($"Unable to open Windows Settings ({uri}): {ex.Message}");
        }
    }

    public static string FormatBatteryText(Peripheral device, int lowThreshold, out bool isLow, out bool isUnavailable)
    {
        if (!device.Battery.HasValue)
        {
            isLow = false;
            isUnavailable = true;
            return "Battery unavailable";
        }

        isUnavailable = false;
        int pct = Math.Clamp(device.Battery.Value, 0, 100);
        isLow = pct <= lowThreshold && device.Charging != true;
        return device.Charging == true ? $"{pct}% Charging" : $"{pct}%";
    }

    public static Geometry ParseGeometry(string data)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    public static class Icons
    {
        public static readonly Geometry Speaker = ParseGeometry("M 3 9 L 7 9 L 12 4.5 L 12 19.5 L 7 15 L 3 15 Z M 15.5 8.5 C 17 10 17 14 15.5 15.5 M 18 6 C 21 9 21 15 18 18");
        public static readonly Geometry SpeakerMuted = ParseGeometry("M 3 9 L 7 9 L 12 4.5 L 12 19.5 L 7 15 L 3 15 Z M 15.5 9.5 L 20.5 14.5 M 20.5 9.5 L 15.5 14.5");
        public static readonly Geometry Mic = ParseGeometry("M 12 3 A 3 3 0 0 0 9 6 L 9 12 A 3 3 0 0 0 15 12 L 15 6 A 3 3 0 0 0 12 3 Z M 6 11 A 6 6 0 0 0 18 11 M 12 17 L 12 21 M 9 21 L 15 21");
        public static readonly Geometry MicMuted = ParseGeometry("M 12 3 A 3 3 0 0 0 9 6 L 9 12 M 15 11 L 15 6 A 3 3 0 0 0 12 3 M 6 11 A 6 6 0 0 0 16.5 15 M 12 17 L 12 21 M 9 21 L 15 21 M 4 4 L 20 20");
        public static readonly Geometry Camera = ParseGeometry("M 3 7.5 A 2 2 0 0 1 5 5.5 L 14 5.5 A 2 2 0 0 1 16 7.5 L 16 16.5 A 2 2 0 0 1 14 18.5 L 5 18.5 A 2 2 0 0 1 3 16.5 Z M 16 10 L 21 7 L 21 17 L 16 14 Z");
        public static readonly Geometry Bluetooth = ParseGeometry("M 7 7 L 16.5 16.5 L 12 21 L 12 3 L 16.5 7.5 L 7 17");
        public static readonly Geometry UsbDevice = ParseGeometry("M 12 3 L 12 17 M 9 6 L 12 3 L 15 6 M 7 11 L 7 13.5 L 12 15.5 M 17 9.5 L 17 13 L 12 15.5 M 10 20 A 2 2 0 1 0 14 20 A 2 2 0 1 0 10 20");
        public static readonly Geometry Refresh = ParseGeometry("M 19.5 8 A 8 8 0 1 0 20 13 M 20 4 L 20 8.5 L 15.5 8.5");
        public static readonly Geometry Settings = ParseGeometry("M 12 8.5 A 3.5 3.5 0 1 0 12 15.5 A 3.5 3.5 0 1 0 12 8.5 Z M 12 2.5 L 13.4 4.8 L 16 4.2 L 16.4 6.8 L 19 7.8 L 18.1 10.3 L 20.2 12 L 18.1 13.7 L 19 16.2 L 16.4 17.2 L 16 19.8 L 13.4 19.2 L 12 21.5 L 10.6 19.2 L 8 19.8 L 7.6 17.2 L 5 16.2 L 5.9 13.7 L 3.8 12 L 5.9 10.3 L 5 7.8 L 7.6 6.8 L 8 4.2 L 10.6 4.8 Z");
        public static readonly Geometry Pin = ParseGeometry("M 9 4 L 15 4 L 14 10 L 17 13 L 17 14.5 L 12.6 14.5 L 12.6 20 L 11.4 20 L 11.4 14.5 L 7 14.5 L 7 13 L 10 10 Z");
        public static readonly Geometry ChevronDown = ParseGeometry("M 6 9 L 12 15 L 18 9");
        public static readonly Geometry ChevronUp = ParseGeometry("M 6 15 L 12 9 L 18 15");
        public static readonly Geometry PopOut = ParseGeometry("M 14 4 L 20 4 L 20 10 M 11 13 L 20 4 M 19 13 L 19 19 L 5 19 L 5 5 L 11 5");
        public static readonly Geometry Mirror = ParseGeometry("M 12 3 L 12 21 M 9 7 L 4 12 L 9 17 Z M 15 7 L 20 12 L 15 17 Z");
        public static readonly Geometry Check = ParseGeometry("M 5 12.5 L 9.5 17 L 19 7.5");
    }
}
