using System.Text.Json;

namespace JellycloudMusic.Core;

// Der Stand vom letzten Mal, damit die App ohne Warten in der Mediathek öffnet. Er gehört zu genau einem
// Server und Konto und enthält weder Geräteschlüssel noch Passwort.
public sealed record Snapshot(string Address, string ServerId, string User, ServerFeatures Features,
    Track[] Tracks, Playlist[] Playlists, string[] Likes, Show[] Shows, MusicVideo[] Videos);

public static class LibraryCache
{
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public static Snapshot? Load(string file, Session session)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var state = JsonSerializer.Deserialize<Snapshot>(File.ReadAllBytes(file), Json);
            return state is { Features: not null, Tracks: not null, Playlists: not null, Likes: not null, Shows: not null, Videos: not null }
                && state.Address == session.Address && state.ServerId == session.ServerId && state.User == session.User
                && state.Tracks.All(t => t is { Id.Length: > 0, Title: not null, Artist: not null, Album: not null })
                && state.Playlists.All(p => p is { Name: not null, TrackIds: not null })
                && state.Likes.All(id => id != null) && state.Shows.All(s => s is { Name: not null })
                && state.Videos.All(v => v is { Path: not null }) ? state : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // Lässt sich nicht speichern, wartet der nächste Start eben wieder auf den Server.
    public static void Save(string file, Snapshot state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(state, Json));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Clear(string file)
    {
        try { File.Delete(file); File.Delete(file + ".tmp"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
