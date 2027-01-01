using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Warteschlange des Servers in drei Reitern: was läuft, was fertig ist und wo es Probleme gibt.
public sealed partial class MainWindow
{
    // So viele Zeilen zeigt ein Abschnitt höchstens.
    private const int DownloadRows = 200;

    private View DownloadsView()
    {
        // Beim ersten Aufbau gewählt, danach nur noch vom Nutzer: Die Seite springt nicht von selbst um.
        DownloadTab? tab = null;
        return new("Downloads", async kit =>
        {
            var rows = (await kit.Api.Get("api/queue", kit.Ct)).Items();
            var paused = (await kit.Api.Get("api/queue/state", kit.Ct)).Bool("paused");
            var lost = kit.Api.SignedIn ? (await Optional(kit.Api.Get("api/queue/missing", kit.Ct), kit.Ct)).Items("songs") : [];
            var batches = (await Optional(kit.Api.Get("api/playlists/incomplete", kit.Ct), kit.Ct)).Items("playlists");
            var excluded = kit.Api.Admin ? (await Optional(kit.Api.Get("api/v1/download-policy/exclusions", kit.Ct), kit.Ct)).Items("items") : [];
            var list = DownloadList.Of(rows, lost);
            var problems = list.Problems(batches.Length);
            tab ??= list.Start(problems);

            async Task Change(Func<Task> request, bool admin = false)
            {
                if (!await EnsureWeb(admin)) return;
                await request();
                await kit.Reload();
            }

            kit.Title("Downloads");
            var actions = new List<UIElement>();
            if (kit.Api.Admin || !kit.Api.SignedIn)
                actions.Add(kit.Button(paused ? Lang.T("Fortsetzen") : Lang.T("Anhalten"), () => Change(() => kit.Api.Post(paused ? "api/queue/resume" : "api/queue/pause", null, kit.Ct), true),
                    paused ? "\uF5B0" : "\uF8AE", paused));
            actions.Add(kit.Button(Lang.T("Liste leeren"), async () =>
            {
                if (await ConfirmOnce("queue", Lang.T("Warteschlange leeren?"),Lang.T("Wartende Downloads werden abgebrochen. Geladene Dateien bleiben."), Lang.T("Leeren")))
                    await Change(() => kit.Api.Delete("api/queue", kit.Ct));
            }, "\uE74D", enabled: rows.Length > 0));
            if (!kit.Api.LibraryOnly)
                actions.Add(kit.Button(Lang.T("Musik hinzufügen"), () => { Open(DiscoverView()); return Task.CompletedTask; }, "\uE710"));
            kit.Actions(actions.ToArray());
            if (paused) kit.Note(Lang.T("Die Warteschlange ist angehalten."), true);

            var tabs = kit.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) });
            var content = kit.Add(new StackPanel { Spacing = 14 });
            var page = new PageKit(this, content, kit.Api, kit.Ct);

            static string Counted(string label, int count) => count > 0 ? $"{label} ({count})" : label;

            // Überschrift mit Anzahl und darunter die Karte mit den Zeilen.
            void Section(string title, JsonElement[] items, Action<StackPanel, JsonElement> row, params UIElement[] buttons)
            {
                if (items.Length == 0) return;
                page.Heading(Counted(title, items.Length), buttons);
                var card = page.Card();
                foreach (var item in items.Take(DownloadRows)) row(card, item);
                if (items.Length > DownloadRows) page.Note(Lang.F("Und {0} {0?weiterer:weitere}.", items.Length - DownloadRows));
            }

            // Ein Auftrag der Warteschlange. Was gerade lädt, lässt sich nicht mehr herausnehmen.
            void Job(StackPanel card, JsonElement job)
            {
                var song = job.Obj("song");
                var status = job.Str("status");
                var progress = job.Num("progress");
                var text = status switch
                {
                    "downloading" => Lang.F("Wird geladen · {0:0} %", progress), "error" => Lang.T("Fehler · ") + job.Str("message"), "done" => "", _ => Lang.T("Wartet")
                };
                var key = song.Str("song_id", song.Str("url"));
                page.LinkedRow(card, CatalogEntry.NameOf(song), Under(Names(new CatalogEntry(song)), text, status == "error"),
                    page.Cover(song.Str("cover_url"), CatalogEntry.NameOf(song), 44), null,
                    status == "error" ? page.Icon("\uE72C", Lang.T("Erneut versuchen"), () => Change(() => Retry(kit.Api, song))) : null,
                    status == "downloading" ? null : page.Icon("\uE711", Lang.T("Aus der Liste entfernen"), () => Change(() => kit.Api.Delete("api/queue/item?song_id=" + Downtify.Q(key), kit.Ct))),
                    QueuedMore(song));
                if (status == "downloading") page.Bar(card, progress);
            }

