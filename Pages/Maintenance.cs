using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace JellycloudMusic;

// Papierkorb, Wartung mit Doktor, Werkzeuge für die Bibliothek und Sicherungen.
public sealed partial class MainWindow
{
    private View TrashView() => new("Manage", async kit =>
    {
        kit.Title("Papierkorb");
        if (!Unlocked(kit, admin: true)) return;
        var capabilities = await kit.Api.Get("api/v1/library/trash/capabilities", kit.Ct);
        if (!capabilities.Bool("enabled"))
        {
            kit.Note("Der Papierkorb ist auf dem Server nicht eingerichtet. Ohne ihn wird Gelöschtes sofort entfernt. Eingerichtet wird er auf dem Server selbst (Trash-Ordner in der Konfiguration von Downtify).");
            return;
        }
        var data = await kit.Api.Get("api/v1/library/trash?offset=0&limit=200", kit.Ct);
        var items = data.Items("items");
        kit.Note($"{data.Int("total")} Einträge  ·  {JsonRead.Size(data.Num("size"))}  ·  Aufbewahrung {capabilities.Int("retention_days", 30)} Tage");
        if (items.Length == 0) return;
        async Task Restore(string[] ids)
        {
            await kit.Api.Post("api/v1/library/trash/restore", new { ids }, kit.Ct);
            await Task.Delay(800, kit.Ct);
            await RefreshLibrary();
            await kit.Reload();
        }
        kit.Actions(kit.Button("Alle wiederherstellen", () => Restore(items.Select(i => i.Str("id")).ToArray()), "\uE7A7"));
        var card = kit.Card();
        foreach (var item in items)
        {
            var id = item.Str("id");
            var meta = item.Obj("metadata");
            kit.Row(card, meta.Str("title", item.Str("file")), string.Join("  ·  ", new[] { meta.Str("artist"), item.Str("state"), "bis " + item.When("expires_at") }.Where(x => x.Length > 0)),
                null, null,
                item.Str("state") == "error" ? kit.Button("Erneut versuchen", async () => { await kit.Api.Post("api/v1/library/trash/retry", new { ids = new[] { id } }, kit.Ct); await kit.Reload(); }) : null,
                kit.Button("Wiederherstellen", () => Restore([id])),
                kit.Menu(("Erneutes Laden erlauben", () => kit.Api.Post("api/v1/library/trash/allow-download", new { ids = new[] { id } }, kit.Ct))));
        }
    });

    private static string DoctorName(string kind, string fallback = "") => kind switch
    {
        "health" or "doctor_health" => "Gesundheitsprüfung", "broken" or "doctor_broken" => "Defekte Dateien",
        "formats" or "doctor_formats" => "Formate", "albums" => "Unvollständige Alben", "slskd" => "slskd-Reste",
        "loudness" => "Lautheit messen", "ratings" => "Navidrome-Bewertungen", "artist_art_sharpen" => "Künstlerbilder schärfen",
        "cover_upgrade" => "Cover verbessern", "upgrade_scan" => "Bibliothek auf fehlende Angaben prüfen",
        "upgrade_run" or "upgrade" => "Bibliothek aufwerten", "doctor_convert" => "In MP3 umwandeln", "doctor_redownload" => "Neu herunterladen",
        "doctor_dedupe" => "Duplikate zusammenführen", "doctor_merge" => "Zusammenführen", "doctor_playlists" => "Playlists zusammenführen",
        "doctor_albums" => "Unvollständige Alben", "doctor_navidrome" => "Navidrome reparieren", _ => fallback.Length > 0 ? fallback : kind
    };

    private static string JobState(string state) => state switch
    {
        "done" => "Fertig", "failed" or "error" => "Fehlgeschlagen", "cancelled" => "Abgebrochen", "interrupted" => "Unterbrochen",
        "running" => "Läuft", "scanning" => "Wird geprüft", "paused" => "Angehalten", "idle" or "" => "Bereit", "waiting" => "Wartet", _ => state
    };

