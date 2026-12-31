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

    // Platz für den Knopf vor dem Herz: Speichern auf diesem PC oder, bei Titeln aus dem Netz, die Wolke.
    // Gefragt wird je gezeichneter Zeile; die Liste dafür einmal durchgehen reicht.
    private (Track[]? Of, bool Any) streamed;
    private bool SaveSlot
    {
        get
        {
            if (settings.ShowDownload) return true;
            if (!ReferenceEquals(streamed.Of, visible)) streamed = (visible, visible.Any(t => t.Stream != null));
            return streamed.Any;
        }
    }

    // Womit eine Zeile zuletzt eingeteilt wurde: Beim Scrollen kommt sie meist mit derselben Einteilung wieder.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Grid, object> laid = new();

    private void Columns(Grid grid)
    {
        var (artist, album, released, added) = Room(ListWidth);
        var columns = grid.ColumnDefinitions;
        // Ganz schmal bekommt der Titel den Platz: ohne Nummer und nur mit dem Menü am Ende.
        var tight = Tight;
        var save = SaveSlot;
        object plan = (artist, album, released, added, tight, save);
        if (laid.TryGetValue(grid, out var last) && last.Equals(plan)) return;
        laid.AddOrUpdate(grid, plan);
        grid.ColumnSpacing = tight ? 8 : 12;
        columns[0].Width = new GridLength(tight ? 0 : 34);
        columns[8].Width = new GridLength(tight ? 36 : save ? 144 : 108);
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

    // ---------- Der laufende Titel ----------

    private bool Runs(Track row) => PlayQueue.Runs(queue.Current, row, row.Stream is { } entry ? Known(entry) : null);

    private bool Runs(CatalogEntry entry) => PlayQueue.Runs(queue.Current, entry.ToTrack(), Known(entry));

    // Die Auswahl der Titelliste folgt dem, was läuft; beim Auswählen zeigt sie das Ausgewählte.
    private void SelectRunning()
    {
        if (selecting) RestoreSelection();
        else Songs.SelectedItem = visible.FirstOrDefault(Runs);
    }

    // Zeilen aus dem Netz stehen nicht in der Tabelle. Jede zieht ihre Markierung selbst nach, solange sie zu sehen ist.
    private event Action? RowsMarked;

    private void FollowRunning(FrameworkElement row, Action paint)
    {
        row.Loaded += (_, _) => { RowsMarked -= paint; RowsMarked += paint; paint(); };
        // Beim Umhängen kann „Unloaded“ erst nach dem neuen „Loaded“ kommen.
        row.Unloaded += (_, _) => { if (!row.IsLoaded) RowsMarked -= paint; };
    }

    // Wie in der Tabelle: Titel in der Akzentfarbe. Das Zeichen der Zeile setzt der Aufrufer, button sagt es an.
    private void MarkWhenRunning(FrameworkElement row, CatalogEntry entry, TextBlock title, FrameworkElement button, Action<bool> sign) =>
        FollowRunning(row, () =>
        {
            var playing = Runs(entry);
            TitleColor(title, playing);
            sign(playing);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(button, playing ? Lang.T("Läuft gerade") : "");
        });

    private static void TitleColor(TextBlock title, bool playing)
    {
        if (playing) title.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Accent"];
        else title.ClearValue(TextBlock.ForegroundProperty);
    }

    private static FontIcon PlayingIcon() => new()
    {
        Glyph = "\uE995", FontSize = 14, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Accent"]
    };

    // Auf dem Cover ersetzt der Lautsprecher das Play-Zeichen.
    private Action<bool> CoverSign(Grid art)
    {
        var sign = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Ink(0, 0, 0, 175), Child = PlayingIcon(),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        art.Children.Add(sign);
        return playing =>
        {
            sign.Visibility = V(playing);
            foreach (var badge in art.Children.OfType<PlayBadge>()) badge.Visibility = V(!playing);
        };
    }

    private void PaintRow(Grid row, Track track, int number)
    {
        Columns(row);
        var playing = Runs(track);
        if (row.FindName("RowNumber") is TextBlock count)
        {
            count.Text = (number + 1).ToString();
            count.Visibility = V(!playing);
        }
        if (row.FindName("RowPlaying") is FontIcon speaker) speaker.Visibility = V(playing);
        if (row.FindName("RowTitle") is TextBlock title) TitleColor(title, playing);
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
        if (row.FindName("RowSave") is StateButton save)
        {
            if (track.Stream is { } entry) Cloud(save, entry, !Tight);
            else Saved(save, track, settings.ShowDownload && !Tight);
        }
        if (row.FindName("RowAdded") is TextBlock added) added.Text = Ago(track.Added);
        if (row.FindName("RowHeart") is StateButton heart) { Heart(heart, track); heart.Visibility = V(!Tight); }
        if (row.FindName("RowQueue") is Button next) next.Visibility = V(!Tight && track.Podcast is not { Filename: null });
    }

    // Bei Titeln aus dem Netz steht am Platz des Speichern-Knopfs die Wolke „Auf den Server laden“.
    private void Cloud(StateButton button, CatalogEntry entry, bool wanted)
    {
        var there = Arrived(entry);
        button.Visibility = V(wanted);
        button.Filled = false;
        button.ActiveGlyph = null;
        button.Glyph = there ? Icons.OnServer : Icons.ToServer;
        button.IsActive = there;
        button.Busy = !there && Sending(entry);
        button.Opacity = 1;
        button.IsEnabled = server is { LibraryOnly: false };
        Label(button, there ? Lang.T("Auf deinem Server") : button.Busy ? Lang.T("Wird auf den Server geladen …") : Icons.ServerText);
    }

    private void RowHeartClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Track track) ToggleHeart(track);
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
            <= 0 => Lang.T("Heute"), 1 => Lang.T("Gestern"), var days and < 31 => Lang.F("Vor {0} {0?Tag:Tagen}", days), _ => date.ToString("d", Lang.Culture)
        };
    }

    // Nach Wiedergabewechsel oder Favorit die sichtbaren Zeilen nachziehen.
    private void MarkRows()
    {
        RowsMarked?.Invoke();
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
        Cell(1, Lang.T("TITEL"), SortKey.Title, 2);
        Cell(3, Lang.T("KÜNSTLER"), SortKey.Artist);
        Cell(4, "ALBUM", SortKey.Album);
        Cell(5, Lang.T("ERSCHIENEN"), SortKey.Released);
        Cell(6, Lang.T("HINZUGEFÜGT"), SortKey.Added);
        Cell(7, Lang.T("LÄNGE"), SortKey.Duration, side: HorizontalAlignment.Right);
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
            // Playlists sortieren nicht nach Dauer, dort ist der Kopf nur eine Überschrift.
            var sorts = !(key == SortKey.Duration && page == "Detail" && detail?.List != null);
            button.IsHitTestVisible = button.IsTabStop = sorts;
            Label(button, !sorts ? Lang.T("Länge") : Lang.T("Sortieren nach ") + (key == SortKey.Default ? Lang.T("Standardreihenfolge") : text.ToLowerInvariant()));
        }
    }
}
