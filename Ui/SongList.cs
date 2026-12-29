using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Titelliste als Tabelle: Nummer, Titel, Künstler, Album, Zugang, Länge und die schnellen Aktionen.
public sealed partial class MainWindow
{
    private Grid? columnHead;

    // Was bei dieser Breite Platz hat und unter „Anzeige“ eingeschaltet ist.
    private (bool Artist, bool Album, bool Released, bool Added) Room(double width)
    {
        var released = settings.ShowReleased && width >= 860;
        return (width >= 600, settings.ShowAlbum && width >= 780, released, settings.ShowAdded && width >= (released ? 1090 : 1000));
    }

    private double ListWidth => Songs.ActualWidth > 0 ? Songs.ActualWidth : Stage.ActualWidth;

    private bool Tight => (Songs.ActualWidth > 0 ? Songs.ActualWidth : Stage.ActualWidth) < 520;

    private void Columns(Grid grid)
    {
        var (artist, album, released, added) = Room(ListWidth);
        var columns = grid.ColumnDefinitions;
        // Ganz schmal bekommt der Titel den Platz: ohne Nummer und nur mit dem Menü am Ende.
        var tight = Tight;
        grid.ColumnSpacing = tight ? 8 : 12;
        columns[0].Width = new GridLength(tight ? 0 : 34);
        columns[8].Width = new GridLength(tight ? 36 : settings.ShowDownload ? 144 : 108);
        columns[3].Width = artist ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        columns[4].Width = album ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        columns[5].Width = new GridLength(released ? 92 : 0);
        columns[6].Width = new GridLength(added ? 104 : 0);
        foreach (var child in grid.Children.OfType<FrameworkElement>())
        {
            var column = Grid.GetColumn(child);
            if (column == 0 && child is not Border) child.Visibility = V(!tight);
            else if (column == 3) child.Visibility = V(artist);
            else if (column == 4) child.Visibility = V(album);
            else if (column == 5) child.Visibility = V(released);
            else if (column == 6) child.Visibility = V(added);
        }
    }

