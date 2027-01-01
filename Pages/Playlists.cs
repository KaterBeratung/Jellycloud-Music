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
            var input = await Ask(Lang.T("Anmeldung erforderlich"), Lang.T("Anmelden"),
                new Input(Lang.T("Passwort für ") + api.Current!.User, Secret: true));
            if (input == null || input[0].Length == 0 || api != server) return false;
            await api.SignInWeb(api.Current.User, input[0], lifetime.Token);
            KeepSession();
            _ = SyncDeviceName(api);
            RecentUnlocked();
        }
        if (!admin || api.Admin) return true;
        Message(Notice, Lang.T("Das darf nur ein Administrator."));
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

    private async Task DeleteList(Playlist list)
    {
        var keeps = list.Manual || server is null or { IsSubsonic: true };
        var title = Lang.F("„{0}“ löschen?", list.Title);
        if (!(keeps ? await ConfirmOnce("playlist", title, Lang.T("Die Titel bleiben in deiner Mediathek."))
            : await ConfirmDelete(title, Lang.T("Achtung: Bei importierten Playlists löscht Downtify auch die Audiodateien auf dem Server, sofern kein Papierkorb eingerichtet ist. Das lässt sich dann nicht rückgängig machen.")))) return;
        if (server is not { } api) playlists = playlists.Where(p => p.Name != list.Name).ToArray();
        else
        {
            // Importierte Playlists löscht Downtify nur für eine Anmeldung mit Passwort.
            if (!list.Manual && !api.IsSubsonic && !await EnsureWeb()) return;
            await api.DeletePlaylist(list, lifetime.Token);
        }
        // Eine neue Playlist mit diesem Namen beginnt wieder in ihrer eigenen Reihenfolge.
        settings.SortPlaylist(list.Name, new());
        offline?.Change(m => m.Lists.Remove(list.Name));
        SaveSettings();
        if (page == "Detail" && detail?.List?.Name == list.Name) Go("Lists");
        await PlaylistsChanged(Lang.T("Playlist gelöscht · ") + list.Title);
    }

    private async Task ShareList(Playlist list)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var names = await api.Get("api/v1/usernames", lifetime.Token);
        var all = await api.Get("api/v1/playlists", lifetime.Token);
        var current = all.Items().FirstOrDefault(p => p.Str("name") == list.Name);
        var shared = current.Strings("shared_with").ToHashSet();
        var editors = current.Strings("editors").ToHashSet();

        var options = new[] { ("private", Lang.T("Privat – nur du")), ("shared", Lang.T("Mit ausgewählten Benutzern")), ("public", Lang.T("Öffentlich – alle auf diesem Server")) };
        var box = new ComboBox { Header = Lang.T("Sichtbarkeit"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var (_, label) in options) box.Items.Add(label);
        box.SelectedIndex = Math.Max(0, Array.FindIndex(options, o => o.Item1 == current.Str("visibility", "private")));
        var people = new StackPanel { Spacing = 2 };
        var rows = new List<(string Name, CheckBox See, CheckBox Edit)>();
        foreach (var name in names.Strings("usernames").Where(n => !n.Equals(api.Current!.User, StringComparison.OrdinalIgnoreCase)))
        {
            var see = new CheckBox { Content = name, IsChecked = shared.Contains(name), MinWidth = 200 };
            var edit = new CheckBox { Content = Lang.T("darf bearbeiten"), IsChecked = editors.Contains(name) };
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            line.Children.Add(see);
            line.Children.Add(edit);
            people.Children.Add(line);
            rows.Add((name, see, edit));
        }
        var panel = new StackPanel { Spacing = 14, Width = FormWidth };
        panel.Children.Add(box);
        panel.Children.Add(people);
        void Show() => people.Visibility = V(options[box.SelectedIndex].Item1 != "private");
        box.SelectionChanged += (_, _) => Show();
        Show();
        if (!await ShowDialog(Lang.T("Teilen · ") + list.Title, Scrolling(panel, 440), Lang.T("Speichern"))) return;
        await api.Put("api/library/playlists/visibility", new Dictionary<string, object>
        {
            ["name"] = list.Name, ["visibility"] = options[box.SelectedIndex].Item1,
            ["shared_with"] = rows.Where(r => r.See.IsChecked == true || r.Edit.IsChecked == true).Select(r => r.Name).ToArray(),
            ["editors"] = rows.Where(r => r.Edit.IsChecked == true).Select(r => r.Name).ToArray()
        }, lifetime.Token);
        await PlaylistsChanged(Lang.T("Freigabe gespeichert"));
    }

    private async Task FollowList(Playlist list)
    {
        if (server is not { } api) return;
        if (list.Followed) await api.Delete("api/v1/playlists/follow?name=" + Downtify.Q(list.Name), lifetime.Token);
        else await api.Post("api/v1/playlists/follow", new { name = list.Name }, lifetime.Token);
        await PlaylistsChanged(list.Followed ? Lang.T("Nicht mehr gefolgt") : Lang.F("Du folgst „{0}“", list.Title));
    }

    private async Task PinList(Playlist list)
    {
        if (server is not { } api) return;
        await api.Put("api/v1/playlists/favorite", new { name = list.Name, favorite = !list.Favorite }, lifetime.Token);
        await PlaylistsChanged(list.Favorite ? Lang.T("Gelöst") : Lang.T("Oben angeheftet"));
    }

    private async Task CopyList(Playlist list)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var name = await Prompt(Lang.T("Kopie erstellen"), Lang.T("Name der neuen Playlist"), list.Title + Lang.T(" (Kopie)"), Lang.T("Erstellen"));
        if (name == null) return;
        await api.Post("api/library/playlists/copy", new Dictionary<string, object> { ["name"] = list.Name, ["new_name"] = name }, lifetime.Token);
        await PlaylistsChanged(Lang.T("Kopie erstellt · ") + name);
    }

    private async Task DetachList(Playlist list)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        if (!await Confirm(Lang.T("In eigene Playlist umwandeln?"), Lang.T("Du kannst sie danach frei bearbeiten. Sie wird nicht mehr mit der Quelle abgeglichen."), Lang.T("Umwandeln"))) return;
        await api.Post("api/library/playlists/detach", new { name = list.Name }, lifetime.Token);
        await PlaylistsChanged(Lang.T("Umgewandelt · ") + list.Title);
    }

    // Playlists, die in den Musikordnern des Servers liegen, übernehmen.
    private async Task ImportLists()
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var data = await api.Get("api/library/playlists/external", lifetime.Token);
        var found = data.Items("playlists");
        if (found.Length == 0) { await Info(Lang.T("Playlists übernehmen"), Lang.T("Auf dem Server wurden keine weiteren Playlist-Dateien gefunden.")); return; }
        var panel = new StackPanel { Spacing = 2, Width = FormWidth };
        var boxes = found.Select(p => new CheckBox
        {
            Content = p.Str("name") + "  ·  " + Lang.F("{0} Titel", p.Int("count")) + (p.Str("imported_name").Length > 0 ? Lang.T("  (schon übernommen)") : ""),
            Tag = p, IsEnabled = p.Str("imported_name").Length == 0
        }).ToArray();
        foreach (var box in boxes) panel.Children.Add(box);
        if (!await ShowDialog(Lang.T("Playlists übernehmen"), Scrolling(panel, 440), Lang.T("Übernehmen"))) return;
        var chosen = boxes.Where(b => b.IsChecked == true).Select(b => (System.Text.Json.JsonElement)b.Tag)
            .Select(p => new Dictionary<string, object> { ["source_id"] = p.Str("source_id"), ["revision"] = p.Str("revision") }).Take(50).ToArray();
        if (chosen.Length == 0) return;
        await api.Post("api/library/playlists/external", new { selected = chosen }, lifetime.Token);
        await PlaylistsChanged(Lang.F("{0} {0?Playlist:Playlists} übernommen", chosen.Length));
    }

    private void DetailMenuClick(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        if (page == "Podcasts")
        {
            menu.Items.Add(MenuItem(Lang.T("Podcast suchen und abonnieren"), () => { Open(PodcastsView()); return Task.CompletedTask; }));
        }
        else if (page is "Tracks" or "ArtistTracks" or "Likes")
            menu.Items.Add(EditManyItem(visible));
        else
        {
            menu.Items.Add(MenuItem(Lang.T("Playlists vom Server übernehmen"), ImportLists));
            if (server is { LibraryOnly: false })
            {
                menu.Items.Add(MenuItem(Lang.T("Playlist aus einem Link laden"), async () =>
                {
                    var link = await Prompt(Lang.T("Playlist aus einem Link"), Lang.T("Spotify-, YouTube-, Deezer- oder SoundCloud-Link"), action: Lang.T("Öffnen"));
                    if (link != null) OpenOnline(link);
                }));
                menu.Items.Add(MenuItem(Lang.T("CSV-Datei importieren"), ImportCsv));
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
        if (new FileInfo(file.Path).Length > 2_000_000) { Message(Notice, Lang.T("Die Datei ist zu groß.")); return; }
        var csv = await File.ReadAllTextAsync(file.Path, lifetime.Token);
        var name = await Prompt(Lang.T("CSV importieren"), Lang.T("Name der Playlist"), file.DisplayName, Lang.T("Laden"));
        if (name == null) return;
        var result = await api.Post("api/download/csv", new Dictionary<string, object>
        { ["csv"] = csv, ["playlist_name"] = name, ["generate_m3u"] = true }, lifetime.Token);
        Message(Notice, Lang.F("{0} Titel {0?wird:werden} auf den Server geladen · ", result.Int("count")) + name);
    }

    private async Task StoreAll(Shelf item)
    {
        if (offline is not { } cache || server is not { } api) return;
        var missing = item.Tracks.Where(t => t.InLibrary && cache.Find(t) == null).DistinctBy(t => t.Id).ToArray();
        if (missing.Length > 0 && (!await Confirm(Lang.F("{0} Titel auf diesem PC speichern?", missing.Length), item.Name, Lang.T("Speichern")) || api != server)) return;
        // Eine so gespeicherte Playlist hält die App aktuell, und früher Entferntes ist wieder gewünscht.
        cache.Change(m =>
        {
            if (item.List is { } list) m.Lists.Add(list.Name);
            m.Removed.ExceptWith(item.Tracks.Select(t => t.Id));
        });
        keepFailed.ExceptWith(missing.Select(t => t.Id));
        if (missing.Length == 0) { Message(Notice, Lang.T("Alles ist schon auf diesem PC gespeichert.")); return; }
        var ct = storing.Token;
        for (var i = 0; i < missing.Length; i++)
        {
            await FreeNetwork(ct);
            // Wer die Playlist inzwischen wieder abgewählt hat, will den Rest nicht mehr.
            if (api != server || item.List is { } list && !cache.Marked().Lists.Contains(list.Name)) return;
            if (!saving.Add(missing[i].Id)) continue;
            try
            {
                Message(Notice, Lang.F("Wird auf diesem PC gespeichert · {0} von {1}", i + 1, missing.Length));
                ShowLoads();
                await cache.Save(api, missing[i], ct);
                _ = Measure(missing[i]);
            }
            catch (Exception ex) when (Refused(ex)) { keepFailed.Add(missing[i].Id); throw; }
            finally { saving.Remove(missing[i].Id); ShowLoads(); }
        }
        ShowSideGroups();
        Message(Notice, Lang.T("Auf diesem PC gespeichert · ") + item.Name);
    }
}
