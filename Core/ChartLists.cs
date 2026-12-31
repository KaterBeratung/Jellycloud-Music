using System.Globalization;

namespace JellycloudMusic.Core;

// Ein Land mit eigenen Top-Listen: Kennung je Dienst (null: dort gibt es keine) und die Farben seiner Bänder von oben
// nach unten als 0xRRGGBB.
public sealed record ChartCountry(string Code, string Name, string? Deezer, string? Spotify, string? YouTube, int[] Flag);

// Eine Top-Liste eines Dienstes; ohne Land die weltweite.
public sealed record ChartList(string Service, int Count, ChartCountry? Country, string Url)
{
    public string Name => $"Top {Count} {(Country == null ? "Global" : Lang.T(Country.Name))}";
}

// Die Top-Listen zum Land aus der Windows-Region, dieselbe Regel wie auf dem iPhone. Die Länder stehen in
// ChartCountries.cs.
public static partial class ChartLists
{
    // Zweibuchstabiger Code; "", wenn Windows keinen hergibt.
    public static string Region { get; set; } = WindowsRegion();

    private static string WindowsRegion()
    {
        try { return RegionInfo.CurrentRegion.TwoLetterISORegionName; }
        catch (ArgumentException) { return ""; }
    }

    public static ChartCountry? Country(string region) => Countries.GetValueOrDefault(region.ToUpperInvariant());

    // Ob unter der Adresse eine der gezeigten Top-Listen liegt.
    public static bool IsChart(string url) => For(Region).Any(list => list.Url == url);

    // In der Reihenfolge, in der sie in „Entdecken“ stehen. Was es für das Land nicht gibt, fehlt.
    public static ChartList[] For(string region)
    {
        var land = Country(region);
        static ChartList? Deezer(ChartCountry? country, string? id) =>
            id == null ? null : new("Deezer", 100, country, "https://www.deezer.com/playlist/" + id);
        static ChartList? Spotify(ChartCountry? country, string? id) =>
            id == null ? null : new("Spotify", 50, country, "https://open.spotify.com/playlist/" + id);
        static ChartList? YouTube(ChartCountry? country, string? id) =>
            id == null ? null : new("YouTube Music", 100, country, "https://music.youtube.com/playlist?list=" + id);
        return new[]
        {
            Deezer(land, land?.Deezer), Deezer(null, "3155776842"),
            Spotify(land, land?.Spotify), YouTube(land, land?.YouTube),
            Spotify(null, "37i9dQZEVXbMDoHDwVN2tF"), YouTube(null, "PL4fGSI1pDJn6puJdseH2Rt9sMvt9E2M4i")
        }.OfType<ChartList>().ToArray();
    }
}
