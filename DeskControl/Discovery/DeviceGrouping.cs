using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Devices.Enumeration;

namespace DeskControl;

internal sealed record DeviceNode(DeviceInformation Info, bool Bluetooth = false, bool Le = false, bool Render = false)
{
    internal const string Container = "System.Devices.ContainerId";
    internal const string EndpointContainer = "System.Devices.Aep.ContainerId";
    internal const string Connected = "System.Devices.Aep.IsConnected";
    internal const string Paired = "System.Devices.Aep.IsPaired";
    internal const string Appearance = "System.Devices.Aep.Bluetooth.Le.Appearance";
    internal const string Major = "System.Devices.Aep.Bluetooth.Cod.Major";
    internal const string Minor = "System.Devices.Aep.Bluetooth.Cod.Minor";
    internal const string SetupClass = "{A45C254E-DF1C-4EFD-8020-67D146A850E0} 9";
    internal const string Service = "{A45C254E-DF1C-4EFD-8020-67D146A850E0} 6";
    internal const string Description = "{540B947E-8B40-45BC-A8A2-6A0B894CBDA2} 4";
    private static readonly Guid Computer = new("00000000-0000-0000-ffff-ffffffffffff");

    internal object? Value(string key) => Info.Properties.GetValueOrDefault(key);
    internal string Text(string key) => (Value(key) as string)?.Trim() ?? "";
    // These WinRT properties marshal values on every access. Cache them for this scan only.
    internal string Id { get; } = Info.Id;
    internal string Class { get; } = (Info.Properties.GetValueOrDefault(SetupClass) as string)?.Trim() ?? "";
    internal string Name => Info.Name.Trim();
    internal bool IsConnected => Value(Connected) is true;
    internal Guid? PhysicalId => Value(Bluetooth ? EndpointContainer : Container) is Guid id
        && id != Guid.Empty && id != Computer ? id : null;
    internal string Key => PhysicalId?.ToString("N") ?? Id.ToUpperInvariant();
    internal bool Bus(string bus) => Id.StartsWith(bus + "\\", StringComparison.OrdinalIgnoreCase);
}

internal sealed record DeviceGroup(Peripheral Device, DeviceNode[] Nodes);

internal static class DeviceGrouping
{
    internal static IEnumerable<DeviceGroup> Collect(List<DeviceNode> nodes)
    {
        var displays = nodes.Where(n => n.Class == "Monitor").Select(n => DisplayName(n.Name)).ToList();
        NetworkInterface[] adapters;
        try { adapters = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { adapters = []; }

        foreach (var group in nodes.GroupBy(n => n.Key))
        {
            var members = group.OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase).ToArray();
            var bt = members.Where(n => n.Bluetooth).OrderByDescending(n => n.IsConnected).ThenByDescending(n => n.Le).FirstOrDefault();
            var usb = members.Where(n => n.Bus("USB")).OrderBy(n => n.Id.Contains("&MI_")).FirstOrDefault();
            var camera = members.FirstOrDefault(n => (n.Class == "Camera" || (n.Class == "Image" && Contains(n.Name, "cam")))
                && (n.Bus("USB") || n.Bus("ACPI") || n.Bus("PCI")));
            var monitor = members.FirstOrDefault(n => n.Class == "Monitor");
            var render = members.FirstOrDefault(n => n.Render);
            var ethernet = members.FirstOrDefault(n => n.Class == "Net" && (n.Bus("PCI") || n.Bus("USB")) &&
                (Contains(n.Name, "Ethernet") || Contains(n.Text(DeviceNode.Description), "Ethernet") ||
                 adapters.Any(a => a.NetworkInterfaceType == NetworkInterfaceType.Ethernet && a.Description == n.Name)));
            var keyboard = members.FirstOrDefault(n => n.Class == "Keyboard" && (usb != null || n.Bus("ACPI")));
            var mouse = members.FirstOrDefault(n => n.Class == "Mouse" && usb != null);
            var hub = members.FirstOrDefault(n => n.Bus("USB") && n.Text(DeviceNode.Service).StartsWith("USBHUB", StringComparison.OrdinalIgnoreCase)
                && !n.Id.StartsWith(@"USB\ROOT_", StringComparison.OrdinalIgnoreCase));
            var product = usb?.Text(DeviceNode.Description) ?? "";
            var receiver = Contains(product, "receiver") || Contains(product, "2.4G") || Contains(product, "2.4 G");

            var primary = bt ?? camera ?? monitor ?? ethernet ?? hub ?? render ?? mouse ?? keyboard ?? (receiver ? usb : null);
            if (primary == null) continue;
            // Some graphics drivers give a display's audio endpoint its own container.
            if (primary == render && displays.Any(d => d.Length > 0 && render.Name.StartsWith(d + " (", StringComparison.OrdinalIgnoreCase)))
                continue;
            if (bt == null && members.Any(n => n.Bus("BTHENUM") || n.Bus("BTHLE") || n.Bus("BTHHFENUM"))) continue;

            var category = primary switch
            {
                { Bluetooth: true } => BluetoothCategory(bt!, members),
                _ when primary == camera => "Webcam",
                _ when primary == monitor => "Monitor",
                _ when primary == ethernet => "Ethernet",
                _ when primary == hub => "USB Hub",
                _ when primary == render => AudioCategory(render.Name),
                _ when mouse != null && !Contains(product, "keyboard") => "Mouse",
                _ when keyboard != null => "Keyboard",
                _ => "Receiver"
            };
            string name = primary == monitor ? DisplayName(primary.Name)
                : (bt == null && (primary == mouse || primary == keyboard || primary == hub || receiver || primary == render)
                    && product.Length > 0) ? product : primary.Name;
            var connection = bt != null ? (bt.Le ? "Bluetooth LE" : "Bluetooth")
                : receiver ? "USB receiver" : usb != null ? "USB"
                : primary.PhysicalId == null ? "Built-in" : monitor != null ? "Display" : "Wired";
            bool connected = bt?.IsConnected ?? true;
            if (ethernet != null && adapters.FirstOrDefault(a => a.Description == ethernet.Name) is { } adapter)
                connected = adapter.OperationalStatus == OperationalStatus.Up;
            var id = "device:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(group.Key)))[..32];
            yield return new DeviceGroup(new Peripheral(id, name.Length > 0 ? name : category, category,
                connection, connected, Hardware: Hardware(primary, usb, receiver, render != null), Updated: DateTime.UtcNow), members);
        }
    }

