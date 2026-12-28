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

    public bool Due(NowState now, DateTime time)
    {
        var next = now.State == "stopped" ? "stopped" : now.State + " " + now.Track?.Id;
        var list = next == "stopped" ? "" : now.Index + " " + string.Join(",", now.Queue.Select(t => t.Id));
        var since = time - sent;
        var beat = since >= TimeSpan.FromSeconds(30) && (now.State == "playing"
            || now.State == "paused" && time - changed < TimeSpan.FromMinutes(30));
        // Gesprungen: Die Position passt nicht zur seit der letzten Meldung vergangenen Zeit.
        var jumped = next != "stopped"
            && Math.Abs(now.Position - position - (now.State == "playing" ? since.TotalSeconds : 0)) > 5;
        // Andere Geräte zeigen die Lautstärke an, sie soll nicht erst beim nächsten Herzschlag stimmen.
        var louder = next != "stopped" && Math.Abs(now.Volume - volume) >= .01;
        if (next == key && list == queued && !beat && !jumped && !louder) return false;
        if (next != key) changed = time;
        WithQueue = next != key || list != queued;
        (key, queued, position, volume, sent) = (next, list, now.Position, now.Volume, time);
        return true;
    }
}

// Nachricht vom Server: Änderungen an der Mediathek oder ein Befehl zur Fernsteuerung.
public sealed record ServerEvent(string Type, string? Player = null, string? Action = null,
    double? Position = null, double? Level = null, string[]? Queue = null, int Index = 0)
{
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
            string[]? ids = null;
            var index = 0;
            if (root.TryGetProperty("queue", out var queue) && queue.ValueKind == JsonValueKind.Object)
            {
                if (queue.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                    ids = items.EnumerateArray().Select(i => i.ValueKind == JsonValueKind.Object ? Text(i, "track_id") ?? "" : "").ToArray();
                index = (int)(Number(queue, "index") ?? 0);
            }
            return new(type, Text(root, "player"), Text(root, "action"), Number(root, "position"), Number(root, "level"), ids, index);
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
        static object Song(Track t) => new { trackId = t.Id, title = t.Title, artist = t.Artist, album = t.Album, duration = Math.Round(t.Duration) };
        var body = new Dictionary<string, object>
        {
            ["player"] = player,
            ["state"] = now.State,
            ["track"] = now.Track is { } playing && now.State != "stopped" ? Song(playing) : new { },
            ["position"] = Math.Round(now.Position),
            ["volume"] = Math.Round(Math.Clamp(now.Volume, 0, 1), 2),
            ["device_name"] = DeviceName
        };
        // Eine leere Liste räumt die alte weg, etwa beim Radio.
        if (withQueue && now.State != "stopped") body["queue"] = new { items = now.Queue.Select(Song).ToArray(), index = now.Index };
        return Write("api/activity/playback", body, ct);
    }

    // Titel, die nicht in der Mediathek liegen: Der Server holt den Ton und liefert ihn als Datei.
    public async Task<(byte[] Bytes, string Type)> StreamedAudioAsync(string videoId, double duration, CancellationToken ct)
    {
        if (!VideoIdPattern().IsMatch(videoId)) throw new InvalidDataException("Für diesen Titel gibt es keine abspielbare Quelle.");
        var path = "api/stream/file?video_id=" + Uri.EscapeDataString(videoId);
        if (duration > 0) path += "&duration=" + (int)Math.Round(duration);
        using var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
            throw new InvalidDataException("Der Server konnte den Titel gerade nicht bereitstellen. Versuche es erneut oder lade ihn auf den Server.");
        if (response.StatusCode == HttpStatusCode.BadRequest)
            throw new InvalidDataException("Der Server streamt diesen Titel nicht. Möglicherweise ist er zu lang.");
        response.EnsureSuccessStatusCode();
        const int limit = 96 * 1024 * 1024;
        await response.Content.LoadIntoBufferAsync(limit, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length == 0) throw new InvalidDataException("Die Antwort enthält keine Audiodatei.");
        return (bytes, response.Content.Headers.ContentType?.MediaType ?? "audio/mp4");
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoIdPattern();

    public static string? VideoIdOf(CatalogEntry entry)
    {
        foreach (var name in new[] { "youtube_id", "video_id", "song_id" })
            if (entry.Data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                && VideoIdPattern().IsMatch(v.GetString()!)) return v.GetString();
        return null;
    }

    // Katalogtreffer ohne Videokennung: nach Titel suchen und den Treffer mit passender Länge nehmen.
    public async Task<string> ResolveVideo(CatalogEntry entry, CancellationToken ct)
    {
        if (VideoIdOf(entry) is { } direct) return direct;
        var matches = await SearchCatalog((entry.By + " " + entry.Name).Trim(), ct);
        return matches.Where(m => entry.Duration <= 0 || Math.Abs(m.Duration - entry.Duration) <= 10)
            .Select(VideoIdOf).FirstOrDefault(id => id != null)
            ?? throw new InvalidDataException("Für diesen Titel gibt es keine abspielbare Quelle. Lade ihn auf den Server.");
    }

    // Läuft, bis die Verbindung endet oder abgebrochen wird.
    public async Task Events(string player, Action<ServerEvent> received, CancellationToken ct)
    {
        if (Current == null) return;
        // Der WebSocket läuft nicht über den HttpClient und wartet deshalb selbst auf die Prüfung.
        await VerifyAsync(ct);
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + Current.Token);
        var address = new UriBuilder(new Uri(http.BaseAddress!, "api/ws?client_id=" + Uri.EscapeDataString(player)));
        address.Scheme = address.Scheme == "https" ? "wss" : "ws";
        await socket.ConnectAsync(address.Uri, ct);
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (!ct.IsCancellationRequested)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), ct);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                if ((int?)socket.CloseStatus == 4401)
                    throw new HttpRequestException("Gerät abgemeldet", null, HttpStatusCode.Unauthorized);
                return;
            }
            message.Write(buffer, 0, part.Count);
            if (message.Length > 4 * 1024 * 1024) return;
            if (!part.EndOfMessage) continue;
            if (ServerEvent.Parse(message.ToArray()) is { } value) received(value);
            message.SetLength(0);
        }
    }
}
