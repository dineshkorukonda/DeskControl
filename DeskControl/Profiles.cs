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

internal static class Profiles
{
    private static readonly string[] Webcam = ["C505", "Logitech", "Webcam"];
    private static Endpoint? Resolve(IEnumerable<Endpoint> devices, string? id, string[] terms)
    {
        if (!string.IsNullOrWhiteSpace(id)) return devices.FirstOrDefault(e => e.Id == id);
        return terms.Select(term => devices.FirstOrDefault(e => e.Name.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(e => e != null);
    }

    public static string Run(Profile profile, int index, IReadOnlyList<Endpoint> audio,
        IReadOnlyList<Camera> cameras, Action<string> select, Action<string,int> volume, Action<string> camera)
    {
        var problems = new List<string>();
        var output = Resolve(audio.Where(e => !e.Input && e.Available), profile.OutputId, index switch
        {
            0 => ["Echo Dot", "Echo-","Amazon Echo"],
            1 => ["EarPods"],
            < 0 => [],
            _ => ["Speakers (Realtek", "Speakers (Intel", "Internal Speakers"]
        });
        var input = Resolve(audio.Where(e => e.Input && e.Available), profile.InputId, index switch
        {
            0 => Webcam,
            1 => ["EarPods", .. Webcam],
            < 0 => [],
            _ => ["Microphone Array", "Internal Microphone"]
        });
        var preferred = string.IsNullOrWhiteSpace(profile.CameraId)
            ? index < 0 ? null : cameras.FirstOrDefault(c => index == 2 ? !c.External :
                Webcam.Any(term => c.Name.Contains(term,StringComparison.OrdinalIgnoreCase)) && c.External)
            : cameras.FirstOrDefault(c => c.Id == profile.CameraId);

        void TryPart(string part, string? id, Action<string> apply)
        {
            if (id == null && index < 0 && string.IsNullOrWhiteSpace(part switch
            {
                "output" => profile.OutputId, "microphone" => profile.InputId, _ => profile.CameraId
            })) return;
            if (id == null) { problems.Add(part + " unavailable"); return; }
            try { apply(id); }
            catch (Exception ex) { problems.Add(part + " failed (" + ex.Message + ")"); }
        }

        if (index < 0 && string.IsNullOrWhiteSpace(profile.OutputId) && string.IsNullOrWhiteSpace(profile.InputId)
            && string.IsNullOrWhiteSpace(profile.CameraId)) return "Assign a device to this profile first.";
        TryPart("output", output?.Id, id =>
        {
            select(id);
            if (profile.Volume is int level) TryPart("volume", id, value => volume(value, level));
        });
        TryPart("microphone", input?.Id, select);
        TryPart("camera", preferred?.Id, camera);
        return profile.Name + (problems.Count == 0 ? " applied" : " · " + string.Join(", ", problems));
    }
}


