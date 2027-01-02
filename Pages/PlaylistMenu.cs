using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Die Menüs zu Playlists und Alben, die Knöpfe im Kopf einer Playlist und das Hinzufügen von Titeln.
public sealed partial class MainWindow
{
    private static MenuFlyoutItem Entry(string label, string? glyph, Action run)
    {
        var item = new MenuFlyoutItem { Text = label };
        if (glyph != null) item.Icon = Icons.Make(glyph);
        item.Click += (_, _) => run();
        return item;
    }

    private MenuFlyoutItem MenuItem(string label, Func<Task> run, string? glyph = null) => Entry(label, glyph, () => Run(run));

    // Was sich nicht zurückholen lässt, steht rot am Ende.
    private MenuFlyoutItem DangerItem(string label, Func<Task> run, string glyph = "\uE74D")
    {
        var item = MenuItem(label, run, glyph);
        item.Foreground = item.Icon.Foreground = Ink(255, 122, 122);
        return item;
    }

    private bool Zippable(Shelf item) => server is { IsSubsonic: false } && item.Podcast == null && item.Tracks.Length > 0
        && item.Tracks.All(t => t.InLibrary && t.LocalPath == null);

    private void ExtendMenu(Shelf item, IList<MenuFlyoutItemBase> items)
    {
        var list = item.List;
        if (item.Mix != null)
        {
            if (CanSavePlaylist(item.Tracks)) items.Add(MenuItem(Lang.T("Als Playlist speichern"), () => SavePlaylist(item.Name, item.Tracks), "\uE710"));
            if (server is { LibraryOnly: false } && item.Tracks.Any(t => t.Stream != null))
                items.Add(MenuItem(Lang.T("Neue Songs als Playlist laden"), () => DownloadFresh(item), Icons.ToServer));
            items.Add(MenuItem(Lang.T("Teilen"), () => ShareMix(item), "\uE72D"));
            return;
        }
        if (list != null)
        {
            items.Add(new MenuFlyoutSeparator());
            if (Linked(list)) items.Add(MenuItem(Lang.T("Auf neue Titel prüfen"), () => CheckSource(list), "\uE72C"));
            if (list.Writable) items.Add(MenuItem(Lang.T("Titel hinzufügen"), () => AddSongs(list), "\uE710"));
            var own = list is { Mine: true, Liked: false };
            if (own) items.Add(MenuItem(Lang.T("Bearbeiten …"), () => EditList(list), "\uE70F"));
            if (ShareEntries(item).Any())
            {
                var share = new MenuFlyoutSubItem { Text = Lang.T("Teilen"), Icon = new FontIcon { Glyph = "\uE72D" } };
                foreach (var entry in ShareEntries(item)) share.Items.Add(entry);
                items.Add(share);
            }
            if (server is { IsSubsonic: false } && !list.Mine && !list.Liked)
                items.Add(MenuItem(list.Followed ? Lang.T("Nicht mehr folgen") : Lang.T("Folgen"), () => FollowList(list), list.Followed ? "\uE73E" : "\uE8FA"));
            if (Zippable(item)) items.Add(MenuItem(Lang.T("Als ZIP herunterladen"), () => SaveArchive(item), "\uE896"));
            if (own && !list.Manual && server is { IsSubsonic: false }) items.Add(MenuItem(Lang.T("In eigene Playlist umwandeln"), () => DetachList(list), "\uE71B"));
            if (server is { IsSubsonic: false } && !list.Liked) items.Add(MenuItem(Lang.T("Kopie erstellen"), () => CopyList(list), "\uE8C8"));
        }
        else if (item.Podcast is { } show)
            items.Add(MenuItem(Lang.T("Podcast verwalten"), () => { Open(PodcastView(show.Id)); return Task.CompletedTask; }, "\uE713"));
        else if (server is { LibraryOnly: false })
        {
            if (item.Portrait)
            {
                items.Add(MenuItem(Lang.T("Online ansehen"), () => { Open(ArtistView(null, item.Name)); return Task.CompletedTask; }, "\uE774"));
                items.Add(MenuItem(Lang.T("Beobachten"), () => WatchArtist(item.Name), "\uE7B3"));
                items.Add(MenuItem(Lang.T("Künstler-Radio"), () => ArtistRadio(item.Name), "\uE93E"));
            }
            else items.Add(MenuItem(Lang.T("Fehlende Titel online finden"), () => FindAlbumOnline(item), "\uE774"));
        }
        if (list == null && Zippable(item)) items.Add(MenuItem(Lang.T("Als ZIP herunterladen"), () => SaveArchive(item), "\uE896"));
        OfflineEntries(item, items);
        if (item.Portrait && server is { IsSubsonic: false, Admin: true })
            items.Add(MenuItem(Lang.T("Künstlerfoto ändern …"), () => ChangeArtistPhoto(item.Name), "\uE91B"));
        // Künstler, Album und Playlist: die Angaben ihrer Titel auf einmal ändern. Beim Album ist alles angehakt.
        var whole = AlbumOf(item) != null;
        if (item.Podcast == null && (list != null || item.Portrait || whole) && Editable(item.Tracks).Length > 0)
            items.Add(EditManyItem(item.Tracks, preselected: whole));
        if (list is { Mine: true, Liked: false })
        {
            items.Add(new MenuFlyoutSeparator());
            items.Add(DangerItem(Lang.T("Playlist löschen"), () => DeleteList(list)));
        }
        if (OwnServer && AlbumOf(item) is { } album && Downtify.Deletable(album.Tracks).Length > 0)
        {
            items.Add(new MenuFlyoutSeparator());
            if (!selecting && SelectsAlbums && ShownAlbums.Contains(item))
                items.Add(Entry(Lang.T("Auswählen"), "\uE762", () => StartSelection(album: album)));
            items.Add(DangerItem(Lang.T("Album löschen"), () => DeleteFromServer(album.Tracks, AlbumLabel(album))));
        }
        if (OwnServer && item is { Portrait: true, List: null, Podcast: null } && Downtify.Deletable(Music.Own(library, item.Name)).Length > 0)
        {
            items.Add(new MenuFlyoutSeparator());
            items.Add(DangerItem(Lang.T("Künstler löschen"), () => DeleteArtist(item.Name)));
        }
    }

