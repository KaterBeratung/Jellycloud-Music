using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Kopf von Playlist, Album, Künstler und Podcast: großes Cover, Abspielen und die Aktionen mit Beschriftung.
public sealed partial class MainWindow
{
    private PillButton? headPlay;

    private StackPanel DetailHead(Shelf item)
    {
        if (item.Portrait) return ArtistHead(item);
        var panel = new StackPanel { Spacing = 18, Margin = new Thickness(12, 14, 12, 0) };
        var mixed = item.Mix is { } id ? FindMixData(id) : null;
        var room = Stage.ActualWidth;
        var size = Math.Clamp(room * .22, 96, 220);

        var hero = new Grid { ColumnSpacing = 26 };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        hero.Children.Add(HeadArt(item, size));
        var text = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var muted = (Brush)Application.Current.Resources["Muted"];
        text.Children.Add(new TextBlock
        {
            Text = item.List != null ? "PLAYLIST" : item.Podcast != null ? "PODCAST" : item.Portrait ? Lang.T("KÜNSTLER") : mixed is { IsRadio: true } ? "RADIO" : mixed?.Kind == MixKind.Genre ? Lang.T("GENRE-MIX") : item.Mix != null ? Lang.T("FÜR DICH GEMIXT") : "ALBUM",
            FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 115, Foreground = muted
        });
        text.Children.Add(new TextBlock
        {
            Text = item.Name, FontSize = room < 700 ? 25 : 36, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (item.Mix != null)
            text.Children.Add(new TextBlock { Text = item.Subtitle, Foreground = muted, TextWrapping = TextWrapping.Wrap });
        else if (item.List == null && item.Podcast == null && !item.Portrait && item.Art is { } art)
        {
            var link = new LinkButton
            {
                Content = art.Credit, Style = (Style)Application.Current.Resources["Link"], FontSize = 15,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            };
            link.Click += (_, _) => OpenArtist(art with { Artist = art.Credit }, link);
            text.Children.Add(link);
        }
        else if (item.List is { } list)
            text.Children.Add(new TextBlock { Text = list.Owner ?? (list.Mine ? server?.Current?.User ?? Lang.T("Diese Sitzung") : Lang.T("Geteilt")), Foreground = muted });
        else if (item.Podcast is { Author.Length: > 0 } show)
            text.Children.Add(new TextBlock { Text = show.Author, Foreground = muted });
        var seconds = item.Tracks.Sum(t => t.Duration);
        var count = item.Tracks.Length == 1 ? Lang.T("1 TITEL") : item.Tracks.Length + Lang.T(" TITEL");
        if (seconds > 0) count += "  (" + Track.Clock(seconds) + ")";
        if (mixed != null) count = mixed.Rhythm.ToUpper() + "  ·  " + count;
        if (item.List is { Visibility: not "private" } open) count += open.Visibility == "public" ? Lang.T("  ·  ÖFFENTLICH") : Lang.T("  ·  GETEILT");
        if (item.List == null && item.Mix == null && item.Art?.ReleaseDate is { Length: >= 4 } released) count += "  ·  " + released[..4];
        text.Children.Add(new TextBlock
        {
            Text = count, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 40,
            Margin = new Thickness(0, 8, 0, 0), Foreground = muted
        });
        Grid.SetColumn(text, 1);
        hero.Children.Add(text);
        panel.Children.Add(hero);

        var line = new WrapPanel { Spacing = 12, Centered = true };
        var play = headPlay = RoundPlay();
        play.IsEnabled = item.Tracks.Length > 0;
        play.Click += (s, e) =>
        {
            if (IsSource(SourceKey(item))) BarToggle(s, e);
            else PlayVisible(s, e);
        };
        var shuffle = BigIcon("\uE8B1", Lang.T("Zufällig abspielen"), () => ShuffleVisible(this, new RoutedEventArgs()));
        shuffle.IsEnabled = item.Tracks.Length > 0;
        var keep = IsAlbumOrList(item) && server != null && offline != null && item.Tracks.Length > 0;
        line.Children.Add(keep ? ActionRow(play, SaveButton(item), shuffle) : ActionRow(play, shuffle));
        if (item.Mix != null && CanSavePlaylist(item.Tracks))
            line.Children.Add(new PageKit(this, panel, server, lifetime.Token).Button(Lang.T("Als Playlist speichern"), () => SavePlaylist(item.Name, item.Tracks), "\uE710"));
        if (item.Mix != null && server is { LibraryOnly: false } && item.Tracks.Any(t => t.Stream != null))
            line.Children.Add(new PageKit(this, panel, server, lifetime.Token).Button(Lang.T("Neue Songs als Playlist laden"), () => DownloadFresh(item), Icons.ToServer));
        // Links nur Abspielen und Shuffle, rechts wenige Symbole. Alles Weitere steckt unter „Mehr“.
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var action in HeadActions(item)) actions.Children.Add(action);
        // Schmal stehen die Symbole unter den Knöpfen, auch wenn das Fenster erst später schmaler wird.
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.Children.Add(line);
        row.Children.Add(actions);
        void Place(bool wide)
        {
            Grid.SetColumnSpan(line, wide ? 1 : 2);
            line.VerticalAlignment = wide ? VerticalAlignment.Center : VerticalAlignment.Top;
            Grid.SetColumn(actions, wide ? 1 : 0);
            Grid.SetRow(actions, wide ? 0 : 1);
            Grid.SetColumnSpan(actions, wide ? 1 : 2);
            actions.HorizontalAlignment = wide ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            actions.Margin = new Thickness(0, wide ? 0 : 18, 0, 0);
        }
        Place(room >= 760);
        row.SizeChanged += (_, e) => Place(e.NewSize.Width >= 720);
        panel.Children.Add(row);

        panel.Children.Add(ListTools(IsAlbumOrList(item)));
        headNone = IsAlbumOrList(item)
            ? new TextBlock { Foreground = muted, Margin = new Thickness(4, 6, 0, 0), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap } : null;
        if (headNone != null) panel.Children.Add(headNone);
        Pin(item.Name, line, item.Tracks.Length == 0 ? null : () =>
        {
            if (IsSource(SourceKey(item))) BarToggle(this, new RoutedEventArgs());
            else PlayVisible(this, new RoutedEventArgs());
        });
        return panel;
    }

    // Das Feld auf der offenen Seite, für Strg+F und Esc.
    private TextBox? headFilter;
    private TextBlock? headNone;

    // Filtern und Sortieren stehen direkt über der Liste.
    private Grid ListTools(bool search = false)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(ListFilter(search));

        var label = headSortLabel = new TextBlock { Text = SortText(), FontSize = 13 };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(new FontIcon { Glyph = "\uE8CB", FontSize = 14 });
        content.Children.Add(label);
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        menu.Opening += SortOpening;
        var sort = new DropDownButton
        {
            Content = content, Flyout = menu, Height = 40, CornerRadius = new CornerRadius(20),
            BorderThickness = new Thickness(0), Background = Ink(255, 255, 255, 28)
        };
        sort.Resources["ButtonBackgroundPointerOver"] = Ink(255, 255, 255, 48);
        sort.Resources["ButtonBackgroundPressed"] = Ink(255, 255, 255, 38);
        Label(sort, Lang.T("Sortieren"));
        Grid.SetColumn(sort, 1);
        row.Children.Add(sort);
        // Schmal bleibt nur das Zeichen, damit das Filterfeld Platz hat.
        row.SizeChanged += (_, e) => label.Visibility = V(e.NewSize.Width >= 560);
        return row;
    }

