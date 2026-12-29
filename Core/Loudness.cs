using System.Text.Json;
using System.Text.Json.Serialization;

namespace JellycloudMusic.Core;

// Lautstärke angleichen: Downtify misst die Titel, die App rechnet daraus die Verstärkung. Für beide Apps gleich.
public sealed record Loudness(double Lufs, double Peak)
{
    public const double Target = -14, Ceiling = -1, MaxBoost = 12;

    // In dB; angehoben wird nur so weit, wie die Spitzen nicht übersteuern. Gespeichert werden nur die Messwerte.
    [JsonIgnore]
    public double Gain => Math.Min(MaxBoost, Math.Min(Target - Lufs, Ceiling - Peak));

    [JsonIgnore]
    public bool Plausible => Lufs is >= -120 and <= 20 && Peak is >= -160 and <= 20;

    // Nur fertige Messungen nach dem ersten Verfahren zählen.
    public static Loudness? From(JsonElement row) =>
        row.Str("state") == "ready" && row.Int("algorithm_version") == 1
        && Number(row, "integrated_lufs") is { } lufs && Number(row, "true_peak_dbtp") is { } peak
        && new Loudness(lufs, peak) is { Plausible: true } measured ? measured : null;

    private static double? Number(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble() : null;
}

// Die gemerkten Messungen eines Kontos.
public sealed record LoudnessBook(string ServerId, string User, Dictionary<string, Loudness> Tracks)
{
    public void Note(string id, Loudness? measured)
    {
        if (measured == null) Tracks.Remove(id);
        else Tracks[id] = measured;
    }

    // Titel ohne Messung, auch aus dem Netz: so wie der Schnitt, aber nie lauter.
    [JsonIgnore]
    public double Average => Tracks.Count == 0 ? 0 : Math.Min(0, Tracks.Values.Average(x => x.Gain));

    public double GainFor(string? id) => id != null && Tracks.TryGetValue(id, out var own) ? own.Gain : Average;

    // Den Server höchstens einmal am Tag nach der Messung fragen.
    public static bool Due(DateTime? asked, DateTime now) => asked is not { } last || now - last >= TimeSpan.FromHours(24) || last > now;

    // Nur anstoßen, wenn weder gemessen wird noch jemand die Messung angehalten hat.
    public static bool Idle(JsonElement status) => status.ValueKind == JsonValueKind.Object && !status.Bool("active") && !status.Bool("paused");
}

public static class LoudnessStore
{
    public static LoudnessBook Load(string file, string serverId, string user)
    {
        var empty = new LoudnessBook(serverId, user, new());
        try
        {
            if (!File.Exists(file)) return empty;
            var book = JsonSerializer.Deserialize<LoudnessBook>(File.ReadAllBytes(file));
            return book is { Tracks: not null } && book.ServerId == serverId && book.User == user
                && book.Tracks.Values.All(x => x is { Plausible: true }) ? book : empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return empty; }
    }

    public static void Save(string file, LoudnessBook book)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(book));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Clear(string file) => LibraryCache.Clear(file);
}
