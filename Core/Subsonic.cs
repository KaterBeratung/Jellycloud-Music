using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Verbindung zu einem Subsonic-Server wie Navidrome. An den Server geht nur ein Prüfwert aus Passwort und
// Zufallszahl; das Passwort selbst wird weder gesendet noch gespeichert. Vorlage für beide Apps ist dieselbe.
public sealed partial class Subsonic : IDisposable
{
    private readonly HttpClient http;
    private readonly Uri root;
    private readonly string user, token, salt;
    // Wartet vor jeder Anfrage mit Zugangsdaten, bis feststeht, dass dort ein Subsonic-Server antwortet.
    private readonly Func<CancellationToken, Task> ready;
    // Nach der Anmeldung heißt eine Absage der Zugangsdaten „abgemeldet“.
    public bool SignedIn { get; set; }

    // transport darf keinen Umleitungen folgen und gehört dem Aufrufer.
    public Subsonic(Uri root, string user, string token, string salt, HttpMessageHandler transport, Func<CancellationToken, Task> ready)
    {
        (this.root, this.user, this.token, this.salt, this.ready) = (root, user, token, salt, ready);
        http = new HttpClient(transport, false) { Timeout = TimeSpan.FromMinutes(5) };
    }

    public static (string Token, string Salt) Credentials(string password)
    {
        var salt = Guid.NewGuid().ToString("N");
        return (Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(password + salt))), salt);
    }

    // Antwortet unter dieser Adresse ein Subsonic-Server? Auch ohne Anmeldung sagt er das in seiner Absage.
    // Netzfehler gehen an den Aufrufer.
    public static async Task<bool> Answers(HttpClient client, Uri root, CancellationToken ct)
    {
        using var response = await client.GetAsync(new Uri(root, "rest/ping.view?f=json&v=1.16.1&c=JellycloudMusic"),
            HttpCompletionOption.ResponseHeadersRead, ct);
        // Eine Antwort auf einen Ping ist winzig; alles Große ist keine.
        if (response.Content.Headers.ContentLength > 1 << 20) return false;
        return Envelope(await response.Content.ReadAsByteArrayAsync(ct)).ValueKind == JsonValueKind.Object;
    }

    // Wie Answers, aber ein Ziel, das nicht antwortet, fällt einfach aus.
    public static async Task<bool> Found(HttpClient client, Uri root, CancellationToken ct)
    {
        try { return await Answers(client, root, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException) { return false; }
    }

    // Prüft ohne Zugangsdaten, ob unter der gemerkten Adresse noch ein Subsonic-Server antwortet.
    public async Task Present(CancellationToken ct)
    {
        if (!await Answers(http, root, ct)) throw new HttpRequestException(Lang.T("Der Server ist nicht erreichbar."));
    }

    private static JsonElement Envelope(byte[] bytes)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            return document.RootElement.Obj("subsonic-response") is { ValueKind: JsonValueKind.Object } answer ? answer.Clone() : default;
        }
        catch (JsonException) { return default; }
    }

    // ---------- Aufrufe ----------

    // Jeder Wert wird vollständig kodiert: „+“ und „&“ in Namen dürfen die Abfrage nicht zerlegen.
    public Uri Address(string method, params IEnumerable<(string Name, string Value)> parameters)
    {
        var all = new[] { ("u", user), ("t", token), ("s", salt), ("v", "1.16.1"), ("c", "JellycloudMusic"), ("f", "json") }.Concat(parameters);
        return new Uri(root, "rest/" + method + "?" + string.Join("&", all.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2))));
    }

    public async Task<HttpResponseMessage> Open(Uri address, string? range, CancellationToken ct)
    {
        await ready(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        if (range != null) request.Headers.TryAddWithoutValidation("Range", range);
        return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private async Task<byte[]> Data(string method, IEnumerable<(string, string)> parameters, CancellationToken ct)
    {
        await ready(ct);
        var address = Address(method, parameters);
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        // Lange Listen passen nicht in eine Adresse, dann gehen die Werte im Rumpf mit.
        if (address.AbsoluteUri.Length > 4000)
        {
            request.Method = HttpMethod.Post;
            request.RequestUri = new Uri(address.GetLeftPart(UriPartial.Path));
            request.Content = new ByteArrayContent(Encoding.ASCII.GetBytes(address.Query[1..]));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        }
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw Refused(response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private Exception Refused(HttpStatusCode status) => status == HttpStatusCode.Unauthorized && SignedIn
        ? new HttpRequestException(Lang.T("Abgemeldet"), null, status)
        : new ApiException(status, Lang.F("Der Server antwortet mit HTTP {0}.", (int)status));

    private static ApiException Unexpected() => new(HttpStatusCode.OK, Lang.T("Unerwartete Antwort des Servers."));

    // Der Inhalt von „subsonic-response“; eine Absage wird zum Fehler.
    private async Task<JsonElement> Call(string method, CancellationToken ct, params IEnumerable<(string, string)> parameters)
    {
        var answer = Envelope(await Data(method, parameters, ct));
        if (answer.ValueKind != JsonValueKind.Object) throw Unexpected();
        if (answer.Str("status") == "ok") return answer;
        var error = answer.Obj("error");
        throw error.Int("code") switch
        {
            40 when SignedIn => new HttpRequestException(Lang.T("Abgemeldet"), null, HttpStatusCode.Unauthorized),
            40 => new ApiException(HttpStatusCode.Unauthorized, Lang.T("Benutzername oder Passwort ist falsch.")),
            41 or 42 => new ApiException(HttpStatusCode.Forbidden, Lang.T("Dieses Konto lässt sich nicht mit Passwort anmelden.")),
            50 => new ApiException(HttpStatusCode.Forbidden, Lang.T("Dafür fehlen die Rechte.")),
            var code => new ApiException(code == 70 ? HttpStatusCode.NotFound : HttpStatusCode.BadRequest, "Server: " + error.Str("message"))
        };
    }

    public Task Ping(CancellationToken ct) => Call("ping", ct);

    // ---------- Mediathek ----------

    private const int Page = 500;

    public async Task<Track[]> Library(CancellationToken ct)
    {
        var songs = new List<JsonElement>();
        // Eine leere Suche liefert bei Navidrome und allen OpenSubsonic-Servern alles.
        while (true)
        {
            var found = (await Call("search3", ct, ("query", ""), ("songCount", $"{Page}"), ("songOffset", $"{songs.Count}"),
                ("artistCount", "0"), ("albumCount", "0"))).Obj("searchResult3").Items("song");
            songs.AddRange(found);
            if (found.Length < Page) break;
        }
        if (songs.Count == 0) songs = await SongsByAlbum(ct);
        return songs.Select(Song).OfType<Track>().DistinctBy(t => t.Id).ToArray();
    }

    // Ältere Server antworten auf eine leere Suche mit nichts; dort geht es Album für Album.
    private async Task<List<JsonElement>> SongsByAlbum(CancellationToken ct)
    {
        var albums = new List<string>();
        while (true)
        {
            var found = (await Call("getAlbumList2", ct, ("type", "alphabeticalByName"), ("size", $"{Page}"), ("offset", $"{albums.Count}")))
                .Obj("albumList2").Items("album");
            albums.AddRange(found.Select(a => a.Str("id")));
            if (found.Length < Page) break;
        }
        var songs = await InParallel(albums, async id => (await Call("getAlbum", ct, ("id", id))).Obj("album").Items("song"), ct);
        return songs.SelectMany(s => s).ToList();
    }

    // Höchstens sechs Anfragen zugleich, die Ergebnisse in der Reihenfolge der Eingabe.
    private static async Task<T[]> InParallel<T>(IEnumerable<string> items, Func<string, Task<T>> work, CancellationToken ct)
    {
        using var slots = new SemaphoreSlim(6);
        var failed = false;
        var tasks = items.Select(async item =>
        {
            await slots.WaitAsync(ct);
            try
            {
                // Nach dem ersten Fehler wird nichts Neues mehr gefragt.
                if (failed) throw new OperationCanceledException();
                return await work(item);
            }
            catch { failed = true; throw; }
            finally { slots.Release(); }
        }).ToArray();
        try { return await Task.WhenAll(tasks); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Gemeldet wird die Ursache, nicht das Abbrechen der übrigen.
            foreach (var task in tasks)
                if (task.Exception?.InnerException is { } cause and not OperationCanceledException) throw cause;
            throw;
        }
    }

    // Formate, die der Server umwandeln soll.
    private static readonly HashSet<string> Foreign = ["ogg", "oga", "opus", "wma", "ape", "wv", "mpc", "dsf", "dff"];

    [GeneratedRegex(@"\.\d+")]
    private static partial Regex Fraction();

    public static Track? Song(JsonElement song)
    {
        var id = song.Str("id");
        if (id.Length == 0 || song.Bool("isDir")) return null;
        string? Names(string key) => string.Join(", ", song.Items(key).Select(a => a.Str("name")).Where(n => n.Length > 0)) is { Length: > 0 } all ? all : null;
        string? Text(string key) => song.Str(key) is { Length: > 0 } value ? value : null;
        double? Positive(string key) => song.Num(key) is > 0 and var value ? value : null;
        var title = song.Str("title").Trim();
        var codec = Text("suffix")?.ToLowerInvariant();
        var cover = Text("coverArt");
        var year = song.Int("year");
        return new Track(id, title.Length == 0 ? Lang.T("Ohne Titel") : title, Names("artists") ?? song.Str("artist"), song.Str("album"),
            song.Num("duration") is var length && double.IsFinite(length) ? Math.Clamp(length, 0, 864000) : 0,
            HasCover: cover != null, Codec: codec, AlbumId: Text("albumId"), AlbumArtist: Names("albumArtists") ?? Text("displayAlbumArtist"),
            TrackNumber: song.Int("track") is > 0 and var number ? number : null,
            // Server schreiben die Zeit mit oder ohne Bruchteile einer Sekunde, manche genauer, als .NET sie liest.
            Added: DateTimeOffset.TryParse(Fraction().Replace(song.Str("created"), ""), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var created) ? created.ToUnixTimeSeconds() : null)
        {
            CoverId = cover,
            Disc = song.Int("discNumber") is > 0 and var disc ? disc : null,
            ReleaseDate = year > 0 ? $"{year}" : null,
            Genre = Text("genre"),
            Bitrate = Positive("bitRate") * 1000,
            SampleRate = Positive("samplingRate"),
            Size = Positive("size"),
            NeedsConversion = codec != null && Foreign.Contains(codec)
        };
    }

    // ---------- Zuletzt gehört ----------

    private static DateTime? PlayedAt(JsonElement item) => DateTimeOffset.TryParse(Fraction().Replace(item.Str("played"), ""),
        CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.UtcDateTime : null;

    // Die zuletzt gehörten Titel, die neuesten zuerst. null: Der Server nennt zu keinem Titel, wann er lief.
    // known: die schon gelesenen Alben; sie werden erst neu geholt, wenn darin wieder etwas lief.
    public async Task<RecentSong[]?> Recent(IDictionary<string, (string Stamp, RecentSong[] Songs)> known, CancellationToken ct)
    {
        var albums = (await Call("getAlbumList2", ct, ("type", "recent"), ("size", $"{Listened.Limit}")))
            .Obj("albumList2").Items("album");
        static string Stamp(JsonElement album) => album.Str("played") + "|" + album.Int("playCount");
        var songs = new List<RecentSong>();
        for (var next = 0; next < albums.Length;)
        {
            // Genug, wenn schon 60 verschiedene Lieder neuer sind als alles, was im nächsten Album liegen kann.
            if (PlayedAt(albums[next]) is { } edge
                && songs.Where(s => s.At >= edge).Select(SharedRecent.Key).Distinct().Count() >= Listened.Limit) break;
            var batch = albums.Skip(next).Take(6).ToDictionary(a => a.Str("id"), Stamp);
            next += 6;
            var found = await InParallel(batch.Keys, async id =>
            {
                if (known.TryGetValue(id, out var kept) && kept.Stamp == batch[id]) return (Id: id, kept.Songs);
                var rows = (await Call("getAlbum", ct, ("id", id))).Obj("album").Items("song");
                return (Id: id, Songs: rows.Select(row => PlayedAt(row) is { } at && Song(row) is { } t
                    ? new RecentSong(t.Id, t.Title, t.Artist, t.Album, at) : null).OfType<RecentSong>().ToArray());
            }, ct);
            foreach (var (id, heard) in found)
            {
                known[id] = (batch[id], heard);
                songs.AddRange(heard);
            }
        }
        return songs.Count == 0 ? null : SharedRecent.Newest(songs);
    }

    // ---------- Favoriten ----------

    // Die zuletzt gemerkten zuerst, wie die App neue Favoriten auch selbst einreiht.
    public async Task<string[]> Favorites(CancellationToken ct) =>
        (await Call("getStarred2", ct)).Obj("starred2").Items("song")
            .OrderByDescending(s => s.Str("starred"), StringComparer.Ordinal)
            .Select(s => s.Str("id")).Where(id => id.Length > 0).ToArray();

    public Task Like(string id, bool liked, CancellationToken ct) => Call(liked ? "star" : "unstar", ct, ("id", id));

    // ---------- Playlists ----------

    public async Task<Playlist[]> Playlists(CancellationToken ct)
    {
        var lists = (await Call("getPlaylists", ct)).Obj("playlists").Items("playlist");
        var songs = await InParallel(lists.Select(l => l.Str("id")),
            async id => (await Call("getPlaylist", ct, ("id", id))).Obj("playlist").Items("entry")
                .Select(e => e.Str("id")).Where(x => x.Length > 0).ToArray(), ct);
        // Die App erkennt Playlists am Namen; Subsonic erlaubt denselben mehrmals.
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return lists.Zip(songs, (list, ids) =>
        {
            var title = list.Str("name");
            var name = title;
            for (var number = 2; !taken.Add(name); number++) name = $"{title} ({number})";
            var owner = list.Str("owner") is { Length: > 0 } by ? by : null;
            var mine = owner == null || owner.Equals(user, StringComparison.OrdinalIgnoreCase);
            return new Playlist(name, ids, !list.Bool("readonly"), mine, false, owner, false)
            {
                RemoteId = list.Str("id"), DisplayName = name != title ? title : null
            };
        }).ToArray();
    }

    // Gibt die Kennung der neuen Playlist zurück.
    public async Task<string> Create(string name, CancellationToken ct)
    {
        if ((await Call("createPlaylist", ct, ("name", name))).Obj("playlist").Str("id") is { Length: > 0 } made) return made;
        // Ältere Server antworten ohne Playlist; dann steht sie in der Liste.
        var found = (await Call("getPlaylists", ct)).Obj("playlists").Items("playlist").LastOrDefault(l => l.Str("name") == name);
        return found.Str("id") is { Length: > 0 } id ? id : throw Unexpected();
    }

    public async Task Add(string playlist, string[] ids, CancellationToken ct)
    {
        if (ids.Length > 0) await Call("updatePlaylist", ct, ids.Select(id => ("songIdToAdd", id)).Prepend(("playlistId", playlist)));
    }

    // Occurrence zählt, das wievielte Vorkommen des Titels gemeint ist, ab 0.
    public async Task Remove(string playlist, (string Id, int Occurrence)[] entries, CancellationToken ct)
    {
        var songs = (await Call("getPlaylist", ct, ("id", playlist))).Obj("playlist").Items("entry");
        var seen = new Dictionary<string, int>();
        var indexes = new List<int>();
        for (var i = 0; i < songs.Length; i++)
        {
            var id = songs[i].Str("id");
            var number = seen.GetValueOrDefault(id);
            seen[id] = number + 1;
            if (entries.Contains((id, number))) indexes.Add(i);
        }
        if (indexes.Count > 0)
            await Call("updatePlaylist", ct, indexes.Select(i => ("songIndexToRemove", $"{i}")).Prepend(("playlistId", playlist)));
    }

    // Setzt den Inhalt neu. createPlaylist mit Kennung ersetzt ihn; ohne Titel tut das nicht jeder Server.
    public async Task Order(string playlist, string[] ids, CancellationToken ct)
    {
        if (ids.Length > 0)
        {
            await Call("createPlaylist", ct, ids.Select(id => ("songId", id)).Prepend(("playlistId", playlist)));
            return;
        }
        var count = (await Call("getPlaylist", ct, ("id", playlist))).Obj("playlist").Items("entry").Length;
        if (count > 0)
            await Call("updatePlaylist", ct, Enumerable.Range(0, count).Select(i => ("songIndexToRemove", $"{i}")).Prepend(("playlistId", playlist)));
    }

    public Task Rename(string playlist, string name, CancellationToken ct) =>
        Call("updatePlaylist", ct, ("playlistId", playlist), ("name", name));

    public Task Delete(string playlist, CancellationToken ct) => Call("deletePlaylist", ct, ("id", playlist));

    // ---------- Liedtext, Bilder, Ton ----------

    public async Task<Lyrics> Text(string id, CancellationToken ct)
    {
        // Erst die neuere Abfrage mit Zeitmarken; ältere Server kennen nur die Suche nach Künstler und Titel.
        try
        {
            var all = (await Call("getLyricsBySongId", ct, ("id", id))).Obj("lyricsList").Items("structuredLyrics");
            if (all.Length == 0) return new(null, null);
            var chosen = all.FirstOrDefault(l => l.Bool("synced")) is { ValueKind: JsonValueKind.Object } timed ? timed : all[0];
            var lines = chosen.Items("line");
            if (!chosen.Bool("synced")) return new(string.Join("\n", lines.Select(l => l.Str("value"))), null);
            var offset = chosen.Num("offset");
            return new(null, string.Join("\n", lines.Select(line =>
            {
                // Ein positiver Versatz heißt: Der Text kommt früher.
                var at = TimeSpan.FromMilliseconds(Math.Max(0, line.Num("start") - offset));
                return string.Create(CultureInfo.InvariantCulture, $"[{(int)at.TotalMinutes:00}:{at.Seconds:00}.{at.Milliseconds / 10:00}]") + line.Str("value");
            })));
        }
        catch (ApiException) { }
        var song = (await Call("getSong", ct, ("id", id))).Obj("song");
        var found = await Call("getLyrics", ct, ("artist", song.Str("artist")), ("title", song.Str("title")));
        return new(found.Obj("lyrics").Str("value") is { Length: > 0 } plain ? plain : null, null);
    }

    public async Task<byte[]> Cover(string id, int size, CancellationToken ct)
    {
        var data = await Data("getCoverArt", [("id", id), ("size", $"{size}")], ct);
        // Eine Absage kommt mit Status 200 als Text statt als Bild.
        return data.Length > 0 && data[0] is not ((byte)'{' or (byte)'<') ? data : throw Unexpected();
    }

    // Die Datei, wie sie ist; was umgewandelt werden muss, als MP3.
    public Uri StreamAddress(Track track) => Address("stream", track.NeedsConversion
        ? [("id", track.Id), ("format", "mp3"), ("maxBitRate", $"{Math.Clamp((track.Bitrate ?? 320000) / 1000, 192, 320):0}")]
        : [("id", track.Id), ("format", "raw")]);

    // Sparsam: höchstens 256 kbit/s, als MP3 wie jede andere Umwandlung hier.
    public Uri CompactAddress(Track track) => Address("stream", ("id", track.Id), ("format", "mp3"), ("maxBitRate", "256"));

    // original: die unveränderte Datei, sonst eine, die überall abspielbar ist.
    public async Task Copy(Track track, Stream destination, bool original, CancellationToken ct)
    {
        using var response = await Open(original || !track.NeedsConversion ? Address("download", ("id", track.Id)) : StreamAddress(track), null, ct);
        if (!response.IsSuccessStatusCode) throw Refused(response.StatusCode);
        var type = response.Content.Headers.ContentType?.MediaType ?? "";
        if (type.StartsWith("text/") || type.Contains("json") || type.Contains("xml") || response.Content.Headers.ContentLength == 0)
            throw new InvalidDataException(Lang.T("Die Antwort enthält keine Audiodatei."));
        await response.Content.CopyToAsync(destination, ct);
    }

    // ---------- Melden und Messen ----------

    public Task Scrobble(string id, DateTime at, CancellationToken ct) => Call("scrobble", ct, ("id", id),
        ("time", $"{new DateTimeOffset(at.ToUniversalTime()).ToUnixTimeMilliseconds()}"), ("submission", "true"));

    // Die ReplayGain-Werte des Titels als Messung, wie Downtify sie liefert. Kurze Frist: Darauf soll kein Titel warten.
    public async Task<Loudness?> Measured(string id, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        var gain = (await Call("getSong", limit.Token, ("id", id))).Obj("song").Obj("replayGain");
        if (gain.Obj("trackGain").ValueKind != JsonValueKind.Number) return null;
        var peak = gain.Num("trackPeak");
        // ReplayGain bezieht sich auf -18 LUFS.
        var measured = new Loudness(-18 - gain.Num("trackGain"), peak > 0 ? 20 * Math.Log10(peak) : 0);
        return measured.Plausible ? measured : null;
    }

    public void Dispose() => http.Dispose();
}
