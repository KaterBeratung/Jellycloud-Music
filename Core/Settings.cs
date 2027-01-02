using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace JellycloudMusic.Core;

public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);
public sealed record LastQueue(string Account, string[] TrackIds, string? CurrentId, string? Source = null);

// Persönliche Einstellungen. Zugangsdaten gehören nicht hierher, die liegen im SessionStore.
public sealed class Settings
{
    // „auto“ (wie Windows), „de“ oder „en“.
    public string Language { get; set; } = Lang.Auto;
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
    // So meldet sie sich überall. An der Endung erkennt die iOS-App, dass diese Version die Kopplung für
    // „Auf dem iPhone mitzeigen“ versteht; ältere würden sie als Fehler melden.
    [JsonIgnore] public string Player => PlayerId + ".jcp";
    public bool ShowOnPhone { get; set; } = true;
    // Selbst vergebener Name dieses Geräts; leer heißt „Windows · Rechnername“. Pending: beim Server noch nicht angekommen.
    public string? DeviceName { get; set; }
    public bool DeviceRenamePending { get; set; }
    // Titel im Discord-Status zeigen. Nur, wer es selbst einschaltet.
    public bool ShowOnDiscord { get; set; }
    public bool AutoUpdate { get; set; } = true;
    // Datenvolumen sparen. Beides nur, wer es selbst einschaltet.
    public bool SaveData { get; set; }
    public bool DownloadOnlyFree { get; set; }
    // Alle Titel etwa gleich laut. Nur, wer es selbst einschaltet.
    public bool NormalizeVolume { get; set; }
    // Wann der Server zuletzt nach der Messung gefragt wurde.
    public DateTime? LoudnessAsked { get; set; }
    // So viele Sekunden geht ein Titel in den nächsten über; 0 heißt aus.
    public double Crossfade { get; set; }
    // Gewählte Voreinstellung des Equalizers und, falls je an einem Regler gezogen wurde, die eigenen Werte.
    public string EqualizerPreset { get; set; } = Equalizer.Off;
    public double[]? EqualizerOwn { get; set; }
    public double[] EqualizerGains() => Equalizer.Gains(EqualizerPreset, EqualizerOwn);

    // Wer an einem Regler zieht, bekommt „Eigene“, ausgehend von der gerade gewählten Kurve.
    // False, wenn sich am Wert nichts ändert.
    public bool DragEqualizer(int band, double decibels)
    {
        var gains = EqualizerGains();
        if (gains[band] == Equalizer.Snap(decibels)) return false;
        gains[band] = Equalizer.Snap(decibels);
        (EqualizerPreset, EqualizerOwn) = (Equalizer.Own, gains);
        return true;
    }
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

    // Jede Playlist merkt sich ihre Sortierung unter ihrem Namen; ohne Eintrag gilt ihre eigene Reihenfolge.
    private static string PlaylistKey(string name) => "list:" + name;
    // Nach Dauer sortieren Playlists nicht mehr; eine so gespeicherte Wahl zählt wie keine.
    public SortChoice PlaylistSort(string name) =>
        Sorting.GetValueOrDefault(PlaylistKey(name)) is { Key: not SortKey.Duration } kept ? kept : new();
    public void SortPlaylist(string name, SortChoice choice)
    {
        if (choice == new SortChoice()) Sorting.Remove(PlaylistKey(name));
        else Sorting[PlaylistKey(name)] = choice;
    }
    // Beim Umbenennen zieht die gewählte Sortierung mit.
    public void RenamePlaylistSort(string from, string to)
    {
        if (from == to) return;
        var choice = PlaylistSort(from);
        SortPlaylist(from, new());
        SortPlaylist(to, choice);
    }
    // Verschiebung des Liedtexts in Sekunden, je Titel.
    public Dictionary<string, double> LyricOffsets { get; set; } = new();
    // Selbst hinzugefügte Genre-Mixe.
    public List<string> Genres { get; set; } = new();
    // Rückfragen, die mit „Nicht mehr anzeigen“ abgestellt wurden.
    public List<string> Unasked { get; set; } = new();
    public WindowPlacement? Window { get; set; }
    public LastQueue? Last { get; set; }

