using System.Net;
using System.Text.Json;

namespace JellycloudMusic.Core;

// Was beim Löschen herauskam: welche Titel aus der eigenen Mediathek sind, wie viele davon dort nur entfernt wurden
// (andere haben sie auch, die Datei bleibt) und was warum nicht ging.
public sealed record Removal(Track[] Gone, int Released, (Track Track, string Reason)[] Failed);

public sealed partial class Downtify
{
    // Mehr nimmt der Papierkorb je Anfrage nicht an.
    private const int RemovalBatch = 200;

    // Löschen lässt sich nur, was in der eigenen Mediathek als Datei auf dem Server liegt.
    public static Track[] Deletable(IEnumerable<Track> tracks) => tracks
        .Where(t => t.InLibrary && t.LocalPath == null && !string.IsNullOrEmpty(t.File))
        .DistinctBy(t => t.Id).ToArray();

    // Enabled: Der Server hat einen Papierkorb, dann lehnt er endgültiges Löschen ab. Manage: Wir dürfen hinein.
    public async Task<(bool Enabled, bool Manage)> TrashAccess(CancellationToken ct)
    {
        try
        {
            var data = await Get("api/v1/library/trash/capabilities", ct);
            return (data.Bool("enabled"), data.Bool("can_manage"));
        }
        // Ältere Server kennen keinen Papierkorb.
        catch (ApiException ex) when (ex.Status == HttpStatusCode.NotFound) { return default; }
    }

    public Task<Removal> TrashTracks(Track[] tracks, CancellationToken ct) => RemoveInBatches(tracks, ct, async batch =>
    {
        var request = await Post("api/v1/library/trash/preview",
            new Dictionary<string, object> { ["track_ids"] = batch.Select(t => t.Id).ToArray() }, ct);
        var state = default(JsonElement);
        // Der Server prüft dafür jede Datei; bei vielen dauert das.
        for (var i = 0; i < 240; i++)
        {
            state = await Get("api/v1/library/trash/preview/" + Q(request.Str("request_id")), ct);
            if (state.Str("state") != "preparing") break;
            await Task.Delay(500, ct);
        }
        var confirmation = state.Obj("preview").Str("confirmation");
        if (confirmation.Length == 0)
            return new([], 0, batch.Select(t => (t, Lang.T("Der Papierkorb ist gerade beschäftigt."))).ToArray());
        await Post("api/v1/library/trash/confirm", new { confirmation }, ct);
        return new(batch, 0, []);
    });

    // Ohne Papierkorb: endgültig. Jede Datei meldet für sich, was aus ihr wurde.
    public Task<Removal> DeleteTracks(Track[] tracks, CancellationToken ct) => RemoveInBatches(tracks, ct, async batch =>
    {
        var reply = await Delete("delete/batch", ct, new { files = batch.Select(t => t.File!).ToArray() });
        var results = reply.Obj("results");
        var gone = new List<Track>();
        var failed = new List<(Track, string)>();
        var released = 0;
        foreach (var track in batch)
        {
            var result = results.Obj(track.File!);
            if (result.Bool("deleted")) gone.Add(track);
            else if (result.Bool("released")) { gone.Add(track); released++; }
            else failed.Add((track, result.Str("error") switch
            {
                "Only an admin or whoever downloaded it can delete this song" => Lang.T("Das darf nur ein Administrator oder wer den Titel geladen hat."),
                "File not found" => Lang.T("Die Datei ist nicht mehr da."),
                "" => Lang.T("Der Server hat den Titel nicht gelöscht."),
                var other => "Server: " + other
            }));
        }
        return new(gone.ToArray(), released, failed.ToArray());
    });

    // Scheitert ein Paket, gehen die übrigen trotzdem. Nur ohne Anmeldung oder ohne Verbindung ist Schluss. Ist dann
    // schon etwas gelöscht, kommt das als Ergebnis zurück statt als Fehler, damit die App es nachzieht.
    private static async Task<Removal> RemoveInBatches(Track[] tracks, CancellationToken ct, Func<Track[], Task<Removal>> remove)
    {
        var gone = new List<Track>();
        var failed = new List<(Track, string)>();
        var released = 0;
        var done = 0;
        foreach (var batch in tracks.Chunk(RemovalBatch))
        {
            var stop = false;
            try
            {
                var result = await remove(batch);
                gone.AddRange(result.Gone);
                failed.AddRange(result.Failed);
                released += result.Released;
            }
            catch (ApiException ex) when (ex.Status != HttpStatusCode.Unauthorized || gone.Count > 0)
            {
                var reason = ex.Code == "track_is_playing"
                    ? Lang.T("Einer der Titel wird gerade abgespielt, vielleicht auf einem anderen Gerät.") : ex.Message;
                failed.AddRange(batch.Select(t => (t, reason)));
                stop = ex.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && gone.Count > 0
                && ex is HttpRequestException or OperationCanceledException or IOException or JsonException)
            {
                failed.AddRange(batch.Select(t => (t, Lang.T("Der Server ist nicht erreichbar."))));
                stop = true;
            }
            done += batch.Length;
            if (!stop) continue;
            failed.AddRange(tracks.Skip(done).Select(t => (t, failed[^1].Item2)));
            break;
        }
        return new(gone.ToArray(), released, failed.ToArray());
    }
}