            void Draw()
            {
                content.Children.Clear();
                if (tab == DownloadTab.Running)
                {
                    if (list.Running == 0) page.Note(Lang.T("Gerade wird nichts geladen."));
                    Section(Lang.T("Wird geladen"), list.Loading, Job);
                    Section(Lang.T("Als Nächstes"), list.Waiting, Job);
                }
                else if (tab == DownloadTab.Done)
                {
                    if (list.Done.Length == 0) page.Note(Lang.T("Noch nichts fertig."));
                    else Section(Lang.T("Zuletzt geladen"), list.Done, Job,
                        page.Button(Lang.T("Ausblenden"), () => Change(() => kit.Api.Delete("api/queue/completed", kit.Ct)), "\uE73E"));
                }
                else
                {
                    if (problems == 0 && excluded.Length == 0) page.Note(Lang.T("Keine Probleme."));
                    if (list.Failed.Length > 0)
                        Section(Lang.T("Fehlgeschlagen"), list.Failed, Job, page.Button(Lang.T("Alle erneut versuchen"),
                            () => Change(() => Retry(kit.Api, list.Failed.Select(job => job.Obj("song")).ToArray())), "\uE72C"));
                    Section(Lang.T("Nicht geladen"), list.Missing, (card, song) =>
                    {
                        var row = song.Obj("song");
                        var artists = DownloadList.ArtistsOf(song);
                        page.LinkedRow(card, song.Str("name"), Under(artists.Length > 0 ? artists.Split(", ") : [], song.Str("error") + Lang.F("  ·  {0} {0?Versuch:Versuche}", song.Int("attempts")), true),
                            page.Cover(row.Str("cover_url"), song.Str("name"), 44), null,
                            row.ValueKind == JsonValueKind.Object ? page.Button(Lang.T("Erneut"), () => Change(() => Retry(kit.Api, row))) : null,
                            row.ValueKind == JsonValueKind.Object ? QueuedMore(row) : null);
                    });
                    Section(Lang.T("Unvollständige Playlists"), batches, (card, batch) =>
                    {
                        var id = batch.Str("spotify_playlist_id");
                        page.Row(card, batch.Str("playlist_name"), Lang.F("{0} von {1} geladen", batch.Int("downloaded_count"), batch.Int("expected_count")), null, null,
                            page.Button(Lang.T("Fehlende laden"), () => Change(() => kit.Api.Post("api/playlists/incomplete/download-missing",
                                new Dictionary<string, object> { ["spotify_playlist_id"] = id }, kit.Ct)), Icons.ToServer),
                            page.Menu((Lang.T("Vorhandene verknüpfen"), () => Change(() => kit.Api.Post("api/playlists/batches/" + Downtify.Q(id) + "/link-existing", null, kit.Ct))),
                                (Lang.T("Mit Dateien löschen"), async () =>
                                {
                                    if (await ConfirmDelete(Lang.T("Playlist samt Dateien löschen?"), Lang.T("Ohne Papierkorb werden die Audiodateien endgültig gelöscht.")))
                                        await Change(() => kit.Api.Delete("api/playlists/batches/" + Downtify.Q(id), kit.Ct));
                                })));
                    });
                    Section(Lang.T("Vom Laden ausgeschlossen"), excluded, (card, item) =>
                        page.LinkedRow(card, item.Str("title"), Under(Names(item.Str("artist")), item.Str("reason")), null, null,
                            page.Button(Lang.T("Wieder zulassen"), () => Change(() => kit.Api.Delete("api/v1/download-policy/exclusions/" + Downtify.Q(item.Str("id")), kit.Ct)))));
                }
            }

            void Choose(FocusState focus = FocusState.Unfocused)
            {
                tabs.Children.Clear();
                foreach (var (value, label, count) in new[]
                {
                    (DownloadTab.Running, Lang.T("Läuft"), list.Running), (DownloadTab.Done, Lang.T("Fertig"), list.Done.Length), (DownloadTab.Problems, Lang.T("Probleme"), problems)
                })
                {
                    var chip = Chip(Counted(label, count), value == tab);
                    chip.Click += (_, _) => { tab = value; Choose(chip.FocusState); };
                    tabs.Children.Add(chip);
                    if (value == tab && focus != FocusState.Unfocused) chip.Loaded += (_, _) => chip.Focus(focus);
                }
                Draw();
            }

            Choose();
            kit.Every(list.Running > 0 ? 3 : 20);
        });
    }

    // Das Menü eines Titels der Warteschlange. Ohne Katalog nur, wenn er schon in der Mediathek liegt.
    private Button? QueuedMore(JsonElement song)
    {
        var entry = new CatalogEntry(song);
        return Online || Known(entry) != null ? MoreButton((anchor, at) => EntryMenu(entry, anchor, at)) : null;
    }

    private static Task Retry(Downtify api, params JsonElement[] songs) => api.Post("api/download/batch",
        new Dictionary<string, object> { ["songs"] = songs, ["skip_if_in_library"] = true, ["generate_m3u"] = false }, default);
}
