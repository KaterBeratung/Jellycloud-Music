using JellycloudMusic.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace JellycloudMusic;

// Musikvideos: die gespeicherten ansehen, weitere suchen und zum Titel dazuladen, abgespielt im großen Player.
public sealed partial class MainWindow
{
    private const double VideoWidth = 248, VideoHeight = 140;

    private MusicVideo[] videos = [];
    private readonly Dictionary<string, BitmapImage> posters = [];
    // Im großen Player läuft statt des Tons das Video, sofern der Titel eines hat.
    private bool videoMode;
    private MediaRelay? clip;
    // Solange der Server eine Vorschau noch holt: seit wann gewartet wird.
    private System.Diagnostics.Stopwatch? preparing;

    private MusicVideo? VideoOf(Track track) => track.Video
        ?? (track.File is { } file ? videos.FirstOrDefault(v => v.File != null && Slashed(v.File) == Slashed(file)) : null);

    private async Task LoadVideos(Downtify api, CancellationToken ct)
    {
        var data = await Optional(api.Get("api/music-videos", ct), ct);
        if (server == api) videos = MusicVideo.Saved(data);
    }

    // Die Titel der Mediathek bleiben, was sie sind, mit Favoriten und allem; alles andere spielt nur als Video.
    private Track VideoTrack(MusicVideo video)
    {
        _ = Owned;
        return video.File != null && files.TryGetValue(Slashed(video.File), out var own) ? own
            : new Track("video:" + video.Path, video.Title, video.Artist, "", video.Duration, Codec: "Video") { Video = video };
    }

    private void PlayVideos(MusicVideo[] list, int at)
    {
        if (list.Length == 0) return;
        var tracks = list.Select(VideoTrack).ToArray();
        queue.Set(tracks, tracks[Math.Clamp(at, 0, tracks.Length - 1)]);
        SetSource("videos", "Musikvideos", () => Open(VideosView()));
        playerTab = 0;
        if (page != "Player") Go("Player", remember: true);
        videoMode = true;
        PlayChosen(queue.Current!);
    }

    private void ShowVideoOf(Track track)
    {
        if (queue.Current?.Id != track.Id) queue.Set([track], track);
        playerTab = 0;
        if (page != "Player") Go("Player", remember: true);
        SwitchVideo(true);
    }

    // Wechselt zwischen Bild und Video und macht an derselben Stelle weiter.
    private void SwitchVideo(bool on)
    {
        if (queue.Current is not { } track) return;
        videoMode = on;
        PlayChosen(track, media != null ? player.PlaybackSession.Position.TotalSeconds : 0);
    }

    private void ToggleVideo(object sender, RoutedEventArgs e) => SwitchVideo(clip == null && preparing == null);

    // ---------- Anzeige im großen Player ----------

    private void ShowVideo()
    {
        var shown = page == "Player" && (clip != null || preparing != null);
        VideoFrame.SetMediaPlayer(shown && clip != null && FullVideo.Visibility != Visibility.Visible ? player : null);
        VideoBox.Visibility = V(shown);
        BigFrame.Visibility = V(!shown);
        var current = queue.Current;
        var available = current != null && current.Video == null && VideoOf(current) != null;
        VideoButton.Visibility = V(available);
        VideoLabel.Text = clip != null || preparing != null ? "Cover zeigen" : "Video ansehen";
        FullButton.Visibility = V(clip != null);
        UpdateVideoWait();
        // Ein Video braucht Breite: Es bekommt den größeren Teil, schmal steht es allein.
        var narrow = Root.ActualWidth - NavShell.ActualWidth < 720;
        Expanded.ColumnDefinitions[0].Width = new GridLength(shown ? 15 : 9, GridUnitType.Star);
        Expanded.ColumnDefinitions[1].Width = new GridLength(shown ? 9 : 11, GridUnitType.Star);
        LargeArt.Visibility = V(!narrow || shown);
        DetailPanel.Visibility = V(!(narrow && shown));
        Grid.SetColumnSpan(LargeArt, narrow && shown ? 2 : 1);
        Grid.SetColumn(DetailPanel, narrow ? 0 : 1);
        Grid.SetColumnSpan(DetailPanel, narrow ? 2 : 1);
    }

    // Bis das Bild wirklich läuft, steht in der schwarzen Fläche, worauf man wartet.
    private void UpdateVideoWait()
    {
        var pending = preparing != null || clip != null && player.PlaybackSession.NaturalDuration.TotalSeconds <= 0;
        VideoWait.Visibility = V(pending);
        VideoWaitRing.IsActive = pending;
        if (pending) VideoWaitText.Text = preparing is { } since
            ? $"Dein Server lädt die Vorschau herunter … {since.Elapsed.TotalSeconds:0} s"
            : "Video wird geladen …";
    }

