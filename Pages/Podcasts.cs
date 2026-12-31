using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Podcasts suchen, abonnieren, verwalten und Folgen laden.
public sealed partial class MainWindow
{
    private static readonly (string, string)[] Retention =
        [("0", Lang.T("Alle Folgen behalten")), ("1", Lang.T("Nur die neueste")), ("3", Lang.T("Die neuesten 3")), ("5", Lang.T("Die neuesten 5")), ("10", Lang.T("Die neuesten 10")), ("25", Lang.T("Die neuesten 25"))];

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
        var card = kit.Card();
        foreach (var show in shows)
        {
            var id = show.Int("id");
            kit.Row(card, show.Str("name"), Lang.F("{0}  ·  {1} von {2} {2?Folge:Folgen} geladen", show.Str("author"), show.Int("downloaded_count"), show.Int("episode_count")),
                kit.Cover(show.Str("artwork_url"), show.Str("name"), 52), () => { Open(PodcastView(id)); return Task.CompletedTask; },
                kit.Icon("\uE713", Lang.T("Verwalten"), () => { Open(PodcastView(id)); return Task.CompletedTask; }));
        }
    });

    private View PodcastSearchView(string query) => new("Podcasts", async kit =>
    {
        if (query.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var found = await kit.Api.Post("api/podcasts/resolve", new { url = query }, kit.Ct);
            var show = found.Obj("show");
            kit.Hero("PODCAST", show.Str("name"), show.Str("author"), show.Str("artwork_url"), false,
                kit.Button(found.Bool("already_subscribed") ? Lang.T("Schon abonniert") : Lang.T("Abonnieren"), async () => { await Subscribe(show); await kit.Reload(); }, "\uE710", true, !found.Bool("already_subscribed")));
            if (show.Str("description") is { Length: > 0 } about) kit.Note(about);
            var card = kit.Card();
            foreach (var episode in found.Items("episodes").Take(30))
                kit.Row(card, episode.Str("title"), episode.When("published_at"));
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

    private View PodcastView(int id) => new("Podcasts", async kit =>
    {
        var show = await kit.Api.Get("api/podcasts/shows/" + id, kit.Ct);
        var data = await kit.Api.Get($"api/podcasts/shows/{id}/episodes", kit.Ct);
        var episodes = data.Items("episodes");
        var name = show.Str("name");
        kit.Hero("PODCAST", name, show.Str("author"), show.Str("artwork_url"), false,
            kit.Button(Lang.T("Abbestellen"), async () =>
            {
                if (!await EnsureWeb()) return;
                var input = await Ask(Lang.T("Abbestellen · ") + name, Lang.T("Abbestellen"),
                    new Input(Lang.T("Geladene Folgen"), "keep", Options: [("keep", Lang.T("Dateien behalten")), ("delete", Lang.T("Dateien löschen"))]));
                if (input == null) return;
                await kit.Api.Delete($"api/podcasts/shows/{id}?keep_files={(input[0] == "keep" ? "true" : "false")}", kit.Ct);
                await SyncExtras();
                Go("Podcasts");
            }, "\uE74D"));
        var card = kit.Card();
        async Task Save(Dictionary<string, object> change)
        {
            if (!await EnsureWeb()) return;
            await kit.Api.Patch("api/podcasts/shows/" + id, change, kit.Ct);
        }
        kit.Choice(card, Lang.T("Aufbewahren"), Lang.T("Ältere Folgen werden entfernt"), Retention, show.Str("retention", "0"),
            value => Save(new() { ["retention"] = int.Parse(value) }));
        kit.Choice(card, Lang.T("Nach neuen Folgen suchen"), "", Intervals, show.Str("interval_minutes", "720"),
            value => Save(new() { ["interval_minutes"] = int.Parse(value) }));
        kit.Toggle(card, Lang.T("Automatisch laden"), Lang.T("Neue Folgen auf den Server holen"), show.Bool("enabled", true),
            value => Save(new() { ["enabled"] = value }));

        kit.Heading(Lang.T("Folgen"));
        if (episodes.Length == 0) { kit.Note(Lang.T("Noch keine Folgen.")); return; }
        var record = new Show(id, name, show.Str("author"), episodes.Length);
        var list = kit.Card();
        foreach (var item in episodes.Take(200))
        {
            var episode = item.Deserialize<Episode>(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
            var loaded = episode.Filename != null;
            var info = string.Join("  ·  ", new[]
            {
                item.When("published_at"), episode.DurationSeconds is > 0 ? JsonRead.Span(episode.DurationSeconds.Value) : "",
                episode.Played ? Lang.T("gehört") : episode.PositionSeconds is > 0 ? Lang.T("angefangen") : "", loaded ? Lang.T("geladen") : ""
            }.Where(x => x.Length > 0));
            async Task Playback(object body)
            {
                await kit.Api.Put($"api/podcasts/episodes/{episode.Id}/playback", body, kit.Ct);
                await kit.Reload();
            }
            var more = new List<(string, Func<Task>)>
            {
                (episode.Played ? Lang.T("Als ungehört markieren") : Lang.T("Als gehört markieren"), () => Playback(new { played = !episode.Played })),
                (Lang.T("Beschreibung"), () => Info(episode.Title, System.Text.RegularExpressions.Regex.Replace(item.Str("description"), "<[^>]+>", " ").Trim()))
            };
            if (loaded)
                more.Add((Lang.T("Datei löschen"), async () =>
                {
                    if (!await EnsureWeb() || !await ConfirmDelete(Lang.T("Folge löschen?"), episode.Title)) return;
                    await kit.Api.Delete("api/podcasts/episodes/" + episode.Id, kit.Ct);
                    await kit.Reload();
                }));
            kit.Row(list, episode.Title, info, null, null,
                loaded ? kit.Icon("\uF5B0", Lang.T("Abspielen"), () =>
                {
                    var track = Music.EpisodeTrack(record, episode);
                    queue.Set([track], track, keepOrder: true);
                    SetSource("show:" + id, name, () => Open(PodcastView(id)));
                    PlayChosen(track);
                    return Task.CompletedTask;
                }) : kit.Icon(Icons.ToServer, Icons.ServerText, async () =>
                {
                    Message(Notice, Lang.T("Folge wird geladen · ") + episode.Title);
                    await kit.Api.Post($"api/podcasts/episodes/{episode.Id}/download", new { }, kit.Ct);
                    Message(Notice);
                    await kit.Reload();
                }),
                kit.Menu(more.ToArray()));
        }
    });
}
