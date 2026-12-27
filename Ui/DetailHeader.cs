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
            Text = item.List != null ? "PLAYLIST" : item.Podcast != null ? "PODCAST" : item.Portrait ? "KÜNSTLER" : "ALBUM",
            FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 115, Foreground = muted
        });
        text.Children.Add(new TextBlock
        {
            Text = item.Name, FontSize = room < 700 ? 25 : 36, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (item.List == null && item.Podcast == null && !item.Portrait && item.Art is { } art)
        {
            var link = new LinkButton
            {
                Content = art.Credit, Style = (Style)Application.Current.Resources["Link"], FontSize = 15,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            };
            link.Click += (_, _) => OpenArtist(art with { Artist = art.Credit });
            text.Children.Add(link);
        }
        else if (item.List is { } list)
            text.Children.Add(new TextBlock { Text = list.Owner ?? (list.Mine ? server?.Current?.User ?? "Diese Sitzung" : "Geteilt"), Foreground = muted });
        else if (item.Podcast is { Author.Length: > 0 } show)
            text.Children.Add(new TextBlock { Text = show.Author, Foreground = muted });
        var seconds = item.Tracks.Sum(t => t.Duration);
        var count = item.Tracks.Length == 1 ? "1 TITEL" : item.Tracks.Length + " TITEL";
        if (seconds > 0) count += "  (" + Track.Clock(seconds) + ")";
        if (item.List == null && item.Art?.ReleaseDate is { Length: >= 4 } released) count += "  ·  " + released[..4];
        text.Children.Add(new TextBlock
        {
            Text = count, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 40,
            Margin = new Thickness(0, 8, 0, 0), Foreground = muted
        });
        Grid.SetColumn(text, 1);
        hero.Children.Add(text);
        panel.Children.Add(hero);

        var line = new WrapPanel { Spacing = 12 };
        var play = headPlay = BigButton("\uE768", "Abspielen", true);
        play.IsEnabled = item.Tracks.Length > 0;
        play.Click += (s, e) =>
        {
            if (IsSource(SourceKey(item))) Toggle(s, e);
            else PlayVisible(s, e);
        };
        line.Children.Add(play);
        var shuffle = BigButton("\uE8B1", "Shuffle", false);
        shuffle.IsEnabled = item.Tracks.Length > 0;
        shuffle.Click += ShuffleVisible;
        line.Children.Add(shuffle);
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

        var filter = new TextBox
        {
            PlaceholderText = "Nach Titel, Künstler oder Album filtern", CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 8), Text = Search.Text
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(filter, "In dieser Liste filtern");
        filter.TextChanged += (_, _) =>
        {
            if (Search.Text == filter.Text) return;
            Search.Text = filter.Text;
            Filter();
        };
        panel.Children.Add(filter);
        MarkSource();
        return panel;
    }

    private static PillButton BigButton(string glyph, string label, bool light)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 15 });
        content.Children.Add(new TextBlock { Text = label });
        var button = new PillButton
        {
            Content = content, Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(26, 0, 26, 0),
            Height = 46, MinWidth = 144, HorizontalAlignment = HorizontalAlignment.Left,
            Background = light ? Ink(248, 248, 251) : Ink(255, 255, 255, 28), BorderThickness = new Thickness(0)
        };
        if (light) button.Foreground = Ink(17, 17, 22);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    private Button Action(string glyph, string label, Action<Button> run)
    {
        var content = new StackPanel { Spacing = 5, MinWidth = 58 };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 18 });
        content.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        var button = new Button
        {
            Content = content, Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 8, 8, 6)
        };
        Label(button, label);
        button.Click += (_, _) => run(button);
        return button;
    }

    private IEnumerable<Button> HeadActions(Shelf item)
    {
        if (item.List is { } list)
        {
            if (list.Mine && !list.Liked)
            {
                yield return Action("\uE70F", "Bearbeiten", button => EditMenu(list).ShowAt(button));
                if (server != null)
                    yield return Action(list.Visibility switch { "public" => "\uE774", "shared" => "\uE716", _ => "\uE72E" },
                        list.Visibility switch { "public" => "Öffentlich", "shared" => "Geteilt", _ => "Privat" },
                        _ => Run(() => ShareList(list)));
            }
            if (server != null && !list.Mine)
                yield return Action(list.Followed ? "\uE73E" : "\uE710", list.Followed ? "Gefolgt" : "Folgen", _ => Run(() => FollowList(list)));
            if (server != null)
                yield return Action(list.Favorite ? "\uE840" : "\uE718", list.Favorite ? "Angeheftet" : "Anheften", _ => Run(() => PinList(list)));
        }
        else if (item.Podcast is { } show)
            yield return Action("\uE713", "Verwalten", _ => Open(PodcastView(show.Id)));
        else if (server is { LibraryOnly: false })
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
            yield return Action("\uE896", "Offline", _ => Run(() => StoreAll(item)));
        yield return Action("\uE712", "Mehr", button => ShelfMenu(item, button));
    }

    // Bei Playlists ein Mosaik aus den ersten vier Alben, sonst ein einzelnes Cover.
    private FrameworkElement HeadArt(Shelf item, double size)
    {
        var round = item.Portrait ? size / 2 : 10;
        var frame = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(round), VerticalAlignment = VerticalAlignment.Center };
        frame.Child = item.List != null ? Mosaic(item, size) : Picture(item.Art, item.Name);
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
