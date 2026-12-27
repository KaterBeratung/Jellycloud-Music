using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Alles, was nicht auf dem Server liegt: entdecken, suchen, sofort anhören und direkt laden.
public sealed partial class MainWindow
{
    private const string Legal = "Nur für Inhalte, die du herunterladen darfst.";

    private static CatalogEntry[] Entries(IEnumerable<JsonElement> rows) =>
        rows.Where(r => r.ValueKind == JsonValueKind.Object).Select(r => new CatalogEntry(r)).ToArray();

    // ---------- Wiedergeben und Laden ----------

    private Track StreamTrack(CatalogEntry entry) => Known(entry) ?? entry.ToTrack();

    private void PlayEntries(CatalogEntry[] rows, int start, string source, Action? reopen)
    {
        if (rows.Length == 0) return;
        var tracks = rows.Select(StreamTrack).ToArray();
        queue.Set(tracks, tracks[start < 0 ? Random.Shared.Next(tracks.Length) : Math.Min(start, tracks.Length - 1)]);
        SetSource("online:" + source, source, reopen);
        StartTrack(queue.Current!);
    }

    private async Task Download(CatalogEntry[] rows, string what, string? playlist = null, string? cover = null,
        string? link = null, bool asAlbum = false)
    {
        if (server is not { } api || rows.Length == 0) return;
        if (api.LibraryOnly) throw new InvalidDataException("Dieser Server erlaubt nur die eigene Mediathek.");
        if (rows.Length > 1 && !await Confirm($"{rows.Length} Titel auf den Server laden?", what + "\n\n" + Legal, "Laden")) return;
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
        Message(Notice, count > 0
            ? (count == 1 ? "Wird geladen · " + what : $"{count} Titel werden geladen · " + what) + " · Fortschritt unter „Downloads“"
            : "Das ist schon alles in deiner Mediathek.");
    }

    private async Task BuyLinks(string artist, string title, string album = "")
    {
        if (server is not { } api) return;
        var data = await api.Get($"api/buy?artist={Downtify.Q(artist)}&title={Downtify.Q(title)}&album={Downtify.Q(album)}", lifetime.Token);
        var panel = new StackPanel { Spacing = 4 };
        foreach (var (name, address) in Links(data.Obj("links")))
            panel.Children.Add(new HyperlinkButton { Content = name, NavigateUri = address });
        if (panel.Children.Count == 0) panel.Children.Add(new TextBlock { Text = "Keine Angebote gefunden." });
        await ShowDialog("Kaufen · " + title, new ScrollViewer { Content = panel, MaxHeight = 420 }, null, "Schließen");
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
    private void OnlineSongs(PageKit kit, CatalogEntry[] rows, string source, Action? reopen, bool numbered = false)
    {
        if (rows.Length == 0) return;
        var card = kit.Card();
        for (var i = 0; i < rows.Length; i++)
        {
            var (entry, position) = (rows[i], i);
            var known = Known(entry);
            var cover = (FrameworkElement)kit.Cover(entry.Cover ?? null, entry.Name, 46);
            cover.Tapped += (_, _) => PlayEntries(rows, position, source, reopen);
            var subtitle = entry.By + (entry.Album.Length > 0 ? "  ·  " + entry.Album : "");
            var menu = new List<(string, Func<Task>)>
            {
                ("Als Nächstes spielen", () => { AddQueue(StreamTrack(entry), true); return Task.CompletedTask; }),
                ("In die Warteschlange", () => { AddQueue(StreamTrack(entry), false); return Task.CompletedTask; }),
                ("Zum Künstler", () => { Open(ArtistView(null, entry.By.Split(',')[0].Trim())); return Task.CompletedTask; }),
                ("Ähnliche Titel", () => { Open(SimilarPage(entry.By.Split(',')[0].Trim(), entry.Name)); return Task.CompletedTask; }),
                ("Kaufen", () => BuyLinks(entry.By, entry.Name, entry.Album))
            };
            kit.Row(card, (numbered ? position + 1 + ".  " : "") + entry.Name, subtitle, cover,
                () => { PlayEntries(rows, position, source, reopen); return Task.CompletedTask; },
                entry.Duration > 0 ? kit.Value(Track.Clock(entry.Duration)) : null,
                kit.Icon("\uE768", "Anhören", () => { PlayEntries(rows, position, source, reopen); return Task.CompletedTask; }),
                known != null ? kit.Icon("\uE73E", "In deiner Mediathek", () => { PlayEntries(rows, position, source, reopen); return Task.CompletedTask; })
                    : kit.Icon("\uE896", "Auf den Server laden", () => Download([entry], entry.Name)),
                kit.Menu(menu.ToArray()));
        }
    }

    private Tile AlbumTile(JsonElement album)
    {
        var url = album.Str("url");
        var name = album.Str("name");
        var by = album.Str("artist", string.Join(", ", album.Strings("artists")));
        var year = album.Str("year");
        var kind = album.Str("release_type");
        return new Tile(name, string.Join(" · ", new[] { by, year, kind }.Where(x => x.Length > 0)), album.Str("cover_url"),
            () => { Open(LinkView(url)); return Task.CompletedTask; },
            async () => await PlayLink(url, name), Badge: InLibraryAlbum(name, by) ? "In der Mediathek" : null);
    }

    private bool InLibraryAlbum(string name, string artist) =>
        albums.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            && (artist.Length == 0 || a.Subtitle.Contains(artist, StringComparison.OrdinalIgnoreCase) || artist.Contains(a.Subtitle, StringComparison.OrdinalIgnoreCase)));

