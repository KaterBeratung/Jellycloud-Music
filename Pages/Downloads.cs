using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;

namespace JellycloudMusic;

// Warteschlange des Servers, Fehlgeschlagenes und unvollständige Playlists.
public sealed partial class MainWindow
{
    private View DownloadsView() => new("Downloads", async kit =>
    {
        var rows = (await kit.Api.Get("api/queue", kit.Ct)).Items();
        var state = await kit.Api.Get("api/queue/state", kit.Ct);
        var active = rows.Count(r => r.Str("status") is "queued" or "downloading");
        var paused = state.Bool("paused");
        kit.Title("Downloads", $"{active} aktiv  ·  {rows.Length} in der Liste" + (paused ? "  ·  angehalten" : ""));

        async Task Change(Func<Task> request, bool admin = false)
        {
            if (!await EnsureWeb(admin)) return;
            await request();
            await kit.Reload();
        }
        var actions = new List<UIElement>();
        if (kit.Api.Admin || !kit.Api.SignedIn)
            actions.Add(kit.Button(paused ? "Fortsetzen" : "Anhalten", () => Change(() => kit.Api.Post(paused ? "api/queue/resume" : "api/queue/pause", null, kit.Ct), true),
                paused ? "\uF5B0" : "\uF8AE", paused));
        actions.Add(kit.Button("Fertige ausblenden", () => Change(() => kit.Api.Delete("api/queue/completed", kit.Ct)), "\uE73E", enabled: rows.Any(r => r.Str("status") == "done")));
        actions.Add(kit.Button("Liste leeren", async () =>
        {
            if (await ConfirmDelete("Warteschlange leeren?", "Wartende Downloads werden abgebrochen. Geladene Dateien bleiben.", "Leeren"))
                await Change(() => kit.Api.Delete("api/queue", kit.Ct));
        }, "\uE74D", enabled: rows.Length > 0));
        if (!kit.Api.LibraryOnly)
            actions.Add(kit.Button("Musik hinzufügen", () => { Open(DiscoverView()); return Task.CompletedTask; }, "\uE710"));
        kit.Actions(actions.ToArray());

        if (rows.Length == 0) kit.Note("Gerade wird nichts geladen. Unter „Entdecken“ findest du Musik zum Laden.");
        else
        {
            var card = kit.Card();
            var order = rows.OrderBy(r => r.Str("status") switch { "downloading" => 0, "queued" => 1, "error" => 2, _ => 3 }).ThenBy(r => r.Num("position"));
            foreach (var job in order.Take(200))
            {
                var song = job.Obj("song");
                var status = job.Str("status");
                var progress = job.Num("progress");
                var text = status switch
                {
                    "queued" => "Wartet", "downloading" => $"Wird geladen · {progress:0} %",
                    "done" => "Fertig", "error" => "Fehler · " + job.Str("message"), _ => status
                };
                var key = song.Str("song_id", song.Str("url"));
                kit.LinkedRow(card, CatalogEntry.NameOf(song), Under(Names(new CatalogEntry(song)), text, status == "error"),
                    kit.Cover(song.Str("cover_url"), CatalogEntry.NameOf(song), 44), null,
                    status == "error" ? kit.Icon("\uE72C", "Erneut versuchen", () => Change(() => Retry(kit.Api, song))) : null,
                    status == "downloading" ? null : kit.Icon("\uE711", "Aus der Liste entfernen", () => Change(() => kit.Api.Delete("api/queue/item?song_id=" + Downtify.Q(key), kit.Ct))));
                if (status == "downloading") kit.Bar(card, progress);
            }
        }

        if (kit.Api.SignedIn)
        {
            var missing = await Optional(kit.Api.Get("api/queue/missing", kit.Ct), kit.Ct);
            var lost = missing.Items("songs");
            if (lost.Length > 0)
            {
                kit.Heading("Nicht geladen");
                var card = kit.Card();
                foreach (var song in lost.Take(60))
                {
                    var row = song.Obj("song");
                    kit.LinkedRow(card, song.Str("name"), Under(song.Strings("artists"), song.Str("error") + $"  ·  {song.Int("attempts")} Versuche", true),
                        kit.Cover(row.Str("cover_url"), song.Str("name"), 44), null,
                        row.ValueKind == JsonValueKind.Object ? kit.Button("Erneut", () => Change(() => Retry(kit.Api, row))) : null);
                }
            }
        }

        var batches = (await Optional(kit.Api.Get("api/playlists/incomplete", kit.Ct), kit.Ct)).Items("playlists");
        if (batches.Length > 0)
        {
            kit.Heading("Unvollständige Playlists");
            var card = kit.Card();
            foreach (var batch in batches)
            {
                var id = batch.Str("spotify_playlist_id");
                kit.Row(card, batch.Str("playlist_name"), $"{batch.Int("downloaded_count")} von {batch.Int("expected_count")} geladen", null, null,
                    kit.Button("Fehlende laden", () => Change(() => kit.Api.Post("api/playlists/incomplete/download-missing",
                        new Dictionary<string, object> { ["spotify_playlist_id"] = id }, kit.Ct)), Icons.ToServer),
                    kit.Menu(("Vorhandene verknüpfen", () => Change(() => kit.Api.Post("api/playlists/batches/" + Downtify.Q(id) + "/link-existing", null, kit.Ct))),
                        ("Mit Dateien löschen", async () =>
                        {
                            if (await ConfirmDelete("Playlist samt Dateien löschen?", "Ohne Papierkorb werden die Audiodateien endgültig gelöscht."))
                                await Change(() => kit.Api.Delete("api/playlists/batches/" + Downtify.Q(id), kit.Ct));
                        })));
            }
        }

        if (kit.Api.Admin)
        {
            var excluded = (await Optional(kit.Api.Get("api/v1/download-policy/exclusions", kit.Ct), kit.Ct)).Items("items");
            if (excluded.Length > 0)
            {
                kit.Heading("Vom Laden ausgeschlossen");
                var card = kit.Card();
                foreach (var item in excluded)
                    kit.LinkedRow(card, item.Str("title"), Under(Names(item.Str("artist")), item.Str("reason")), null, null,
                        kit.Button("Wieder zulassen", () => Change(() => kit.Api.Delete("api/v1/download-policy/exclusions/" + Downtify.Q(item.Str("id")), kit.Ct))));
            }
        }
        kit.Every(active > 0 ? 3 : 20);
    });

    private static Task Retry(Downtify api, JsonElement song) => api.Post("api/download/batch",
        new Dictionary<string, object> { ["songs"] = new[] { song }, ["skip_if_in_library"] = true, ["generate_m3u"] = false }, default);
}
