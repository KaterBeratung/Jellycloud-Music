using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace JellycloudMusic.Core;

public sealed record Track(string Id, string Title, string Artist, string Album, double Duration,
    bool HasCover = false, string? LocalPath = null, string? Codec = null, string? AlbumId = null, string? AlbumArtist = null,
    int? TrackNumber = null, double? Added = null)
{
    [System.Text.Json.Serialization.JsonIgnore] public Episode? Podcast { get; init; }
    // Gesetzt bei Titeln aus dem Katalog, die nur gestreamt werden.
    [System.Text.Json.Serialization.JsonIgnore] public CatalogEntry? Stream { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string? CoverUrl { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool InLibrary => Podcast == null && Stream == null;
    public string Credit => string.IsNullOrWhiteSpace(AlbumArtist) ? Artist : AlbumArtist;
    public string Key => string.IsNullOrWhiteSpace(AlbumId) ? Credit + "\n" + Album : AlbumId;
    public override string ToString() => string.IsNullOrEmpty(Artist) ? Title : $"{Title} – {Artist}";
    public string Time => Clock(Duration);
    public string Format => Codec?.ToUpperInvariant() ?? "";
    public static string Clock(double seconds) => TimeSpan.FromSeconds(Math.Max(0, seconds))
        .ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
}

public sealed record Session(string Address, string ServerId, string User, string Token);

public sealed partial class Downtify : IDisposable
{
    private readonly HttpClient http;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
    };
    private sealed record Capabilities(bool PasswordSignIn, bool SignedUrls, bool PlaylistEditing, bool Podcasts, bool? Lyrics);
    private sealed record Info(string Product, int ApiVersion, string ServerId, Capabilities? Capabilities, bool LibraryOnly);
    private sealed record Account(string Username);
    private sealed record Login(string Token, Account? User);
    private sealed record Library(Track[] Tracks);
    private sealed record Signed(string[] Urls);
    public Session? Current { get; private set; }
    public bool CanSign { get; private set; }

    public Downtify(string address, HttpMessageHandler? handler = null)
    {
        if (!Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.Host.Length == 0)
            throw new InvalidDataException("Gib eine vollständige Serveradresse mit https:// oder http:// ein.");
        http = new HttpClient(handler ?? new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
        }) { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(75) };
    }

    private async Task<T> Send<T>(string path, CancellationToken ct, object? body = null)
    {
        using var res = body is null ? await http.GetAsync(path, ct)
            : await http.PostAsJsonAsync(path, body, Json, ct);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new JsonException();
    }

    public async Task<Session> ConnectAsync(string user, string password, string? code,
        Session? saved, CancellationToken ct)
    {
        var info = await Send<Info>("api/server/info", ct);
        if (info.Product != "Downtify" || info.ApiVersion != 1 || string.IsNullOrWhiteSpace(info.ServerId))
            throw new InvalidDataException("Dieser Server unterstützt die Downtify-API v1 nicht.");
        CanEdit = info.Capabilities?.PlaylistEditing == true;
        HasPodcasts = info.Capabilities?.Podcasts == true;
        HasLyrics = info.Capabilities?.Lyrics != false;
        LibraryOnly = info.LibraryOnly;
        CanSign = info.Capabilities?.SignedUrls == true;
        string address = http.BaseAddress!.AbsoluteUri;
        if (saved != null)
        {
            if (saved.ServerId != info.ServerId || saved.Address != address)
                throw new InvalidDataException("Der Server hat sich geändert. Bitte neu anmelden.");
            Current = saved;
        }
        else
        {
            if (code is null && info.Capabilities?.PasswordSignIn != true)
                throw new InvalidDataException("Dieser Server erwartet einen Kopplungscode. Wähle „Code“.");
            const string deviceName = "Jellycloud Music";
            var login = code is null
                ? await Send<Login>("api/auth/token", ct,
                    new { username = user, password, deviceName, platform = "windows" })
                : await Send<Login>("api/auth/pair", ct, new { code, deviceName, platform = "windows" });
            if (string.IsNullOrWhiteSpace(login.Token)) throw new JsonException();
            Current = new(address, info.ServerId, login.User?.Username ?? user, login.Token);
        }
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Current.Token);
        return Current;
    }

    public async Task<Track[]> LibraryAsync(bool refresh, CancellationToken ct)
    {
        var data = await Send<Library>("api/v1/library?since=0" + (refresh ? "&refresh=true" : ""), ct);
        return (data.Tracks ?? throw new JsonException()).Where(t => !string.IsNullOrEmpty(t.Id))
            .Select(t => t with {
                LocalPath = null, Title = string.IsNullOrWhiteSpace(t.Title) ? "Ohne Titel" : t.Title,
                Artist = t.Artist ?? "", Album = t.Album ?? "",
                Duration = double.IsFinite(t.Duration) ? Math.Clamp(t.Duration, 0, 864000) : 0
            }).ToArray();
    }

    private static string Route(Track t, string resource)
    {
        if (t.Id is "." or "..") throw new InvalidDataException("Ungültige Titelkennung.");
        return "api/v1/tracks/" + Uri.EscapeDataString(t.Id) + "/" + resource;
    }

    public async Task<Uri> StreamAsync(Track track, CancellationToken ct)
    {
        var path = "/" + AudioPath(track);
        var result = await Send<Signed>("api/v1/sign", ct,
            new { items = new[] { new { path } }, ttl = 14400 });
        var url = result.Urls?.FirstOrDefault();
        if (url == null || !url.StartsWith(path + "?", StringComparison.Ordinal)) throw new JsonException();
        return new Uri(http.BaseAddress!, url[1..]);
    }

    public Task<byte[]> CoverAsync(Track t, CancellationToken ct, int size = 300) =>
        http.GetByteArrayAsync(Route(t, "cover") + "?size=" + size, ct);

    public async Task<(byte[] Bytes, string Type)> AudioAsync(Track t, CancellationToken ct)
    {
        using var response = await http.GetAsync(AudioPath(t), HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        const int limit = 96 * 1024 * 1024;
        if (response.Content.Headers.ContentLength is not (>= 1 and <= limit))
            throw new InvalidDataException("Für große Dateien muss der Server signierte URLs unterstützen.");
        await response.Content.LoadIntoBufferAsync(limit, ct);
        return (await response.Content.ReadAsByteArrayAsync(ct),
            response.Content.Headers.ContentType?.MediaType ?? "audio/mpeg");
    }
    public void Dispose() => http.Dispose();
}