    private Tile ArtistTile(JsonElement artist)
    {
        var name = artist.Str("name");
        var id = artist.Str("deezer_id", artist.Str("source") == "youtube" ? "" : artist.Str("artist_id"));
        var fans = artist.Num("fans");
        var because = artist.Strings("because");
        return new Tile(name, because.Length > 0 ? "Weil du " + because[0] + " hörst" : fans > 0 ? $"{fans:N0} Fans" : "Künstler",
            artist.Str("cover_url", artist.Str("picture_url")),
            () => { Open(ArtistView(id.Length > 0 && id.All(char.IsDigit) ? id : null, name)); return Task.CompletedTask; }, Round: true,
            Badge: FindArtist(name) != null ? "In der Mediathek" : null);
    }

    private Tile PlaylistTile(JsonElement list)
    {
        var url = list.Str("url");
        var name = list.Str("name");
        return new Tile(name, list.Str("owner", list.Str("artist")), list.Str("cover_url"),
            () => { Open(LinkView(url)); return Task.CompletedTask; }, async () => await PlayLink(url, name));
    }

    private async Task PlayLink(string url, string name)
    {
        if (server is not { } api) return;
        Message(Notice, "Wird geladen …");
        var data = await api.Get("api/url/resolve?url=" + Downtify.Q(url), lifetime.Token);
        if (api != server) return;
        var rows = Entries(data.Items("tracks"));
        Message(Notice);
        PlayEntries(rows, queue.Shuffle ? -1 : 0, name, () => Open(LinkView(url)));
    }

    // ---------- Suchfeld ----------

