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
            new("library_only", Lang.T("Nur die eigene Mediathek verwenden"), Kind.Switch, Lang.T("Keine Suche, keine Downloads, keine externen Dienste")),
            new("search_albums", Lang.T("Alben in Suchergebnissen anzeigen"), Kind.Switch, Lang.T("In der Weboberfläche auch Alben suchen und als Ganzes laden"))
        ],
        "Audioquellen" =>
        [
            new("audio_providers", Lang.T("Audioquellen"), Kind.Set, Lang.T("In dieser Reihenfolge wird gesucht"),
                [("youtube-music", "YouTube Music"), ("youtube", "YouTube"), ("soundcloud", "SoundCloud"), ("slskd", "slskd"), ("deemix", "Deemix")]),
            new("slskd.enabled", Lang.T("slskd verwenden"), Kind.Switch, Head: "slskd"), new("slskd.base_url", Lang.T("Server-URL"), Kind.Text),
            new("slskd.api_key", Lang.T("API-Schlüssel"), Kind.Secret), new("slskd.source_dir", Lang.T("slskd-Downloadordner"), Kind.Text),
            new("slskd.leave_in_place", Lang.T("Dateien im slskd-Ordner belassen"), Kind.Switch),
            new("slskd.keep_file_cover", Lang.T("Größeres Cover der Datei behalten"), Kind.Switch),
            new("slskd.outage_pause_after", Lang.T("Nach so vielen Ausfällen pausieren"), Kind.Number, Lang.T("0 = nie")),
            new("slskd.download_timeout_seconds", Lang.T("Zeitlimit für die Suche (Sekunden)"), Kind.Number),
            new("slskd.queued_timeout_seconds", Lang.T("Zeitlimit in der Warteschlange (Sekunden)"), Kind.Number),
            new("slskd.download_attempts", Lang.T("Versuche mit anderen Kandidaten"), Kind.Number),
            new("slskd.ladder.prefer_bitrate", Lang.T("Höchste Bitrate zuerst versuchen"), Kind.Switch),
            new("slskd.ladder.search_harder", Lang.T("Gründlicher suchen"), Kind.Switch),
            new("slskd.ladder.formats", Lang.T("slskd-Formate"), Kind.List, Lang.T("Mit Komma getrennt, z. B. flac, mp3, ogg")),
            new("deemix.enabled", Lang.T("Deemix verwenden"), Kind.Switch, Head: "Deemix"), new("deemix.base_url", Lang.T("Deemix-Server-URL"), Kind.Text),
            new("deemix.remote_dir", Lang.T("Ordner auf dem Deemix-Server"), Kind.Text), new("deemix.source_dir", Lang.T("Ordner bei Downtify"), Kind.Text),
            new("deemix.bitrate", Lang.T("Qualität"), Kind.Choice, "", [("1", "MP3 128"), ("3", "MP3 320"), ("9", "FLAC")])
        ],
        "Downloads und Dateien" =>
        [
            new("min_free_space_gb", Lang.T("Unter so viel freiem Speicher pausieren (GB)"), Kind.Number, Lang.T("0 = aus")),
            new("format", "Format", Kind.Choice, "", [("mp3", "MP3"), ("flac", "FLAC"), ("ogg", "OGG"), ("opus", "Opus"), ("m4a", "M4A"), ("original", "Original")], "Audio"),
            new("bitrate", Lang.T("Qualität"), Kind.Choice, Lang.T("Gilt nicht für FLAC und Original"), [("128", "128 kbit/s"), ("192", "192 kbit/s"), ("256", "256 kbit/s"), ("320", "320 kbit/s")]),
            new("keep_youtube_original", Lang.T("Originalton von YouTube behalten"), Kind.Switch),
            new("avoid_formats", Lang.T("Zu meidende Formate"), Kind.List, Lang.T("Mit Komma getrennt, z. B. wav, aiff")),
            new("verify_downloaded_audio", Lang.T("Heruntergeladenes Audio prüfen"), Kind.Switch),
            new("output", Lang.T("Dateiname"), Kind.Text, Lang.T("{artists} {artist} {title} {album} {tracknumber} {year} und /"), Head: Lang.T("Dateien")),
            new("organize_by_artist", Lang.T("Nach Künstler sortieren"), Kind.Switch), new("organize_by_album", Lang.T("Nach Album sortieren"), Kind.Switch),
            new("match_folder_case", Lang.T("Ordner unabhängig von Groß-/Kleinschreibung wiederverwenden"), Kind.Switch),
            new("overwrite_existing_files", Lang.T("Vorhandene Dateien erneut herunterladen"), Kind.Switch),
            new("overwrite_keep_better", Lang.T("Nur durch gleich gutes oder besseres Audio ersetzen"), Kind.Switch),
            new("library_upgrade.artwork_min_px", Lang.T("Cover verbessern, wenn kleiner als (Pixel)"), Kind.Number, Head: Lang.T("Bibliothek aufwerten")),
            new("library_upgrade.artwork_source", Lang.T("Coverquelle"), Kind.Choice, "", [("highest", Lang.T("Höchste verfügbare Auflösung")), ("spotify", Lang.T("Spotify bevorzugen")), ("itunes", Lang.T("Apple Music bevorzugen")), ("youtube", Lang.T("YouTube Music bevorzugen"))]),
            new("library_upgrade.recheck_days", Lang.T("Titel nicht erneut prüfen für (Tage)"), Kind.Number, Lang.T("0 = jeden Titel immer prüfen")),
            new("generate_m3u", Lang.T("M3U-Playlists erstellen"), Kind.Switch), new("download_cover_art_playlists", Lang.T("Playlist-Cover speichern"), Kind.Switch),
            new("download_cover_art_artist", Lang.T("Künstlerfotos laden"), Kind.Switch), new("download_cover_art_artist_banner", Lang.T("Künstlerbanner laden"), Kind.Switch),
            new("artist_watch_complete_albums", Lang.T("Beobachtung: jedes Album vollständig halten"), Kind.Switch, Head: Lang.T("Beobachtung")),
            new("artist_watch_deezer", Lang.T("Auch Deezer lesen"), Kind.Switch), new("artist_watch_musicbrainz", Lang.T("Auch MusicBrainz lesen"), Kind.Switch),
            new("artist_watch_musicbrainz_kinds", Lang.T("MusicBrainz-Veröffentlichungsarten"), Kind.Set, "",
                [("mixtape", "Mixtapes"), ("soundtrack", "Soundtracks"), ("live", "Live"), ("compilation", Lang.T("Sampler")), ("remix", Lang.T("Remixe")), ("dj-mix", Lang.T("DJ-Mixe")), ("demo", "Demos")])
        ],
        "Musikvideos" =>
        [
            new("download_music_videos", Lang.T("Musikvideos herunterladen"), Kind.Switch),
            new("music_video_name", Lang.T("Dateiname des Videos"), Kind.Text, "{filename} {title} {artist} {album} {track_number}"),
            new("music_video_format", Lang.T("Videoformat"), Kind.Choice, "", [("mp4", "MP4"), ("mkv", "MKV")]),
            new("music_video_quality", Lang.T("Videoqualität"), Kind.Choice, "", [("720", "720p"), ("1080", "1080p"), ("1440", "1440p"), ("2160", "4K"), ("best", Lang.T("Beste verfügbare"))]),
            new("music_video_shared", Lang.T("Gleiches Video für mehrere Songs"), Kind.Choice, "", [("link", Lang.T("Verknüpfen")), ("download", Lang.T("Erneut laden"))]),
            new("music_video_lyric_videos", Lang.T("Auch Lyric-Videos"), Kind.Switch),
            new("music_video_artists", Lang.T("Nur für diese Künstler"), Kind.List, Lang.T("Mit Komma getrennt, leer = alle"))
        ],
        "Drosselung" =>
        [
            new("max_parallel_downloads", Lang.T("Parallele Downloads"), Kind.Number), new("download_delay_seconds", Lang.T("Pause zwischen Downloads (Sekunden)"), Kind.Number),
            new("download_retry_budget_minutes", Lang.T("Gesamtzeit für Versuche (Minuten)"), Kind.Number, Lang.T("0 = unbegrenzt")),
            new("maintenance_download_slots", Lang.T("Plätze für die Wartung"), Kind.Number, Lang.T("0 = geteilt")),
            new("max_track_duration_seconds", Lang.T("Maximale Titellänge (Sekunden)"), Kind.Number, Lang.T("0 = unbegrenzt")),
            new("external_sync_delay_seconds", Lang.T("Pause zwischen Abfragen (Sekunden)"), Kind.Number)
        ],
        "Tags und Songtexte" =>
        [
            new("download_cover_art", Lang.T("Cover einbetten"), Kind.Switch), new("cover_resolution", Lang.T("Covergröße (Pixel)"), Kind.Number),
            new("cover_min_resolution", Lang.T("Mindestgröße des Covers"), Kind.Number, Lang.T("0 = aus")), new("cover_largest", Lang.T("Immer das größte Cover verwenden"), Kind.Switch),
            new("download_lyrics", Lang.T("Songtexte herunterladen"), Kind.Switch), new("lyrics_synced_only", Lang.T("Nur zeitsynchrone Songtexte"), Kind.Switch),
            new("lyrics_lrc_beside", Lang.T(".lrc-Datei neben der Audiodatei speichern"), Kind.Switch),
            new("lyrics_lrc_dir", Lang.T("Songtextordner"), Kind.Text),
            new("lyrics_providers", Lang.T("Anbieter für Songtexte"), Kind.Set, "", [("lrclib", "LRCLIB"), ("netease", "NetEase"), ("kugou", "KuGou")]),
            new("write_isrc", Lang.T("ISRC-Codes schreiben"), Kind.Switch), new("acoustid_enabled", Lang.T("Songs am Klang erkennen (AcoustID)"), Kind.Switch),
            new("write_replaygain", Lang.T("ReplayGain-Tags schreiben"), Kind.Switch)
        ],
        "Navidrome" =>
        [
            new("navidrome.enabled", Lang.T("Navidrome verwenden"), Kind.Switch), new("navidrome.url", Lang.T("Server-URL"), Kind.Text),
            new("navidrome.username", Lang.T("Benutzername"), Kind.Text), new("navidrome.password", Lang.T("Passwort"), Kind.Secret),
            new("navidrome.admin_username", Lang.T("Admin-Benutzername"), Kind.Text), new("navidrome.admin_password", Lang.T("Admin-Passwort"), Kind.Secret),
            new("sync_navidrome", Lang.T("Playlists in Navidrome erstellen"), Kind.Switch), new("navidrome.public_playlist", Lang.T("Navidrome-Playlists öffentlich"), Kind.Switch),
            new("navidrome.m3u_import", Lang.T("Navidrome importiert die M3U-Playlists"), Kind.Switch),
            new("navidrome.scan_when_idle", Lang.T("Scans warten, bis niemand zuhört"), Kind.Switch),
            new("discover_navidrome_plays", Lang.T("Navidrome-Wiedergaben in Entdecken nutzen"), Kind.Switch),
            new("navidrome_ratings.repeat", Lang.T("Bewertungen wiederholen"), Kind.Choice, "", [("off", Lang.T("Aus")), ("daily", Lang.T("Jeden Tag")), ("weekly", Lang.T("Jede Woche")), ("monthly", Lang.T("Jeden Monat"))], Lang.T("Bewertungen")),
            new("navidrome_ratings.grading", Lang.T("Bewertung"), Kind.Choice, "", [("absolute", Lang.T("Weltweite Beliebtheit")), ("artist", Lang.T("Im Vergleich zum Top-Song des Künstlers")), ("album", Lang.T("Im Vergleich zum Top-Song des Albums"))]),
            new("navidrome_ratings.skip_rated", Lang.T("Songs mit Sternen überspringen"), Kind.Switch),
            new("navidrome_ratings.skip_starred", Lang.T("Favoriten überspringen"), Kind.Switch)
        ],
        "Bibliothek und Apps" =>
        [
            new("cache_cover_art", Lang.T("Cover zwischenspeichern"), Kind.Switch), new("allow_playlist_sharing", Lang.T("Benutzer dürfen Playlists teilen"), Kind.Switch),
            new("per_user_library", Lang.T("Jeder Benutzer hat seine eigene Bibliothek"), Kind.Switch), new("user_folders", Lang.T("Eigener Ordner je Benutzer"), Kind.Switch),
            new("external_library.folders", Lang.T("Vorhandene Musikordner"), Kind.List, Lang.T("Pfade auf dem Server, mit Komma getrennt")),
            new("external_library.primary_folder", Lang.T("Hauptordner der Bibliothek"), Kind.Text, Lang.T("Leer = Downtify-Ordner")),
            new("subsonic_enabled", "Subsonic-API", Kind.Switch, Head: "Apps"), new("subsonic_online_search", Lang.T("Subsonic durchsucht auch YouTube Music"), Kind.Switch),
            new("aurral_enabled", Lang.T("Aurral über Downtify laden lassen"), Kind.Switch)
        ],
        _ => []
    };

    private static readonly string[] SettingGroups =
        ["Allgemein", "Audioquellen", "Downloads und Dateien", "Musikvideos", "Drosselung", "Tags und Songtexte", "Navidrome", "Bibliothek und Apps"];

    private View SettingsGroupsView() => new("Manage", kit =>
    {
        kit.Title(Lang.T("Server-Einstellungen"), Lang.T("Änderungen gelten sofort für alle"));
        if (!Unlocked(kit, admin: true)) return Task.CompletedTask;
        var card = kit.Card();
        foreach (var group in SettingGroups)
            kit.Row(card, Lang.T(group), "", null, () => { Open(SettingsGroupView(group)); return Task.CompletedTask; },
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
        kit.Title(Lang.T(group), "", Lang.T("SERVER-EINSTELLUNGEN"));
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
            Message(Notice, Lang.T("Gespeichert"));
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
                            throw new InvalidDataException(Lang.T("Bitte gib eine Zahl ein."));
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
            kit.Actions(Test(kit, Lang.T("slskd testen"), "api/slskd/test"), Test(kit, Lang.T("Deemix testen"), "api/deemix/test"), Test(kit, Lang.T("Proxy testen"), "api/proxy/test"));
        if (group is "Navidrome")
            kit.Actions(Test(kit, Lang.T("Navidrome testen"), "api/navidrome/test"));
    });

    private Microsoft.UI.Xaml.Controls.Button Test(PageKit kit, string label, string path) => kit.Button(label, async () =>
    {
        var result = await kit.Api.Post(path, null, kit.Ct);
        var lines = result.Items("checks").Select(c => (c.Str("status") is "ok" or "pass" ? "✓ " : "• ") + c.Str("id") + ": " + c.Str("detail", c.Str("code", c.Str("status"))));
        await Info(label, (result.Bool("ok") ? Lang.T("Alles in Ordnung.\n\n") : Lang.T("Es gibt Probleme.\n\n")) + string.Join("\n", lines));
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
                place > 0 ? kit.Icon("\uE74A", Lang.T("Weiter nach vorn"), async () =>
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
