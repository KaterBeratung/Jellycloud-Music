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
        SetSource("videos", Lang.T("Musikvideos"), () => Open(VideosView()));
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
        var shown = page == "Player" && mirror == null && (clip != null || preparing != null);
        VideoFrame.SetMediaPlayer(shown && clip != null && FullVideo.Visibility != Visibility.Visible ? player : null);
        VideoBox.Visibility = V(shown);
        BigFrame.Visibility = V(!shown);
        var current = queue.Current;
        var available = mirror == null && current != null && current.Video == null && VideoOf(current) != null;
        VideoButton.Visibility = V(available);
        VideoLabel.Text = clip != null || preparing != null ? Lang.T("Cover zeigen") : Lang.T("Video ansehen");
        FullButton.Visibility = V(mirror == null && clip != null);
        UpdateVideoWait();
        ArrangeBig();
    }

    // Bis das Bild wirklich läuft, steht in der schwarzen Fläche, worauf man wartet.
    private void UpdateVideoWait()
    {
        var pending = preparing != null || clip != null && player.PlaybackSession.NaturalDuration.TotalSeconds <= 0;
        VideoWait.Visibility = V(pending);
        VideoWaitRing.IsActive = pending;
        if (pending) VideoWaitText.Text = preparing is { } since
            ? Lang.F("Dein Server lädt die Vorschau herunter … {0:0} s", since.Elapsed.TotalSeconds)
            : Lang.T("Video wird geladen …");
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
        kit.Title(Lang.T("Musikvideos"), Lang.T("Gespeicherte Videos deiner Titel"));
        kit.Add(VideoSearchBox(""));
        await LoadVideos(kit.Api, kit.Ct);
        if (videos.Length == 0)
        {
            kit.Note(Lang.T("Noch keine Musikvideos gespeichert. Suche oben eines oder wähle bei einem Titel „Musikvideo suchen“."));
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
            var card = VideoCard(picture, video.Title, video.Artist, video.Duration, () => PlayVideos(shown, at), null);
            RightClick(card, (anchor, point) => ShowSongMenu(VideoTrack(video), anchor, at: point));
            wall.Children.Add(card);
        }
        kit.Add(wall);
    });

    private View VideoSearchView(string query) => new("Videos", async kit =>
    {
        kit.Title("Videos: " + query, Lang.T("Treffer bei YouTube Music. Antippen zeigt eine Vorschau."), "ONLINE");
        kit.Add(VideoSearchBox(query));
        var data = await kit.Api.Get($"api/music-video/search?query={Downtify.Q(query)}&limit=18", kit.Ct);
        var hits = VideoHit.Parse(data);
        if (hits.Length == 0) { kit.Note(Lang.T("Keine Videos gefunden.")); return; }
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
                Label(load, Icons.ServerText + (hit.File != null ? Lang.T(" · Video zu deinem Titel") : Lang.T(" · Titel mit Video")));
                // Nur die Wolke lädt; dreht der Ring oder steht schon das Zeichen da, gibt es nichts zu tun.
                load.Click += (_, _) => { if (load.Content is PathIcon) Run(() => SaveVideo(hit, load), load); };
                corner = load;
            }
            wall.Children.Add(VideoCard(picture, hit.Title, hit.Artist, hit.Duration, () => Watch(hit), corner));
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
        void Busy() => Show(Icons.Ring(14), Lang.T("Wird auf den Server geladen …"));
        void There() => Show(ServerMark(26, onCover: true), Lang.T("Auf deinem Server"));
        Busy();
        var done = false;
        try
        {
            if (hit.File is { } file)
            {
                Message(Notice, Lang.T("Musikvideo wird auf den Server geladen · ") + hit.Title);
                try { await api.Post("api/music-video/download", new { file, video_id = hit.VideoId }, lifetime.Token); }
                catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
                {
                    Message(Notice, Lang.T("Der Server lädt das Video noch. Es erscheint danach unter „Musikvideos“."));
                    return;
                }
                There();
                done = true;
                await LoadVideos(api, lifetime.Token);
                Message(Notice, Lang.T("Musikvideo auf dem Server gespeichert · ") + hit.Title);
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
        var box = new TextBox { PlaceholderText = Lang.T("Musikvideo suchen"), Text = query, Padding = new Thickness(18, 11, 18, 9) }.Capsule();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, Lang.T("Musikvideo suchen"));
        var search = new PillButton { Content = Lang.T("Suchen"), Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(20, 0, 20, 0) };
        void Start() { if (box.Text.Trim().Length > 0 && server is { LibraryOnly: false }) Open(VideoSearchView(box.Text.Trim())); }
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Start(); } };
        search.Click += (_, _) => Start();
        Grid.SetColumn(search, 1);
        grid.Children.Add(box);
        grid.Children.Add(search);
        return grid;
    }

    // Wie die Albumkacheln, nur im Format des Videos.
    private FrameworkElement VideoCard(Image picture, string title, string subtitle, double seconds, Action play, FrameworkElement? corner)
    {
        var cover = new Border { Width = VideoWidth, Height = VideoHeight, CornerRadius = new CornerRadius(CardRadius), Background = Ink(30, 30, 38), Child = picture };
        var button = new Button
        {
            Padding = new Thickness(0), CornerRadius = cover.CornerRadius, Content = cover,
            Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0)
        };
        var length = seconds > 0 ? Track.Clock(seconds) : "";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, string.Join(", ", new[] { title, subtitle, length }.Where(x => x.Length > 0)));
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
        Label(start, Lang.F("{0} abspielen", title));
        start.Click += (_, _) => play();
        var art = new Grid();
        art.Children.Add(button);
        // Die Länge als Schild unten rechts auf dem Bild; beim Zeigen liegt der Play-Knopf darüber.
        if (length.Length > 0)
            art.Children.Add(new Border
            {
                Background = Ink(10, 10, 14, 200), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 8, 8),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
                Child = new TextBlock { Text = length, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Ink(245, 245, 247) }
            });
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
        catch { Put(picture, Fallback(seed)); }
    }
}
