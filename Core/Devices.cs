using System.Net.Http.Json;
using System.Text.Json;

namespace JellycloudMusic.Core;

public enum DeviceKind { Computer, Phone, Tablet, Browser, Other }

// Ein anderer Player desselben Kontos, wie ihn api/playback/sessions nennt. Volume nur, wenn das Gerät eine meldet.
public sealed record PlayerSession(string Id, string Name, string TrackId, string Title, string Artist,
    double Duration, double Position, bool Paused, double? Volume, string[] Queue);

// Namen und Art der Geräte.
public static class Device
{
    public const int NameLimit = 40;
    // So hieß jede Installation bis 0.8.3; diesen Namen ersetzt die App durch den des Rechners.
    public const string OldName = "Jellycloud Music";

    public static string CleanName(string? value)
    {
        var text = string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= NameLimit) return text;
        // Nicht mitten in einem Emoji abschneiden.
        return text[..(char.IsHighSurrogate(text[NameLimit - 1]) ? NameLimit - 1 : NameLimit)].TrimEnd();
    }

    public static string DefaultName(string machine) => CleanName("Windows · " + machine);

    // Die Sitzungskennung beginnt mit der Gerätekennung; ein Browser hat keine.
    public static DeviceKind KindOf(string sessionId, string name, string platform = "")
    {
        if (sessionId.StartsWith(':')) return DeviceKind.Browser;
        bool Says(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        bool Is(string value) => platform.Equals(value, StringComparison.OrdinalIgnoreCase);
        if (Says("iPad") || Is("ipados")) return DeviceKind.Tablet;
        if (Is("ios") || Is("android") || Says("iPhone") || Says("Android")) return DeviceKind.Phone;
        if (Is("windows") || Is("macos") || Is("linux") || Says("Windows") || Says("Mac") || Says("Linux")) return DeviceKind.Computer;
        return Says("iOS") ? DeviceKind.Phone : DeviceKind.Other;
    }

    // Der Server behält höchstens 500 Titel rund um den laufenden.
    public static (T[] Items, int Index) QueueWindow<T>(IReadOnlyList<T> items, int index, int max = 500)
    {
        if (items.Count <= max) return (items.ToArray(), index);
        var start = Math.Clamp(index - 50, 0, items.Count - max);
        return (items.Skip(start).Take(max).ToArray(), index - start);
    }
}

public sealed partial class Downtify
{
    // Unter diesem Namen meldet sich die App an; danach kennt der Server das Gerät so.
    public string DeviceName { get; set; } = Device.DefaultName(Environment.MachineName);

    // Wiedergabe und Fernsteuerung gehen immer mit dem Geräteschlüssel, nie mit der Web-Sitzung:
    // Sie brauchen kein Passwort und dürfen nicht an einer abgelaufenen Sitzung scheitern.
    private async Task<JsonElement> AsDevice(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path)
        { Content = body == null ? null : JsonContent.Create(body, body.GetType(), options: Json) };
        using var response = await http.SendAsync(request, ct);
        await Ensure(response, false, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length == 0) return default;
        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.Clone();
    }

    // Die anderen Player. Was auf die eigene Kennung endet, ist diese App selbst.
    public async Task<PlayerSession[]> Players(string player, CancellationToken ct) =>
        (await AsDevice(HttpMethod.Get, "api/playback/sessions?player=" + Q(player), null, ct)).Items()
            .Where(s => !s.Bool("current") && !s.Str("id").EndsWith(":" + player, StringComparison.Ordinal))
            .Select(s =>
            {
                var track = s.Obj("track");
                return new PlayerSession(s.Str("id"), s.Str("client", "Gerät"), track.Str("track_id"), track.Str("title", "Unbekannter Titel"),
                    track.Str("artist"), track.Num("duration"), s.Num("position"), s.Bool("paused"),
                    s.Has("volume") ? Math.Clamp(s.Num("volume"), 0, 1) : null,
                    s.Obj("queue").Items("items").Select(i => i.Str("track_id")).Where(i => i.Length > 0).ToArray());
            }).Where(s => s.Id.Length > 0).ToArray();

    // play, pause, next, previous; seek mit position, volume mit level (0 bis 1).
    public Task Command(string id, string action, CancellationToken ct, double? position = null, double? level = null)
    {
        var body = new Dictionary<string, object> { ["id"] = id, ["action"] = action };
        if (position is { } seconds) body["position"] = Math.Round(Math.Max(0, seconds));
        if (level is { } volume) body["level"] = Math.Round(Math.Clamp(volume, 0, 1), 2);
        return AsDevice(HttpMethod.Post, "api/playback/command", body, ct);
    }

    // Das andere Gerät spielt diese Titel ab, beginnend bei index an der Stelle position.
    public Task Load(string id, IReadOnlyList<string> trackIds, int index, double position, CancellationToken ct)
    {
        var (items, at) = Device.QueueWindow(trackIds, index);
        return AsDevice(HttpMethod.Post, "api/playback/command", new
        {
            id,
            action = "load",
            queue = new { items = items.Select(t => new { trackId = t }).ToArray(), index = at },
            position = Math.Round(Math.Max(0, position))
        }, ct);
    }

    // Diese App hat die Wiedergabe übernommen, das andere Gerät pausiert.
    public Task Transfer(string id, CancellationToken ct) =>
        AsDevice(HttpMethod.Post, "api/playback/transfer", new { id, deviceName = DeviceName }, ct);

    // Gleicht den Namen dieses Geräts beim Server ab und gibt zurück, wie er dort heißt (null: unbekannt).
    // chosen ist ein selbst vergebener Name, der noch nicht angekommen ist. Umbenennen darf nur eine Web-Sitzung.
    public async Task<string?> SyncDeviceName(string? chosen, CancellationToken ct)
    {
        var device = (await AsDevice(HttpMethod.Get, "api/auth/status", null, ct)).Obj("device");
        var id = device.Str("id");
        if (id.Length == 0) return null;
        var name = device.Str("name");
        var wanted = chosen ?? (name == Device.OldName ? DeviceName : null);
        if (wanted == null || wanted == name || !SignedIn) return name;
        try
        {
            await Patch("api/auth/devices/" + Q(id), new { name = wanted }, ct);
            return wanted;
        }
        catch (ApiException) { return name; }
    }

    // Gerätekennung → Plattform, für das Zeichen in der Geräteliste. Die Liste gibt es nur mit Web-Sitzung.
    public async Task<Dictionary<string, string>> DevicePlatforms(CancellationToken ct)
    {
        var platforms = new Dictionary<string, string>();
        if (!SignedIn) return platforms;
        try
        {
            foreach (var device in (await Get("api/auth/devices", ct)).Items())
                platforms[device.Str("id")] = device.Str("platform");
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or JsonException) { }
        return platforms;
    }
}
