using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Erkennt einen Titel wieder, auch wenn er auf einem anderen Album liegt, nach derselben Regel, mit der
// Downtify doppelte Downloads überspringt: gleicher Hauptkünstler und Titel. Zusätze für Gäste und
// Remaster zählen nicht, „Live“, „Remix“ oder „Acoustic“ bleiben eigene Titel.
public sealed partial class SongIndex
{
    private readonly ILookup<string, Track> titles;

    public SongIndex(IEnumerable<Track> library) => titles = library.ToLookup(t => Fold(t.Title));

    public Track? Find(string title, IReadOnlyList<string> artists, string album = "")
    {
        var key = Fold(title);
        var (lead, all) = Credits(artists);
        if (key.Length == 0 || lead.Length == 0) return null;
        var record = Fold(album);
        return titles[key]
            .Where(t => Credits([t.Artist]) is var (own, credits) && own.Length > 0 && (all.Contains(own) || credits.Contains(lead)))
            // Am liebsten vom selben Album, sonst die Fassung mit der besten Qualität.
            .OrderByDescending(t => record.Length > 0 && Fold(t.Album) == record)
            .ThenByDescending(t => t.Codec?.ToLowerInvariant() is "flac" or "alac" or "wav")
            .ThenByDescending(t => t.Bitrate ?? 0)
            .FirstOrDefault();
    }

    // Vergleichsform: ohne Groß- und Kleinschreibung, Akzente, Satzzeichen und die genannten Zusätze.
    public static string Fold(string text)
    {
        var plain = new StringBuilder();
        foreach (var c in Readable(text).ToLowerInvariant().Replace("ß", "ss").Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(c);
        var value = Remaster().Replace(Guest().Replace(Tag().Replace(plain.ToString(), " "), " "), " ");
        var letters = new StringBuilder();
        foreach (var rune in value.EnumerateRunes()) letters.Append(Rune.IsLetterOrDigit(rune) ? rune.ToString() : " ");
        var words = string.Join(' ', letters.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        // Titel nur aus Zeichen wie „?“ dürfen nicht alle gleich aussehen.
        return words.Length > 0 ? words : value.Trim();
    }

    // Kaputte Zeichen aus Tags, etwa U+FFFE von einer verdrehten Kennung am Textanfang, lassen Normalize werfen.
    // Sie fallen vorher weg.
    internal static string Readable(string text)
    {
        var sound = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
            if (rune.Value != 0xFFFD && (rune.Value & 0xFFFE) != 0xFFFE && rune.Value is < 0xFDD0 or > 0xFDEF)
                sound.Append(rune.ToString());
        return sound.ToString();
    }

    internal static (string Lead, HashSet<string> All) Credits(IReadOnlyList<string> artists)
    {
        var names = artists.SelectMany(a => Separator().Split(a)).Select(Fold).Where(x => x.Length > 0).ToArray();
        return (names.FirstOrDefault() ?? "", names.ToHashSet());
    }

    [GeneratedRegex(@"[(\[](?:(?:feat|ft|with)\b|[^)\]]*remaster)[^)\]]*[)\]]")]
    private static partial Regex Tag();
    [GeneratedRegex(@"\s(feat|ft)\.?\s.*$")]
    private static partial Regex Guest();
    [GeneratedRegex(@"\s-\s[^-]*remaster[^-]*$")]
    private static partial Regex Remaster();
    [GeneratedRegex(",|;| & ")]
    private static partial Regex Separator();
}
