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
        kit.Title(Lang.T("Papierkorb"));
        if (!Unlocked(kit, admin: true)) return;
        var capabilities = await kit.Api.Get("api/v1/library/trash/capabilities", kit.Ct);
        if (!capabilities.Bool("enabled"))
        {
            kit.Note(Lang.T("Der Papierkorb ist auf dem Server nicht eingerichtet. Ohne ihn wird Gelöschtes sofort entfernt. Eingerichtet wird er auf dem Server selbst (Trash-Ordner in der Konfiguration von Downtify)."));
            return;
        }
        var (data, items) = await kit.Api.Trash(kit.Ct);
        kit.Note(Lang.F("{0} {0?Eintrag:Einträge}  ·  {1}  ·  Aufbewahrung {2} {2?Tag:Tage}", data.Int("total"), JsonRead.Size(data.Num("size")), capabilities.Int("retention_days", 30)));
        if (items.Length == 0) return;
        async Task Restore(string[] ids)
        {
            await kit.Api.RestoreTrash(ids, kit.Ct);
            await Task.Delay(800, kit.Ct);
            await RefreshLibrary();
            await kit.Reload();
        }
        kit.Actions(kit.Button(Lang.T("Alle wiederherstellen"), () => Restore(items.Select(i => i.Str("id")).ToArray()), "\uE7A7"));
        var card = kit.Card();
        foreach (var item in items)
        {
            var id = item.Str("id");
            var meta = item.Obj("metadata");
            kit.Row(card, meta.Str("title", item.Str("file")), string.Join("  ·  ", new[] { meta.Str("artist"), ServerWords.Trash(item.Str("state")), Lang.T("bis ") + item.When("expires_at") }.Where(x => x.Length > 0)),
                null, null,
                item.Str("state") == "error" ? kit.Button(Lang.T("Erneut versuchen"), async () => { await kit.Api.Post("api/v1/library/trash/retry", new { ids = new[] { id } }, kit.Ct); await kit.Reload(); }) : null,
                kit.Button(Lang.T("Wiederherstellen"), () => Restore([id])),
                kit.Menu((Lang.T("Erneutes Laden erlauben"), () => kit.Api.Post("api/v1/library/trash/allow-download", new { ids = new[] { id } }, kit.Ct))));
        }
    });

    private static string DoctorName(string kind, string fallback = "") => kind switch
    {
        "health" or "doctor_health" => Lang.T("Gesundheitsprüfung"), "broken" or "doctor_broken" => Lang.T("Defekte Dateien"),
        "formats" or "doctor_formats" => Lang.T("Formate"), "albums" => Lang.T("Unvollständige Alben"), "slskd" => Lang.T("slskd-Reste"),
        "loudness" => Lang.T("Lautheit messen"), "ratings" => Lang.T("Navidrome-Bewertungen"), "artist_art_sharpen" => Lang.T("Künstlerbilder schärfen"),
        "cover_upgrade" => Lang.T("Cover verbessern"), "upgrade_scan" => Lang.T("Bibliothek auf fehlende Angaben prüfen"),
        "upgrade_run" or "upgrade" => Lang.T("Bibliothek aufwerten"), "doctor_convert" => Lang.T("In MP3 umwandeln"), "doctor_redownload" => Lang.T("Neu herunterladen"),
        "doctor_dedupe" => Lang.T("Duplikate zusammenführen"), "doctor_merge" => Lang.T("Zusammenführen"), "doctor_playlists" => Lang.T("Playlists zusammenführen"),
        "doctor_albums" => Lang.T("Unvollständige Alben"), "doctor_navidrome" => Lang.T("Navidrome reparieren"), "doctor" => Lang.T("Doktor"),
        "low_bitrate" or "low_bitrate_find" => Lang.T("Niedrige Bitrate"), "covers" => Lang.T("Cover verbessern"), "artist_art" => Lang.T("Künstlerbilder schärfen"),
        "youtube_upgrade" => Lang.T("YouTube ersetzen"), "youtube_recheck" => Lang.T("Erneut bei slskd suchen"), "wanted" => Lang.T("Fehlende laden"),
        "replace_audio" => Lang.T("Audio ersetzen"), "low_bitrate_replace" => Lang.T("Niedrige Bitrate ersetzen"), "doctor_slskd" => Lang.T("slskd-Reste"), "doctor_slskd_clean" => Lang.T("slskd-Reste entfernen"), "doctor_leftovers_clean" => Lang.T("Restdateien entfernen"), "backup" => Lang.T("Sicherung"), _ => fallback.Length > 0 ? fallback : kind
    };

    private static string JobState(string state) => state switch
    {
        "done" => Lang.T("Fertig"), "failed" or "error" => Lang.T("Fehlgeschlagen"), "cancelled" => Lang.T("Abgebrochen"), "interrupted" => Lang.T("Unterbrochen"),
        "running" or "searching" => Lang.T("Läuft"), "scanning" => Lang.T("Wird geprüft"), "paused" => Lang.T("Angehalten"), "idle" or "" => Lang.T("Bereit"), "waiting" or "queued" => Lang.T("Wartet"),
        "ready" => Lang.T("Bereit zum Start"), "stopped" => Lang.T("Gestoppt"), "skipped" => Lang.T("Übersprungen"), "downloading" => Lang.T("Wird geladen"), "replacing" => Lang.T("Wird ersetzt"), _ => state
    };

    private View MaintenanceView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Wartung und Doktor"));
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/maintenance", kit.Ct);
        var doctor = await kit.Api.Get("api/doctor", kit.Ct);
        var job = doctor.Obj("job");
        var busy = job.Str("state") == "running";

        async Task Start(string path, object? body = null)
        {
            var result = await kit.Api.Post(path, body, kit.Ct);
            if (result.Bool("waiting")) Message(Notice, Lang.T("In die Wartungsschlange gestellt · Platz ") + result.Int("position"));
            await kit.Reload();
        }

        var running = data.Items("running");
        var waiting = data.Items("waiting");
        if (running.Length + waiting.Length > 0 || busy)
        {
            kit.Heading(Lang.T("Läuft gerade"), kit.Button(data.Bool("paused") ? Lang.T("Fortsetzen") : Lang.T("Anhalten"), () => Start("api/maintenance/pause", new { paused = !data.Bool("paused") })));
            var card = kit.Card();
            foreach (var run in running)
            {
                var total = run.Num("total");
                kit.Row(card, DoctorName(run.Str("kind"), run.Str("title")), total > 0 ? Lang.F("{0} von {1}  {2}", run.Int("done"), run.Int("total"), ServerWords.Step(run.Str("step"))) : ServerWords.Step(run.Str("step")));
                if (total > 0) kit.Bar(card, run.Num("done") / total * 100);
            }
            if (busy)
            {
                var progress = job.Obj("progress");
                kit.Row(card, Lang.T("Doktor: ") + DoctorName(job.Str("kind")), Lang.F("{0} von {1}  {2}", progress.Int("done"), progress.Int("total"), ServerWords.Step(progress.Str("step"))), null, null,
                    kit.Button(Lang.T("Abbrechen"), () => Start("api/doctor/cancel")));
                if (progress.Num("total") > 0) kit.Bar(card, progress.Num("done") / progress.Num("total") * 100);
            }
            foreach (var run in waiting)
                kit.Row(card, DoctorName(run.Str("kind"), run.Str("title")), Lang.T("Wartet · Platz ") + run.Int("position"), null, null,
                    kit.Icon("\uE711", Lang.T("Entfernen"), async () => { await kit.Api.Delete("api/maintenance/runs/" + run.Str("run_id"), kit.Ct); await kit.Reload(); }));
        }

        kit.Heading(Lang.T("Prüfen"));
        var checks = kit.Card();
        foreach (var (title, help, path, body) in new (string, string, string, object?)[]
        {
            (Lang.T("Gesundheitsprüfung"), Lang.T("Duplikate, verwaiste Einträge und Playlists"), "api/doctor/scan", null),
            (Lang.T("Defekte Dateien"), Lang.T("Unvollständige oder unlesbare Audiodateien"), "api/doctor/broken/scan", new { thorough = false }),
            (Lang.T("Unvollständige Alben"), Lang.T("Fehlende Titel finden"), "api/doctor/albums/scan", new Dictionary<string, object> { ["min_songs"] = 1, ["compilations"] = false }),
            (Lang.T("slskd-Reste"), Lang.T("Übrig gebliebene Downloads"), "api/doctor/slskd/scan", null)
        })
        {
            kit.Row(checks, title, help, null, null, kit.Button(Lang.T("Prüfen"), () => Start(path, body), enabled: !busy));
        }
        kit.Row(checks, Lang.T("Formate"), Lang.T("Dateien in unerwünschtem Format finden und umwandeln"), null, null, kit.Button(Lang.T("Prüfen"), async () =>
        {
            var formats = await Prompt(Lang.T("Formate prüfen"), Lang.T("Welche Formate? (mit Komma getrennt)"), "wav, aiff, ape", Lang.T("Prüfen"));
            if (formats != null) await Start("api/doctor/formats/scan", new { formats = formats.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) });
        }, enabled: !busy));
        foreach (var task in data.Items("startable").Where(t => !t.Str("kind").StartsWith("doctor_")))
            kit.Row(checks, DoctorName(task.Str("kind"), task.Str("title")), "", null, null,
                kit.Button(Lang.T("Starten"), () => Start("api/maintenance/start/" + task.Str("kind")), enabled: task.Bool("can_start", true)));

        DoctorResults(kit, doctor, Start);

        var sweep = await Optional(kit.Api.Get("api/monitor/reconcile", kit.Ct), kit.Ct);
        if (sweep.ValueKind == JsonValueKind.Object) Reconciliation(kit, sweep, Start);

        var history = data.Items("history");
        if (history.Length > 0)
        {
            kit.Heading(Lang.T("Verlauf"));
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
        kit.Heading(Lang.T("Abgleich der Beobachtungen"));
        var card = kit.Card();
        if (held.ValueKind == JsonValueKind.Object)
            kit.Row(card, Lang.F("{0} {0?Song fehlt:Songs fehlen}", held.Int("count")), Lang.T("So viele auf einmal vergisst Downtify nicht von selbst. Prüfe zuerst, ob der Musikordner erreichbar ist."), null, null,
                kit.Button(Lang.T("Trotzdem vergessen"), async () =>
                {
                    if (await ConfirmDelete(Lang.T("Fehlende Songs vergessen?"), Lang.T("Die Beobachtungen laden diese Songs erneut herunter."), Lang.T("Vergessen")))
                        await start("api/monitor/reconcile/forget", null);
                }));
        else kit.Row(card, Lang.T("Alles stimmig"), removed.Length > 0 ? Lang.F("{0} zuletzt {0?vergessener Song:vergessene Songs}", removed.Length) : Lang.T("Keine Songs vergessen"), null, null,
            removed.Length > 0 ? kit.Button(Lang.T("Liste leeren"), () => start("api/monitor/reconcile/clear", null)) : null);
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
            kit.Heading(Lang.T("Ergebnis: ") + DoctorName(kind) + "  ·  " + entry.Value.When("at"));
            if (kind.Contains("health") || result.Has("duplicates"))
            {
                var groups = result.Obj("duplicates").Items("groups");
                if (groups.Length == 0) kit.Note(Lang.T("Keine Duplikate gefunden."));
                else
                {
                    var card = kit.Card();
                    foreach (var group in groups.Take(50))
                    {
                        var files = group.Items("files").Select(f => f.ValueKind == JsonValueKind.String ? f.GetString()! : f.Str("file", f.Str("path"))).Where(f => f.Length > 0).ToArray();
                        if (files.Length < 2) continue;
                        kit.Row(card, group.Str("title") + " – " + group.Str("artist"), string.Join("\n", files), null, null,
                            kit.Button(Lang.T("Zusammenführen"), async () =>
                            {
                                var input = await Ask(Lang.T("Welche Datei behalten?"), Lang.T("Zusammenführen"), new Input(Lang.T("Behalten"), files[0], Options: files.Select(f => (f, f)).ToArray()));
                                if (input != null) await start("api/doctor/duplicates/merge", new { keep = input[0], remove = files.Where(f => f != input[0]).Take(20).ToArray() });
                            }),
                            kit.Button(Lang.T("Beide behalten"), () => start("api/doctor/duplicates/keep", new { files })));
                    }
                }
                DuplicatePlaylists(kit, result, start);
            }
            else if (result.Has("albums"))
            {
                var found = result.Items("albums");
                if (found.Length == 0) { kit.Note(Lang.T("Alle Alben sind vollständig.")); continue; }
                var card = kit.Card();
                foreach (var album in found.Take(80))
                {
                    var body = new { albums = new[] { new { artist = album.Str("artist"), album = album.Str("title") } } };
                    kit.Row(card, album.Str("title"), Lang.F("{0}  ·  {1} von {2} {2?Titel:Titeln}", album.Str("artist"), album.Int("owned"), album.Int("total")), null, null,
                        kit.Button(Lang.T("Fehlende laden"), () => start("api/doctor/albums/download", body), Icons.ToServer),
                        kit.Menu((Lang.T("Ignorieren"), () => start("api/doctor/albums/ignore", body))));
                }
            }
            else if (result.Has("files"))
            {
                var files = result.Items("files");
                var names = files.Select(f => f.Str("file", f.Str("path"))).Where(f => f.Length > 0).ToArray();
                if (names.Length == 0) { kit.Note(Lang.T("Nichts gefunden.")); continue; }
                var convert = kind.Contains("format") || result.Has("formats");
                kit.Actions(kit.Button(convert ? Lang.T("Alle umwandeln") : Lang.T("Alle neu laden"), async () =>
                {
                    if (await Confirm(Lang.F("{0} {0?Datei:Dateien} bearbeiten?", names.Length), convert ? Lang.T("Die Dateien werden umgewandelt.") : Lang.T("Die defekten Dateien werden erneut heruntergeladen."), Lang.T("Starten")))
                        await start(convert ? "api/doctor/formats/convert" : "api/doctor/broken/redownload", new { files = names });
                }, "\uE90F", true));
                var card = kit.Card();
                foreach (var file in files.Take(80)) kit.Row(card, file.Str("file", file.Str("path")), ServerWords.Broken(file.Str("reason")));
            }
            else if (result.Has("checked") || result.Has("summary"))
            {
                kit.Note(Lang.T("Geprüft. Bestätigte Reste können jetzt entfernt werden."));
                kit.Actions(kit.Button(Lang.T("Reste entfernen"), () => start("api/doctor/slskd/clean", new { files = Array.Empty<string>() }), "\uE74D"),
                    kit.Button(Lang.T("Downloads wieder freigeben"), () => start("api/doctor/slskd/release", null)));
            }
            var leftovers = result.Items("leftovers").Select(f => f.Str("file", f.Str("path"))).Where(f => f.Length > 0).ToArray();
            if (leftovers.Length > 0 && kind.Contains("broken"))
                kit.Actions(kit.Button(Lang.F("{0} {0?Restdatei:Restdateien} entfernen", leftovers.Length), () => start("api/doctor/broken/leftovers/clean", new { files = leftovers }), "\uE74D"));
        }
    }

    private void DuplicatePlaylists(PageKit kit, JsonElement result, Func<string, object?, Task> start)
    {
        var lists = result.Obj("playlists").Items("groups");
        if (lists.Length > 0)
        {
            kit.Heading(Lang.T("Doppelte Playlists"));
            var card = kit.Card();
            foreach (var group in lists.Take(40))
            {
                var members = group.Items("members");
                var paths = members.Select(m => m.Str("path")).Where(p => p.Length > 0).ToArray();
                if (paths.Length < 2) continue;
                kit.Row(card, members[0].Str("name"), string.Join("\n", members.Select(m => Lang.F("{0}  ·  {1} Titel", m.Str("path"), m.Int("songs")))) + Lang.F("\nZusammen: {0} Titel", group.Int("songs_after")), null, null,
                    kit.Button(Lang.T("Zusammenführen"), async () =>
                    {
                        if (await Confirm(Lang.T("Playlists zusammenführen?"), Lang.F("Es bleibt eine Playlist mit {0} {0?Titel:Titeln}.", group.Int("songs_after")), Lang.T("Zusammenführen")))
                            await start("api/doctor/playlists/merge", new { paths });
                    }),
                    kit.Button(Lang.T("Getrennt lassen"), () => start("api/doctor/playlists/apply", new { merge = Array.Empty<string[]>(), apart = new[] { paths } })));
            }
        }
        var navidrome = result.Obj("navidrome");
        var orphans = navidrome.Items("orphans");
        var doubles = navidrome.Items("duplicates");
        if (orphans.Length + doubles.Length == 0) return;
        kit.Heading("Navidrome");
        var box = kit.Card();
        if (orphans.Length > 0)
            kit.Row(box, Lang.F("{0} {0?verwaiste Playlist:verwaiste Playlists}", orphans.Length), string.Join(", ", orphans.Select(o => o.Str("name"))), null, null,
                kit.Button(Lang.T("Entfernen"), async () =>
                {
                    if (await ConfirmOnce("orphans", Lang.T("Verwaiste Playlists entfernen?"),Lang.T("Sie werden in Navidrome gelöscht. Die Musik bleibt erhalten."), Lang.T("Entfernen")))
                        await start("api/doctor/navidrome/repair", new Dictionary<string, object> { ["delete"] = orphans.Select(o => o.Str("id")).ToArray() });
                }));
        foreach (var group in doubles.Take(40))
        {
            var members = group.Items("members");
            var choices = members.Select(m => (m.Str("id"), Lang.F("{0}  ·  {1} Titel  ·  {2}", m.Str("name"), m.Int("songs"), m.Str("kind") == "import" ? Lang.T("importiert") : Lang.T("von Downtify")))).ToArray();
            if (choices.Length < 2) continue;
            kit.Row(box, group.Str("name"), Lang.F("{0}-mal in Navidrome", choices.Length), null, null, kit.Button(Lang.T("Aufräumen"), async () =>
            {
                var input = await Ask(Lang.T("Welche Playlist behalten?"), Lang.T("Die anderen löschen"), new Input(Lang.T("Behalten"), choices[0].Item1, Options: choices));
                if (input != null) await start("api/doctor/navidrome/repair", new Dictionary<string, object> { ["delete"] = choices.Select(c => c.Item1).Where(id => id != input[0]).ToArray() });
            }));
        }
    }

    private View ToolsView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Werkzeuge"), Lang.T("Verbessern, was schon auf dem Server liegt"));
        if (!Unlocked(kit, admin: true)) return;
        async Task Start(string path, object? body = null)
        {
            var result = await kit.Api.Post(path, body, kit.Ct);
            Message(Notice, result.Bool("waiting") ? Lang.T("In die Wartungsschlange gestellt") : Lang.T("Gestartet"));
            await kit.Reload();
        }
        var summary = await Optional(kit.Api.Get("api/library/summary", kit.Ct), kit.Ct);
        if (summary.ValueKind == JsonValueKind.Object)
            kit.Stats((summary.Int("track_count").ToString("N0"), Lang.T("Titel")), (summary.Int("album_count").ToString("N0"), Lang.T("Alben")),
                (summary.Int("artist_count").ToString("N0"), Lang.T("Künstler")), (JsonRead.Size(summary.Num("size")), Lang.T("Speicher")));

        kit.Heading(Lang.T("Cover"));
        var covers = await Optional(kit.Api.Get("api/covers/check", kit.Ct), kit.Ct);
        var card = kit.Card();
        var counts = covers.Obj("counts");
        var coversRunning = covers.Str("state") == "running";
        kit.Row(card, Lang.T("Playlist- und Album-Cover verbessern"),
            coversRunning ? Lang.F("Läuft: {0} von {1}", covers.Int("done"), covers.Int("total")) : counts.ValueKind == JsonValueKind.Object ? Lang.F("{0} verbesserbar, {1} verbessert, {2} schon bestmöglich", counts.Int("can_upgrade"), counts.Int("upgraded"), counts.Int("best")) : Lang.T("Noch nicht geprüft"),
            null, null,
            coversRunning ? kit.Button(Lang.T("Stoppen"), () => Start("api/covers/check/stop")) : kit.Button(Lang.T("Nur prüfen"), () => Start("api/covers/check", new Dictionary<string, object> { ["look_only"] = true })),
            coversRunning ? null : kit.Button(Lang.T("Verbessern"), () => Start("api/covers/check", new Dictionary<string, object> { ["look_only"] = false }), primary: true));

        kit.Heading(Lang.T("Angaben und Extras nachladen"));
        var upgrade = await Optional(kit.Api.Get("api/library/upgrade", kit.Ct), kit.Ct);
        var box = kit.Card();
        var upgrading = upgrade.Str("state") is "running" or "scanning" or "paused";
        kit.Row(box, Lang.T("Bibliothek aufwerten"), upgrade.ValueKind == JsonValueKind.Object ? Lang.T("Stand: ") + JobState(upgrade.Str("state")) : "", null, null,
            kit.Button(Lang.T("Prüfen und starten"), async () =>
            {
                var input = await Ask(Lang.T("Bibliothek aufwerten"), Lang.T("Starten"), new Input(Lang.T("Was ergänzen"), "artwork,lyrics,metadata", Options:
                [("artwork,lyrics,metadata", Lang.T("Cover, Songtexte und Angaben")), ("artwork", Lang.T("Nur Cover")), ("lyrics", Lang.T("Nur Songtexte")), ("metadata", Lang.T("Nur Angaben")),
                 ("isrc,acoustid", Lang.T("ISRC und Klangerkennung")), ("replaygain", "ReplayGain"), ("music_video_lookup,music_video", Lang.T("Musikvideos"))]));
                if (input != null) await Start("api/library/upgrade/scan", new Dictionary<string, object> { ["categories"] = input[0].Split(','), ["start_after_scan"] = true });
            }, enabled: !upgrading));
        if (upgrading)
            kit.Row(box, Lang.T("Laufender Auftrag"), "", null, null,
                kit.Button(upgrade.Str("state") == "paused" ? Lang.T("Fortsetzen") : Lang.T("Pausieren"), () => Start(upgrade.Str("state") == "paused" ? "api/library/upgrade/resume" : "api/library/upgrade/pause")),
                kit.Button(Lang.T("Abbrechen"), () => Start("api/library/upgrade/cancel")));
        var loudness = await Optional(kit.Api.Get("api/library/loudness/status", kit.Ct), kit.Ct);
        kit.Row(box, Lang.T("Lautheit messen"), loudness.ValueKind == JsonValueKind.Object ? Lang.F("{0} von {1} gemessen", loudness.Int("done"), loudness.Int("total")) : "", null, null,
            kit.Button(loudness.Bool("active") ? Lang.T("Pausieren") : Lang.T("Starten"), () => Start(loudness.Bool("active") ? "api/library/loudness/pause" : "api/library/loudness/start")));
        var ratings = await Optional(kit.Api.Get("api/navidrome/ratings", kit.Ct), kit.Ct);
        if (ratings.ValueKind == JsonValueKind.Object)
            kit.Row(box, Lang.T("Navidrome-Bewertungen setzen"), Lang.T("Sterne nach Hörhäufigkeit"), null, null,
                kit.Button(Lang.T("Vorschau"), () => Start("api/navidrome/ratings/run", new { preview = true })),
                kit.Button(Lang.T("Setzen"), () => Start("api/navidrome/ratings/run", new { preview = false })));

        kit.Heading(Lang.T("Bessere Qualität"));
        var youtube = await Optional(kit.Api.Get("api/library/youtube-upgrade", kit.Ct), kit.Ct);
        var quality = kit.Card();
        var yt = youtube.Obj("counts");
        var ytRunning = youtube.Bool("running");
        kit.Row(quality, Lang.T("YouTube-Downloads durch slskd ersetzen"),
            Lang.F("{0} {0?wartet:warten}, {1} ersetzt, {2} fehlgeschlagen", yt.Int("waiting"), yt.Int("upgraded"), yt.Int("failed")) + (ytRunning ? Lang.T("  ·  läuft") : ""), null, null,
            kit.Button(ytRunning ? Lang.T("Stoppen") : Lang.T("Starten"), () => Start(ytRunning ? "api/library/youtube-upgrade/stop" : "api/library/youtube-upgrade/start")),
            kit.Menu((Lang.T("Fehlgeschlagene erneut versuchen"), () => Start("api/library/youtube-upgrade/retry", new { })),
                (Lang.T("Jede Nacht ausführen"), async () => { await kit.Api.Put("api/library/youtube-upgrade/nightly", new { on = true }, kit.Ct); Message(Notice, Lang.T("Läuft jede Nacht")); }),
                (Lang.T("Nicht mehr nächtlich"), async () => { await kit.Api.Put("api/library/youtube-upgrade/nightly", new { on = false }, kit.Ct); })));
        kit.Row(quality, Lang.T("Titel mit niedriger Bitrate"), Lang.T("Unter 256 kbit/s finden und bessere Fassungen suchen"), null,
            () => { Open(LowBitrateView()); return Task.CompletedTask; }, new FontIcon { Glyph = "\uE76C", FontSize = 12 });

        kit.Heading(Lang.T("Ordner und Dateien"));
        var files = kit.Card();
        kit.Row(files, Lang.T("Bibliothekspfade korrigieren"), Lang.T("Verschobene Dateien wiederfinden, veraltete Einträge entfernen"), null, null, kit.Button(Lang.T("Korrigieren"), async () =>
        {
            var result = await kit.Api.Post("api/library/reconcile", null, kit.Ct);
            await Info(Lang.T("Fertig"), Lang.F("{0} {0?Pfad:Pfade} korrigiert, {1} {1?veralteter Eintrag:veraltete Einträge} entfernt.", result.Int("paths_updated"), result.Int("pruned_stale")));
            await RefreshLibrary();
        }));
        kit.Row(files, Lang.T("Vorhandene Musikordner einlesen"), Lang.T("Die Ordner aus den Server-Einstellungen"), null, null, kit.Button(Lang.T("Einlesen"), async () =>
        {
            await kit.Api.Post("api/library/external/sync", new { }, kit.Ct);
            Message(Notice, Lang.T("Ordner werden eingelesen"));
        }));
        kit.Row(files, Lang.T("Speicherbelegung"), Lang.T("Nach Format und Ort, mit Prognose"), null, null, kit.Button(Lang.T("Anzeigen"), async () =>
        {
            var usage = await kit.Api.Get("api/library/usage?days=30", kit.Ct);
            var library = usage.Obj("library");
            var disk = usage.Obj("disk");
            var text = Lang.F("{0} {0?Datei:Dateien}, {1}", library.Int("files"), JsonRead.Size(library.Num("bytes")));
            foreach (var group in new[] { "by_format", "by_location", "by_provider" })
                if (library.Obj(group) is { ValueKind: not JsonValueKind.Undefined } values)
                    text += "\n\n" + (values.ValueKind == JsonValueKind.Object
                        ? string.Join("\n", values.EnumerateObject().Select(p => p.Name + ": " + (p.Value.ValueKind == JsonValueKind.Object ? JsonRead.Size(p.Value.Num("bytes")) : p.Value.ToString())))
                        : string.Join("\n", values.Items().Select(p => p.Str("name", p.Str("format", p.Str("key"))) + ": " + JsonRead.Size(p.Num("bytes")))));
            if (disk.Num("total") > 0) text += Lang.F("\n\nLaufwerk: {0} von {1} frei", JsonRead.Size(disk.Num("free")), JsonRead.Size(disk.Num("total")));
            await Info(Lang.T("Speicherbelegung"), text);
        }));
        kit.Row(files, Lang.T("Sichtbarkeit"), Lang.T("Titel, Alben oder Künstler für andere ausblenden"), null,
            () => { Open(VisibilityView()); return Task.CompletedTask; }, new FontIcon { Glyph = "\uE76C", FontSize = 12 });
        kit.Row(files, Lang.T("AcoustID-Schlüssel"), Lang.T("Für die Erkennung am Klang"), null, null, kit.Button(Lang.T("Ändern"), async () =>
        {
            var input = await Ask("AcoustID", Lang.T("Speichern"), new Input(Lang.T("API-Schlüssel (leer = entfernen)"), Secret: true));
            if (input == null) return;
            await kit.Api.Put("api/acoustid/key", new { key = input[0] }, kit.Ct);
            var result = input[0].Length > 0 ? await kit.Api.Post("api/acoustid/test", null, kit.Ct) : default;
            Message(Notice, input[0].Length == 0 ? Lang.T("Schlüssel entfernt") : result.Bool("ok") ? Lang.T("Schlüssel funktioniert") : Lang.T("Schlüssel abgelehnt"));
        }));
        if (ytRunning || coversRunning || upgrading) kit.Every(4);
    });

    private View LowBitrateView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Niedrige Bitrate"));
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/library/low-bitrate?threshold=256", kit.Ct);
        var tracks = data.Items("tracks");
        kit.Note(Lang.F("{0} Titel unter {1} kbit/s  ·  {2}. Bessere Fassungen sucht Downtify über slskd.", data.Int("total"), data.Int("threshold", 256), JsonRead.Size(data.Num("size"))));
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
            var state = replacement.Str("state") is { Length: > 0 } r ? Lang.T("Ersetzen: ") + JobState(r) : search.Str("state") is { Length: > 0 } s ? Lang.F("Suche: {0}, {1} Treffer", JobState(s), candidates.Length) : "";
            kit.Row(card, track.Str("title", file), $"{track.Str("artist")}  ·  {track.Int("bitrate")} kbit/s {track.Str("format")}  {state}", null, null,
                candidates.Length == 0 ? null : kit.Button(Lang.T("Auswählen"), async () =>
                {
                    var options = candidates.Take(30).Select(c => (c.Str("id"), $"{c.Str("format")}  ·  {c.Str("name")}  ·  {c.Str("username")}")).ToArray();
                    var input = await Ask(Lang.T("Bessere Fassung"), Lang.T("Ersetzen"), new Input(Lang.T("Kandidat"), options[0].Item1, Options: options));
                    if (input == null) return;
                    await kit.Api.Post("api/library/low-bitrate/replace", new { items = new[] { new { file, candidate = input[0] } } }, kit.Ct);
                    await kit.Reload();
                }),
                kit.Button(Lang.T("Suchen"), async () =>
                {
                    await kit.Api.Post("api/library/low-bitrate/search", new Dictionary<string, object> { ["files"] = new[] { file }, ["include_lossless"] = true }, kit.Ct);
                    await kit.Reload();
                }));
        }
        if (working) kit.Every(4);
    });

    private View VisibilityView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Sichtbarkeit"), Lang.T("Ausgeblendetes sehen nur Administratoren"));
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/library/visibility", kit.Ct);
        async Task Set(string action, object item)
        {
            await kit.Api.Post("api/library/visibility", new { action, items = new[] { item } }, kit.Ct);
            await kit.Reload();
        }
        kit.Actions(
            kit.Button(Lang.T("Künstler ausblenden"), async () =>
            {
                var options = artists.Select(a => (a.Name, a.Name)).ToArray();
                if (options.Length == 0) return;
                var input = await Ask(Lang.T("Künstler ausblenden"), Lang.T("Ausblenden"), new Input(Lang.T("Künstler"), options[0].Item1, Options: options));
                if (input != null) await Set("hide", new { kind = "artist", name = input[0] });
            }, "\uED1A"),
            kit.Button(Lang.T("Album ausblenden"), async () =>
            {
                var options = albums.Select((a, i) => (i.ToString(), a.Name + " – " + a.Subtitle)).ToArray();
                if (options.Length == 0) return;
                var input = await Ask(Lang.T("Album ausblenden"), Lang.T("Ausblenden"), new Input("Album", "0", Options: options));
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
                kit.Row(card, text, kind switch { "artist" => Lang.T("Künstler"), "album" => "Album · " + item.Str("artist"), _ => Lang.T("Titel") }, null, null,
                    kit.Button(Lang.T("Einblenden"), () => Set("show", body)));
            }
        if (!any) kit.Row(card, Lang.T("Nichts ist ausgeblendet"), "");
    });

    private View BackupsView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Sicherungen"));
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/backups", kit.Ct);
        var card = kit.Card();
        kit.Choice(card, Lang.T("Automatisch sichern"), data.Str("folder"), [("0", Lang.T("Nie")), ("24", Lang.T("Täglich")), ("72", Lang.T("Alle 3 Tage")), ("168", Lang.T("Wöchentlich"))],
            data.Str("interval_hours", "0"), async value => await kit.Api.Put("api/backups/schedule", new Dictionary<string, object> { ["interval_hours"] = int.Parse(value) }, kit.Ct));
        kit.Actions(
            kit.Button(Lang.T("Jetzt sichern"), async () =>
            {
                Message(Notice, Lang.T("Wird gesichert …"));
                await kit.Api.Post("api/backups", null, kit.Ct);
                Message(Notice, Lang.T("Gesichert"));
                await kit.Reload();
            }, "\uE74E", true, !data.Bool("running")),
            kit.Button(Lang.T("Aus Datei wiederherstellen"), async () =>
            {
                var picker = new FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeFilter.Add("*");
                if (await picker.PickSingleFileAsync() is not { } file) return;
                if (await RestoreFlags(file.Name) is not { } flags) return;
                var bytes = await File.ReadAllBytesAsync(file.Path, kit.Ct);
                await kit.Api.Upload(System.Net.Http.HttpMethod.Post, "api/backups/restore?" + flags, bytes, "application/octet-stream", kit.Ct);
                await Info(Lang.T("Wiederhergestellt"), Lang.T("Die Sicherung wurde eingespielt."));
                await kit.Reload();
            }, "\uE8E5"));
        if (data.Obj("last_error").Str("error") is { Length: > 0 } error) kit.Note(Lang.T("Letzter Fehler: ") + error, true);
        var backups = data.Items("backups");
        if (backups.Length == 0) { kit.Note(Lang.T("Noch keine Sicherungen.")); return; }
        var list = kit.Card();
        foreach (var backup in backups)
        {
            var name = backup.Str("name");
            kit.Row(list, backup.When("created_at"), $"{JsonRead.Size(backup.Num("size"))}  ·  {name}", null, null,
                kit.Button(Lang.T("Herunterladen"), async () =>
                {
                    var picker = new FileSavePicker { SuggestedFileName = name };
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                    picker.FileTypeChoices.Add(Lang.T("Sicherung"), [Path.GetExtension(name) is { Length: > 1 } ext ? ext : ".gz"]);
                    if (await picker.PickSaveFileAsync() is not { } target) return;
                    await using (var stream = File.Create(target.Path))
                        await kit.Api.SaveTo("api/backups/" + Downtify.Q(name), stream, kit.Ct);
                    Message(Notice, Lang.T("Gespeichert · ") + target.Name);
                }, Icons.ToPc),
                kit.Button(Lang.T("Wiederherstellen"), async () =>
                {
                    if (await RestoreFlags(name) is not { } flags) return;
                    var result = await kit.Api.Post("api/backups/" + Downtify.Q(name) + "/restore?" + flags, null, kit.Ct);
                    await Info(Lang.T("Wiederhergestellt"), Lang.F("{0} {0?Beobachtung:Beobachtungen} ergänzt, {1} {1?fehlender Song wird:fehlende Songs werden} geladen.", result.Int("watches_added"), result.Int("songs_queued")));
                }));
        }
    });

    // Der Server nimmt jede fehlende Angabe als „ja“, deshalb immer alle drei mitschicken.
    private async Task<string?> RestoreFlags(string name)
    {
        var settingsBox = new CheckBox { Content = Lang.T("Einstellungen"), IsChecked = true };
        var watches = new CheckBox { Content = Lang.T("Beobachtungen"), IsChecked = true };
        var songs = new CheckBox { Content = Lang.T("Fehlende Songs neu laden"), IsChecked = false };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(settingsBox);
        panel.Children.Add(watches);
        panel.Children.Add(songs);
        if (!await ShowDialog(Lang.T("Sicherung wiederherstellen"), panel, Lang.T("Wiederherstellen"), danger: true)) return null;
        static int Flag(CheckBox box) => box.IsChecked == true ? 1 : 0;
        return $"settings={Flag(settingsBox)}&watches={Flag(watches)}&songs={Flag(songs)}";
    }
}