    // „In Playlist anzeigen“: die Playlists, in denen der Titel steckt. Die gerade offene zählt nicht.
    private MenuFlyoutItemBase? ShowInPlaylist(Track track)
    {
        var open = page == "Detail" ? detail?.List?.Name : null;
        var found = lists.Where(l => l.List!.Name != open && l.List.TrackIds.Contains(track.Id)).ToArray();
        if (found.Length == 0) return null;
        var sub = new MenuFlyoutSubItem { Text = Lang.T("In Playlist anzeigen"), Icon = new FontIcon { Glyph = "\uE90B" } };
        foreach (var item in found) sub.Items.Add(Entry(item.Name, null, () => Reveal(item, track.Id)));
        return sub;
    }

    // Öffnet die Playlist, rollt zum Titel und hebt ihn kurz hervor.
    private void Reveal(Shelf list, string trackId)
    {
        Go("Detail", list, true);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
        {
            if (visible.FirstOrDefault(t => t.Id == trackId) is not { } target) return;
            Songs.UpdateLayout();
            Songs.ScrollIntoView(target, ScrollIntoViewAlignment.Leading);
            await Task.Delay(120);
            if (detail?.List?.Name != list.List!.Name || Songs.ContainerFromItem(target) is not ListViewItem row) return;
            var idle = row.Background;
            row.Background = Ink(255, 255, 255, 46);
            await Task.Delay(1800);
            row.Background = idle;
        });
    }

    // Titel aus der Mediathek auswählen, die noch nicht in der Playlist sind.
    private async Task AddSongs(Playlist list)
    {
        var api = server;
        var have = list.TrackIds.ToHashSet();
        var pool = library.Where(t => t.InLibrary && !have.Contains(t.Id)).OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new ListEntry(t.Id, t.ToString())).ToArray();
        if (pool.Length == 0) { Message(Notice, Lang.T("Alle Titel der Mediathek sind schon in dieser Playlist.")); return; }

        var chosen = new HashSet<string>();
        var box = new TextBox { PlaceholderText = Lang.T("Mediathek durchsuchen") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, Lang.T("Titel suchen"));
        var view = new ListView { ItemsSource = pool, SelectionMode = ListViewSelectionMode.Multiple, Width = 460, Height = 360 };
        var count = new TextBlock { Text = Lang.T("Nichts ausgewählt"), Foreground = (Brush)Application.Current.Resources["Muted"] };
        var filtering = false;
        view.SelectionChanged += (_, e) =>
        {
            if (filtering) return;
            foreach (var entry in e.RemovedItems.OfType<ListEntry>()) chosen.Remove(entry.Id);
            foreach (var entry in e.AddedItems.OfType<ListEntry>()) chosen.Add(entry.Id);
            count.Text = chosen.Count == 0 ? Lang.T("Nichts ausgewählt") : chosen.Count + Lang.T(" ausgewählt");
        };
        // Die Auswahl bleibt erhalten, auch wenn die Suche Titel ausblendet.
        box.TextChanged += (_, _) =>
        {
            filtering = true;
            var shown = pool.Where(x => x.Label.Contains(box.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
            view.ItemsSource = shown;
            foreach (var entry in shown.Where(x => chosen.Contains(x.Id))) view.SelectedItems.Add(entry);
            filtering = false;
        };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(box);
        panel.Children.Add(view);
        panel.Children.Add(count);
        if (!await ShowDialog(Lang.T("Titel hinzufügen · ") + list.Title, panel, Lang.T("Hinzufügen")) || chosen.Count == 0 || api != server) return;

        var ids = pool.Where(x => chosen.Contains(x.Id)).Select(x => x.Id).ToArray();
        if (api != null)
            await api.Add(list, ids, lifetime.Token);
        else playlists = playlists.Select(p => p.Name == list.Name ? p with { TrackIds = [.. p.TrackIds, .. ids] } : p).ToArray();
        await PlaylistsChanged(ids.Length == 1 ? Lang.T("1 Titel hinzugefügt") : ids.Length + Lang.T(" Titel hinzugefügt"));
    }
}
