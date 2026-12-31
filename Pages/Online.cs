using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Alles, was nicht auf dem Server liegt: entdecken, suchen, sofort anhören und direkt laden.
public sealed partial class MainWindow
{
    private static string Legal => Lang.T("Nur für Inhalte, die du herunterladen darfst.");

    private static CatalogEntry[] Entries(IEnumerable<JsonElement> rows) =>
        rows.Where(r => r.ValueKind == JsonValueKind.Object).Select(r => new CatalogEntry(r)).ToArray();

    // ---------- Wiedergeben und Laden ----------

    private Track StreamTrack(CatalogEntry entry) => Known(entry) ?? entry.ToTrack();

    private void PlayEntries(CatalogEntry[] rows, int start, string source, Action? reopen)
    {
        if (rows.Length == 0) return;
        if (page == "Search") NoteSearch();
        var tracks = rows.Select(StreamTrack).ToArray();
        queue.Set(tracks, tracks[start < 0 ? Random.Shared.Next(tracks.Length) : Math.Min(start, tracks.Length - 1)]);
        SetSource("online:" + source, source, reopen);
        PlayChosen(queue.Current!);
    }

    private async Task Download(CatalogEntry[] rows, string what, string? playlist = null, string? cover = null,
        string? link = null, bool asAlbum = false)
    {
        if (server is not { } api || rows.Length == 0) return;
        if (api.LibraryOnly) throw new InvalidDataException(Lang.T("Dieser Server erlaubt nur die eigene Mediathek."));
        if (rows.Length > 1 && !await Confirm(Lang.F("{0} Titel auf den Server laden?", rows.Length), what + "\n\n" + Legal, Lang.T("Laden"))) return;
        var body = new Dictionary<string, object?>
        {
            ["songs"] = rows.Select(r => r.Data).ToArray(), ["skip_if_in_library"] = true,
            ["generate_m3u"] = playlist != null, ["as_album"] = asAlbum
        };
        if (playlist != null) body["playlist_name"] = playlist;
        if (cover != null) body["cover_url"] = cover;
        if (link != null) body["playlist_url"] = link;
        var result = await api.Post("api/download/batch", body, lifetime.Token);
        var count = result.Int("count", rows.Length);
        if (count > 0) Sent(rows);
        Message(Notice, count > 0
            ? (count == 1 ? Lang.T("Wird auf den Server geladen · ") + what : Lang.F("{0} Titel {0?wird:werden} auf den Server geladen · ", count) + what) + Lang.T(" · Fortschritt unter „Downloads“")
            : Lang.T("Das ist schon alles in deiner Mediathek."));
    }

    private async Task BuyLinks(string artist, string title, string album = "")
    {
        if (server is not { } api) return;
        var data = await api.Get($"api/buy?artist={Downtify.Q(artist)}&title={Downtify.Q(title)}&album={Downtify.Q(album)}", lifetime.Token);
        var panel = new StackPanel { Spacing = 4 };
        foreach (var (name, address) in Links(data.Obj("links")))
            panel.Children.Add(new HyperlinkButton { Content = name, NavigateUri = address });
        if (panel.Children.Count == 0) panel.Children.Add(new TextBlock { Text = Lang.T("Keine Angebote gefunden.") });
        await ShowDialog(Lang.T("Kaufen · ") + title, Scrolling(panel, 420), null, Lang.T("Schließen"));
    }

    // Verweise kommen als Liste oder als Zuordnung Name → Adresse.
    private static IEnumerable<(string Name, Uri Address)> Links(JsonElement links)
    {
        IEnumerable<(string, string)> rows = links.ValueKind switch
        {
            JsonValueKind.Object => links.EnumerateObject().Select(p => (p.Name,
                p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.Str("url"))),
            JsonValueKind.Array => links.EnumerateArray().Select(x => (x.Str("name", x.Str("label", x.Str("store"))), x.Str("url"))),
            _ => []
        };
        foreach (var (name, url) in rows)
            if (Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme is "https" or "http")
                yield return (name, address);
    }

