using System.Collections.ObjectModel;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace JellycloudMusic;

// Playlists umbenennen, löschen, sortieren, teilen und übernehmen.
public sealed partial class MainWindow
{
    private sealed record ListEntry(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    // Manches erlaubt Downtify nur einer Anmeldung mit Passwort. Fragt dann danach.
    private async Task<bool> EnsureWeb(bool admin = false)
    {
        if (server is not { } api) return false;
        if (!api.SignedIn)
        {
            var input = await Ask("Anmeldung erforderlich", "Anmelden",
                new Input("Passwort für " + api.Current!.User, Secret: true));
            if (input == null || input[0].Length == 0 || api != server) return false;
            await api.SignInWeb(api.Current.User, input[0], lifetime.Token);
            KeepSession();
        }
        if (!admin || api.Admin) return true;
        Message(Notice, "Das darf nur ein Administrator.");
        return false;
    }

    private async Task PlaylistsChanged(string? message = null)
    {
        if (server is { } api)
        {
            var updated = await api.Playlists(lifetime.Token);
            if (api != server) return;
            playlists = updated;
        }
        var open = detail?.List?.Name;
        Reindex();
        if (page == "Detail" && open != null && detail == null) Go("Lists");
        else RefreshView();
        if (message != null) Message(Notice, message);
    }

    private void ExtendMenu(Shelf item, IList<MenuFlyoutItemBase> items)
    {
        if (item.List is { } list)
        {
            items.Add(new MenuFlyoutSeparator());
            foreach (var entry in PlaylistActions(list)) items.Add(entry);
        }
        else if (item.Podcast is { } show)
            items.Add(MenuItem("Podcast verwalten", () => { Open(PodcastView(show.Id)); return Task.CompletedTask; }));
        else if (server is { LibraryOnly: false })
        {
            if (item.Portrait)
            {
                items.Add(MenuItem("Online ansehen", () => { Open(ArtistView(null, item.Name)); return Task.CompletedTask; }));
                items.Add(MenuItem("Beobachten", () => WatchArtist(item.Name)));
                items.Add(MenuItem("Künstler-Radio", () => ArtistRadio(item.Name)));
            }
            else items.Add(MenuItem("Fehlende Titel online finden", () => FindAlbumOnline(item)));
        }
        // Beschreibt die Liste selbst: Sortieren gehört auf der Detailseite ins Menü.
        if (page == "Detail" && detail == item)
        {
            var sort = new MenuFlyoutSubItem { Text = "Sortieren" };
            FillSort(sort.Items);
            items.Add(sort);
        }
        if (server != null && item.Podcast == null && item.Tracks.Length > 0 && item.Tracks.All(t => t.InLibrary && t.LocalPath == null))
            items.Add(MenuItem("Als ZIP speichern", () => SaveArchive(item)));
    }

    private MenuFlyoutItem MenuItem(string label, Func<Task> run)
    {
        var option = new MenuFlyoutItem { Text = label };
        option.Click += (_, _) => Run(run);
        return option;
    }

    private IEnumerable<MenuFlyoutItemBase> PlaylistActions(Playlist list)
    {
        if (list.Liked) yield break;
        if (list.Mine)
        {
            yield return MenuItem("Umbenennen", () => RenameList(list));
            if (list.Manual)
            {
                yield return MenuItem("Reihenfolge ändern", () => ReorderList(list));
                if (server != null)
                {
                    yield return MenuItem("Cover ändern", () => ChangeCover(list));
                    yield return MenuItem("Cover entfernen", () => RemoveCover(list));
                    yield return MenuItem("Sichtbarkeit und Teilen", () => ShareList(list));
                }
            }
            else if (server != null)
                yield return MenuItem("In eigene Playlist umwandeln", () => DetachList(list));
        }
        if (server != null)
        {
            if (!list.Mine) yield return MenuItem(list.Followed ? "Nicht mehr folgen" : "Folgen", () => FollowList(list));
            yield return MenuItem("Kopie erstellen", () => CopyList(list));
            yield return MenuItem(list.Favorite ? "Lösen" : "Oben anheften", () => PinList(list));
        }
        if (list.Mine)
        {
            yield return new MenuFlyoutSeparator();
            yield return MenuItem("Löschen", () => DeleteList(list));
        }
    }

    private MenuFlyout EditMenu(Playlist list)
    {
        var menu = new MenuFlyout();
        foreach (var entry in PlaylistActions(list)) menu.Items.Add(entry);
        return menu;
    }

    private async Task RenameList(Playlist list)
    {
        var name = await Prompt("Playlist umbenennen", "Name", list.Title);
        if (name == null || name == list.Title) return;
        if (playlists.Any(p => p.Name != list.Name && p.Title.Equals(name, StringComparison.OrdinalIgnoreCase)))
        { Message(Notice, "Es gibt schon eine Playlist mit diesem Namen."); return; }
        if (server is not { } api)
        {
            playlists = playlists.Select(p => p.Name == list.Name ? p with { Name = name } : p).ToArray();
            if (detail?.List?.Name == list.Name) detail = detail with { Name = name, List = list with { Name = name } };
        }
        else
        {
            // Importierte Playlists behalten ihren Namen und bekommen nur eine eigene Anzeige.
            if (!list.Manual && !await EnsureWeb()) return;
            var body = new Dictionary<string, object> { ["name"] = list.Name, ["new_name"] = name };
            await api.Post(list.Manual ? "api/v1/playlists/rename" : "api/library/playlists/rename", body, lifetime.Token);
            if (list.Manual && detail?.List?.Name == list.Name) detail = detail with { Name = name, List = list with { Name = name, DisplayName = null } };
        }
        await PlaylistsChanged("Umbenannt in „" + name + "“");
    }

    private async Task DeleteList(Playlist list)
    {
        var text = list.Manual ? "Die Titel bleiben in deiner Mediathek."
            : "Achtung: Bei importierten Playlists löscht Downtify auch die Audiodateien auf dem Server, sofern kein Papierkorb eingerichtet ist. Das lässt sich dann nicht rückgängig machen.";
        if (!await ConfirmDelete("„" + list.Title + "“ löschen?", text)) return;
        if (server is not { } api) playlists = playlists.Where(p => p.Name != list.Name).ToArray();
        else if (list.Manual) await api.Delete("api/v1/playlists?name=" + Downtify.Q(list.Name), lifetime.Token);
        else
        {
            if (!await EnsureWeb()) return;
            await api.Delete("api/library/playlist?playlist_name=" + Downtify.Q(list.Name), lifetime.Token);
        }
        if (page == "Detail" && detail?.List?.Name == list.Name) Go("Lists");
        await PlaylistsChanged("Playlist gelöscht · " + list.Title);
    }

    private async Task ReorderList(Playlist list)
    {
        var items = new ObservableCollection<ListEntry>(list.TrackIds.Select(id => new ListEntry(id,
            index.TryGetValue(id, out var t) ? t.ToString() : "Nicht verfügbarer Titel")));
        if (items.Count < 2) { Message(Notice, "Hier gibt es nichts zu sortieren."); return; }
        var view = new ListView
        {
            ItemsSource = items, CanReorderItems = true, CanDragItems = true, AllowDrop = true,
            SelectionMode = ListViewSelectionMode.Single, Width = 460, Height = 420
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Ziehe die Titel an die gewünschte Stelle." });
        panel.Children.Add(view);
        if (!await ShowDialog("Reihenfolge · " + list.Title, panel, "Speichern")) return;
        var order = items.Select(i => i.Id).ToArray();
        if (server is { } api)
            await api.Put("api/v1/playlists/order", new Dictionary<string, object> { ["name"] = list.Name, ["track_ids"] = order }, lifetime.Token);
        else playlists = playlists.Select(p => p.Name == list.Name ? p with { TrackIds = order } : p).ToArray();
        await PlaylistsChanged("Reihenfolge gespeichert");
    }

    private async Task ChangeCover(Playlist list)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        foreach (var ext in new[] { ".jpg", ".jpeg", ".png", ".webp" }) picker.FileTypeFilter.Add(ext);
        if (await picker.PickSingleFileAsync() is not { } file) return;
        var bytes = await File.ReadAllBytesAsync(file.Path, lifetime.Token);
        var type = file.FileType.ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
        await api.Upload(System.Net.Http.HttpMethod.Put, "api/library/playlists/cover?name=" + Downtify.Q(list.Name), bytes, type, lifetime.Token);
        covers.Clear();
        await PlaylistsChanged("Cover gespeichert");
    }

    private async Task RemoveCover(Playlist list)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        await api.Delete("api/library/playlists/cover?name=" + Downtify.Q(list.Name), lifetime.Token);
        covers.Clear();
        await PlaylistsChanged("Cover entfernt");
    }

