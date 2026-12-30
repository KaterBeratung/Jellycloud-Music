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
            var problems = list.Failed.Length + list.Missing.Length + batches.Length + excluded.Length;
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
                actions.Add(kit.Button(paused ? "Fortsetzen" : "Anhalten", () => Change(() => kit.Api.Post(paused ? "api/queue/resume" : "api/queue/pause", null, kit.Ct), true),
                    paused ? "\uF5B0" : "\uF8AE", paused));
            actions.Add(kit.Button("Liste leeren", async () =>
            {
                if (await ConfirmDelete("Warteschlange leeren?", "Wartende Downloads werden abgebrochen. Geladene Dateien bleiben.", "Leeren"))
                    await Change(() => kit.Api.Delete("api/queue", kit.Ct));
            }, "\uE74D", enabled: rows.Length > 0));
            if (!kit.Api.LibraryOnly)
                actions.Add(kit.Button("Musik hinzufügen", () => { Open(DiscoverView()); return Task.CompletedTask; }, "\uE710"));
            kit.Actions(actions.ToArray());
            if (paused) kit.Note("Die Warteschlange ist angehalten.", true);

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
                if (items.Length > DownloadRows) page.Note($"Und {items.Length - DownloadRows} weitere.");
            }

            // Ein Auftrag der Warteschlange. Was gerade lädt, lässt sich nicht mehr herausnehmen.
            void Job(StackPanel card, JsonElement job)
            {
                var song = job.Obj("song");
                var status = job.Str("status");
                var progress = job.Num("progress");
                var text = status switch
                {
                    "downloading" => $"Wird geladen · {progress:0} %", "error" => "Fehler · " + job.Str("message"), "done" => "", _ => "Wartet"
                };
                var key = song.Str("song_id", song.Str("url"));
                page.LinkedRow(card, CatalogEntry.NameOf(song), Under(Names(new CatalogEntry(song)), text, status == "error"),
                    page.Cover(song.Str("cover_url"), CatalogEntry.NameOf(song), 44), null,
                    status == "error" ? page.Icon("\uE72C", "Erneut versuchen", () => Change(() => Retry(kit.Api, song))) : null,
                    status == "downloading" ? null : page.Icon("\uE711", "Aus der Liste entfernen", () => Change(() => kit.Api.Delete("api/queue/item?song_id=" + Downtify.Q(key), kit.Ct))));
                if (status == "downloading") page.Bar(card, progress);
            }

            void Draw()
            {
                content.Children.Clear();
                if (tab == DownloadTab.Running)
                {
                    if (list.Running == 0) page.Note("Gerade wird nichts geladen.");
                    Section("Wird geladen", list.Loading, Job);
                    Section("Als Nächstes", list.Waiting, Job);
                }
                else if (tab == DownloadTab.Done)
                {
                    if (list.Done.Length == 0) page.Note("Noch nichts fertig.");
                    else Section("Zuletzt geladen", list.Done, Job,
                        page.Button("Ausblenden", () => Change(() => kit.Api.Delete("api/queue/completed", kit.Ct)), "\uE73E"));
                }
                else
                {
                    if (problems == 0) page.Note("Keine Probleme.");
                    if (list.Failed.Length > 0)
                        Section("Fehlgeschlagen", list.Failed, Job, page.Button("Alle erneut versuchen",
                            () => Change(() => Retry(kit.Api, list.Failed.Select(job => job.Obj("song")).ToArray())), "\uE72C"));
                    Section("Nicht geladen", list.Missing, (card, song) =>
                    {
                        var row = song.Obj("song");
                        var artists = DownloadList.ArtistsOf(song);
                        page.LinkedRow(card, song.Str("name"), Under(artists.Length > 0 ? artists.Split(", ") : [], song.Str("error") + $"  ·  {song.Int("attempts")} Versuche", true),
                            page.Cover(row.Str("cover_url"), song.Str("name"), 44), null,
                            row.ValueKind == JsonValueKind.Object ? page.Button("Erneut", () => Change(() => Retry(kit.Api, row))) : null);
                    });
                    Section("Unvollständige Playlists", batches, (card, batch) =>
                    {
                        var id = batch.Str("spotify_playlist_id");
                        page.Row(card, batch.Str("playlist_name"), $"{batch.Int("downloaded_count")} von {batch.Int("expected_count")} geladen", null, null,
                            page.Button("Fehlende laden", () => Change(() => kit.Api.Post("api/playlists/incomplete/download-missing",
                                new Dictionary<string, object> { ["spotify_playlist_id"] = id }, kit.Ct)), Icons.ToServer),
                            page.Menu(("Vorhandene verknüpfen", () => Change(() => kit.Api.Post("api/playlists/batches/" + Downtify.Q(id) + "/link-existing", null, kit.Ct))),
                                ("Mit Dateien löschen", async () =>
                                {
                                    if (await ConfirmDelete("Playlist samt Dateien löschen?", "Ohne Papierkorb werden die Audiodateien endgültig gelöscht."))
                                        await Change(() => kit.Api.Delete("api/playlists/batches/" + Downtify.Q(id), kit.Ct));
                                })));
                    });
                    Section("Vom Laden ausgeschlossen", excluded, (card, item) =>
                        page.LinkedRow(card, item.Str("title"), Under(Names(item.Str("artist")), item.Str("reason")), null, null,
                            page.Button("Wieder zulassen", () => Change(() => kit.Api.Delete("api/v1/download-policy/exclusions/" + Downtify.Q(item.Str("id")), kit.Ct)))));
                }
            }

            void Choose(FocusState focus = FocusState.Unfocused)
            {
                tabs.Children.Clear();
                foreach (var (value, label, count) in new[]
                {
                    (DownloadTab.Running, "Läuft", list.Running), (DownloadTab.Done, "Fertig", list.Done.Length), (DownloadTab.Problems, "Probleme", problems)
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

    private static Task Retry(Downtify api, params JsonElement[] songs) => api.Post("api/download/batch",
        new Dictionary<string, object> { ["songs"] = songs, ["skip_if_in_library"] = true, ["generate_m3u"] = false }, default);
}
