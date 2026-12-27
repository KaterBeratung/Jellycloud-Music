using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Cover-Reihen mit Pfeilen, Abspielknopf beim Darüberfahren und Kontextmenü.
public sealed partial class MainWindow
{
    private const double CardStep = 178;

    private StackPanel Section(string title, IEnumerable<Shelf> items, string? destination = null, bool all = false)
    {
        var section = new StackPanel { Spacing = 10 };
        section.Children.Add(SectionHeading(title, destination));
        section.Children.Add(all ? Arrows(items.Select(Card)) : Carousel(items));
        return section;
    }

    // Eine Überschrift für alle Reihen der Startseite, damit sie bündig und gleich groß sind.
    private Button SectionHeading(string title, string? destination = null)
    {
        var heading = new Button
        {
            Content = destination == null ? title : title + "  ›", FontSize = 21,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Background = Ink(0, 0, 0, 0),
            BorderThickness = new Thickness(0), Padding = new Thickness(3), Tag = destination,
            IsHitTestVisible = destination != null, IsTabStop = destination != null
        };
        if (destination != null) heading.Click += Navigate;
        return heading;
    }

    private Grid Carousel(IEnumerable<Shelf> items) => Arrows(items.Take(24).Select(Card));

    // Eine Reihe, die statt eines Rollbalkens Pfeile an den Seiten hat.
    private Grid Arrows(IEnumerable<FrameworkElement> cards)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Background = Ink(0, 0, 0, 0) };
        foreach (var card in cards) row.Children.Add(card);
        var scroll = new ScrollViewer
        {
            HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = row
        };
        var back = Arrow("\uE76B", "Zurückblättern", HorizontalAlignment.Left);
        var forward = Arrow("\uE76C", "Weiterblättern", HorizontalAlignment.Right);
        void Update()
        {
            back.Visibility = V(scroll.HorizontalOffset > 4);
            forward.Visibility = V(scroll.HorizontalOffset < scroll.ScrollableWidth - 4);
        }
        void Page(int direction)
        {
            var step = Math.Max(1, Math.Floor(scroll.ViewportWidth / CardStep)) * CardStep;
            scroll.ChangeView(Math.Clamp(scroll.HorizontalOffset + direction * step, 0, scroll.ScrollableWidth), null, null);
        }
        back.Click += (_, _) => Page(-1);
        forward.Click += (_, _) => Page(1);
        scroll.ViewChanged += (_, _) => Update();
        scroll.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(Update);
        row.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(Update);

        // Das Mausrad soll die Seite bewegen, nicht in der Reihe hängen bleiben.
        ScrollViewer? page = null;
        row.PointerWheelChanged += (_, e) =>
        {
            var wheel = e.GetCurrentPoint(row).Properties;
            if (wheel.IsHorizontalMouseWheel || e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift)) return;
            page ??= Ancestor<ScrollViewer>(scroll);
            if (page == null) return;
            // Mausrad gleitet wie überall, ein Touchpad wird direkt weitergereicht.
            if (!SmoothScroll.Wheel(page, e)) page.ChangeView(null, page.VerticalOffset - wheel.MouseWheelDelta, null, true);
            e.Handled = true;
        };

        var host = new Grid();
        host.Children.Add(scroll);
        host.Children.Add(back);
        host.Children.Add(forward);
        // Die Pfeile treten erst hervor, wenn man die Reihe benutzt.
        void Arrowed(bool over) => back.Opacity = forward.Opacity = over ? 1 : .55;
        host.PointerEntered += (_, _) => Arrowed(true);
        host.PointerExited += (_, _) => Arrowed(false);
        host.GotFocus += (_, _) => Arrowed(true);
        host.LostFocus += (_, _) => Arrowed(false);
        foreach (var arrow in new[] { back, forward })
        {
            arrow.Press(1.12f, .92f);

        }
        Arrowed(false);
        Update();
        return host;
    }

    private static Button Arrow(string glyph, string label, HorizontalAlignment side)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 16 }, Width = 42, Height = 42, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(21), Background = Ink(32, 32, 38, 235), BorderBrush = Ink(255, 255, 255, 40),
            HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 61, 2, 0),
            Visibility = Visibility.Collapsed
        };
        Label(button, label);
        return button;
    }

    private static void Label(FrameworkElement element, string label)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, label);
        ToolTipService.SetToolTip(element, label);
    }

    private static T? Ancestor<T>(DependencyObject element) where T : DependencyObject
    {
        for (var parent = VisualTreeHelper.GetParent(element); parent != null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is T found) return found;
        return null;
    }

    private static T? Descendant<T>(DependencyObject element) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is T found) return found;
            if (Descendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    private StackPanel Card(Shelf item)
    {
        var card = new StackPanel { Width = 164, Spacing = 3 };
        var picture = new Image { Stretch = Stretch.UniformToFill };
        picture.Unloaded += UnloadCover;
        picture.Loaded += (_, _) => CoverShelf(picture, item);
        var open = new Button
        {
            Padding = new Thickness(4), CornerRadius = new CornerRadius(item.Portrait ? 82 : 22),
            Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0),
            Content = new Border { Width = 156, Height = 156, CornerRadius = new CornerRadius(item.Portrait ? 78 : 18), Child = picture }
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(open, item.ToString());
        open.Click += (_, _) => Enter(item);
        card.CornerRadius = new CornerRadius(22);
        card.Padding = new Thickness(0, 0, 0, 8);
        Hover.Quiet(open);
        Hover.Whole(card, () => Enter(item));
        var art = new Grid();
        art.Children.Add(open);
        if (item.Podcast == null && item.Tracks.Length > 0)
        {
            var play = new Button
            {
                Content = new FontIcon { Glyph = "\uE768", FontSize = 16 }, Width = 42, Height = 42, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(21), Background = (Brush)Application.Current.Resources["Accent"],
                Foreground = Ink(21, 17, 39), BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 11, 11), Opacity = 0
            };
            Label(play, item.Name + " abspielen");
            play.Click += (_, _) => PlayShelf(item, false);
            art.Children.Add(play);
            Hover.Card(card, open, play);
        }
        else Hover.Card(card, open);
        picture.ImageOpened += (_, _) => Motion.FadeIn(picture);
        card.Children.Add(art);
        var name = new LinkButton
        {
            Content = item.Name, Style = (Style)Application.Current.Resources["Link"], FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Ink(245, 245, 247), Margin = new Thickness(4, 2, 4, 0),
            IsTabStop = false
        };
        name.Click += (_, _) => Enter(item);
        card.Children.Add(name);
        card.Children.Add(Byline(item));
        card.ContextRequested += (_, e) => { e.Handled = true; ShelfMenu(item, card); };
        return card;
    }

    // Unter Alben steht der Künstler, und der ist anklickbar.
    private FrameworkElement Byline(Shelf item)
    {
        if (!item.Portrait && item.List == null && item.Podcast == null && item.Art is { } art && art.Credit == item.Subtitle)
        {
            var line = ByLine(Names(art.Credit), library: art.Stream == null);
            line.Margin = new Thickness(4, 0, 4, 0);
            return line;
        }
        return new TextBlock
        {
            Text = item.Subtitle, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Application.Current.Resources["Muted"], Margin = new Thickness(4, 0, 4, 0)
        };
    }

    private static Track[] Playable(IEnumerable<Track> tracks) =>
        tracks.Where(t => t.Podcast == null || t.Podcast.Filename != null).ToArray();

    private void PlayShelf(Shelf item, bool shuffle)
    {
        var tracks = Playable(item.Tracks);
        if (tracks.Length == 0) { Enter(item); return; }
        if (shuffle) SetShuffle(true);
        queue.Set(tracks, tracks[queue.Shuffle ? Random.Shared.Next(tracks.Length) : 0]);
        SetSource(SourceKey(item), item.Name, () => Enter(item));
        StartTrack(queue.Current!);
    }

    private void ShelfMenu(Shelf item, FrameworkElement anchor)
    {
        var menu = new MenuFlyout();
        void Item(string label, string glyph, Action action) => menu.Items.Add(Entry(label, glyph, action));
        if (server != null && item.List is { Liked: false } own)
            menu.Items.Add(MenuItem(own.Favorite ? "Playlist aus Favoriten entfernen" : "Playlist zu Favoriten hinzufügen",
                () => PinList(own), own.Favorite ? "\uEB52" : "\uEB51"));
        var tracks = Playable(item.Tracks);
        var here = page == "Detail" && detail == item;
        if (tracks.Length > 0)
        {
            // Auf der Seite selbst stehen Abspielen und Shuffle schon groß daneben.
            if (!here)
            {
                Item("Abspielen", "\uE768", () => PlayShelf(item, false));
                Item("Zufallswiedergabe", "\uE8B1", () => PlayShelf(item, true));
            }
            Item("Als Nächstes spielen", "\uE893", () => AddQueue(tracks, true));
            Item("Zur Warteschlange hinzufügen", "\uE8FD", () => AddQueue(tracks, false));
        }
        if (!here)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            Item("Öffnen", "\uE8A7", () => Enter(item));
        }
        if (!item.Portrait && item.List == null && item.Podcast == null && item.Art is { } art && art.Credit.Length > 0)
            Item("Zum Künstler", "\uE77B", () => OpenArtist(art with { Artist = art.Credit }, anchor));
        ExtendMenu(item, menu.Items);
        menu.ShowAt(anchor);
    }

    private void TileEnter(object sender, PointerRoutedEventArgs e) => ShowTilePlay(sender, true);
    private void TileLeave(object sender, PointerRoutedEventArgs e) => ShowTilePlay(sender, false);
    private static void ShowTilePlay(object sender, bool over)
    {
        if (sender is not FrameworkElement tile) return;
        if (tile.FindName("TileCover") is Border cover) Motion.Scale(cover, over ? 1.04f : 1, 240);
        if (tile.FindName("TilePlayButton") is Button play) Motion.Reveal(play, over);
    }
    private void CoverOpened(object sender, RoutedEventArgs e) => Motion.FadeIn((UIElement)sender);
    private void TilePlayFocus(object sender, RoutedEventArgs e) => ((UIElement)sender).Opacity = 1;
    private void TilePlayBlur(object sender, RoutedEventArgs e) => ((UIElement)sender).Opacity = 0;
    private void TilePlay(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Shelf shelf) PlayShelf(shelf, false);
    }
    private void TileContext(UIElement sender, ContextRequestedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Shelf shelf } tile) { e.Handled = true; ShelfMenu(shelf, tile); }
    }
    private void TileArtist(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Shelf { Art: { } art } shelf)
        {
            if (!shelf.Portrait && shelf.List == null && shelf.Podcast == null) OpenArtist(art with { Artist = art.Credit });
            else Enter(shelf);
        }
        else if (((FrameworkElement)sender).DataContext is Shelf empty) Enter(empty);
    }

    // ---------- Künstler und Alben aus einem Titel heraus öffnen ----------

    private Shelf? FindArtist(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (artists.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } known) return known;
        // Gastkünstler auf Samplern haben keinen eigenen Eintrag, bekommen aber eine Seite.
        var tracks = library.Where(t => t.Artist.Equals(name, StringComparison.OrdinalIgnoreCase)
            || Music.Involved(t).Contains(name, StringComparer.OrdinalIgnoreCase)).ToArray();
        return tracks.Length == 0 ? null : new Shelf(name, $"{tracks.Length} Titel", tracks, Portrait: true);
    }

    private Shelf? FindAlbum(Track t) => t.Album.Length == 0 ? null
        : albums.FirstOrDefault(a => a.Tracks.Any(x => x.Key.Equals(t.Key, StringComparison.OrdinalIgnoreCase)));

    // at: der angeklickte Name, dort erscheint bei mehreren Künstlern die Auswahl.
    private void OpenArtist(Track t, object? at = null)
    {
        if (t.Podcast != null) { if (shows.FirstOrDefault(s => s.Name == t.Artist) is { } show) Enter(show); return; }
        var names = Names(t);
        var library = t.Stream == null;
        if (names.Length > 1 && at is FrameworkElement link) { PickArtist(names, link, library); return; }
        var shelf = library ? FindArtist(t.Artist) ?? FindArtist(t.Credit) : null;
        if (shelf != null) Enter(shelf);
        else if (names.Length > 0) ShowArtist(names[0], library);
    }

    private void OpenAlbum(Track t)
    {
        if (t.Podcast != null) OpenArtist(t);
        else if (t.Stream == null && FindAlbum(t) is { } album) Enter(album);
        else if (t.Stream != null && t.Album.Length > 0) ShowAlbum(Names(t.Artist).FirstOrDefault() ?? "", t.Album, false);
    }

    private void ArtistClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Track t) OpenArtist(t, sender);
    }
    private void AlbumClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Track t) OpenAlbum(t);
    }
    private void CurrentArtist(object sender, RoutedEventArgs e) { if (queue.Current is { } t) OpenArtist(t, sender); }
    private void CurrentAlbum(object sender, RoutedEventArgs e) { if (queue.Current is { } t) OpenAlbum(t); }
    private void DetailArtistClick(object sender, RoutedEventArgs e)
    {
        if (detail?.Art is { } art) OpenArtist(art with { Artist = art.Credit }, sender);
    }
    private void FeatureArtistClick(object sender, RoutedEventArgs e)
    {
        if (features.Length > 0 && features[featureIndex].Art is { } art) OpenArtist(art with { Artist = art.Credit }, sender);
    }
    private void FeatureTapped(object sender, TappedRoutedEventArgs e)
    {
        if (features.Length > 0) Enter(features[featureIndex]);
    }
}
