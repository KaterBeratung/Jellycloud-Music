using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Was schon auf dem Server liegt, soll man überall sofort sehen: ein Haken im Kreis,
// und an den Titeln Format und Bitrate der Datei.
public sealed partial class MainWindow
{
    private Border ServerMark(double size = 20, bool onCover = false)
    {
        var mark = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            Background = (Brush)Application.Current.Resources["Accent"],
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = ServerGlyph(size)
        };
        // Auf hellen Covern hebt ein dunkler Ring den Haken ab.
        if (onCover) { mark.BorderThickness = new Thickness(2); mark.BorderBrush = Ink(12, 12, 16, 210); }
        Label(mark, Lang.T("Auf deinem Server"));
        return mark;
    }

    private static IconElement ServerGlyph(double size)
    {
        var icon = Icons.Make(Icons.OnServer, size * .7);
        icon.Foreground = Ink(21, 17, 39);
        return icon;
    }

    // Setzt Format und Bitrate vor eine Unterzeile, wenn der Titel auf dem Server liegt.
    private FrameworkElement Tagged(FrameworkElement line, Track? track)
    {
        if (track == null || Info(track).Length == 0) return line;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(new Border
        {
            Style = (Style)Application.Current.Resources["QualityChip"],
            Child = new TextBlock { Text = Info(track), Style = (Style)Application.Current.Resources["QualityText"] }
        });
        Grid.SetColumn(line, 1);
        grid.Children.Add(line);
        return grid;
    }

    private void ShowQuality(Track? track)
    {
        NowQualityText.Text = track?.Quality ?? "";
        BigQualityText.Text = track == null ? "" : Info(track);
        NowQuality.Visibility = V(NowQualityText.Text.Length > 0);
        BigQuality.Visibility = V(BigQualityText.Text.Length > 0);
    }

    private int OnServerCount(IEnumerable<CatalogEntry> rows) => rows.Count(row => Known(row) != null);

    // Schild am Titel: Format und Bitrate, auf Wunsch mit dem Erscheinungsjahr.
    private string Info(Track track, bool year = true) => string.Join(" · ",
        new[] { track.Quality, year && settings.ShowReleased && track.InLibrary ? track.Year : "" }.Where(x => x.Length > 0));

    // Lokale Kopie auf diesem PC: Pfeil, Ring beim Speichern, gefüllter Kreis, wenn sie da ist. Ein Klick speichert oder entfernt sie.
    private void Saved(StateButton button, Track track, bool wanted)
    {
        var possible = wanted && server != null && offline != null && track.InLibrary && track.LocalPath == null;
        button.Visibility = V(wanted);
        // Die Zeile kann vorher einen Titel aus dem Netz mit der Wolke gezeigt haben.
        button.Filled = true;
        button.ActiveGlyph = null;
        button.Glyph = Icons.ToPc;
        button.Opacity = possible ? 1 : 0;
        button.IsEnabled = possible;
        button.IsActive = possible && offline!.Find(track) != null;
        button.Busy = possible && !button.IsActive && saving.Contains(track.Id);
        Label(button, button.IsActive ? Lang.T("Auf diesem PC gespeichert · Kopie entfernen") : button.Busy ? Lang.T("Wird auf diesem PC gespeichert …") : Icons.PcText);
    }

    private void RowSaveClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Track track) return;
        if (track.Stream is not { } entry) Store(track);
        else if (!Arrived(entry) && !Sending(entry)) Run(() => Download([entry], entry.Name));
    }

    // „Anzeige“ am Ende des Tabellenkopfs: jede Angabe einzeln ein- oder ausblenden.
    private DropDownButton ViewMenu()
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        void Option(string text, bool on, Action<bool> set)
        {
            var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = on };
            item.Click += (_, _) => { set(item.IsChecked); ApplyView(); };
            menu.Items.Add(item);
        }
        Option("Format", settings.ShowFormat, on => settings.ShowFormat = on);
        Option("Bitrate", settings.ShowBitrate, on => settings.ShowBitrate = on);
        Option(Lang.T("Erscheinungsdatum"), settings.ShowReleased, on => settings.ShowReleased = on);
        Option("Album", settings.ShowAlbum, on => settings.ShowAlbum = on);
        Option(Lang.T("Hinzugefügt am"), settings.ShowAdded, on => settings.ShowAdded = on);
        Option(Lang.T("Knopf „Auf diesem PC speichern“"), settings.ShowDownload, on => settings.ShowDownload = on);
        var button = new DropDownButton
        {
            Content = Lang.T("ANZEIGE"), Flyout = menu, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0), Padding = new Thickness(12, 5, 12, 5),
            CornerRadius = new CornerRadius(14), Height = 28, Margin = new Thickness(0, 0, 0, 6),
            Foreground = (Brush)Application.Current.Resources["Muted"], HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Label(button, Lang.T("Angaben ein- oder ausblenden"));
        return button;
    }

    // Die Wahl gilt sofort und überall.
    private void ApplyView()
    {
        ApplyQuality();
        SaveSettings();
        MarkColumns();
        MarkRows();
        ShowQuality(queue.Current);
    }

    private void ApplyQuality() => (Track.ShowFormat, Track.ShowBitrate) = (settings.ShowFormat, settings.ShowBitrate);

    // ---------- Liegt das schon auf dem Server? ----------

    private Track[]? indexed;
    private SongIndex index_ = new([]);
    private Dictionary<string, Track> files = [];
    // Was Downtify selbst wiedererkannt hat (Titel aus dem Netz, Pfad der Datei) und wonach schon gefragt wurde.
    private readonly Dictionary<string, string> matched = [];
    private readonly HashSet<string> asked = [];

    private SongIndex Owned
    {
        get
        {
            if (ReferenceEquals(indexed, library)) return index_;
            indexed = library;
            files = library.Where(t => t.File != null).DistinctBy(t => Slashed(t.File!)).ToDictionary(t => Slashed(t.File!));
            // Nach neuen Downloads lohnt sich die Frage an den Server noch einmal.
            asked.Clear();
            return index_ = new SongIndex(library);
        }
    }

    private static string Slashed(string path) => path.Replace('\\', '/');
    private static string Mark(CatalogEntry entry) => entry.Name + "\n" + entry.By + "\n" + entry.Album;

    // Derselbe Titel in der Mediathek, gleich von welchem Album.
    private Track? Known(CatalogEntry entry) => Owned.Find(entry.Name, entry.Artists, entry.Album)
        ?? (matched.TryGetValue(Mark(entry), out var file) ? files.GetValueOrDefault(file) : null);

    // Fragt zusätzlich Downtify: Der Server erkennt Titel auch an ISRC, Spotify- oder YouTube-Kennung,
    // selbst wenn sie dort anders heißen.
    private async Task<CatalogEntry[]> FindOnServer(CatalogEntry[] rows, CancellationToken ct)
    {
        if (server is not { } api) return rows;
        var open = rows.Where(r => Known(r) == null && !asked.Contains(Mark(r))).ToArray();
        foreach (var part in open.Chunk(200))
        {
            var data = await Optional(api.Post("api/library/lookup",
                new { songs = part.Select(r => r.Data).ToArray(), detailed = true }, ct), ct);
            if (server != api) break;
            foreach (var entry in part) asked.Add(Mark(entry));
            foreach (var match in data.Items("matches"))
                if (match.Int("input_index", -1) is var i && i >= 0 && i < part.Length
                    && match.Obj("row").Str("file") is { Length: > 0 } file)
                    matched[Mark(part[i])] = Slashed(file);
        }
        return rows;
    }

    // Stammt die vorhandene Fassung von einem anderen Album, sagt der Knopf, von welchem.
    private static string ServerHint(CatalogEntry entry, Track known) =>
        known.Album.Length > 0 && SongIndex.Fold(known.Album) != SongIndex.Fold(entry.Album)
            ? Lang.F("Auf deinem Server, im Album „{0}“ · abspielen", known.Album)
            : Lang.T("Auf deinem Server · abspielen");

    // Eine Veröffentlichung gilt als vorhanden, wenn das Album da ist, bei Singles auch der Titel selbst.
    private bool OnServer(string name, string artist, string kind) =>
        InLibraryAlbum(name, artist) || kind == "Single" && Owned.Find(name, [artist]) != null;

    // Auf der Seite eines Künstlers steht gleich oben, was man von ihm schon hat.
    private Button OnServerRow(PageKit kit, Shelf local)
    {
        var records = local.Tracks.Select(t => t.Album).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var count = (local.Tracks.Length == 1 ? Lang.T("1 Titel") : local.Tracks.Length + Lang.T(" Titel"))
            + (records == 0 ? "" : records == 1 ? Lang.T(" · 1 Album") : Lang.F(" · {0} Alben", records));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = Lang.T("Auf deinem Server"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = count, FontSize = 13, Foreground = Muted });

        var grid = new Grid { ColumnSpacing = 12 };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var parts = new[]
        {
            (FrameworkElement)kit.Cover(local.Tracks[0], local.Name, 48), text, ServerMark(22),
            new FontIcon { Glyph = "\uE76C", FontSize = 12, Foreground = Muted, Margin = new Thickness(0, 0, 6, 0) }
        };
        for (var i = 0; i < parts.Length; i++) { Grid.SetColumn(parts[i], i); grid.Children.Add(parts[i]); }

        var row = new Button
        {
            Content = grid, Padding = new Thickness(8), CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(0),
            Background = Ink(255, 255, 255, 14), MinWidth = 300, HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, Lang.T("Auf deinem Server: ") + count);
        row.Click += (_, _) => Enter(local);
        return row;
    }
}
