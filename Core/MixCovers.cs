using System.Text;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

public enum MixMotif { Bubbles, Records, Stripes, Tunnel, Spikes, Sunset, Bolt, Heart, Waves, Lasers, Breakbeat, Shards, Bars, Flag, Globe }

// Aussehen eines selbst gezeichneten Covers: Verlauf von Top nach Bottom, Muster in der Farbe Ink, Farben als 0xRRGGBB.
public sealed record MixStyle(string Label, int Top, int Bottom, int Ink, MixMotif Motif)
{
    // Nur bei Top-Listen: Verlauf, Dienst und Zahl; bei denen eines Landes dazu die Farben der Bänder.
    public ChartLook? Chart { get; init; }
    public int[] Flag { get; init; } = [];
}

// Cover für Top-Listen und Genre-Mixe. Dieselbe Zuordnung wie in der Apple-App.
public static partial class MixCovers
{
    // Die Reihenfolge zählt bei Teiltreffern: „deutschrap“ steht vor „rap“.
    private static readonly (string Key, int Top, int Bottom, int Ink, MixMotif Motif)[] Known =
    [
        ("hardtekk", 0x10240A, 0x000000, 0x7CFF3A, MixMotif.Spikes),
        ("hardstyle", 0x2A0A0A, 0x000000, 0xFF3B30, MixMotif.Spikes),
        ("deutschrap", 0x3A3A40, 0x101012, 0xE3342F, MixMotif.Stripes),
        ("hiphop", 0xC98A12, 0x3D2405, 0xFFD166, MixMotif.Records),
        ("rap", 0x5A4632, 0x15100B, 0xFF9F1C, MixMotif.Records),
        ("techno", 0x06222B, 0x000000, 0x00E5FF, MixMotif.Tunnel),
        ("trance", 0x2B1A78, 0x070420, 0x8C7BFF, MixMotif.Tunnel),
        ("house", 0x5B2A86, 0x1D0B33, 0xFF9E45, MixMotif.Sunset),
        ("pop", 0xFF4F8B, 0xB02A8F, 0xFFD54A, MixMotif.Bubbles),
        ("rock", 0x8C1C13, 0x1A0503, 0xFFB000, MixMotif.Bolt),
        ("punk", 0xD81159, 0x23030F, 0xF9F871, MixMotif.Bolt),
        ("schlager", 0x37B6E9, 0x1F6E9C, 0xFF6FA5, MixMotif.Heart),
        ("rb", 0x6A1B9A, 0x1E0633, 0xFF6EC7, MixMotif.Waves),
        ("soul", 0x8D3B72, 0x2A0E22, 0xFFB4A2, MixMotif.Waves),
        ("edm", 0x3A1C9E, 0x0A0530, 0x4CF3FF, MixMotif.Lasers),
        ("drumandbass", 0x00796B, 0x021F2A, 0xC6FF00, MixMotif.Breakbeat),
        ("dnb", 0x00796B, 0x021F2A, 0xC6FF00, MixMotif.Breakbeat),
        ("metal", 0x4A4E57, 0x08080A, 0xC9CED8, MixMotif.Shards)
    ];

    // Verläufe für unbekannte Genres; welches, ergibt sich aus dem Namen.
    private static readonly (int Top, int Bottom)[] Others =
        [(0x6F5BE8, 0x1D1450), (0x2F74DB, 0x0B2147), (0x23894A, 0x07281A), (0xC96F16, 0x3A1C02), (0x0F8C8C, 0x032B2E)];

    public static MixStyle Genre(string name)
    {
        // „Hip-Hop“, „hip hop“ und „HipHop“ sind dasselbe.
        var key = string.Concat(SongIndex.Readable(name).Normalize().ToLowerInvariant().EnumerateRunes()
            .Where(r => Rune.IsLetter(r) || Rune.IsNumber(r)).Select(r => r.ToString()));
        var at = Array.FindIndex(Known, k => k.Key == key);
        if (at < 0) at = Array.FindIndex(Known, k => k.Key.Length > 2 && key.Contains(k.Key, StringComparison.Ordinal));
        if (at >= 0) return new(name, Known[at].Top, Known[at].Bottom, Known[at].Ink, Known[at].Motif);
        var pick = Others[key.EnumerateRunes().Sum(r => r.Value) % Others.Length];
        return new(name, pick.Top, pick.Bottom, 0xFFFFFF, MixMotif.Bars);
    }

    public static MixStyle Chart(ChartList list) => Chart(list.Service, list.Country, list.Count);

    // Eine Top-Liste eines Dienstes: bei einem Land seine Bänder, weltweit die Weltkugel.
    public static MixStyle Chart(string service, ChartCountry? country, int count)
    {
        var look = ChartLook.Of(service, country != null, count);
        return new(country == null ? "Global" : Lang.T(country.Name), look.Light, look.Dark, 0xFFFFFF, country == null ? MixMotif.Globe : MixMotif.Flag)
        { Chart = look, Flag = country?.Flag ?? [] };
    }

    // Playlists, die die App aus den Charts („Top 100 …“) oder einem Genre-Mix („Pop-Mix · 28.12.“) geladen hat.
    // Bei den Charts ersetzt das Cover das Bild von Deezer; ein Genre-Mix mit eigenem Bild behält es. Die Charts
    // zählen bei jedem Land, auch wenn die Region inzwischen eine andere ist.
    public static MixStyle? OfPlaylist(string name, string? ownCover)
    {
        if (name == "Top 100 Global") return Chart("Deezer", null, 100);
        if (name.StartsWith("Top 100 ", StringComparison.Ordinal)
            && ChartLists.Countries.Values.FirstOrDefault(c => c.Deezer != null && (c.Name == name[8..] || Lang.InBoth(c.Name) == name[8..])) is { } country)
            return Chart("Deezer", country, 100);
        var mix = GenrePlaylist().Match(name);
        return mix.Success && string.IsNullOrEmpty(ownCover) ? Genre(mix.Groups[1].Value) : null;
    }

    // Den Punkt nach dem Monat lässt mancher Server am Dateinamen weg.
    [GeneratedRegex(@"^(.+)-Mix · \d{2}\.\d{2}\.?$")]
    private static partial Regex GenrePlaylist();
}