    private void SizeVideo(object sender, SizeChangedEventArgs e)
    {
        var height = Math.Round(Math.Min(e.NewSize.Width * 9 / 16, Math.Max(120, Expanded.ActualHeight - 190)));
        if (VideoBox.Height != height) VideoBox.Height = height;
    }

    private void FullScreen(object sender, RoutedEventArgs e) => SetFullScreen(FullVideo.Visibility != Visibility.Visible);
    private void FullScreenTapped(object sender, DoubleTappedRoutedEventArgs e) => SetFullScreen(FullVideo.Visibility != Visibility.Visible);

    private void SetFullScreen(bool on)
    {
        if (on && clip == null || on == (FullVideo.Visibility == Visibility.Visible)) return;
        FullVideo.Visibility = V(on);
        VideoFrame.SetMediaPlayer(on ? null : player);
        FullFrame.SetMediaPlayer(on ? player : null);
        AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
        if (on) FullClose.Focus(FocusState.Programmatic);
        else ShowVideo();
    }

    // ---------- Seite ----------

    private View VideosView() => new("Videos", async kit =>
    {
        kit.Title("Musikvideos", "Gespeicherte Videos deiner Titel");
        kit.Add(VideoSearchBox(""));
        await LoadVideos(kit.Api, kit.Ct);
        if (videos.Length == 0)
        {
            kit.Note("Noch keine Musikvideos gespeichert. Suche oben eines oder wähle bei einem Titel „Musikvideo suchen“.");
            return;
        }
        var shown = videos;
        kit.Actions(
            kit.Play(() => PlayVideos(shown, 0)),
            kit.Shuffle(() => { SetShuffle(true); PlayVideos(shown, Random.Shared.Next(shown.Length)); }, shown.Length > 1));
        var wall = new WrapPanel { Spacing = CardGap, Margin = new Thickness(-CardPadding, -8, -CardPadding, 0) };
        for (var i = 0; i < shown.Length; i++)
        {
            var (video, at) = (shown[i], i);
            var picture = new Image { Stretch = Stretch.UniformToFill };
            if (video.Poster != null) ShowPoster(picture, video.Title, kit.Api, video.Poster, kit.Ct);
            else picture.Source = Fallback(video.Title);
            wall.Children.Add(VideoCard(picture, video.Title, video.Artist, () => PlayVideos(shown, at), null));
        }
        kit.Add(wall);
    });

    private View VideoSearchView(string query) => new("Videos", async kit =>
    {
        kit.Title("Videos: " + query, "Treffer bei YouTube Music. Antippen zeigt eine Vorschau.", "ONLINE");
        kit.Add(VideoSearchBox(query));
        var data = await kit.Api.Get($"api/music-video/search?query={Downtify.Q(query)}&limit=18", kit.Ct);
        var hits = VideoHit.Parse(data);
        if (hits.Length == 0) { kit.Note("Keine Videos gefunden."); return; }
        var wall = new WrapPanel { Spacing = CardGap, Margin = new Thickness(-CardPadding, -8, -CardPadding, 0) };
        foreach (var hit in hits)
        {
            var picture = new Image { Stretch = Stretch.UniformToFill };
            if (hit.Thumbnail != null)
            {
                Motion.Arrive(picture);
                picture.Source = new BitmapImage(new Uri(hit.Thumbnail)) { DecodePixelWidth = 500 };
            }
            else picture.Source = Fallback(hit.Title);
            FrameworkElement corner;
            if (hit.Saved) corner = ServerMark(26, onCover: true);
            else
            {
                var load = new Button
                {
                    Content = Icons.Make(Icons.ToServer, 14), Width = 34, Height = 34, Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(0), Background = Ink(10, 10, 14, 200)
                };
                Label(load, Icons.ServerText + (hit.File != null ? " · Video zu deinem Titel" : " · Titel mit Video"));
                // Nur die Wolke lädt; dreht der Ring oder steht schon das Zeichen da, gibt es nichts zu tun.
                load.Click += (_, _) => { if (load.Content is PathIcon) Run(() => SaveVideo(hit, load), load); };
                corner = load;
            }
            var seconds = hit.Duration > 0 ? " · " + Track.Clock(hit.Duration) : "";
            wall.Children.Add(VideoCard(picture, hit.Title, hit.Artist + seconds, () => Watch(hit), corner));
        }
        kit.Add(wall);
    });

    private void Watch(VideoHit hit)
    {
        if (hit.Saved && videos.FirstOrDefault(v => v.File != null && hit.File != null && Slashed(v.File) == Slashed(hit.File)) is { } own)
        { PlayVideos([own], 0); return; }
        PlayVideos([new MusicVideo(hit.SongTitle, hit.Artist, hit.Duration, hit.PreviewPath)], 0);
    }

