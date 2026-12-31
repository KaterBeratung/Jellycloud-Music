using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Eine Playlist oder ein Album bei einem Anbieter, mit „Merken“ aufgehoben.
public sealed record SavedLink(string Url, string Name, string Cover);

// Die Zeichen auf den Covern der festen Auswahl; None, wo stattdessen eine Zahl steht.
public enum PickedSymbol { None, Star, Flame, Sparkle, Disc, Microphone, Waveform, Crown, Headphones, Speaker, Guitar, Bolt }

// Eine Liste der festen Auswahl. Überschrift (mit ihrem Umbruch), Zahl oder Zeichen und zwei Farben (0xRRGGBB)
// bestimmen das selbst gezeichnete Cover.
public sealed record PickedList(string Name, string Headline, int Number, PickedSymbol Symbol, int From, int To, string Url)
{
    public string Service => OnlineLinks.Service(Url);
    // Nur bei der Top-Liste eines Landes.
    public ChartCountry? Country { get; init; }
}

// Eine Reihe der festen Auswahl in „Entdecken“.
public sealed record PickedRow(string Title, PickedList[] Lists);

// Adressen von Playlists und Alben bei Spotify, YouTube Music und Deezer.
public static partial class OnlineLinks
{
    private const string SpotifyList = "https://open.spotify.com/playlist/", YouTubeList = "https://music.youtube.com/playlist?list=";

    // Die Top-Listen von Spotify und YouTube Music zum Land; die von Deezer stehen in „Entdecken“ als eigene Karten
    // davor. Die Farben stehen bei ihrer Gestaltung (ChartLook).
    private static PickedList[] TopLists(string region) => ChartLists.For(region).Where(l => l.Service != "Deezer")
        .Select(l => new PickedList(l.Name, "Top\n" + (l.Country is { } land ? Lang.T(land.Name) : "Global"), l.Count, PickedSymbol.None, 0, 0, l.Url) { Country = l.Country })
        .ToArray();
    private static PickedList Pick(string name, string headline, PickedSymbol symbol, int from, int to, string url) =>
        new(name, headline, 0, symbol, from, to, url);

    // Außer den Top-Listen überall dieselben Listen.
    private static readonly PickedRow[] Everywhere =
    [
        new("Hits",
        [
            Pick("Today’s Top Hits", "Today’s\nTop Hits", PickedSymbol.Star, 0xFF5E7E, 0x8E1D9B, SpotifyList + "37i9dQZF1DXcBWIGoYBM5M"),
            Pick("Hot Hits Deutschland", "Hot Hits", PickedSymbol.Flame, 0xFFA21F, 0xC9184A, SpotifyList + "37i9dQZF1DX4jP4eebSWR9"),
            Pick("Pop Hits", "Pop Hits", PickedSymbol.Sparkle, 0xF76BC9, 0x4B3BD6, YouTubeList + "RDCLAK5uy_lvsJjhLzHoBcMJgsjxa-_5_uBys41yJ74"),
            Pick("All Out 2000s", Lang.T("All Out\n2000er"), PickedSymbol.Disc, 0x21C7C0, 0x3E2A8F, SpotifyList + "37i9dQZF1DX4o1oenSJRJd")
        ]),
        new(Lang.T("Nach Genre"),
        [
            Pick("Deutschrap Brandneu", "Deutschrap\nBrandneu", PickedSymbol.Microphone, 0x5B5F6B, 0x131316, SpotifyList + "37i9dQZF1DWSTqUqJcxFk6"),
            Pick("German Rap Hits", "German\nRap", PickedSymbol.Waveform, 0xB3242B, 0x1C0608, YouTubeList + "RDCLAK5uy_mY2Ebg_d4FadZ_0YNGiErI26K7Yy-fEcM"),
            Pick("RapCaviar", "Rap\nCaviar", PickedSymbol.Crown, 0xC9971C, 0x2B1B04, SpotifyList + "37i9dQZF1DX0XUsuxWHRQd"),
            Pick("mint", "mint", PickedSymbol.Headphones, 0x2FD3A0, 0x0B4A52, SpotifyList + "37i9dQZF1DX4dyzvuaRJ0n"),
            Pick("Techno Bunker", "Techno\nBunker", PickedSymbol.Speaker, 0x1C6B78, 0x03090D, SpotifyList + "37i9dQZF1DX6J5NfMJS675"),
            Pick("Rock Classics", "Rock\nClassics", PickedSymbol.Guitar, 0xD9531E, 0x35100A, SpotifyList + "37i9dQZF1DWXRqgorJj26U"),
            Pick("Classic Rock Hits", "Classic\nRock", PickedSymbol.Bolt, 0x8A5A3B, 0x1F120B, YouTubeList + "RDCLAK5uy_nZiG9ehz_MQoWQxY5yElsLHCcG0tv9PRg")
        ])
    ];

