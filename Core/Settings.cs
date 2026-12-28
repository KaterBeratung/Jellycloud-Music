using System.Text.Json;

namespace JellycloudMusic.Core;

public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);
public sealed record LastQueue(string Account, string[] TrackIds, string? CurrentId);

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
    public Dictionary<string, SortChoice> Sorting { get; set; } = new();
    // Verschiebung des Liedtexts in Sekunden, je Titel.
    public Dictionary<string, double> LyricOffsets { get; set; } = new();
    // Selbst hinzugefügte Genre-Mixe.
    public List<string> Genres { get; set; } = new();
    public WindowPlacement? Window { get; set; }
    public LastQueue? Last { get; set; }

    public static Settings Load(string file)
    {
        Settings value;
        try { value = JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(file)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { value = new(); }
        value.Volume = double.IsFinite(value.Volume) ? Math.Clamp(value.Volume, 0, 100) : 70;
        value.Repeat = Math.Clamp(value.Repeat, 0, 2);
        value.Sorting ??= new();
        value.LyricOffsets ??= new();
        value.Genres ??= new();
        value.DeviceName = Device.CleanName(value.DeviceName) is { Length: > 0 } name ? name : null;
        value.DeviceRenamePending &= value.DeviceName != null;
        value.Genres.RemoveAll(string.IsNullOrWhiteSpace);
        return value;
    }

    // Eine nicht speicherbare Einstellung darf die App nicht beenden.
    public bool Save(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(this));
            File.Move(file + ".tmp", file, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
