using System.Net;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;

namespace JellycloudMusic;

// Auf dem Server gespeicherte Künstlerfotos: in der Mediathek zeigen und als Administrator ändern.
public sealed partial class MainWindow
{
    // Mehr nimmt der Server nicht an.
    private const int LargestPhoto = 15 * 1024 * 1024;
    private Dictionary<string, (string Url, long Version)> artistPhotos = new(StringComparer.OrdinalIgnoreCase);

    private async Task LoadArtistPhotos(Downtify api, CancellationToken ct)
    {
        var found = new Dictionary<string, (string Url, long Version)>(StringComparer.OrdinalIgnoreCase);
        if (!api.IsSubsonic)
            try { foreach (var (name, photo) in await api.ArtistPhotos(artists.Select(a => a.Name).ToArray(), ct)) found[name] = photo; }
            // Ältere Server haben keine eigenen Fotos.
            catch (ApiException ex) when (ex.Status == HttpStatusCode.NotFound) { }
        if (server == api) artistPhotos = found;
    }

    private Task<(byte[] Bytes, Task<byte[]?>? Renewed)> SavedPhoto(Downtify api, string name, (string Url, long Version) photo,
        CancellationToken ct) => ServerPicture(api, FormattableString.Invariant($"artistphoto\n{name}\n{photo.Version}"),
            // „Nur Mediathek“ sperrt den Umweg über den Server; die Datei selbst bleibt erreichbar.
            token => api.LibraryOnly ? api.Bytes(string.Join('/', photo.Url.TrimStart('/').Split('/').Select(Uri.EscapeDataString)), token)
                : api.ArtistPhoto(name, token), ct);

