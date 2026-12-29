using System.Globalization;
using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// „Für dich gemixt“, „Top 100“ und „Genre-Mixe“ auf der Startseite und unter den Playlists.
// Alles sind Listen zum Anhören; geladen wird nur auf Knopfdruck.
public sealed partial class MainWindow
{
    private static readonly string MixFile = Path.Combine(SessionStore.Folder, "mixes.json");
    private static readonly (string Name, string Url)[] Charts =
    [
        ("Top 100 Deutschland", "https://www.deezer.com/playlist/1111143121"),
        ("Top 100 Global", "https://www.deezer.com/playlist/3155776842")
    ];
    private static readonly string[] Genres =
        ["Pop", "Hip-Hop", "Deutschrap", "Techno", "Hardtekk", "House", "Rock", "Schlager", "R&B", "EDM", "Drum and Bass", "Metal"];

    private MixBook? book;
    // Erst wenn Favoriten und Playlists geladen sind, lohnt sich das Mischen.
    private bool mixReady;
    private Downtify? mixingFor;
    private DateTime mixTried;
    private readonly Dictionary<string, CatalogEntry[]> genreRows = new();

    // Der Stand der Mixe zur jetzigen Anmeldung.
    private MixBook? Book
    {
        get
        {
            if (server is not { Current: { } now } api || offlineMode) return null;
            if (book == null || book.ServerId != now.ServerId || book.User != now.User || book.LibraryOnly != api.LibraryOnly)
            {
                book = MixStore.Load(MixFile, now.ServerId, now.User, api.LibraryOnly);
                mixTried = default;
            }
            return book;
        }
    }

    // Auf die Platte nur zu einer gemerkten Anmeldung, wie der Stand der Mediathek.
    private void KeepMixes(MixBook value)
    {
        book = value;
        if (remembered is { } kept && kept.ServerId == value.ServerId && kept.User == value.User) MixStore.Save(MixFile, value);
    }

    private void ForgetLibrary()
    {
        LibraryCache.Clear(CacheFile);
        MixStore.Clear(MixFile);
        WishStore.Clear(WishFile);
        PlayedStore.Clear(PlayedFile);
        HistoryStore.Clear(HistoryFile);
        history = null;
        audioCache.Clear();
        LoudnessStore.Clear(LoudnessFile);
        loudness = null;
        SavedDevice.Clear(SavedFile);
        StartGuard.Forget(SessionStore.Folder);
        saved = null;
        book = null;
        wishes = null;
        played = null;
        lastStarted = null;
    }

    private void ResetMixes()
    {
        book = null;
        mixReady = false;
        mixTried = default;
        genreRows.Clear();
        ForYou.Children.Clear();
        ForYou.Visibility = Visibility.Collapsed;
        Tiles.Footer = null;
    }

    // Die letzten 60 gehörten Titel zählen bei der Auswahl der Künstler mit.
    private void RememberHeard(Track t)
    {
        if (t.Artist.Length == 0 || t.Id.StartsWith("radio:", StringComparison.Ordinal) || Book is not { } current
            || current.Heard is [var last, ..] && last.Id == t.Id) return;
        KeepMixes(current with { Heard = current.Heard.Where(h => h.Id != t.Id).Prepend(new(t.Id, t.Title, t.Artist)).Take(60).ToArray() });
    }