    private void SongRow(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.ItemContainer.ContentTemplateRoot is Grid row && args.Item is Track track)
            PaintRow(row, track, args.ItemIndex);
    }

    private void PaintRow(Grid row, Track track, int number)
    {
        Columns(row);
        var playing = queue.Current?.Id == track.Id;
        if (row.FindName("RowNumber") is TextBlock count)
        {
            count.Text = (number + 1).ToString();
            count.Visibility = V(!playing);
        }
        if (row.FindName("RowPlaying") is FontIcon speaker) speaker.Visibility = V(playing);
        if (row.FindName("RowTitle") is TextBlock title)
        {
            if (playing) title.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Accent"];
            else title.ClearValue(TextBlock.ForegroundProperty);
        }
        var room = Room(ListWidth);
        if (row.FindName("RowSubArtist") is FrameworkElement sub)
            sub.Visibility = V(!room.Artist);
        // Passt die Datumsspalte nicht, steht das Jahr mit im Schild.
        if (row.FindName("RowQuality") is Border chip && row.FindName("RowQualityText") is TextBlock info)
        {
            info.Text = Info(track, !room.Released);
            chip.Visibility = V(info.Text.Length > 0);
        }
        if (row.FindName("RowReleased") is TextBlock released) released.Text = track.Released;
        if (row.FindName("RowSave") is StateButton save) Saved(save, track, settings.ShowDownload && !Tight);
        if (row.FindName("RowAdded") is TextBlock added) added.Text = Ago(track.Added);
        if (row.FindName("RowHeart") is StateButton heart) { Heart(heart, track); heart.Visibility = V(!Tight); }
        if (row.FindName("RowQueue") is Button next) next.Visibility = V(!Tight && track.Podcast is not { Filename: null });
    }

    // Herz bei Titeln der Mediathek, „Auf den Server laden“ bei gestreamten, nichts bei Podcasts.
    private void Heart(StateButton button, Track track)
    {
        var liked = track.InLibrary && likes.Contains(track.Id);
        var there = track.Stream is { } stream && Arrived(stream);
        button.Glyph = track.Stream == null ? "\uEB51" : there ? Icons.OnServer : Icons.ToServer;
        button.ActiveGlyph = track.Stream != null ? null : "\uEB52";
        button.IsActive = liked || there;
        button.Busy = track.Stream is { } sent && !there && Sending(sent);
        button.Opacity = track.Podcast == null ? 1 : 0;
        button.IsEnabled = track.Podcast == null && (track.InLibrary || server is { LibraryOnly: false });
        Label(button, track.Stream != null ? there ? "Auf deinem Server" : button.Busy ? "Wird auf den Server geladen …" : Icons.ServerText
            : liked ? "Aus Favoriten entfernen" : "Zu Favoriten hinzufügen");
    }

    private void RowHeartClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Track track) return;
        if (track.Stream is not { } entry) ToggleLike(track);
        else if (!Arrived(entry) && !Sending(entry)) Run(() => Download([entry], entry.Name));
    }

    private void RowQueueClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Track track) AddQueue(track, false);
    }

    // Cover mit Play-Zeichen; ein Klick darauf spielt.
    private Grid Playable(UIElement cover, Action play)
    {
        var art = new Grid { VerticalAlignment = VerticalAlignment.Center, Background = Ink(0, 0, 0, 0) };
        art.Children.Add(cover);
        art.Children.Add(new PlayBadge());
        art.Tapped += (_, e) => { e.Handled = true; play(); };
        return art;
    }

    private static string Ago(double? added)
    {
        if (added is not > 0) return "";
        var date = DateTimeOffset.FromUnixTimeSeconds((long)added.Value).LocalDateTime.Date;
        return (DateTime.Today - date).Days switch
        {
            <= 0 => "Heute", 1 => "Gestern", var days and < 31 => $"Vor {days} Tagen", _ => date.ToString("dd.MM.yyyy")
        };
    }

    // Nach Wiedergabewechsel oder Favorit die sichtbaren Zeilen nachziehen.
    private void MarkRows()
    {
        if (Songs.ItemsPanelRoot is not { } panel) return;
        foreach (var container in panel.Children.OfType<ListViewItem>())
            if (container.ContentTemplateRoot is Grid row && Songs.ItemFromContainer(container) is Track track)
                PaintRow(row, track, Songs.IndexFromContainer(container));
    }

    private void SongsResized(object sender, SizeChangedEventArgs e)
    {
        MarkColumns();
        MarkRows();
    }

    private Grid ColumnHead()
    {
        var grid = new Grid { ColumnSpacing = 12, Margin = new Thickness(12, 0, 12, 0) };
        foreach (var width in new[] { 34d, 44, 0, 0, 0, 92, 104, 50, 144 })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        grid.ColumnDefinitions[2].Width = new GridLength(3, GridUnitType.Star);
        void Cell(int column, string text, SortKey key, int span = 1, HorizontalAlignment side = HorizontalAlignment.Left)
        {
            // Die Fläche beim Überfahren steht rundum über den Text hinaus; der negative Rand hält den Text
            // trotzdem bündig mit seiner Spalte.
            const double Air = 12;
            var button = new Button
            {
                Tag = (key, text), Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0),
                Padding = new Thickness(Air, 5, Air, 5), CornerRadius = new CornerRadius(14), Height = 28, MinWidth = 28,
                Margin = new Thickness(side == HorizontalAlignment.Right ? 0 : -Air, 0, side == HorizontalAlignment.Left ? 0 : -Air, 6),
                HorizontalAlignment = side, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Muted"]
            };
            button.Click += (_, _) => ChooseSort(CurrentSort.Key == key ? CurrentSort with { Reverse = !CurrentSort.Reverse } : new SortChoice(key));
            Grid.SetColumn(button, column);
            Grid.SetColumnSpan(button, span);
            grid.Children.Add(button);
        }
        Cell(0, "#", SortKey.Default, side: HorizontalAlignment.Center);
        Cell(1, "TITEL", SortKey.Title, 2);
        Cell(3, "KÜNSTLER", SortKey.Artist);
        Cell(4, "ALBUM", SortKey.Album);
        Cell(5, "ERSCHIENEN", SortKey.Released);
        Cell(6, "HINZUGEFÜGT", SortKey.Added);
        Cell(7, "LÄNGE", SortKey.Duration, side: HorizontalAlignment.Right);
        var view = ViewMenu();
        Grid.SetColumn(view, 8);
        grid.Children.Add(view);
        var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Background = Ink(255, 255, 255, 22) };
        Grid.SetColumnSpan(rule, 9);
        grid.Children.Add(rule);
        columnHead = grid;
        MarkColumns();
        return grid;
    }

    private void MarkColumns()
    {
        if (columnHead == null) return;
        Columns(columnHead);
        var sort = CurrentSort;
        if (columnHead.Children.OfType<DropDownButton>().FirstOrDefault() is { } view) view.Visibility = V(!Tight);
        foreach (var button in columnHead.Children.OfType<Button>().Where(b => b.Tag is (SortKey, string)))
        {
            var (key, text) = ((SortKey, string))button.Tag;
            var chosen = key == sort.Key && key != SortKey.Default;
            button.Content = chosen ? text + (sort.Reverse ? "  ↓" : "  ↑") : text;
            Label(button, "Sortieren nach " + (key == SortKey.Default ? "Standardreihenfolge" : text.ToLowerInvariant()));
        }
    }
}
