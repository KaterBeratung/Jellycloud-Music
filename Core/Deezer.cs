using System.Text.Json;

namespace JellycloudMusic.Core;

public sealed record DeezerPlaylist(string Name, string Owner, int Tracks, string Cover, string Url);

// Downtify kann nach Playlists nicht suchen, deshalb fragt die App die offene Suche von Deezer direkt.
// Dorthin geht nur der Suchbegriff, ohne Konto und ohne Angaben zum Server.
public static class DeezerSearch
{
    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static async Task<DeezerPlaylist[]> Playlists(string query, CancellationToken ct)
    {
        var text = await Web.GetStringAsync("https://api.deezer.com/search/playlist?limit=40&q=" + Uri.EscapeDataString(query), ct);
        using var document = JsonDocument.Parse(text);
        return Parse(document.RootElement);
    }

    // Leere Listen und Adressen, die nicht zu Deezer führen, bleiben weg.
    public static DeezerPlaylist[] Parse(JsonElement root) => root.Items("data")
        .Select(p => new DeezerPlaylist(p.Str("title"), p.Obj("user").Str("name"), p.Int("nb_tracks"),
            p.Str("picture_big", p.Str("picture_medium")), p.Str("link")))
        .Where(p => p.Name.Length > 0 && p.Tracks > 0 && p.Url.StartsWith("https://www.deezer.com/playlist/", StringComparison.Ordinal))
        .ToArray();
}