    // true: Für diesen Künstler liegt ein eigenes Foto vor und kommt in das Bild; klappt das nicht, "otherwise".
    private bool ShowArtistPhoto(Image image, string name, Action otherwise)
    {
        if (server is not { } api || !artistPhotos.TryGetValue(name, out var photo)) return false;
        if (image.Tag is CancellationTokenSource pending) pending.Cancel();
        image.Tag = null;
        var key = FormattableString.Invariant($"artist:{name}:{photo.Version}");
        if (covers.TryGetValue(key, out var ready)) { image.Source = ready; return true; }
        image.Source = null;
        _ = Fill();
        return true;

        async Task Fill()
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            image.Tag = request;
            try
            {
                var (bytes, renewed) = await SavedPhoto(api, name, photo, request.Token);
                if (!PictureCache.IsPicture(bytes)) throw new InvalidDataException();
                var bitmap = new BitmapImage { DecodePixelWidth = 600 };
                await SetPicture(bitmap, bytes);
                if (request.IsCancellationRequested || api != server) return;
                Keep(key, bitmap);
                Put(image, bitmap);
                Renew(bitmap, renewed);
            }
            catch (Exception) when (!closed) { if (!request.IsCancellationRequested) otherwise(); }
            finally { if (ReferenceEquals(image.Tag, request)) image.Tag = null; }
        }
    }

    private async Task ChangeArtistPhoto(string name)
    {
        if (server is not { } api || !await EnsureWeb(admin: true) || api != server || dialogOpen) return;
        Func<Task>? chosen = null;
        ContentDialog? dialog = null;
        void Choose(Func<Task> what)
        {
            chosen = what;
            dialog!.Hide();
        }

        var panel = new StackPanel { Spacing = 14, Width = FormWidth };
        // Die Vorschläge kommen aus dem Netz; „Nur Mediathek“ sperrt sie.
        if (!api.LibraryOnly)
        {
            var status = new TextBlock { Text = Lang.T("Vorschläge werden gesucht …"), Foreground = Muted, TextWrapping = TextWrapping.Wrap };
            var gallery = new WrapPanel { Spacing = 10 };
            panel.Children.Add(status);
            panel.Children.Add(Scrolling(gallery, 320));
            _ = Suggest(status, gallery);
        }
        var own = new Button { Content = Lang.T("Eigenes Bild …"), CornerRadius = new CornerRadius(16) };
        own.Click += (_, _) => Choose(() => PickArtistPhoto(api, name));
        var reset = new Button { Content = Lang.T("Zurücksetzen"), CornerRadius = new CornerRadius(16), IsEnabled = artistPhotos.ContainsKey(name) };
        reset.Click += (_, _) => Choose(async () =>
        {
            await api.ResetArtistPhoto(name, lifetime.Token);
            await ArtistPhotoChanged(api, name, Lang.T("Künstlerfoto zurückgesetzt"));
        });
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { own, reset } });

        dialogOpen = true;
        try
        {
            dialog = NewDialog(Lang.T("Künstlerfoto ändern · ") + name, panel);
            dialog.CloseButtonText = Lang.T("Abbrechen");
            await dialog.ShowAsync();
        }
        finally { dialogOpen = false; }
        if (chosen != null && api == server) await chosen();

        async Task Suggest(TextBlock status, WrapPanel gallery)
        {
            try
            {
                var found = await api.ArtistPhotoChoices(name, lifetime.Token);
                status.Text = found.Length == 0 ? Lang.T("Keine Vorschläge gefunden.") : Lang.T("Ein Klick übernimmt das Foto.");
                foreach (var choice in found)
                {
                    var picture = new Image { Stretch = Stretch.UniformToFill };
                    var tile = new StackPanel { Spacing = 4, Width = 92 };
                    tile.Children.Add(new Border { Width = 92, Height = 92, CornerRadius = new CornerRadius(46), Background = Ink(30, 30, 38), Child = picture });
                    var from = choice.Source == "youtube" ? "YouTube Music" : choice.Source == "deezer" ? "Deezer" : choice.Source;
                    tile.Children.Add(new TextBlock { Text = choice.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
                    tile.Children.Add(new TextBlock { Text = from, FontSize = 11, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center });
                    var button = new Button { Content = tile, Padding = new Thickness(6), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(16) };
                    Label(button, choice.Name + " · " + from);
                    button.Click += (_, _) => Choose(async () =>
                    {
                        Message(Notice, Lang.T("Künstlerfoto wird übernommen …"));
                        await api.SetArtistPhoto(name, choice, lifetime.Token);
                        await ArtistPhotoChanged(api, name, Lang.T("Künstlerfoto gespeichert"));
                    });
                    gallery.Children.Add(button);
                    ShowWebCover(picture, choice.ImageUrl, 200);
                }
            }
            catch (Exception) when (!closed) { status.Text = Lang.T("Vorschläge konnten nicht geladen werden."); }
        }
    }

    private async Task PickArtistPhoto(Downtify api, string name)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        foreach (var ext in new[] { ".jpg", ".jpeg", ".png", ".webp" }) picker.FileTypeFilter.Add(ext);
        if (await picker.PickSingleFileAsync() is not { } file || api != server) return;
        if (new FileInfo(file.Path).Length > LargestPhoto) { Message(Notice, Lang.T("Das Bild ist größer als 15 MB.")); return; }
        var type = file.FileType.ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
        var bytes = await File.ReadAllBytesAsync(file.Path, lifetime.Token);
        Message(Notice, Lang.T("Künstlerfoto wird übernommen …"));
        await api.UploadArtistPhoto(name, bytes, type, lifetime.Token);
        await ArtistPhotoChanged(api, name, Lang.T("Künstlerfoto gespeichert"));
    }

    private async Task ArtistPhotoChanged(Downtify api, string name, string done)
    {
        await LoadArtistPhotos(api, lifetime.Token);
        if (api != server) return;
        // Auch die gezeichneten Mix-Cover nehmen das neue Foto.
        ForgetFaces();
        headerKey = "";
        RefreshView();
        Message(Notice, done);
    }
}