    private UIElement OnlineBox(string query)
    {
        var grid = new Grid { ColumnSpacing = 10, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox
        {
            PlaceholderText = "Songs, Alben, Künstler oder einen Spotify-, YouTube-, Deezer- oder SoundCloud-Link einfügen",
            Text = query, CornerRadius = new CornerRadius(22), Padding = new Thickness(18, 11, 18, 9)
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "Online suchen");
        var search = new PillButton { Content = "Suchen", Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(20, 0, 20, 0) };
        void Start() { if (box.Text.Trim().Length > 0) OpenOnline(box.Text.Trim()); }
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Start(); } };
        search.Click += (_, _) => Start();
        Grid.SetColumn(search, 1);
        grid.Children.Add(box);
        grid.Children.Add(search);
        return grid;
    }

    private void OpenOnline(string query) =>
        Open(query.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || query.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? LinkView(query) : OnlineSearchView(query));

    private FrameworkElement OnlineHint(string query)
    {
        var button = new PillButton
        {
            Content = "Auch außerhalb der Mediathek nach „" + query + "“ suchen", Style = (Style)Application.Current.Resources["Pill"],
            HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(20, 0, 20, 0), Margin = new Thickness(12, 0, 0, 0),
            MinHeight = 38, Height = 38
        };
        button.Click += (_, _) => OpenOnline(query);
        return button;
    }

    // ---------- Entdecken ----------

    private View DiscoverView() => new("Discover", async kit =>
    {
        kit.Title("Entdecken", "Charts und Empfehlungen. Alles hier kannst du sofort hören oder auf deinen Server laden.");
        kit.Add((FrameworkElement)OnlineBox(""));
        var profile = artists.Select(a => new { name = a.Name, tracks = a.Tracks.Length, liked = a.Tracks.Count(t => likes.Contains(t.Id)) }).ToArray();
        var chartTask = Optional(kit.Api.Get("api/discover/chart?limit=30", kit.Ct), kit.Ct);
        var peopleTask = profile.Length > 0 ? Optional(kit.Api.Post("api/discover", new { library = profile }, kit.Ct), kit.Ct) : null;
        var chart = await chartTask;
        var tracks = Entries(chart.Items("tracks"));
        if (tracks.Length > 0)
        {
            kit.Heading("Aktuelle Charts",
                kit.Button("Abspielen", () => { PlayEntries(tracks, queue.Shuffle ? -1 : 0, "Charts", () => Open(DiscoverView())); return Task.CompletedTask; }, "\uE768", true),
                kit.Button("Alle zeigen", () => { Open(ChartView(tracks)); return Task.CompletedTask; }));
            OnlineSongs(kit, tracks.Take(8).ToArray(), "Charts", () => Open(DiscoverView()), numbered: true);
        }
        else kit.Note("Die Charts sind gerade nicht erreichbar. Der Server braucht dafür Internet.", true);
        kit.Rail("Beliebte Alben", chart.Items("albums").Select(AlbumTile));
        kit.Rail("Beliebte Künstler", chart.Items("artists").Select(ArtistTile));
        kit.Rail("Beliebte Playlists", chart.Items("playlists").Select(PlaylistTile));
        if (peopleTask != null)
        {
            var people = await peopleTask;
            kit.Rail("Für dich: Künstler", people.Items("artists").Select(ArtistTile));
        }
        if (profile.Length == 0) return;
        var records = albums.Take(60).Select(a => new { artist = a.Subtitle, title = a.Name }).ToArray();
        var more = await Optional(kit.Api.Post("api/discover/collections/deezer",
            new Dictionary<string, object> { ["library"] = profile, ["albums"] = records, ["playlist_ids"] = Array.Empty<string>(), ["playlist_names"] = Array.Empty<string>() }, kit.Ct), kit.Ct);
        kit.Rail("Für dich: Ähnliche Alben", more.Items("albums").Select(AlbumTile));
        kit.Rail("Mehr von deinen Künstlern", more.Items("more_albums").Select(AlbumTile));
        kit.Rail("Passende Playlists", more.Items("playlists").Select(PlaylistTile));
    });

    // Fehlt ein Teil, bleibt der Rest der Seite trotzdem stehen.
    private static async Task<JsonElement> Optional(Task<JsonElement> request, CancellationToken ct)
    {
        try { return await request; }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is ApiException or JsonException
            || ex is System.Net.Http.HttpRequestException { StatusCode: not System.Net.HttpStatusCode.Unauthorized }) { return default; }
    }

    private View ChartView(CatalogEntry[] tracks) => new("Discover", kit =>
    {
        kit.Title("Aktuelle Charts", tracks.Length + " Titel");
        kit.Actions(
            kit.Button("Abspielen", () => { PlayEntries(tracks, 0, "Charts", () => Open(ChartView(tracks))); return Task.CompletedTask; }, "\uE768", true),
            kit.Button("Zufällig", () => { SetShuffle(true); PlayEntries(tracks, -1, "Charts", () => Open(ChartView(tracks))); return Task.CompletedTask; }, "\uE8B1"),
            kit.Button("Alle laden", () => Download(tracks, "Aktuelle Charts"), "\uE896"));
        OnlineSongs(kit, tracks, "Charts", () => Open(ChartView(tracks)), numbered: true);
        return Task.CompletedTask;
    });

    private View SimilarPage(string artist, string title) => new("Discover", async kit =>
    {
        kit.Title("Ähnlich wie " + title, artist);
        var data = await kit.Api.Get($"api/similar/tracks?artist={Downtify.Q(artist)}&track={Downtify.Q(title)}&limit=30", kit.Ct);
        var rows = Entries(data.Items("tracks"));
        if (rows.Length == 0) { kit.Note("Keine ähnlichen Titel gefunden."); return; }
        kit.Actions(
            kit.Button("Abspielen", () => { PlayEntries(rows, 0, "Ähnlich wie " + title, () => Open(SimilarPage(artist, title))); return Task.CompletedTask; }, "\uE768", true),
            kit.Button("Alle laden", () => Download(rows, "Ähnlich wie " + title), "\uE896"));
        OnlineSongs(kit, rows, "Ähnlich wie " + title, () => Open(SimilarPage(artist, title)));
    });

    // ---------- Online-Suche ----------

    private View OnlineSearchView(string query) => new("Discover", async kit =>
    {
        kit.Title("Suche: " + query, "Treffer außerhalb deiner Mediathek", "ONLINE");
        kit.Add((FrameworkElement)OnlineBox(query));
        var finder = await Optional(kit.Api.Get($"api/finder/search?query={Downtify.Q(query)}&limit=25", kit.Ct), kit.Ct);
        var songs = Entries(finder.Items("songs"));
        kit.Rail("Künstler", finder.Items("artists").Select(ArtistTile));
        if (songs.Length > 0)
        {
            kit.Heading("Songs");
            OnlineSongs(kit, songs.Take(10).ToArray(), "Suche „" + query + "“", () => Open(OnlineSearchView(query)));
        }
        kit.Rail("Alben, Singles und EPs", finder.Items("albums").Select(AlbumTile));
        var video = await kit.Api.SearchCatalog(query, kit.Ct);
        if (video.Length > 0)
        {
            kit.Heading("Auf YouTube Music");
            OnlineSongs(kit, video.Take(12).ToArray(), "Suche „" + query + "“", () => Open(OnlineSearchView(query)));
        }
        if (songs.Length == 0 && video.Length == 0) kit.Note("Nichts gefunden.");
    });

    // ---------- Album, Playlist oder Künstler aus einem Link ----------

    private View LinkView(string url) => new("Discover", async kit =>
    {
        var data = await kit.Api.Get("api/url/resolve?url=" + Downtify.Q(url), kit.Ct);
        var kind = data.Str("kind");
        var name = data.Str("name", "Ohne Namen");
        var cover = data.Str("cover_url");
        var rows = Entries(data.Items("tracks"));
        var releases = data.Items("albums");
        if (kind == "artist")
        {
            kit.Hero("KÜNSTLER", name, data.Str("subtitle"), cover, true,
                kit.Button("Beobachten", () => AddWatch(url, "artist", name), "\uE7B3", true),
                kit.Button("Alle Veröffentlichungen laden", () => DownloadReleases(name, releases.Select(a => a.Str("url")).ToArray()), "\uE896", enabled: releases.Length > 0));
            var top = await Optional(kit.Api.Get("api/artists/top_songs/url?url=" + Downtify.Q(url), kit.Ct), kit.Ct);
            var songs = Entries(top.Items("songs"));
            if (songs.Length > 0)
            {
                kit.Heading("Beliebte Titel", kit.Button("Abspielen", () => { PlayEntries(songs, 0, name, () => Open(LinkView(url))); return Task.CompletedTask; }, "\uE768", true));
                OnlineSongs(kit, songs.Take(20).ToArray(), name, () => Open(LinkView(url)));
            }
            kit.Rail("Veröffentlichungen", releases.Select(AlbumTile));
            return;
        }
        var label = kind switch { "album" => "ALBUM", "playlist" => "PLAYLIST", _ => "TITEL" };
        var subtitle = string.Join(" · ", new[] { data.Str("subtitle"), data.Str("year"), rows.Length == 1 ? "1 Titel" : rows.Length + " Titel" }.Where(x => x.Length > 0));
        var actions = new List<UIElement>
        {
            kit.Button("Abspielen", () => { PlayEntries(rows, queue.Shuffle ? -1 : 0, name, () => Open(LinkView(url))); return Task.CompletedTask; }, "\uE768", true, rows.Length > 0),
            kit.Button("Zufällig", () => { SetShuffle(true); PlayEntries(rows, -1, name, () => Open(LinkView(url))); return Task.CompletedTask; }, "\uE8B1", enabled: rows.Length > 1),
            kit.Button(kind == "track" ? "Laden" : "Alles laden",
                () => kind == "playlist" ? Download(rows, name, name, cover.Length > 0 ? cover : null, url) : Download(rows, name, asAlbum: kind == "album"),
                "\uE896", enabled: rows.Length > 0)
        };
        if (kind == "playlist") actions.Add(kit.Button("Beobachten", () => AddWatch(url, "playlist", name), "\uE7B3"));
        kit.Hero(label, name, subtitle, cover.Length > 0 ? cover : rows.FirstOrDefault()?.Cover, false, actions.ToArray());
        if (rows.Length == 0) kit.Note("Unter diesem Link wurden keine Titel gefunden.");
        OnlineSongs(kit, rows, name, () => Open(LinkView(url)), numbered: rows.Length > 1);
    });

    // Downtify kennt keine Gesamtausgabe, deshalb Veröffentlichung für Veröffentlichung.
    private async Task DownloadReleases(string artist, string[] urls)
    {
        if (server is not { } api || urls.Length == 0) return;
        if (!await Confirm($"{urls.Length} Veröffentlichungen laden?", "Alle Alben und Singles von " + artist + " kommen auf den Server. Schon vorhandene Titel werden übersprungen.\n\n" + Legal, "Laden")) return;
        int count = 0, failed = 0;
        for (var i = 0; i < urls.Length; i++)
        {
            Message(Notice, $"Wird vorbereitet · {i + 1} von {urls.Length}");
            try
            {
                var data = await api.Get("api/url/resolve?url=" + Downtify.Q(urls[i]), lifetime.Token);
                var rows = data.Items("tracks");
                if (rows.Length == 0) continue;
                var result = await api.Post("api/download/batch", new Dictionary<string, object>
                { ["songs"] = rows, ["skip_if_in_library"] = true, ["generate_m3u"] = false, ["as_album"] = true }, lifetime.Token);
                count += result.Int("count");
            }
            catch (ApiException) { failed++; }
            if (api != server) return;
        }
        Message(Notice, $"{count} Titel werden geladen" + (failed > 0 ? $" · {failed} Veröffentlichungen nicht erreichbar" : ""));
    }

    // ---------- Künstlerseite ----------

    private View ArtistView(string? id, string name) => new("Discover", async kit =>
    {
        var key = id;
        if (key == null)
        {
            var found = await kit.Api.Get($"api/finder/search?query={Downtify.Q(name)}&limit=10", kit.Ct);
            var match = found.Items("artists").FirstOrDefault(a => a.Str("name").Equals(name, StringComparison.OrdinalIgnoreCase));
            key = match.Str("artist_id");
        }
        if (key.Length == 0)
        {
            kit.Title(name, "Kein passender Künstler gefunden.", "KÜNSTLER");
            kit.Actions(kit.Button("Nach „" + name + "“ suchen", () => { Open(OnlineSearchView(name)); return Task.CompletedTask; }, "\uE721", true));
            return;
        }
        var data = await kit.Api.Get($"api/finder/artist?artist_id={Downtify.Q(key)}&lang=de", kit.Ct);
        var title = data.Str("name", name);
        var top = Entries(data.Items("top_songs"));
        var list = await Optional(kit.Api.Get("api/finder/artist/albums?artist_id=" + Downtify.Q(key), kit.Ct), kit.Ct);
        var releases = list.Items();
        void Again() => Open(ArtistView(key, title));
        var actions = new List<UIElement>
        {
            kit.Button("Abspielen", () => { PlayEntries(top, queue.Shuffle ? -1 : 0, title, Again); return Task.CompletedTask; }, "\uE768", true, top.Length > 0),
            kit.Button("Künstler-Radio", () => ArtistRadio(title), "\uEC05"),
            kit.Button("Beobachten", () => WatchArtist(title), "\uE7B3"),
            kit.Button("Alles laden", () => DownloadReleases(title, releases.Select(a => a.Str("url")).Where(u => u.Length > 0).ToArray()), "\uE896", enabled: releases.Length > 0)
        };
        if (FindArtist(title) is { } local) actions.Add(kit.Button("In der Mediathek", () => { Enter(local); return Task.CompletedTask; }, "\uE8F1"));
        var fans = data.Num("fans");
        kit.Hero("KÜNSTLER", title, fans > 0 ? $"{fans:N0} Fans  ·  {releases.Length} Veröffentlichungen" : "", data.Str("cover_url"), true, actions.ToArray());
        if (top.Length > 0)
        {
            kit.Heading("Beliebte Titel");
            OnlineSongs(kit, top, title, Again, numbered: true);
        }
        kit.Rail("Alben", releases.Where(a => a.Str("release_type") is "Album" or "").Select(AlbumTile));
        kit.Rail("Singles und EPs", releases.Where(a => a.Str("release_type") is "Single" or "EP").Select(AlbumTile));
        kit.Rail("Sampler", releases.Where(a => a.Str("release_type") == "Compilation").Select(AlbumTile));
        kit.Rail("Ähnliche Künstler", data.Items("related").Select(ArtistTile));
        var bio = data.Str("bio").Trim();
        if (bio.Length > 0)
        {
            kit.Heading("Über " + title);
            kit.Note(bio);
        }
    });

    private async Task FindAlbumOnline(Shelf item)
    {
        if (server is not { } api) return;
        var query = item.Subtitle + " " + item.Name;
        var found = await api.Get($"api/finder/search?query={Downtify.Q(query)}&limit=15", lifetime.Token);
        var match = found.Items("albums").FirstOrDefault(a => a.Str("name").Equals(item.Name, StringComparison.OrdinalIgnoreCase));
        Open(match.Str("url") is { Length: > 0 } url ? LinkView(url) : OnlineSearchView(query));
    }
}
