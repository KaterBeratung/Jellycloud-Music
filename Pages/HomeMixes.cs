using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Startseite: Mixe mit Titeln, die zu den eigenen Playlists passen.
public sealed partial class MainWindow
{
    private readonly Dictionary<string, CatalogEntry[]> mixRows = new();

    private IEnumerable<UIElement> HomeBlendRows()
    {
        if (server is not { LibraryOnly: false } api || offlineMode) yield break;
        var sources = lists.Where(x => x.List!.Mine && x.Tracks.Length >= 3).Take(8)
            .Select(x => (Name: x.List!.Title, x.Tracks)).ToList();
        var favorites = Music.Resolve(likes.ToArray(), index);
        if (favorites.Length >= 3) sources.Add((Name: Lang.T("Favoriten"), Tracks: favorites));
        if (sources.Count == 0) yield break;

        var mixes = new StackPanel { Spacing = 10 };
        mixes.Children.Add(SectionHeading(Lang.T("Mixe aus deinen Playlists")));
        new PageKit(this, mixes, api, lifetime.Token).Rail("", sources.Select(s => MixTile(s.Name, s.Tracks)));
        yield return mixes;
    }

    // Die häufigsten Künstler einer Titelliste, die meistgenannten zuerst.
    private IGrouping<string, Track>[] TopArtists(Track[] tracks) => tracks
        .GroupBy(t => Names(t).FirstOrDefault() ?? "", StringComparer.OrdinalIgnoreCase)
        .Where(g => g.Key.Length > 0).OrderByDescending(g => g.Count()).ToArray();

    private Tile MixTile(string name, Track[] tracks)
    {
        var top = TopArtists(tracks).Take(2).Select(g => g.Key).ToArray();
        var title = "Mix · " + name;
        return new Tile(title, string.Join(", ", top), null,
            () => { Open(MixView(name, tracks)); return Task.CompletedTask; },
            async () =>
            {
                if (server is not { } api) return;
                Message(Notice, Lang.T("Mix wird zusammengestellt …"));
                var rows = await MixRows(api, name, tracks);
                if (api != server) return;
                Message(Notice, rows.Length == 0 ? Lang.T("Dazu wurde nichts Passendes gefunden.") : "");
                PlayEntries(rows, queue.Shuffle ? -1 : 0, title, () => Open(MixView(name, tracks)));
            },
            Line: ByLine(top, library: true), Art: tracks[0]);
    }

    // Zu ein paar Titeln verschiedener Künstler aus der Playlist ähnliche suchen und reihum mischen.
    private async Task<CatalogEntry[]> MixRows(Downtify api, string name, Track[] tracks)
    {
        var key = name + "|" + tracks.Length + "|" + DateTime.Today.DayOfYear;
        if (mixRows.TryGetValue(key, out var known)) return known;
        var random = new Random(DateTime.Today.DayOfYear);
        var seeds = TopArtists(tracks).Take(6).Select(g => (Artist: g.Key, g.ElementAt(random.Next(g.Count())).Title)).ToArray();
        var found = await Task.WhenAll(seeds.Select(s => Optional(
            api.Get($"api/similar/tracks?artist={Downtify.Q(s.Artist)}&track={Downtify.Q(s.Title)}&limit=15", lifetime.Token), lifetime.Token)));
        var lanes = found.Select(d => Allowed(Entries(d.Items("tracks")))).ToArray();

        static string Same(string title, string artist) => (title + "|" + artist.Split(',', ';')[0].Trim()).ToLowerInvariant();
        var seen = tracks.Select(t => Same(t.Title, t.Artist)).ToHashSet();
        var rows = new List<CatalogEntry>();
        for (var i = 0; lanes.Any(lane => i < lane.Length); i++)
            foreach (var lane in lanes)
                if (i < lane.Length && rows.Count < 40 && seen.Add(Same(lane[i].Name, lane[i].By))) rows.Add(lane[i]);
        // Ein leeres Ergebnis nicht merken, beim nächsten Mal klappt es vielleicht.
        return rows.Count == 0 ? [] : mixRows[key] = rows.ToArray();
    }

    private View MixView(string name, Track[] tracks) => new("Home", async kit =>
    {
        var title = "Mix · " + name;
        kit.Title(title, Lang.T("Titel, die zu dieser Playlist passen. Jeden Tag neu."), Lang.T("FÜR DICH"));
        var rows = await FindOnServer(await MixRows(kit.Api, name, tracks), kit.Ct);
        if (rows.Length == 0) { kit.Note(Lang.T("Dazu wurde nichts Passendes gefunden. Der Server braucht dafür Internet."), true); return; }
        void Again() => Open(MixView(name, tracks));
        kit.Actions(
            kit.Play(() => PlayEntries(rows, 0, title, Again)),
            kit.Shuffle(() => { SetShuffle(true); PlayEntries(rows, -1, title, Again); }),
            kit.Button(Lang.T("Als Playlist laden"), () => Download(rows, title, playlist: title), Icons.ToServer));
        OnlineSongs(kit, rows, title, Again);
    });
}
