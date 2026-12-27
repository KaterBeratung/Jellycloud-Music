using System.Text.Json;
using System.Text.Json.Nodes;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;

namespace JellycloudMusic;

// Die Einstellungen des Servers, nach Themen wie in der Weboberfläche.
public sealed partial class MainWindow
{
    private enum Kind { Switch, Text, Secret, Number, Choice, List, Set }
    private sealed record Option(string Key, string Label, Kind Kind, string Help = "", (string Value, string Label)[]? Choices = null, string Head = "");

    private static Option[] Options(string group) => group switch
    {
        "Allgemein" =>
        [
            new("library_only", "Nur die eigene Mediathek verwenden", Kind.Switch, "Keine Suche, keine Downloads, keine externen Dienste"),
            new("search_albums", "Alben in Suchergebnissen anzeigen", Kind.Switch, "In der Weboberfläche auch Alben suchen und als Ganzes laden")
        ],
        "Audioquellen" =>
        [
            new("audio_providers", "Audioquellen", Kind.Set, "In dieser Reihenfolge wird gesucht",
                [("youtube-music", "YouTube Music"), ("youtube", "YouTube"), ("soundcloud", "SoundCloud"), ("slskd", "slskd"), ("deemix", "Deemix")]),
            new("slskd.enabled", "slskd verwenden", Kind.Switch, Head: "slskd"), new("slskd.base_url", "Server-URL", Kind.Text),
            new("slskd.api_key", "API-Schlüssel", Kind.Secret), new("slskd.source_dir", "slskd-Downloadordner", Kind.Text),
            new("slskd.leave_in_place", "Dateien im slskd-Ordner belassen", Kind.Switch),
            new("slskd.keep_file_cover", "Größeres Cover der Datei behalten", Kind.Switch),
            new("slskd.outage_pause_after", "Nach so vielen Ausfällen pausieren", Kind.Number, "0 = nie"),
            new("slskd.download_timeout_seconds", "Zeitlimit für die Suche (Sekunden)", Kind.Number),
            new("slskd.queued_timeout_seconds", "Zeitlimit in der Warteschlange (Sekunden)", Kind.Number),
            new("slskd.download_attempts", "Versuche mit anderen Kandidaten", Kind.Number),
            new("slskd.ladder.prefer_bitrate", "Höchste Bitrate zuerst versuchen", Kind.Switch),
            new("slskd.ladder.search_harder", "Gründlicher suchen", Kind.Switch),
            new("slskd.ladder.formats", "slskd-Formate", Kind.List, "Mit Komma getrennt, z. B. flac, mp3, ogg"),
            new("deemix.enabled", "Deemix verwenden", Kind.Switch, Head: "Deemix"), new("deemix.base_url", "Deemix-Server-URL", Kind.Text),
            new("deemix.remote_dir", "Ordner auf dem Deemix-Server", Kind.Text), new("deemix.source_dir", "Ordner bei Downtify", Kind.Text),
            new("deemix.bitrate", "Qualität", Kind.Choice, "", [("1", "MP3 128"), ("3", "MP3 320"), ("9", "FLAC")])
        ],
        "Downloads und Dateien" =>
        [
            new("min_free_space_gb", "Unter so viel freiem Speicher pausieren (GB)", Kind.Number, "0 = aus"),
            new("format", "Format", Kind.Choice, "", [("mp3", "MP3"), ("flac", "FLAC"), ("ogg", "OGG"), ("opus", "Opus"), ("m4a", "M4A"), ("original", "Original")], "Audio"),
            new("bitrate", "Qualität", Kind.Choice, "Gilt nicht für FLAC und Original", [("128", "128 kbit/s"), ("192", "192 kbit/s"), ("256", "256 kbit/s"), ("320", "320 kbit/s")]),
            new("keep_youtube_original", "Originalton von YouTube behalten", Kind.Switch),
            new("avoid_formats", "Zu meidende Formate", Kind.List, "Mit Komma getrennt, z. B. wav, aiff"),
            new("verify_downloaded_audio", "Heruntergeladenes Audio prüfen", Kind.Switch),
            new("output", "Dateiname", Kind.Text, "{artists} {artist} {title} {album} {tracknumber} {year} und /", Head: "Dateien"),
            new("organize_by_artist", "Nach Künstler sortieren", Kind.Switch), new("organize_by_album", "Nach Album sortieren", Kind.Switch),
            new("match_folder_case", "Ordner unabhängig von Groß-/Kleinschreibung wiederverwenden", Kind.Switch),
            new("overwrite_existing_files", "Vorhandene Dateien erneut herunterladen", Kind.Switch),
            new("overwrite_keep_better", "Nur durch gleich gutes oder besseres Audio ersetzen", Kind.Switch),
            new("library_upgrade.artwork_min_px", "Cover verbessern, wenn kleiner als (Pixel)", Kind.Number, Head: "Bibliothek aufwerten"),
            new("library_upgrade.artwork_source", "Coverquelle", Kind.Choice, "", [("highest", "Höchste verfügbare Auflösung"), ("spotify", "Spotify bevorzugen"), ("itunes", "Apple Music bevorzugen"), ("youtube", "YouTube Music bevorzugen")]),
            new("library_upgrade.recheck_days", "Titel nicht erneut prüfen für (Tage)", Kind.Number, "0 = jeden Titel immer prüfen"),
            new("generate_m3u", "M3U-Playlists erstellen", Kind.Switch), new("download_cover_art_playlists", "Playlist-Cover speichern", Kind.Switch),
            new("download_cover_art_artist", "Künstlerfotos laden", Kind.Switch), new("download_cover_art_artist_banner", "Künstlerbanner laden", Kind.Switch),
            new("artist_watch_complete_albums", "Beobachtung: jedes Album vollständig halten", Kind.Switch, Head: "Beobachtung"),
            new("artist_watch_deezer", "Auch Deezer lesen", Kind.Switch), new("artist_watch_musicbrainz", "Auch MusicBrainz lesen", Kind.Switch),
            new("artist_watch_musicbrainz_kinds", "MusicBrainz-Veröffentlichungsarten", Kind.Set, "",
                [("mixtape", "Mixtapes"), ("soundtrack", "Soundtracks"), ("live", "Live"), ("compilation", "Sampler"), ("remix", "Remixe"), ("dj-mix", "DJ-Mixe"), ("demo", "Demos")])
        ],
        "Musikvideos" =>
        [
            new("download_music_videos", "Musikvideos herunterladen", Kind.Switch),
            new("music_video_name", "Dateiname des Videos", Kind.Text, "{filename} {title} {artist} {album} {track_number}"),
            new("music_video_format", "Videoformat", Kind.Choice, "", [("mp4", "MP4"), ("mkv", "MKV")]),
            new("music_video_quality", "Videoqualität", Kind.Choice, "", [("720", "720p"), ("1080", "1080p"), ("1440", "1440p"), ("2160", "4K"), ("best", "Beste verfügbare")]),
            new("music_video_shared", "Gleiches Video für mehrere Songs", Kind.Choice, "", [("link", "Verknüpfen"), ("download", "Erneut laden")]),
            new("music_video_lyric_videos", "Auch Lyric-Videos", Kind.Switch),
            new("music_video_artists", "Nur für diese Künstler", Kind.List, "Mit Komma getrennt, leer = alle")
        ],
        "Drosselung" =>
        [
            new("max_parallel_downloads", "Parallele Downloads", Kind.Number), new("download_delay_seconds", "Pause zwischen Downloads (Sekunden)", Kind.Number),
            new("download_retry_budget_minutes", "Gesamtzeit für Versuche (Minuten)", Kind.Number, "0 = unbegrenzt"),
            new("maintenance_download_slots", "Plätze für die Wartung", Kind.Number, "0 = geteilt"),
            new("max_track_duration_seconds", "Maximale Titellänge (Sekunden)", Kind.Number, "0 = unbegrenzt"),
            new("external_sync_delay_seconds", "Pause zwischen Abfragen (Sekunden)", Kind.Number)
        ],
        "Tags und Songtexte" =>
        [
            new("download_cover_art", "Cover einbetten", Kind.Switch), new("cover_resolution", "Covergröße (Pixel)", Kind.Number),
            new("cover_min_resolution", "Mindestgröße des Covers", Kind.Number, "0 = aus"), new("cover_largest", "Immer das größte Cover verwenden", Kind.Switch),
            new("download_lyrics", "Songtexte herunterladen", Kind.Switch), new("lyrics_synced_only", "Nur zeitsynchrone Songtexte", Kind.Switch),
            new("lyrics_lrc_beside", ".lrc-Datei neben der Audiodatei speichern", Kind.Switch),
            new("lyrics_lrc_dir", "Songtextordner", Kind.Text),
            new("lyrics_providers", "Anbieter für Songtexte", Kind.Set, "", [("lrclib", "LRCLIB"), ("netease", "NetEase"), ("kugou", "KuGou")]),
            new("write_isrc", "ISRC-Codes schreiben", Kind.Switch), new("acoustid_enabled", "Songs am Klang erkennen (AcoustID)", Kind.Switch),
            new("write_replaygain", "ReplayGain-Tags schreiben", Kind.Switch)
        ],
        "Navidrome" =>
        [
            new("navidrome.enabled", "Navidrome verwenden", Kind.Switch), new("navidrome.url", "Server-URL", Kind.Text),
            new("navidrome.username", "Benutzername", Kind.Text), new("navidrome.password", "Passwort", Kind.Secret),
            new("navidrome.admin_username", "Admin-Benutzername", Kind.Text), new("navidrome.admin_password", "Admin-Passwort", Kind.Secret),
            new("sync_navidrome", "Playlists in Navidrome erstellen", Kind.Switch), new("navidrome.public_playlist", "Navidrome-Playlists öffentlich", Kind.Switch),
            new("navidrome.m3u_import", "Navidrome importiert die M3U-Playlists", Kind.Switch),
            new("navidrome.scan_when_idle", "Scans warten, bis niemand zuhört", Kind.Switch),
            new("discover_navidrome_plays", "Navidrome-Wiedergaben in Entdecken nutzen", Kind.Switch),
            new("navidrome_ratings.repeat", "Bewertungen wiederholen", Kind.Choice, "", [("off", "Aus"), ("daily", "Jeden Tag"), ("weekly", "Jede Woche"), ("monthly", "Jeden Monat")], "Bewertungen"),
            new("navidrome_ratings.grading", "Bewertung", Kind.Choice, "", [("absolute", "Weltweite Beliebtheit"), ("artist", "Im Vergleich zum Top-Song des Künstlers"), ("album", "Im Vergleich zum Top-Song des Albums")]),
            new("navidrome_ratings.skip_rated", "Songs mit Sternen überspringen", Kind.Switch),
            new("navidrome_ratings.skip_starred", "Favoriten überspringen", Kind.Switch)
        ],
        "Bibliothek und Apps" =>
        [
            new("cache_cover_art", "Cover zwischenspeichern", Kind.Switch), new("allow_playlist_sharing", "Benutzer dürfen Playlists teilen", Kind.Switch),
            new("per_user_library", "Jeder Benutzer hat seine eigene Bibliothek", Kind.Switch), new("user_folders", "Eigener Ordner je Benutzer", Kind.Switch),
            new("external_library.folders", "Vorhandene Musikordner", Kind.List, "Pfade auf dem Server, mit Komma getrennt"),
            new("external_library.primary_folder", "Hauptordner der Bibliothek", Kind.Text, "Leer = Downtify-Ordner"),
            new("subsonic_enabled", "Subsonic-API", Kind.Switch, Head: "Apps"), new("subsonic_online_search", "Subsonic durchsucht auch YouTube Music", Kind.Switch),
            new("aurral_enabled", "Aurral über Downtify laden lassen", Kind.Switch)
        ],
        _ => []
    };

