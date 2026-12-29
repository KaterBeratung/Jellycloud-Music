using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Welcher Treffer der Suche wirklich derselbe Titel ist. Zeilen aus Spotify, Deezer und Co. haben keine
// Videokennung; nur nach der Länge zu gehen, spielte ein fremdes Lied. Wie in der Apple-App.
public static partial class SongMatch
{
    // Wörter, die eine andere Aufnahme bedeuten.
    private static readonly HashSet<string> Versions =
    [
        "remix", "mix", "live", "acoustic", "akustik", "unplugged", "instrumental", "karaoke",
        "sped", "slowed", "nightcore", "cover", "reprise", "demo", "extended"
    ];

    // Titel und Künstler müssen stimmen, sonst lieber nichts als etwas Falsches.
    public static CatalogEntry? Find(CatalogEntry wanted, IEnumerable<CatalogEntry> matches)
    {
        var title = SongIndex.Fold(wanted.Name);
        var plain = SongIndex.Fold(Plain(wanted.Name));
        var names = Band(wanted.Artists);
        var versions = Version(wanted.Name);
        (CatalogEntry Entry, bool Exact, double Off)? best = null;
        foreach (var match in matches)
        {
            if (Downtify.VideoIdOf(match) == null || names.Count > 0 && !names.Overlaps(Band(match.Artists))) continue;
            var exact = SongIndex.Fold(match.Name) == title;
            if (!exact && (plain.Length == 0 || SongIndex.Fold(Plain(match.Name)) != plain || !versions.SetEquals(Version(match.Name)))) continue;
            var off = wanted.Duration > 0 && match.Duration > 0 ? Math.Abs(match.Duration - wanted.Duration) : 0;
            // Ein Musikvideo hat oft ein längeres Vorspiel; bei nur ähnlichem Titel zählt die Länge strenger.
            if (off > (exact ? 30 : 10)) continue;
            // Der genaue Titel vor dem ähnlichen, dann die nähere Länge, sonst die Reihenfolge der Suche.
            if (best is { } held && (held.Exact && !exact || held.Exact == exact && held.Off <= off)) continue;
            best = (match, exact, off);
        }
        return best?.Entry;
    }

    // Der Titel ohne Zusätze in Klammern oder hinter einem Bindestrich.
    public static string Plain(string title) => Addition().Replace(title, " ").Trim();

    // „The Goo Goo Dolls“ und „Goo Goo Dolls“ sind dieselben.
    private static HashSet<string> Band(string[] artists) => SongIndex.Credits(artists).All
        .Select(name => name.StartsWith("the ", StringComparison.Ordinal) ? name[4..] : name).ToHashSet();

    private static HashSet<string> Version(string title) => SongIndex.Fold(title).Split(' ').Where(Versions.Contains).ToHashSet();

    [GeneratedRegex(@"[(\[][^)\]]*[)\]]|\s-\s.*$")]
    private static partial Regex Addition();
}
