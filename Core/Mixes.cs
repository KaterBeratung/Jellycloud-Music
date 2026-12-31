using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JellycloudMusic.Core;

// „Für dich gemixt“, die Radios und die Genre-Mixe. Alles sind Listen zum Anhören, von selbst wird nichts heruntergeladen.

// Ein Titel eines Mixes: entweder aus der Mediathek (Id) oder aus dem Netz (Zeile des Katalogs).
public sealed record MixSong(string? Id = null, JsonElement? Row = null);
public enum MixKind { Tape, Weekly, Radar, Top, Genre, SongRadio, ArtistRadio }

// Name ist die Überschrift: „Dein Mixtape 2“, „Pop-Mix“, beim Radio der Titel oder Künstler.
public sealed record Mix(string Name, string[] Artists, MixSong[] Songs)
{
    public MixKind Kind { get; init; }
    // Nur gesetzt, wo der Name nicht eindeutig ist.
    public string Key { get; init; } = "";
    [JsonIgnore] public string Id => Key.Length > 0 ? Key : Name;
    // Name bleibt, wie er gespeichert ist; gezeigt wird diese Fassung.
    [JsonIgnore] public string Title => Kind switch
    {
        MixKind.Weekly or MixKind.Top => Lang.T(Name),
        MixKind.Tape when int.TryParse(Name.Split(' ')[^1], out var number) => Lang.F("Dein Mixtape {0}", number),
        _ => Name
    };
    [JsonIgnore] public bool IsRadio => Kind is MixKind.SongRadio or MixKind.ArtistRadio;
    [JsonIgnore] public string Rhythm => Kind is MixKind.Weekly or MixKind.Radar ? Lang.T("Neu jeden Montag") : Lang.T("Jeden Tag neu");

    [JsonIgnore]
    public string Subtitle
    {
        get
        {
            var names = string.Join(", ", Artists.Take(3));
            return IsRadio && names.Length > 0 ? Lang.F("Mit {0} und mehr", names) : names;
        }
    }

    // Farbe des Balkens auf dem Cover, beim Radio die ganze Fläche, als 0xRRGGBB. Je Mix immer dieselbe.
    [JsonIgnore]
    public int Tint
    {
        get
        {
            int[] colors = IsRadio
                ? [0xFFA07A, 0xAFB0FF, 0xF89BD3, 0x9BF0E1, 0xF9E27D, 0xC8F08F]
                : [0x0FF5F5, 0xFF4632, 0xF59BD2, 0xFFD24C, 0xB49BFF, 0x7CF29C];
            var number = int.TryParse(Id.Split('-', ' ')[^1], out var n) && n >= 0 ? n : Id.Sum(c => (int)c);
            return colors[number % colors.Length];
        }
    }
}
public sealed record Heard(string Id, string Title, string Artist);

// Was zuletzt gemischt wurde, für genau einen Server und ein Konto.
public sealed record MixBook(string ServerId, string User, bool LibraryOnly)
{
    public string Day { get; init; } = "";
    public Mix[] Tapes { get; init; } = [];
    public string Week { get; init; } = "";
    public Mix? Weekly { get; init; }
    public string RadarWeek { get; init; } = "";
    public Mix? Radar { get; init; }
    // Meistgehört, Genre-Mixe aus der eigenen Mediathek und Radios, je Tag neu.
    public string ExtrasDay { get; init; } = "";
    public Mix? Top { get; init; }
    public Mix[] Genres { get; init; } = [];
    public Mix[] Radios { get; init; } = [];
    // Die zuletzt gehörten Titel, damit sie auch nach einem Neustart zählen.
    public Heard[] Heard { get; init; } = [];
}

// Ein Künstler mit seinem Gewicht und den Titeln, die von ihm bekannt sind.
public sealed record Favourite(string Name, double Weight, Track[] Tracks);

public static partial class Mixes
{
    public const string WeeklyName = "Mix der Woche", RadarName = "Release Radar", TopName = "Meistgehört";

