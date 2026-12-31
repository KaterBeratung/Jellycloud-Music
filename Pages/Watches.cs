using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;

namespace JellycloudMusic;

// Beobachtete Künstler und Playlists: Downtify lädt Neues von selbst.
public sealed partial class MainWindow
{
    private static readonly (string Value, string Label)[] Intervals =
    [
        ("15", "Alle 15 Minuten"), ("30", "Alle 30 Minuten"), ("60", "Stündlich"), ("180", "Alle 3 Stunden"),
        ("360", "Alle 6 Stunden"), ("720", "Alle 12 Stunden"), ("1440", "Täglich"), ("4320", "Alle 3 Tage"),
        ("10080", "Wöchentlich"), ("20160", "Alle 2 Wochen"), ("43200", "Monatlich")
    ];

    private static string Interval(int minutes) =>
        Intervals.FirstOrDefault(i => i.Value == minutes.ToString()).Label ?? $"Alle {minutes} Minuten";

    private async Task AddWatch(string url, string kind, string name)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var inputs = new List<Input> { new("Wie oft prüfen", "1440", Options: Intervals) };
        if (kind == "artist")
            inputs.Add(new("Was laden", "new", Options: [("new", "Nur neue Veröffentlichungen"), ("all", "Auch alle bisherigen")]));
        var input = await Ask("Beobachten · " + name, "Beobachten", inputs.ToArray());
        if (input == null) return;
        var body = new Dictionary<string, object> { ["url"] = url, ["interval_minutes"] = int.Parse(input[0]) };
        if (kind == "artist")
        {
            body["new_only"] = input[1] == "new";
            body["release_types"] = new[] { "album", "single", "ep" };
        }
        await api.Post("api/monitor/playlists", body, lifetime.Token);
        Message(Notice, "Wird beobachtet · " + name);
    }

    private async Task WatchArtist(string name)
    {
        if (server is not { } api) return;
        var found = (await api.Get("api/artists/search?query=" + Downtify.Q(name), lifetime.Token)).Items();
        if (found.Length == 0) { Message(Notice, "Kein passender Künstler gefunden · " + name); return; }
        // Von selbst nur, wenn es genau einen dieses Namens gibt und er genau so geschrieben ist. Sonst würde
        // Downtify womöglich die Titel eines anderen laden.
        var same = Music.Namesakes(found, name, a => a.Str("name"));
        var match = same.FirstOrDefault();
        if (same.Length != 1 || match.Str("name") != name)
        {
            var offered = same.Length > 0 ? same : found;
            var options = offered.Select((a, i) => (i.ToString(), a.Str("name"))).ToArray();
            var choice = await Ask("Welcher Künstler?", "Weiter", new Input("Treffer", "0", Options: options));
            if (choice == null) return;
            match = offered[int.Parse(choice[0])];
        }
        var url = match.Str("url");
        if (url.Length == 0) url = "https://music.youtube.com/channel/" + match.Str("artist_id");
        await AddWatch(url, "artist", match.Str("name"));
    }

    private View WatchesView() => new("Watches", async kit =>
    {
        var watches = (await kit.Api.Get("api/monitor/playlists", kit.Ct)).Items();
        kit.Title("Beobachten", "Neue Veröffentlichungen und Playlist-Änderungen lädt Downtify von selbst.");
        kit.Actions(
            kit.Button("Link beobachten", async () =>
            {
                var url = await Prompt("Link beobachten", "Spotify-, YouTube-Music-, Deezer-, ListenBrainz- oder MusicBrainz-Link", action: "Weiter");
                if (url == null) return;
                await AddWatch(url, url.Contains("artist") || url.Contains("/channel/") || url.Contains("/@") ? "artist" : "playlist", url);
                await kit.Reload();
            }, "\uE710", true),
            kit.Button("Künstler beobachten", async () =>
            {
                var name = await Prompt("Künstler beobachten", "Name", action: "Suchen");
                if (name == null) return;
                await WatchArtist(name);
                await kit.Reload();
            }, "\uE77B"),
            kit.Button("Vorschläge", () => { Open(SuggestionsView()); return Task.CompletedTask; }, "\uE734"),
            kit.Button("Fehlende Veröffentlichungen", () => { Open(WantedView()); return Task.CompletedTask; }, "\uE9CE"));
        if (watches.Length == 0) { kit.Note("Noch wird nichts beobachtet."); return; }

        if (kit.Api.SignedIn)
        {
            var totals = (await Optional(kit.Api.Get("api/monitor/stats?days=30", kit.Ct), kit.Ct)).Obj("totals");
            if (totals.ValueKind == JsonValueKind.Object)
                kit.Stats((totals.Int("watches").ToString(), "Beobachtungen"), (totals.Int("files").ToString(), "Dateien"), (JsonRead.Size(totals.Num("bytes")), "Speicher"));
        }

        var card = kit.Card();
        foreach (var watch in watches)
        {
            var id = watch.Int("id");
            var kind = watch.Str("kind");
            var name = watch.Str("name", watch.Str("url"));
            var parts = new List<string>
            {
                kind switch { "artist" => "Künstler", "podcast" => "Podcast", _ => "Playlist" },
                Interval(watch.Int("interval_minutes"))
            };
            if (watch.Num("last_track_count") > 0) parts.Add(watch.Int("last_track_count") + " Titel");
            if (watch.When("last_checked") is { Length: > 0 } checkedAt) parts.Add("geprüft " + checkedAt);
            if (!watch.Bool("enabled", true)) parts.Add("pausiert");
            if (watch.Obj("read_failure").ValueKind is JsonValueKind.Object or JsonValueKind.String) parts.Add("Quelle nicht lesbar");

            async Task Change(Func<Task> request)
            {
                if (!await EnsureWeb()) return;
                await request();
                await kit.Reload();
            }
            var more = new List<(string, Func<Task>)>
            {
                ("Geladene Titel", async () => { if (await EnsureWeb()) Open(WatchTracksView(id, name)); }),
                ("Prüfintervall ändern", () => Change(async () =>
                {
                    var input = await Ask(name, "Speichern", new Input("Wie oft prüfen", watch.Str("interval_minutes"), Options: Intervals));
                    if (input != null) await kit.Api.Patch("api/monitor/playlists/" + id, new Dictionary<string, object> { ["interval_minutes"] = int.Parse(input[0]) }, kit.Ct);
                })),
                (watch.Bool("enabled", true) ? "Pausieren" : "Fortsetzen", () => Change(() => kit.Api.Patch("api/monitor/playlists/" + id, new { enabled = !watch.Bool("enabled", true) }, kit.Ct))),
                ("Link ändern", () => Change(async () =>
                {
                    var url = await Prompt(name, "Link", watch.Str("url"));
                    if (url != null) await kit.Api.Patch("api/monitor/playlists/" + id, new { url }, kit.Ct);
                })),
                ("Entfernen", () => Change(async () =>
                {
                    if (await ConfirmOnce("watch", "Nicht mehr beobachten?",name + "\n\nGeladene Dateien bleiben erhalten.", "Entfernen"))
                        await kit.Api.Delete("api/monitor/playlists/" + id, kit.Ct);
                }))
            };
            if (kind == "artist")
                more.Insert(0, ("Veröffentlichungen", async () => { if (await EnsureWeb()) Open(ReleasesView(id, name)); }));
            kit.Row(card, name, string.Join("  ·  ", parts),
                kind switch { "artist" => kit.Face(name), "playlist" => kit.WatchCover(id, watch.Str("url"), name), _ => kit.Cover((string?)null, name, 44) }, null,
                kit.Button("Jetzt prüfen", () => Change(async () =>
                {
                    await kit.Api.Post("api/monitor/playlists/" + id + "/check", null, kit.Ct);
                    Message(Notice, "Prüfung gestartet · " + name);
                })),
                kit.Menu(more.ToArray()));
        }
    });

    private View WatchTracksView(int id, string name) => new("Watches", async kit =>
    {
        var data = await kit.Api.Get($"api/monitor/playlists/{id}/tracks", kit.Ct);
        var tracks = data.Items("tracks");
        var failures = data.Items("failures");
        kit.Title(name, $"{tracks.Length} geladen  ·  {data.Int("missing")} fehlen", "BEOBACHTUNG");
        if (failures.Length > 0)
        {
            kit.Heading("Fehlgeschlagen", kit.Button("Liste zurücksetzen", async () =>
            {
                await kit.Api.Delete($"api/monitor/playlists/{id}/failures", kit.Ct);
                await kit.Reload();
            }));
            var lost = kit.Card();
            foreach (var item in failures.Take(100))
                kit.Row(lost, item.Str("name", item.Str("title", item.Str("track_id"))), item.Str("error", item.Str("message")));
        }
        if (tracks.Length == 0) return;
        var card = kit.Card();
        foreach (var row in tracks.Take(300))
        {
            var file = row.Str("file");
            var local = library.FirstOrDefault(t => t.File == file);
            void Play() => PlayNow(local!);
            var cover = kit.Cover(local, row.Str("title"), 44);
            kit.LinkedRow(card, row.Str("title", file), Under(Names(row.Str("artist")), row.Obj("watch").When("added_at"), library: true), local == null ? cover : Playable(cover, Play),
                local == null ? null : () => { Play(); return Task.CompletedTask; });
        }
    });

    private static string ReleaseState(string state) => state switch
    {
        "complete" => "Vollständig", "partly" => "Teilweise", "upcoming" => "Angekündigt", "missing" => "Fehlt",
        "skipped" => "Übersprungen", "not_watched" => "Nicht beobachtet", "off" => "Abgewählt", "not_own" => "Nicht dein Werk", _ => state
    };

    private View ReleasesView(int id, string name) => new("Watches", async kit =>
    {
        var data = await kit.Api.Get($"api/monitor/playlists/{id}/releases", kit.Ct);
        var releases = data.Items("releases");
        var inventory = data.Obj("inventory");
        var running = inventory.Bool("running") || data.Bool("checking");
        kit.Title(name, $"{releases.Length} Veröffentlichungen  ·  {data.Obj("missing").Int("tracks")} Titel fehlen"
            + (running ? $"  ·  Bestand wird geprüft {inventory.Int("done")}/{inventory.Int("total")}" : ""), "VERÖFFENTLICHUNGEN");
        kit.Actions(
            kit.Button("Künstlerseite", () => { ShowArtist(name, false); return Task.CompletedTask; }, "\uE77B"),
            kit.Button("Fehlende laden", async () =>
            {
                var result = await kit.Api.Post($"api/monitor/playlists/{id}/releases/download-missing", null, kit.Ct);
                Message(Notice, result.Int("started") > 0 ? "Fehlende Titel werden geladen" : "Nichts zu laden");
                await kit.Reload();
            }, Icons.ToServer, true, !running),
            kit.Button("Bestand prüfen", async () =>
            {
                await kit.Api.Post($"api/monitor/playlists/{id}/releases/inventory", null, kit.Ct);
                await kit.Reload();
            }, "\uE72C", enabled: !running));
        var card = kit.Card();
        foreach (var release in releases)
        {
            var ids = release.Strings("album_ids");
            var url = release.Str("url");
            var total = release.Int("total");
            async Task Choose(string choice)
            {
                await kit.Api.Patch($"api/monitor/playlists/{id}/releases", new Dictionary<string, object> { ["album_ids"] = ids, ["choice"] = choice }, kit.Ct);
                await kit.Reload();
            }
            kit.Row(card, release.Str("name"),
                string.Join("  ·  ", new[] { release.Str("release_type"), release.Str("year"), ReleaseState(release.Str("state")), total > 0 ? $"{release.Int("have")}/{total}" : "" }.Where(x => x.Length > 0)),
                kit.Cover(release.Str("cover_url"), release.Str("name"), 48),
                url.Length == 0 ? null : () => { Open(LinkView(url)); return Task.CompletedTask; },
                release.Bool("wanted") ? kit.Value("Gewünscht") : null,
                kit.Menu(("Laden wollen", () => Choose("on")), ("Nicht laden", () => Choose("off")), ("Wie eingestellt", () => Choose(""))));
        }
        if (running) kit.Every(4);
    });

    private View WantedView() => new("Watches", async kit =>
    {
        if (!Unlocked(kit)) return;
        var data = await kit.Api.Get("api/monitor/wanted", kit.Ct);
        var totals = data.Obj("totals");
        var job = data.Obj("job");
        var running = job.Bool("running");
        kit.Title("Fehlende Veröffentlichungen", "Über alle beobachteten Künstler");
        kit.Stats((totals.Int("releases").ToString(), "Veröffentlichungen"), (totals.Int("tracks").ToString(), "Titel"),
            (totals.Int("artists").ToString(), "Künstler"), (totals.Int("upcoming").ToString(), "Angekündigt"));
        async Task Start(string action)
        {
            await kit.Api.Post("api/monitor/wanted/" + action, null, kit.Ct);
            await kit.Reload();
        }
        kit.Actions(
            kit.Button("Alle prüfen", () => Start("check-all"), "\uE72C", enabled: !running),
            kit.Button("Alles Fehlende laden", () => Start("download-all"), Icons.ToServer, true, !running && totals.Int("tracks") > 0),
            kit.Button("Abbrechen", () => Start("stop"), "\uE71A", enabled: running));
        if (running)
        {
            kit.Note($"{(job.Str("kind") == "check" ? "Wird geprüft" : "Wird geladen")} · {job.Int("done")} von {job.Int("total")}  {job.Str("current")}");
            kit.Every(4);
        }
        var card = kit.Card();
        foreach (var artist in data.Items("artists"))
        {
            var watch = artist.Obj("watch");
            var missing = artist.Obj("missing");
            var id = watch.Int("id");
            var name = watch.Str("name");
            kit.Row(card, name, $"{missing.Int("releases")} Veröffentlichungen  ·  {missing.Int("tracks")} Titel fehlen" + (artist.Int("unchecked") > 0 ? $"  ·  {artist.Int("unchecked")} ungeprüft" : ""),
                kit.Face(name), () => { Open(ReleasesView(id, name)); return Task.CompletedTask; });
        }
    });

    private View SuggestionsView() => new("Watches", async kit =>
    {
        if (!Unlocked(kit)) return;
        var data = await kit.Api.Get("api/monitor/artist-suggestions?limit=30", kit.Ct);
        kit.Title("Vorschläge", "Künstler aus deiner Mediathek, die du noch nicht beobachtest");
        foreach (var (group, label) in new[] { ("listening", "Am meisten gehört"), ("library", "Am meisten in der Mediathek") })
        {
            var items = data.Obj(group).Items("items");
            if (items.Length == 0) continue;
            kit.Heading(label);
            var card = kit.Card();
            foreach (var item in items)
            {
                var name = item.Str("name");
                kit.Row(card, name, $"{item.Int("track_count")} Titel  ·  {item.Int("album_count")} Alben" + (item.Int("plays") > 0 ? $"  ·  {item.Int("plays")}-mal gehört" : ""),
                    kit.Face(name), () => { ShowArtist(name, false); return Task.CompletedTask; },
                    kit.Button("Beobachten", async () => { await WatchArtist(name); }));
            }
        }
    });
}
