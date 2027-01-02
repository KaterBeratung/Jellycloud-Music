using System.Net.Http.Json;
using System.Text.Json;

namespace JellycloudMusic.Core;

public sealed record Playlist(string Name, string[] TrackIds, bool Manual, bool Mine, bool CanEditTracks, string? Owner, bool Liked)
{
    public string? DisplayName { get; init; }
    // private, shared oder public
    public string Visibility { get; init; } = "private";
    // Eigenes Bild auf dem Server (Pfad für /playlist-cover), sonst leer.
    public string? Cover { get; init; }
    public bool Favorite { get; init; }
    public bool Followed { get; init; }
    // Nur bei Subsonic: die Kennung auf dem Server.
    public string? RemoteId { get; init; }
    public bool Writable => Manual && !Liked && (Mine || CanEditTracks);
    public string Title => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName
        : !string.IsNullOrWhiteSpace(Name) ? Name : Lang.T("Ohne Namen");
    public override string ToString() => Title;
}
public sealed record Show(int Id, string Name, string Author, int EpisodeCount, string? ArtworkUrl = null, string? FeedUrl = null);
// ArtworkUrl: das eigene Bild der Folge. Der Server nennt keins, es kommt aus dem Feed.
public sealed record Episode(int Id, string Title, string? Filename, double? DurationSeconds, double? PositionSeconds, bool Played,
    string? Guid = null, string? EnclosureUrl = null, string? ArtworkUrl = null);
public sealed record Lyrics(string? Plain, string? Synced);
public sealed record Job(JsonElement Song, string Status, double? Progress, string? Message)
{
    public string Name => CatalogEntry.NameOf(Song);
    public string State => Status switch {
        "queued" => Lang.T("Wartet"), "downloading" => Lang.F("Wird geladen · {0:0} %", Progress ?? 0),
        "done" => Lang.T("Fertig"), "error" => Lang.T("Fehler · ") + Message, _ => Status
    };
}
public sealed record CatalogEntry(JsonElement Data)
{
    public static string NameOf(JsonElement row) => row.ValueKind != JsonValueKind.Object ? row.ToString()
        : row.TryGetProperty("name", out var n) ? n.ToString()
        : row.TryGetProperty("title", out var t) ? t.ToString() : Lang.T("Ohne Titel");
    public string Name => NameOf(Data);
    public string By => Data.TryGetProperty("artists", out var a) && a.ValueKind == JsonValueKind.Array
        ? string.Join(", ", a.EnumerateArray().Select(NameOf)) :
        Data.TryGetProperty("artist", out var one) ? one.ToString() : "";
    // Die Künstler einzeln, so wie der Katalog sie nennt.
    public string[] Artists => Data.TryGetProperty("artists", out var a) && a.ValueKind == JsonValueKind.Array
        ? a.EnumerateArray().Select(NameOf).ToArray() : [By];
    public string Album => Field("album_name") ?? Field("album") ?? "";
    public double Duration => Data.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
    public string? Cover => (Field("cover_url") ?? Field("cover")) is { } url && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null;
    private string? Field(string name) => Data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // Als Titel für die Wiedergabe, ohne dass er in der Mediathek liegt. Die Kennung nennt genau diese Zeile:
    // Zwei Veröffentlichungen desselben Lieds teilen sich sonst ein Cover.
    public Track ToTrack() => new("stream-" + (Downtify.VideoIdOf(this) ?? (Field("url") is { Length: > 0 } url ? url
        : Field("song_id") is { Length: > 0 } id ? id : Name + "|" + By)), Name, By, Album, Duration, Codec: "Stream")
    { Stream = this, CoverUrl = Cover };
}

public sealed partial class Downtify
{
    private sealed record Likes(string[] TrackIds);
    private sealed record EpisodeList(Episode[] Episodes);
    public bool CanEdit { get; private set; }
    public bool LibraryOnly { get; private set; }
    public bool HasPodcasts { get; private set; }
    public bool HasLyrics { get; private set; }