    private static readonly string[] SettingGroups =
        ["Allgemein", "Audioquellen", "Downloads und Dateien", "Musikvideos", "Drosselung", "Tags und Songtexte", "Navidrome", "Bibliothek und Apps"];

    private View SettingsGroupsView() => new("Manage", kit =>
    {
        kit.Title("Server-Einstellungen", "Änderungen gelten sofort für alle");
        if (!Unlocked(kit, admin: true)) return Task.CompletedTask;
        var card = kit.Card();
        foreach (var group in SettingGroups)
            kit.Row(card, group, "", null, () => { Open(SettingsGroupView(group)); return Task.CompletedTask; },
                new Microsoft.UI.Xaml.Controls.FontIcon { Glyph = "\uE76C", FontSize = 12 });
        return Task.CompletedTask;
    });

    private static JsonNode? Read(JsonObject model, string key)
    {
        JsonNode? node = model;
        foreach (var part in key.Split('.')) node = node is JsonObject o ? o[part] : null;
        return node;
    }

    private View SettingsGroupView(string group) => new("Manage", async kit =>
    {
        kit.Title(group, "", "SERVER-EINSTELLUNGEN");
        if (!Unlocked(kit, admin: true)) return;
        var model = JsonNode.Parse((await kit.Api.Get("api/settings", kit.Ct)).GetRawText())!.AsObject();

        // Verschachtelte Blöcke ersetzt der Server komplett, deshalb immer den ganzen Block senden.
        async Task Save(string key, JsonNode? value)
        {
            var parts = key.Split('.');
            var body = new JsonObject();
            if (parts.Length == 1) body[key] = value;
            else
            {
                var block = (model[parts[0]] as JsonObject)?.DeepClone().AsObject() ?? new JsonObject();
                var target = block;
                foreach (var part in parts[1..^1])
                {
                    if (target[part] is not JsonObject) target[part] = new JsonObject();
                    target = target[part]!.AsObject();
                }
                target[parts[^1]] = value;
                body[parts[0]] = block;
            }
            var result = await kit.Api.Post("api/settings/update", body, kit.Ct);
            model = JsonNode.Parse(result.GetRawText())!.AsObject();
            Message(Notice, "Gespeichert");
        }

        var card = kit.Card();
        foreach (var option in Options(group))
        {
            if (option.Head.Length > 0)
            {
                kit.Heading(option.Head);
                card = kit.Card();
            }
            var value = Read(model, option.Key);
            var text = value is JsonValue v ? v.ToString() : "";
            var list = value is JsonArray a ? a.Select(x => x?.ToString() ?? "").ToArray() : [];
            switch (option.Kind)
            {
                case Kind.Switch:
                    kit.Toggle(card, option.Label, option.Help, value is JsonValue b && b.TryGetValue<bool>(out var on) && on,
                        next => Save(option.Key, JsonValue.Create(next)));
                    break;
                case Kind.Choice:
                    kit.Choice(card, option.Label, option.Help, option.Choices!, text, next => Save(option.Key, JsonValue.Create(next)));
                    break;
                case Kind.Number:
                    kit.Field(card, option.Label, option.Help, text, next =>
                    {
                        if (!double.TryParse(next.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number))
                            throw new InvalidDataException("Bitte gib eine Zahl ein.");
                        return Save(option.Key, number == Math.Floor(number) ? JsonValue.Create((long)number) : JsonValue.Create(number));
                    });
                    break;
                case Kind.List:
                    kit.Field(card, option.Label, option.Help, string.Join(", ", list), next => Save(option.Key,
                        new JsonArray(next.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => (JsonNode?)JsonValue.Create(x)).ToArray())));
                    break;
                case Kind.Set:
                    OrderedSet(kit, card, option, list, next => Save(option.Key,
                        new JsonArray(next.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray())));
                    break;
                default:
                    kit.Field(card, option.Label, option.Help, text, next => Save(option.Key, JsonValue.Create(next)), option.Kind == Kind.Secret);
                    break;
            }
        }

        if (group is "Tags und Songtexte") await AcoustidKey(kit);
        if (group is "Audioquellen")
            kit.Actions(Test(kit, "slskd testen", "api/slskd/test"), Test(kit, "Deemix testen", "api/deemix/test"), Test(kit, "Proxy testen", "api/proxy/test"));
        if (group is "Navidrome")
            kit.Actions(Test(kit, "Navidrome testen", "api/navidrome/test"));
    });

    private Microsoft.UI.Xaml.Controls.Button Test(PageKit kit, string label, string path) => kit.Button(label, async () =>
    {
        var result = await kit.Api.Post(path, null, kit.Ct);
        var lines = result.Items("checks").Select(c => (c.Str("status") is "ok" or "pass" ? "✓ " : "• ") + c.Str("id") + ": " + c.Str("detail", c.Str("code", c.Str("status"))));
        await Info(label, (result.Bool("ok") ? "Alles in Ordnung.\n\n" : "Es gibt Probleme.\n\n") + string.Join("\n", lines));
    }, "\uE9D5");

    // Auswahl mit Reihenfolge: eingeschaltete Einträge oben, mit Pfeil nach vorn.
    private void OrderedSet(PageKit kit, Microsoft.UI.Xaml.Controls.StackPanel card, Option option, string[] chosen, Func<string[], Task> save)
    {
        var order = chosen.Concat(option.Choices!.Select(c => c.Value).Except(chosen)).ToArray();
        foreach (var value in order)
        {
            var label = option.Choices!.FirstOrDefault(c => c.Value == value).Label ?? value;
            var active = chosen.Contains(value);
            var toggle = new Microsoft.UI.Xaml.Controls.ToggleSwitch { IsOn = active, OnContent = "", OffContent = "", MinWidth = 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, label);
            toggle.Toggled += (_, _) => Run(async () =>
            {
                await save(toggle.IsOn ? chosen.Append(value).ToArray() : chosen.Where(x => x != value).ToArray());
                await kit.Reload();
            });
            var place = Array.IndexOf(chosen, value);
            kit.Row(card, active ? $"{place + 1}. {label}" : label, "", null, null,
                place > 0 ? kit.Icon("\uE74A", "Weiter nach vorn", async () =>
                {
                    var next = chosen.ToList();
                    next.RemoveAt(place);
                    next.Insert(place - 1, value);
                    await save(next.ToArray());
                    await kit.Reload();
                }) : null,
                toggle);
        }
    }
}