    // Gehört das Video zu einem Titel der Mediathek, kommt es daneben; sonst lädt der Server Titel und Video zusammen.
    private async Task SaveVideo(VideoHit hit, Button load)
    {
        if (server is not { } api) return;
        var (cloud, label) = (load.Content, Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(load));
        void Show(object content, string text) { load.Content = content; Label(load, text); }
        void Busy() => Show(Icons.Ring(14), "Wird auf den Server geladen …");
        void There() => Show(ServerMark(26, onCover: true), "Auf deinem Server");
        Busy();
        var done = false;
        try
        {
            if (hit.File is { } file)
            {
                Message(Notice, "Musikvideo wird auf den Server geladen · " + hit.Title);
                try { await api.Post("api/music-video/download", new { file, video_id = hit.VideoId }, lifetime.Token); }
                catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
                {
                    Message(Notice, "Der Server lädt das Video noch. Es erscheint danach unter „Musikvideos“.");
                    return;
                }
                There();
                done = true;
                await LoadVideos(api, lifetime.Token);
                Message(Notice, "Musikvideo auf dem Server gespeichert · " + hit.Title);
                return;
            }
            var artists = string.Concat(hit.Artists.Select(a => "&artist=" + Downtify.Q(a)));
            var row = await api.Get($"api/music-video/song?title={Downtify.Q(hit.SongTitle)}{artists}&duration={(int)hit.Duration}&video_id={hit.VideoId}", lifetime.Token);
            var entry = new CatalogEntry(row);
            await Download([entry], hit.SongTitle);
            if (!Sending(entry) && !Arrived(entry)) return;
            done = true;
            Follow(load, () =>
            {
                if (Arrived(entry)) There();
                else if (Sending(entry)) Busy();
                else Show(cloud, label);
            });
        }
        finally { if (!done) Show(cloud, label); }
    }

    private UIElement VideoSearchBox(string query)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 660 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox { PlaceholderText = "Musikvideo suchen", Text = query, Padding = new Thickness(18, 11, 18, 9) }.Capsule();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "Musikvideo suchen");
        var search = new PillButton { Content = "Suchen", Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(20, 0, 20, 0) };
        void Start() { if (box.Text.Trim().Length > 0 && server is { LibraryOnly: false }) Open(VideoSearchView(box.Text.Trim())); }
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Start(); } };
        search.Click += (_, _) => Start();
        Grid.SetColumn(search, 1);
        grid.Children.Add(box);
        grid.Children.Add(search);
        return grid;
    }

    // Wie die Albumkacheln, nur im Format des Videos.
    private FrameworkElement VideoCard(Image picture, string title, string subtitle, Action play, FrameworkElement? corner)
    {
        var cover = new Border { Width = VideoWidth, Height = VideoHeight, CornerRadius = new CornerRadius(CardRadius), Background = Ink(30, 30, 38), Child = picture };
        var button = new Button
        {
            Padding = new Thickness(0), CornerRadius = cover.CornerRadius, Content = cover,
            Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0)
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, title + ", " + subtitle);
        button.Click += (_, _) => play();
        var card = new StackPanel
        {
            Width = VideoWidth + 2 * CardPadding, Spacing = 3, Padding = new Thickness(CardPadding),
            CornerRadius = new CornerRadius(CardRadius + CardPadding)
        };
        Hover.Quiet(button);
        Hover.Whole(card, play);
        var start = new Button
        {
            Content = new FontIcon { Glyph = "\uF5B0", FontSize = 16, Margin = new Thickness(2, 0, 0, 0) }, Width = 42, Height = 42, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(21), Background = (Brush)Application.Current.Resources["Accent"],
            Foreground = Ink(21, 17, 39), BorderThickness = new Thickness(0), Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 8)
        };
        Label(start, title + " abspielen");
        start.Click += (_, _) => play();
        var art = new Grid();
        art.Children.Add(button);
        art.Children.Add(start);
        if (corner != null)
        {
            corner.HorizontalAlignment = HorizontalAlignment.Right;
            corner.VerticalAlignment = VerticalAlignment.Top;
            corner.Margin = new Thickness(0, 8, 8, 0);
            art.Children.Add(corner);
        }
        Hover.Card(card, button, start, 1.02f);
        card.Children.Add(art);
        card.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0) });
        card.Children.Add(new TextBlock { Text = subtitle, FontSize = 13, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis });
        return card;
    }

    // Die Standbilder gibt der Server nur mit Anmeldung heraus.
    private async void ShowPoster(Image picture, string seed, Downtify api, string path, CancellationToken ct)
    {
        try
        {
            if (!posters.TryGetValue(path, out var image))
            {
                var bytes = await api.Bytes(path, ct);
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(bytes);
                    await writer.StoreAsync();
                }
                image = new BitmapImage { DecodePixelWidth = 500 };
                await image.SetSourceAsync(stream);
                if (posters.Count > 300) posters.Clear();
                posters[path] = image;
            }
            Put(picture, image);
        }
        // Ohne Standbild steht das Ersatzbild da.
        catch (Exception ex) when (ex is ApiException or HttpRequestException or OperationCanceledException or System.Runtime.InteropServices.COMException)
        { Put(picture, Fallback(seed)); }
    }
}
