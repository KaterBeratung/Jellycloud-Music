using System.Text.Json;

namespace JellycloudMusic.Core;

// Angaben mehrerer Titel auf einmal ändern. Written: so viele hat der Server geschrieben; Errors: was nicht ging.
public sealed record TagResult(int Written, string[] Errors);

public sealed partial class Downtify
{
    // Der Server schreibt jede Datei neu; in Paketen bleibt der Fortschritt sichtbar.
    private const int TagBatch = 20;

    // Was im leeren Feld steht: was die gewählten Titel jetzt haben.
    public static string CurrentTag(IEnumerable<Track> tracks, Func<Track, string?> value)
    {
        var values = tracks.Select(t => value(t) ?? "").Distinct().Take(2).ToArray();
        return values.Length > 1 ? Lang.T("Verschieden") : values.FirstOrDefault() ?? "";
    }

    // Ein leeres Feld lässt die Angabe, wie sie ist.
    public static Dictionary<string, string> TagChanges(string artist, string album, string albumArtist, string released, string genre) =>
        new[] { ("artist", artist), ("album", album), ("album_artist", albumArtist), ("release_date", released), ("genre", genre) }
            .Where(f => f.Item2.Trim().Length > 0).ToDictionary(f => f.Item1, f => f.Item2.Trim());

    // Meldet der Server einzelne Titel als gescheitert, gehen die übrigen weiter. Scheitert eine ganze Anfrage, ist Schluss;
    // was bis dahin geschrieben ist, kommt trotzdem als Ergebnis zurück.
    public async Task<TagResult> EditTracks(string[] ids, IReadOnlyDictionary<string, string> changes, Action<int>? progress, CancellationToken ct)
    {
        var written = 0;
        var done = 0;
        var errors = new List<string>();
        foreach (var batch in ids.Chunk(TagBatch))
        {
            try
            {
                var reply = await Patch("api/v1/tracks/metadata/batch", new { track_ids = batch, changes }, ct);
                foreach (var result in reply.Items("results"))
                    if (result.Bool("ok")) written++;
                    else errors.Add(result.Str("error") switch
                    {
                        "Audio file is read-only" => Lang.T("Die Datei ist schreibgeschützt."),
                        "" => Lang.T("Der Server hat den Titel nicht geändert."),
                        var other => "Server: " + other
                    });
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is ApiException or HttpRequestException or OperationCanceledException or IOException or JsonException)
            {
                errors.Add(ex is ApiException ? ex.Message : Lang.T("Der Server ist nicht erreichbar."));
                break;
            }
            progress?.Invoke(done += batch.Length);
        }
        return new(written, errors.ToArray());
    }
}
