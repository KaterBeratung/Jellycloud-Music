using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Die Playlists in der Seitenleiste mit Cover, Anzahl und Markierung der laufenden.
public sealed partial class MainWindow
{
    private void DrawSidebar()
    {
        PlaylistLinks.Children.Clear();
        foreach (var item in lists.Where(l => l.List!.Mine || l.List.Followed || l.List.Favorite).Take(60))
        {
            var picture = new Grid();
            if (DrawnCover(item, 36) is { } drawn) picture.Children.Add(drawn);
            else
            {
                var art = new Image { Stretch = Stretch.UniformToFill };
                art.Loaded += (_, _) => CoverShelf(art, item);
                art.Unloaded += UnloadCover;
                picture.Children.Add(art);
            }
            picture.Children.Add(new Border
            {
                Background = Ink(0, 0, 0, 150), Visibility = Visibility.Collapsed, Tag = "speaker",
                Child = new FontIcon { Glyph = "\uE995", FontSize = 14, Foreground = (Brush)Application.Current.Resources["Accent"] }
            });

            var grid = new Grid { ColumnSpacing = 11 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(new Border { Child = picture, Width = 36, Height = 36, CornerRadius = new CornerRadius(6) });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = item.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = item.Subtitle, FontSize = 12, Foreground = (Brush)Application.Current.Resources["Muted"], TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            var button = new Button
            {
                Content = grid, Tag = item, Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0),
                Padding = new Thickness(6), CornerRadius = new CornerRadius(12),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            button.Click += (_, _) => Enter(item);
            button.ContextRequested += (_, e) => { e.Handled = true; ShelfMenu(item, button); };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, item.Name);
            var cover = (Border)grid.Children[0];
            button.PointerEntered += (_, _) => Motion.Scale(cover, 1.1f);
            button.PointerExited += (_, _) => Motion.Scale(cover, 1);
            PlaylistLinks.Children.Add(button);
        }
        SideRule.Visibility = V(PlaylistLinks.Visibility == Visibility.Visible && PlaylistLinks.Children.Count > 0);
        HighlightSidebar();
    }

    // Selten Gebrauchtes steckt unter „Mehr“, damit die Leiste ruhig bleibt. Steht man auf einer
    // dieser Seiten, ist der Abschnitt ohnehin offen.
    private void ShowSideGroups()
    {
        var inside = page == "View" && current?.Nav is "Watches" or "Stats" or "Manage";
        var open = settings.SidebarMore || inside;
        // Alles unter „Mehr“ gibt es nur bei Downtify.
        MoreNav.Visibility = V(server is { IsSubsonic: false });
        WatchLink.Visibility = V(open && server is { LibraryOnly: false });
        StatsLink.Visibility = ManageLink.Visibility = V(open && server is { IsSubsonic: false });
        MoreGlyph.Glyph = open ? "\uE70E" : "\uE70D";
        Label(MoreNav, open ? Lang.T("Weniger anzeigen") : Lang.T("Beobachten, Statistik und Verwaltung anzeigen"));
        OfflineLink.Visibility = V(server != null && (page == "Offline" || offline?.Any == true));
    }

    private void ToggleMoreNav(object sender, RoutedEventArgs e)
    {
        var shown = StatsLink.Visibility == Visibility.Visible;
        // Von einer Seite aus dem Abschnitt heraus bleibt er offen.
        settings.SidebarMore = !shown;
        SaveSettings();
        ShowSideGroups();
    }

    private void HighlightSidebar()
    {
        foreach (var button in PlaylistLinks.Children.OfType<Button>())
        {
            if (button.Tag is not Shelf item || button.Content is not Grid { Children: [Border { Child: Grid picture }, StackPanel text] }) continue;
            var open = page == "Detail" && detail?.List?.Name == item.List!.Name;
            var playing = IsSource(SourceKey(item));
            button.Background = open ? Ink(255, 255, 255, 24) : Ink(0, 0, 0, 0);
            if (picture.Children[^1] is Border speaker) speaker.Visibility = V(playing);
            if (text.Children[0] is TextBlock name)
            {
                if (playing) name.Foreground = (Brush)Application.Current.Resources["Accent"];
                else name.ClearValue(TextBlock.ForegroundProperty);
            }
        }
    }
}
