using System.Globalization;
using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// „Für dich gemixt“, „Radios für dich“ und „Deine Genre-Mixe“ auf der Startseite und unter den Playlists; „Top 100“
// und „Genre-Mixe“ unter den Playlists und unter Entdecken.
// Alles sind Listen zum Anhören; geladen wird nur auf Knopfdruck.
public sealed partial class MainWindow
{
    private static readonly string MixFile = Path.Combine(SessionStore.Folder, "mixes.json");
    // Die Charts von Deezer: das Land der Windows-Region, falls es dort welche gibt, und Global.
    private static ChartList[] Charts => ChartLists.For(ChartLists.Region).Where(l => l.Service == "Deezer").ToArray();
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
        // Ein noch laufendes Schreiben darf den gelöschten Stand nicht wieder anlegen.
        writing.Wait();
        loaded = null;
        LibraryCache.Clear(CacheFile);
        MixStore.Clear(MixFile);
        WishStore.Clear(WishFile);
        PlayedStore.Clear(PlayedFile);
        HistoryStore.Clear(HistoryFile);
        history = null;
        audioCache.Clear();
        pictures.Clear();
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
        ForgetFaces();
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
        var extras = current.ExtrasDay != day;
        // Nach einem Fehlschlag nicht bei jedem Seitenwechsel von vorn.
        if (!tapes && !weekly && !radar && !extras || DateTime.UtcNow - mixTried < TimeSpan.FromMinutes(10)) return;
        mixingFor = api;
        mixTried = DateTime.UtcNow;
        var ct = lifetime.Token;
        try
        {
            var artists = Mixes.TopArtists(library, likes, current.Heard.Select(h => new Track(h.Id, h.Title, h.Artist, "", 0)), playlists);
            if (artists.Length == 0) return;
            bool Have(CatalogEntry entry) => Known(entry) != null;

            async Task<CatalogEntry[]?> Ask(string artist, string title, int limit = 25)
            {
                if (api != server) return null;
                try
                {
                    var data = await Optional(api.Get($"api/similar/tracks?artist={Downtify.Q(artist)}&track={Downtify.Q(title)}&limit={limit}", ct), ct);
                    return data.ValueKind == JsonValueKind.Undefined ? null : Entries(data.Items("tracks"));
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
            }

            // Danach weiß Known, was der Server unter anderem Namen schon hat.
            async Task<CatalogEntry[]?[]> Similar(Favourite[] who, string seed)
            {
                var found = await Mixes.Similar(who, seed, (artist, title) => Ask(artist, title));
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
            if (extras)
            {
                // Die Statistik gibt Downtify nur einer Anmeldung mit Passwort. Kommt gar nichts, bleibt „Meistgehört“ stehen.
                var listened = api.SignedIn ? await MostPlayed(api, ct) : [];
                if (api != server || Book is not { } before) return;
                var known = listened ?? [];
                var lately = before.Heard.Select(h => h.Id).ToArray();
                KeepMixes(before with
                {
                    Top = listened == null ? before.Top : Mixes.Top(known),
                    Genres = Mixes.GenreMixes(library, known, likes, lately, day)
                });
                DrawMixes();

                var seeds = online ? Mixes.RadioSeeds(library, known, likes, lately, artists, day) : [];
                using var gate = new SemaphoreSlim(5);
                var lanes = await Task.WhenAll(seeds.Select(async seed =>
                {
                    await gate.WaitAsync(ct);
                    try { return await Ask(seed.Artist, seed.Title, 40) ?? []; }
                    finally { gate.Release(); }
                }));
                await FindOnServer(lanes.SelectMany(rows => rows).ToArray(), ct);
                if (api != server || Book is not { } latest) return;
                var radios = seeds.Select((seed, i) => Mixes.Radio(seed, lanes[i], entry => Known(entry)?.Id)).OfType<Mix>().ToArray();
                // Ohne Antwort des Servers bleiben die alten Radios und es wird später noch einmal gefragt.
                KeepMixes(latest with { Radios = radios.Length > 0 ? radios : latest.Radios, ExtrasDay = !online || radios.Length > 0 ? day : "" });
                DrawMixes();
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

    // Die meistgehörten eigenen Titel aus der Statistik; null, wenn keine Abfrage beantwortet wurde.
    private async Task<(Track Track, int Plays)[]?> MostPlayed(Downtify api, CancellationToken ct)
    {
        var periods = new List<JsonElement[]>();
        foreach (var days in new[] { 0, 365, 90, 30, 7 })
        {
            if (api != server) return null;
            try
            {
                var data = await Optional(api.Get($"api/stats?days={days}&tz={TimeZoneMinutes()}", ct), ct);
                if (data.ValueKind != JsonValueKind.Undefined) periods.Add(data.Obj("listening").Items("top_tracks"));
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }
        return periods.Count == 0 ? null : Mixes.MostPlayed(library, periods);
    }

    // ---------- Für dich gemixt, Radios, eigene Genre-Mixe ----------

    private Mix[] ForYouMixes() => Book is not { } current ? []
        : new[] { current.LibraryOnly ? null : current.Weekly, current.LibraryOnly ? null : current.Radar, current.Top }
            .OfType<Mix>().Concat(current.Tapes).ToArray();

    private Mix[] RadioMixes() => Book is { LibraryOnly: false } current ? current.Radios : [];

    private Mix[] OwnGenreMixes() => Book?.Genres ?? [];

    private Mix[] CurrentMixes() => ForYouMixes().Concat(RadioMixes()).Concat(OwnGenreMixes()).ToArray();

    private Mix? FindMixData(string id) => CurrentMixes().FirstOrDefault(m => m.Id == id);

    // Ein Mix als Liste wie eine Playlist. Titel, die es nicht mehr gibt, fallen heraus.
    private Shelf? MixShelf(Mix mix)
    {
        var tracks = mix.Songs.Select(s => s.Id != null ? index.GetValueOrDefault(s.Id)
                : s.Row is { } row && server is { LibraryOnly: false } && new CatalogEntry(row) is var entry && !Blocked(entry) ? StreamTrack(entry) : null)
            .OfType<Track>().Select(t => t with { }).ToArray();
        return tracks.Length == 0 ? null : new Shelf(mix.Title, mix.Subtitle, tracks, Mix: mix.Id);
    }

    private Shelf? FindMix(string id) => FindMixData(id) is { } mix ? MixShelf(mix) : null;

    // Reihen mit eigenen Mixen; eine leere entfällt.
    private IEnumerable<StackPanel> MixSections(params (string Title, Mix[] Mixes)[] rows)
    {
        foreach (var (title, mixes) in rows)
        {
            var cards = mixes.Select(mix => MixShelf(mix) is { } shelf ? MixCard(mix, shelf) : null).OfType<FrameworkElement>().ToArray();
            if (cards.Length > 0) yield return CardRow(title, cards);
        }
    }

    private StackPanel CardRow(string title, IEnumerable<FrameworkElement> cards)
    {
        var section = new StackPanel { Spacing = 10 };
        section.Children.Add(SectionHeading(title));
        section.Children.Add(Arrows(cards.ToArray()));
        return section;
    }

    // Das gezeichnete Cover, darunter die Künstler.
    private FrameworkElement MixCard(Mix mix, Shelf item)
    {
        var face = new Border { Width = CardCover, Height = CardCover, Child = TasteCover(mix, item.Tracks, CardCover) };
        // Über dem Balken mit dem Namen sitzt der Play-Knopf höher.
        var lift = mix.Kind is MixKind.Tape or MixKind.Top or MixKind.Genre ? 36 : 0;
        var card = CardShell(face, false, item.ToString(), () => Enter(item), () => PlayShelf(item, false), item.Name, lift: lift);
        card.Children.Add(new TextBlock
        {
            Text = item.Subtitle, FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Muted, Margin = new Thickness(0, 5, 0, 0)
        });
        card.ContextRequested += (_, e) => { e.Handled = true; ShelfMenu(item, card); };
        return card;
    }

    // ---------- Als Playlist speichern ----------

    private bool CanSavePlaylist(IEnumerable<Track> tracks) => server is { CanEdit: true } && !offlineMode && tracks.Any(t => OnServer(t) != null);

    private Track? OnServer(Track track) => InStock(track) is { } own && index.ContainsKey(own.Id) ? own : null;

    // Legt aus den Titeln, die auf dem Server liegen, eine Playlist an. Mit Datum, damit sie keine frühere ergänzt.
    private async Task SavePlaylist(string title, IEnumerable<Track> tracks)
    {
        if (server is not { CanEdit: true } api) return;
        var ids = tracks.Select(OnServer).OfType<Track>().Select(t => t.Id).Distinct().ToArray();
        if (ids.Length == 0) { Message(Notice, Lang.T("Keiner dieser Titel liegt auf deinem Server.")); return; }
        var name = await api.SaveAsPlaylist(Dated(title), ids, playlists, lifetime.Token);
        if (api != server) return;
        await PlaylistsChanged(Lang.F("„{0}“ gespeichert · {1} Titel", name, ids.Length));
    }

    // Nur die Titel, die noch nicht auf dem Server liegen.
    private async Task DownloadFresh(Shelf item)
    {
        var rows = item.Tracks.Select(t => t.Stream).OfType<CatalogEntry>().ToArray();
        if (rows.Length == 0) { Message(Notice, Lang.T("Alle Titel dieses Mixes sind schon in deiner Mediathek.")); return; }
        var name = Dated(item.Name);
        await Download(rows, name, name);
    }

    private static string Dated(string name) => name + " · " + DateTime.Today.ToString("dd.MM.", CultureInfo.InvariantCulture);

    // ---------- Top 100 und Genre-Mixe ----------

    private void AddCharts(StackPanel host)
    {
        if (server is not { LibraryOnly: false } || offlineMode) return;
        host.Children.Add(CardRow("Top 100", Charts.Select(chart => (FrameworkElement)CoverCard(chart.Name, MixCovers.Chart(chart),
            () => Open(TopView(chart, Nav)),
            () => Run(() => PlayRows(api => TopRows(api, chart.Url, lifetime.Token), chart.Name, () => TopView(chart, Nav)))))));

        host.Children.Add(CardRow(Lang.T("Genre-Mixe"), GenreCards(() => Nav)));
    }

    // Die festen und die eigenen Genres, dahinter das Plus. nav: der Reiter, der beim Öffnen leuchtet.
    private List<FrameworkElement> GenreCards(Func<string> nav)
    {
        var names = Genres.Concat(settings.Genres).Distinct(StringComparer.OrdinalIgnoreCase);
        var cards = names.Select(genre =>
        {
            var card = CoverCard(genre + "-Mix", MixCovers.Genre(genre),
                () => Open(GenreView(genre, nav())),
                () => Run(() => PlayRows(api => GenreRows(api, genre, lifetime.Token), genre + "-Mix", () => GenreView(genre, nav()))));
            if (!Genres.Contains(genre, StringComparer.OrdinalIgnoreCase))
            {
                card.ContextRequested += (_, e) =>
                {
                    e.Handled = true;
                    var menu = new MenuFlyout();
                    menu.Items.Add(Entry(Lang.T("Genre entfernen"), "\uE74D", () => RemoveGenre(genre)));
                    menu.ShowAt(card);
                };
                ToolTipService.SetToolTip(card, Lang.T("Rechtsklick: Genre entfernen"));
            }
            return (FrameworkElement)card;
        }).ToList();
        var plus = new Border
        {
            Width = CardCover, Height = CardCover, Background = Ink(255, 255, 255, 22),
            Child = new FontIcon { Glyph = "\uE710", FontSize = 34 }
        };
        var add = CardShell(plus, false, Lang.T("Genre hinzufügen"), () => Run(AddGenre), null, Lang.T("Genre hinzufügen"));
        ToolTipService.SetToolTip(add, Lang.T("Genre hinzufügen"));
        cards.Add(add);
        return cards;
    }

    // Die Genre-Reihe unter „Entdecken“, solange es die Seite gibt.
    private Action? genresChanged;

    // Welcher Reiter leuchtet: der, von dem aus man kommt.
    private string Nav => page == "Lists" || page == "View" && current?.Nav == "Lists" ? "Lists" : "Home";

    private StackPanel CoverCard(string title, MixStyle style, Action open, Action play) =>
        CardShell(new Border { Width = CardCover, Height = CardCover, Child = MixCover(style, CardCover) }, false, title, open, play, title);

    private async Task AddGenre()
    {
        var name = (await Prompt(Lang.T("Genre hinzufügen"), "Genre", action: Lang.T("Hinzufügen"), placeholder: Lang.T("z. B. Hardstyle")))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (Genres.Concat(settings.Genres).Contains(name, StringComparer.OrdinalIgnoreCase)) { Message(Notice, Lang.T("Dieses Genre gibt es schon.")); return; }
        settings.Genres.Add(name);
        SaveSettings();
        RedrawGenres();
    }

    private void RemoveGenre(string name)
    {
        settings.Genres.RemoveAll(g => g.Equals(name, StringComparison.OrdinalIgnoreCase));
        SaveSettings();
        RedrawGenres();
    }

    private void RedrawGenres()
    {
        RefreshView();
        if (page == "View") genresChanged?.Invoke();
    }

    private async Task PlayRows(Func<Downtify, Task<CatalogEntry[]>> load, string name, Func<View> reopen)
    {
        if (server is not { } api) return;
        Message(Notice, Lang.T("Wird geladen …"));
        var rows = await FindOnServer(await load(api), lifetime.Token);
        if (api != server) return;
        Message(Notice, rows.Length == 0 ? Lang.T("Dazu wurde nichts gefunden.") : "");
        PlayEntries(rows, queue.Shuffle ? -1 : 0, name, () => Open(reopen()));
    }

    private async Task<CatalogEntry[]> TopRows(Downtify api, string url, CancellationToken ct) =>
        Allowed(Entries((await api.Get("api/url/resolve?url=" + Downtify.Q(url), ct)).Items("tracks")));

    private View TopView(ChartList chart, string nav) => new(nav, async kit =>
    {
        var (name, url) = (chart.Name, chart.Url);
        kit.Hero("TOP 100", name, Lang.T("Die Charts von Deezer"), MixCovers.Chart(chart));
        var data = await kit.Api.Get("api/url/resolve?url=" + Downtify.Q(url), kit.Ct);
        var cover = data.Str("cover_url");
        var rows = await FindOnServer(Allowed(Entries(data.Items("tracks"))), kit.Ct);
        if (rows.Length == 0) { kit.Note(Lang.T("Die Liste ist gerade nicht erreichbar."), true); return; }
        void Again() => Open(TopView(chart, nav));
        kit.Actions(
            kit.Play(() => PlayEntries(rows, 0, name, Again)),
            kit.Shuffle(() => { SetShuffle(true); PlayEntries(rows, -1, name, Again); }),
            kit.Button(Lang.T("Als Playlist laden"), () => Download(rows, name, name, cover.Length > 0 ? cover : null, url), Icons.ToServer));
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
        kit.Hero(Lang.T("GENRE-MIX"), name, Lang.T("Aus Playlists bei Deezer. Jeden Tag neu gemischt."), MixCovers.Genre(genre));
        var rows = await FindOnServer(await GenreRows(kit.Api, genre, kit.Ct), kit.Ct);
        if (rows.Length == 0) { kit.Note(Lang.F("Zu „{0}“ wurde nichts Passendes gefunden.", genre), true); return; }
        void Again() => Open(GenreView(genre, nav));
        kit.Actions(
            kit.Play(() => PlayEntries(rows, 0, name, Again)),
            kit.Shuffle(() => { SetShuffle(true); PlayEntries(rows, -1, name, Again); }),
            kit.Button(Lang.T("Als Playlist laden"), () => Download(rows, Dated(name), Dated(name)), Icons.ToServer));
        OnlineSongs(kit, rows, name, Again);
    });

    // ---------- Zeigen ----------

    private void ShowForYou() => Fill(ForYou, [index, server, .. ForYouMixes()], () => MixSections((Lang.T("Für dich gemixt"), ForYouMixes())));

    private void ShowStations() => Fill(HomeStations, [index, server, .. RadioMixes(), null, .. OwnGenreMixes()],
        () => MixSections((Lang.T("Radios für dich"), RadioMixes()), (Lang.T("Deine Genre-Mixe"), OwnGenreMixes())));

    // In der Playlist-Übersicht stehen dieselben Reihen unter den eigenen Playlists.
    private StackPanel? ListsFooter()
    {
        var panel = new StackPanel { Spacing = 26, Margin = new Thickness(12, 18, 12, 24) };
        foreach (var section in MixSections((Lang.T("Für dich gemixt"), ForYouMixes()), (Lang.T("Radios für dich"), RadioMixes()), (Lang.T("Deine Genre-Mixe"), OwnGenreMixes())))
            panel.Children.Add(section);
        AddCharts(panel);
        return panel.Children.Count == 0 ? null : panel;
    }

    private void DrawMixes()
    {
        if (page == "Home") { ShowForYou(); ShowStations(); ShowFallback(); }
        else if (page == "Lists" && Search.Text.Trim().Length == 0) Tiles.Footer = ListsFooter();
    }
}
