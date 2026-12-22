using System.IO;
using System.Text.Json;

namespace DeskControl;

internal sealed class Store(string path)
{
    public Settings Read()
    {
        if (!File.Exists(path)) return new();
        try
        {
            var value = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path));
            if (value?.Profiles is null || value.Devices == null ||
                value.Devices.Values.Any(p => p == null) ||
                value.Profiles.Any(p => p == null || string.IsNullOrWhiteSpace(p.Name)))
                throw new JsonException();
            value.LowBattery = Math.Clamp(value.LowBattery, 0, 100);
            value.RefreshMinutes = Math.Clamp(value.RefreshMinutes, 1, 1440);
            return value;
        }
        catch (JsonException)
        {
            File.Move(path, path + ".invalid", true);
            return new();
        }
    }

    public void Write(Settings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(path + ".tmp", path, true);
    }
}

internal sealed record ProfileResult(bool Success, string Message, string? Output = null, string? Input = null)
{
    public bool Matches(IReadOnlyList<Endpoint> devices, bool communications) =>
        (Output == null || devices.Any(e => !e.Input && e.Default && (!communications || e.Communications) && e.Available && e.Id == Output)) &&
        (Input == null || devices.Any(e => e.Input && e.Default && (!communications || e.Communications) && e.Available && e.Id == Input));
}

internal static class Profiles
{
    private static bool Named(string name, string term) => name.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static Endpoint? Resolve(IEnumerable<Endpoint> devices, string? id, params string[] terms)
    {
        if (!string.IsNullOrWhiteSpace(id))
            return devices.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        return terms.Select(term => devices.FirstOrDefault(e => Named(e.Name, term))).FirstOrDefault(e => e != null);
    }

    private static readonly string[] WorkDevices = ["EarPods", "Echo Dot", "Echo-", "Amazon Echo", "Alexa"];
    public static Endpoint? WorkOutput(IEnumerable<Endpoint> audio) =>
        Resolve(audio.Where(e => !e.Input && e.Available), null, WorkDevices);

    public static Endpoint? EarPodsOutput(IEnumerable<Endpoint> audio) =>
        Resolve(audio.Where(e => !e.Input && e.Available), null, "EarPods");

    public static Camera? Webcam(IEnumerable<Camera> cameras) =>
        cameras.FirstOrDefault(c => c.External && (Named(c.Name, "C505") || Named(c.Name, "Logitech")));

    public static ProfileResult Run(Profile profile, int index, IReadOnlyList<Endpoint> audio,
        IReadOnlyList<Camera> cameras, Action<string> select, Action<string,int> volume, Action<string> camera,
        Action<string,string>? selectPair = null)
    {
        var outputs = audio.Where(e => !e.Input && e.Available);
        var inputs = audio.Where(e => e.Input && e.Available);
        var output = Resolve(outputs, profile.OutputId, index switch
        {
            0 => WorkDevices,
            1 => ["EarPods"],
            2 => ["Speakers (Realtek", "Speakers (Intel", "Internal Speakers"],
            _ => []
        });
        var input = Resolve(inputs, profile.InputId, index switch
        {
            1 => ["EarPods"],
            2 => ["Microphone Array", "Internal Microphone"],
            _ => []
        });
        var preferred = !string.IsNullOrWhiteSpace(profile.CameraId)
            ? cameras.FirstOrDefault(c => string.Equals(c.Id, profile.CameraId, StringComparison.OrdinalIgnoreCase))
            : index switch { 1 => Webcam(cameras), 2 => cameras.FirstOrDefault(c => !c.External), _ => null };

        // Validate the entire meeting route before changing any Windows role.
        if (index == 1 && (output == null || input == null || !Named(output.Name, "EarPods") || !Named(input.Name, "EarPods")))
            return new(false, "Meeting not started. Connect the wired EarPods for output and microphone, then try again. Windows audio is unchanged.");
        if (index == 0 && output == null && string.IsNullOrWhiteSpace(profile.OutputId))
            return new(false, "Work not started. Connect the Echo Dot or plug in your EarPods.");
        if ((index == 2 || !string.IsNullOrWhiteSpace(profile.OutputId)) && output == null)
            return new(false, profile.Name + " · Output unavailable");
        if ((index == 2 || !string.IsNullOrWhiteSpace(profile.InputId)) && input == null)
            return new(false, profile.Name + " · Microphone unavailable");
        if (index != 1 && preferred == null && !string.IsNullOrWhiteSpace(profile.CameraId))
            return new(false, profile.Name + " · Selected camera unavailable");
        if (output == null && input == null && preferred == null)
            return new(false, "Assign a device to this profile first.");

        try
        {
            if (selectPair != null && output != null && input != null)
                selectPair(output.Id, input.Id);
            else
            {
                if (output != null) select(output.Id);
                if (input != null) select(input.Id);
            }
            if (preferred != null) camera(preferred.Id);
            if (output != null && profile.Volume is int level) volume(output.Id, level);
        }
        catch (Exception ex)
        {
            return new(false, $"{profile.Name} incomplete. Check your audio routes. {ex.Message}");
        }

        string message = output == null ? profile.Name + " applied" : $"{profile.Name} · {output.Name}";
        if (index == 1 && preferred == null) message += " · Webcam not connected";
        return new(true, message, output?.Id, input?.Id);
    }
}
