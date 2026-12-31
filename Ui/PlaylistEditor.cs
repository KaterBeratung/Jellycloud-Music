using System.Collections.ObjectModel;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;

namespace JellycloudMusic;

// Eine Zeile im Bearbeiten-Fenster. Klasse statt Record: Derselbe Titel darf zweimal vorkommen.
public sealed class EditRow(string id, int occurrence, string title, string artist)
{
    public string Id => id;
    // Die wievielte Kopie dieses Titels in der Playlist, gezählt ab 0.
    public int Occurrence => occurrence;
    public string Title => title;
    public string Artist => artist;
}

// „Playlist bearbeiten“: Name, Bild, Reihenfolge und Entfernen an einer Stelle.
public sealed partial class MainWindow
{
    private ObservableCollection<EditRow>? editRows;

    private void RemoveEditRow(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is EditRow row) editRows?.Remove(row);
    }

    private async Task EditList(Playlist list)
    {
        var api = server;
        var shelf = lists.FirstOrDefault(l => l.List!.Name == list.Name) ?? new Shelf(list.Title, "", [], list);
        var muted = (Brush)Application.Current.Resources["Muted"];

        const double Side = 112;
        var preview = new Border { Width = Side, Height = Side, CornerRadius = new CornerRadius(18), Child = (UIElement)ListArt(shelf, Side) };
        var name = new TextBox { Header = "Name", Text = list.Title };
        var head = new Grid { ColumnSpacing = 18 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.Children.Add(preview);
        var fields = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        fields.Children.Add(name);
        Grid.SetColumn(fields, 1);
        head.Children.Add(fields);

        (byte[] Bytes, string Type)? picked = null;
        var dropCover = false;
        // Ein eigenes Bild gibt es nur bei selbst angelegten Playlists auf dem Server.
        if (api is { IsSubsonic: false } && list.Manual)
        {
            var choose = new Button { Content = Lang.T("Bild wählen") };
            var clear = new Button { Content = Lang.T("Bild entfernen"), Visibility = V(list.Cover is { Length: > 0 }) };
            choose.Click += async (_, _) =>
            {
                try
                {
                    var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                    foreach (var ext in new[] { ".jpg", ".jpeg", ".png", ".webp" }) picker.FileTypeFilter.Add(ext);
                    if (await picker.PickSingleFileAsync() is not { } file) return;
                    var type = file.FileType.ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
                    picked = (await File.ReadAllBytesAsync(file.Path, lifetime.Token), type);
                    dropCover = false;
                    preview.Child = new Image { Stretch = Stretch.UniformToFill, Source = new BitmapImage(new Uri(file.Path)) { DecodePixelWidth = 300 } };
                    clear.Visibility = Visibility.Visible;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
                { Message(Notice, Lang.T("Das Bild konnte nicht gelesen werden.")); }
            };
            clear.Click += (_, _) =>
            {
                picked = null;
                dropCover = list.Cover is { Length: > 0 };
                preview.Child = (UIElement)ListArt(shelf, Side, custom: false);
                clear.Visibility = Visibility.Collapsed;
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(choose);
            buttons.Children.Add(clear);
            fields.Children.Add(buttons);
        }

        var panel = new StackPanel { Spacing = 16, Width = FormWidth };
        panel.Children.Add(head);

        var seen = new Dictionary<string, int>();
        var original = list.TrackIds.Select(id =>
        {
            var occurrence = seen.GetValueOrDefault(id);
            seen[id] = occurrence + 1;
            var track = index.GetValueOrDefault(id);
            return new EditRow(id, occurrence, track?.Title ?? Lang.T("Nicht verfügbarer Titel"), track?.Artist ?? "");
        }).ToArray();
        var rows = editRows = new ObservableCollection<EditRow>(original);
        if (list.Manual && original.Length > 0)
        {
            var songs = new StackPanel { Spacing = 6 };
            songs.Children.Add(new TextBlock { Text = Lang.T("Titel · zum Sortieren ziehen"), FontSize = 12, Foreground = muted });
            songs.Children.Add(new ListView
            {
                ItemsSource = rows, ItemTemplate = (DataTemplate)Root.Resources["EditRow"], Height = Math.Min(312, original.Length * 56),
                CanReorderItems = true, CanDragItems = true, AllowDrop = true, SelectionMode = ListViewSelectionMode.None
            });
            panel.Children.Add(songs);
        }
        else if (!list.Manual)
            panel.Children.Add(new TextBlock
            {
                Text = api is { IsSubsonic: true } ? Lang.T("Diese Playlist füllt der Server selbst, du kannst sie nur umbenennen.")
                    : Lang.T("Diese Playlist kommt von einem Link. Die Titel bestimmt die Quelle, du kannst sie nur umbenennen."),
                Foreground = muted, TextWrapping = TextWrapping.Wrap
            });

        var content = Scrolling(panel, Math.Max(260, Root.ActualHeight - 280));
        var save = await ShowDialog(Lang.T("Playlist bearbeiten"), content, Lang.T("Speichern"));
        editRows = null;
        if (!save || api != server) return;

        var title = name.Text.Trim();
        if (title.Length == 0) title = list.Title;
        var rename = title != list.Title;
        if (rename && playlists.Any(p => p.Name != list.Name && p.Title.Equals(title, StringComparison.OrdinalIgnoreCase)))
        { Message(Notice, Lang.T("Es gibt schon eine Playlist mit diesem Namen.")); return; }

        var removed = list.Manual ? original.Where(r => !rows.Contains(r)).ToArray() : [];
        var order = list.Manual ? rows.Select(r => r.Id).ToArray() : list.TrackIds;
        var reorder = list.Manual && !order.SequenceEqual(original.Where(rows.Contains).Select(r => r.Id));
        if (!rename && !reorder && removed.Length == 0 && picked == null && !dropCover) return;

        var key = list.Name;
        if (api == null)
        {
            if (rename) key = title;
            playlists = playlists.Select(p => p.Name == list.Name ? p with { Name = key, TrackIds = order } : p).ToArray();
        }
        else
        {
            // Erst die Titel, solange die Playlist noch ihren alten Namen trägt.
            if (removed.Length > 0)
                await api.Remove(list, removed.Select(r => (r.Id, r.Occurrence)).ToArray(), lifetime.Token);
            if (reorder)
                await api.Order(list, order, lifetime.Token);
            if (rename)
            {
                // Importierte Playlists behalten bei Downtify ihren Namen und bekommen nur eine eigene Anzeige.
                if (!list.Manual && !api.IsSubsonic && !await EnsureWeb()) return;
                await api.Rename(list, title, lifetime.Token);
                if (list.Manual || api.IsSubsonic) key = title;
            }
        }
        settings.RenamePlaylistSort(list.Name, key);
        SaveSettings();
        // „Offline aktuell halten“ zieht beim Umbenennen mit.
        if (key != list.Name) offline?.Change(m => { if (m.Lists.Remove(list.Name)) m.Lists.Add(key); });
        // Die offene Seite folgt dem neuen Namen.
        if (key != list.Name && detail?.List?.Name == list.Name)
            detail = detail with { Name = title, List = detail.List with { Name = key, DisplayName = null } };

        if (api != null && (picked != null || dropCover) && await EnsureWeb())
        {
            var address = "api/library/playlists/cover?name=" + Downtify.Q(key);
            if (picked is { } image)
                await api.Upload(System.Net.Http.HttpMethod.Put, address, image.Bytes, image.Type, lifetime.Token);
            else await api.Delete(address, lifetime.Token);
            covers.Clear();
            pictures.Clear();
        }
        await PlaylistsChanged(Lang.T("Playlist gespeichert"));
    }

    // Das eigene Bild der Playlist, sonst das Mosaik aus ihren Covern.
    private UIElement ListArt(Shelf item, double size, bool custom = true)
    {
        if (!custom || server == null || item.List is not { Cover: { Length: > 0 } cover }) return Mosaic(item, size);
        var image = new Image { Stretch = Stretch.UniformToFill, Width = size, Height = size };
        image.Loaded += (_, _) => ShowListCover(image, item.Name, cover);
        image.Unloaded += UnloadCover;
        return image;
    }

    private async void ShowListCover(Image image, string seed, string cover)
    {
        if (image.Tag is CancellationTokenSource pending) pending.Cancel();
        image.Tag = null;
        Motion.Settle(image);
        if (server is not { } api) { image.Source = Fallback(seed); return; }
        var key = "list:" + Decode(image, 600) + ":" + cover;
        if (covers.TryGetValue(key, out var cached)) { image.Source = cached; return; }
        image.Source = null;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        image.Tag = request;
        try
        {
            var (bytes, renewed) = await ServerPicture(api, "list\n" + cover,
                token => api.Bytes("playlist-cover?file=" + Downtify.Q(cover), token), request.Token);
            var bitmap = new BitmapImage { DecodePixelWidth = Decode(image, 600) };
            await SetPicture(bitmap, bytes);
            if (request.IsCancellationRequested || api != server) return;
            Keep(key, bitmap);
            Put(image, bitmap);
            Renew(bitmap, renewed);
        }
        // Ohne Bild steht das Ersatzcover da, auch bei einer kaputten Datei: Die meldet Windows als ungültiges Argument,
        // und das beendete die App.
        catch { if (!request.IsCancellationRequested) Put(image, Fallback(seed)); }
        finally { if (ReferenceEquals(image.Tag, request)) image.Tag = null; }
    }
}
