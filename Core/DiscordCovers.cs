namespace JellycloudMusic.Core;

// Cover für den Discord-Status, wenn ein Titel keine öffentliche Adresse mitbringt, etwa aus der Mediathek oder
// offline: die offene Suche von Deezer bekommt Künstler und Titel. Gefragt wird nur, während Discord etwas zeigt.
public sealed class DiscordCovers(HttpMessageHandler? handler = null, TimeSpan? retry = null)
{
    private readonly HttpClient web = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(8) };
    private readonly TimeSpan retry = retry ?? TimeSpan.FromSeconds(60);
    // Je Titel eine Suche. Auch „kein Treffer“ bleibt gemerkt, eine gescheiterte wird nach einer Weile wiederholt.
    private readonly Dictionary<(string, string, string), (Task<string?> Search, DateTime At)> known = [];

    // Kehrt sofort zurück: das gefundene Cover, sonst null. Die Suche läuft nebenher; wer später noch einmal
    // fragt, bekommt ihr Ergebnis.
    public string? Of(Track track)
    {
        // Radio, Podcasts und Videos werden nicht gesucht.
        if (track.Podcast != null || track.Video != null || track.Id == "radio:live"
            || DiscordPresence.PublicCover(track.CoverUrl) != null) return null;
        var key = (track.Title, track.Artist, track.Album);
        if (!known.TryGetValue(key, out var entry)
            || entry.Search is { IsCompleted: true, IsCompletedSuccessfully: false } && DateTime.UtcNow - entry.At >= retry)
            known[key] = entry = (Search(track), DateTime.UtcNow);
        return entry.Search.IsCompletedSuccessfully ? entry.Search.Result : null;
    }

    private async Task<string?> Search(Track track)
    {
        using var document = await ShareLinks.Ask(web, track.Title, [track.Artist], CancellationToken.None);
        if (document == null) return null;
        // Eine Fehlermeldung von Deezer ist kein „kein Treffer“.
        if (!document.RootElement.TryGetProperty("data", out _)) throw new HttpRequestException(Lang.T("Deezer antwortet mit einem Fehler."));
        return ShareLinks.Cover(document.RootElement, track.Title, [track.Artist], track.Album, track.Duration);
    }
}
