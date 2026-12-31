using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Fehlermeldung des Servers, schon lesbar formuliert.
public sealed class ApiException(HttpStatusCode status, string message, string? code = null) : Exception(message)
{
    public HttpStatusCode Status => status;
    public string? Code => code;
}

// Zugriff auf alle übrigen Funktionen von Downtify.
// Eine gekoppelte App darf nur einen Teil; Verwaltung braucht zusätzlich eine Web-Sitzung wie im Browser.
public sealed partial class Downtify
{
    public bool SignedIn => !string.IsNullOrEmpty(Current?.Web);
    public bool Admin => SignedIn && Current!.Role == "admin";

    public async Task SignInWeb(string user, string password, CancellationToken ct)
    {
        // Sonst ginge das Passwort an eine Adresse, die es bei Subsonic gar nicht gibt.
        if (IsSubsonic) throw DowntifyOnly();
        using var response = await web.PostAsJsonAsync("api/auth/login", new { username = user, password }, ct);
        await Ensure(response, false, ct);
        var cookie = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(v => Regex.Match(v, "^downtify_session=([^;]+)")).FirstOrDefault(m => m.Success)?.Groups[1].Value
            : null;
        if (string.IsNullOrEmpty(cookie)) throw new ApiException(HttpStatusCode.Unauthorized, Lang.T("Der Server hat keine Sitzung ausgestellt."));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Current = Current! with { Web = cookie, Role = body.Obj("user").Str("role") };
    }

    public void ForgetWeb() { if (Current != null) Current = Current with { Web = null, Role = null }; }

