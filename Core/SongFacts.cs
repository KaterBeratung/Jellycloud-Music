using System.Text.Json;

namespace JellycloudMusic.Core;

// „Details“ einer Datei auf dem Server: Bezeichnung und Wert, in Gruppen wie „Angaben zum Titel“ in der iPhone-App.
// Leeres fehlt; die langen Kennungen des Servers zeigt die App nicht.
public static class SongFacts
{
    // details: die Antwort von api/library/song-details, die nur Admins bekommen. Ohne sie zählt, was die Mediathek weiß.
    public static (string Label, string Value)[][] Of(JsonElement details, Track track, IEnumerable<string> watches)
    {
        var known = details.ValueKind == JsonValueKind.Object;
        var tags = details.Obj("tags");
        var file = details.Obj("file");
        var artists = known ? string.Join(", ", tags.Strings("artists").Where(a => a.Trim().Length > 0)) : track.Artist;
        var number = known ? (int)tags.Num("track_number") : track.TrackNumber ?? 0;
        var year = known ? tags.Str("year", tags.Num("year") > 0 ? ((int)tags.Num("year")).ToString() : "")
            : track.ReleaseDate is { Length: >= 4 } date ? date[..4] : "";
        var duration = known ? tags.Num("duration") : track.Duration;
        var bitrate = known ? tags.Num("bitrate") : track.Bitrate ?? 0;
        var rate = known ? tags.Num("sample_rate") : track.SampleRate ?? 0;
        var size = known ? file.Num("size") : track.Size ?? 0;
        var path = file.Str("path", file.Str("stored"));
        return new (string, string)[][]
        {
            [
                (Lang.TitleField, known ? tags.Str("title") : track.Title),
                (Lang.T("Künstler"), artists.Length > 0 ? artists : tags.Str("artist")),
                ("Album", known ? tags.Str("album") : track.Album),
                (Lang.T("Albumkünstler"), known ? tags.Str("album_artist") : track.AlbumArtist ?? ""),
                (Lang.T("Titelnummer"), number > 0 ? number.ToString() : ""),
                (Lang.T("Jahr"), year is "0" ? "" : year),
                (Lang.T("Länge"), duration > 0 ? Track.Clock(duration) : ""),
            ],
            [
                ("Format", (known ? tags.Str("codec") : track.Codec ?? "").ToUpperInvariant()),
                ("Bitrate", bitrate > 0 ? $"{bitrate / 1000:0} kbit/s" : ""),
                (Lang.T("Abtastrate"), rate > 0 ? $"{rate / 1000:0.#} kHz" : ""),
                (Lang.T("Größe"), size > 0 ? JsonRead.Size(size) : ""),
            ],
            [
                (Lang.T("Quelle"), Source(details.Str("provider"))),
                (Lang.T("Datei"), path.Length > 0 ? path : track.File ?? ""),
                ("ISRC", tags.Str("isrc")),
                (Lang.T("Beobachtung"), string.Join(", ", watches.Where(w => w.Length > 0))),
            ],
        }.Select(group => group.Where(fact => fact.Item2.Trim().Length > 0).ToArray()).Where(group => group.Length > 0).ToArray();
    }

    // Wie die Tonquellen beim Server heißen.
    private static string Source(string provider) => provider switch
    {
        "youtube-music" => "YouTube Music", "youtube" => "YouTube", "soundcloud" => "SoundCloud", "deemix" => "Deemix", _ => provider
    };
}