    private static string AudioPath(Track track)
    {
        if (track.Podcast == null) return Route(track, "stream");
        var parts = track.Podcast.Filename?.Split('/');
        if (parts == null || parts.Any(x => x is "" or "." or ".." || x.Contains('\\')))
            throw new InvalidDataException(Lang.T("Diese Folge ist auf dem Server noch nicht verfügbar."));
        return "downloads/" + string.Join("/", parts.Select(Uri.EscapeDataString));
    }

    private async Task Write(string url, object body, CancellationToken ct, bool put = false)
    {
        using var r = put ? await http.PutAsJsonAsync(url, body, Json, ct)
            : await http.PostAsJsonAsync(url, body, Json, ct);
        r.EnsureSuccessStatusCode();
    }
    // Für manuelle Playlists setzt der Server selbst ein Bild aus den Covern zusammen. Ob eines wirklich
    // eigen ist, steht nur in /playlists; fehlt die Angabe oder die Antwort, gilt es als eigenes.
    public async Task<Playlist[]> Playlists(CancellationToken ct)
    {
        if (sonic != null) return await sonic.Playlists(ct);
        var lists = Sound(await Send<Playlist[]>("api/v1/playlists",ct));
        if (!lists.Any(p => p.Manual && p.Cover is { Length: > 0 })) return lists;
        try
        {
            var made = (await Send<JsonElement>("playlists",ct)).Items()
                .Where(p => p.Bool("manual") && !p.Bool("explicit_cover", true))
                .Select(p => p.Str("name")).ToHashSet(StringComparer.Ordinal);
            return lists.Select(p => p.Manual && made.Contains(p.Name) ? p with { Cover = null } : p).ToArray();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is ApiException or JsonException or HttpRequestException) { return lists; }
    }
    private static string Remote(Playlist list) => list.RemoteId ?? throw new InvalidDataException(Lang.T("Unerwartete Antwort des Servers."));