    // Die Web-Sitzung läuft 30 Tage nach der letzten Nutzung ab. Ein Aufruf bei jedem Start hält sie am Leben.
    // Ist sie doch abgelaufen, vergisst Call sie und die App bleibt über ihren Geräteschlüssel angemeldet.
    public async Task KeepWebAlive(CancellationToken ct)
    {
        if (!SignedIn) return;
        try { await Get("api/me", ct); }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or JsonException) { }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, HttpContent? content)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (SignedIn) request.Headers.Add("Cookie", "downtify_session=" + Current!.Web);
        else if (Current != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Current.Token);
        return request;
    }

    private async Task<HttpResponseMessage> Perform(HttpMethod method, string path, HttpContent? content, CancellationToken ct, bool radio = false, string? range = null)
    {
        var session = SignedIn;
        var request = Request(method, path, content);
        // Änderungen am Radio nimmt der Server nur mit diesem Kopf an.
        if (radio) request.Headers.Add("X-Downtify-Radio", "1");
        if (range != null) request.Headers.TryAddWithoutValidation("Range", range);
        var response = await web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        try { await Ensure(response, session, ct); }
        catch { response.Dispose(); throw; }
        return response;
    }

    public MediaRelay OpenRadio() => new((_, ct) => Perform(HttpMethod.Get, "api/v1/radio/stream", null, ct));
    // Musikvideos samt Spulen, ebenfalls über die Weiterleitung auf diesem Rechner.
    public MediaRelay OpenMedia(string path) => new((range, ct) => Perform(HttpMethod.Get, path, null, ct, range: range));

    // Lässt den Server eine Datei bereitlegen (eine Vorschau lädt er dafür erst herunter), ohne sie zu holen.
    public async Task Prepare(string path, CancellationToken ct)
    {
        using var response = await Perform(HttpMethod.Get, path, null, ct, range: "bytes=0-0");
    }

    public async Task<JsonElement> Call(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var radio = path.StartsWith("api/v1/radio", StringComparison.Ordinal);
        using var response = await Perform(method, path, body == null ? null : JsonContent.Create(body, body.GetType(), options: Json), ct, radio);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length == 0) return default;
        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.Clone();
    }

    public Task<JsonElement> Get(string path, CancellationToken ct) => Call(HttpMethod.Get, path, null, ct);
    public Task<JsonElement> Post(string path, object? body, CancellationToken ct) => Call(HttpMethod.Post, path, body, ct);
    public Task<JsonElement> Put(string path, object? body, CancellationToken ct) => Call(HttpMethod.Put, path, body, ct);
    public Task<JsonElement> Patch(string path, object? body, CancellationToken ct) => Call(HttpMethod.Patch, path, body, ct);
    public Task<JsonElement> Delete(string path, CancellationToken ct, object? body = null) => Call(HttpMethod.Delete, path, body, ct);

    public async Task Upload(HttpMethod method, string path, byte[] bytes, string type, CancellationToken ct)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        using var response = await Perform(method, path, content, ct);
    }

    public async Task<byte[]> Bytes(string path, CancellationToken ct)
    {
        using var response = await Perform(HttpMethod.Get, path, null, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    // Das Bild einer beobachteten Playlist: Der Server liefert das gespeicherte selbst oder verweist auf den
    // Dienst, von dem sie stammt. Dorthin geht die Anmeldung nicht mit. Ohne Bild ist beides leer.
    public async Task<(byte[] Bytes, string? Elsewhere)> WatchCover(int id, CancellationToken ct)
    {
        var session = SignedIn;
        using var response = await web.SendAsync(Request(HttpMethod.Get, $"api/monitor/playlists/{id}/cover", null), ct);
        if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            return ([], response.Headers.Location is { IsAbsoluteUri: true, Scheme: "https" } to ? to.AbsoluteUri : null);
        if (response.StatusCode == HttpStatusCode.NotFound) return ([], null);
        await Ensure(response, session, ct);
        return (await response.Content.ReadAsByteArrayAsync(ct), null);
    }

    public async Task SaveTo(string path, Stream destination, CancellationToken ct)
    {
        using var response = await Perform(HttpMethod.Get, path, null, ct);
        await response.Content.CopyToAsync(destination, ct);
    }

    public static string Q(string value) => Uri.EscapeDataString(value);

    // Der Papierkorb gibt höchstens 100 Einträge je Anfrage her. Summary ist die letzte Antwort mit Gesamtzahl und Größe.
    public async Task<(JsonElement Summary, JsonElement[] Items)> Trash(CancellationToken ct)
    {
        var items = new List<JsonElement>();
        JsonElement page;
        JsonElement[] found;
        do
        {
            page = await Get("api/v1/library/trash?limit=100&offset=" + items.Count, ct);
            found = page.Items("items");
            items.AddRange(found);
        } while (found.Length > 0 && items.Count < page.Int("total"));
        return (page, items.DistinctBy(i => i.Str("id")).ToArray());
    }

    // Zurückholen nimmt der Server nur für höchstens 200 Einträge auf einmal an.
    public async Task RestoreTrash(string[] ids, CancellationToken ct)
    {
        foreach (var batch in ids.Chunk(200)) await Post("api/v1/library/trash/restore", new { ids = batch }, ct);
    }

    private async Task Ensure(HttpResponseMessage response, bool session, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        string? detail = null, code = null;
        try
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("detail", out var d))
            {
                if (d.ValueKind == JsonValueKind.String) detail = d.GetString();
                else if (d.ValueKind == JsonValueKind.Object) { code = d.Str("code"); detail = d.Str("message"); }
                else if (d.ValueKind == JsonValueKind.Array) detail = string.Join(", ", d.EnumerateArray().Select(x => x.Str("msg")));
            }
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { }
        var status = response.StatusCode;
        if (status == HttpStatusCode.Unauthorized)
        {
            // Nur die Web-Sitzung ist abgelaufen, die App bleibt angemeldet.
            if (session) { ForgetWeb(); throw new ApiException(status, Lang.T("Die Anmeldung für die Verwaltung ist abgelaufen.")); }
            if (response.RequestMessage?.RequestUri?.AbsolutePath.EndsWith("/api/auth/login") == true)
                throw new ApiException(status, Lang.T("Benutzername oder Passwort ist falsch."));
            throw new HttpRequestException(Lang.T("Abgemeldet"), null, status);
        }
        throw new ApiException(status, Explain(status, code, detail), code);
    }

    private static string Explain(HttpStatusCode status, string? code, string? detail) => code switch
    {
        "trash_not_configured" => Lang.T("Der Papierkorb ist auf dem Server nicht eingerichtet."),
        "admin_required" => Lang.T("Das darf nur ein Administrator."),
        "track_is_playing" => Lang.T("Der Titel wird gerade abgespielt."),
        "trash_confirmation_required" => Lang.T("Auf diesem Server wird über den Papierkorb gelöscht."),
        "preview_busy" => Lang.T("Der Papierkorb ist gerade beschäftigt."),
        "item_not_found" => Lang.T("Ein Titel ist auf dem Server nicht mehr vorhanden."),
        "unsupported_collection" => Lang.T("Titel aus diesem Ordner nimmt der Papierkorb nicht an."),
        "operation_already_pending" => Lang.T("Für diese Titel läuft schon ein Vorgang."),
        "library_task_active" => Lang.T("Gerade läuft eine andere Aufgabe in der Mediathek."),
        "wanted_busy" => Lang.T("Es läuft bereits eine Suche oder ein Download."),
        "confirmation_expired" or "confirmation_invalid" => Lang.T("Die Bestätigung ist abgelaufen. Bitte noch einmal."),
        "file_changed" => Lang.T("Die Datei hat sich inzwischen geändert."),
        "formats_none" => Lang.T("Für diese Formate gibt es nichts umzuwandeln. MP3 ist das Zielformat."),
        "dedupe_rescan" => Lang.T("Bitte zuerst die Gesundheitsprüfung noch einmal starten."),
        "doctor_busy" => Lang.T("Es läuft bereits eine Prüfung."),
        "navidrome_off" or "navidrome_not_configured" => Lang.T("Navidrome ist auf dem Server nicht eingerichtet."),
        _ => status switch
        {
            HttpStatusCode.Forbidden => detail == "This needs an admin" ? Lang.T("Das darf nur ein Administrator.")
                : detail == "This needs a signed-in browser" ? Lang.T("Dafür bitte mit Passwort anmelden.") : Lang.T("Dafür fehlen die Rechte.") ,
            HttpStatusCode.TooManyRequests => Lang.T("Zu viele Versuche. Bitte warte einen Moment."),
            (HttpStatusCode)507 => Lang.T("Dein Speicherkontingent auf dem Server ist voll."),
            _ => string.IsNullOrWhiteSpace(detail ?? code) ? Lang.F("Der Server antwortet mit HTTP {0}.", (int)status) : "Server: " + (detail ?? code)
        }
    };
}
