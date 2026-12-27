using System.Globalization;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

public sealed record Shelf(string Name, string Subtitle, Track[] Tracks, Playlist? List = null, Show? Podcast = null, bool Portrait = false)
{
    public Track? Art => Tracks.FirstOrDefault(x => x.HasCover) ?? Tracks.FirstOrDefault();
    public override string ToString() => Name + ", " + Subtitle;
}

public sealed record RemoteRow(string Label, string Byline, string State, CatalogEntry? Entry=null, bool CanSave=false, string? Cover=null)
{
    public override string ToString() => $"{Label}, {Byline}, {State}";
}

public static class Music
{
    public static Shelf[] Albums(Track[] tracks) => tracks
        .Where(t => !string.IsNullOrWhiteSpace(t.Album))
        .GroupBy(t => t.Key, StringComparer.OrdinalIgnoreCase)
        .Select(g => new Shelf(g.First().Album, g.First().Credit,
            g.OrderBy(t => t.TrackNumber is > 0 ? t.TrackNumber : int.MaxValue).ToArray()))
        .OrderByDescending(a => a.Tracks.Max(t => t.Added ?? 0)).ToArray();

    public static Shelf[] Artists(Track[] tracks) => tracks.GroupBy(t => t.Credit, StringComparer.OrdinalIgnoreCase)
        .Select(g => new Shelf(string.IsNullOrWhiteSpace(g.Key) ? "Unbekannt" : g.Key, $"{g.Count()} Titel",
            g.OrderBy(t => t.Album).ThenBy(t => t.TrackNumber).ToArray(), Portrait:true))
        .OrderBy(a => a.Name).ToArray();

    public static Track[] Resolve(IEnumerable<string> ids, Dictionary<string,Track> index) =>
        ids.Where(index.ContainsKey).Select(id => index[id] with {}).ToArray();

    public static Track EpisodeTrack(Show show, Episode e) =>
        new($"episode-{e.Id}",e.Title,show.Name,"Podcast",e.DurationSeconds ?? 0,
            Codec:e.Filename is null ? "Laden" : "Podcast") {Podcast=e};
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