    private TextBox ListFilter(bool search)
    {
        var filter = headFilter = new TextBox
        {
            PlaceholderText = search ? Lang.T("Suchen") : Lang.T("Nach Titel, Künstler oder Album filtern"),
            Padding = new Thickness(16, 10, 16, 8), MinHeight = 40, Text = Search.Text
        }.Capsule();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(filter, search ? Lang.T("In dieser Liste suchen") : Lang.T("In dieser Liste filtern"));
        if (search) ToolTipService.SetToolTip(filter, Lang.T("Titel, Künstler oder Album (Strg+F)"));
        filter.TextChanged += (_, _) =>
        {
            if (Search.Text == filter.Text) return;
            Search.Text = filter.Text;
            Filter();
        };
        return filter;
    }

    private Button Action(string glyph, string label, Action<Button> run)
    {
        var content = new StackPanel { Spacing = 5, MinWidth = 58 };
        content.Children.Add(Icons.Make(glyph, 18));
        content.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        var button = new Button
        {
            Content = content, Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(8, 8, 8, 6)
        };
        Label(button, label);
        button.Click += (_, _) => run(button);
        return button.Press(1.08f, .93f);
    }

    private static bool IsAlbumOrList(Shelf item) => item.List != null || item is { Podcast: null, Portrait: false, Mix: null };

    // Liegt die ganze Liste auf diesem PC, oder wird gerade daran gespeichert?
    private (bool All, bool Busy) Kept(Shelf item)
    {
        var own = item.Tracks.Where(t => t.InLibrary).ToArray();
        var all = offline is { } cache && own.Length > 0 && own.All(t => cache.Find(t) != null);
        return (all, !all && own.Any(t => saving.Contains(t.Id)));
    }

    // Neben „Abspielen“ auf Album und Playlist: Pfeil, Ring beim Speichern, Haken, wenn alles da ist.
    private Button SaveButton(Shelf item)
    {
        var button = BigIcon(Icons.ToPc, Icons.PcText, () => { if (!Kept(item).Busy) Run(() => StoreAll(item)); });
        Follow(button, () =>
        {
            var (all, busy) = Kept(item);
            var mark = new FontIcon { Glyph = all ? "\uE73E" : Icons.ToPc, FontSize = 22 };
            if (all) mark.Foreground = (Brush)Application.Current.Resources["Accent"];
            button.Content = busy ? Icons.Ring(22) : mark;
            Label(button, busy ? Lang.T("Wird auf diesem PC gespeichert …") : all ? Lang.T("Alles auf diesem PC gespeichert") : Icons.PcText);
        });
        return button;
    }