    public async Task<Playlist> Create(string name, CancellationToken ct)
    {
        var made = new Playlist(name, [], true, true, true, null, false);
        if (sonic != null) return made with { RemoteId = await sonic.Create(name, ct) };
        await Write("api/v1/playlists",new { name },ct);
        return made;
    }
    public Task Add(Playlist list, string[] ids, CancellationToken ct) => sonic != null ? sonic.Add(Remote(list), ids, ct)
        : Write("api/v1/playlists/tracks",new { name = list.Name, add = ids },ct);
    // Occurrence zählt, das wievielte Vorkommen des Titels gemeint ist, ab 0.
    public Task Remove(Playlist list, (string Id, int Occurrence)[] entries, CancellationToken ct) => sonic != null
        ? sonic.Remove(Remote(list), entries, ct)
        : Write("api/v1/playlists/tracks",
            new { name = list.Name, removeEntries = entries.Select(e => new { trackId = e.Id, occurrence = e.Occurrence }).ToArray() },ct);
    public Task Order(Playlist list, string[] ids, CancellationToken ct) => sonic != null ? sonic.Order(Remote(list), ids, ct)
        : Put("api/v1/playlists/order",new { name = list.Name, trackIds = ids },ct);
    // Importierte Playlists behalten bei Downtify ihren Namen und bekommen nur eine eigene Anzeige.
    public Task Rename(Playlist list, string newName, CancellationToken ct) => sonic != null ? sonic.Rename(Remote(list), newName, ct)
        : Post(list.Manual ? "api/v1/playlists/rename" : "api/library/playlists/rename",new { name = list.Name, newName },ct);
    public Task DeletePlaylist(Playlist list, CancellationToken ct) => sonic != null ? sonic.Delete(Remote(list), ct)
        : Delete(list.Manual ? "api/v1/playlists?name=" + Q(list.Name) : "api/library/playlist?playlist_name=" + Q(list.Name),ct);
    // Titel nimmt der Server nur in eine Playlist, die es gibt; den Namen darf er beim Anlegen anpassen.
    // Gibt es den Namen schon, wird diese Liste ergänzt. Gibt den Namen zurück, unter dem die Titel liegen.
    public async Task<string> SaveAsPlaylist(string name, string[] ids, IEnumerable<Playlist> existing, CancellationToken ct)
    {
        var same = existing.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (sonic != null)
        {
            var list = same ?? await Create(name, ct);
            await sonic.Add(Remote(list), ids, ct);
            return list.Name;
        }
        if (same != null) name = same.Name;
        else if ((await Post("api/v1/playlists", new { name }, ct)).Str("name") is { Length: > 0 } made) name = made;
        await Post("api/v1/playlists/tracks", new Dictionary<string, object> { ["name"] = name, ["add"] = ids }, ct);
        return name;
    }
    public async Task<string[]> Favorites(CancellationToken ct) => sonic != null ? await sonic.Favorites(ct)
        : (await Send<Likes>("api/v1/likes",ct)).TrackIds?.Where(id => id != null).ToArray() ?? [];
    public Task Like(string id, bool liked, CancellationToken ct) => sonic != null ? sonic.Like(id, liked, ct)
        : Write("api/v1/likes",new { trackId=id, liked },ct,true);
    public Task<Lyrics> Text(Track t, CancellationToken ct) => sonic != null ? sonic.Text(t.Id, ct) : Send<Lyrics>(Route(t,"lyrics"),ct);
    public Task Listen(string id, Guid playId, DateTime playedAt, CancellationToken ct) => sonic != null
        ? sonic.Scrobble(id, playedAt, ct) : Write("api/discover/listens",new { trackId=id, playId, playedAt },ct);
    // Ein gestreamter Titel hat keine Kennung in der Mediathek; dann zählen die Angaben selbst, mit dem ersten Künstler.
    public Task ListenStreamed(Track track, Guid playId, DateTime playedAt, CancellationToken ct) => Write("api/discover/listens",
        new { artist = track.Stream?.Artists.FirstOrDefault() ?? track.Artist, title = track.Title, album = track.Album,
            duration = (int)Math.Round(track.Duration), playId, playedAt }, ct);
    // Was dieses Konto zuletzt gestreamt hat, auf allen Geräten. Nur mit der Web-Sitzung eines Admins.
    public async Task<RecentSong[]> PlayedStreams(CancellationToken ct)
    {
        var me = (await Get("api/me", ct)).Obj("user").Int("id");
        // Ohne Kennung kämen die Einträge aller Benutzer.
        if (me <= 0) return [];
        return SharedRecent.Streamed((await Get("api/activity?kind=playback&limit=200&user_id=" + me, ct)).Items("entries"));
    }
    public Task<Job[]> Jobs(CancellationToken ct) => Send<Job[]>("api/queue",ct);

    // ---------- Zuletzt gehört ----------

    // Mit der Web-Sitzung einen eigenen Subsonic-Zugang anlegen. null: Subsonic ist auf dem Server ausgeschaltet.
    public async Task<RecentAccess?> CreateRecentAccess(string name, CancellationToken ct)
    {
        if (!(await Get("api/auth/subsonic", ct)).Bool("enabled")) return null;
        var made = await Post("api/auth/subsonic", new { name }, ct);
        var (password, device) = (made.Str("password"), made.Obj("device").Str("id"));
        if (password.Length == 0 || device.Length == 0) throw new JsonException();
        var (token, salt) = Subsonic.Credentials(password);
        return new(made.Str("username"), salt, token, device);
    }

    // Die zuletzt gehörten Titel laut Server. access: nur bei Downtify nötig, Subsonic hat seine Anmeldung schon.
    public async Task<RecentSong[]?> RecentlyPlayed(RecentAccess? access,
        IDictionary<string, (string Stamp, RecentSong[] Songs)> known, CancellationToken ct)
    {
        if (sonic != null) return await sonic.Recent(known, ct);
        if (access == null) return null;
        using var own = new Subsonic(http.BaseAddress!, access.User, access.Token, access.Salt, inner, token => VerifyAsync(token))
            { SignedIn = true };
        return await own.Recent(known, ct);
    }