    // Die Werte beim Laden oder letzten Speichern. Ohne sie wird die Datei ganz neu geschrieben.
    private JsonObject? known;

    public static Settings Load(string file)
    {
        Settings value;
        var broken = false;
        try { value = JsonSerializer.Deserialize<Settings>(SealedFile.Read(file)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            value = new();
            broken = ex is JsonException;
        }
        value.Volume = double.IsFinite(value.Volume) ? Math.Clamp(value.Volume, 0, 100) : 70;
        value.Repeat = Math.Clamp(value.Repeat, 0, 2);
        value.Crossfade = Fade.Clean(value.Crossfade);
        value.EqualizerOwn = Equalizer.Clean(value.EqualizerOwn);
        if (!Equalizer.Known(value.EqualizerPreset) || value.EqualizerPreset == Equalizer.Own && value.EqualizerOwn == null)
            value.EqualizerPreset = Equalizer.Off;
        value.CacheMegabytes = Math.Clamp(value.CacheMegabytes, 0, 10240);
        value.Sorting ??= new();
        value.LyricOffsets ??= new();
        value.Genres ??= new();
        value.Unasked ??= new();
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
                    if (!disk.ContainsKey(name) || !JsonNode.DeepEquals(value, known[name])) disk[name] = Merge(name, known[name], value, disk[name]);
                result = disk;
                // Genres aus einem anderen Fenster gleich übernehmen, damit sie auch hier zu sehen sind.
                if (disk[nameof(Genres)] is JsonArray all)
                {
                    Genres = Names(all).ToList();
                    mine[nameof(Genres)] = all.DeepClone();
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            SealedFile.Write(file, JsonSerializer.SerializeToUtf8Bytes(result));
            known = mine;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // In diese Sammlungen trägt jedes Fenster Einzelnes ein. Nur das selbst Hinzugefügte, Geänderte und Entfernte
    // geht in die Datei, sonst geht verloren, was ein anderes Fenster inzwischen eingetragen hat.
    private static JsonNode? Merge(string name, JsonNode? before, JsonNode? mine, JsonNode? disk)
    {
        if (name == nameof(Genres) && before is JsonArray old && mine is JsonArray now && disk is JsonArray there)
        {
            var same = StringComparer.OrdinalIgnoreCase;
            var names = Names(there).Except(Names(old).Except(Names(now), same), same).Union(Names(now).Except(Names(old), same), same);
            return new JsonArray(names.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());
        }
        if (name is nameof(Sorting) or nameof(LyricOffsets) && before is JsonObject was && mine is JsonObject entries && disk is JsonObject stored)
        {
            var merged = (JsonObject)stored.DeepClone();
            foreach (var (key, _) in was) if (!entries.ContainsKey(key)) merged.Remove(key);
            foreach (var (key, value) in entries) if (!JsonNode.DeepEquals(value, was[key])) merged[key] = value?.DeepClone();
            return merged;
        }
        return mine?.DeepClone();
    }

    private static IEnumerable<string> Names(JsonArray list)
    {
        foreach (var node in list)
            if (node is JsonValue value && value.TryGetValue(out string? name) && !string.IsNullOrWhiteSpace(name)) yield return name;
    }

    private JsonObject Values() => (JsonObject)JsonSerializer.SerializeToNode(this)!;

    // null: keine oder eine unbrauchbare Datei. Ist sie nur gerade gesperrt, wird nicht gespeichert.
    private static JsonObject? OnDisk(string file)
    {
        try { return JsonNode.Parse(SealedFile.Read(file), documentOptions: new() { AllowDuplicateProperties = false }) as JsonObject; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException) { return null; }
    }
}