    private async Task ShareList(Playlist list)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var names = await api.Get("api/v1/usernames", lifetime.Token);
        var all = await api.Get("api/v1/playlists", lifetime.Token);
        var current = all.Items().FirstOrDefault(p => p.Str("name") == list.Name);
        var shared = current.Strings("shared_with").ToHashSet();
        var editors = current.Strings("editors").ToHashSet();

        var options = new[] { ("private", "Privat – nur du"), ("shared", "Mit ausgewählten Benutzern"), ("public", "Öffentlich – alle auf diesem Server") };
        var box = new ComboBox { Header = "Sichtbarkeit", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var (_, label) in options) box.Items.Add(label);
        box.SelectedIndex = Math.Max(0, Array.FindIndex(options, o => o.Item1 == current.Str("visibility", "private")));
        var people = new StackPanel { Spacing = 2 };
        var rows = new List<(string Name, CheckBox See, CheckBox Edit)>();
        foreach (var name in names.Strings("usernames").Where(n => !n.Equals(api.Current!.User, StringComparison.OrdinalIgnoreCase)))
        {
            var see = new CheckBox { Content = name, IsChecked = shared.Contains(name), MinWidth = 200 };
            var edit = new CheckBox { Content = "darf bearbeiten", IsChecked = editors.Contains(name) };
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            line.Children.Add(see);
            line.Children.Add(edit);
            people.Children.Add(line);
            rows.Add((name, see, edit));
        }
        var panel = new StackPanel { Spacing = 14, MinWidth = 380 };
        panel.Children.Add(box);
        panel.Children.Add(people);
        void Show() => people.Visibility = V(options[box.SelectedIndex].Item1 != "private");
        box.SelectionChanged += (_, _) => Show();
        Show();
        if (!await ShowDialog("Teilen · " + list.Title, new ScrollViewer { Content = panel, MaxHeight = 440 }, "Speichern")) return;
        await api.Put("api/library/playlists/visibility", new Dictionary<string, object>
        {
            ["name"] = list.Name, ["visibility"] = options[box.SelectedIndex].Item1,
            ["shared_with"] = rows.Where(r => r.See.IsChecked == true || r.Edit.IsChecked == true).Select(r => r.Name).ToArray(),
            ["editors"] = rows.Where(r => r.Edit.IsChecked == true).Select(r => r.Name).ToArray()
        }, lifetime.Token);
        await PlaylistsChanged("Freigabe gespeichert");
    }

    private async Task FollowList(Playlist list)
    {
        if (server is not { } api) return;
        if (list.Followed) await api.Delete("api/v1/playlists/follow?name=" + Downtify.Q(list.Name), lifetime.Token);
        else await api.Post("api/v1/playlists/follow", new { name = list.Name }, lifetime.Token);
        await PlaylistsChanged(list.Followed ? "Nicht mehr gefolgt" : "Du folgst „" + list.Title + "“");
    }

    private async Task PinList(Playlist list)
    {
        if (server is not { } api) return;
        await api.Put("api/v1/playlists/favorite", new { name = list.Name, favorite = !list.Favorite }, lifetime.Token);
        await PlaylistsChanged(list.Favorite ? "Gelöst" : "Oben angeheftet");
    }

    private async Task CopyList(Playlist list)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var name = await Prompt("Kopie erstellen", "Name der neuen Playlist", list.Title + " (Kopie)", "Erstellen");
        if (name == null) return;
        await api.Post("api/library/playlists/copy", new Dictionary<string, object> { ["name"] = list.Name, ["new_name"] = name }, lifetime.Token);
        await PlaylistsChanged("Kopie erstellt · " + name);
    }

    private async Task DetachList(Playlist list)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        if (!await Confirm("In eigene Playlist umwandeln?", "Du kannst sie danach frei bearbeiten. Sie wird nicht mehr mit der Quelle abgeglichen.", "Umwandeln")) return;
        await api.Post("api/library/playlists/detach", new { name = list.Name }, lifetime.Token);
        await PlaylistsChanged("Umgewandelt · " + list.Title);
    }

    // Playlists, die in den Musikordnern des Servers liegen, übernehmen.
    private async Task ImportLists()
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var data = await api.Get("api/library/playlists/external", lifetime.Token);
        var found = data.Items("playlists");
        if (found.Length == 0) { await Info("Playlists übernehmen", "Auf dem Server wurden keine weiteren Playlist-Dateien gefunden."); return; }
        var panel = new StackPanel { Spacing = 2, MinWidth = 380 };
        var boxes = found.Select(p => new CheckBox
        {
            Content = p.Str("name") + "  ·  " + p.Int("count") + " Titel" + (p.Str("imported_name").Length > 0 ? "  (schon übernommen)" : ""),
            Tag = p, IsEnabled = p.Str("imported_name").Length == 0
        }).ToArray();
        foreach (var box in boxes) panel.Children.Add(box);
        if (!await ShowDialog("Playlists übernehmen", new ScrollViewer { Content = panel, MaxHeight = 440 }, "Übernehmen")) return;
        var chosen = boxes.Where(b => b.IsChecked == true).Select(b => (System.Text.Json.JsonElement)b.Tag)
            .Select(p => new Dictionary<string, object> { ["source_id"] = p.Str("source_id"), ["revision"] = p.Str("revision") }).Take(50).ToArray();
        if (chosen.Length == 0) return;
        await api.Post("api/library/playlists/external", new { selected = chosen }, lifetime.Token);
        await PlaylistsChanged(chosen.Length + " Playlists übernommen");
    }

    private void DetailMenuClick(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        if (page == "Podcasts")
        {
            menu.Items.Add(MenuItem("Podcast suchen und abonnieren", () => { Open(PodcastsView()); return Task.CompletedTask; }));
        }
        else
        {
            menu.Items.Add(MenuItem("Playlists vom Server übernehmen", ImportLists));
            if (server is { LibraryOnly: false })
            {
                menu.Items.Add(MenuItem("Playlist aus einem Link laden", async () =>
                {
                    var link = await Prompt("Playlist aus einem Link", "Spotify-, YouTube-, Deezer- oder SoundCloud-Link", action: "Öffnen");
                    if (link != null) OpenOnline(link);
                }));
                menu.Items.Add(MenuItem("CSV-Datei importieren", ImportCsv));
            }
        }
        menu.ShowAt((FrameworkElement)sender);
    }

    private async Task ImportCsv()
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".csv");
        picker.FileTypeFilter.Add(".txt");
        if (await picker.PickSingleFileAsync() is not { } file) return;
        if (new FileInfo(file.Path).Length > 2_000_000) { Message(Notice, "Die Datei ist zu groß."); return; }
        var csv = await File.ReadAllTextAsync(file.Path, lifetime.Token);
        var name = await Prompt("CSV importieren", "Name der Playlist", file.DisplayName, "Laden");
        if (name == null) return;
        var result = await api.Post("api/download/csv", new Dictionary<string, object>
        { ["csv"] = csv, ["playlist_name"] = name, ["generate_m3u"] = true }, lifetime.Token);
        Message(Notice, result.Int("count") + " Titel werden geladen · " + name);
    }

    private async Task StoreAll(Shelf item)
    {
        if (offline is not { } cache || server is not { } api) return;
        var missing = item.Tracks.Where(t => t.InLibrary && cache.Find(t) == null).DistinctBy(t => t.Id).ToArray();
        if (missing.Length == 0) { Message(Notice, "Alles ist schon offline verfügbar."); return; }
        if (!await Confirm($"{missing.Length} Titel offline speichern?", item.Name, "Speichern")) return;
        for (var i = 0; i < missing.Length; i++)
        {
            if (api != server) return;
            if (!saving.Add(missing[i].Id)) continue;
            try
            {
                Message(Notice, $"Wird offline gespeichert · {i + 1} von {missing.Length}");
                await cache.Save(api, missing[i], lifetime.Token);
            }
            finally { saving.Remove(missing[i].Id); }
        }
        Message(Notice, "Offline verfügbar · " + item.Name);
    }
}
