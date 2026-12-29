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
        Message(Notice, "Die Quelle wird geprüft …");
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
        var url = await Prompt("Woher stammt die Playlist?", "Link bei Spotify, Deezer oder YouTube Music", action: "Weiter", placeholder: "https://…");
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
            Message(Notice, $"{active} Titel stehen noch in der Download-Warteschlange." + await Held(api));
            return;
        }
        var missing = report.Items("missing_tracks");
        var lacking = report.Int("missing_count");
        var expected = report.Int("expected_count");
        // Titel, die schon auf dem Server liegen und nur noch nicht in der Playlist stehen.
        var unlisted = Math.Max(0, expected - lacking - list.TrackIds.Length);
        if (lacking == 0 && unlisted == 0) { Message(Notice, "Keine neuen Titel · " + list.Title + " ist aktuell."); return; }

        var muted = (Brush)Application.Current.Resources["Muted"];
        var panel = new StackPanel { Spacing = 12, Width = 420 };
        panel.Children.Add(new TextBlock { Text = $"Bei Spotify {expected} Titel, in der Playlist {list.TrackIds.Length}.", Foreground = muted, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = lacking == 0 ? $"{unlisted} davon liegen schon auf dem Server und fehlen nur in der Playlist."
                : lacking == 1 ? "1 Titel fehlt auf deinem Server:" : $"{lacking} Titel fehlen auf deinem Server:",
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
            if (missing.Length > 100) rows.Children.Add(new TextBlock { Text = $"und {missing.Length - 100} weitere", Foreground = muted });
            panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 300 });
        }
        if (!await ShowDialog("Neue Titel · " + list.Title, panel, lacking > 0 ? Icons.ServerText : "Hinzufügen", "Schließen")) return;
        if (api != server || !await EnsureWeb()) return;

        var result = await api.Post("api/playlists/incomplete/download-missing", new { spotifyPlaylistId = id, playlistUrl = url }, lifetime.Token);
        var queued = result.Int("count");
        await PlaylistsChanged(queued == 0 ? "Playlist abgeglichen"
            : (queued == 1 ? "1 Titel wird auf den Server geladen." : queued + " Titel werden auf den Server geladen.") + await Held(api));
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
        Message(Notice, "Downtify prüft die Quelle von " + list.Title + " …" + held);
        // Die Prüfung läuft auf dem Server weiter; ihr Ende zeigt der neue Zeitstempel. Angehalten wartet sie.
        for (var i = 0; i < 20 && held.Length == 0; i++)
        {
            await Task.Delay(3000, lifetime.Token);
            if (api != server) return;
            var now = (await api.Get("api/monitor/playlists", lifetime.Token)).Items().FirstOrDefault(w => w.Int("id") == id);
            if (now.ValueKind != JsonValueKind.Object) return;
            if (now.Str("last_checked") == stamp) continue;
            var added = now.Int("last_track_count") - before;
            await PlaylistsChanged(added > 0 ? $"Die Quelle hat {added} Titel mehr · neue werden geladen" : "Geprüft · keine neuen Titel");
            return;
        }
    }

    private async Task<string> Held(Downtify api) =>
        (await Optional(api.Get("api/queue/state", lifetime.Token), lifetime.Token)).Bool("paused")
            ? " Die Downloads sind angehalten." : "";
}