    // Meldet eigene Zugänge ab und gibt die zurück, die der Server nicht mehr führt. Anschrift und Sitzung werden
    // sofort festgehalten: Beim Abmelden ist diese Verbindung gleich danach geschlossen.
    public Task<string[]> Release(string[] devices)
    {
        if (IsSubsonic || !SignedIn || !Verified || devices.Length == 0) return Task.FromResult<string[]>([]);
        var (address, cookie) = (http.BaseAddress!, Current!.Web);
        return Task.Run(async () =>
        {
            using var client = new HttpClient(stand ?? Plain(), stand == null) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.Add("Cookie", "downtify_session=" + cookie);
            var gone = new List<string>();
            foreach (var id in devices)
                try
                {
                    using var answer = await client.DeleteAsync("api/auth/devices/" + Q(id));
                    if (answer.IsSuccessStatusCode || answer.StatusCode == System.Net.HttpStatusCode.NotFound) gone.Add(id);
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { break; }
            return gone.ToArray();
        });
    }

    public async Task<CatalogEntry[]> SearchCatalog(string q, CancellationToken ct)
    {
        if (LibraryOnly) return [];
        var results = await Send<JsonElement[]>("api/songs/search?query=" + Uri.EscapeDataString(q), ct);
        return results.Where(r => r.ValueKind == JsonValueKind.Object).Select(r => new CatalogEntry(r)).ToArray();
    }

    public async Task<int> Enqueue(CatalogEntry row, CancellationToken ct)
    {
        if (LibraryOnly) throw new InvalidDataException(Lang.T("Dieser Server erlaubt nur die eigene Mediathek."));
        var response = await Send<JsonElement>("api/download/batch", ct, new {
            songs = new[] {row.Data}, skipIfInLibrary = true, generateM3u = false
        });
        return response.TryGetProperty("count",out var count) ? count.GetInt32() : 1;
    }

    public async Task<Show[]> Podcasts(CancellationToken ct) => Sound(await Send<Show[]>("api/podcasts/shows",ct));
    public async Task<Episode[]> Episodes(int id, CancellationToken ct) =>
        (await Send<EpisodeList>($"api/podcasts/shows/{id}/episodes",ct)).Episodes?.Where(e => e != null)
            .Select(e => e with { Title = e.Title ?? Lang.T("Ohne Titel") }).ToArray() ?? [];

    // Der Server darf Felder leer lassen. Die Oberfläche rechnet mit Namen und Listen; ohne sie brach die App ab.
    private static Playlist[] Sound(Playlist[] lists) => lists.Where(p => p != null).Select(p => p with
    {
        Name = p.Name ?? "", TrackIds = p.TrackIds?.Where(id => id != null).ToArray() ?? [], Visibility = p.Visibility ?? "private"
    }).ToArray();
    private static Show[] Sound(Show[] shows) => shows.Where(s => s != null).Select(s => s with
    {
        Name = string.IsNullOrWhiteSpace(s.Name) ? Lang.T("Podcast ohne Namen") : s.Name, Author = s.Author ?? ""
    }).ToArray();
    public Task<Episode> FetchEpisode(int id, CancellationToken ct) =>
        Send<Episode>($"api/podcasts/episodes/{id}/download",ct,new {});
    public Task SavePosition(int id, double position, bool played, CancellationToken ct) =>
        Write($"api/podcasts/episodes/{id}/playback",new { positionSeconds=position, played },ct,true);

    // original: die Datei, wie sie auf dem Server liegt. Sonst eine, die überall abspielbar ist.
    public async Task CopyAudio(Track track, Stream destination, CancellationToken ct, bool original = false)
    {
        if (sonic != null) { await sonic.Copy(track, destination, original, ct); return; }
        using var r = await http.GetAsync(AudioPath(track) + "?download=true", HttpCompletionOption.ResponseHeadersRead,ct);
        r.EnsureSuccessStatusCode();
        if (r.Content.Headers.ContentType?.MediaType?.StartsWith("text/") == true || r.Content.Headers.ContentLength == 0)
            throw new InvalidDataException(Lang.T("Die Antwort enthält keine Audiodatei."));
        await r.Content.CopyToAsync(destination,ct);
    }
}
