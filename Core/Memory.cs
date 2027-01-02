using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace JellycloudMusic.Core;

// Was sich die App je Server und Benutzer auf diesem PC merkt: „Zuletzt gehört“ und den Suchverlauf.
public static class Memory
{
    public static string File(string folder, string kind, string serverId, string user) => Path.Combine(folder, kind,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(serverId + "\n" + user))) + ".dat");

    public static List<T> Load<T>(string file) where T : class
    {
        try
        {
            if (System.IO.File.Exists(file) && JsonSerializer.Deserialize<List<T>>(SealedFile.Read(file)) is { } list)
                return list.Where(x => x != null).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return [];
    }

    public static void Save<T>(string file, IReadOnlyCollection<T> list)
    {
        try
        {
            if (list.Count == 0) { System.IO.File.Delete(file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            SealedFile.Write(file, JsonSerializer.SerializeToUtf8Bytes(list));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

public static class Searches
{
    public const int Limit = 8;

    // Der neue Begriff steht vorn; derselbe in anderer Schreibweise rückt nur nach vorn.
    public static bool Add(List<string> list, string? query)
    {
        var term = query?.Trim() ?? "";
        if (term.Length == 0 || list.Count > 0 && list[0] == term) return false;
        list.RemoveAll(x => x.Equals(term, StringComparison.CurrentCultureIgnoreCase));
        list.Insert(0, term);
        if (list.Count > Limit) list.RemoveRange(Limit, list.Count - Limit);
        return true;
    }
}

// Ein gehörter Titel. Neben der Kennung steht, woran er sich wiederfindet, wenn der Server neue vergibt.
// At: wann er zuletzt anlief (UTC); CountedAt: wann das Mal anlief, das zuletzt gezählt und gemeldet wurde.
// Cover und Duration nur bei gestreamten Titeln: Damit lassen sie sich wieder abspielen.
public sealed record RecentSong(string Id, string Title, string Artist, string Album, DateTime? At = null,
    DateTime? CountedAt = null, string? Cover = null, double Duration = 0)
{
    [System.Text.Json.Serialization.JsonIgnore] public bool Streamed => Id.StartsWith(RemoteSong.Streamed, StringComparison.Ordinal);

    // Gestreamt und nicht in der Mediathek: wieder als Katalogtitel, unter seiner bisherigen Kennung.
    public Track? Stream() => Streamed && new RemoteSong(Id, Title, Artist, Album, Duration, Cover).Entry() is { } entry
        ? entry.ToTrack() with { Id = Id } : null;
}

public static class Listened
{
    public const int Limit = 60;

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    private static bool Alike(RecentSong a, RecentSong b) => a.Id == b.Id
        || Same(a.Title, b.Title) && Same(a.Artist, b.Artist) && Same(a.Album, b.Album);

    public static RecentSong Of(Track track) => track.Stream == null ? new(track.Id, track.Title, track.Artist, track.Album)
        : new(track.Id, track.Title, track.Artist, track.Album, Cover: RemoteSong.Of(track).Cover, Duration: track.Duration);

    public static void Add(List<RecentSong> list, Track track, DateTime? at = null)
    {
        var heard = Of(track);
        // Ein erneutes Anspielen nimmt dem früheren, gezählten Mal nichts weg.
        heard = heard with { At = at, CountedAt = list.FirstOrDefault(x => Alike(x, heard))?.CountedAt };
        list.RemoveAll(x => Alike(x, heard));
        list.Insert(0, heard);
        if (list.Count > Limit) list.RemoveRange(Limit, list.Count - Limit);
    }

    // Die Titel im jetzigen Stand der Mediathek. Erst die Kennung samt Titel, dann die Angaben allein; eine
    // Kennung, die inzwischen etwas anderes meint, zählt nicht. Wiedergefundene Einträge bekommen die neue.
    // passing: was nicht in der Mediathek liegt, etwa Titel aus dem Netz dieser Sitzung.
    public static Track[] Find(List<RecentSong> list, IReadOnlyCollection<Track> library, out bool renamed,
        IReadOnlyDictionary<string, Track>? passing = null)
    {
        renamed = false;
        var byId = new Dictionary<string, Track>();
        foreach (var track in library) byId.TryAdd(track.Id, track);
        ILookup<string, Track>? byName = null;
        var found = new List<Track>(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            var heard = list[i];
            if (passing != null && passing.TryGetValue(heard.Id, out var other)) { found.Add(other); continue; }
            if (byId.TryGetValue(heard.Id, out var track) && Same(track.Title, heard.Title) && Same(track.Artist, heard.Artist))
            {
                found.Add(track);
                continue;
            }
            byName ??= library.ToLookup(t => t.Title, StringComparer.OrdinalIgnoreCase);
            var named = byName[heard.Title].Where(t => Same(t.Artist, heard.Artist)).ToArray();
            var match = named.FirstOrDefault(t => Same(t.Album, heard.Album)) ?? named.FirstOrDefault()
                // Nur umbenannt: Die Kennung stimmt noch, und Titel oder Künstler auch.
                ?? (track != null && (Same(track.Title, heard.Title) || Same(track.Artist, heard.Artist)) ? track : null);
            if (match == null)
            {
                if (heard.Stream() is { } streamed) found.Add(streamed);
                continue;
            }
            list[i] = Of(match) with { At = heard.At, CountedAt = heard.CountedAt };
            renamed = true;
            found.Add(match);
        }
        return found.DistinctBy(t => t.Id).ToArray();
    }
}
