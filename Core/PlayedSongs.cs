using System.Text.Json;

namespace JellycloudMusic.Core;

// Was dieses Konto schon gespielt oder als Vorschlag bekommen hat, das Älteste zuerst. Damit bringt die smarte
// Wiedergabe möglichst Neues.
public sealed record PlayedSongs(string ServerId, string User, string[] Songs)
{
    public const int Limit = 2000;

    public PlayedSongs With(params Track[] tracks)
    {
        // Radiosender und Podcast-Folgen sind keine Songs.
        var added = tracks.Where(t => t.Id != "radio:live" && t.Podcast == null).Select(PlayQueue.SongKey).Distinct().ToArray();
        return added.Length == 0 ? this : this with { Songs = Songs.Except(added).Concat(added).TakeLast(Limit).ToArray() };
    }

    // Nie Gehörtes kommt zuerst und behält seine Reihenfolge, dann das am längsten nicht Gehörte.
    public Track[] Order(IEnumerable<Track> found)
    {
        var age = new Dictionary<string, int>();
        for (var i = 0; i < Songs.Length; i++) age[Songs[i]] = i;
        return found.OrderBy(t => age.GetValueOrDefault(PlayQueue.SongKey(t), -1)).ToArray();
    }
}

// Neben dem gemerkten Stand der Mediathek, damit die Liste den Neustart übersteht.
public static class PlayedStore
{
    public static PlayedSongs Load(string file, string serverId, string user)
    {
        var empty = new PlayedSongs(serverId, user, []);
        try
        {
            if (!File.Exists(file)) return empty;
            var list = JsonSerializer.Deserialize<PlayedSongs>(File.ReadAllBytes(file));
            return list is { Songs: not null } && list.ServerId == serverId && list.User == user && list.Songs.All(s => s != null) ? list : empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return empty; }
    }

    public static void Save(string file, PlayedSongs list)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(list));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Clear(string file) => LibraryCache.Clear(file);
}