    private static string Hardware(DeviceNode primary, DeviceNode? usb, bool receiver, bool audio)
    {
        var details = new List<string>();
        if (primary.Bluetooth)
        {
            details.Add(primary.Value(DeviceNode.Paired) is true ? "Paired" : "Connected");
            if (primary.Value(DeviceNode.Appearance) is { } appearance) details.Add($"LE appearance {appearance}");
            else if (primary.Value(DeviceNode.Major) is { } major && primary.Value(DeviceNode.Minor) is { } minor)
                details.Add($"Device class {major}/{minor}");
        }
        else if (primary.Class == "Monitor")
        {
            if (primary.Bus("DISPLAY")) details.Add(primary.Id.Split('\\')[1]);
            if (audio) details.Add("Display audio");
        }
        if (usb != null && Regex.Match(usb.Id, @"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase) is { Success: true } match)
            details.Add(match.Value.Replace("&", " · "));
        if (receiver) details.Add("USB receiver present");
        if (primary.Text("System.Devices.DeviceManufacturer") is { Length: > 0 } maker && !maker.StartsWith('(') && maker != "Microsoft")
            details.Add(maker);
        if (details.Count == 0) details.Add(primary.Text(DeviceNode.Service) is { Length: > 0 } service ? service : primary.Class);
        return string.Join(" · ", details);
    }

    private static string BluetoothCategory(DeviceNode endpoint, DeviceNode[] members)
    {
        var appearance = Convert.ToInt32(endpoint.Value(DeviceNode.Appearance));
        var major = Convert.ToInt32(endpoint.Value(DeviceNode.Major));
        var minor = Convert.ToInt32(endpoint.Value(DeviceNode.Minor));
        if (appearance == 962 || (major == 5 && (minor & 32) != 0) || members.Any(n => n.Class == "Mouse")) return "Mouse";
        if (appearance == 961 || (major == 5 && (minor & 16) != 0) || members.Any(n => n.Class == "Keyboard")) return "Keyboard";
        if (major == 4 && minor == 5) return "Speakers";
        if (major == 4 && minor is 1 or 2 or 6) return "Headphones";
        if (members.FirstOrDefault(n => n.Render) is { } audio) return AudioCategory(audio.Name);
        if (Contains(endpoint.Name, "mouse")) return "Mouse";
        if (Contains(endpoint.Name, "keyboard")) return "Keyboard";
        return "Bluetooth";
    }

    private static string AudioCategory(string name) =>
        Contains(name, "Head") || Contains(name, "Ear") ? "Headphones" : "Speakers";

    private static bool Contains(string text, string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);
    private static string DisplayName(string text) => text.EndsWith(')') && text.IndexOf('(') is int start && start >= 0
        ? text[(start + 1)..^1] : text;
}
