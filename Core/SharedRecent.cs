using System.Globalization;
using System.Text.Json;

namespace JellycloudMusic.Core;

// „Zuletzt gehört“ auf allen Geräten gleich: Was der Server als gehört kennt, zusammen mit dem, was nur dieses Gerät
// weiß. Die Regeln sind dieselben wie in der iPhone-App.

// Der eigene Subsonic-Zugang, mit dem die App bei Downtify liest, was zuletzt lief. Statt des Passworts steht darin
// nur der Prüfwert aus ihm und einer Zufallszahl.
public sealed record RecentAccess(string User, string Salt, string Token, string Device);

// Was sich die App dazu je Server und Benutzer merkt.
public sealed record RecentSync
{
    public RecentAccess? Access { get; init; }
    // Kennungen der eigenen Zugänge, die der Server noch führt: der jetzige und abgelöste, die noch abzumelden sind.
    public string[] Devices { get; init; } = [];
    // Der Zugang wurde am Server abgemeldet: Erst nach einer Anmeldung mit Passwort entsteht wieder einer.
    public bool Refused { get; init; }
    // Die letzte Liste vom Server; null: keine, dann gilt nur der eigene Stand.
    public RecentSong[]? Songs { get; init; }
    // Gestreamte Titel aus dem Wiedergabeprotokoll des Servers; nur Admins dürfen es lesen.
    public RecentSong[]? Streams { get; init; }
    // Wann hier zuletzt geleert wurde: Was der Server bis dahin kennt, bleibt auf diesem Gerät ausgeblendet.
    public DateTime? Cleared { get; init; }

    public static RecentSync Load(string file)
    {
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<RecentSync>(SealedFile.Read(file)) is { Devices: not null } saved)
                return saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public static void Save(string file, RecentSync value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            SealedFile.Write(file, JsonSerializer.SerializeToUtf8Bytes(value));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

// Wann „Zuletzt gehört“ neu geholt wird, während ein anderes Gerät spielt: bei neuem Titel, beim Wechsel zwischen Spielen
// und Pause und wenn dort die Hälfte oder vier Minuten erreicht sind, also nicht bei jeder Meldung der Stelle.
public sealed class HeardElsewhere
{
    private readonly Dictionary<string, (string Track, bool Paused, bool Counted)> seen = new();

    public bool Changed(string player, RemoteSong track, bool paused, double position)
    {
        var song = track.Id.Length > 0 ? track.Id : track.Title + "\n" + track.Artist;
        var known = seen.TryGetValue(player, out var last) && last.Track == song;
        var reached = track.Duration > 0 && position >= Math.Min(240, track.Duration / 2);
        // Von vorn, etwa beim Wiederholen: Das zählt noch einmal.
        var counted = reached || known && last.Counted && position >= 5;
        seen[player] = (song, paused, counted);
        return !known || last.Paused != paused || counted && !last.Counted;
    }

    // Aufgehört wirkt wie angehalten.
    public bool Stopped(string player) => seen.Remove(player, out var last) && !last.Paused;
}

public static class SharedRecent
{
    // Dasselbe Lied, auch wenn es in zwei Alben liegt.
    public static string Key(RecentSong song) => (song.Title + "\n" + song.Artist).ToLowerInvariant();

    // Neueste zuerst, jedes Lied einmal, höchstens 60.
    public static RecentSong[] Newest(IEnumerable<RecentSong> songs) =>
        songs.OrderByDescending(s => s.At).DistinctBy(Key).Take(Listened.Limit).ToArray();

    // Gestreamte Titel aus dem Wiedergabeprotokoll (api/activity, neueste zuerst). Wer auf demselben Gerät keine 30
    // Sekunden später etwas Neues startete, hat den Titel übersprungen.
    public static RecentSong[] Streamed(IEnumerable<JsonElement> entries)
    {
        var next = new Dictionary<string, DateTimeOffset>();
        var songs = new List<RecentSong>();
        foreach (var entry in entries)
        {
            if (!DateTimeOffset.TryParse(entry.Str("at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) continue;
            var client = entry.Str("client");
            var skipped = next.TryGetValue(client, out var following) && following - at < TimeSpan.FromSeconds(30);
            next[client] = at;
            var track = RemoteSong.From(entry.Obj("detail").Obj("track"));
            if (skipped || !track.Id.StartsWith(RemoteSong.Streamed, StringComparison.Ordinal) || track.Title.Length == 0) continue;
            songs.Add(new(track.Id, track.Title, track.Artist, track.Album, at.UtcDateTime, at.UtcDateTime, track.Cover, track.Duration));
        }
        return Newest(songs);
    }

    // Die Liste des Servers samt dem, was er noch nicht wissen kann oder nie erfährt. Vom eigenen Stand zählt sonst nur,
    // was gemeldet wurde, und zwar mit diesem Zeitpunkt: So verschwindet Übersprungenes auf allen Geräten gleich.
    // always: der laufende Titel, Titel von außerhalb der Mediathek und alles, solange nichts gemeldet wird.
    public static RecentSong[] Merge(IEnumerable<RecentSong> server, IEnumerable<RecentSong> own, Func<RecentSong, bool> always,
        DateTime? cleared)
    {
        var mine = own.Select(s => always(s) ? s : s.CountedAt is { } counted ? s with { At = counted } : null).OfType<RecentSong>();
        return Newest(mine.Concat(server).Where(s => cleared == null || s.At > cleared));
    }
}
