using System.Globalization;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Mix: Name eines Mixes aus „Für dich gemixt“, sonst leer.
public sealed record Shelf(string Name, string Subtitle, Track[] Tracks, Playlist? List = null, Show? Podcast = null, bool Portrait = false, string? Mix = null, bool Song = false)
{
    // Ein Podcast zeigt das Bild der Sendung, nicht das irgendeiner Folge.
    public Track? Art => Podcast != null ? Music.ShowArt(Podcast) : Tracks.FirstOrDefault(x => x.HasCover) ?? Tracks.FirstOrDefault();
    public override string ToString() => Name + ", " + Subtitle;
}


public static class Music
{
    public static Shelf[] Albums(Track[] tracks) => tracks
        .Where(t => !string.IsNullOrWhiteSpace(t.Album))
        .GroupBy(t => t.Key, StringComparer.OrdinalIgnoreCase)
        .Select(g => new Shelf(g.First().Album, g.First().Credit,
            g.OrderBy(t => t.Disc ?? 1).ThenBy(t => t.TrackNumber is > 0 ? t.TrackNumber : int.MaxValue).ToArray()))
        .OrderByDescending(a => a.Tracks.Max(t => t.Added ?? 0)).ToArray();

    // Alle Namen hinter einem Titel: „A, B“ sind zwei.
    public static IEnumerable<string> Involved(Track t) => new[] { t.Artist, t.Credit }
        .SelectMany(s => s.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        .Distinct(StringComparer.OrdinalIgnoreCase);

    public static Shelf[] Artists(Track[] tracks)
    {
        var pages = tracks.GroupBy(t => t.Credit, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        // Gemeinsame Titel stehen auch bei jedem Beteiligten, der eine eigene Seite hat.
        // Unter dem eigenen Namen steht der Titel schon; dort erst nachzusehen kostete bei großen Mediatheken Zeit.
        foreach (var t in tracks)
            foreach (var name in Involved(t))
                if (!name.Equals(t.Credit, StringComparison.OrdinalIgnoreCase) && pages.TryGetValue(name, out var own) && !own.Contains(t)) own.Add(t);
        return pages.Select(p => new Shelf(string.IsNullOrWhiteSpace(p.Key) ? Lang.T("Unbekannt") : p.Key, Lang.F("{0} Titel", p.Value.Count),
                p.Value.OrderBy(t => t.Album).ThenBy(t => t.Disc ?? 1).ThenBy(t => t.TrackNumber).ToArray(), Portrait:true))
            .OrderBy(a => a.Name).ToArray();
    }

    // Die eigenen Titel eines Künstlers: die, deren Albumkünstler (ersatzweise Künstler) genau dieser ist.
    // Gastauftritte auf Titeln anderer und Sampler gehören nicht dazu.
    public static Track[] Own(Track[] tracks, string artist) =>
        tracks.Where(t => t.Credit.Equals(artist, StringComparison.OrdinalIgnoreCase)).ToArray();

    // Die Treffer dieses Namens, die exakte Schreibweise zuerst: „UMBRELLA“ ist oft ein anderer als „Umbrella“.
    public static T[] Namesakes<T>(IEnumerable<T> found, string name, Func<T, string> nameOf) => found
        .Where(x => nameOf(x).Equals(name, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(x => nameOf(x) == name).ToArray();

    // Die Alben, aus denen Favoriten stammen, in der Reihenfolge der Favoriten und jedes nur einmal.
    public static Shelf[] LikedAlbums(Shelf[] albums, IEnumerable<string> likes, Dictionary<string,Track> index)
    {
        var byKey = albums.ToDictionary(a => a.Tracks[0].Key, StringComparer.OrdinalIgnoreCase);
        return likes.Select(id => index.GetValueOrDefault(id)).OfType<Track>().Select(t => byKey.GetValueOrDefault(t.Key))
            .OfType<Shelf>().Distinct().ToArray();
    }

    public static Track[] Resolve(IEnumerable<string> ids, Dictionary<string,Track> index) =>
        ids.Where(index.ContainsKey).Select(id => index[id] with {}).ToArray();

    public static Track EpisodeTrack(Show show, Episode e) =>
        new($"episode-{e.Id}",e.Title,show.Name,"Podcast",e.DurationSeconds ?? 0,
            Codec:e.Filename is null ? Lang.T("Laden") : "Podcast")
        { Podcast = e, CoverUrl = PodcastArt.Address(e.ArtworkUrl, show.FeedUrl) ?? PodcastArt.Address(show.ArtworkUrl, show.FeedUrl) };

    // Das Bild einer Sendung in der Form, in der Kacheln und Kopf ihre Cover nehmen; ohne Bild nichts.
    public static Track? ShowArt(Show show) => PodcastArt.Address(show.ArtworkUrl, show.FeedUrl) is { } url
        ? new Track("show-" + show.Id, show.Name, show.Name, "Podcast", 0) { CoverUrl = url } : null;
}

public sealed record Line(double Seconds, string Words)
{
    public override string ToString() => Words;
    public static Line[] Parse(Lyrics lyrics)
    {
        var lines = new List<Line>();
        var pattern = new Regex(@"\[(\d{1,4}):(\d{2}(?:[.:]\d{1,3})?)\]");
        foreach (var row in (lyrics.Synced ?? "").Split('\n'))
        {
            var words = pattern.Replace(row,"").Trim();
            if (words.Length == 0) continue;
            foreach (Match m in pattern.Matches(row))
                lines.Add(new(int.Parse(m.Groups[1].Value)*60 +
                    double.Parse(m.Groups[2].Value.Replace(':','.'),CultureInfo.InvariantCulture),words));
        }
        if (lines.Count > 0) return lines.OrderBy(l => l.Seconds).ToArray();
        return (lyrics.Plain ?? "").Split('\n',StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => new Line(-1,s)).ToArray();
    }
}