    // Stellt im Hintergrund neu zusammen, was für heute oder diese Woche fehlt. Bis dahin bleibt das Alte stehen.
    private async void RefreshMixes()
    {
        if (!mixReady || server is not { } api || mixingFor == api || Book is not { } current || library.Length == 0) return;
        var today = DateTime.Today;
        var (day, week, online) = (Mixes.Day(today), Mixes.Week(today), !api.LibraryOnly);
        var (tapes, weekly, radar) = (current.Day != day, online && current.Week != week, online && current.RadarWeek != week);
        // Nach einem Fehlschlag nicht bei jedem Seitenwechsel von vorn.
        if (!tapes && !weekly && !radar || DateTime.UtcNow - mixTried < TimeSpan.FromMinutes(10)) return;
        mixingFor = api;
        mixTried = DateTime.UtcNow;
        var ct = lifetime.Token;
        try
        {
            var artists = Mixes.TopArtists(library, likes, current.Heard.Select(h => new Track(h.Id, h.Title, h.Artist, "", 0)), playlists);
            if (artists.Length == 0) return;
            bool Have(CatalogEntry entry) => Known(entry) != null;

            async Task<CatalogEntry[]?> Ask(string artist, string title)
            {
                if (api != server) return null;
                try
                {
                    var data = await Optional(api.Get($"api/similar/tracks?artist={Downtify.Q(artist)}&track={Downtify.Q(title)}&limit=25", ct), ct);
                    return data.ValueKind == JsonValueKind.Undefined ? null : Entries(data.Items("tracks"));
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
            }

            // Danach weiß Known, was der Server unter anderem Namen schon hat.
            async Task<CatalogEntry[]?[]> Similar(Favourite[] who, string seed)
            {
                var found = await Mixes.Similar(who, seed, Ask);
                await FindOnServer(found.SelectMany(rows => rows ?? []).ToArray(), ct);
                return found;
            }

            if (weekly)
            {
                var top = artists.Take(6).ToArray();
                var similar = await Similar(top, week);
                if (api != server || Book is not { } latest) return;
                if (similar.Any(rows => rows != null))
                {
                    KeepMixes(latest with { Week = week, Weekly = Mixes.Weekly(top, similar, Have) });
                    DrawMixes();
                }
            }
            if (tapes)
            {
                var similar = online ? await Similar(artists, day) : new CatalogEntry[]?[artists.Length];
                if (api != server || Book is not { } latest) return;
                var reached = !online || similar.Any(rows => rows != null);
                // Ohne Antwort des Servers bleiben vorhandene Mixtapes; sonst gibt es vorerst welche nur aus Eigenem.
                if (reached || latest.Tapes.Length == 0)
                {
                    KeepMixes(latest with { Day = reached ? day : "", Tapes = Mixes.Tapes(artists, similar, online ? latest.Weekly : null, Have, day) });
                    DrawMixes();
                }
            }
            if (radar)
            {
                CatalogEntry[] releases;
                try { releases = await ReleaseRadar.Releases(artists.Select(a => a.Name).ToArray(), today, ct); }
                catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or JsonException) { return; }
                if (api != server) return;
                await FindOnServer(releases, ct);
                if (api != server || Book is not { } latest) return;
                KeepMixes(latest with { RadarWeek = week, Radar = Mixes.Radar(releases, Have) });
                DrawMixes();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (api == server && !closed) HandleError(ex);
        }
        finally { if (mixingFor == api) mixingFor = null; }
    }

    // ---------- Für dich gemixt ----------

    private Mix[] CurrentMixes() => Book is not { } current ? []
        : current.Tapes.Concat(new[] { current.Weekly, current.Radar }.OfType<Mix>()).ToArray();

    // Ein Mix als Liste wie eine Playlist. Titel, die es nicht mehr gibt, fallen heraus.
    private Shelf? MixShelf(Mix mix)
    {
        var tracks = mix.Songs.Select(s => s.Id != null ? index.GetValueOrDefault(s.Id)
                : s.Row is { } row && server is { LibraryOnly: false } ? StreamTrack(new CatalogEntry(row)) : null)
            .OfType<Track>().Select(t => t with { }).ToArray();
        return tracks.Length == 0 ? null : new Shelf(mix.Name, string.Join(", ", mix.Artists.Take(4)), tracks, Mix: mix.Name);
    }

    private Shelf? FindMix(string name) => CurrentMixes().FirstOrDefault(m => m.Name == name) is { } mix ? MixShelf(mix) : null;

    private static SolidColorBrush Tone(int number) => (number % 6) switch
    {
        0 => Ink(196, 182, 255), 1 => Ink(255, 170, 150), 2 => Ink(150, 222, 180),
        3 => Ink(255, 214, 120), 4 => Ink(140, 200, 255), _ => Ink(255, 165, 205)
    };

    private StackPanel? ForYouSection()
    {
        var shelves = CurrentMixes().Select(MixShelf).OfType<Shelf>().ToArray();
        return shelves.Length == 0 ? null : CardRow("Für dich gemixt", shelves.Select(MixCard));
    }

    private StackPanel CardRow(string title, IEnumerable<FrameworkElement> cards)
    {
        var section = new StackPanel { Spacing = 10 };
        section.Children.Add(SectionHeading(title));
        section.Children.Add(Arrows(cards.ToArray()));
        return section;
    }

    // Cover eines Titels mit farbigem Balken und Name, darunter die Künstler.
    private FrameworkElement MixCard(Shelf item, int number)
    {
        var picture = new Image { Stretch = Stretch.UniformToFill };
        picture.Unloaded += UnloadCover;
        picture.Loaded += (_, _) => CoverShelf(picture, item);
        var face = new Grid();
        face.Children.Add(picture);
        face.Children.Add(new Border
        {
            Background = Tone(number), VerticalAlignment = VerticalAlignment.Bottom, Height = 34, Padding = new Thickness(11, 0, 11, 1),
            Child = new TextBlock
            {
                Text = item.Name, Foreground = Ink(21, 17, 39), FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            }
        });
        var card = CardShell(new Border { Width = CardCover, Height = CardCover, Child = face }, false, item.ToString(),
            () => Enter(item), () => PlayShelf(item, false), item.Name, lift: 34);
        card.Children.Add(new TextBlock
        {
            Text = item.Subtitle, FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Muted, Margin = new Thickness(0, 5, 0, 0)
        });
        card.ContextRequested += (_, e) => { e.Handled = true; ShelfMenu(item, card); };
        return card;
    }

    // Nur die Titel, die noch nicht auf dem Server liegen.
    private async Task DownloadFresh(Shelf item)
    {
        var rows = item.Tracks.Select(t => t.Stream).OfType<CatalogEntry>().ToArray();
        if (rows.Length == 0) { Message(Notice, "Alle Titel dieses Mixes sind schon in deiner Mediathek."); return; }
        var name = Dated(item.Name);
        await Download(rows, name, name);
    }

    private static string Dated(string name) => name + " · " + DateTime.Today.ToString("dd.MM.", CultureInfo.InvariantCulture);

    // ---------- Top 100 und Genre-Mixe ----------

    private void AddCharts(StackPanel host)
    {
        if (server is not { LibraryOnly: false } || offlineMode) return;
        host.Children.Add(CardRow("Top 100", Charts.Select(chart => (FrameworkElement)CoverCard(chart.Name, MixCovers.Chart(chart.Name),
            () => Open(TopView(chart.Name, chart.Url, Nav)),
            () => Run(() => PlayRows(api => TopRows(api, chart.Url, lifetime.Token), chart.Name, () => TopView(chart.Name, chart.Url, Nav)))))));

        var names = Genres.Concat(settings.Genres).Distinct(StringComparer.OrdinalIgnoreCase);
        var cards = names.Select(genre =>
        {
            var card = CoverCard(genre + "-Mix", MixCovers.Genre(genre),
                () => Open(GenreView(genre, Nav)),
                () => Run(() => PlayRows(api => GenreRows(api, genre, lifetime.Token), genre + "-Mix", () => GenreView(genre, Nav))));
            if (!Genres.Contains(genre, StringComparer.OrdinalIgnoreCase))
            {
                card.ContextRequested += (_, e) =>
                {
                    e.Handled = true;
                    var menu = new MenuFlyout();
                    menu.Items.Add(Entry("Genre entfernen", "\uE74D", () => RemoveGenre(genre)));
                    menu.ShowAt(card);
                };
                ToolTipService.SetToolTip(card, "Rechtsklick: Genre entfernen");
            }
            return (FrameworkElement)card;
        }).ToList();
        var plus = new Border
        {
            Width = CardCover, Height = CardCover, Background = Ink(255, 255, 255, 22),
            Child = new FontIcon { Glyph = "\uE710", FontSize = 34 }
        };
        var add = CardShell(plus, false, "Genre hinzufügen", () => Run(AddGenre), null, "Genre hinzufügen");
        ToolTipService.SetToolTip(add, "Genre hinzufügen");
        cards.Add(add);
        host.Children.Add(CardRow("Genre-Mixe", cards));
    }

    // Welcher Reiter leuchtet: der, von dem aus man kommt.
    private string Nav => page == "Lists" || page == "View" && current?.Nav == "Lists" ? "Lists" : "Home";

    private StackPanel CoverCard(string title, MixStyle style, Action open, Action play) =>
        CardShell(new Border { Width = CardCover, Height = CardCover, Child = MixCover(style, CardCover) }, false, title, open, play, title);

    private async Task AddGenre()
    {
        var name = (await Prompt("Genre hinzufügen", "Genre", action: "Hinzufügen", placeholder: "z. B. Hardstyle"))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (Genres.Concat(settings.Genres).Contains(name, StringComparer.OrdinalIgnoreCase)) { Message(Notice, "Dieses Genre gibt es schon."); return; }
        settings.Genres.Add(name);
        SaveSettings();
        RefreshView();
    }

    private void RemoveGenre(string name)
    {
        settings.Genres.RemoveAll(g => g.Equals(name, StringComparison.OrdinalIgnoreCase));
        SaveSettings();
        RefreshView();
    }

    private async Task PlayRows(Func<Downtify, Task<CatalogEntry[]>> load, string name, Func<View> reopen)
    {
        if (server is not { } api) return;
        Message(Notice, "Wird geladen …");
        var rows = await FindOnServer(await load(api), lifetime.Token);
        if (api != server) return;
        Message(Notice, rows.Length == 0 ? "Dazu wurde nichts gefunden." : "");
        PlayEntries(rows, queue.Shuffle ? -1 : 0, name, () => Open(reopen()));
    }

    private static async Task<CatalogEntry[]> TopRows(Downtify api, string url, CancellationToken ct) =>
        Entries((await api.Get("api/url/resolve?url=" + Downtify.Q(url), ct)).Items("tracks"));

    private View TopView(string name, string url, string nav) => new(nav, async kit =>
    {
        kit.Hero("TOP 100", name, "Die Charts von Deezer", MixCovers.Chart(name));
        var data = await kit.Api.Get("api/url/resolve?url=" + Downtify.Q(url), kit.Ct);
        var cover = data.Str("cover_url");
        var rows = await FindOnServer(Entries(data.Items("tracks")), kit.Ct);
        if (rows.Length == 0) { kit.Note("Die Liste ist gerade nicht erreichbar.", true); return; }
        void Again() => Open(TopView(name, url, nav));
        kit.Actions(
            kit.Play(() => PlayEntries(rows, 0, name, Again)),
            kit.Shuffle(() => { SetShuffle(true); PlayEntries(rows, -1, name, Again); }),
            kit.Button("Als Playlist laden", () => Download(rows, name, name, cover.Length > 0 ? cover : null, url), Icons.ToServer));
        OnlineSongs(kit, rows, name, Again, numbered: true);
    });

    // Aus den besten drei Playlists bei Deezer, je Tag einmal gemischt.
    private async Task<CatalogEntry[]> GenreRows(Downtify api, string genre, CancellationToken ct)
    {
        var seed = Mixes.Day(DateTime.Today) + "|" + genre.ToLowerInvariant();
        var key = api.GetHashCode() + "|" + seed;
        if (genreRows.TryGetValue(key, out var known)) return known;
        var lists = Mixes.Pick(await FindPlaylists(genre, ct), genre);
        var found = await Task.WhenAll(lists.Select(list => Optional(api.Get("api/url/resolve?url=" + Downtify.Q(list.Url), ct), ct)));
        var rows = Mixes.Blend(found.Select(data => Entries(data.Items("tracks"))), Mixes.Seed(seed));
        // Ein leeres Ergebnis nicht merken, beim nächsten Mal klappt es vielleicht.
        return rows.Length == 0 ? [] : genreRows[key] = rows;
    }

    private View GenreView(string genre, string nav) => new(nav, async kit =>
    {
        var name = genre + "-Mix";
        kit.Hero("GENRE-MIX", name, "Aus Playlists bei Deezer. Jeden Tag neu gemischt.", MixCovers.Genre(genre));
        var rows = await FindOnServer(await GenreRows(kit.Api, genre, kit.Ct), kit.Ct);
        if (rows.Length == 0) { kit.Note("Zu „" + genre + "“ wurde nichts Passendes gefunden.", true); return; }
        void Again() => Open(GenreView(genre, nav));
        kit.Actions(
            kit.Play(() => PlayEntries(rows, 0, name, Again)),
            kit.Shuffle(() => { SetShuffle(true); PlayEntries(rows, -1, name, Again); }),
            kit.Button("Als Playlist laden", () => Download(rows, Dated(name), Dated(name)), Icons.ToServer));
        OnlineSongs(kit, rows, name, Again);
    });

    // ---------- Zeigen ----------

    private void ShowForYou()
    {
        ForYou.Children.Clear();
        if (ForYouSection() is { } section) ForYou.Children.Add(section);
        ForYou.Visibility = V(ForYou.Children.Count > 0);
        // Auf der Startseite genügt je Mix der erste Titel.
        WishAhead(CurrentMixes().Select(MixShelf).OfType<Shelf>().Select(s => s.Tracks[0].Stream).OfType<CatalogEntry>(), Prefetch.Open);
    }

    // In der Playlist-Übersicht stehen die drei Reihen unter den eigenen Playlists.
    private StackPanel? ListsFooter()
    {
        var panel = new StackPanel { Spacing = 26, Margin = new Thickness(12, 18, 12, 24) };
        if (ForYouSection() is { } section) panel.Children.Add(section);
        AddCharts(panel);
        return panel.Children.Count == 0 ? null : panel;
    }

    private void DrawMixes()
    {
        if (page == "Home") ShowForYou();
        else if (page == "Lists" && Search.Text.Trim().Length == 0) Tiles.Footer = ListsFooter();
    }
}