    // Titel aus dem Netz als Zeilen: anklicken spielt, rechts laden oder in die Warteschlange.
    // ahead: So viele davon holt der Server vorab.
    private void OnlineSongs(PageKit kit, CatalogEntry[] rows, string source, Action? reopen, bool numbered = false, int ahead = Prefetch.PerList)
    {
        if (rows.Length == 0) return;
        WishAhead(rows, ahead);
        var card = kit.Card();
        for (var i = 0; i < rows.Length; i++)
        {
            var (entry, position) = (rows[i], i);
            var known = Known(entry);
            var cover = Playable(kit.Cover(entry.Cover ?? null, entry.Name, 46), () => PlayEntries(rows, position, source, reopen));
            Button? here = null;
            if (known != null)
            {
                here = new Button { Content = ServerMark(), Style = (Style)Application.Current.Resources["IconButton"], VerticalAlignment = VerticalAlignment.Center };
                Label(here, ServerHint(entry, known));
                here.Click += (_, _) => PlayEntries(rows, position, source, reopen);
            }
            var more = kit.Menu(EntryMenu(entry));
            AddFavoriteItem((MenuFlyout)more.Flyout, entry, 2);
            var row = kit.LinkedRow(card, (numbered ? position + 1 + ".  " : "") + entry.Name, Tagged(ByLine(Names(entry), entry.Album), known), cover,
                () => { PlayEntries(rows, position, source, reopen); return Task.CompletedTask; },
                entry.Duration > 0 ? kit.Value(Track.Clock(entry.Duration)) : null,
                here ?? ServerButton(entry).Button,
                EntryHeart(entry).Button,
                more);
            var (title, button) = PageKit.Head(row);
            MarkWhenRunning(row, entry, title, button, CoverSign(cover));
        }
    }

    private (string, Func<Task>)[] EntryMenu(CatalogEntry entry) =>
    [
        (Lang.T("Als Nächstes spielen"), () => { AddQueue(StreamTrack(entry), true); return Task.CompletedTask; }),
        (Lang.T("In die Warteschlange"), () => { AddQueue(StreamTrack(entry), false); return Task.CompletedTask; }),
        (Lang.T("Link zum Teilen kopieren"), () => ShareTrack(entry.ToTrack())),
        (Lang.T("Zum Künstler"), () => { Open(ArtistView(null, entry.By.Split(',')[0].Trim())); return Task.CompletedTask; }),
        (Lang.T("Ähnliche Titel"), () => { Open(SimilarPage(entry.By.Split(',')[0].Trim(), entry.Name)); return Task.CompletedTask; }),
        (Lang.T("Kaufen"), () => BuyLinks(entry.By, entry.Name, entry.Album)),
        .. BlockEntry(Names(entry).FirstOrDefault()) is { } block ? [block] : Array.Empty<(string, Func<Task>)>()
    ];

    // Die Reihe fasst höchstens 40 Cover; was nicht auf den ersten Blick passt, steht zusätzlich auf einer eigenen Seite.
    private void ReleaseRail(PageKit kit, string artist, string title, JsonElement[] releases)
    {
        UIElement[] actions = releases.Length <= 8 ? [] :
            [kit.Button(Lang.F("Alle {0} anzeigen", releases.Length), () => { Open(ReleasesView(artist, title, releases)); return Task.CompletedTask; })];
        kit.Rail(title, releases.Select(AlbumTile), actions);
    }

    private View ReleasesView(string artist, string title, JsonElement[] releases) => new("Discover", kit =>
    {
        kit.Title(title, Lang.F("{0} {0?Veröffentlichung:Veröffentlichungen}", releases.Length), artist.ToUpperInvariant());
        kit.Wall(releases.Select(AlbumTile));
        return Task.CompletedTask;
    });

    private Tile AlbumTile(JsonElement album)
    {
        var url = album.Str("url");
        var name = album.Str("name");
        var by = album.Str("artist", string.Join(", ", album.Strings("artists")));
        var year = album.Str("year");
        var kind = album.Str("release_type");
        var names = album.Strings("artists") is { Length: > 0 } list && album.Str("artist").Length == 0 ? list : Names(by);
        return new Tile(name, string.Join(" · ", new[] { by, year, kind }.Where(x => x.Length > 0)), album.Str("cover_url"),
            () => { Open(LinkView(url)); return Task.CompletedTask; },
            async () => await PlayLink(url, name), OnServer: OnServer(name, by, kind),
            Line: names.Length > 0 ? ByLine(names, rest: string.Join(" · ", new[] { year, kind }.Where(x => x.Length > 0))) : null);
    }

    private bool InLibraryAlbum(string name, string artist)
    {
        var key = SongIndex.Fold(name);
        return albums.Any(a => SongIndex.Fold(a.Name) == key
            && (artist.Length == 0 || a.Subtitle.Contains(artist, StringComparison.OrdinalIgnoreCase) || artist.Contains(a.Subtitle, StringComparison.OrdinalIgnoreCase)));
    }

