using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Queue ist die Warteschlange, mit der ein anderes Gerät hier weiterhören kann.
public sealed record NowState(string State, Track? Track, double Position, double Volume)
{
    public Track[] Queue { get; init; } = [];
    public int Index { get; init; } = -1;
}

// Entscheidet, wann eine Meldung fällig ist. Der Server vergisst ein Gerät nach 90 Sekunden ohne Meldung,
// deshalb meldet sich auch ein pausiertes noch, höchstens 30 Minuten lang.
public sealed class ActivityPace
{
    private string key = "stopped", queued = "";
    private double position, volume;
    private DateTime sent, changed;

    public bool Idle => key == "stopped";
    // Die Warteschlange geht nur mit, wenn sie oder der Titel neu ist; sonst behält der Server die letzte.
    public bool WithQueue { get; private set; }
    public void Reset() => key = "stopped";
    private bool missed, again;
    // Die letzte Meldung kam nicht an: nach fünf Sekunden noch einmal, samt Warteschlange.
    public void Missed() => missed = true;
    // Gleich noch einmal melden, etwa weil der Server das Gerät jetzt anders nennt.
    public void Again() => again = true;

    public bool Due(NowState now, DateTime time)
    {
        var next = now.State == "stopped" ? "stopped" : now.State + " " + now.Track?.Id;
        var list = next == "stopped" ? "" : now.Index + " " + string.Join(",", now.Queue.Select(t => t.Id));
        var since = time - sent;
        var alive = now.State == "playing" || now.State == "paused" && time - changed < TimeSpan.FromMinutes(30);
        var beat = alive && (since >= TimeSpan.FromSeconds(30) || missed && since >= TimeSpan.FromSeconds(5));
        // Gesprungen: Die Position passt nicht zur seit der letzten Meldung vergangenen Zeit. Andere Geräte
        // rechnen sonst an der alten Stelle weiter.
        var jumped = next != "stopped"
            && Math.Abs(now.Position - position - (now.State == "playing" ? since.TotalSeconds : 0)) > 2;
        // Andere Geräte zeigen die Lautstärke an, sie soll nicht erst beim nächsten Herzschlag stimmen.
        var louder = next != "stopped" && Math.Abs(now.Volume - volume) >= .01;
        if (next == key && list == queued && !beat && !jumped && !louder && !again) return false;
        if (next != key) changed = time;
        WithQueue = next != key || list != queued || missed;
        missed = again = false;
        (key, queued, position, volume, sent) = (next, list, now.Position, now.Volume, time);
        return true;
    }
}

// Ein verbundenes Gerät, auch wenn es gerade nichts spielt. Id ist dieselbe wie die einer Sitzung dieses Players.
public sealed record PresentDevice(string Id, string Player, string Name);