    // Feste Auswahl, dieselbe wie auf dem iPhone. Titel holt erst das Öffnen, wie bei einem eingefügten Link.
    public static PickedRow[] Rows => RowsFor(ChartLists.Region);

    public static PickedRow[] RowsFor(string region) => [new(Lang.T("Top-Listen"), TopLists(region)), .. Everywhere];

    public static IEnumerable<PickedList> AllPicked => Rows.SelectMany(r => r.Lists);

    // Eine Schreibweise je Liste, wie beim Server. null: Das lässt sich nicht merken.
    public static string? Normalize(string link)
    {
        if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var host = uri.Host.ToLowerInvariant();
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtu.be")
        {
            var list = uri.Query.TrimStart('?').Split('&').Where(p => p.StartsWith("list=", StringComparison.Ordinal))
                .Select(p => Uri.UnescapeDataString(p[5..])).FirstOrDefault();
            if (list != null && Id().IsMatch(list)) return "https://music.youtube.com/playlist?list=" + list;
            return parts is ["browse", var page] && Id().IsMatch(page) ? "https://music.youtube.com/browse/" + page : null;
        }
        var site = host switch { "open.spotify.com" => "https://open.spotify.com", "deezer.com" or "www.deezer.com" => "https://www.deezer.com", _ => null };
        if (site == null) return null;
        // Ein Sprachteil davor („intl-de“, „de“) gehört nicht zur Adresse.
        if (parts.Length == 3 && Language().IsMatch(parts[0])) parts = parts[1..];
        return parts is [("playlist" or "album") and var kind, var item] && Id().IsMatch(item) ? $"{site}/{kind}/{item}" : null;
    }

    // Woran dieselbe Liste in anderer Schreibweise wiedererkannt wird.
    public static string Key(string url) => Normalize(url) ?? url.Trim();

    public static string Service(string url) => !Uri.TryCreate(url, UriKind.Absolute, out var uri) ? ""
        : uri.Host.EndsWith("spotify.com", StringComparison.OrdinalIgnoreCase) ? "Spotify"
        : uri.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ? "YouTube Music"
        : uri.Host.EndsWith("deezer.com", StringComparison.OrdinalIgnoreCase) ? "Deezer" : "";

    // Jedes Suchwort muss in einem der Texte vorkommen. Ohne Suchwort passt alles.
    public static bool Matches(string query, params string[] texts)
    {
        static string Plain(string text) => text.Replace('’', '\'');
        return query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .All(word => texts.Any(text => Plain(text).Contains(Plain(word), StringComparison.OrdinalIgnoreCase)));
    }

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex Id();

    [GeneratedRegex("^(intl-)?[a-z]{2}(-[a-z]{2})?$", RegexOptions.IgnoreCase)]
    private static partial Regex Language();
}

// Die gemerkten Links auf diesem Gerät, verschlüsselt und je Konto. Ohne Datei nur bis zum Beenden.
public sealed class SavedDevice(string? file, string serverId, string user)
{
    private sealed record Book(string ServerId, string User, SavedLink[] Links);
    private SavedLink[] memory = [];

