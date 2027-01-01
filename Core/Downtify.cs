using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace JellycloudMusic.Core;

public sealed record Track(string Id, string Title, string Artist, string Album, double Duration,
    bool HasCover = false, string? LocalPath = null, string? Codec = null, string? AlbumId = null, string? AlbumArtist = null,
    int? TrackNumber = null, double? Added = null)
{
    public string? ReleaseDate { get; init; }
    public string? Genre { get; init; }
    public double? Bitrate { get; init; }
    public double? SampleRate { get; init; }
    public double? Size { get; init; }
    // Nur bei Subsonic: unter welcher Kennung das Cover liegt, auf welcher Scheibe der Titel ist und
    // ob der Server ihn umwandeln soll.
    public string? CoverId { get; init; }
    public int? Disc { get; init; }
    public bool NeedsConversion { get; init; }
    // Pfad auf dem Server, für Speichern, Löschen und die Werkzeuge.
    public string? File { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public Episode? Podcast { get; init; }
    // Gesetzt bei Titeln aus dem Katalog, die nur gestreamt werden.
    [System.Text.Json.Serialization.JsonIgnore] public CatalogEntry? Stream { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string? CoverUrl { get; init; }
    // Gesetzt bei Titeln, die nur als Musikvideo laufen, etwa der Vorschau eines Suchtreffers.
    [System.Text.Json.Serialization.JsonIgnore] public MusicVideo? Video { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool InLibrary => Podcast == null && Stream == null && Video == null;
    // Von der smarten Wiedergabe dazugegeben; so trägt er in Warteschlange und Player ein Funkeln.
    [System.Text.Json.Serialization.JsonIgnore] public bool Suggested { get; init; }
    // Von „Endlos weiterspielen“ hinten angehängt.
    [System.Text.Json.Serialization.JsonIgnore] public bool Auto { get; init; }
    public string Credit => string.IsNullOrWhiteSpace(AlbumArtist) ? Artist : AlbumArtist;
    public string Key => string.IsNullOrWhiteSpace(AlbumId) ? Credit + "\n" + Album : AlbumId;
    public override string ToString() => string.IsNullOrEmpty(Artist) ? Title : $"{Title} – {Artist}";
    public string Time => Clock(Duration);
    public string Format => Codec?.ToUpperInvariant() ?? "";
    // Was das Schild am Titel zeigt, stellt man unter „Anzeige“ ein.
    public static bool ShowFormat { get; set; } = true;
    public static bool ShowBitrate { get; set; } = true;
    // Format und Bitrate der Datei, etwa „MP3 · 320 kbit/s“; leer bei allem, was nicht in der Mediathek liegt.
    [System.Text.Json.Serialization.JsonIgnore]
    public string Quality => !InLibrary ? "" : string.Join(" · ", new[] { ShowFormat ? Format : "", ShowBitrate && Bitrate is > 0 ? $"{Bitrate.Value / 1000:0} kbit/s" : "" }.Where(x => x.Length > 0));
    [System.Text.Json.Serialization.JsonIgnore] public bool HasQuality => Quality.Length > 0;
    // Erscheinungsdatum so genau, wie der Server es kennt: Tag, Monat oder nur das Jahr.
    [System.Text.Json.Serialization.JsonIgnore]
    public string Released => ReleaseDate?.Split('T')[0].Split('-') is { Length: > 0 } part && part[0].Length == 4
        ? part.Length == 3 ? $"{part[2]}.{part[1]}.{part[0]}" : part.Length == 2 ? $"{part[1]}.{part[0]}" : part[0] : "";
    [System.Text.Json.Serialization.JsonIgnore] public string Year => Released.Length >= 4 ? Released[^4..] : "";
    public static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        // Ab einem Tag zählen die Stunden weiter; das Format „h“ finge wieder bei null an.
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : time.ToString(@"m\:ss");
    }
}

// Salt gesetzt heißt Subsonic: Token ist dann der Prüfwert aus Passwort und dieser Zufallszahl.
public sealed record Session(string Address, string ServerId, string User, string Token, string? Web = null, string? Role = null,
    string? Salt = null);

// Was der Server kann; davon hängt ab, welche Bedienelemente es gibt.
public sealed record ServerFeatures(bool Editing, bool Podcasts, bool Lyrics, bool LibraryOnly, bool SignedUrls);

public sealed partial class Downtify : IDisposable
{
    private readonly HttpClient http;
    // Für Anfragen mit Web-Sitzung: ohne voreingestellte Anmeldung.
    private readonly HttpClient web;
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
    // Gesetzt bei einem Subsonic-Server. Alles, was nur Downtify kann, wird dann abgewiesen, ohne etwas zu senden.
    private Subsonic? sonic;
    private readonly HttpMessageHandler inner;
    public bool IsSubsonic => sonic != null;
    private static ApiException DowntifyOnly() => new(HttpStatusCode.NotImplemented, Lang.T("Das geht nur mit Downtify."));
    private static readonly ServerFeatures SubsonicFeatures = new(Editing: true, Podcasts: false, Lyrics: true,
        LibraryOnly: true, SignedUrls: true);

    // Nur in Tests: statt des Netzes.
    private readonly HttpMessageHandler? stand;

    public Downtify(string address, HttpMessageHandler? handler = null)
    {
        var uri = BaseOf(address);
        stand = handler;
        inner = handler ?? Plain();
        var transport = new Gate(inner, this);
        http = new HttpClient(transport) { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(75) };
        web = new HttpClient(transport, false) { BaseAddress = uri, Timeout = TimeSpan.FromMinutes(5) };
    }

    private static Uri BaseOf(string address) =>
        Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) && uri.Host.Length > 0
            ? uri : throw new InvalidDataException(Lang.T("Gib eine vollständige Serveradresse mit https:// oder http:// ein."));

    // Keine Umleitungen: Sonst ginge die Anmeldung dorthin mit.
    private static HttpClientHandler Plain() =>
        new() { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All };

    private static string Redirected(string host) =>
        Lang.F("Die Adresse leitet auf {0} weiter. Dort antwortet weder Downtify noch Subsonic, oder eine zusätzliche Anmeldung davor sperrt die App aus.", host);

    // Nur beim Anmelden, ohne Token und Passwort: Antwortet die eingetippte Adresse, aber nicht als Downtify, etwa weil
    // die Domain auf eine Subdomain weiterleitet, wird dort gesucht, wohin sie führt. Gibt die Serveradresse zurück.
    public static async Task<string> LocateAsync(string address, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        const string info = "api/server/info";
        var typed = BaseOf(address);
        using var client = new HttpClient(handler ?? Plain(), handler == null) { Timeout = TimeSpan.FromSeconds(75) };

        async Task<(Uri? Next, bool Found)> Ask(Uri url)
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            var next = (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } to ? new Uri(url, to) : null;
            var found = false;
            if (response.IsSuccessStatusCode && url.AbsolutePath.EndsWith("/" + info, StringComparison.Ordinal))
                try { found = (await response.Content.ReadFromJsonAsync<Info>(Json, ct))?.Product == "Downtify"; }
                catch (Exception ex) when (ex is JsonException or NotSupportedException) { }
            return (next, found);
        }
        // Ein Ziel, das nicht antwortet, fällt einfach aus.
        async Task<(Uri? Next, bool Found)> Try(Uri url)
        {
            try { return await Ask(url); }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException) { return default; }
        }
        // Wohin die Umleitungen führen. Von https geht es nie auf http: Ein solches Ziel wird nur genannt.
        async Task<Uri> Follow(Uri url)
        {
            for (var hop = 0; hop < 10; hop++)
            {
                if ((await Try(url)).Next is not { Scheme: "http" or "https" } next) break;
                var down = url.Scheme == "https" && next.Scheme == "http";
                url = next;
                if (down) break;
            }
            return url;
        }

        // Ein Netzfehler hier ist der der Anmeldung; gesucht wird dann nicht.
        var first = await Ask(new Uri(typed, info));
        if (first.Found) return typed.AbsoluteUri;
        Uri[] ends = [await Follow(new Uri(typed, info)), await Follow(typed)];
        var tried = new List<string> { typed.AbsoluteUri };
        foreach (var end in ends)
        {
            if (typed.Scheme == "https" && end.Scheme != "https") continue;
            var root = end.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped) + "/";
            var path = end.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
            var folder = path.EndsWith("/" + info, StringComparison.Ordinal) ? path[..^info.Length] : path.TrimEnd('/') + "/";
            foreach (var candidate in new[] { folder, root })
            {
                if (tried.Contains(candidate)) continue;
                tried.Add(candidate);
                if ((await Try(new Uri(new Uri(candidate), info))).Found) return candidate;
            }
        }
        // Kein Downtify: vielleicht ein Subsonic-Server wie Navidrome. Gefragt wird ohne Zugangsdaten.
        foreach (var candidate in tried)
            if (await Subsonic.Found(client, new Uri(candidate), ct)) return candidate;
        // Nur eine Umleitung bekommt die eigene Meldung; alles andere meldet die Anmeldung wie bisher.
        var away = first.Next != null ? ends[0] : ends[1].Host != typed.Host ? ends[1] : null;
        return away == null ? typed.AbsoluteUri : throw new InvalidDataException(Redirected(away.Host));
    }

    // Falsch nur nach Resume, solange der Server noch nicht geantwortet hat.
    public bool Verified { get; private set; } = true;
    // Unter derselben Adresse antwortet ein anderer Server: Dort gilt die gespeicherte Anmeldung nicht.
    public bool ServerChanged { get; private set; }
    public ServerFeatures Features => new(CanEdit, HasPodcasts, HasLyrics, LibraryOnly, CanSign);
    public TimeSpan VerifyLimit { get; init; } = TimeSpan.FromSeconds(10);
    private readonly object checking = new();
    private Task? check;
    private DateTime checkEnded;

    // Öffnet eine gespeicherte Anmeldung, ohne auf den Server zu warten. Bis seine Kennung geprüft ist,
    // geht keine Anfrage mit Geräteschlüssel oder Passwort hinaus.
    public void Resume(Session saved, ServerFeatures features)
    {
        if (saved.Address != http.BaseAddress!.AbsoluteUri)
            throw new InvalidDataException(Lang.T("Der Server hat sich geändert. Bitte neu anmelden."));
        if (saved.Salt != null) Use(saved);
        else
        {
            Current = saved;
            Adopt(features);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", saved.Token);
        }
        Verified = false;
    }

    private Subsonic Use(Session session)
    {
        Current = session;
        Adopt(SubsonicFeatures);
        return sonic = new Subsonic(http.BaseAddress!, session.User, session.Token, session.Salt!, inner, ct => VerifyAsync(ct))
        { SignedIn = true };
    }

    // Viele Anfragen zugleich prüfen gemeinsam, und kurz nach einem Fehlschlag gilt dessen Ergebnis weiter.
    public Task VerifyAsync(CancellationToken ct, bool now = false)
    {
        lock (checking)
        {
            if (Verified) return Task.CompletedTask;
            if (check == null || !ServerChanged && check.IsCompleted && (now || DateTime.UtcNow - checkEnded > TimeSpan.FromSeconds(5)))
                check = Task.Run(Check);
            return check.WaitAsync(ct);
        }
    }

    private async Task Check()
    {
        using var limit = new CancellationTokenSource(VerifyLimit);
        try
        {
            if (sonic != null) { await sonic.Present(limit.Token); Verified = true; return; }
            // Über den Client ohne voreingestellte Anmeldung.
            using var response = await web.GetAsync("api/server/info", limit.Token);
            response.EnsureSuccessStatusCode();
            var info = Supported(await response.Content.ReadFromJsonAsync<Info>(Json, limit.Token));
            if (info.ServerId != Current!.ServerId)
            {
                ServerChanged = true;
                throw new InvalidDataException(Lang.T("Der Server hat sich geändert. Bitte neu anmelden."));
            }
            Adopt(FeaturesOf(info));
            Verified = true;
        }
        catch (OperationCanceledException ex) { throw new HttpRequestException(Lang.T("Der Server antwortet nicht."), ex); }
        // Diese Abfrage trägt keine Anmeldung: Ein 401 darauf, etwa von einem WLAN-Portal, lehnt sie nicht ab.
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        { throw new HttpRequestException(Lang.T("Der Server ist nicht erreichbar."), ex); }
        finally { checkEnded = DateTime.UtcNow; }
    }

    private static Info Supported(Info? info) =>
        info is { Product: "Downtify", ApiVersion: 1 } && !string.IsNullOrWhiteSpace(info.ServerId) ? info
            : throw new InvalidDataException(Lang.T("Dieser Server unterstützt die Downtify-API v1 nicht."));

    private static ServerFeatures FeaturesOf(Info info) => new(info.Capabilities?.PlaylistEditing == true,
        info.Capabilities?.Podcasts == true, info.Capabilities?.Lyrics != false, info.LibraryOnly,
        info.Capabilities?.SignedUrls == true);

    private void Adopt(ServerFeatures features) =>
        (CanEdit, HasPodcasts, HasLyrics, LibraryOnly, CanSign) = features;

    private sealed class Gate(HttpMessageHandler transport, Downtify owner) : DelegatingHandler(transport)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (owner.IsSubsonic) throw DowntifyOnly();
            var open = request.Method == HttpMethod.Get && request.Headers.Authorization == null && !request.Headers.Contains("Cookie")
                && request.RequestUri!.AbsolutePath.EndsWith("/api/server/info", StringComparison.Ordinal);
            if (!open) await owner.VerifyAsync(ct).ConfigureAwait(false);
            return await base.SendAsync(request, ct).ConfigureAwait(false);
        }
    }

    private async Task<T> Send<T>(string path, CancellationToken ct, object? body = null, bool signingIn = false)
    {
        using var res = body is null ? await http.GetAsync(path, ct)
            : await http.PostAsJsonAsync(path, body, Json, ct);
        // server/info kann offen sein und die Anmeldung dahinter trotzdem woandershin führen.
        if (signingIn && (int)res.StatusCode is >= 300 and < 400 && res.Headers.Location is { } to)
            throw new InvalidDataException(Redirected(new Uri(http.BaseAddress!, to).Host));
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new JsonException();
    }

    public async Task<Session> ConnectAsync(string user, string password, string? code,
        Session? saved, CancellationToken ct)
    {
        if (saved?.Salt != null) return await Rejoin(saved, ct);
        Info info;
        try { info = Supported(await Send<Info>("api/server/info", ct)); }
        // Der Server antwortet, nur nicht als Downtify: vielleicht ist es Subsonic.
        catch (Exception ex) when (saved == null
            && ex is HttpRequestException { StatusCode: not null } or JsonException or NotSupportedException or InvalidDataException)
        {
            if (!await Subsonic.Found(web, http.BaseAddress!, ct)) throw;
            return await SignInSubsonic(user, password, code, ct);
        }
        Adopt(FeaturesOf(info));
        string address = http.BaseAddress!.AbsoluteUri;
        if (saved != null)
        {
            if (saved.ServerId != info.ServerId || saved.Address != address)
                throw new InvalidDataException(Lang.T("Der Server hat sich geändert. Bitte neu anmelden."));
            Current = saved;
        }
        else
        {
            if (code is null && info.Capabilities?.PasswordSignIn != true)
                throw new InvalidDataException(Lang.T("Dieser Server erwartet einen Kopplungscode. Wähle „Code“."));
            var deviceName = DeviceName;
            var login = code is null
                ? await Send<Login>("api/auth/token", ct,
                    new { username = user, password, deviceName, platform = "windows" }, signingIn: true)
                : await Send<Login>("api/auth/pair", ct, new { code, deviceName, platform = "windows" }, signingIn: true);
            if (string.IsNullOrWhiteSpace(login.Token)) throw new JsonException();
            Current = new(address, info.ServerId, login.User?.Username ?? user, login.Token);
            // Mit Passwort zusätzlich wie im Browser anmelden, für die Verwaltungsfunktionen.
            if (code is null)
                try { await SignInWeb(user, password, ct); }
                catch (Exception ex) when (ex is ApiException or HttpRequestException) { }
        }
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Current.Token);
        return Current;
    }

    private async Task<Session> SignInSubsonic(string user, string password, string? code, CancellationToken ct)
    {
        if (code != null) throw new InvalidDataException(Lang.T("Kopplungscodes gibt es nur bei Downtify."));
        var address = http.BaseAddress!.AbsoluteUri;
        var (token, salt) = Subsonic.Credentials(password);
        var client = Use(new(address, "subsonic|" + address, user, token, Salt: salt));
        // Erst nach dieser Antwort gilt eine Absage als „abgemeldet“.
        client.SignedIn = false;
        await client.Ping(ct);
        client.SignedIn = true;
        return Current!;
    }

    private async Task<Session> Rejoin(Session saved, CancellationToken ct)
    {
        var address = http.BaseAddress!.AbsoluteUri;
        if (saved.Address != address || saved.ServerId != "subsonic|" + address)
            throw new InvalidDataException(Lang.T("Der Server hat sich geändert. Bitte neu anmelden."));
        var client = Use(saved);
        // Die Zugangsdaten gehen erst hinaus, wenn dort wieder ein Subsonic-Server antwortet.
        Verified = false;
        await client.Ping(ct);
        return saved;
    }

    public async Task<Track[]> LibraryAsync(bool refresh, CancellationToken ct)
    {
        if (sonic != null) return await sonic.Library(ct);
        var data = await Send<Library>("api/v1/library?since=0" + (refresh ? "&refresh=true" : ""), ct);
        return (data.Tracks ?? throw new JsonException()).Where(t => !string.IsNullOrEmpty(t.Id))
            .Select(t => t with {
                LocalPath = null, Title = string.IsNullOrWhiteSpace(t.Title) ? Lang.T("Ohne Titel") : t.Title,
                Artist = t.Artist ?? "", Album = t.Album ?? "",
                Duration = double.IsFinite(t.Duration) ? Math.Clamp(t.Duration, 0, 864000) : 0
            }).ToArray();
    }

    private static string Route(Track t, string resource)
    {
        if (t.Id is "." or "..") throw new InvalidDataException(Lang.T("Ungültige Titelkennung."));
        return "api/v1/tracks/" + Uri.EscapeDataString(t.Id) + "/" + resource;
    }

    public async Task<Uri> StreamAsync(Track track, CancellationToken ct)
    {
        if (sonic != null)
        {
            // Der Player holt die Adresse selbst, deshalb steht die Prüfung vorher.
            await VerifyAsync(ct);
            return sonic.StreamAddress(track);
        }
        return await Sign(new { path = "/" + AudioPath(track) }, "/" + AudioPath(track), ct);
    }

    private async Task<Uri> Sign(object item, string path, CancellationToken ct)
    {
        var result = await Send<Signed>("api/v1/sign", ct, new { items = new[] { item }, ttl = 14400 });
        var url = result.Urls?.FirstOrDefault();
        if (url == null || !url.StartsWith(path + "?", StringComparison.Ordinal)) throw new JsonException();
        return new Uri(http.BaseAddress!, url[1..]);
    }

    // Sparsam: derselbe Titel als AAC mit 256 kbit/s, wie der Server ihn auch für andere Geräte umwandelt.
    private const string Compact = "?format=aac&bitrate=256";

    // null: Dieser Server wandelt nicht um. Gefragt wird nach dem ersten Byte; dabei legt er die Fassung schon an.
    public async Task<Uri?> CompactAsync(Track track, CancellationToken ct)
    {
        if (sonic != null)
        {
            await VerifyAsync(ct);
            return sonic.CompactAddress(track);
        }
        var path = "/" + AudioPath(track);
        var url = await Sign(new { path, @params = new { format = "aac", bitrate = "256" } }, path, ct);
        using var probe = await OpenStream(url, "bytes=0-0", ct);
        return probe.IsSuccessStatusCode ? url : null;
    }

    // Dieselbe Adresse, die der Player selbst holen würde, samt Ausschnitt; die Antwort geht unverändert zurück.
    public async Task<HttpResponseMessage> OpenStream(Uri url, string? range, CancellationToken ct)
    {
        if (sonic != null) return await sonic.Open(url, range, ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (range != null) request.Headers.TryAddWithoutValidation("Range", range);
        return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    // Missing: Der Server kennt den Titel, hat ihn aber noch nie gemessen. Ältere Server antworten 404.
    public async Task<(Loudness? Measured, bool Missing)> TrackLoudness(Track t, CancellationToken ct)
    {
        if (sonic != null) return (await sonic.Measured(t.Id, ct), false);
        try
        {
            var row = await Get(Route(t, "loudness"), ct);
            return (Loudness.From(row), row.Str("state") == "unanalysed");
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound) { return (null, false); }
    }

    // Die Messung der ganzen Mediathek anstoßen; nur mit Web-Anmeldung als Administrator.
    public async Task StartLoudnessScan(CancellationToken ct)
    {
        if (LoudnessBook.Idle(await Get("api/library/loudness/status", ct))) await Post("api/library/loudness/start", null, ct);
    }

    public Task<byte[]> CoverAsync(Track t, CancellationToken ct, int size = 300) =>
        sonic != null ? sonic.Cover(t.CoverId ?? t.Id, size, ct) : http.GetByteArrayAsync(Route(t, "cover") + "?size=" + size, ct);

    public async Task<(byte[] Bytes, string Type)> AudioAsync(Track t, CancellationToken ct, bool compact = false)
    {
        using var response = await http.GetAsync(AudioPath(t) + (compact ? Compact : ""), HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        const int limit = 96 * 1024 * 1024;
        if (response.Content.Headers.ContentLength is not (>= 1 and <= limit))
            throw new InvalidDataException(Lang.T("Für große Dateien muss der Server signierte URLs unterstützen."));
        await response.Content.LoadIntoBufferAsync(limit, ct);
        return (await response.Content.ReadAsByteArrayAsync(ct),
            response.Content.Headers.ContentType?.MediaType ?? "audio/mpeg");
    }
    public void Dispose() { sonic?.Dispose(); web.Dispose(); http.Dispose(); }
}