// Nachricht vom Server: Änderungen an der Mediathek oder ein Befehl zur Fernsteuerung.
public sealed record ServerEvent(string Type, string? Player = null, string? Action = null,
    double? Position = null, double? Level = null, RemoteSong[]? Queue = null, int Index = 0)
{
    // Nur bei „playback_state“: der gemeldete Stand eines Players, ohne Warteschlange; Stopped: er hat aufgehört.
    public PlayerSession? Session { get; init; }
    public bool Stopped { get; init; }
    // Nur bei „presence“: alle verbundenen Geräte.
    public PresentDevice[]? Devices { get; init; }
    // Nur bei „playback_sync“ mit Übergabe: die Sitzung, die bisher gespielt hat. Player ist dann der neue Leiter.
    public string? From { get; init; }

    public static ServerEvent? Parse(ReadOnlyMemory<byte> data)
    {
        try
        {
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            static string? Text(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            static double? Number(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            // Fortschritt von Serveraufträgen kommt ohne "type".
            var type = Text(root, "type");
            if (type == null) return Text(root, "status") is { } status ? new("download", Action: status) : null;
            RemoteSong[]? songs = null;
            var index = 0;
            if (root.TryGetProperty("queue", out var queue) && queue.ValueKind == JsonValueKind.Object)
            {
                if (queue.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                    songs = items.EnumerateArray().Select(RemoteSong.From).ToArray();
                index = (int)(Number(queue, "index") ?? 0);
            }
            if (type == "presence")
                return new(type)
                {
                    Devices = root.TryGetProperty("devices", out var list) && list.ValueKind == JsonValueKind.Array
                        ? list.EnumerateArray().Select(d => new PresentDevice(Text(d, "id") ?? "", Text(d, "player") ?? "", Text(d, "label") ?? ""))
                            .Where(d => d.Id.Length > 0).ToArray()
                        : []
                };
            if (type == "playback_sync")
            {
                var leader = root.TryGetProperty("group", out var group) && group.ValueKind == JsonValueKind.Object
                    && group.TryGetProperty("leader", out var lead) && lead.ValueKind == JsonValueKind.Object ? Text(lead, "player") : null;
                var handed = root.TryGetProperty("handover", out var handover) && handover.ValueKind == JsonValueKind.Object;
                return new(type, leader, handed ? Text(handover, "reason") : null) { From = handed ? Text(handover, "from") : null };
            }
            // Der Stand eines Players nennt ihn als session.id, sein Ende als id.
            if (type == "playback_state")
            {
                if (!root.TryGetProperty("session", out var session) || session.ValueKind != JsonValueKind.Object)
                    return new(type, Text(root, "id")) { Stopped = root.TryGetProperty("stopped", out var gone) && gone.ValueKind == JsonValueKind.True };
                return new(type, Text(session, "id"))
                { Session = Text(session, "id") is { Length: > 0 } && session.TryGetProperty("track", out var track) && track.ValueKind == JsonValueKind.Object
                    ? PlayerSession.From(session) : null };
            }
            return new(type, Text(root, "player"), Text(root, "action"), Number(root, "position"), Number(root, "level"), songs, index);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { return null; }
    }

    // Der Server setzt teils die Gerätekennung vor die eigene Kennung der App.
    public bool IsFor(string player) => Player == player || Player?.EndsWith(":" + player, StringComparison.Ordinal) == true;
}

public sealed partial class Downtify
{
    public Task ReportPlayback(string player, NowState now, CancellationToken ct, bool withQueue = true)
    {
        var body = new Dictionary<string, object>
        {
            ["player"] = player,
            ["state"] = now.State,
            ["track"] = now.Track is { } playing && now.State != "stopped" ? RemoteSong.Of(playing).Item() : new { },
            ["position"] = Math.Round(now.Position),
            ["volume"] = Math.Round(Math.Clamp(now.Volume, 0, 1), 2),
            ["device_name"] = DeviceName
        };
        // Eine leere Liste räumt die alte weg, etwa beim Radio.
        if (withQueue && now.State != "stopped") body["queue"] = new { items = now.Queue.Select(t => RemoteSong.Of(t).Item()).ToArray(), index = now.Index };
        return Write("api/activity/playback", body, ct);
    }

    private static string StreamPath(string videoId, double duration)
    {
        if (!VideoIdPattern().IsMatch(videoId)) throw new InvalidDataException(Lang.T("Für diesen Titel gibt es keine abspielbare Quelle."));
        var path = "api/stream/file?video_id=" + Uri.EscapeDataString(videoId);
        return duration > 0 ? path + "&duration=" + (int)Math.Round(duration) : path;
    }

    // Nur das erste Byte: Die Antwort kommt, sobald der Server die Datei hat, und später startet der Titel sofort.
    public async Task PrepareStream(string videoId, double duration, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, StreamPath(videoId, duration));
        request.Headers.Range = new(0, 0);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
    }

    // Titel, die nicht in der Mediathek liegen: Der Server holt den Ton und liefert ihn als Datei.
    public async Task<(byte[] Bytes, string Type)> StreamedAudioAsync(string videoId, double duration, CancellationToken ct)
    {
        var path = StreamPath(videoId, duration);
        using var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
            throw new InvalidDataException(Lang.T("Der Server konnte den Titel gerade nicht bereitstellen. Versuche es erneut oder lade ihn auf den Server."));
        if (response.StatusCode == HttpStatusCode.BadRequest)
            throw new InvalidDataException(Lang.T("Der Server streamt diesen Titel nicht. Möglicherweise ist er zu lang."));
        response.EnsureSuccessStatusCode();
        const int limit = 96 * 1024 * 1024;
        await response.Content.LoadIntoBufferAsync(limit, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length == 0) throw new InvalidDataException(Lang.T("Die Antwort enthält keine Audiodatei."));
        return (bytes, response.Content.Headers.ContentType?.MediaType ?? "audio/mp4");
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoIdPattern();

    public static bool IsVideoId(string value) => VideoIdPattern().IsMatch(value);

    public static string? VideoIdOf(CatalogEntry entry)
    {
        foreach (var name in new[] { "youtube_id", "video_id", "song_id" })
            if (entry.Data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                && VideoIdPattern().IsMatch(v.GetString()!)) return v.GetString();
        return null;
    }

    // Gefundene Kennungen gelten bis zum Abmelden: Beim Vorausholen und beim Abspielen dieselbe, ohne neue Suche.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> videos = new(StringComparer.Ordinal);

    // Katalogtreffer ohne Videokennung: suchen und nur nehmen, was nach Titel und Künstler derselbe Titel ist.
    public async Task<string> ResolveVideo(CatalogEntry entry, CancellationToken ct)
    {
        if (VideoIdOf(entry) is { } direct) return direct;
        var key = WishBook.KeyOf(entry);
        if (videos.TryGetValue(key, out var found)) return found;
        var query = (entry.By + " " + entry.Name).Trim();
        var match = SongMatch.Find(entry, await SearchCatalog(query, ct));
        // Zweiter Versuch nur mit dem ersten Künstler und dem Titel ohne Zusätze.
        var lead = entry.Artists.FirstOrDefault()?.Split(',', ';')[0].Trim() ?? "";
        var shorter = (lead + " " + SongMatch.Plain(entry.Name)).Trim();
        if (match == null && shorter.Length > 0 && shorter != query) match = SongMatch.Find(entry, await SearchCatalog(shorter, ct));
        return videos[key] = match != null ? VideoIdOf(match)!
            : throw new InvalidDataException(Lang.T("Für diesen Titel gibt es keine abspielbare Quelle. Lade ihn auf den Server."));
    }

    // So meldet ein verbundenes Gerät, dass es da ist. auto_sync bleibt aus, sonst steckte der Server es von selbst
    // in eine Gruppe mit anderen. Er vergisst ein Gerät nach 90 Sekunden ohne diese Meldung.
    private static readonly byte[] Presence = """{"type":"presence","auto_sync":false}"""u8.ToArray();
    public TimeSpan PresenceBeat { get; init; } = TimeSpan.FromSeconds(30);

    // Solange present gilt, gleich und dann regelmäßig melden. Gilt es nicht mehr, endet die Verbindung:
    // Nur so verschwindet das Gerät sofort aus den Listen.
    private async Task Announce(ClientWebSocket socket, Func<bool> present, CancellationToken ct)
    {
        var sent = DateTime.MinValue;
        while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            if (present())
            {
                if (DateTime.UtcNow - sent >= PresenceBeat)
                {
                    await socket.SendAsync(Presence.AsMemory(), WebSocketMessageType.Text, true, ct);
                    sent = DateTime.UtcNow;
                }
            }
            else if (sent != DateTime.MinValue) { socket.Abort(); return; }
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    // Läuft, bis die Verbindung endet oder abgebrochen wird.
    public async Task Events(string player, Action<ServerEvent> received, Func<bool> present, CancellationToken ct)
    {
        if (IsSubsonic) throw DowntifyOnly();
        if (Current == null) return;
        // Der WebSocket läuft nicht über den HttpClient und wartet deshalb selbst auf die Prüfung.
        await VerifyAsync(ct);
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + Current.Token);
        var address = new UriBuilder(new Uri(http.BaseAddress!, "api/ws?client_id=" + Uri.EscapeDataString(player)));
        address.Scheme = address.Scheme == "https" ? "wss" : "ws";
        await socket.ConnectAsync(address.Uri, ct);
        using var open = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var announcing = Announce(socket, present, open.Token);
        try
        {
            var buffer = new byte[16 * 1024];
            using var message = new MemoryStream();
            while (!ct.IsCancellationRequested)
            {
                var part = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    if ((int?)socket.CloseStatus == 4401)
                        throw new HttpRequestException(Lang.T("Gerät abgemeldet"), null, HttpStatusCode.Unauthorized);
                    return;
                }
                message.Write(buffer, 0, part.Count);
                if (message.Length > 4 * 1024 * 1024) return;
                if (!part.EndOfMessage) continue;
                if (ServerEvent.Parse(message.ToArray()) is { } value) received(value);
                message.SetLength(0);
            }
        }
        finally
        {
            open.Cancel();
            // Ein Fehler beim Senden zeigt sich auch beim Empfangen.
            try { await announcing; }
            catch (Exception) { }
        }
    }
}
