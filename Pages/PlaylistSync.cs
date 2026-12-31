using System.Text.Json;
using System.Text.RegularExpressions;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// „Neue Titel“: gleicht eine verknüpfte Playlist mit ihrer Quelle bei Spotify, Deezer oder YouTube Music ab.
public sealed partial class MainWindow
{
    // Verknüpft ist eine importierte Playlist. Eigene Listen haben keine Quelle.
    private bool Linked(Playlist list) => server is { LibraryOnly: false } && list is { Manual: false, Liked: false, Mine: true };

    // Downtify benennt die Datei ohne die Zeichen, die in Dateinamen nicht gehen.
    private static string ListKey(string name) =>
        Regex.Replace(Regex.Replace(name, @"[\\/:*?""<>|\x00-\x1f]", ""), @"\s+", " ").Trim().Trim('.').Trim().ToLowerInvariant();

    private async Task CheckSource(Playlist list)
    {
        if (server is not { } api) return;
        var key = ListKey(list.Name);
        Message(Notice, Lang.T("Die Quelle wird geprüft …"));
        var batch = await Batch(api, key);
        if (batch.ValueKind == JsonValueKind.Object)
        {
            await CompareSpotify(api, list, batch.Str("spotify_playlist_id"), batch.Str("playlist_url"));
            return;
        }
        var watch = await Watched(api, key);
        if (watch.ValueKind == JsonValueKind.Object)
        {
            await CheckWatch(api, list, watch);
            return;
        }
        // Ohne gespeicherte Quelle hilft nur der Link; danach beobachtet Downtify die Playlist.
        Message(Notice);
        var url = await Prompt(Lang.T("Woher stammt die Playlist?"), Lang.T("Link bei Spotify, Deezer oder YouTube Music"), action: Lang.T("Weiter"), placeholder: "https://…");
        if (url != null && api == server) await AddWatch(url.Trim(), "playlist", list.Title);
    }

    // Was Downtify über die Herkunft weiß: ein Spotify-Import oder eine Beobachtung.
    private async Task<JsonElement> Batch(Downtify api, string key) =>
        (await api.Get("api/playlists/batches", lifetime.Token)).Items("playlists")
            .FirstOrDefault(b => ListKey(b.Str("playlist_name")) == key);

    private async Task<JsonElement> Watched(Downtify api, string key) =>
        (await api.Get("api/monitor/playlists", lifetime.Token)).Items()
            .FirstOrDefault(w => w.Str("kind") == "playlist" && ListKey(w.Str("name")) == key);

    // Spotify lässt sich Titel für Titel vergleichen; geladen wird erst nach Rückfrage.
    private async Task CompareSpotify(Downtify api, Playlist list, string id, string url)
    {
        var report = await api.Get("api/playlists/batches/" + Downtify.Q(id) + "?refresh=true", lifetime.Token);
        if (api != server) return;
        Message(Notice);
        if (report.Int("active_in_queue") is var active and > 0)
        {
            Message(Notice, Lang.F("{0} Titel {0?steht:stehen} noch in der Download-Warteschlange.", active) + await Held(api));
            return;
        }
        var missing = report.Items("missing_tracks");
        var lacking = report.Int("missing_count");
        var expected = report.Int("expected_count");
        // Titel, die schon auf dem Server liegen und nur noch nicht in der Playlist stehen.
        var unlisted = Math.Max(0, expected - lacking - list.TrackIds.Length);
        if (lacking == 0 && unlisted == 0) { Message(Notice, Lang.T("Keine neuen Titel · ") + list.Title + Lang.T(" ist aktuell.")); return; }

        var muted = (Brush)Application.Current.Resources["Muted"];
        var panel = new StackPanel { Spacing = 12, Width = 420 };
        panel.Children.Add(new TextBlock { Text = Lang.F("Bei Spotify {0} Titel, in der Playlist {1}.", expected, list.TrackIds.Length), Foreground = muted, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = lacking == 0 ? Lang.F("{0} davon {0?liegt:liegen} schon auf dem Server und {0?fehlt:fehlen} nur in der Playlist.", unlisted)
                : lacking == 1 ? Lang.T("1 Titel fehlt auf deinem Server:") : Lang.F("{0} Titel fehlen auf deinem Server:", lacking),
            TextWrapping = TextWrapping.Wrap
        });
        if (lacking > 0 && missing.Length > 0)
        {
            var rows = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 14, 0) };
            foreach (var track in missing.Take(100))
            {
                var song = new CatalogEntry(track);
                var row = new StackPanel();
                row.Children.Add(new TextBlock { Text = song.Name, TextTrimming = TextTrimming.CharacterEllipsis });
                row.Children.Add(new TextBlock { Text = song.By, FontSize = 12, Foreground = muted, TextTrimming = TextTrimming.CharacterEllipsis });
                rows.Children.Add(row);
            }
            if (missing.Length > 100) rows.Children.Add(new TextBlock { Text = Lang.F("und {0} {0?weiterer:weitere}", missing.Length - 100), Foreground = muted });
            panel.Children.Add(Scrolling(rows, 300));
        }
        if (!await ShowDialog(Lang.T("Neue Titel · ") + list.Title, panel, lacking > 0 ? Icons.ServerText : Lang.T("Hinzufügen"), Lang.T("Schließen"))) return;
        if (api != server || !await EnsureWeb()) return;

        var result = await api.Post("api/playlists/incomplete/download-missing", new { spotifyPlaylistId = id, playlistUrl = url }, lifetime.Token);
        var queued = result.Int("count");
        await PlaylistsChanged(queued == 0 ? Lang.T("Playlist abgeglichen")
            : (queued == 1 ? Lang.T("1 Titel wird auf den Server geladen.") : queued + Lang.T(" Titel werden auf den Server geladen.")) + await Held(api));
    }

    // Beobachtete Playlists prüft der Server selbst und lädt Neues gleich.
    private async Task CheckWatch(Downtify api, Playlist list, JsonElement watch)
    {
        Message(Notice);
        if (!await EnsureWeb() || api != server) return;
        var id = watch.Int("id");
        var before = watch.Int("last_track_count");
        var stamp = watch.Str("last_checked");
        await api.Post($"api/monitor/playlists/{id}/check", null, lifetime.Token);
        var held = await Held(api);
        Message(Notice, Lang.T("Downtify prüft die Quelle von ") + list.Title + " …" + held);
        // Die Prüfung läuft auf dem Server weiter; ihr Ende zeigt der neue Zeitstempel. Angehalten wartet sie.
        for (var i = 0; i < 20 && held.Length == 0; i++)
        {
            await Task.Delay(3000, lifetime.Token);
            if (api != server) return;
            var now = (await api.Get("api/monitor/playlists", lifetime.Token)).Items().FirstOrDefault(w => w.Int("id") == id);
            if (now.ValueKind != JsonValueKind.Object) return;
            if (now.Str("last_checked") == stamp) continue;
            var added = now.Int("last_track_count") - before;
            await PlaylistsChanged(added > 0 ? Lang.F("Die Quelle hat {0} Titel mehr · {0?der neue wird:neue werden} geladen", added) : Lang.T("Geprüft · keine neuen Titel"));
            return;
        }
    }

    private async Task<string> Held(Downtify api) =>
        (await Optional(api.Get("api/queue/state", lifetime.Token), lifetime.Token)).Bool("paused")
            ? Lang.T(" Die Downloads sind angehalten.") : "";
}
