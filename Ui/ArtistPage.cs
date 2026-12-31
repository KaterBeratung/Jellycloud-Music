using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace JellycloudMusic;

// Die Künstlerseite nach dem Vorbild der großen Musik-Apps, in den Rundungen von Jellycloud:
// breites Bild mit großem Namen, runder Play-Knopf, „Beliebt“, Diskografie mit Filtern und Infokarte.
public sealed partial class MainWindow
{
    private readonly Dictionary<string, string> portraits = new(StringComparer.OrdinalIgnoreCase);
    private (string Page, FrameworkElement Anchor, Action? Play)? pinned;

    private static Brush Muted => (Brush)Application.Current.Resources["Muted"];

    // ---------- Seite eines Künstlers aus dem Netz ----------

    private View ArtistView(string? id, string name)
    {
        // Gewählter Filter und aufgeklappte Titel bleiben beim Zurückkommen erhalten.
        var filter = 0;
        var expanded = false;
        return new View("Discover", async kit =>
        {
            var key = id;
            if (key == null)
            {
                var found = await kit.Api.Get($"api/finder/search?query={Downtify.Q(name)}&limit=10", kit.Ct);
                var match = Music.Namesakes(found.Items("artists"), name, a => a.Str("name")).FirstOrDefault();
                key = match.Str("artist_id");
            }
            if (key.Length == 0)
            {
                kit.Title(name, Lang.T("Kein passender Künstler gefunden."), Lang.T("KÜNSTLER"));
                kit.Actions(kit.Button(Lang.F("Nach „{0}“ suchen", name), () => { ShowSearch(name); return Task.CompletedTask; }, "\uE721", true));
                return;
            }
            var data = await kit.Api.Get($"api/finder/artist?artist_id={Downtify.Q(key)}&lang=de", kit.Ct);
            var title = data.Str("name", name);
            var top = await FindOnServer(Entries(data.Items("top_songs")), kit.Ct);
            var list = await Optional(kit.Api.Get("api/finder/artist/albums?artist_id=" + Downtify.Q(key), kit.Ct), kit.Ct);
            var releases = list.Items();
            var fans = data.Num("fans");
            var cover = data.Str("cover_url") ?? "";
            void Again() => Open(ArtistView(key, title));
            void Play(int start) => PlayEntries(top, start, title, Again);

            kit.Add(Banner(title, string.Join("  ·  ", new[] { fans > 0 ? Lang.F("{0:N0} {0?Fan:Fans}", (long)fans) : "", releases.Length > 0 ? Lang.F("{0} {0?Veröffentlichung:Veröffentlichungen}", releases.Length) : "" }.Where(x => x.Length > 0)),
                Remote(cover, title)));

            var play = RoundPlay();
            play.IsEnabled = top.Length > 0;
            play.Click += (_, _) => Play(queue.Shuffle ? -1 : 0);
            var shuffle = BigIcon("\uE8B1", Lang.T("Zufällig abspielen"), () => { SetShuffle(true); Play(-1); });
            shuffle.IsEnabled = top.Length > 1;
            var watch = kit.Button(Lang.T("Beobachten"), () => WatchArtist(title));
            watch.Background = Ink(0, 0, 0, 0);
            watch.BorderBrush = Ink(255, 255, 255, 90);
            watch.BorderThickness = new Thickness(1);
            var extra = new List<(string, Func<Task>)>
            {
                (Lang.T("Künstler-Radio"), () => ArtistRadio(title)),
                (Lang.T("Alles auf den Server laden"), () => DownloadReleases(title, releases.Select(a => a.Str("url")).Where(u => u.Length > 0).ToArray()))
            };
            if (BlockEntry(title) is { } block) extra.Add(block);
            var actionRow = kit.Add(ActionRow(play, shuffle, watch, kit.Menu(extra.ToArray())));
            if (FindArtist(title) is { Tracks.Length: > 0 } local) kit.Add(OnServerRow(kit, local));
            Pin(title, actionRow, top.Length > 0 ? () => Play(queue.Shuffle ? -1 : 0) : null);

            WishAhead(top);
            if (top.Length > 0)
            {
                kit.Heading(Lang.T("Beliebt"));
                var lines = kit.Add(new StackPanel());
                var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Margin = new Thickness(12, -4, 0, 0) };
                var more = TextLink("");
                void Fill()
                {
                    lines.Children.Clear();
                    TrackLines(kit, lines, top, 0, expanded ? top.Length : 5, title, Again);
                    more.Content = expanded ? Lang.T("Weniger anzeigen") : Lang.T("Mehr anzeigen");
                }
                more.Click += (_, _) => { expanded = !expanded; Fill(); };
                if (top.Length > 5) links.Children.Add(more);
                var all = TextLink(Lang.T("Alle Titel"));
                all.Click += (_, _) => Open(ArtistSongsView(key, title, top));
                links.Children.Add(all);
                kit.Add(links);
                Fill();
            }

            if (releases.Length > 0) Discography(kit, title, releases, filter, chosen => filter = chosen);
            kit.Rail(Lang.T("Was anderen Fans gefällt"), data.Items("related").Where(a => !Blocked(a.Str("name"))).Select(ArtistTile));

            var bio = data.Str("bio").Trim();
            if (bio.Length > 0)
            {
                kit.Heading(Lang.T("Informationen"));
                kit.Add(AboutCard(title, fans, bio, cover));
            }
        });
    }

    // Eine Gesamtliste hat Deezer nicht: Die Suche liefert bis zu 300 Titel des Künstlers, alles Weitere steckt in den Alben.
    private View ArtistSongsView(string id, string name, CatalogEntry[] top) => new("Discover", async kit =>
    {
        const int Step = 60;
        var data = await kit.Api.Get($"api/finder/artist/songs?artist_id={Downtify.Q(id)}&name={Downtify.Q(name)}", kit.Ct);
        var rows = await FindOnServer(top.Concat(Entries(data.Items("songs")))
            .DistinctBy(e => (e.Name.ToUpperInvariant(), e.Album.ToUpperInvariant())).ToArray(), kit.Ct);
        void Again() => Open(ArtistSongsView(id, name, top));
        var have = OnServerCount(rows);
        kit.Title(Lang.T("Alle Titel"), Lang.F("{0} Titel", rows.Length) + "  ·  " + (have > 0 ? have + Lang.T(" auf deinem Server  ·  ") : "") + Lang.T("Beliebte zuerst"), name.ToUpperInvariant());
        var play = RoundPlay();
        play.IsEnabled = rows.Length > 0;
        play.Click += (_, _) => PlayEntries(rows, queue.Shuffle ? -1 : 0, name, Again);
        var shuffle = BigIcon("\uE8B1", Lang.T("Zufällig abspielen"), () => { SetShuffle(true); PlayEntries(rows, -1, name, Again); });
        shuffle.IsEnabled = rows.Length > 1;
        var actionRow = kit.Add(ActionRow(play, shuffle));
        Pin(name + Lang.T(" · Alle Titel"), actionRow, rows.Length > 0 ? () => PlayEntries(rows, queue.Shuffle ? -1 : 0, name, Again) : null);

        WishAhead(rows);
        var lines = kit.Add(new StackPanel());
        TrackLines(kit, lines, rows, 0, Step, name, Again);
        if (rows.Length <= Step) return;
        var shown = Step;
        var more = TextLink(Lang.T("Weitere Titel anzeigen"));
        more.Margin = new Thickness(12, 0, 0, 0);
        more.Click += (_, _) =>
        {
            TrackLines(kit, lines, rows, shown, shown + Step, name, Again);
            shown += Step;
            if (shown >= rows.Length) more.Visibility = Visibility.Collapsed;
        };
        kit.Add(more);
    });

    // ---------- Seite eines Künstlers aus der Mediathek ----------

    private StackPanel ArtistHead(Shelf item)
    {
        var panel = new StackPanel { Spacing = 18, Margin = new Thickness(12, 14, 12, 0) };
        var records = albums.Count(a => a.Tracks.Any(item.Tracks.Contains));
        var line = (item.Tracks.Length == 1 ? Lang.T("1 Titel") : item.Tracks.Length + Lang.T(" Titel"))
            + (records == 0 ? "" : Lang.F("  ·  {0} {0?Album:Alben}", records)) + Lang.T(" in deiner Mediathek");

        // Ein auf dem Server gespeichertes Foto geht vor. Sonst steht mit Verbindung zum Netz hier das Künstlerfoto,
        // ohne sie eines der eigenen Cover.
        var saved = artistPhotos.ContainsKey(item.Name);
        var known = portraits.TryGetValue(item.Name, out var address) && address.Length > 0;
        var picture = saved ? new Image { Stretch = Stretch.UniformToFill }
            : known ? Remote(address!, item.Name) : Picture(item.Art, item.Name);
        if (saved) picture.Loaded += (_, _) => ShowArtistPhoto(picture, item.Name, () => ShowCover(picture, item.Art));
        else if (!known) picture.Loaded += (_, _) => FindPortrait(item.Name, picture);
        panel.Children.Add(Banner(item.Name, line, picture));

        var play = headPlay = RoundPlay();
        play.IsEnabled = item.Tracks.Length > 0;
        play.Click += (s, e) =>
        {
            if (IsSource(SourceKey(item))) BarToggle(s, e);
            else PlayVisible(s, e);
        };
        var shuffle = BigIcon("\uE8B1", Lang.T("Zufällig abspielen"), () => ShuffleVisible(this, new RoutedEventArgs()));
        shuffle.IsEnabled = item.Tracks.Length > 0;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var action in HeadActions(item)) actions.Children.Add(action);
        // Wird es eng, rutschen die weiteren Aktionen in die nächste Zeile.
        var row = new WrapPanel { Spacing = 16, Centered = true };
        row.Children.Add(ActionRow(play, shuffle));
        row.Children.Add(actions);
        panel.Children.Add(row);
        panel.Children.Add(ListTools());
        Pin(item.Name, row, item.Tracks.Length > 0 ? () => PlayVisible(this, new RoutedEventArgs()) : null);
        MarkSource();
        return panel;
    }

    // Das Foto liegt unter dem Namen auf der Platte; so braucht der nächste Start weder Suche noch Netz.
    private async void FindPortrait(string name, Image picture)
    {
        if (server is not { LibraryOnly: false } api) return;
        try
        {
            var (bytes, renewed) = await ServerPicture(api, "portrait\n" + name, token => Portrait(api, name, token), lifetime.Token);
            // Ohne Foto bleibt das eigene Cover stehen.
            if (!PictureCache.IsPicture(bytes) || api != server) return;
            var bitmap = new BitmapImage { DecodePixelWidth = 600 };
            await SetPicture(bitmap, bytes);
            Drop(picture);
            Put(picture, bitmap);
            Renew(bitmap, renewed);
        }
        catch (Exception) when (!closed) { }
    }

    private async Task<byte[]> Portrait(Downtify api, string name, CancellationToken ct)
    {
        if (!portraits.TryGetValue(name, out var address))
        {
            var found = await api.Get($"api/finder/search?query={Downtify.Q(name)}&limit=5", ct);
            var match = Music.Namesakes(found.Items("artists"), name, a => a.Str("name")).FirstOrDefault();
            portraits[name] = address = match.Str("cover_url", match.Str("picture_url"));
        }
        return address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? await Download(address, ct) : [];
    }

    // ---------- Bausteine ----------

    private Image Remote(string url, string seed)
    {
        var image = new Image { Stretch = Stretch.UniformToFill };
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ShowWebCover(image, url, 600);
        else image.Source = Fallback(seed);
        return image;
    }

    // Kopf wie bei Alben und Playlists: das ganze Foto rund neben dem Namen. Ein quadratisches
    // Foto auf eine breite Fläche gezogen schnitt die Gesichter ab.
    private Grid Banner(string name, string line, Image picture)
    {
        var muted = Muted;
        var title = new TextBlock
        {
            Text = name, FontSize = 36, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextWrapping = TextWrapping.Wrap,
            MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 6 };
        text.Children.Add(new TextBlock
        {
            Text = Lang.T("KÜNSTLER"), FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 115, Foreground = muted
        });
        text.Children.Add(title);
        if (line.Length > 0) text.Children.Add(new TextBlock { Text = line, FontSize = 14, Foreground = muted, TextWrapping = TextWrapping.Wrap });
        var frame = new Border { Width = 200, Height = 200, CornerRadius = new CornerRadius(100), Background = Ink(30, 30, 38), Child = picture };
        var head = new Grid { ColumnSpacing = 26 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.Children.Add(frame);
        Grid.SetColumn(text, 1);
        head.Children.Add(text);
        head.SizeChanged += (_, e) =>
        {
            var width = e.NewSize.Width;
            var side = Math.Round(Math.Clamp(width * .22, 96, 220));
            title.FontSize = width < 640 ? 25 : 36;
            if (frame.Width == side) return;
            frame.Width = frame.Height = side;
            frame.CornerRadius = new CornerRadius(side / 2);
        };
        return head;
    }
    private static PillButton RoundPlay()
    {
        // Die versteckte Beschriftung braucht die Markierung der laufenden Quelle.
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new FontIcon { Glyph = "\uF5B0", FontSize = 20, Margin = new Thickness(2, 0, 0, 0) });
        content.Children.Add(new TextBlock { Visibility = Visibility.Collapsed });
        var button = new PillButton
        {
            Content = content, Width = 56, Height = 56, MinWidth = 0, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            Background = (Brush)Application.Current.Resources["Accent"], Foreground = Ink(21, 17, 39)
        };
        Label(button, Lang.T("Abspielen"));
        return button;
    }

    private static Button BigIcon(string glyph, string label, Action run)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 22 }, Style = (Style)Application.Current.Resources["IconButton"],
            Width = 48, Height = 48, CornerRadius = new CornerRadius(24)
        };
        Label(button, label);
        button.Click += (_, _) => run();
        return button.Press(1.12f, .9f);
    }

    private static StackPanel ActionRow(params UIElement[] elements)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(4, 2, 0, 0) };
        foreach (var element in elements)
        {
            if (element is FrameworkElement part) part.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(element);
        }
        return row;
    }

    private static HyperlinkButton TextLink(string label) => new()
    {
        Content = label, Foreground = Muted, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        Padding = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left
    };

    private void TrackLines(PageKit kit, Panel into, CatalogEntry[] rows, int from, int to, string source, Action? reopen)
    {
        for (var i = from; i < Math.Min(to, rows.Length); i++) into.Children.Add(TrackLine(kit, rows, i, source, reopen));
    }

    // Eine schmale Titelzeile: Nummer, Cover, Titel, Album, Länge. Die Knöpfe erscheinen beim Überfahren.
    private Grid TrackLine(PageKit kit, CatalogEntry[] rows, int position, string source, Action? reopen)
    {
        var entry = rows[position];
        void Play() => PlayEntries(rows, position, source, reopen);
        var names = Names(entry);
        var known = Known(entry);

        var grid = new Grid { ColumnSpacing = 12, MinHeight = 56, Padding = new Thickness(8), CornerRadius = new CornerRadius(16) };
        foreach (var width in new[] { 32d, 40, 0, 0, 44, 36, 36, 36 })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        grid.ColumnDefinitions[2].Width = new GridLength(3, GridUnitType.Star);
        grid.ColumnDefinitions[3].Width = new GridLength(2, GridUnitType.Star);
        void Place(FrameworkElement element, int column)
        {
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        var number = new Button
        {
            Content = new TextBlock { Text = (position + 1).ToString(), Foreground = Muted, FontSize = 13 }, Width = 32, Height = 36,
            Padding = new Thickness(0), Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
            VerticalAlignment = VerticalAlignment.Center
        };
        Label(number, Lang.F("{0} abspielen", entry.Name));
        number.Click += (_, _) => Play();
        Place(number, 0);
        Place(Playable(kit.Cover(entry.Cover, entry.Name, 40), Play), 1);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        var title = new TextBlock { Text = entry.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        text.Children.Add(title);
        text.Children.Add(Tagged(ByLine(names), known));
        Place(text, 2);
        // Wie in der Tabelle steht der Lautsprecher am Platz der Nummer.
        var count = number.Content;
        var speaker = PlayingIcon();
        MarkWhenRunning(grid, entry, title, number, playing => number.Content = playing ? speaker : count);

        var album = new LinkButton
        {
            Content = entry.Album, Style = (Style)Application.Current.Resources["Link"], FontSize = 13, VerticalAlignment = VerticalAlignment.Center
        };
        album.Click += (_, _) => ShowAlbum(names.FirstOrDefault() ?? "", entry.Album, false);
        Place(album, 3);
        var time = new TextBlock
        {
            Text = entry.Duration > 0 ? Track.Clock(entry.Duration) : "", Foreground = Muted, FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        };
        Place(time, 4);

        var hidden = new List<FrameworkElement>();
        Button Small(string glyph, string label, int column)
        {
            var button = new Button
            {
                Content = new FontIcon { Glyph = glyph, FontSize = 15 }, Style = (Style)Application.Current.Resources["IconButton"],
                Width = 36, Height = 36, Opacity = 0
            };
            Label(button, label);

            hidden.Add(button);
            Place(button, column);
            return button.Press(1.14f, .9f);
        }
        Action<bool>? over = null;
        if (known != null) Place(ServerMark(), 5);
        else
        {
            var load = ServerButton(entry, 15, quiet: true);
            load.Button.Width = load.Button.Height = 36;
            Place(load.Button, 5);
            over = load.Over;
        }
        var heart = EntryHeart(entry, quiet: true);
        Place(heart.Button, 6);
        var menu = new MenuFlyout();
        foreach (var (label, action) in EntryMenu(entry))
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => Run(action);
            menu.Items.Add(item);
        }
        AddFavoriteItem(menu, entry, 2);
        Small("\uE712", Lang.T("Titeloptionen"), 7).Flyout = menu;

        Hover.Whole(grid, Play);
        void Show(bool on) { foreach (var element in hidden) element.Opacity = on ? 1 : 0; over?.Invoke(on); heart.Over(on); }
        grid.PointerEntered += (_, _) => Show(true);
        grid.PointerExited += (_, _) => Show(false);
        grid.GotFocus += (_, _) => Show(true);
        grid.LostFocus += (_, _) => Show(false);

        grid.SizeChanged += (_, e) =>
        {
            var (wide, roomy) = (e.NewSize.Width >= 640, e.NewSize.Width >= 460);
            album.Visibility = V(wide);
            time.Visibility = V(roomy);
            // Schmal gehört der Platz dem Titel, die Nummer entfällt.
            number.Visibility = V(roomy);
            grid.ColumnSpacing = roomy ? 12 : 8;
            grid.ColumnDefinitions[0].Width = new GridLength(roomy ? 32 : 0);
            grid.ColumnDefinitions[3].Width = wide ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
            grid.ColumnDefinitions[4].Width = new GridLength(roomy ? 44 : 0);
        };
        return grid;
    }

    private void Discography(PageKit kit, string artist, JsonElement[] releases, int chosen, Action<int> keep)
    {
        // Was weder Single noch Sampler ist, zählt als Album, damit nichts fehlt.
        var groups = new (string Label, JsonElement[] Rows)[]
        {
            (Lang.T("Beliebt"), releases.OrderByDescending(a => a.Num("fans")).Take(20).ToArray()),
            (Lang.T("Alben"), releases.Where(a => a.Str("release_type") is not ("Single" or "EP" or "Compilation")).ToArray()),
            (Lang.T("Singles und EPs"), releases.Where(a => a.Str("release_type") is "Single" or "EP").ToArray()),
            (Lang.T("Sampler"), releases.Where(a => a.Str("release_type") == "Compilation").ToArray())
        }.Where(g => g.Rows.Length > 0).ToArray();
        chosen = Math.Clamp(chosen, 0, groups.Length - 1);

        var all = TextLink(Lang.T("Alle anzeigen"));
        all.Click += (_, _) =>
        {
            var (label, rows) = chosen == 0 ? (Lang.T("Diskografie"), releases) : groups[chosen];
            Open(ReleasesView(artist, label, rows));
        };
        kit.Heading(Lang.T("Diskografie"), all);
        var chips = kit.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 });
        var shelf = kit.Add(new Grid());

        void Show(int index, FocusState focus = FocusState.Unfocused)
        {
            chosen = index;
            keep(index);
            chips.Children.Clear();
            for (var i = 0; i < groups.Length; i++)
            {
                var own = i;
                var chip = Chip(groups[i].Label, i == index);
                chip.Click += (_, _) => Show(own, chip.FocusState);
                chips.Children.Add(chip);
                if (i == index && focus != FocusState.Unfocused) chip.Loaded += (_, _) => chip.Focus(focus);
            }
            shelf.Children.Clear();
            shelf.Children.Add(kit.Reel(groups[index].Rows.Select(ReleaseTile)));
            Motion.Enter(shelf, 10, 240);
        }
        Show(chosen);
    }

    private static PillButton Chip(string label, bool selected)
    {
        var (back, front) = selected ? ((Brush)Application.Current.Resources["Accent"], Ink(21, 17, 39)) : (Ink(255, 255, 255, 22), Ink(238, 237, 245));
        return new PillButton
        {
            Content = label, Height = 34, MinHeight = 0, Padding = new Thickness(14, 0, 14, 0), FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, BorderThickness = new Thickness(0), Background = back, Foreground = front
        };
    }

    // Auf der Künstlerseite steht der Name schon oben, darunter reichen Jahr und Art.
    private Tile ReleaseTile(JsonElement album) => AlbumTile(album) with
    {
        Subtitle = string.Join(" · ", new[] { album.Str("year"), album.Str("release_type") }.Where(x => x.Length > 0)),
        Line = null
    };

    private Grid AboutCard(string name, double fans, string bio, string cover)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 8 };
        if (fans > 0) text.Children.Add(new TextBlock { Text = Lang.F("{0:N0} {0?Fan:Fans}", (long)fans), FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = bio, TextWrapping = TextWrapping.Wrap, MaxLines = 4, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = Lang.T("Mehr lesen"), FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Brush)Application.Current.Resources["Accent"] });
        var frame = new Border { Width = 148, Height = 148, CornerRadius = new CornerRadius(16), Background = Ink(30, 30, 38), Child = Remote(cover, name) };
        var content = new Grid { ColumnSpacing = 20 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.Children.Add(frame);
        Grid.SetColumn(text, 1);
        content.Children.Add(text);
        content.SizeChanged += (_, e) => frame.Width = frame.Height = e.NewSize.Width < 520 ? 92 : 148;
        var card = new Button
        {
            Content = content, Background = Ink(255, 255, 255, 18),
            Padding = new Thickness(16), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(20),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, Lang.T("Über ") + name);
        card.Click += (_, _) => Run(() => ShowDialog(Lang.T("Über ") + name,
            Scrolling(new TextBlock { Text = bio, TextWrapping = TextWrapping.Wrap }, 440), null, Lang.T("Schließen")));
        card.Press(1.008f, .995f);
        var column = new Grid();
        column.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 780 });
        column.Children.Add(card);
        return column;
    }

    // ---------- Kopfzeile, die beim Scrollen mitläuft ----------

    // „anchor“ ist das Stück im Kopf der Seite, das der Leiste entspricht: Erst wenn es oben
    // hinausgescrollt ist, erscheint sie.
    private void Pin(string name, FrameworkElement anchor, Action? play = null)
    {
        pinned = (page, anchor, play);
        PinnedName.Text = name;
        PinnedPlay.Visibility = V(play != null);
        // Beim Zurückgehen steht die Seite schon weiter unten, bevor der Kopf im Fenster hängt.
        anchor.Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowPin);
        MarkSource();
        ShowPin();
    }

    private void Unpin()
    {
        pinned = null;
        ShowPin();
    }

    private void ShowPin()
    {
        var show = pinned is { } pin && pin.Page == page && pin.Anchor.IsLoaded && CurrentScroller() is { VerticalOffset: > 0 } scroller
            && pin.Anchor.TransformToVisual(scroller).TransformPoint(new Windows.Foundation.Point(0, pin.Anchor.ActualHeight)).Y < 8;
        if (show)
        {
            var back = BackBar.Visibility == Visibility.Visible;
            Grid.SetRow(Pinned, back ? 0 : 1);
            Pinned.Padding = new Thickness(back ? 78 : 30, 12, 30, 8);
            Pinned.HorizontalAlignment = back ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            Pinned.BorderThickness = new Thickness(0, 0, 0, back ? 0 : 1);
            Pinned.Background = back ? null : (Brush)Application.Current.Resources["PageBrush"];
        }
        Pinned.Visibility = V(show);
    }

    private void PinnedClick(object sender, RoutedEventArgs e) => pinned?.Play?.Invoke();
}