    // Der erste Künstler eines Credits; Sammelangaben zählen nicht.
    public static string Lead(string credit)
    {
        var name = credit.Split([',', ';'], 2)[0].Trim();
        return name.Equals("Unbekannt", StringComparison.OrdinalIgnoreCase) || name.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || name.Equals("Unknown Artist", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Various Artists", StringComparison.OrdinalIgnoreCase) ? "" : name;
    }

    private static string Lead(CatalogEntry entry) => Lead(entry.Artists.FirstOrDefault() ?? "");
    private static string Lead(Track track) => Lead(track.Artist.Length > 0 ? track.Artist : track.Credit);

    public static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Week(DateTime date) => ISOWeek.GetYear(date) + "-W" + ISOWeek.GetWeekOfYear(date).ToString("00", CultureInfo.InvariantCulture);

    // string.GetHashCode ändert sich bei jedem Start, ein Mix soll aber den Tag über gleich bleiben.
    public static int Seed(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text) hash = unchecked((hash ^ c) * 16777619);
        return (int)(hash & int.MaxValue);
    }

    public static string Key(string title, string artist) => SongIndex.Fold(title) + "|" + SongIndex.Fold(artist.Split([',', ';'], 2)[0]);
    public static string Key(CatalogEntry entry) => Key(entry.Name, entry.Artists.FirstOrDefault() ?? "");

    // Favorit +3, zuletzt gehört +2, in eigener Playlist +1, dazu bis zu 10 Titel der Mediathek mit je 0,3.
    public static Favourite[] TopArtists(Track[] library, IEnumerable<string> liked, IEnumerable<Track> recent,
        IEnumerable<Playlist> playlists, int max = 18)
    {
        var index = library.DistinctBy(t => t.Id).ToDictionary(t => t.Id);
        var weights = new Dictionary<string, double>();
        var names = new Dictionary<string, string>();
        var tracks = new Dictionary<string, Dictionary<string, Track>>();
        string Note(Track track, double weight)
        {
            var name = Lead(track);
            var key = SongIndex.Fold(name);
            if (key.Length == 0) return "";
            names.TryAdd(key, name);
            weights[key] = weights.GetValueOrDefault(key) + weight;
            if (!tracks.TryGetValue(key, out var own)) tracks[key] = own = new();
            own.TryAdd(track.Id, track);
            return key;
        }
        var owned = new Dictionary<string, int>();
        foreach (var track in index.Values)
            if (Note(track, 0) is { Length: > 0 } key) owned[key] = owned.GetValueOrDefault(key) + 1;
        foreach (var (key, count) in owned) weights[key] += Math.Min(count, 10) * .3;
        foreach (var id in liked.Distinct())
            if (index.TryGetValue(id, out var track)) Note(track, 3);
        foreach (var track in recent) Note(index.GetValueOrDefault(track.Id) ?? track, 2);
        foreach (var list in playlists.Where(p => p is { Mine: true, Liked: false }))
            foreach (var id in list.TrackIds)
                if (index.TryGetValue(id, out var track)) Note(track, 1);
        return weights.OrderByDescending(w => w.Value).ThenBy(w => w.Key, StringComparer.Ordinal).Take(max)
            .Select(w => new Favourite(names[w.Key], w.Value, tracks[w.Key].Values.OrderBy(t => t.Id, StringComparer.Ordinal).ToArray()))
            .ToArray();
    }

    // Zu jedem Künstler ähnliche Titel erfragen, höchstens sechs Anfragen zugleich. Der Ausgangstitel ist für
    // denselben Tag oder dieselbe Woche (seed) immer derselbe. Ohne Antwort bleibt der Platz leer.
    public static async Task<CatalogEntry[]?[]> Similar(Favourite[] artists, string seed,
        Func<string, string, Task<CatalogEntry[]?>> ask)
    {
        using var gate = new SemaphoreSlim(6);
        return await Task.WhenAll(artists.Select(async artist =>
        {
            await gate.WaitAsync();
            try
            {
                var title = artist.Tracks[new Random(Seed(seed + "|" + artist.Name)).Next(artist.Tracks.Length)].Title;
                return await ask(artist.Name, title);
            }
            finally { gate.Release(); }
        }));
    }

