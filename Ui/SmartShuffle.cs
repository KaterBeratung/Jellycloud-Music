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
            var found = queue.Fresh(sources, rejected);
            if (found.Length == 0) return;
            queue.Suggest(found);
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
