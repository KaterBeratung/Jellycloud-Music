using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

public sealed record BlockedArtist(string Name, string Key);
public sealed record ArtChoice(string Source, string Name, string ImageUrl);

// „Nicht mehr vorschlagen“, das eigene Künstlerfoto und der Liedtext-Versatz in der Datei.
public sealed partial class Downtify
{
    // Wie der Server Namen vergleicht: ohne Zeichen, die in Dateinamen nicht vorkommen, und ohne Groß und Klein.
    public static string ArtistKey(string name)
    {
        var clean = Regex.Replace(name, "[\\\\/:*?\"<>|\\x00-\\x1f]", "").Trim().Trim('.');
        return Regex.Replace(clean, "\\s+", " ").ToLowerInvariant().Replace("ß", "ss");
    }

    public async Task<BlockedArtist[]> Blocked(CancellationToken ct) => (await Get("api/discover/blocked", ct)).Items()
        .Select(x => x.Str("name")).Where(n => n.Length > 0).Select(n => new BlockedArtist(n, ArtistKey(n))).ToArray();

    public Task Block(string name, CancellationToken ct) =>
        Post("api/discover/blocked", new Dictionary<string, object> { ["name"] = name }, ct);

    public Task Unblock(string name, CancellationToken ct) => Delete("api/discover/blocked?name=" + Q(name), ct);

    // Gespeicherte Fotos zu vielen Künstlern auf einmal; der Wert ist ihr Stand.
    public async Task<Dictionary<string, (string Url, long Version)>> ArtistPhotos(IReadOnlyList<string> names, CancellationToken ct)
    {
        var found = new Dictionary<string, (string Url, long Version)>();
        foreach (var part in names.Chunk(300))
        {
            var answer = await Post("api/artists/art/bulk", new Dictionary<string, object> { ["names"] = part }, ct);
            if (answer.ValueKind != JsonValueKind.Object) continue;
            foreach (var entry in answer.EnumerateObject())
                if (entry.Value.Str("photo_url") is { Length: > 0 } url)
                    found[entry.Name] = (url, (long)entry.Value.Num("photo_version"));
        }
        return found;
    }

    public async Task<ArtChoice[]> ArtistPhotoChoices(string name, CancellationToken ct) =>
        (await Get("api/artists/art/search?name=" + Q(name), ct)).Items()
        .Select(x => new ArtChoice(x.Str("source"), x.Str("name"), x.Str("image_url")))
        .Where(x => x.ImageUrl.StartsWith("https://", StringComparison.Ordinal)).ToArray();

    public Task SetArtistPhoto(string name, ArtChoice choice, CancellationToken ct) => Post("api/artists/art/from_url",
        new Dictionary<string, object> { ["name"] = name, ["kind"] = "photo", ["image_url"] = choice.ImageUrl, ["source"] = choice.Source }, ct);

    public Task UploadArtistPhoto(string name, byte[] bytes, string type, CancellationToken ct) =>
        Upload(HttpMethod.Post, "api/artists/art/upload?name=" + Q(name) + "&kind=photo", bytes, type, ct);

    public Task ResetArtistPhoto(string name, CancellationToken ct) => Delete("api/artists/art?name=" + Q(name) + "&kind=photo", ct);

    // Das gespeicherte Foto, sonst das von Deezer.
    public Task<byte[]> ArtistPhoto(string name, CancellationToken ct) => Bytes("api/artists/photo-proxy?name=" + Q(name), ct);

    // Mehr verschiebt der Server nicht auf einmal.
    public const int MaxLyricsShift = 60_000;

    // Schreibt die Zeitstempel in der Datei um; positiv heißt später.
    public Task ShiftLyrics(string file, int milliseconds, CancellationToken ct) => Post("api/library/lyrics/offset",
        new Dictionary<string, object> { ["file"] = file, ["offset_ms"] = milliseconds }, ct);
}
