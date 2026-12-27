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
    private Action? pinned;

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
            var fans = data.Num("fans");
            var cover = data.Str("cover_url") ?? "";
            void Again() => Open(ArtistView(key, title));
            void Play(int start) => PlayEntries(top, start, title, Again);

            kit.Add(Banner(title, string.Join("  ·  ", new[] { fans > 0 ? $"{fans:N0} Fans" : "", releases.Length > 0 ? releases.Length + " Veröffentlichungen" : "" }.Where(x => x.Length > 0)),
                Remote(cover, title)));

            var play = RoundPlay();
            play.IsEnabled = top.Length > 0;
            play.Click += (_, _) => Play(queue.Shuffle ? -1 : 0);
            var shuffle = BigIcon("\uE8B1", "Zufällig abspielen", () => { SetShuffle(true); Play(-1); });
            shuffle.IsEnabled = top.Length > 1;
            var watch = kit.Button("Beobachten", () => WatchArtist(title));
            watch.Background = Ink(0, 0, 0, 0);
            watch.BorderBrush = Ink(255, 255, 255, 90);
            watch.BorderThickness = new Thickness(1);
            var extra = new List<(string, Func<Task>)>
            {
                ("Künstler-Radio", () => ArtistRadio(title)),
                ("Alles laden", () => DownloadReleases(title, releases.Select(a => a.Str("url")).Where(u => u.Length > 0).ToArray()))
            };
            if (FindArtist(title) is { } local) extra.Add(("In der Mediathek anzeigen", () => { Enter(local); return Task.CompletedTask; }));
            kit.Add(ActionRow(play, shuffle, watch, kit.Menu(extra.ToArray())));
            Pin(title, () => Play(queue.Shuffle ? -1 : 0), top.Length > 0);

            if (top.Length > 0)
            {
                kit.Heading("Beliebt");
                var lines = kit.Add(new StackPanel());
                var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Margin = new Thickness(12, -4, 0, 0) };
                var more = TextLink("");
                void Fill()
                {
                    lines.Children.Clear();
                    TrackLines(kit, lines, top, 0, expanded ? top.Length : 5, title, Again);
                    more.Content = expanded ? "Weniger anzeigen" : "Mehr anzeigen";
                }
                more.Click += (_, _) => { expanded = !expanded; Fill(); };
                if (top.Length > 5) links.Children.Add(more);
                var all = TextLink("Alle Titel");
                all.Click += (_, _) => Open(ArtistSongsView(key, title, top));
                links.Children.Add(all);
                kit.Add(links);
                Fill();
            }

            if (releases.Length > 0) Discography(kit, title, releases, filter, chosen => filter = chosen);
            kit.Rail("Was anderen Fans gefällt", data.Items("related").Select(ArtistTile));

            var bio = data.Str("bio").Trim();
            if (bio.Length > 0)
            {
                kit.Heading("Informationen");
                kit.Add(AboutCard(title, fans, bio, cover));
            }
        });
    }

    // Eine Gesamtliste hat Deezer nicht: Die Suche liefert bis zu 300 Titel des Künstlers, alles Weitere steckt in den Alben.
    private View ArtistSongsView(string id, string name, CatalogEntry[] top) => new("Discover", async kit =>
    {
        const int Step = 60;
        var data = await kit.Api.Get($"api/finder/artist/songs?artist_id={Downtify.Q(id)}&name={Downtify.Q(name)}", kit.Ct);
        var rows = top.Concat(Entries(data.Items("songs")))
            .DistinctBy(e => (e.Name.ToUpperInvariant(), e.Album.ToUpperInvariant())).ToArray();
        void Again() => Open(ArtistSongsView(id, name, top));
        kit.Title("Alle Titel", rows.Length + " Titel  ·  Beliebte zuerst", name.ToUpperInvariant());
        var play = RoundPlay();
        play.IsEnabled = rows.Length > 0;
        play.Click += (_, _) => PlayEntries(rows, queue.Shuffle ? -1 : 0, name, Again);
        var shuffle = BigIcon("\uE8B1", "Zufällig abspielen", () => { SetShuffle(true); PlayEntries(rows, -1, name, Again); });
        shuffle.IsEnabled = rows.Length > 1;
        kit.Add(ActionRow(play, shuffle));
        Pin(name + " · Alle Titel", () => PlayEntries(rows, queue.Shuffle ? -1 : 0, name, Again), rows.Length > 0);

        var lines = kit.Add(new StackPanel());
        TrackLines(kit, lines, rows, 0, Step, name, Again);
        if (rows.Length <= Step) return;
        var shown = Step;
        var more = TextLink("Weitere Titel anzeigen");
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
        var panel = new StackPanel { Spacing = 18, Margin = new Thickness(12, 4, 12, 0) };
        var records = albums.Count(a => a.Tracks.Any(item.Tracks.Contains));
        var line = (item.Tracks.Length == 1 ? "1 Titel" : item.Tracks.Length + " Titel")
            + (records == 0 ? "" : records == 1 ? "  ·  1 Album" : $"  ·  {records} Alben") + " in deiner Mediathek";

        // Mit Verbindung zum Netz steht hier das Künstlerfoto, sonst eines der eigenen Cover.
        var known = portraits.TryGetValue(item.Name, out var address) && address.Length > 0;
        var picture = known ? Remote(address!, item.Name) : Picture(item.Art, item.Name);
        if (!known) picture.Loaded += (_, _) => FindPortrait(item.Name, picture);
        panel.Children.Add(Banner(item.Name, line, picture));

        var play = headPlay = RoundPlay();
        play.IsEnabled = item.Tracks.Length > 0;
        play.Click += (s, e) =>
        {
            if (IsSource(SourceKey(item))) Toggle(s, e);
            else PlayVisible(s, e);
        };
        var shuffle = BigIcon("\uE8B1", "Zufällig abspielen", () => ShuffleVisible(this, new RoutedEventArgs()));
        shuffle.IsEnabled = item.Tracks.Length > 0;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var action in HeadActions(item)) actions.Children.Add(action);
        // Wird es eng, rutschen die weiteren Aktionen in die nächste Zeile.
        var row = new WrapPanel { Spacing = 16 };
        row.Children.Add(ActionRow(play, shuffle));
        row.Children.Add(actions);
        panel.Children.Add(row);
        panel.Children.Add(ListFilter());
        Pin(item.Name, () => PlayVisible(this, new RoutedEventArgs()), item.Tracks.Length > 0);
        MarkSource();
        return panel;
    }

    private async void FindPortrait(string name, Image picture)
    {
        if (server is not { LibraryOnly: false } api) return;
        if (!portraits.TryGetValue(name, out var address))
        {
            try
            {
                var found = await api.Get($"api/finder/search?query={Downtify.Q(name)}&limit=5", lifetime.Token);
                var match = found.Items("artists").FirstOrDefault(a => a.Str("name").Equals(name, StringComparison.OrdinalIgnoreCase));
                address = match.Str("cover_url", match.Str("picture_url"));
            }
            // Ohne Foto bleibt das eigene Cover stehen.
            catch (Exception ex) when (ex is ApiException or HttpRequestException or OperationCanceledException or JsonException) { return; }
            portraits[name] = address;
        }
        if (!address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        UnloadCover(picture, new RoutedEventArgs());
        picture.Source = new BitmapImage(new Uri(address)) { DecodePixelWidth = 1000 };
    }

    // ---------- Bausteine ----------

    private static Image Remote(string url, string seed)
    {
        var image = new Image { Stretch = Stretch.UniformToFill };
        image.Source = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? new BitmapImage(new Uri(url)) { DecodePixelWidth = 1000 } : Fallback(seed);
        image.ImageOpened += (_, _) => Motion.FadeIn(image, 420);
        return image;
    }

    // Ein quadratisches Foto füllt eine breite Fläche. Ausgeschnitten wird etwas oberhalb der Mitte, dort sind meist die Gesichter.
    private static Canvas Framed(Image picture)
    {
        var canvas = new Canvas();
        canvas.Children.Add(picture);
        canvas.SizeChanged += (_, e) =>
        {
            var (width, height) = (e.NewSize.Width, e.NewSize.Height);
            var side = Math.Max(width, height);
            picture.Width = picture.Height = side;
            Canvas.SetLeft(picture, (width - side) / 2);
            Canvas.SetTop(picture, (height - side) * .3);
            canvas.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) };
        };
        return canvas;
    }

    private static Border Shade(double from)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 8, 8, 10), Offset = from });
        brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(225, 8, 8, 10), Offset = 1 });
        return new Border { Background = brush };
    }

    private Border Banner(string name, string line, Image picture)
    {
        var title = new TextBlock
        {
            Text = name, FontSize = 58, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextWrapping = TextWrapping.Wrap,
            MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 66
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 26, 22), Spacing = 4 };
        text.Children.Add(title);
        if (line.Length > 0) text.Children.Add(new TextBlock { Text = line, FontSize = 14, Foreground = Ink(228, 226, 234), TextWrapping = TextWrapping.Wrap });
        var layers = new Grid();
        layers.Children.Add(Framed(picture));
        layers.Children.Add(Shade(.35));
        layers.Children.Add(text);
        var frame = new Border { Height = 320, CornerRadius = new CornerRadius(20), Background = Ink(30, 30, 38), Child = layers };
        frame.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 620;
            title.FontSize = narrow ? 34 : 58;
            title.LineHeight = narrow ? 40 : 66;
            var height = narrow ? 230 : 320;
            if (frame.Height != height) frame.Height = height;
        };
        return frame;
    }

    private static PillButton RoundPlay()
    {
        // Die versteckte Beschriftung braucht die Markierung der laufenden Quelle.
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new FontIcon { Glyph = "\uE768", FontSize = 20 });
        content.Children.Add(new TextBlock { Visibility = Visibility.Collapsed });
        var button = new PillButton
        {
            Content = content, Width = 56, Height = 56, MinWidth = 0, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            Background = (Brush)Application.Current.Resources["Accent"], Foreground = Ink(21, 17, 39)
        };
        Label(button, "Abspielen");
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

        var grid = new Grid { ColumnSpacing = 12, MinHeight = 56, Padding = new Thickness(6, 4, 6, 4), CornerRadius = new CornerRadius(12) };
        foreach (var width in new[] { 32d, 40, 0, 0, 44, 36, 36 })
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
        Label(number, entry.Name + " abspielen");
        number.Click += (_, _) => Play();
        Place(number, 0);
        Place(Playable(kit.Cover(entry.Cover, entry.Name, 40), Play), 1);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        text.Children.Add(new TextBlock { Text = entry.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(ByLine(names));
        Place(text, 2);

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
        if (Known(entry) != null)
        {
            var here = new FontIcon { Glyph = "\uE73E", FontSize = 15, Foreground = (Brush)Application.Current.Resources["Accent"] };
            Label(here, "In deiner Mediathek");
            Place(here, 5);
        }
        else
        {
            var load = Small("\uE896", "Auf den Server laden", 5);
            load.Click += (_, _) => Run(() => Download([entry], entry.Name), load);
        }
        var menu = new MenuFlyout();
        foreach (var (label, action) in EntryMenu(entry))
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => Run(action);
            menu.Items.Add(item);
        }
        Small("\uE712", "Titeloptionen", 6).Flyout = menu;

        Hover.Whole(grid, Play);
        void Show(bool on) { foreach (var element in hidden) element.Opacity = on ? 1 : 0; }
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
            ("Beliebt", releases.OrderByDescending(a => a.Num("fans")).Take(20).ToArray()),
            ("Alben", releases.Where(a => a.Str("release_type") is not ("Single" or "EP" or "Compilation")).ToArray()),
            ("Singles und EPs", releases.Where(a => a.Str("release_type") is "Single" or "EP").ToArray()),
            ("Sampler", releases.Where(a => a.Str("release_type") == "Compilation").ToArray())
        }.Where(g => g.Rows.Length > 0).ToArray();
        chosen = Math.Clamp(chosen, 0, groups.Length - 1);

        var all = TextLink("Alle anzeigen");
        all.Click += (_, _) =>
        {
            var (label, rows) = chosen == 0 ? ("Diskografie", releases) : groups[chosen];
            Open(ReleasesView(artist, label, rows));
        };
        kit.Heading("Diskografie", all);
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
        var (back, front) = selected ? (Ink(247, 247, 250), Ink(24, 22, 32)) : (Ink(255, 255, 255, 22), Ink(238, 237, 245));
        var chip = new PillButton
        {
            Content = label, Height = 34, MinHeight = 0, Padding = new Thickness(14, 0, 14, 0), FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, BorderThickness = new Thickness(0), Background = back, Foreground = front
        };
        // Beim Überfahren behält der Filter seine Farben, sonst würde der gewählte unlesbar.
        foreach (var state in new[] { "PointerOver", "Pressed" })
        {
            chip.Resources["ButtonBackground" + state] = selected ? back : Ink(255, 255, 255, 38);
            chip.Resources["ButtonForeground" + state] = front;
        }
        return chip;
    }

    // Auf der Künstlerseite steht der Name schon oben, darunter reichen Jahr und Art.
    private Tile ReleaseTile(JsonElement album) => AlbumTile(album) with
    {
        Subtitle = string.Join(" · ", new[] { album.Str("year"), album.Str("release_type") }.Where(x => x.Length > 0)),
        Line = null
    };

    private Grid AboutCard(string name, double fans, string bio, string cover)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 26, 24), Spacing = 6, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        if (fans > 0) text.Children.Add(new TextBlock { Text = $"{fans:N0} Fans", FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = bio, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = "Mehr lesen", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Brush)Application.Current.Resources["Accent"] });
        var layers = new Grid();
        layers.Children.Add(Framed(Remote(cover, name)));
        layers.Children.Add(Shade(.1));
        layers.Children.Add(text);
        var card = new Button
        {
            Content = new Border { Height = 340, CornerRadius = new CornerRadius(20), Background = Ink(30, 30, 38), Child = layers },
            Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(20),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, "Über " + name);
        card.Click += (_, _) => Run(() => ShowDialog("Über " + name,
            new ScrollViewer { Content = new TextBlock { Text = bio, TextWrapping = TextWrapping.Wrap }, MaxHeight = 440 }, null, "Schließen"));
        card.Press(1.008f, .995f);
        var column = new Grid();
        column.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 780 });
        column.Children.Add(card);
        return column;
    }

    // ---------- Kopfzeile, die beim Scrollen mitläuft ----------

    private void Pin(string name, Action play, bool playable)
    {
        PinnedName.Text = name;
        PinnedPlay.IsEnabled = playable;
        pinned = play;
        ShowPin();
    }

    private void Unpin()
    {
        pinned = null;
        ShowPin();
    }

    private void ShowPin() => Pinned.Visibility = V(pinned != null && BackBar.Visibility == Visibility.Visible
        && CurrentScroller() is { VerticalOffset: > 330 });

    private void PinnedClick(object sender, RoutedEventArgs e) => pinned?.Invoke();
}