    public SavedLink[] Read()
    {
        if (file == null) return memory;
        try
        {
            if (!File.Exists(file)) return [];
            var book = JsonSerializer.Deserialize<Book>(SealedFile.Read(file));
            return book is { Links: not null } && book.ServerId == serverId && book.User == user
                && book.Links.All(l => l is { Url: not null, Name: not null, Cover: not null }) ? book.Links : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public void Write(SavedLink[] links)
    {
        if (file == null) { memory = links; return; }
        try
        {
            if (links.Length == 0) { File.Delete(file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            SealedFile.Write(file, JsonSerializer.SerializeToUtf8Bytes(new Book(serverId, user, links)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Clear(string file) => LibraryCache.Clear(file);
}

// „Gemerkt“: Die Liste liegt im Konto auf dem Server. Nimmt er sie nicht an (gekoppelte Apps: 403, ältere Server: 404),
// bleibt sie auf dem Gerät und zieht um, sobald er sie nimmt.
public sealed class SavedShelf(Downtify api, SavedDevice device)
{
    private const string Route = "api/library/saved-links";
    private readonly SemaphoreSlim turn = new(1, 1);
    public SavedLink[] Links { get; private set; } = device.Read();

    public bool Has(string url) => Links.Any(l => Same(l, url));

    private static bool Same(SavedLink link, string url) => OnlineLinks.Key(link.Url) == OnlineLinks.Key(url);

    private static SavedLink[] Without(IEnumerable<SavedLink> links, string url) => links.Where(l => !Same(l, url)).ToArray();

    // Der Server nimmt das Merken von dieser Anmeldung nicht an; auch eine abgelaufene Web-Sitzung zählt dazu.
    private static bool Refused(ApiException ex) => ex.Status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound
        or HttpStatusCode.MethodNotAllowed or HttpStatusCode.Unauthorized;

    // Kein Netz oder eine unbrauchbare Antwort. Eine abgelehnte Anmeldung gehört nicht dazu.
    private static bool Unreachable(Exception ex, CancellationToken ct) => !ct.IsCancellationRequested
        && ex is JsonException or OperationCanceledException or HttpRequestException { StatusCode: not HttpStatusCode.Unauthorized };

    // Neu vom Server. Was auf dem Gerät wartet, zieht dabei um. Ohne Netz bleibt stehen, was schon da ist.
    public Task Refresh(CancellationToken ct) => Turn(async () =>
    {
        var waiting = device.Read();
        try
        {
            var data = await api.Get(Route, ct);
            if (data.Obj("links").ValueKind != JsonValueKind.Array) { Links = waiting; return; }
            var list = data.Items("links").Select(l => new SavedLink(l.Str("url"), l.Str("name"), l.Str("cover")))
                .Where(l => l.Url.Length > 0).ToList();
            foreach (var link in waiting)
            {
                if (!list.Any(l => Same(l, link.Url)))
                {
                    var moved = true;
                    try { await api.Put(Route, link, ct); }
                    catch (ApiException) { moved = false; }
                    list.Add(link);
                    if (!moved) continue;
                }
                // Frisch gelesen: Ein zweites Fenster kann inzwischen etwas gemerkt haben.
                device.Write(Without(device.Read(), link.Url));
            }
            Links = [.. list];
        }
        catch (ApiException ex) when (Refused(ex)) { Links = waiting; }
        catch (ApiException) { }
        catch (Exception ex) when (Unreachable(ex, ct)) { }
    }, ct);

    public Task Add(SavedLink link, CancellationToken ct) => Turn(async () =>
    {
        try
        {
            await api.Put(Route, link, ct);
            device.Write(Without(device.Read(), link.Url));
        }
        catch (ApiException ex) when (Refused(ex)) { device.Write([.. Without(device.Read(), link.Url), link]); }
        Links = [.. Without(Links, link.Url), link];
    }, ct);

    public Task Remove(string url, CancellationToken ct) => Turn(async () =>
    {
        var here = device.Read().Any(l => Same(l, url));
        // Der Server bekommt die Adresse so zurück, wie er sie nennt.
        var stored = Links.FirstOrDefault(l => Same(l, url))?.Url ?? url;
        try { await api.Delete(Route + "?url=" + Downtify.Q(stored), ct); }
        // Was nur auf dem Gerät liegt, geht auch ohne Server.
        catch (ApiException ex) when (ex.Status == HttpStatusCode.NotFound || here) { }
        catch (Exception ex) when (here && Unreachable(ex, ct)) { }
        device.Write(Without(device.Read(), url));
        Links = Without(Links, url);
    }, ct);

    private async Task Turn(Func<Task> step, CancellationToken ct)
    {
        await turn.WaitAsync(ct);
        try { await step(); }
        finally { turn.Release(); }
    }
}
