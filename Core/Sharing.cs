using System.Text.Json;

namespace JellycloudMusic.Core;

// Links zum Weitergeben. Downtify hat keine öffentlichen Seiten, deshalb führen sie zu song.link: Dort wählt
// der Empfänger seinen Dienst. Zum Finden gehen nur Künstler und Titel an die offene Suche von Deezer.
public static class ShareLinks
{
    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(8) };

    // Titel aus dem Netz bringen ihre Herkunft mit.
    public static string? Of(CatalogEntry entry) => Page(entry.Data.Str("url")) ?? Page(entry.Data.Str("spotify_url"));

    // Die Adresse eines Titels bei Spotify, Deezer oder YouTube als Seite bei song.link, sonst nichts.
    public static string? Page(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        var (service, id) = uri.Host switch
        {
            "open.spotify.com" when parts is [.., "track", var track] => ("s", track),
            "www.deezer.com" or "deezer.com" when parts is [.., "track", var track] => ("d", track),
            "music.youtube.com" or "www.youtube.com" when parts is ["watch"] =>
                ("y", uri.Query.TrimStart('?').Split('&').FirstOrDefault(p => p.StartsWith("v=", StringComparison.Ordinal))?[2..] ?? ""),
            _ => ("", "")
        };
        return id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? $"https://song.link/{service}/{id}" : null;
    }

    // Nur derselbe Titel desselben Künstlers zählt.
    private static IEnumerable<JsonElement> Hits(JsonElement root, string title, IReadOnlyList<string> artists)
    {
        var wanted = SongIndex.Fold(title);
        var names = artists.Concat(artists.SelectMany(a => a.Split([",", ";", " & "], StringSplitOptions.RemoveEmptyEntries)))
            .Select(SongIndex.Fold).Where(x => x.Length > 0).ToHashSet();
        return root.Items("data")
            .Where(d => SongIndex.Fold(d.Str("title")) == wanted && names.Contains(SongIndex.Fold(d.Obj("artist").Str("name"))));
    }

    private static double Apart(JsonElement hit, double duration) => duration > 0 ? Math.Abs(hit.Num("duration") - duration) : 0;

    // Unter mehreren Fassungen die mit der passendsten Länge.
    public static string? Match(JsonElement root, string title, IReadOnlyList<string> artists, double duration) =>
        Hits(root, title, artists).OrderBy(d => Apart(d, duration))
            .Select(d => Page(d.Str("link"))).FirstOrDefault(page => page != null);

    // Das Cover desselben Titels, am liebsten vom gleichnamigen Album.
    public static string? Cover(JsonElement root, string title, IReadOnlyList<string> artists, string album, double duration)
    {
        var record = SongIndex.Fold(album);
        return Hits(root, title, artists)
            .OrderByDescending(d => record.Length > 0 && SongIndex.Fold(d.Obj("album").Str("title")) == record)
            .ThenBy(d => Apart(d, duration))
            .Select(d => DiscordPresence.PublicCover(d.Obj("album").Str("cover_big"))).FirstOrDefault(cover => cover != null);
    }

    // Ohne passenden Titel kommt nichts zurück; ist Deezer nicht erreichbar, eine HttpRequestException.
    public static async Task<string?> Find(string title, IReadOnlyList<string> artists, double duration, CancellationToken ct)
    {
        try
        {
            using var document = await Ask(Web, title, artists, ct);
            return document == null ? null : Match(document.RootElement, title, artists, duration);
        }
        catch (JsonException) { return null; }
    }

    // Die Antwort der Suche; ohne Künstler oder Titel wird nicht gefragt.
    public static async Task<JsonDocument?> Ask(HttpClient web, string title, IReadOnlyList<string> artists, CancellationToken ct)
    {
        var lead = artists.Count == 0 ? "" : artists[0].Split(',', ';')[0].Trim();
        if (lead.Length == 0 || title.Length == 0) return null;
        var query = "https://api.deezer.com/search?limit=25&q=" + Uri.EscapeDataString(lead + " " + SongIndex.Fold(title));
        for (var again = true; ; again = false)
        {
            string text;
            try { text = await web.GetStringAsync(query, ct); }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new HttpRequestException(Lang.T("Deezer antwortet nicht."), ex); }
            var document = JsonDocument.Parse(text);
            // Bei zu vielen Anfragen bremst Deezer: kurz warten und noch einmal.
            if (!again || document.RootElement.Obj("error").Int("code") != 4) return document;
            document.Dispose();
            await Task.Delay(5000, ct);
        }
    }
}
