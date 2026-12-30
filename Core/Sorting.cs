namespace JellycloudMusic.Core;

public enum SortKey { Default, Title, Artist, Album, Duration, Added, Count, Released }
public sealed record SortChoice(SortKey Key = SortKey.Default, bool Reverse = false);

public static class Sorting
{
    // Jede Sortierung hat eine natürliche Richtung: Namen A–Z, Neues und Umfangreiches zuerst.
    private static readonly StringComparer Text = StringComparer.CurrentCultureIgnoreCase;

    public static Track[] Tracks(IEnumerable<Track> source, SortChoice choice)
    {
        IEnumerable<Track> result = choice.Key switch
        {
            SortKey.Title => source.OrderBy(t => t.Title, Text),
            SortKey.Artist => source.OrderBy(t => t.Artist, Text).ThenBy(t => t.Album, Text).ThenBy(t => t.Disc ?? 1).ThenBy(t => t.TrackNumber),
            SortKey.Album => source.OrderBy(t => t.Album, Text).ThenBy(t => t.Disc ?? 1).ThenBy(t => t.TrackNumber),
            SortKey.Duration => source.OrderBy(t => t.Duration),
            SortKey.Added => source.OrderByDescending(t => t.Added ?? 0),
            SortKey.Released => source.OrderByDescending(t => t.ReleaseDate ?? "", StringComparer.Ordinal),
            _ => source
        };
        return (choice.Reverse ? result.Reverse() : result).ToArray();
    }

    // Playlists wie bei Apple Music: Beim Künstler entscheidet danach der Name, nicht das Album.
    public static Track[] Playlist(IEnumerable<Track> source, SortChoice choice)
    {
        if (choice.Key != SortKey.Artist) return Tracks(source, choice);
        IEnumerable<Track> result = source.OrderBy(t => t.Artist, Text).ThenBy(t => t.Title, Text);
        return (choice.Reverse ? result.Reverse() : result).ToArray();
    }

    public static Shelf[] Shelves(IEnumerable<Shelf> source, SortChoice choice)
    {
        IEnumerable<Shelf> result = choice.Key switch
        {
            SortKey.Title => source.OrderBy(s => s.Name, Text),
            SortKey.Artist => source.OrderBy(s => s.Art?.Credit ?? "", Text).ThenBy(s => s.Name, Text),
            SortKey.Added => source.OrderByDescending(s => s.Tracks.Length == 0 ? 0 : s.Tracks.Max(t => t.Added ?? 0)),
            SortKey.Count => source.OrderByDescending(s => s.Tracks.Length).ThenBy(s => s.Name, Text),
            _ => source
        };
        return (choice.Reverse ? result.Reverse() : result).ToArray();
    }
}