    private Tile ArtistTile(JsonElement artist)
    {
        var name = artist.Str("name");
        var id = artist.Str("deezer_id", artist.Str("source") == "youtube" ? "" : artist.Str("artist_id"));
        var fans = artist.Num("fans");
        var because = artist.Strings("because");
        return new Tile(name, because.Length > 0 ? Lang.F("Weil du {0} hörst", because[0]) : fans > 0 ? Lang.F("{0:N0} {0?Fan:Fans}", (long)fans) : Lang.T("Künstler"),
            artist.Str("cover_url", artist.Str("picture_url")),
            () => { Open(ArtistView(id.Length > 0 && id.All(char.IsDigit) ? id : null, name)); return Task.CompletedTask; }, Round: true,
            OnServer: FindArtist(name) != null,
            Context: BlockEntry(name) is { } block ? [(block.Label, "\uE8F8", block.Run)] : null);
    }

    private Tile PlaylistTile(JsonElement list)
    {
        var url = list.Str("url");
        var name = list.Str("name");
        var artist = list.Str("artist");
        return new Tile(name, list.Str("owner", artist), list.Str("cover_url"),
            () => { Open(LinkView(url)); return Task.CompletedTask; }, async () => await PlayLink(url, name),
            Line: artist.Length > 0 ? ByLine([artist]) : null);
    }

    private async Task PlayLink(string url, string name)
    {
        if (server is not { } api) return;
        Message(Notice, Lang.T("Wird geladen …"));
        var data = await api.Get("api/url/resolve?url=" + Downtify.Q(url), lifetime.Token);
        if (api != server) return;
        var rows = await FindOnServer(Listed(url, Entries(data.Items("tracks"))), lifetime.Token);
        Message(Notice);
        PlayEntries(rows, queue.Shuffle ? -1 : 0, name, () => Open(LinkView(url)));
    }

    // ---------- Suchfeld ----------