    private View MaintenanceView() => new("Manage", async kit =>
    {
        kit.Title("Wartung und Doktor");
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/maintenance", kit.Ct);
        var doctor = await kit.Api.Get("api/doctor", kit.Ct);
        var job = doctor.Obj("job");
        var busy = job.Str("state") == "running";

        async Task Start(string path, object? body = null)
        {
            var result = await kit.Api.Post(path, body, kit.Ct);
            if (result.Bool("waiting")) Message(Notice, "In die Wartungsschlange gestellt · Platz " + result.Int("position"));
            await kit.Reload();
        }

        var running = data.Items("running");
        var waiting = data.Items("waiting");
        if (running.Length + waiting.Length > 0 || busy)
        {
            kit.Heading("Läuft gerade", kit.Button(data.Bool("paused") ? "Fortsetzen" : "Anhalten", () => Start("api/maintenance/pause", new { paused = !data.Bool("paused") })));
            var card = kit.Card();
            foreach (var run in running)
            {
                var total = run.Num("total");
                kit.Row(card, DoctorName(run.Str("kind"), run.Str("title")), total > 0 ? $"{run.Int("done")} von {run.Int("total")}  {run.Str("step")}" : run.Str("step"));
                if (total > 0) kit.Bar(card, run.Num("done") / total * 100);
            }
            if (busy)
            {
                var progress = job.Obj("progress");
                kit.Row(card, "Doktor: " + DoctorName(job.Str("kind")), $"{progress.Int("done")} von {progress.Int("total")}  {progress.Str("step")}", null, null,
                    kit.Button("Abbrechen", () => Start("api/doctor/cancel")));
                if (progress.Num("total") > 0) kit.Bar(card, progress.Num("done") / progress.Num("total") * 100);
            }
            foreach (var run in waiting)
                kit.Row(card, DoctorName(run.Str("kind"), run.Str("title")), "Wartet · Platz " + run.Int("position"), null, null,
                    kit.Icon("\uE711", "Entfernen", async () => { await kit.Api.Delete("api/maintenance/runs/" + run.Str("run_id"), kit.Ct); await kit.Reload(); }));
        }

        kit.Heading("Prüfen");
        var checks = kit.Card();
        foreach (var (title, help, path, body) in new (string, string, string, object?)[]
        {
            ("Gesundheitsprüfung", "Duplikate, verwaiste Einträge und Playlists", "api/doctor/scan", null),
            ("Defekte Dateien", "Unvollständige oder unlesbare Audiodateien", "api/doctor/broken/scan", new { thorough = false }),
            ("Unvollständige Alben", "Fehlende Titel finden", "api/doctor/albums/scan", new Dictionary<string, object> { ["min_songs"] = 1, ["compilations"] = false }),
            ("slskd-Reste", "Übrig gebliebene Downloads", "api/doctor/slskd/scan", null)
        })
        {
            kit.Row(checks, title, help, null, null, kit.Button("Prüfen", () => Start(path, body), enabled: !busy));
        }
        kit.Row(checks, "Formate", "Dateien in unerwünschtem Format finden und umwandeln", null, null, kit.Button("Prüfen", async () =>
        {
            var formats = await Prompt("Formate prüfen", "Welche Formate? (mit Komma getrennt)", "wav, aiff, ape", "Prüfen");
            if (formats != null) await Start("api/doctor/formats/scan", new { formats = formats.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) });
        }, enabled: !busy));
        foreach (var task in data.Items("startable").Where(t => !t.Str("kind").StartsWith("doctor_")))
            kit.Row(checks, DoctorName(task.Str("kind"), task.Str("title")), "", null, null,
                kit.Button("Starten", () => Start("api/maintenance/start/" + task.Str("kind")), enabled: task.Bool("can_start", true)));

        DoctorResults(kit, doctor, Start);

        var sweep = await Optional(kit.Api.Get("api/monitor/reconcile", kit.Ct), kit.Ct);
        if (sweep.ValueKind == JsonValueKind.Object) Reconciliation(kit, sweep, Start);

        var history = data.Items("history");
        if (history.Length > 0)
        {
            kit.Heading("Verlauf");
            var card = kit.Card();
            foreach (var run in history.Take(20))
                kit.Row(card, DoctorName(run.Str("kind"), run.Str("title")), $"{JobState(run.Str("state"))}  ·  {run.When("finished_at")}  {run.Str("error")}");
        }
        if (busy || running.Length > 0) kit.Every(3);
    });

    // Downtify vergisst stündlich Songs, die aus dem Ordner verschwunden sind, damit die Beobachtung sie neu lädt.
    private void Reconciliation(PageKit kit, JsonElement sweep, Func<string, object?, Task> start)
    {
        var held = sweep.Obj("held");
        var removed = sweep.Items("removed");
        kit.Heading("Abgleich der Beobachtungen");
        var card = kit.Card();
        if (held.ValueKind == JsonValueKind.Object)
            kit.Row(card, $"{held.Int("count")} Songs fehlen", "So viele auf einmal vergisst Downtify nicht von selbst. Prüfe zuerst, ob der Musikordner erreichbar ist.", null, null,
                kit.Button("Trotzdem vergessen", async () =>
                {
                    if (await ConfirmDelete("Fehlende Songs vergessen?", "Die Beobachtungen laden diese Songs erneut herunter.", "Vergessen"))
                        await start("api/monitor/reconcile/forget", null);
                }));
        else kit.Row(card, "Alles stimmig", removed.Length > 0 ? $"{removed.Length} zuletzt vergessene Songs" : "Keine Songs vergessen", null, null,
            removed.Length > 0 ? kit.Button("Liste leeren", () => start("api/monitor/reconcile/clear", null)) : null);
        foreach (var song in removed.Take(20))
            kit.Row(card, song.Str("title", song.Str("name", song.Str("file"))), string.Join("  ·  ", new[] { song.Str("artist"), song.Str("playlist"), song.When("at") }.Where(x => x.Length > 0)));
    }

    // Ergebnisse der letzten Prüfungen mit den passenden Reparaturen.
    private void DoctorResults(PageKit kit, JsonElement doctor, Func<string, object?, Task> start)
    {
        var last = doctor.Obj("last");
        if (last.ValueKind != JsonValueKind.Object) return;
        foreach (var entry in last.EnumerateObject())
        {
            var result = entry.Value.Obj("result");
            if (result.ValueKind != JsonValueKind.Object) continue;
            var kind = entry.Name;
            kit.Heading("Ergebnis: " + DoctorName(kind) + "  ·  " + entry.Value.When("at"));
            if (kind.Contains("health") || result.Has("duplicates"))
            {
                var groups = result.Obj("duplicates").Items("groups");
                if (groups.Length == 0) kit.Note("Keine Duplikate gefunden.");
                else
                {
                    var card = kit.Card();
                    foreach (var group in groups.Take(50))
                    {
                        var files = group.Items("files").Select(f => f.ValueKind == JsonValueKind.String ? f.GetString()! : f.Str("file", f.Str("path"))).Where(f => f.Length > 0).ToArray();
                        if (files.Length < 2) continue;
                        kit.Row(card, group.Str("title") + " – " + group.Str("artist"), string.Join("\n", files), null, null,
                            kit.Button("Zusammenführen", async () =>
                            {
                                var input = await Ask("Welche Datei behalten?", "Zusammenführen", new Input("Behalten", files[0], Options: files.Select(f => (f, f)).ToArray()));
                                if (input != null) await start("api/doctor/duplicates/merge", new { keep = input[0], remove = files.Where(f => f != input[0]).Take(20).ToArray() });
                            }),
                            kit.Button("Beide behalten", () => start("api/doctor/duplicates/keep", new { files })));
                    }
                }
                DuplicatePlaylists(kit, result, start);
            }
            else if (result.Has("albums"))
            {
                var found = result.Items("albums");
                if (found.Length == 0) { kit.Note("Alle Alben sind vollständig."); continue; }
                var card = kit.Card();
                foreach (var album in found.Take(80))
                {
                    var body = new { albums = new[] { new { artist = album.Str("artist"), album = album.Str("title") } } };
                    kit.Row(card, album.Str("title"), $"{album.Str("artist")}  ·  {album.Int("owned")} von {album.Int("total")} Titeln", null, null,
                        kit.Button("Fehlende laden", () => start("api/doctor/albums/download", body)),
                        kit.Menu(("Ignorieren", () => start("api/doctor/albums/ignore", body))));
                }
            }
            else if (result.Has("files"))
            {
                var files = result.Items("files");
                var names = files.Select(f => f.Str("file", f.Str("path"))).Where(f => f.Length > 0).ToArray();
                if (names.Length == 0) { kit.Note("Nichts gefunden."); continue; }
                var convert = kind.Contains("format") || result.Has("formats");
                kit.Actions(kit.Button(convert ? "Alle umwandeln" : "Alle neu laden", async () =>
                {
                    if (await Confirm($"{names.Length} Dateien bearbeiten?", convert ? "Die Dateien werden umgewandelt." : "Die defekten Dateien werden erneut heruntergeladen.", "Starten"))
                        await start(convert ? "api/doctor/formats/convert" : "api/doctor/broken/redownload", new { files = names });
                }, "\uE90F", true));
                var card = kit.Card();
                foreach (var file in files.Take(80)) kit.Row(card, file.Str("file", file.Str("path")), file.Str("reason", file.Str("detail")));
            }
            else if (result.Has("checked") || result.Has("summary"))
            {
                kit.Note("Geprüft. Bestätigte Reste können jetzt entfernt werden.");
                kit.Actions(kit.Button("Reste entfernen", () => start("api/doctor/slskd/clean", new { files = Array.Empty<string>() }), "\uE74D"),
                    kit.Button("Downloads wieder freigeben", () => start("api/doctor/slskd/release", null)));
            }
            var leftovers = result.Items("leftovers").Select(f => f.Str("file", f.Str("path"))).Where(f => f.Length > 0).ToArray();
            if (leftovers.Length > 0 && kind.Contains("broken"))
                kit.Actions(kit.Button($"{leftovers.Length} Restdateien entfernen", () => start("api/doctor/broken/leftovers/clean", new { files = leftovers }), "\uE74D"));
        }
    }

    private void DuplicatePlaylists(PageKit kit, JsonElement result, Func<string, object?, Task> start)
    {
        var lists = result.Obj("playlists").Items("groups");
        if (lists.Length > 0)
        {
            kit.Heading("Doppelte Playlists");
            var card = kit.Card();
            foreach (var group in lists.Take(40))
            {
                var members = group.Items("members");
                var paths = members.Select(m => m.Str("path")).Where(p => p.Length > 0).ToArray();
                if (paths.Length < 2) continue;
                kit.Row(card, members[0].Str("name"), string.Join("\n", members.Select(m => $"{m.Str("path")}  ·  {m.Int("songs")} Titel")) + $"\nZusammen: {group.Int("songs_after")} Titel", null, null,
                    kit.Button("Zusammenführen", async () =>
                    {
                        if (await Confirm("Playlists zusammenführen?", $"Es bleibt eine Playlist mit {group.Int("songs_after")} Titeln.", "Zusammenführen"))
                            await start("api/doctor/playlists/merge", new { paths });
                    }),
                    kit.Button("Getrennt lassen", () => start("api/doctor/playlists/apply", new { merge = Array.Empty<string[]>(), apart = new[] { paths } })));
            }
        }
        var navidrome = result.Obj("navidrome");
        var orphans = navidrome.Items("orphans");
        var doubles = navidrome.Items("duplicates");
        if (orphans.Length + doubles.Length == 0) return;
        kit.Heading("Navidrome");
        var box = kit.Card();
        if (orphans.Length > 0)
            kit.Row(box, $"{orphans.Length} verwaiste Playlists", string.Join(", ", orphans.Select(o => o.Str("name"))), null, null,
                kit.Button("Entfernen", async () =>
                {
                    if (await ConfirmDelete("Verwaiste Playlists entfernen?", "Sie werden in Navidrome gelöscht. Die Musik bleibt erhalten.", "Entfernen"))
                        await start("api/doctor/navidrome/repair", new Dictionary<string, object> { ["delete"] = orphans.Select(o => o.Str("id")).ToArray() });
                }));
        foreach (var group in doubles.Take(40))
        {
            var members = group.Items("members");
            var choices = members.Select(m => (m.Str("id"), $"{m.Str("name")}  ·  {m.Int("songs")} Titel  ·  {(m.Str("kind") == "import" ? "importiert" : "von Downtify")}")).ToArray();
            if (choices.Length < 2) continue;
            kit.Row(box, group.Str("name"), $"{choices.Length}-mal in Navidrome", null, null, kit.Button("Aufräumen", async () =>
            {
                var input = await Ask("Welche Playlist behalten?", "Die anderen löschen", new Input("Behalten", choices[0].Item1, Options: choices));
                if (input != null) await start("api/doctor/navidrome/repair", new Dictionary<string, object> { ["delete"] = choices.Select(c => c.Item1).Where(id => id != input[0]).ToArray() });
            }));
        }
    }

    private View ToolsView() => new("Manage", async kit =>
    {
        kit.Title("Werkzeuge", "Verbessern, was schon auf dem Server liegt");
        if (!Unlocked(kit, admin: true)) return;
        async Task Start(string path, object? body = null)
        {
            var result = await kit.Api.Post(path, body, kit.Ct);
            Message(Notice, result.Bool("waiting") ? "In die Wartungsschlange gestellt" : "Gestartet");
            await kit.Reload();
        }
        var summary = await Optional(kit.Api.Get("api/library/summary", kit.Ct), kit.Ct);
        if (summary.ValueKind == JsonValueKind.Object)
            kit.Stats((summary.Int("track_count").ToString("N0"), "Titel"), (summary.Int("album_count").ToString("N0"), "Alben"),
                (summary.Int("artist_count").ToString("N0"), "Künstler"), (JsonRead.Size(summary.Num("size")), "Speicher"));

        kit.Heading("Cover");
        var covers = await Optional(kit.Api.Get("api/covers/check", kit.Ct), kit.Ct);
        var card = kit.Card();
        var counts = covers.Obj("counts");
        var coversRunning = covers.Str("state") == "running";
        kit.Row(card, "Playlist- und Album-Cover verbessern",
            coversRunning ? $"Läuft: {covers.Int("done")} von {covers.Int("total")}" : counts.ValueKind == JsonValueKind.Object ? $"{counts.Int("can_upgrade")} verbesserbar, {counts.Int("upgraded")} verbessert, {counts.Int("best")} schon bestmöglich" : "Noch nicht geprüft",
            null, null,
            coversRunning ? kit.Button("Stoppen", () => Start("api/covers/check/stop")) : kit.Button("Nur prüfen", () => Start("api/covers/check", new Dictionary<string, object> { ["look_only"] = true })),
            coversRunning ? null : kit.Button("Verbessern", () => Start("api/covers/check", new Dictionary<string, object> { ["look_only"] = false }), primary: true));

        kit.Heading("Angaben und Extras nachladen");
        var upgrade = await Optional(kit.Api.Get("api/library/upgrade", kit.Ct), kit.Ct);
        var box = kit.Card();
        var upgrading = upgrade.Str("state") is "running" or "scanning" or "paused";
        kit.Row(box, "Bibliothek aufwerten", upgrade.ValueKind == JsonValueKind.Object ? "Stand: " + JobState(upgrade.Str("state")) : "", null, null,
            kit.Button("Prüfen und starten", async () =>
            {
                var input = await Ask("Bibliothek aufwerten", "Starten", new Input("Was ergänzen", "artwork,lyrics,metadata", Options:
                [("artwork,lyrics,metadata", "Cover, Songtexte und Angaben"), ("artwork", "Nur Cover"), ("lyrics", "Nur Songtexte"), ("metadata", "Nur Angaben"),
                 ("isrc,acoustid", "ISRC und Klangerkennung"), ("replaygain", "ReplayGain"), ("music_video_lookup,music_video", "Musikvideos")]));
                if (input != null) await Start("api/library/upgrade/scan", new Dictionary<string, object> { ["categories"] = input[0].Split(','), ["start_after_scan"] = true });
            }, enabled: !upgrading));
        if (upgrading)
            kit.Row(box, "Laufender Auftrag", "", null, null,
                kit.Button(upgrade.Str("state") == "paused" ? "Fortsetzen" : "Pausieren", () => Start(upgrade.Str("state") == "paused" ? "api/library/upgrade/resume" : "api/library/upgrade/pause")),
                kit.Button("Abbrechen", () => Start("api/library/upgrade/cancel")));
        var loudness = await Optional(kit.Api.Get("api/library/loudness/status", kit.Ct), kit.Ct);
        kit.Row(box, "Lautheit messen", loudness.ValueKind == JsonValueKind.Object ? $"{loudness.Int("done")} von {loudness.Int("total")} gemessen" : "", null, null,
            kit.Button(loudness.Bool("active") ? "Pausieren" : "Starten", () => Start(loudness.Bool("active") ? "api/library/loudness/pause" : "api/library/loudness/start")));
        var ratings = await Optional(kit.Api.Get("api/navidrome/ratings", kit.Ct), kit.Ct);
        if (ratings.ValueKind == JsonValueKind.Object)
            kit.Row(box, "Navidrome-Bewertungen setzen", "Sterne nach Hörhäufigkeit", null, null,
                kit.Button("Vorschau", () => Start("api/navidrome/ratings/run", new { preview = true })),
                kit.Button("Setzen", () => Start("api/navidrome/ratings/run", new { preview = false })));

        kit.Heading("Bessere Qualität");
        var youtube = await Optional(kit.Api.Get("api/library/youtube-upgrade", kit.Ct), kit.Ct);
        var quality = kit.Card();
        var yt = youtube.Obj("counts");
        var ytRunning = youtube.Bool("running");
        kit.Row(quality, "YouTube-Downloads durch slskd ersetzen",
            $"{yt.Int("waiting")} warten, {yt.Int("upgraded")} ersetzt, {yt.Int("failed")} fehlgeschlagen" + (ytRunning ? "  ·  läuft" : ""), null, null,
            kit.Button(ytRunning ? "Stoppen" : "Starten", () => Start(ytRunning ? "api/library/youtube-upgrade/stop" : "api/library/youtube-upgrade/start")),
            kit.Menu(("Fehlgeschlagene erneut versuchen", () => Start("api/library/youtube-upgrade/retry", new { })),
                ("Jede Nacht ausführen", async () => { await kit.Api.Put("api/library/youtube-upgrade/nightly", new { on = true }, kit.Ct); Message(Notice, "Läuft jede Nacht"); }),
                ("Nicht mehr nächtlich", async () => { await kit.Api.Put("api/library/youtube-upgrade/nightly", new { on = false }, kit.Ct); })));
        kit.Row(quality, "Titel mit niedriger Bitrate", "Unter 256 kbit/s finden und bessere Fassungen suchen", null,
            () => { Open(LowBitrateView()); return Task.CompletedTask; }, new FontIcon { Glyph = "\uE76C", FontSize = 12 });

        kit.Heading("Ordner und Dateien");
        var files = kit.Card();
        kit.Row(files, "Bibliothekspfade korrigieren", "Verschobene Dateien wiederfinden, veraltete Einträge entfernen", null, null, kit.Button("Korrigieren", async () =>
        {
            var result = await kit.Api.Post("api/library/reconcile", null, kit.Ct);
            await Info("Fertig", $"{result.Int("paths_updated")} Pfade korrigiert, {result.Int("pruned_stale")} veraltete Einträge entfernt.");
            await RefreshLibrary();
        }));
        kit.Row(files, "Vorhandene Musikordner einlesen", "Die Ordner aus den Server-Einstellungen", null, null, kit.Button("Einlesen", async () =>
        {
            await kit.Api.Post("api/library/external/sync", new { }, kit.Ct);
            Message(Notice, "Ordner werden eingelesen");
        }));
        kit.Row(files, "Speicherbelegung", "Nach Format und Ort, mit Prognose", null, null, kit.Button("Anzeigen", async () =>
        {
            var usage = await kit.Api.Get("api/library/usage?days=30", kit.Ct);
            var library = usage.Obj("library");
            var disk = usage.Obj("disk");
            var text = $"{library.Int("files")} Dateien, {JsonRead.Size(library.Num("bytes"))}";
            foreach (var group in new[] { "by_format", "by_location", "by_provider" })
                if (library.Obj(group) is { ValueKind: not JsonValueKind.Undefined } values)
                    text += "\n\n" + (values.ValueKind == JsonValueKind.Object
                        ? string.Join("\n", values.EnumerateObject().Select(p => p.Name + ": " + (p.Value.ValueKind == JsonValueKind.Object ? JsonRead.Size(p.Value.Num("bytes")) : p.Value.ToString())))
                        : string.Join("\n", values.Items().Select(p => p.Str("name", p.Str("format", p.Str("key"))) + ": " + JsonRead.Size(p.Num("bytes")))));
            if (disk.Num("total") > 0) text += $"\n\nLaufwerk: {JsonRead.Size(disk.Num("free"))} von {JsonRead.Size(disk.Num("total"))} frei";
            await Info("Speicherbelegung", text);
        }));
        kit.Row(files, "Sichtbarkeit", "Titel, Alben oder Künstler für andere ausblenden", null,
            () => { Open(VisibilityView()); return Task.CompletedTask; }, new FontIcon { Glyph = "\uE76C", FontSize = 12 });
        kit.Row(files, "AcoustID-Schlüssel", "Für die Erkennung am Klang", null, null, kit.Button("Ändern", async () =>
        {
            var input = await Ask("AcoustID", "Speichern", new Input("API-Schlüssel (leer = entfernen)", Secret: true));
            if (input == null) return;
            await kit.Api.Put("api/acoustid/key", new { key = input[0] }, kit.Ct);
            var result = input[0].Length > 0 ? await kit.Api.Post("api/acoustid/test", null, kit.Ct) : default;
            Message(Notice, input[0].Length == 0 ? "Schlüssel entfernt" : result.Bool("ok") ? "Schlüssel funktioniert" : "Schlüssel abgelehnt: " + result.Str("detail"));
        }));
        if (ytRunning || coversRunning || upgrading) kit.Every(4);
    });

    private View LowBitrateView() => new("Manage", async kit =>
    {
        kit.Title("Niedrige Bitrate");
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/library/low-bitrate?threshold=256", kit.Ct);
        var tracks = data.Items("tracks");
        kit.Note($"{data.Int("total")} Titel unter {data.Int("threshold", 256)} kbit/s  ·  {JsonRead.Size(data.Num("size"))}. Bessere Fassungen sucht Downtify über slskd.");
        if (tracks.Length == 0) return;
        var card = kit.Card();
        var working = false;
        foreach (var track in tracks.Take(150))
        {
            var file = track.Str("file");
            var search = track.Obj("search");
            var replacement = track.Obj("replacement");
            var candidates = search.Items("candidates");
            working |= search.Str("state") is "queued" or "searching" || replacement.Str("state") is "queued" or "downloading" or "replacing";
            var state = replacement.Str("state") is { Length: > 0 } r ? "Ersetzen: " + r : search.Str("state") is { Length: > 0 } s ? $"Suche: {s}, {candidates.Length} Treffer" : "";
            kit.Row(card, track.Str("title", file), $"{track.Str("artist")}  ·  {track.Int("bitrate")} kbit/s {track.Str("format")}  {state}", null, null,
                candidates.Length == 0 ? null : kit.Button("Auswählen", async () =>
                {
                    var options = candidates.Take(30).Select(c => (c.Str("id"), $"{c.Str("format")}  ·  {c.Str("name")}  ·  {c.Str("username")}")).ToArray();
                    var input = await Ask("Bessere Fassung", "Ersetzen", new Input("Kandidat", options[0].Item1, Options: options));
                    if (input == null) return;
                    await kit.Api.Post("api/library/low-bitrate/replace", new { items = new[] { new { file, candidate = input[0] } } }, kit.Ct);
                    await kit.Reload();
                }),
                kit.Button("Suchen", async () =>
                {
                    await kit.Api.Post("api/library/low-bitrate/search", new Dictionary<string, object> { ["files"] = new[] { file }, ["include_lossless"] = true }, kit.Ct);
                    await kit.Reload();
                }));
        }
        if (working) kit.Every(4);
    });

    private View VisibilityView() => new("Manage", async kit =>
    {
        kit.Title("Sichtbarkeit", "Ausgeblendetes sehen nur Administratoren");
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/library/visibility", kit.Ct);
        async Task Set(string action, object item)
        {
            await kit.Api.Post("api/library/visibility", new { action, items = new[] { item } }, kit.Ct);
            await kit.Reload();
        }
        kit.Actions(
            kit.Button("Künstler ausblenden", async () =>
            {
                var options = artists.Select(a => (a.Name, a.Name)).ToArray();
                if (options.Length == 0) return;
                var input = await Ask("Künstler ausblenden", "Ausblenden", new Input("Künstler", options[0].Item1, Options: options));
                if (input != null) await Set("hide", new { kind = "artist", name = input[0] });
            }, "\uED1A"),
            kit.Button("Album ausblenden", async () =>
            {
                var options = albums.Select((a, i) => (i.ToString(), a.Name + " – " + a.Subtitle)).ToArray();
                if (options.Length == 0) return;
                var input = await Ask("Album ausblenden", "Ausblenden", new Input("Album", "0", Options: options));
                if (input == null) return;
                var album = albums[int.Parse(input[0])];
                await Set("hide", new { kind = "album", artist = album.Subtitle, title = album.Name });
            }, "\uED1A"));
        var card = kit.Card();
        var any = false;
        foreach (var (group, kind) in new[] { ("artists", "artist"), ("albums", "album"), ("tracks", "track") })
            foreach (var item in data.Items(group))
            {
                any = true;
                var text = item.ValueKind == JsonValueKind.String ? item.GetString()! : item.Str("name", item.Str("title", item.Str("file")));
                object body = kind switch
                {
                    "artist" => new { kind, name = text },
                    "album" => new { kind, artist = item.Str("artist"), title = item.Str("title") },
                    _ => new { kind, file = item.ValueKind == JsonValueKind.String ? text : item.Str("file") }
                };
                kit.Row(card, text, kind switch { "artist" => "Künstler", "album" => "Album · " + item.Str("artist"), _ => "Titel" }, null, null,
                    kit.Button("Einblenden", () => Set("show", body)));
            }
        if (!any) kit.Row(card, "Nichts ist ausgeblendet", "");
    });

    private View BackupsView() => new("Manage", async kit =>
    {
        kit.Title("Sicherungen");
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/backups", kit.Ct);
        var card = kit.Card();
        kit.Choice(card, "Automatisch sichern", data.Str("folder"), [("0", "Nie"), ("24", "Täglich"), ("72", "Alle 3 Tage"), ("168", "Wöchentlich")],
            data.Str("interval_hours", "0"), async value => await kit.Api.Put("api/backups/schedule", new Dictionary<string, object> { ["interval_hours"] = int.Parse(value) }, kit.Ct));
        kit.Actions(
            kit.Button("Jetzt sichern", async () =>
            {
                Message(Notice, "Wird gesichert …");
                await kit.Api.Post("api/backups", null, kit.Ct);
                Message(Notice, "Gesichert");
                await kit.Reload();
            }, "\uE74E", true, !data.Bool("running")),
            kit.Button("Aus Datei wiederherstellen", async () =>
            {
                var picker = new FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeFilter.Add("*");
                if (await picker.PickSingleFileAsync() is not { } file) return;
                if (await RestoreFlags(file.Name) is not { } flags) return;
                var bytes = await File.ReadAllBytesAsync(file.Path, kit.Ct);
                await kit.Api.Upload(System.Net.Http.HttpMethod.Post, "api/backups/restore?" + flags, bytes, "application/octet-stream", kit.Ct);
                await Info("Wiederhergestellt", "Die Sicherung wurde eingespielt.");
                await kit.Reload();
            }, "\uE8E5"));
        if (data.Obj("last_error").Str("error") is { Length: > 0 } error) kit.Note("Letzter Fehler: " + error, true);
        var backups = data.Items("backups");
        if (backups.Length == 0) { kit.Note("Noch keine Sicherungen."); return; }
        var list = kit.Card();
        foreach (var backup in backups)
        {
            var name = backup.Str("name");
            kit.Row(list, backup.When("created_at"), $"{JsonRead.Size(backup.Num("size"))}  ·  {name}", null, null,
                kit.Button("Herunterladen", async () =>
                {
                    var picker = new FileSavePicker { SuggestedFileName = name };
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                    picker.FileTypeChoices.Add("Sicherung", [Path.GetExtension(name) is { Length: > 1 } ext ? ext : ".gz"]);
                    if (await picker.PickSaveFileAsync() is not { } target) return;
                    await using (var stream = File.Create(target.Path))
                        await kit.Api.SaveTo("api/backups/" + Downtify.Q(name), stream, kit.Ct);
                    Message(Notice, "Gespeichert · " + target.Name);
                }),
                kit.Button("Wiederherstellen", async () =>
                {
                    if (await RestoreFlags(name) is not { } flags) return;
                    var result = await kit.Api.Post("api/backups/" + Downtify.Q(name) + "/restore?" + flags, null, kit.Ct);
                    await Info("Wiederhergestellt", $"{result.Int("watches_added")} Beobachtungen ergänzt, {result.Int("songs_queued")} fehlende Songs werden geladen.");
                }));
        }
    });

    // Der Server nimmt jede fehlende Angabe als „ja“, deshalb immer alle drei mitschicken.
    private async Task<string?> RestoreFlags(string name)
    {
        var settingsBox = new CheckBox { Content = "Einstellungen", IsChecked = true };
        var watches = new CheckBox { Content = "Beobachtungen", IsChecked = true };
        var songs = new CheckBox { Content = "Fehlende Songs neu laden", IsChecked = false };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(settingsBox);
        panel.Children.Add(watches);
        panel.Children.Add(songs);
        if (!await ShowDialog("Sicherung wiederherstellen", panel, "Wiederherstellen", danger: true)) return null;
        static int Flag(CheckBox box) => box.IsChecked == true ? 1 : 0;
        return $"settings={Flag(settingsBox)}&watches={Flag(watches)}&songs={Flag(songs)}";
    }
}
