using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Reiter der großen Ansicht: ähnliche Songs mit Radios und die Angaben zum Titel.
public sealed partial class MainWindow
{
    private readonly Dictionary<string, Track[]> similar = new();

    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 19, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2)
    };

    // Erst beim Dienst für ähnliche Titel fragen, sonst aus der eigenen Mediathek wählen.
    private async Task<Track[]> SimilarTracks(Track track)
    {
        if (similar.TryGetValue(track.Id, out var known)) return known;
        var tracks = Array.Empty<Track>();
        if (server is { LibraryOnly: false } api)
        {
            var artist = track.Artist.Split(',', ';')[0].Trim();
            var data = await Optional(api.Get($"api/similar/tracks?artist={Downtify.Q(artist)}&track={Downtify.Q(track.Title)}&limit=25", lifetime.Token), lifetime.Token);
            tracks = (await FindOnServer(Entries(data.Items("tracks")), lifetime.Token)).Select(StreamTrack).Where(t => t.Id != track.Id).ToArray();
        }
        if (tracks.Length == 0)
        {
            var near = library.Where(t => t.Id != track.Id && (t.Artist.Equals(track.Artist, StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(track.Genre) && t.Genre == track.Genre)).ToArray();
            Random.Shared.Shuffle(near);
            tracks = near.Take(25).ToArray();
        }
        if (similar.Count > 40) similar.Clear();
        return similar[track.Id] = tracks;
    }

    private async void ShowSimilarPane(Track track)
    {
        // Die Fläche der Empfehlungen ragt wie überall in den Rand, damit ihre Cover bündig unter den Überschriften stehen.
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 14, 24), Padding = new Thickness(8, 0, 0, 0) };
        ExtraPane.Margin = new Thickness(-8, 0, 0, 0);
        ExtraPane.Content = panel;
        panel.Children.Add(Caption("Mixe und Radio"));
        var mixes = new WrapPanel { Spacing = 12 };
        var artist = track.Artist.Split(',', ';')[0].Trim();
        if (artist.Length > 0) mixes.Children.Add(MixCard(track, "Künstler-Radio", artist, () => ArtistRadio(artist)));
        mixes.Children.Add(MixCard(track, "Titel-Radio", track.Title, () => TrackRadio(track)));
        panel.Children.Add(mixes);
        panel.Children.Add(Caption("Titel-Empfehlungen"));
        var ring = new ProgressRing { IsActive = true, Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(ring);
        try
        {
            var tracks = await SimilarTracks(track);
            if (!ReferenceEquals(ExtraPane.Content, panel)) return;
            panel.Children.Remove(ring);
            if (tracks.Length == 0) panel.Children.Add(new TextBlock { Text = "Keine Empfehlungen gefunden.", Foreground = (Brush)Application.Current.Resources["Muted"] });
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
        button.Click += (_, _) => Run(start, button);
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
            SetSource("similar", "Empfehlungen", null);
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
        text.Children.Add(open);
        text.Children.Add(Tagged(ByLine(Names(track), library: track.Stream == null), track));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var add = new Button { Content = new FontIcon { Glyph = "\uE710", FontSize = 15 }, Style = (Style)Application.Current.Resources["IconButton"] };
        Label(add, "In die Warteschlange");
        add.Click += (_, _) => AddQueue(track, false);
        var more = new Button { Content = new FontIcon { Glyph = "\uE712", FontSize = 15 }, Style = (Style)Application.Current.Resources["IconButton"] };
        Label(more, "Titeloptionen");
        more.Click += (_, _) => ShowSongMenu(track, more);
        buttons.Children.Add(add.Press(1.12f, .9f));
        buttons.Children.Add(more.Press(1.12f, .9f));
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);
        return grid;
    }

    // Läuft der Titel schon, wird nur das Folgende ersetzt, ohne neu zu starten.
    private async Task TrackRadio(Track track)
    {
        var tracks = await SimilarTracks(track);
        if (tracks.Length == 0) { Message(Notice, "Keine ähnlichen Titel gefunden."); return; }
        var running = queue.Current?.Id == track.Id;
        var first = running ? queue.Current! : track;
        queue.Set([first, .. tracks], first, keepOrder: true);
        SetSource("radio:" + track.Id, "Titel-Radio · " + track.Title, null);
        // Läuft er auf dem anderen Gerät, bekommt es die neue Liste an derselben Stelle.
        var at = mirror is { Active: true } there && there.Session.Track.Id == first.Id ? there.Position(DateTime.UtcNow) : 0;
        if (mirror is { Active: true } || !running || media == null) PlayChosen(first, at);
        else
        {
            KeepAutoplay();
            if (page == "Player") DisplayPlayer();
        }
    }

    private async Task ArtistRadio(string artist)
    {
        var pool = library.Where(t => t.Artist.Equals(artist, StringComparison.OrdinalIgnoreCase)).ToList();
        if (server is { LibraryOnly: false } api)
        {
            var found = await api.Get($"api/finder/search?query={Downtify.Q(artist)}&limit=10", lifetime.Token);
            var id = Music.Namesakes(found.Items("artists"), artist, a => a.Str("name")).FirstOrDefault().Str("artist_id");
            if (id.Length > 0)
            {
                var data = await api.Get($"api/finder/artist?artist_id={Downtify.Q(id)}&lang=de", lifetime.Token);
                pool.AddRange((await FindOnServer(Entries(data.Items("top_songs")), lifetime.Token)).Select(StreamTrack));
                // Ein paar Titel verwandter Künstler dazu.
                foreach (var other in data.Items("related").Take(3))
                {
                    var more = await Optional(api.Get($"api/finder/artist?artist_id={Downtify.Q(other.Str("artist_id"))}&lang=de", lifetime.Token), lifetime.Token);
                    pool.AddRange((await FindOnServer(Entries(more.Items("top_songs").Take(4)), lifetime.Token)).Select(StreamTrack));
                }
            }
        }
        var tracks = pool.DistinctBy(t => (t.Title + "|" + t.Artist).ToLowerInvariant()).ToArray();
        if (tracks.Length == 0) { Message(Notice, "Für diesen Künstler wurde nichts gefunden."); return; }
        Random.Shared.Shuffle(tracks);
        queue.Set(tracks, tracks[0], keepOrder: true);
        SetSource("artistradio:" + artist, "Künstler-Radio · " + artist, null);
        PlayChosen(queue.Current!);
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
        Fact("Titel", track.Title);
        if (track.Podcast != null) Fact("Künstler", track.Artist);
        else People("Künstler", Names(track));
        if (track.Podcast == null && track.Album.Length > 0) Line("Album", ByLine([], track.Album, library: track.Stream == null, size: 14));
        else Fact("Album", track.Album);
        if (track.Podcast == null) People("Albumkünstler", Names(track.AlbumArtist ?? ""));
        Fact("Titelnummer", track.TrackNumber is > 0 ? track.TrackNumber.ToString() : null);
        Fact("Erschienen", track.ReleaseDate);
        Fact("Genre", track.Genre);
        Fact("Länge", track.Duration > 0 ? track.Time : null);
        Fact("Format", track.Format);
        Fact("Bitrate", track.Bitrate is > 0 ? $"{track.Bitrate / 1000:0} kbit/s" : null);
        Fact("Abtastrate", track.SampleRate is > 0 ? $"{track.SampleRate / 1000:0.#} kHz" : null);
        Fact("Größe", track.Size is > 0 ? JsonRead.Size(track.Size.Value) : null);
        Fact("Quelle", track.Stream != null ? "Gestreamt, nicht auf dem Server gespeichert" : track.Podcast != null ? "Podcast" : "Mediathek");
        Fact("Datei", track.File ?? track.LocalPath);
        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        PillButton Pill(string label, Func<Task> run)
        {
            var button = new PillButton { Content = label, Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(18, 0, 18, 0), MinHeight = 36, Height = 36 };
            button.Click += (_, _) => Run(run, button);
            return button;
        }
        if (server != null && track.Podcast == null && track.Artist.Length > 0)
            buttons.Children.Add(Pill("Kaufen", () => BuyLinks(track.Artist, track.Title, track.Album)));
        if (track.Stream is { } entry && server is { LibraryOnly: false })
            {
            var load = Pill(Icons.ServerText, () => Download([entry], entry.Name));
            Follow(load, () =>
            {
                var (there, busy) = (Arrived(entry), Sending(entry));
                var text = there ? "Auf deinem Server" : busy ? "Wird auf den Server geladen …" : Icons.ServerText;
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                line.Children.Add(busy ? Icons.Ring(14) : Icons.Make(there ? Icons.OnServer : Icons.ToServer, 14));
                line.Children.Add(new TextBlock { Text = text });
                load.Content = line;
                load.IsEnabled = !there && !busy;
                Label(load, text);
            });
            buttons.Children.Add(load);
        }
        if (server != null && track.InLibrary && track.LocalPath == null)
            buttons.Children.Add(Pill("Angaben bearbeiten", () => EditTags(track)));
        panel.Children.Add(buttons);
    }
}
