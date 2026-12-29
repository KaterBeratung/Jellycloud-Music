using System.Text.Json;

namespace JellycloudMusic.Core;

// „Meistgehört“, die Genre-Mixe aus der eigenen Mediathek und die Radios. Dieselben Regeln wie in der Apple-App.

// Wovon ein Radio ausgeht: ein Titel oder Künstler, dazu eigene Titel, die zwischen die ähnlichen kommen.
public sealed record RadioSeed(string Id, MixKind Kind, string Name, string Artist, string Title, Track[] Own);

public static partial class Mixes
{
    // Die Künstler einer Titelliste, die meistvertretenen zuerst.
    public static string[] Names(IEnumerable<Track> tracks) => tracks.Select(Lead).Where(n => n.Length > 0)
        .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.First()).ToArray();

    // Downtify nennt je Zeitraum zehn Titel; über mehrere Zeiträume kommen mehr zusammen, und zuletzt Gehörtes
    // zählt mehrfach. Nur was in der Mediathek liegt, zählt.
    public static (Track Track, int Plays)[] MostPlayed(Track[] library, IEnumerable<JsonElement[]> periods)
    {
        var known = new Dictionary<string, Track>();
        foreach (var track in library) known.TryAdd(Key(track.Title, track.Artist), track);
        var plays = new Dictionary<string, (Track Track, int Plays)>();
        foreach (var row in periods.SelectMany(rows => rows))
            if (known.TryGetValue(Key(row.Str("title"), row.Str("artist")), out var track))
                plays[track.Id] = (track, plays.GetValueOrDefault(track.Id).Plays + row.Int("plays"));
        return plays.Values.OrderByDescending(x => x.Plays).ThenBy(x => x.Track.Id, StringComparer.Ordinal).ToArray();
    }

    // Unter fünf Titeln lohnt sich „Meistgehört“ nicht.
    public static Mix? Top((Track Track, int Plays)[] listened)
    {
        var tracks = listened.Take(50).Select(x => x.Track).ToArray();
        return tracks.Length < 5 ? null
            : new Mix(TopName, Names(tracks), tracks.Select(t => new MixSong(t.Id)).ToArray()) { Kind = MixKind.Top, Key = "top" };
    }

    // „Hardstyle; Hard Dance“ zählt als Hardstyle.
    public static string MainGenre(string? genre) => genre?.Split([';', ',', '/'], 2)[0].Trim() ?? "";

    // „Hip-Hop“, „hip hop“ und „HipHop“ sind dasselbe.
    public static string GenreKey(string genre) =>
        string.Concat(SongIndex.Readable(MainGenre(genre)).ToLowerInvariant().Where(char.IsLetterOrDigit));

    private static readonly HashSet<string> NoGenre = ["", "unknown", "unbekannt", "other", "music", "musik"];

    // Je Genre, das oft gehört wird oder oft vorkommt, ein Mix aus den eigenen Titeln.
    public static Mix[] GenreMixes(Track[] library, (Track Track, int Plays)[] listened, IEnumerable<string> liked,
        IEnumerable<string> recent, string day)
    {
        var score = new Dictionary<string, int>();
        void Add(string id, int points) => score[id] = score.GetValueOrDefault(id) + points;
        foreach (var (track, plays) in listened) Add(track.Id, plays);
        foreach (var id in liked.Distinct()) Add(id, 3);
        foreach (var id in recent.Distinct()) Add(id, 2);

        var random = new Random(Seed("genre " + day));
        var faces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Kleine Mediatheken bekommen auch mit weniger Titeln Genre-Mixe.
        var enough = Math.Min(10, Math.Max(4, library.Length / 20));
        var groups = library.Select(t => (Track: t, Genre: MainGenre(t.Genre))).GroupBy(x => GenreKey(x.Genre))
            .Where(g => !NoGenre.Contains(g.Key) && g.Count() >= enough)
            .OrderByDescending(g => g.Sum(x => 1 + score.GetValueOrDefault(x.Track.Id))).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(8).ToArray();
        var mixes = new List<Mix>();
        foreach (var group in groups)
        {
            // Favoriten, Meistgehörtes und zuletzt Gehörtes kommen sicher hinein, der Rest ist gelost.
            var chosen = group.Select(x => x.Track).OrderBy(_ => random.Next())
                .OrderByDescending(t => score.GetValueOrDefault(t.Id)).Take(40).ToArray();
            random.Shuffle(chosen);
            var artists = Names(chosen).ToList();
            // Nicht auf jedem Cover dasselbe Gesicht.
            var face = artists.FindIndex(a => !faces.Contains(a));
            if (face > 0)
            {
                var name = artists[face];
                artists.RemoveAt(face);
                artists.Insert(0, name);
            }
            if (artists.Count > 0) faces.Add(artists[0]);
            mixes.Add(new(group.First().Genre + "-Mix", artists.ToArray(), chosen.Select(t => new MixSong(t.Id)).ToArray())
            { Kind = MixKind.Genre, Key = "genre-" + group.Key });
        }
        return mixes.ToArray();
    }

    // Für „Genre als Playlist speichern“ in der Statistik.
    public static Track[] OfGenre(Track[] library, string genre, Random random, int max = 100)
    {
        var wanted = GenreKey(genre);
        return wanted.Length == 0 ? []
            : library.Where(t => GenreKey(t.Genre ?? "") == wanted).OrderBy(_ => random.Next()).Take(max).ToArray();
    }

    // Bis zu fünf Titel, die oft laufen, und fünf Künstler aus dem Geschmack, abwechselnd.
    public static RadioSeed[] RadioSeeds(Track[] library, (Track Track, int Plays)[] listened, IEnumerable<string> liked,
        IEnumerable<string> recent, Favourite[] artists, string day)
    {
        var index = library.DistinctBy(t => t.Id).ToDictionary(t => t.Id);
        var random = new Random(Seed("radio " + day));
        IEnumerable<Track> Resolve(IEnumerable<string> ids) => ids.Where(index.ContainsKey).Select(id => index[id]);
        var songs = listened.Take(8).Select(x => x.Track).OrderBy(_ => random.Next()).ToArray()
            .Concat(Resolve(liked).OrderBy(_ => random.Next()).ToArray()).Concat(Resolve(recent));
        var used = new HashSet<string>();
        var bySong = songs.Where(t => SongIndex.Fold(Lead(t)) is { Length: > 0 } name && used.Add(name)).Take(5).ToArray();
        var byArtist = artists.Where(a => !used.Contains(SongIndex.Fold(a.Name)))
            .Select(a => (a.Name, Own: a.Tracks.Where(t => index.ContainsKey(t.Id)).OrderBy(_ => random.Next()).Take(8).ToArray()))
            .Where(a => a.Own.Length > 0).Take(5).ToArray();

        var seeds = new List<RadioSeed>();
        for (var i = 0; i < Math.Max(bySong.Length, byArtist.Length); i++)
        {
            if (i < bySong.Length)
                seeds.Add(new("radio-song-" + seeds.Count, MixKind.SongRadio, bySong[i].Title, Lead(bySong[i]), bySong[i].Title, [bySong[i]]));
            if (i < byArtist.Length)
                seeds.Add(new("radio-artist-" + seeds.Count, MixKind.ArtistRadio, byArtist[i].Name, byArtist[i].Name,
                    byArtist[i].Own[0].Title, byArtist[i].Own));
        }
        return seeds.ToArray();
    }

    // Vorneweg der Ausgangspunkt, danach nach je drei ähnlichen wieder ein eigener Titel. owned nennt die Kennung,
    // unter der die Mediathek eine Zeile schon hat. Unter acht ähnlichen Titeln gibt es kein Radio.
    public static Mix? Radio(RadioSeed seed, CatalogEntry[] similar, Func<CatalogEntry, string?> owned)
    {
        var seen = seed.Own.Select(Key).ToHashSet();
        var others = similar.Where(r => r.Name.Length > 0 && seen.Add(Key(r))).ToArray();
        if (others.Length < 8) return null;
        var songs = new List<MixSong>();
        var taken = new HashSet<string>();
        var own = new Queue<Track>(seed.Own);
        void Mine() { if (own.TryDequeue(out var track) && taken.Add(track.Id)) songs.Add(new(track.Id)); }
        Mine();
        for (var i = 0; i < others.Length; i++)
        {
            if (owned(others[i]) is not { } id) songs.Add(Fresh(others[i]));
            else if (taken.Add(id)) songs.Add(new(id));
            if (i % 3 == 2) Mine();
        }
        var names = others.Select(Lead).Where(x => x.Length > 0).Prepend(seed.Artist)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
        return new Mix(seed.Name, names, songs.ToArray()) { Kind = seed.Kind, Key = seed.Id };
    }
}