    private UIElement OnlineBox(string query)
    {
        // Die Breite begrenzt die Spalte, nicht das Raster: So bleibt das Feld bündig mit der Überschrift.
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 660 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox
        {
            PlaceholderText = Lang.T("Songs, Alben, Künstler oder einen Spotify-, YouTube-, Deezer- oder SoundCloud-Link einfügen"),
            Text = query, Padding = new Thickness(18, 11, 18, 9)
        }.Capsule();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, Lang.T("Online suchen"));
        var search = new PillButton { Content = Lang.T("Suchen"), Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(20, 0, 20, 0) };
        void Start() { if (box.Text.Trim().Length > 0) OpenOnline(box.Text.Trim()); }
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Start(); } };
        search.Click += (_, _) => Start();
        Grid.SetColumn(search, 1);
        grid.Children.Add(box);
        grid.Children.Add(search);
        return grid;
    }

    private void OpenOnline(string query)
    {
        if (IsLink(query)) Open(LinkView(query));
        else ShowSearch(query);
    }

    // ---------- Entdecken ----------

    private View DiscoverView() => new("Discover", async kit =>
    {
        kit.Title(Lang.T("Entdecken"), Lang.T("Charts und Empfehlungen. Alles hier kannst du sofort hören oder auf deinen Server laden."));
        kit.Add((FrameworkElement)OnlineBox(""));
        var profile = artists.Select(a => new { name = a.Name, tracks = a.Tracks.Length, liked = a.Tracks.Count(t => likes.Contains(t.Id)) }).ToArray();
        var savedTask = RefreshSaved(kit.Ct);
        var chartTask = Optional(kit.Api.Get("api/discover/chart?limit=30", kit.Ct), kit.Ct);
        var peopleTask = profile.Length > 0 ? Optional(kit.Api.Post("api/discover", new { library = profile }, kit.Ct), kit.Ct) : null;
        var records = albums.Take(60).Select(a => new { artist = a.Subtitle, title = a.Name }).ToArray();
        var moreTask = profile.Length > 0 ? Optional(kit.Api.Post("api/discover/collections/deezer",
            new Dictionary<string, object> { ["library"] = profile, ["albums"] = records, ["playlist_ids"] = Array.Empty<string>(), ["playlist_names"] = Array.Empty<string>() }, kit.Ct), kit.Ct) : null;
        await savedTask;
        kit.Add(Live(part => SavedRail(part, "")));
        var chart = await chartTask;
        var tracks = await FindOnServer(Allowed(Entries(chart.Items("tracks"))), kit.Ct);
        if (tracks.Length > 0)
        {
            kit.Heading(Lang.T("Aktuelle Charts"),
                kit.Button(Lang.T("Abspielen"), () => { PlayEntries(tracks, queue.Shuffle ? -1 : 0, "Charts", () => Open(DiscoverView())); return Task.CompletedTask; }, "\uF5B0", true),
                kit.Button(Lang.T("Alle zeigen"), () => { Open(ChartView(tracks)); return Task.CompletedTask; }));
            OnlineSongs(kit, tracks.Take(8).ToArray(), "Charts", () => Open(DiscoverView()), numbered: true, ahead: 1);
        }
        else kit.Note(Lang.T("Die Charts sind gerade nicht erreichbar. Der Server braucht dafür Internet."), true);
        // Die „Für dich“-Reihen brauchen am längsten: Ihr Platz steht schon, alles darunter wartet nicht auf sie.
        var own = new StackPanel { Spacing = 14, Visibility = Visibility.Collapsed };
        kit.Add(own);
        foreach (var row in OnlineLinks.Rows)
        {
            if (row.Title == Lang.T("Nach Genre")) GenreShelf(kit);
            var tiles = row.Lists.Select(PickedTile);
            // Die Charts von Deezer stehen bei den Top-Listen ganz vorn.
            if (row.Title == Lang.T("Top-Listen")) tiles = Charts.Select(ChartTile).Concat(tiles);
            kit.Rail(row.Title, tiles);
        }
        kit.Rail(Lang.T("Beliebte Playlists"), chart.Items("playlists").Select(PlaylistTile));
        kit.Rail(Lang.T("Beliebte Alben"), Unblocked(chart.Items("albums")).Select(AlbumTile));
        kit.Rail(Lang.T("Beliebte Künstler"), chart.Items("artists").Where(a => !Blocked(a.Str("name"))).Select(ArtistTile));
        if (peopleTask == null || moreTask == null) return;
        var forYou = new PageKit(this, own, kit.Api, kit.Ct);
        var people = await peopleTask;
        forYou.Rail(Lang.T("Für dich: Künstler"), people.Items("artists").Where(a => !Blocked(a.Str("name"))).Select(ArtistTile));
        own.Visibility = V(own.Children.Count > 0);
        var more = await moreTask;
        forYou.Rail(Lang.T("Für dich: Ähnliche Alben"), Unblocked(more.Items("albums")).Select(AlbumTile));
        forYou.Rail(Lang.T("Mehr von deinen Künstlern"), Unblocked(more.Items("more_albums")).Select(AlbumTile));
        own.Visibility = V(own.Children.Count > 0);
    });

    private Tile ChartTile(ChartList chart)
    {
        View Page() => TopView(chart, "Discover");
        return new Tile(chart.Name, "Deezer", null, () => { Open(Page()); return Task.CompletedTask; },
            () => PlayRows(api => TopRows(api, chart.Url, lifetime.Token), chart.Name, Page), Style: MixCovers.Chart(chart));
    }

    // Die Genre-Mixe mit dem Plus. Kommt ein Genre dazu oder geht eines, baut sich nur diese Reihe neu.
    private void GenreShelf(PageKit kit)
    {
        kit.Heading(Lang.T("Genre-Mixe"));
        var shelf = kit.Add(new StackPanel());
        void Draw()
        {
            shelf.Children.Clear();
            shelf.Children.Add(Arrows(GenreCards(() => "Discover")));
        }
        genresChanged = Draw;
        Draw();
    }

    // Fehlt ein Teil, bleibt der Rest der Seite trotzdem stehen.
    private static async Task<JsonElement> Optional(Task<JsonElement> request, CancellationToken ct)
    {
        try { return await request; }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is ApiException or JsonException
            || ex is System.Net.Http.HttpRequestException { StatusCode: not System.Net.HttpStatusCode.Unauthorized }) { return default; }
    }

    private View ChartView(CatalogEntry[] shown) => new("Discover", kit =>
    {
        // Wer seit dem Öffnen gesperrt wurde, fehlt beim nächsten Zeichnen.
        var tracks = Allowed(shown);
        kit.Title(Lang.T("Aktuelle Charts"), Lang.F("{0} Titel", tracks.Length));
        kit.Actions(
            kit.Play(() => PlayEntries(tracks, 0, "Charts", () => Open(ChartView(tracks)))),
            kit.Shuffle(() => { SetShuffle(true); PlayEntries(tracks, -1, "Charts", () => Open(ChartView(tracks))); }),
            kit.Button(Lang.T("Alle laden"), () => Download(tracks, Lang.T("Aktuelle Charts")), Icons.ToServer));
        OnlineSongs(kit, tracks, "Charts", () => Open(ChartView(tracks)), numbered: true);
        return Task.CompletedTask;
    });

    private View SimilarPage(string artist, string title) => new("Discover", async kit =>
    {
        kit.Title(Lang.T("Ähnlich wie ") + title).Children.Add(ByLine([artist], size: 14));
        var data = await kit.Api.Get($"api/similar/tracks?artist={Downtify.Q(artist)}&track={Downtify.Q(title)}&limit=30", kit.Ct);
        var rows = await FindOnServer(Allowed(Entries(data.Items("tracks"))), kit.Ct);
        if (rows.Length == 0) { kit.Note(Lang.T("Keine ähnlichen Titel gefunden.")); return; }
        kit.Actions(
            kit.Play(() => PlayEntries(rows, 0, Lang.T("Ähnlich wie ") + title, () => Open(SimilarPage(artist, title)))),
            kit.Button(Lang.T("Alle laden"), () => Download(rows, Lang.T("Ähnlich wie ") + title), Icons.ToServer));
        OnlineSongs(kit, rows, Lang.T("Ähnlich wie ") + title, () => Open(SimilarPage(artist, title)));
    });

    // ---------- Playlists bei Deezer ----------

    // Ohne Antwort von Deezer bleibt die übrige Suche vollständig.
    private static async Task<DeezerPlaylist[]> FindPlaylists(string query, CancellationToken ct)
    {
        try { return await DeezerSearch.Playlists(query, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is System.Net.Http.HttpRequestException or JsonException or OperationCanceledException) { return []; }
    }

    private Tile DeezerTile(DeezerPlaylist list)
    {
        var count = list.Tracks == 1 ? Lang.T("1 Titel") : list.Tracks + Lang.T(" Titel");
        return new Tile(list.Name, list.Owner.Length > 0 ? count + " · " + list.Owner : count, list.Cover,
            () => { Open(LinkView(list.Url)); return Task.CompletedTask; }, async () => await PlayLink(list.Url, list.Name));
    }

    // ---------- Album, Playlist oder Künstler aus einem Link ----------

    private View LinkView(string url) => new("Discover", async kit =>
    {
        // Für „Merken“ oder „Gemerkt“ im Kopf.
        var savedTask = RefreshSaved(kit.Ct);
        var data = await kit.Api.Get("api/url/resolve?url=" + Downtify.Q(url), kit.Ct);
        await savedTask;
        var kind = data.Str("kind");
        var name = data.Str("name", Lang.T("Ohne Namen"));
        var cover = data.Str("cover_url");
        var rows = await FindOnServer(Listed(url, Entries(data.Items("tracks"))), kit.Ct);
        var releases = data.Items("albums");
        if (kind == "artist")
        {
            kit.Hero(Lang.T("KÜNSTLER"), name, data.Str("subtitle"), cover, true,
                kit.Button(Lang.T("Beobachten"), () => AddWatch(url, "artist", name), "\uE7B3", true),
                kit.Button(Lang.T("Alle Veröffentlichungen laden"), () => DownloadReleases(name, releases.Select(a => a.Str("url")).ToArray()), Icons.ToServer, enabled: releases.Length > 0));
            var top = await Optional(kit.Api.Get("api/artists/top_songs/url?url=" + Downtify.Q(url), kit.Ct), kit.Ct);
            var songs = await FindOnServer(Entries(top.Items("songs")), kit.Ct);
            if (songs.Length > 0)
            {
                kit.Heading(Lang.T("Beliebte Titel"), kit.Button(Lang.T("Abspielen"), () => { PlayEntries(songs, 0, name, () => Open(LinkView(url))); return Task.CompletedTask; }, "\uF5B0", true));
                OnlineSongs(kit, songs, name, () => Open(LinkView(url)));
            }
            ReleaseRail(kit, name, Lang.T("Veröffentlichungen"), releases);
            return;
        }
        var label = kind switch { "album" => "ALBUM", "playlist" => "PLAYLIST", _ => Lang.T("TITEL") };
        var owned = OnServerCount(rows) is var have && have > 0 ? have + Lang.T(" auf deinem Server") : "";
        var subtitle = string.Join(" · ", new[] { data.Str("subtitle"), data.Str("year"), rows.Length == 1 ? Lang.T("1 Titel") : rows.Length + Lang.T(" Titel"), owned }.Where(x => x.Length > 0));
        var actions = new List<UIElement>
        {
            kit.Play(() => PlayEntries(rows, queue.Shuffle ? -1 : 0, name, () => Open(LinkView(url))), rows.Length > 0),
            kit.Shuffle(() => { SetShuffle(true); PlayEntries(rows, -1, name, () => Open(LinkView(url))); }, rows.Length > 1),
            kit.Button(kind == "track" ? Lang.T("Laden") : Lang.T("Alles laden"),
                () => kind == "playlist" ? Download(rows, name, name, cover.Length > 0 ? cover : null, url) : Download(rows, name, asAlbum: kind == "album"),
                Icons.ToServer, enabled: rows.Length > 0)
        };
        if (kind == "playlist") actions.Add(kit.Button(Lang.T("Beobachten"), () => AddWatch(url, "playlist", name), "\uE7B3"));
        if (kind is "playlist" or "album" && Bookmarks != null && OnlineLinks.Normalize(url) is { } link)
            actions.Add(SaveButton(kit, new(link, name, cover.Length > 0 ? cover : rows.FirstOrDefault()?.Cover ?? "")));
        // Bei Alben und Titeln steht vorn der Künstler, bei Playlists nur, wer sie angelegt hat.
        var by = kind == "playlist" ? [] : Names(data.Str("subtitle"));
        var head = kit.Hero(label, name, by.Length > 0 ? "" : subtitle, cover.Length > 0 ? cover : rows.FirstOrDefault()?.Cover, false, actions.ToArray());
        if (by.Length > 0)
            head.Children.Insert(2, ByLine(by, rest: string.Join(" · ", new[] { data.Str("year"), rows.Length == 1 ? Lang.T("1 Titel") : rows.Length + Lang.T(" Titel"), owned }.Where(x => x.Length > 0)), size: 14));
        if (rows.Length == 0) kit.Note(Lang.T("Unter diesem Link wurden keine Titel gefunden."));
        OnlineSongs(kit, rows, name, () => Open(LinkView(url)), numbered: rows.Length > 1);
    });

    // Downtify kennt keine Gesamtausgabe, deshalb Veröffentlichung für Veröffentlichung.
    private async Task DownloadReleases(string artist, string[] urls)
    {
        if (server is not { } api || urls.Length == 0) return;
        if (!await Confirm(Lang.F("{0} {0?Veröffentlichung:Veröffentlichungen} laden?", urls.Length), Lang.T("Alle Alben und Singles von ") + artist + Lang.T(" kommen auf den Server. Schon vorhandene Titel werden übersprungen.\n\n") + Legal, Lang.T("Laden"))) return;
        int count = 0, failed = 0;
        for (var i = 0; i < urls.Length; i++)
        {
            Message(Notice, Lang.F("Wird vorbereitet · {0} von {1}", i + 1, urls.Length));
            try
            {
                var data = await api.Get("api/url/resolve?url=" + Downtify.Q(urls[i]), lifetime.Token);
                var rows = data.Items("tracks");
                if (rows.Length == 0) continue;
                var result = await api.Post("api/download/batch", new Dictionary<string, object>
                { ["songs"] = rows, ["skip_if_in_library"] = true, ["generate_m3u"] = false, ["as_album"] = true }, lifetime.Token);
                count += result.Int("count");
                if (result.Int("count") > 0) Sent(rows.Select(r => new CatalogEntry(r)));
            }
            catch (ApiException) { failed++; }
            if (api != server) return;
        }
        Message(Notice, Lang.F("{0} Titel {0?wird:werden} auf den Server geladen", count) + (failed > 0 ? Lang.F(" · {0} {0?Veröffentlichung:Veröffentlichungen} nicht erreichbar", failed) : ""));
    }

    private Task FindAlbumOnline(Shelf item) => FindAlbumOnline(item.Subtitle, item.Name);

    private async Task FindAlbumOnline(string artist, string album)
    {
        if (server is not { } api) return;
        var query = (artist + " " + album).Trim();
        var found = await api.Get($"api/finder/search?query={Downtify.Q(query)}&limit=15", lifetime.Token);
        if (api != server) return;
        var match = found.Items("albums").FirstOrDefault(a => a.Str("name").Equals(album, StringComparison.OrdinalIgnoreCase));
        if (match.Str("url") is { Length: > 0 } url) Open(LinkView(url));
        else ShowSearch(query);
    }
}
