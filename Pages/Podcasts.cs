using System.Text.Json;
using System.Text.RegularExpressions;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Podcasts suchen, abonnieren, verwalten und Folgen hören.
public sealed partial class MainWindow
{
    private static readonly (string Value, string Label)[] Retention =
        [("0", Lang.T("Alle Folgen behalten")), ("1", Lang.T("Nur die neueste")), ("3", Lang.T("Die neuesten 3")), ("5", Lang.T("Die neuesten 5")), ("10", Lang.T("Die neuesten 10")), ("25", Lang.T("Die neuesten 25"))];

    // Die Folgenbilder je Feed, für diese Sitzung. Kommen neue Folgen dazu, wird der Feed neu gelesen.
    private readonly Dictionary<string, Task<Dictionary<string, string>>> feedArt = new();

    // Die Folgen mit ihrem eigenen Bild. Lässt sich der Feed nicht lesen, bleiben sie, wie sie sind.
    private async Task<Episode[]> WithArt(Show show, Episode[] episodes)
    {
        if (show.FeedUrl is not { Length: > 0 } feed || episodes.Length == 0) return episodes;
        var key = feed + "\n" + episodes.Length + "\n" + episodes.Max(e => e.Id);
        if (!feedArt.TryGetValue(key, out var reading) || reading.IsFaulted || reading.IsCanceled)
            feedArt[key] = reading = PodcastArt.Load(PictureWeb, feed, lifetime.Token);
        try { return PodcastArt.Dress(episodes, await reading); }
        catch (Exception) { return episodes; }
    }

    // Eine Seite wartet nicht beliebig auf den Feed; beim nächsten Öffnen sind die Bilder dann da.
    private static async Task<Episode[]> Within(Task<Episode[]> art, Episode[] plain, CancellationToken ct)
    {
        await Task.WhenAny(art, Task.Delay(4000, ct));
        ct.ThrowIfCancellationRequested();
        return art.IsCompleted ? await art : plain;
    }

    private static Episode Read(JsonElement row) =>
        row.Deserialize<Episode>(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

    // Beschreibungen kommen aus dem Feed, oft mit Auszeichnungen und Umbrüchen.
    private static string Plain(string text) =>
        Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", " ")), @"\s+", " ").Trim();

    private async Task Subscribe(JsonElement show)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var input = await Ask(Lang.T("Abonnieren · ") + show.Str("name"), Lang.T("Abonnieren"),
            new Input(Lang.T("Aufbewahren"), "0", Options: Retention), new Input(Lang.T("Wie oft prüfen"), "720", Options: Intervals));
        if (input == null) return;
        var body = new Dictionary<string, object>
        {
            ["feed_url"] = show.Str("feed_url"), ["name"] = show.Str("name"),
            ["retention"] = int.Parse(input[0]), ["interval_minutes"] = int.Parse(input[1])
        };
        foreach (var field in new[] { "author", "description", "artwork_url", "source_url" })
            if (show.Str(field) is { Length: > 0 } value) body[field] = value;
        await api.Post("api/podcasts/subscribe", body, lifetime.Token);
        Message(Notice, Lang.T("Abonniert · ") + show.Str("name"));
        await SyncExtras();
    }

