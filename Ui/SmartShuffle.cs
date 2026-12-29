using JellycloudMusic.Core;
using Microsoft.UI.Xaml;

namespace JellycloudMusic;

// Smarte Wiedergabe: gemischt, und zwischendurch Titel, die zur Liste passen.
public sealed partial class MainWindow
{
    // Entfernte Vorschläge kommen nicht gleich wieder.
    private readonly HashSet<string> rejected = new();
    // Für welche Liste und welchen Titel zuletzt gesucht wurde.
    private (int List, string? Track) sought;
    private bool suggesting;

    private static readonly string PlayedFile = Path.Combine(SessionStore.Folder, "played.json");
    private PlayedSongs? played;
    // Der zuletzt gestartete Song.
    private string? lastStarted;

    // Die Merkliste der jetzigen Anmeldung. Auf der Platte liegt sie nur zu einer gemerkten.
    private PlayedSongs Played
    {
        get
        {
            var now = server?.Current ?? remembered;
            string id = now?.ServerId ?? "", user = now?.User ?? "";
            if (played == null || played.ServerId != id || played.User != user)
                played = Remembered(id, user) ? PlayedStore.Load(PlayedFile, id, user) : new(id, user, []);
            return played;
        }
    }

    private bool Remembered(string serverId, string user) => remembered is { } kept && kept.ServerId == serverId && kept.User == user;

    private void NotePlayed(params Track[] tracks)
    {
        var before = Played;
        played = before.With(tracks);
        if (!ReferenceEquals(before, played) && Remembered(played.ServerId, played.User)) PlayedStore.Save(PlayedFile, played);
    }

    // Ein gestarteter Song kommt auf die Merkliste; ihn neu zu laden oder fortzusetzen zählt nicht noch einmal.
    private void NoteStarted(Track track)
    {
        var key = PlayQueue.SongKey(track);
        if (key == lastStarted) return;
        lastStarted = key;
        NotePlayed(track);
    }

    // Zu Radio, Podcasts, Videos und eigenen Dateien gibt es nichts Passendes.
    private static bool SmartFits(Track? t) => t == null || t.Podcast == null && t.Video == null && t.Id != "radio:live"
        && !string.Equals(t.Id, t.LocalPath, StringComparison.OrdinalIgnoreCase);

    // Läuft mit der Player-Leiste mit und sucht je Titel höchstens einmal.
    private async void KeepSuggestions()
    {
        // Zufall gehört zu diesem Gerät: Während die Leiste ein anderes zeigt, bleibt die Liste, wie sie ist.
        if (suggesting || closed || mirror != null || queue.Current is not { } current || !SmartFits(current)) return;
        if (sought == (queue.Version, current.Id)) return;
        sought = (queue.Version, current.Id);
        if (queue.Wanted == 0) return;
        suggesting = true;
        var list = queue.Version;
        try
        {
            var seeds = queue.Items.Where(t => !t.Suggested && SmartFits(t)).ToArray();
            Random.Shared.Shuffle(seeds);
            var sources = await Task.WhenAll(seeds.Take(4).Select(SimilarTracks));
            if (closed || list != queue.Version || !queue.Smart || queue.Wanted == 0) return;
            // Nie Gehörtes zuerst; Bekanntes füllt nur auf.
            var found = Played.Order(queue.Fresh(sources, rejected));
            if (found.Length == 0) return;
            NotePlayed(queue.Suggest(found));
            if (page == "Player" && playerTab == 0) DisplayPlayer();
            UpdatePlayer();
        }
        // Ohne Vorschläge läuft die Liste einfach so weiter.
        catch (Exception) { }
        finally
        {
            suggesting = false;
            // Inzwischen läuft eine andere Liste.
            if (list != queue.Version) KeepSuggestions();
        }
    }

    private void SetSmart(bool on)
    {
        queue.SetSmart(on);
        sought = default;
        SaveShuffle();
        KeepSuggestions();
    }

    private void SaveShuffle()
    {
        ShowModes();
        ShowSuggested();
        if (settings.Shuffle == queue.Shuffle && settings.SmartShuffle == queue.Smart) return;
        (settings.Shuffle, settings.SmartShuffle) = (queue.Shuffle, queue.Smart);
        SaveSettings();
    }

    // Das Funkeln neben dem laufenden Titel.
    private void ShowSuggested()
    {
        NowSpark.Visibility = V(mirror == null && queue.Current is { Suggested: true });
        BigSpark.Visibility = V(queue.Current is { Suggested: true });
    }
}