    private static HashSet<string> Names(CatalogEntry[]? rows) =>
        (rows ?? []).Select(r => SongIndex.Fold(Lead(r))).Where(x => x.Length > 0).ToHashSet();

    private static string Genre(Favourite artist) => artist.Tracks.Select(t => t.Genre?.Trim() ?? "").Where(g => g.Length > 0)
        .GroupBy(g => g, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "";

    // Wie gut zwei Künstler zusammenpassen.
    public static int Affinity(Favourite a, CatalogEntry[]? similarA, Favourite b, CatalogEntry[]? similarB)
    {
        var (first, second) = (SongIndex.Fold(a.Name), SongIndex.Fold(b.Name));
        var (near, far) = (Names(similarA), Names(similarB));
        var common = near.Count(x => x != first && x != second && far.Contains(x));
        var genre = Genre(a);
        return Math.Min(common, 3) + (near.Contains(second) ? 2 : 0) + (far.Contains(first) ? 2 : 0)
            + (genre.Length > 0 && genre.Equals(Genre(b), StringComparison.OrdinalIgnoreCase) ? 1 : 0);
    }

    // Der stärkste noch freie Künstler führt, bis zu drei passende kommen dazu.
    public static int[][] Groups(Favourite[] artists, CatalogEntry[]?[] similar)
    {
        var free = Enumerable.Range(0, artists.Length).ToList();
        var groups = new List<int[]>();
        while (groups.Count < 6 && free.Count > 0)
        {
            var anchor = free[0];
            free.RemoveAt(0);
            var partners = free.Select(i => (Index: i, Fit: Affinity(artists[anchor], similar[anchor], artists[i], similar[i])))
                .Where(x => x.Fit > 0).OrderByDescending(x => x.Fit).Take(3).Select(x => x.Index).ToArray();
            free.RemoveAll(partners.Contains);
            groups.Add([anchor, .. partners]);
        }
        return groups.ToArray();
    }

    // Reihum aus jeder Spur, ohne Doppelte.
    private static List<T> Turns<T>(IEnumerable<T[]> lanes, Func<T, string> key, int max, HashSet<string> seen)
    {
        var all = lanes.ToArray();
        var picked = new List<T>();
        for (var i = 0; picked.Count < max && all.Any(lane => i < lane.Length); i++)
            foreach (var lane in all)
                if (i < lane.Length && picked.Count < max && seen.Add(key(lane[i]))) picked.Add(lane[i]);
        return picked;
    }

    private static MixSong Fresh(CatalogEntry entry) => new(Row: entry.Data);
    private static string Key(Track track) => Key(track.Title, track.Artist);

    // Nur neue Titel, reihum über die Künstler. Unter zehn lohnt sich der Mix nicht.
    public static Mix? Weekly(Favourite[] artists, CatalogEntry[]?[] similar, Func<CatalogEntry, bool> owned)
    {
        var rows = Turns(similar.Select(found => (found ?? []).Where(r => r.Name.Length > 0 && !owned(r)).ToArray()), Key, 30, []);
        return rows.Count < 10 ? null : new Mix(WeeklyName, Leads(rows), rows.Select(Fresh).ToArray()) { Kind = MixKind.Weekly };
    }

    private static string[] Leads(IEnumerable<CatalogEntry> rows) =>
        rows.Select(Lead).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();

    // „Dein Mixtape 1–6“: je bis zu 25 eigene und 25 neue Titel, abwechselnd.
    public static Mix[] Tapes(Favourite[] artists, CatalogEntry[]?[] similar, Mix? weekly, Func<CatalogEntry, bool> owned, string day)
    {
        var used = (weekly?.Songs ?? []).Select(s => Key(new CatalogEntry(s.Row!.Value))).ToHashSet();
        var tapes = new List<Mix>();
        foreach (var group in Groups(artists, similar))
        {
            var seen = used.ToHashSet();
            var mine = Turns(group.Select(i =>
            {
                var random = new Random(Seed(day + "|" + artists[i].Name));
                return artists[i].Tracks.Where(t => t.InLibrary).OrderBy(_ => random.Next()).ToArray();
            }), Key, 25, seen);
            var fresh = Turns(group.Select(i => (similar[i] ?? []).Where(r => r.Name.Length > 0 && !owned(r)).ToArray()), Key, 25, seen);
            if (mine.Count + fresh.Count < 10) continue;
            used = seen;
            var songs = new List<MixSong>();
            for (var i = 0; i < Math.Max(mine.Count, fresh.Count); i++)
            {
                if (i < mine.Count) songs.Add(new(mine[i].Id));
                if (i < fresh.Count) songs.Add(Fresh(fresh[i]));
            }
            tapes.Add(new("Dein Mixtape " + (tapes.Count + 1), group.Select(i => artists[i].Name).ToArray(), songs.ToArray()));
        }
        return tapes.ToArray();
    }

    // Aus den Veröffentlichungen (neueste zuerst) bleibt, was noch nicht auf dem Server ist.
    public static Mix? Radar(CatalogEntry[] releases, Func<CatalogEntry, bool> owned)
    {
        var rows = releases.Where(r => !owned(r)).DistinctBy(Key).Take(30).ToArray();
        return rows.Length == 0 ? null : new Mix(RadarName, Leads(rows), rows.Select(Fresh).ToArray()) { Kind = MixKind.Radar };
    }

    // Für einen Genre-Mix: nur Playlists brauchbarer Länge, die von Deezer selbst zuerst.
    // Weihnachtslisten bleiben weg, außer das Genre selbst ist eines für Weihnachten.
    public static DeezerPlaylist[] Pick(DeezerPlaylist[] found, string genre) => found.Where(p => p.Tracks is >= 20 and <= 500
            && (Christmas(genre) || !Christmas(p.Name)))
        .OrderByDescending(p => p.Owner.Contains("Deezer", StringComparison.OrdinalIgnoreCase)).Take(3).ToArray();

    private static readonly string[] ChristmasWords = ["christmas", "xmas", "weihnacht", "noël", "navidad"];

    // Normalize: „ë“ kommt auch als „e“ mit angehängten Punkten vor.
    private static bool Christmas(string name) => ChristmasWords.Any(word => SongIndex.Readable(name).Normalize().Contains(word, StringComparison.OrdinalIgnoreCase));

    // Jede Playlist gemischt, dann reihum ohne Doppelte.
    public static CatalogEntry[] Blend(IEnumerable<CatalogEntry[]> lists, int seed, int max = 50)
    {
        var random = new Random(seed);
        return Turns(lists.Select(list => list.Where(r => r.Name.Length > 0).OrderBy(_ => random.Next()).ToArray()).ToArray(), Key, max, []).ToArray();
    }
}

// Der gemerkte Stand der Mixe neben dem der Mediathek.
public static class MixStore
{
    public static MixBook Load(string file, string serverId, string user, bool libraryOnly)
    {
        var empty = new MixBook(serverId, user, libraryOnly);
        try
        {
            if (!File.Exists(file)) return empty;
            var book = JsonSerializer.Deserialize<MixBook>(SealedFile.Read(file));
            if (book is not { Tapes: not null, Genres: not null, Radios: not null, Heard: not null } || book.ServerId != serverId
                || book.User != user || book.LibraryOnly != libraryOnly
                || !book.Tapes.Concat(book.Genres).Concat(book.Radios).Append(book.Weekly).Append(book.Radar).Append(book.Top).All(Whole)
                || !book.Heard.All(h => h is { Id: not null, Title: not null, Artist: not null })) return empty;
            // Ältere Dateien nennen die Art noch nicht.
            return book with
            {
                Weekly = book.Weekly is { } weekly ? weekly with { Kind = MixKind.Weekly } : null,
                Radar = book.Radar is { } radar ? radar with { Kind = MixKind.Radar } : null
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return empty; }
    }

    private static bool Whole(Mix? mix) => mix == null || mix is { Name: not null, Artists: not null, Songs: not null, Key: not null }
        && mix.Songs.All(s => s is { Id: not null } or { Row.ValueKind: JsonValueKind.Object });

    public static void Save(string file, MixBook book)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            SealedFile.Write(file, JsonSerializer.SerializeToUtf8Bytes(book));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Clear(string file) => LibraryCache.Clear(file);
}

// Neue Veröffentlichungen der meistgehörten Künstler, direkt bei Deezer erfragt. Dorthin gehen nur die
// Künstlernamen, ohne Konto und ohne Angaben zum Server.
public static class ReleaseRadar
{
    private static readonly HttpClient Shared = new() { Timeout = TimeSpan.FromSeconds(12) };