    private View PodcastsView() => new("Podcasts", async kit =>
    {
        kit.Title("Podcasts", Lang.T("Suchen, abonnieren und verwalten"));
        var box = new TextBox { PlaceholderText = Lang.T("Podcast suchen oder RSS-/Spotify-Link einfügen"), Padding = new Thickness(18, 11, 18, 9) }.Capsule();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, Lang.T("Podcast suchen"));
        box.KeyDown += (_, e) =>
        {
            var text = box.Text.Trim();
            if (e.Key == Windows.System.VirtualKey.Enter && text.Length > 0) { e.Handled = true; Open(PodcastSearchView(text)); }
        };
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 720 });
        line.Children.Add(box);
        kit.Add(line);
        var shows = (await kit.Api.Get("api/podcasts/shows", kit.Ct)).Items();
        if (shows.Length == 0) { kit.Note(Lang.T("Noch keine Abos.")); return; }
        kit.Heading(Lang.T("Deine Abos"));
        kit.Wall(shows.Select(show =>
        {
            var id = show.Int("id");
            return new Tile(show.Str("name"), show.Str("author"), PodcastArt.Address(show.Str("artwork_url"), show.Str("feed_url")),
                () => { Open(PodcastView(id)); return Task.CompletedTask; });
        }));
    });

    private View PodcastSearchView(string query) => new("Podcasts", async kit =>
    {
        if (query.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var found = await kit.Api.Post("api/podcasts/resolve", new { url = query }, kit.Ct);
            var show = found.Obj("show");
            var listed = found.Items("episodes").Take(30).ToArray();
            var preview = new Show(0, show.Str("name"), show.Str("author"), listed.Length, show.Str("artwork_url"), show.Str("feed_url"));
            kit.Hero("PODCAST", preview.Name, preview.Author, Music.ShowArt(preview)?.CoverUrl, false,
                kit.Button(found.Bool("already_subscribed") ? Lang.T("Schon abonniert") : Lang.T("Abonnieren"), async () => { await Subscribe(show); await kit.Reload(); }, "\uE710", true, !found.Bool("already_subscribed")));
            if (show.Str("description") is { Length: > 0 } about) kit.Note(Plain(about));
            var read = listed.Select(Read).ToArray();
            var dressed = await Within(WithArt(preview, read), read, kit.Ct);
            var card = kit.Card();
            for (var i = 0; i < listed.Length; i++)
            {
                var title = listed[i].Str("title");
                kit.Row(card, title, listed[i].When("published_at"), kit.LaterCover(Music.EpisodeTrack(preview, dressed[i]).CoverUrl, title));
            }
            return;
        }
        var data = await kit.Api.Get("api/podcasts/search?q=" + Downtify.Q(query), kit.Ct);
        var results = data.Items("results");
        kit.Title("Podcasts: " + query, Lang.F("{0} Treffer", results.Length));
        if (results.Length == 0) return;
        var list = kit.Card();
        foreach (var show in results)
            kit.Row(list, show.Str("name"), show.Str("author"), kit.Cover(show.Str("artwork_url"), show.Str("name"), 52),
                () => { Open(PodcastSearchView(show.Str("feed_url"))); return Task.CompletedTask; },
                kit.Button(Lang.T("Abonnieren"), () => Subscribe(show)));
    });

    // Die Seite einer Sendung, aufgebaut wie eine Albumseite: Kopf, Beschreibung, Folgen. Die Einstellungen liegen unter „…“.
    private View PodcastView(int id) => new("Podcasts", async kit =>
    {
        var show = await kit.Api.Get("api/podcasts/shows/" + id, kit.Ct);
        var rows = (await kit.Api.Get($"api/podcasts/shows/{id}/episodes", kit.Ct)).Items("episodes");
        var name = show.Str("name");
        var record = new Show(id, name, show.Str("author"), rows.Length, show.Str("artwork_url"), show.Str("feed_url"));
        var read = rows.Select(Read).ToArray();
        var episodes = read;
        var art = WithArt(record, read);
        var muted = (Brush)Application.Current.Resources["Muted"];
        ShowViewArt(Music.ShowArt(record));

        // Ab der gewählten Folge; danach folgen die weiteren geladenen.
        void Play(int episodeId)
        {
            var playable = episodes.Where(e => e.Filename != null).Select(e => Music.EpisodeTrack(record, e)).ToArray();
            if (playable.FirstOrDefault(t => t.Podcast!.Id == episodeId) is not { } track) return;
            queue.Set(playable, track, keepOrder: true);
            SetSource("show:" + id, name, () => Open(PodcastView(id)));
            PlayChosen(track);
        }
        async Task Fetch(Episode episode)
        {
            Message(Notice, Lang.T("Folge wird geladen · ") + episode.Title);
            await kit.Api.Post($"api/podcasts/episodes/{episode.Id}/download", new { }, kit.Ct);
            Message(Notice);
            await kit.Reload();
        }
        async Task Save(Dictionary<string, object> change)
        {
            if (await EnsureWeb()) await kit.Api.Patch("api/podcasts/shows/" + id, change, kit.Ct);
            await kit.Reload();
        }

        var more = new MenuFlyout();
        void Options(string label, string field, (string Value, string Label)[] options, string current)
        {
            var sub = new MenuFlyoutSubItem { Text = label };
            foreach (var (value, text) in options)
            {
                var item = new RadioMenuFlyoutItem { Text = text, GroupName = field + id, IsChecked = value == current };
                item.Click += (_, _) => Run(() => Save(new() { [field] = int.Parse(value) }));
                sub.Items.Add(item);
            }
            more.Items.Add(sub);
        }
        Options(Lang.T("Aufbewahren"), "retention", Retention, show.Str("retention", "0"));
        Options(Lang.T("Nach neuen Folgen suchen"), "interval_minutes", Intervals, show.Str("interval_minutes", "720"));
        var auto = new ToggleMenuFlyoutItem { Text = Lang.T("Automatisch laden"), IsChecked = show.Bool("enabled", true) };
        auto.Click += (_, _) => Run(() => Save(new() { ["enabled"] = auto.IsChecked }));
        more.Items.Add(auto);
        more.Items.Add(new MenuFlyoutSeparator());
        more.Items.Add(MenuItem(Lang.T("Abbestellen"), async () =>
        {
            if (!await EnsureWeb()) return;
            var input = await Ask(Lang.T("Abbestellen · ") + name, Lang.T("Abbestellen"),
                new Input(Lang.T("Geladene Folgen"), "keep", Options: [("keep", Lang.T("Dateien behalten")), ("delete", Lang.T("Dateien löschen"))]));
            if (input == null) return;
            await kit.Api.Delete($"api/podcasts/shows/{id}?keep_files={(input[0] == "keep" ? "true" : "false")}", kit.Ct);
            await SyncExtras();
            Go("Podcasts");
        }, "\uE74D"));
        var options = new Button
        {
            Content = new FontIcon { Glyph = "\uE712", FontSize = 16 }, Width = 38, Height = 38, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(0), Background = Ink(255, 255, 255, 28),
            Flyout = more, Margin = new Thickness(8, 0, 0, 0)
        };
        Label(options, Lang.T("Mehr"));

        var actions = new List<UIElement>();
        if (read.FirstOrDefault() is { } newest)
            actions.Add(newest.Filename != null
                ? kit.Button(Lang.T("Neueste Folge"), () => { Play(newest.Id); return Task.CompletedTask; }, "\uF5B0", true)
                : kit.Button(Lang.T("Neueste Folge laden"), () => Fetch(newest), Icons.ToServer, true));
        actions.Add(options);
        kit.LargeHero("PODCAST", name, record.Author, Music.ShowArt(record)?.CoverUrl, actions.ToArray());

        if (Plain(show.Str("description")) is { Length: > 0 } about) kit.Add(Folding(about, 3));

        kit.Heading(Lang.T("Folgen"));
        if (rows.Length == 0) { kit.Note(Lang.T("Noch keine Folgen.")); return; }
        episodes = await Within(art, read, kit.Ct);

        var filter = new TextBox { PlaceholderText = Lang.T("Folgen suchen"), Padding = new Thickness(16, 10, 16, 8), MinHeight = 40 }.Capsule();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(filter, Lang.T("Folgen suchen"));
        if (rows.Length > 10) kit.Add(filter);
        var list = kit.Card();
        var nothing = kit.Add(new TextBlock { Text = Lang.T("Keine Treffer."), Foreground = muted, Visibility = Visibility.Collapsed });
        var matching = Enumerable.Range(0, rows.Length).ToArray();
        var drawn = 0;
        Button next = null!;
        // Lange Sendungen kommen in Portionen, sonst stünde die Seite erst nach Sekunden.
        void Draw(int count)
        {
            foreach (var i in matching.Skip(drawn).Take(count).ToArray())
            {
                var item = rows[i];
                var episode = episodes[i];
                var track = Music.EpisodeTrack(record, episode);
                var loaded = episode.Filename != null;
                var about = Plain(item.Str("description"));
                async Task Playback(object body)
                {
                    await kit.Api.Put($"api/podcasts/episodes/{episode.Id}/playback", body, kit.Ct);
                    resume.Remove(episode.Id);
                    await kit.Reload();
                }
                async Task Choose()
                {
                    if (loaded) Play(episode.Id);
                    else if (await Confirm(Lang.T("Folge auf dem Server speichern?"), episode.Title, Lang.T("Laden"))) await Fetch(episode);
                }
                var menu = new List<(string, Func<Task>)>
                {
                    (episode.Played ? Lang.T("Als ungehört markieren") : Lang.T("Als gehört markieren"), () => Playback(new { played = !episode.Played })),
                    (Lang.T("Beschreibung"), () => Info(episode.Title, about))
                };
                if (loaded)
                {
                    menu.Insert(0, (Lang.T("Als Nächstes spielen"), () => { AddQueue(track, true); return Task.CompletedTask; }));
                    menu.Insert(1, (Lang.T("Zur Warteschlange hinzufügen"), () => { AddQueue(track, false); return Task.CompletedTask; }));
                    menu.Add((Lang.T("Datei löschen"), async () =>
                    {
                        if (!await EnsureWeb() || !await ConfirmDelete(Lang.T("Folge löschen?"), episode.Title)) return;
                        await kit.Api.Delete("api/podcasts/episodes/" + episode.Id, kit.Ct);
                        await kit.Reload();
                    }));
                }
                EpisodeRow(list, episode, track, Day(item), about, kit.LaterCover(track.CoverUrl, episode.Title, 72), Choose,
                    loaded ? kit.Icon("\uF5B0", Lang.T("Abspielen"), () => { Play(episode.Id); return Task.CompletedTask; })
                        : kit.Icon(Icons.ToServer, Icons.ServerText, () => Fetch(episode)),
                    kit.Menu(menu.ToArray()));
                drawn++;
            }
            next.Visibility = V(drawn < matching.Length);
            nothing.Visibility = V(matching.Length == 0);
            // Ist die Seite schon fertig, bevor sie im Fenster hängt, kennt die Liste ihren Rahmen noch nicht.
            // Dann wird zum ersten Mal gezeichnet, und da steht immer etwas darin.
            if (list.Parent is Border box) box.Visibility = V(matching.Length > 0);
        }
        next = kit.Button(Lang.T("Weitere Folgen anzeigen"), () => { Draw(100); return Task.CompletedTask; });
        kit.Add(next);
        filter.TextChanged += (_, _) =>
        {
            var word = filter.Text.Trim();
            matching = Enumerable.Range(0, rows.Length).Where(i => word.Length == 0
                || (episodes[i].Title + " " + Plain(rows[i].Str("description"))).Contains(word, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            list.Children.Clear();
            drawn = 0;
            Draw(60);
        };
        Draw(60);
    });

    // Erscheinungstag ohne Uhrzeit.
    private static string Day(JsonElement episode) => DateTime.TryParse(episode.Str("published_at"),
        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
        ? at.ToLocalTime().ToString("d. MMMM yyyy", Lang.Culture) : "";

    // Ein Text auf wenige Zeilen gekürzt; „Mehr anzeigen“ klappt ihn auf.
    private static UIElement Folding(string text, int lines)
    {
        var body = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, MaxLines = lines, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Application.Current.Resources["Muted"]
        };
        var toggle = new LinkButton
        {
            Content = Lang.T("Mehr anzeigen"), Style = (Style)Application.Current.Resources["Link"], Visibility = Visibility.Collapsed
        };
        body.IsTextTrimmedChanged += (_, _) => { if (body.IsTextTrimmed) toggle.Visibility = Visibility.Visible; };
        toggle.Click += (_, _) =>
        {
            var open = body.MaxLines == 0;
            body.MaxLines = open ? lines : 0;
            toggle.Content = open ? Lang.T("Mehr anzeigen") : Lang.T("Weniger anzeigen");
        };
        var stack = new StackPanel { Spacing = 4, MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(body);
        stack.Children.Add(toggle);
        return stack;
    }

    // Cover, Datum, Titel, zwei Zeilen Beschreibung und darunter, wie weit die Folge gehört ist.
    private void EpisodeRow(StackPanel card, Episode episode, Track track, string day, string about, UIElement cover, Func<Task> choose, params Button[] trail)
    {
        var muted = (Brush)Application.Current.Resources["Muted"];
        var grid = new Grid { ColumnSpacing = 14, Padding = new Thickness(8, 10, 8, 10), Margin = new Thickness(-8, 1, -8, 1), CornerRadius = new CornerRadius(16), Background = Ink(0, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ((FrameworkElement)cover).VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(cover);

        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        if (day.Length > 0) text.Children.Add(new TextBlock { Text = day, FontSize = 12, Foreground = muted });
        var title = new TextBlock { Text = episode.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
        text.Children.Add(title);
        if (about.Length > 0) text.Children.Add(new TextBlock { Text = about, FontSize = 13, Foreground = muted, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        var state = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var bar = new ProgressBar { Width = 130, Maximum = 1, VerticalAlignment = VerticalAlignment.Center };
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 2, 0, 0) };
        status.Children.Add(state);
        status.Children.Add(bar);
        text.Children.Add(status);
        var body = new Button
        {
            Content = text, Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0), Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(8)
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(body, episode.Title);
        body.Click += (_, _) => Run(choose);
        Hover.Quiet(body);
        Hover.Whole(grid, () => Run(choose));
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in trail) buttons.Children.Add(button);
        // Was „⋯“ zeigt, zeigt auch der Rechtsklick auf die Folge.
        if (trail.Select(b => b.Flyout).OfType<MenuFlyout>().FirstOrDefault() is { } menu)
            RightClick(grid, (anchor, at) => ShowMenu(menu, anchor, at));
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);

        void Paint()
        {
            var running = queue.Current?.Id == track.Id && Sounding;
            var at = resume.TryGetValue(episode.Id, out var local) ? local : episode.Played ? 0 : episode.PositionSeconds ?? 0;
            var length = episode.DurationSeconds ?? 0;
            var begun = !running && at > 0 && length > at;
            state.Text = running ? Lang.T("Läuft gerade")
                : begun ? Lang.F("Noch {0} Min.", (int)Math.Ceiling((length - at) / 60))
                : episode.Played ? Lang.T("gehört") : length > 0 ? JsonRead.Span(length) : "";
            state.Foreground = running ? (Brush)Application.Current.Resources["Accent"] : muted;
            bar.Value = begun ? at / length : 0;
            bar.Visibility = V(begun);
            if (running) title.Foreground = (Brush)Application.Current.Resources["Accent"];
            else title.ClearValue(TextBlock.ForegroundProperty);
        }
        FollowRunning(grid, Paint);
        if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Background = Ink(255, 255, 255, 16) });
        card.Children.Add(grid);
    }
}
