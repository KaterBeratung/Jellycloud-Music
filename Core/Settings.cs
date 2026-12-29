using System.Text.Json;
using System.Text.Json.Nodes;

namespace JellycloudMusic.Core;

public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);
public sealed record LastQueue(string Account, string[] TrackIds, string? CurrentId, string? Source = null);

// Persönliche Einstellungen. Zugangsdaten gehören nicht hierher, die liegen verschlüsselt im SessionStore.
public sealed class Settings
{
    public string Theme { get; set; } = "Midnight";
    public string Accent { get; set; } = "Lavendel";
    public bool CoverBackground { get; set; } = true;
    public bool ResumeQueue { get; set; } = true;
    // Neuer Name statt „Autoplay“: Dort steht bei allen noch „aus“ gespeichert, gewünscht ist aber „an“.
    public bool KeepPlaying { get; set; } = true;
    public bool ReportListens { get; set; } = true;
    public bool LiveActivity { get; set; } = true;
    // Kennung dieser Installation für Live-Aktivität und Fernsteuerung.
    public string PlayerId { get; set; } = Guid.NewGuid().ToString();
    // Selbst vergebener Name dieses Geräts; leer heißt „Windows · Rechnername“. Pending: beim Server noch nicht angekommen.
    public string? DeviceName { get; set; }
    public bool DeviceRenamePending { get; set; }
    // Titel im Discord-Status zeigen. Nur, wer es selbst einschaltet.
    public bool ShowOnDiscord { get; set; }
    public bool AutoUpdate { get; set; } = true;
    // Alle Titel etwa gleich laut. Nur, wer es selbst einschaltet.
    public bool NormalizeVolume { get; set; }
    // Wann der Server zuletzt nach der Messung gefragt wurde.
    public DateTime? LoudnessAsked { get; set; }
    // Grenze des Zwischenspeichers für gehörte Songs in MB; 0 heißt aus.
    public int CacheMegabytes { get; set; } = 1024;
    // Was in den Titellisten zu sehen ist.
    public bool ShowFormat { get; set; } = true;
    public bool ShowBitrate { get; set; } = true;
    public bool ShowReleased { get; set; } = true;
    public bool ShowAlbum { get; set; } = true;
    public bool ShowAdded { get; set; } = true;
    public bool ShowDownload { get; set; } = true;
    // Ist in der Seitenleiste der Abschnitt „Mehr“ aufgeklappt?
    public bool SidebarMore { get; set; }
    public double Volume { get; set; } = 70;
    public int Repeat { get; set; }
    public bool Shuffle { get; set; }
    // Zählt nur zusammen mit Shuffle.
    public bool SmartShuffle { get; set; }
    public Dictionary<string, SortChoice> Sorting { get; set; } = new();
    // Verschiebung des Liedtexts in Sekunden, je Titel.
    public Dictionary<string, double> LyricOffsets { get; set; } = new();
    // Selbst hinzugefügte Genre-Mixe.
    public List<string> Genres { get; set; } = new();
    public WindowPlacement? Window { get; set; }
    public LastQueue? Last { get; set; }

    // Die Werte beim Laden oder letzten Speichern. Ohne sie wird die Datei ganz neu geschrieben.
    private JsonObject? known;

    public static Settings Load(string file)
    {
        Settings value;
        var broken = false;
        try { value = JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(file)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            value = new();
            broken = ex is JsonException;
        }
        value.Volume = double.IsFinite(value.Volume) ? Math.Clamp(value.Volume, 0, 100) : 70;
        value.Repeat = Math.Clamp(value.Repeat, 0, 2);
        value.CacheMegabytes = Math.Clamp(value.CacheMegabytes, 0, 10240);
        value.Sorting ??= new();
        value.LyricOffsets ??= new();
        value.Genres ??= new();
        value.DeviceName = Device.CleanName(value.DeviceName) is { Length: > 0 } name ? name : null;
        value.DeviceRenamePending &= value.DeviceName != null;
        value.Genres.RemoveAll(string.IsNullOrWhiteSpace);
        value.known = broken ? null : value.Values();
        return value;
    }

    // Geschrieben wird nur, was diese Instanz selbst geändert hat. Sonst setzt ein zweites Fenster mit
    // altem Stand beim Schließen zurück, was im ersten eingeschaltet wurde, und Einstellungen einer
    // neueren Version gingen verloren. Eine nicht speicherbare Einstellung darf die App nicht beenden.
    public bool Save(string file)
    {
        try
        {
            var mine = Values();
            var result = mine;
            if (known != null && OnDisk(file) is { } disk)
            {
                foreach (var (name, value) in mine)
                    if (!disk.ContainsKey(name) || !JsonNode.DeepEquals(value, known[name])) disk[name] = value?.DeepClone();
                result = disk;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(result));
            File.Move(file + ".tmp", file, true);
            known = mine;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private JsonObject Values() => (JsonObject)JsonSerializer.SerializeToNode(this)!;

    // null: keine oder eine unbrauchbare Datei. Ist sie nur gerade gesperrt, wird nicht gespeichert.
    private static JsonObject? OnDisk(string file)
    {
        try { return JsonNode.Parse(File.ReadAllBytes(file), documentOptions: new() { AllowDuplicateProperties = false }) as JsonObject; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException) { return null; }
    }
}
