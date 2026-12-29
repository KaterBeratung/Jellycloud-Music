using System.Text.Json;

namespace JellycloudMusic.Core;

// Verlauf der Wiedergabeliste: was wirklich lief, das Älteste zuerst.
public sealed class PlayHistory
{
    public const int Limit = 100;
    // Track ist null, solange nach einem Neustart nur die Kennung bekannt ist.
    private readonly List<(string Id, Track? Track)> entries;

    public PlayHistory(string serverId, string user, IEnumerable<string>? saved = null)
    {
        (ServerId, User) = (serverId, user);
        entries = saved?.TakeLast(Limit).Select(id => (id, (Track?)null)).ToList() ?? [];
    }

    public string ServerId { get; }
    public string User { get; }

    // false: Derselbe Titel steht schon zuletzt, etwa nach einer Pause oder einem Neustart.
    public bool Add(Track track)
    {
        if (entries.Count > 0 && entries[^1].Id == track.Id)
        {
            entries[^1] = (track.Id, track);
            return false;
        }
        entries.Add((track.Id, track));
        if (entries.Count > Limit) entries.RemoveAt(0);
        return true;
    }

    // Der laufende Titel bleibt stehen, die Ansicht zeigt ihn dort ohnehin nicht.
    public void Clear(string? current) => entries.RemoveRange(0, entries.Count > 0 && entries[^1].Id == current ? entries.Count - 1 : entries.Count);

    // Titel der Mediathek im jetzigen Stand; was nach einem Neustart nicht mehr darin ist, fehlt.
    public Track[] Tracks(IReadOnlyDictionary<string, Track> library) =>
        entries.Select(e => library.TryGetValue(e.Id, out var own) ? own : e.Track).OfType<Track>().ToArray();

    // Über einen Neustart bleiben nur Titel der Mediathek, keine eigenen Dateien und nichts aus dem Netz.
    public string[] Kept => entries.Where(e => e.Track == null || e.Track.InLibrary
        && !string.Equals(e.Track.Id, e.Track.LocalPath, StringComparison.OrdinalIgnoreCase)).Select(e => e.Id).ToArray();
}

// Liegt neben der Merkliste, nur zu einer gemerkten Anmeldung.
public static class HistoryStore
{
    private sealed record Saved(string ServerId, string User, string[] Ids);

    public static PlayHistory Load(string file, string serverId, string user)
    {
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Saved>(File.ReadAllBytes(file)) is { Ids: not null } saved
                && saved.ServerId == serverId && saved.User == user && saved.Ids.All(id => id != null))
                return new(serverId, user, saved.Ids);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new(serverId, user);
    }

    public static void Save(string file, PlayHistory history)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(new Saved(history.ServerId, history.User, history.Kept)));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Clear(string file) => LibraryCache.Clear(file);
}
