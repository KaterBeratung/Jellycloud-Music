using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Reiter der großen Ansicht: ähnliche Songs mit Radios und die Angaben zum Titel.
public sealed partial class MainWindow
{
    // Ähnliche Titel je Titel und die Netztitel der Künstler-Radios je Künstler, bis zur Abmeldung gemerkt.
    // Wer fragt, während schon gefragt wird, wartet mit.
    private readonly Dictionary<string, Task<Track[]>> similar = new();
    private readonly Dictionary<string, Task<Track[]>> radios = new(StringComparer.OrdinalIgnoreCase);

    private static Task<Track[]> Once(Dictionary<string, Task<Track[]>> kept, string key, Func<Task<Track[]>> load)
    {
        if (kept.TryGetValue(key, out var known) && !known.IsFaulted && !known.IsCanceled) return known;
        if (kept.Count > 40) kept.Clear();
        return kept[key] = load();
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 19, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2)
    };

    // Erst beim Dienst für ähnliche Titel fragen, sonst aus der eigenen Mediathek wählen.
    private Task<Track[]> SimilarTracks(Track track) => Once(similar, track.Id, () => FindSimilar(track));

    private async Task<Track[]> FindSimilar(Track track)
    {
        var tracks = Array.Empty<Track>();
        if (server is { LibraryOnly: false } api)
        {
            var artist = track.Artist.Split(',', ';')[0].Trim();
            var data = await Optional(api.Get($"api/similar/tracks?artist={Downtify.Q(artist)}&track={Downtify.Q(track.Title)}&limit=25", lifetime.Token), lifetime.Token);
            tracks = (await FindOnServer(Allowed(Entries(data.Items("tracks"))), lifetime.Token)).Select(StreamTrack).Where(t => t.Id != track.Id).ToArray();
        }
        if (tracks.Length == 0)
        {
            var near = library.Where(t => t.Id != track.Id && (t.Artist.Equals(track.Artist, StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(track.Genre) && t.Genre == track.Genre)).ToArray();
            Random.Shared.Shuffle(near);
            tracks = near.Take(25).ToArray();
        }
        return tracks;
    }

    private async void ShowSimilarPane(Track track)
    {
        // Die Fläche der Empfehlungen ragt wie überall in den Rand, damit ihre Cover bündig unter den Überschriften stehen.
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 14, 24), Padding = new Thickness(8, 0, 0, 0) };
        ExtraPane.Margin = new Thickness(-8, 0, 0, 0);
        ExtraPane.Content = panel;
        panel.Children.Add(Caption(Lang.T("Mixe und Radio")));
        var mixes = new WrapPanel { Spacing = 12 };
        var artist = track.Artist.Split(',', ';')[0].Trim();
        if (artist.Length > 0)
        {
            mixes.Children.Add(MixCard(track, Lang.T("Künstler-Radio"), artist, () => ArtistRadio(artist, track)));
            // Schon jetzt zusammenstellen, dann steht es beim Klick bereit.
            _ = RadioOnline(artist);
        }
        mixes.Children.Add(MixCard(track, Lang.T("Titel-Radio"), track.Title, () => TrackRadio(track)));
        panel.Children.Add(mixes);
        panel.Children.Add(Caption(Lang.T("Titel-Empfehlungen")));
        var ring = new ProgressRing { IsActive = true, Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(ring);
        try
        {
            var tracks = await SimilarTracks(track);
            if (!ReferenceEquals(ExtraPane.Content, panel)) return;
            panel.Children.Remove(ring);
            if (tracks.Length == 0) panel.Children.Add(new TextBlock { Text = Lang.T("Keine Empfehlungen gefunden."), Foreground = (Brush)Application.Current.Resources["Muted"] });
            foreach (var item in tracks) panel.Children.Add(SuggestionRow(tracks, item));
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(ExtraPane.Content, panel)) return;
            panel.Children.Remove(ring);
            HandleError(ex);
        }
    }

    private Button MixCard(Track track, string kind, string name, Func<Task> start)
    {
        var art = new Grid { Width = 140, Height = 96 };
        art.Children.Add(Picture(track, track.Key));
        var text = new StackPanel { Padding = new Thickness(10, 7, 10, 8), Background = Ink(48, 30, 58, 235) };
        text.Children.Add(new TextBlock { Text = kind, FontSize = 12, Foreground = (Brush)Application.Current.Resources["Accent"] });
        text.Children.Add(new TextBlock { Text = name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var stack = new StackPanel { Width = 140 };
        stack.Children.Add(art);
        stack.Children.Add(text);
        var button = new Button { Content = stack, Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(16) };
        Label(button, kind + " " + name);
        button.Click += (_, _) => Run(async () =>
        {
            var shade = new Grid { Background = Ink(0, 0, 0, 120), Children = { new ProgressRing { IsActive = true, Width = 32, Height = 32 } } };
            art.Children.Add(shade);
            try { await start(); }
            finally { art.Children.Remove(shade); }
        }, button);
        return button.Press(1.04f, .97f);
    }

    private Grid SuggestionRow(Track[] tracks, Track track)
    {
        var grid = new Grid { ColumnSpacing = 12, Height = 64, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(-8, 0, -8, 0), CornerRadius = new CornerRadius(18) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        void Play()
        {
            queue.Set(tracks, track);
            SetSource("similar", Lang.T("Empfehlungen"), null);
            PlayChosen(queue.Current!);
        }
        grid.Children.Add(Playable(new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(10), Child = Picture(track, track.Key) }, Play));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        var open = new Button
        {
            Content = new TextBlock { Text = track.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
            Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0), Padding = new Thickness(0), MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left
        };
        Label(open, track.ToString());
        open.Click += (_, _) => Play();
        Hover.Quiet(open);
        Hover.Whole(grid, Play);
        RightClick(grid, (anchor, at) => ShowSongMenu(track, anchor, at: at));
        text.Children.Add(open);
        text.Children.Add(Tagged(ByLine(Names(track), library: track.Stream == null), track));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var add = new Button { Content = new FontIcon { Glyph = "\uE710", FontSize = 15 }, Style = (Style)Application.Current.Resources["IconButton"] };
        Label(add, Lang.T("In die Warteschlange"));
        add.Click += (_, _) => AddQueue(track, false);
        var more = new Button { Content = new FontIcon { Glyph = "\uE712", FontSize = 15 }, Style = (Style)Application.Current.Resources["IconButton"] };
        Label(more, Lang.T("Titeloptionen"));
        more.Click += (_, _) => ShowSongMenu(track, more);
        buttons.Children.Add(add.Press(1.12f, .9f));
        buttons.Children.Add(more.Press(1.12f, .9f));
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);
        return grid;
    }

    private static string SongOf(Track t) => (t.Title + "|" + t.Artist).ToLowerInvariant();

    // Der Titel ist gerade dran, hier oder auf dem anderen Gerät.
    private bool Running(Track track) => mirror is { Active: true } there
        ? there.Session.Track.SameSong(RemoteSong.Of(track)) : queue.Current?.Id == track.Id;

    private async Task TrackRadio(Track track)
    {
        var (list, keep) = (queue.Version, Running(track));
        var tracks = await SimilarTracks(track);
        // Inzwischen ist etwas anderes gewählt.
        if (list != queue.Version) return;
        if (tracks.Length == 0) { Message(Notice, Lang.T("Keine ähnlichen Titel gefunden.")); return; }
        StartRadio("radio:" + track.Id, Lang.T("Titel-Radio · ") + track.Title, track, tracks, keep);
    }

    // from: der Titel, von dem aus gewählt wurde. Ohne ihn, etwa auf der Künstlerseite, beginnt ein eigener.
    private async Task ArtistRadio(string artist, Track? from = null)
    {
        var (list, keep) = (queue.Version, from != null && Running(from));
        var pending = RadioOnline(artist);
        if (!pending.IsCompleted && page != "Player") Message(Notice, Lang.T("Künstler-Radio wird zusammengestellt …"));
        var online = await pending;
        if (list != queue.Version) return;
        var own = (FindArtist(artist)?.Tracks ?? []).ToArray();
        Random.Shared.Shuffle(own);
        var pool = own.Concat(online).DistinctBy(SongOf).ToArray();
        if (pool.All(t => from != null && SongOf(t) == SongOf(from))) { Message(Notice, Lang.T("Für diesen Künstler wurde nichts gefunden.")); return; }
        Random.Shared.Shuffle(pool);
        StartRadio("artistradio:" + artist, Lang.T("Künstler-Radio · ") + artist, from ?? own.FirstOrDefault() ?? pool[0], pool, keep);
    }

    // Die bekannten Titel des Künstlers aus dem Netz und ein paar von verwandten.
    private Task<Track[]> RadioOnline(string artist) => Once(radios, artist, () => FindRadio(artist));

    private async Task<Track[]> FindRadio(string artist)
    {
        if (server is not { LibraryOnly: false } api) return [];
        var found = await api.Get($"api/finder/search?query={Downtify.Q(artist)}&limit=10", lifetime.Token);
        var id = Music.Namesakes(found.Items("artists"), artist, a => a.Str("name")).FirstOrDefault().Str("artist_id");
        if (id.Length == 0) return [];
        var data = await api.Get($"api/finder/artist?artist_id={Downtify.Q(id)}&lang=de", lifetime.Token);
        // Die verwandten Künstler zugleich, danach eine einzige Frage, was davon schon auf dem Server liegt.
        var others = await Task.WhenAll(data.Items("related").Take(3).Select(other => Optional(
            api.Get($"api/finder/artist?artist_id={Downtify.Q(other.Str("artist_id"))}&lang=de", lifetime.Token), lifetime.Token)));
        // Die Titel des gefragten Künstlers bleiben, auch wenn er gesperrt ist: Das Radio hat der Nutzer selbst verlangt.
        CatalogEntry[] rows = [.. Entries(data.Items("top_songs")), .. Allowed(Entries(others.SelectMany(more => more.Items("top_songs").Take(4))))];
        return (await FindOnServer(rows, lifetime.Token)).Select(StreamTrack).ToArray();
    }

    // Läuft der Titel schon (keep), spielt er ohne Neustart weiter und nur das Folgende wird ersetzt; pausiert geht er weiter.
    private void StartRadio(string key, string name, Track first, Track[] next, bool keep)
    {
        if (keep && mirror is not { Active: true } && queue.Current is { } now) first = now;
        queue.Set([first, .. next.Where(t => t.Id != first.Id && SongOf(t) != SongOf(first))], first, keepOrder: true);
        SetSource(key, name, null);
        if (mirror is { Active: true } there)
            // Das andere Gerät bekommt die neue Liste, bei seinem laufenden Titel an derselben Stelle.
            PlayChosen(first, keep && there.Session.Track.SameSong(RemoteSong.Of(first)) ? there.Position(DateTime.UtcNow) : 0);
        else if (!keep) PlayChosen(first);
        else
        {
            if (Resting) Toggle(this, new RoutedEventArgs());
            KeepAutoplay();
            UpdatePlayer();
        }
        if (page == "Player") QueueView(UpNext, new RoutedEventArgs());
        else if (keep) Message(Notice, name + Lang.T(" folgt nach diesem Titel"));
    }

    private void ShowCreditsPane(Track track)
    {
        var panel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 14, 24) };
        ExtraPane.Content = panel;
        void Line(string label, FrameworkElement value)
        {
            var grid = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 9, 0, 9) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(new TextBlock { Text = label, Foreground = (Brush)Application.Current.Resources["Muted"] });
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);
            panel.Children.Add(grid);
        }
        void Fact(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) Line(label, new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        }
        // Jeder Name in einer eigenen Zeile, damit keiner abgeschnitten wird.
        void People(string label, string[] names)
        {
            if (names.Length == 0) return;
            var stack = new StackPanel { Spacing = 4 };
            foreach (var name in names) stack.Children.Add(ByLine([name], library: track.Stream == null, size: 14));
            Line(label, stack);
        }
        panel.Children.Add(Caption("Credits"));
        Fact(Lang.T("Titel"), track.Title);
        if (track.Podcast != null) Fact(Lang.T("Künstler"), track.Artist);
        else People(Lang.T("Künstler"), Names(track));
        if (track.Podcast == null && track.Album.Length > 0) Line("Album", ByLine([], track.Album, library: track.Stream == null, size: 14));
        else Fact("Album", track.Album);
        if (track.Podcast == null) People(Lang.T("Albumkünstler"), Names(track.AlbumArtist ?? ""));
        Fact(Lang.T("Titelnummer"), track.TrackNumber is > 0 ? track.TrackNumber.ToString() : null);
        Fact(Lang.T("Erschienen"), track.ReleaseDate);
        Fact("Genre", track.Genre);
        Fact(Lang.T("Länge"), track.Duration > 0 ? track.Time : null);
        Fact("Format", track.Format);
        Fact("Bitrate", track.Bitrate is > 0 ? $"{track.Bitrate / 1000:0} kbit/s" : null);
        Fact(Lang.T("Abtastrate"), track.SampleRate is > 0 ? $"{track.SampleRate / 1000:0.#} kHz" : null);
        Fact(Lang.T("Größe"), track.Size is > 0 ? JsonRead.Size(track.Size.Value) : null);
        Fact(Lang.T("Quelle"), track.Stream != null ? Lang.T("Gestreamt, nicht auf dem Server gespeichert") : track.Podcast != null ? "Podcast" : Lang.T("Mediathek"));
        Fact(Lang.T("Datei"), track.File ?? track.LocalPath);
        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        PillButton Pill(string label, Func<Task> run)
        {
            var button = new PillButton { Content = label, Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(18, 0, 18, 0), MinHeight = 36, Height = 36 };
            button.Click += (_, _) => Run(run, button);
            return button;
        }
        if (server is { IsSubsonic: false } && track.Podcast == null && track.Artist.Length > 0)
            buttons.Children.Add(Pill(Lang.T("Kaufen"), () => BuyLinks(track.Artist, track.Title, track.Album)));
        if (track.Stream is { } entry && server is { LibraryOnly: false })
            {
            var load = Pill(Icons.ServerText, () => Download([entry], entry.Name));
            Follow(load, () =>
            {
                var (there, busy) = (Arrived(entry), Sending(entry));
                var text = there ? Lang.T("Auf deinem Server") : busy ? Lang.T("Wird auf den Server geladen …") : Icons.ServerText;
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                line.Children.Add(busy ? Icons.Ring(14) : Icons.Make(there ? Icons.OnServer : Icons.ToServer, 14));
                line.Children.Add(new TextBlock { Text = text });
                load.Content = line;
                load.IsEnabled = !there && !busy;
                Label(load, text);
            });
            buttons.Children.Add(load);
        }
        if (server is { IsSubsonic: false } && track.InLibrary && track.LocalPath == null)
            buttons.Children.Add(Pill(Lang.T("Angaben bearbeiten"), () => EditTags(track)));
        panel.Children.Add(buttons);
    }
}