    // Beim Künstler und beim Mix steht dasselbe rechts bei den übrigen Aktionen.
    private Button OfflineAction(Shelf item)
    {
        var button = Action(Icons.ToPc, "Offline", _ => Run(() => StoreAll(item)));
        var content = (StackPanel)button.Content;
        Follow(button, () =>
        {
            var (all, busy) = Kept(item);
            content.Children[0] = busy ? Icons.Ring(18) : all ? SavedMark(18) : Icons.Make(Icons.ToPc, 18);
            Label(button, busy ? Lang.T("Wird auf diesem PC gespeichert …") : all ? Lang.T("Auf diesem PC gespeichert") : Icons.PcText);
        });
        return button;
    }

    private IEnumerable<Button> HeadActions(Shelf item)
    {
        if (item.List is { } list)
        {
            if (list.Writable) yield return Action("\uE710", Lang.T("Hinzufügen"), button => Run(() => AddSongs(list), button));
            if (list is { Mine: true, Liked: false }) yield return Action("\uE70F", Lang.T("Bearbeiten"), button => Run(() => EditList(list), button));
            if (Linked(list)) yield return Action("\uE72C", Lang.T("Neue Titel"), button => Run(() => CheckSource(list), button));
            if (server is { IsSubsonic: false } && !list.Mine && !list.Liked)
                yield return Action(list.Followed ? "\uE73E" : "\uE8FA", list.Followed ? Lang.T("Gefolgt") : Lang.T("Folgen"), button => Run(() => FollowList(list), button));
            if (ShareEntries(item).Any()) yield return Action("\uE72D", Lang.T("Teilen"), button => ShareMenu(item, button));
        }
        else if (item.Podcast is { } show)
            yield return Action("\uE713", Lang.T("Verwalten"), _ => Open(PodcastView(show.Id)));
        else if (item.Mix != null)
            yield return Action("\uE72D", Lang.T("Teilen"), _ => Run(() => ShareMix(item)));
        else if (server is { LibraryOnly: false })
        {
            if (item.Portrait)
            {
                yield return Action("\uE774", "Online", _ => Open(ArtistView(null, item.Name)));
                yield return Action("\uE7B3", Lang.T("Beobachten"), _ => Run(() => WatchArtist(item.Name)));
            }
            else
                yield return Action("\uE774", "Online", _ => Run(() => FindAlbumOnline(item)));
        }
        if (server != null && offline != null && item.Podcast == null && item.Tracks.Length > 0 && !IsAlbumOrList(item))
            yield return OfflineAction(item);
        if (OwnServer && item is { List: null, Podcast: null, Mix: null, Portrait: false } && Downtify.Deletable(item.Tracks).Length > 0)
            yield return Action("\uE762", Lang.T("Auswählen"), _ => StartSelection());
        yield return Action("\uE712", Lang.T("Mehr"), button => ShelfMenu(item, button));
    }

    // Bei Playlists ein Mosaik aus den ersten vier Alben, sonst ein einzelnes Cover.
    private FrameworkElement HeadArt(Shelf item, double size)
    {
        var round = item.Portrait ? size / 2 : 18;
        var frame = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(round), VerticalAlignment = VerticalAlignment.Center };
        frame.Child = item.Mix is { } id && FindMixData(id) is { } mix ? TasteCover(mix, item.Tracks, size)
            : DrawnCover(item, size) is { } drawn ? drawn
            : item.List != null ? (FrameworkElement)ListArt(item, size)
            : item.Mix != null ? Mosaic(item, size) : Picture(item.Art, item.Name);
        return frame;
    }

    private Image Picture(Track? track, string seed)
    {
        var image = new Image { Stretch = Stretch.UniformToFill, Source = Fallback(seed) };
        if (track != null)
        {
            image.Loaded += (_, _) => ShowCover(image, track);
            image.Unloaded += UnloadCover;
        }
        return image;
    }

    private FrameworkElement Mosaic(Shelf item, double size)
    {
        var covers = FourAlbums(item);
        if (covers.Length < 4) return Picture(covers.FirstOrDefault() ?? item.Art, item.Name);
        var grid = new Grid { Width = size, Height = size };
        for (var i = 0; i < 2; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        }
        for (var i = 0; i < 4; i++)
        {
            var image = Picture(covers[i], covers[i].Key);
            Grid.SetRow(image, i / 2);
            Grid.SetColumn(image, i % 2);
            grid.Children.Add(image);
        }
        return grid;
    }
}