    // Deezer erlaubt 50 Anfragen in fünf Sekunden, deshalb eine nach der anderen mit kurzer Pause.
    // Ist Deezer nicht erreichbar, kommt eine HttpRequestException; dann wird später neu gefragt.
    public static async Task<CatalogEntry[]> Releases(string[] artists, DateTime today, CancellationToken ct,
        HttpClient? web = null, int pause = 120)
    {
        web ??= Shared;
        async Task<JsonElement> Ask(string path)
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                await Task.Delay(pause, ct);
                string text;
                try { text = await web.GetStringAsync("https://api.deezer.com/" + path, ct); }
                catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new HttpRequestException(Lang.T("Deezer antwortet nicht."), ex); }
                using var document = JsonDocument.Parse(text);
                if (document.RootElement.Obj("error").Int("code") != 4) return document.RootElement.Clone();
                await Task.Delay(pause * 40, ct);
            }
            throw new HttpRequestException(Lang.T("Deezer nimmt gerade keine weiteren Anfragen an."));
        }

        var (from, until) = (Mixes.Day(today.AddDays(-60)), Mixes.Day(today));
        var rows = new List<(string Date, CatalogEntry Row)>();
        foreach (var artist in artists)
        {
            var wanted = SongIndex.Fold(artist);
            var people = await Ask("search/artist?limit=5&q=" + Uri.EscapeDataString(artist));
            // Nur genau dieser Name; unter Namensvettern der mit den meisten Fans.
            var id = people.Items("data").Where(a => SongIndex.Fold(a.Str("name")) == wanted)
                .OrderByDescending(a => a.Num("nb_fan")).Select(a => a.Str("id")).FirstOrDefault();
            if (id == null || !id.All(char.IsAsciiDigit)) continue;
            var albums = (await Ask($"artist/{id}/albums?limit=100")).Items("data")
                .Where(a => string.CompareOrdinal(a.Str("release_date"), from) >= 0 && string.CompareOrdinal(a.Str("release_date"), until) <= 0)
                .OrderByDescending(a => a.Str("release_date"), StringComparer.Ordinal).Take(3).ToArray();
            foreach (var album in albums)
            {
                var number = album.Str("id");
                if (number.Length == 0 || !number.All(char.IsAsciiDigit)) continue;
                foreach (var track in (await Ask($"album/{number}/tracks")).Items("data").Take(2))
                    if (Row(track, album) is { } row) rows.Add((album.Str("release_date"), row));
            }
        }
        return rows.OrderByDescending(r => r.Date, StringComparer.Ordinal).Select(r => r.Row).DistinctBy(Mixes.Key).ToArray();
    }

    // Eine Zeile in derselben Form, wie Downtify seine Treffer nennt.
    private static CatalogEntry? Row(JsonElement track, JsonElement album)
    {
        var (id, name, artist) = (track.Str("id"), track.Str("title"), track.Obj("artist").Str("name"));
        if (id.Length == 0 || !id.All(char.IsAsciiDigit) || name.Length == 0 || artist.Length == 0) return null;
        return new CatalogEntry(JsonSerializer.SerializeToElement(new Dictionary<string, object>
        {
            ["song_id"] = "deezer-" + id, ["name"] = name, ["artists"] = new[] { artist }, ["album_name"] = album.Str("title"),
            ["cover_url"] = album.Str("cover_big", album.Str("cover_medium")), ["duration"] = track.Int("duration"),
            ["url"] = "https://www.deezer.com/track/" + id, ["release_date"] = album.Str("release_date"), ["source"] = "deezer"
        }));
    }
}
