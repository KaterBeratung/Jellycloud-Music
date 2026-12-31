using System.Globalization;
using System.Text.Json;

namespace JellycloudMusic.Core;

// Kurze, fehlertolerante Zugriffe auf Serverantworten.
public static class JsonRead
{
    public static JsonElement Obj(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    public static string Str(this JsonElement e, string name, string fallback = "") => e.Obj(name) switch
    {
        { ValueKind: JsonValueKind.String } v => v.GetString() ?? fallback,
        { ValueKind: JsonValueKind.Number } v => v.ToString(),
        _ => fallback
    };

    public static double Num(this JsonElement e, string name, double fallback = 0) => e.Obj(name) switch
    {
        { ValueKind: JsonValueKind.Number } v => v.GetDouble(),
        { ValueKind: JsonValueKind.String } v when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => n,
        _ => fallback
    };

    public static int Int(this JsonElement e, string name, int fallback = 0) => (int)e.Num(name, fallback);

    public static bool Bool(this JsonElement e, string name, bool fallback = false) => e.Obj(name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => fallback
    };

    public static bool Has(this JsonElement e, string name) => e.Obj(name).ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);

    // Liste unter einem Namen, oder die Antwort selbst, wenn sie schon eine Liste ist.
    public static JsonElement[] Items(this JsonElement e, string? name = null)
    {
        var list = name == null ? e : e.Obj(name);
        return list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToArray() : [];
    }

    public static string[] Strings(this JsonElement e, string? name = null) =>
        e.Items(name).Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.ToString()).ToArray();

    public static string Size(double bytes) => bytes >= 1L << 30 ? $"{bytes / (1L << 30):0.0} GB"
        : bytes >= 1 << 20 ? $"{bytes / (1 << 20):0} MB" : $"{bytes / 1024:0} KB";

    public static string Span(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1 ? Lang.F("{0} Std. {1} Min.", (int)time.TotalHours, time.Minutes) : Lang.F("{0} Min.", (int)Math.Ceiling(time.TotalMinutes));
    }

    // Der Server nennt Zeitpunkte als Text oder als Sekunden seit 1970.
    public static string When(this JsonElement e, string name)
    {
        var v = e.Obj(name);
        DateTime? at = v.ValueKind switch
        {
            JsonValueKind.Number when v.GetDouble() > 0 => DateTimeOffset.FromUnixTimeSeconds((long)v.GetDouble()).LocalDateTime,
            JsonValueKind.String when DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var parsed) => parsed.ToLocalTime(),
            _ => null
        };
        return at is { } time ? time.ToString("g", Lang.Culture) : "";
    }
}
