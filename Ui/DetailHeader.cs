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
            Text = item.List != null ? "PLAYLIST" : item.Podcast != null ? "PODCAST" : item.Portrait ? "KÜNSTLER" : item.Mix != null ? "FÜR DICH GEMIXT" : "ALBUM",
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
            text.Children.Add(new TextBlock { Text = list.Owner ?? (list.Mine ? server?.Current?.User ?? "Diese Sitzung" : "Geteilt"), Foreground = muted });
        else if (item.Podcast is { Author.Length: > 0 } show)
            text.Children.Add(new TextBlock { Text = show.Author, Foreground = muted });
        var seconds = item.Tracks.Sum(t => t.Duration);
        var count = item.Tracks.Length == 1 ? "1 TITEL" : item.Tracks.Length + " TITEL";
        if (seconds > 0) count += "  (" + Track.Clock(seconds) + ")";
        if (item.List is { Visibility: not "private" } open) count += open.Visibility == "public" ? "  ·  ÖFFENTLICH" : "  ·  GETEILT";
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
        var shuffle = BigIcon("\uE8B1", "Zufällig abspielen", () => ShuffleVisible(this, new RoutedEventArgs()));
        shuffle.IsEnabled = item.Tracks.Length > 0;
        line.Children.Add(ActionRow(play, shuffle));
        if (item.Mix != null && server is { LibraryOnly: false } && item.Tracks.Any(t => t.Stream != null))
            line.Children.Add(new PageKit(this, panel, server, lifetime.Token).Button("Neue Songs als Playlist laden", () => DownloadFresh(item), Icons.ToServer));
        // Links nur Abspielen und Shuffle, rechts wenige Symbole. Alles Weitere steckt unter „Mehr“.
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var action in HeadActions(item)) actions.Children.Add(action);
        if (room >= 760)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(actions, 1);
            row.Children.Add(line);
            row.Children.Add(actions);
            panel.Children.Add(row);
        }
        else
        {
            panel.Children.Add(line);
            actions.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(actions);
        }

        panel.Children.Add(ListTools());
        Pin(item.Name, line, item.Tracks.Length == 0 ? null : () =>
        {
            if (IsSource(SourceKey(item))) BarToggle(this, new RoutedEventArgs());
            else PlayVisible(this, new RoutedEventArgs());
        });
        return panel;
    }

    // Filtern und Sortieren stehen direkt über der Liste.
    private Grid ListTools()
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(ListFilter());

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
        Label(sort, "Sortieren");
        Grid.SetColumn(sort, 1);
        row.Children.Add(sort);
        // Schmal bleibt nur das Zeichen, damit das Filterfeld Platz hat.
        row.SizeChanged += (_, e) => label.Visibility = V(e.NewSize.Width >= 560);
        return row;
    }

    private TextBox ListFilter()
    {
        var filter = new TextBox
        {
            PlaceholderText = "Nach Titel, Künstler oder Album filtern",
            Padding = new Thickness(16, 10, 16, 8), MinHeight = 40, Text = Search.Text
        }.Capsule();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(filter, "In dieser Liste filtern");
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

    // Ganze Liste auf diesen PC: Pfeil, Ring beim Speichern, gefüllter Kreis, wenn alles da ist.
    private Button OfflineAction(Shelf item)
    {
        var button = Action(Icons.ToPc, "Offline", _ => Run(() => StoreAll(item)));
        var content = (StackPanel)button.Content;
        Follow(button, () =>
        {
            var own = item.Tracks.Where(t => t.InLibrary).ToArray();
            var all = offline is { } cache && own.Length > 0 && own.All(t => cache.Find(t) != null);
            var busy = !all && own.Any(t => saving.Contains(t.Id));
            content.Children[0] = busy ? Icons.Ring(18) : all ? SavedMark(18) : Icons.Make(Icons.ToPc, 18);
            Label(button, busy ? "Wird auf diesem PC gespeichert …" : all ? "Auf diesem PC gespeichert" : Icons.PcText);
        });
        return button;
    }

    private IEnumerable<Button> HeadActions(Shelf item)
    {
        if (item.List is { } list)
        {
            if (list.Writable) yield return Action("\uE710", "Hinzufügen", button => Run(() => AddSongs(list), button));
            if (list is { Mine: true, Liked: false }) yield return Action("\uE70F", "Bearbeiten", button => Run(() => EditList(list), button));
            if (Linked(list)) yield return Action("\uE72C", "Neue Titel", button => Run(() => CheckSource(list), button));
            if (server != null && !list.Mine && !list.Liked)
                yield return Action(list.Followed ? "\uE73E" : "\uE8FA", list.Followed ? "Gefolgt" : "Folgen", button => Run(() => FollowList(list), button));
            if (ShareEntries(item).Any()) yield return Action("\uE72D", "Teilen", button => ShareMenu(item, button));
        }
        else if (item.Podcast is { } show)
            yield return Action("\uE713", "Verwalten", _ => Open(PodcastView(show.Id)));
        else if (item.Mix == null && server is { LibraryOnly: false })
        {
            if (item.Portrait)
            {
                yield return Action("\uE774", "Online", _ => Open(ArtistView(null, item.Name)));
                yield return Action("\uE7B3", "Beobachten", _ => Run(() => WatchArtist(item.Name)));
            }
            else
                yield return Action("\uE774", "Online", _ => Run(() => FindAlbumOnline(item)));
        }
        if (server != null && offline != null && item.Podcast == null && item.Tracks.Length > 0)
            yield return OfflineAction(item);
        yield return Action("\uE712", "Mehr", button => ShelfMenu(item, button));
    }

    // Bei Playlists ein Mosaik aus den ersten vier Alben, sonst ein einzelnes Cover.
    private FrameworkElement HeadArt(Shelf item, double size)
    {
        var round = item.Portrait ? size / 2 : 18;
        var frame = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(round), VerticalAlignment = VerticalAlignment.Center };
        frame.Child = DrawnCover(item, size) is { } drawn ? drawn
            : item.List != null ? (FrameworkElement)ListArt(item, size)
            : item.Mix != null ? (FrameworkElement)Mosaic(item, size) : Picture(item.Art, item.Name);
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

    private UIElement Mosaic(Shelf item, double size)
    {
        // Echte Cover zuerst, sonst füllen die Ersatzbilder das Raster.
        var covers = item.Tracks.DistinctBy(t => t.Key).OrderByDescending(t => t.HasCover || t.CoverUrl != null).Take(4).ToArray();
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
