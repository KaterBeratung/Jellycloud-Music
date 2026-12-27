using System.Text.Json;

namespace JellycloudMusic.Core;

// Ein Musikvideo, das sich abspielen lässt: gespeichert zu einem Titel der Mediathek oder als Vorschau eines Treffers.
// Pfad und Standbild sind Adressen auf dem Server, die nur mit Anmeldung gehen.
public sealed record MusicVideo(string Title, string Artist, double Duration, string Path, string? Poster = null, string? File = null)
{
    public static MusicVideo[] Saved(JsonElement root) => root.Items("videos").Select(v =>
    {
        var song = v.Obj("song");
        var poster = Local(v.Str("poster"));
        return new MusicVideo(song.Str("title", v.Str("file")), song.Str("artist"), v.Num("duration"), Local(v.Str("url")),
            poster.Length > 0 ? poster : null, v.Str("file"));
    }).Where(v => v.Path.Length > 0).ToArray();

    // Nur Adressen der Videofunktion, nichts Fremdes.
    private static string Local(string address) => address.TrimStart('/') is var path && path.StartsWith("api/music-video/", StringComparison.Ordinal) ? path : "";
}

// Ein Treffer der Videosuche bei YouTube Music, samt Titel der Mediathek, zu dem er gehört.
public sealed record VideoHit(string VideoId, string Title, string SongTitle, string[] Artists, double Duration,
    string? Thumbnail, string? File, bool Saved)
{
    public string Artist => string.Join(", ", Artists);

    public static VideoHit[] Parse(JsonElement root) => root.Items().Select(v =>
    {
        var owned = v.Obj("library");
        var artists = v.Strings("song_artists") is { Length: > 0 } credited ? credited : v.Strings("artists");
        var thumbnail = v.Str("thumbnail_url");
        return new VideoHit(v.Str("video_id"), v.Str("title"), v.Str("song_title", v.Str("title")), artists, v.Num("duration_seconds"),
            thumbnail.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? thumbnail : null,
            owned.Str("file") is { Length: > 0 } file ? file : null, owned.Bool("saved"));
    }).Where(v => v.VideoId.Length is > 0 and <= 64 && v.VideoId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')).ToArray();

    public string PreviewPath => "api/music-video/preview?video_id=" + VideoId + (Duration > 0 ? "&duration=" + (int)Duration : "");
}
