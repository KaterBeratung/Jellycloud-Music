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
        if (glyph != null) item.Icon = new FontIcon { Glyph = glyph };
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

    private bool Zippable(Shelf item) => server != null && item.Podcast == null && item.Tracks.Length > 0
        && item.Tracks.All(t => t.InLibrary && t.LocalPath == null);

    private void ExtendMenu(Shelf item, IList<MenuFlyoutItemBase> items)
    {
        var list = item.List;
        if (list != null)
        {
            items.Add(new MenuFlyoutSeparator());
            if (list.Writable) items.Add(MenuItem("Titel hinzufügen", () => AddSongs(list), "\uE710"));
            var own = list is { Mine: true, Liked: false };
            if (own) items.Add(MenuItem("Umbenennen", () => RenameList(list), "\uE70F"));
            if (own && list.Manual && server != null) items.Add(MenuItem("Teilen …", () => ShareList(list), "\uE72D"));
            if (server != null && !list.Mine && !list.Liked)
                items.Add(MenuItem(list.Followed ? "Nicht mehr folgen" : "Folgen", () => FollowList(list), list.Followed ? "\uE73E" : "\uE8FA"));
            if (Zippable(item)) items.Add(MenuItem("Als ZIP herunterladen", () => SaveArchive(item), "\uE896"));

            // Seltener Gebrauchtes steckt eine Ebene tiefer, damit das Menü kurz bleibt.
            var edit = new MenuFlyoutSubItem { Text = "Bearbeiten", Icon = new FontIcon { Glyph = "\uE713" } };
            if (own && list.Manual)
            {
                edit.Items.Add(MenuItem("Reihenfolge ändern", () => ReorderList(list), "\uE8CB"));
                if (server != null)
                {
                    edit.Items.Add(MenuItem("Cover hochladen", () => ChangeCover(list), "\uE898"));
                    edit.Items.Add(MenuItem("Cover entfernen", () => RemoveCover(list), "\uE894"));
                }
            }
            else if (own && server != null) edit.Items.Add(MenuItem("In eigene Playlist umwandeln", () => DetachList(list), "\uE71B"));
            if (server != null && !list.Liked) edit.Items.Add(MenuItem("Kopie erstellen", () => CopyList(list), "\uE8C8"));
            if (edit.Items.Count > 0) items.Add(edit);
        }
        else if (item.Podcast is { } show)
            items.Add(MenuItem("Podcast verwalten", () => { Open(PodcastView(show.Id)); return Task.CompletedTask; }, "\uE713"));
        else if (server is { LibraryOnly: false })
        {
            if (item.Portrait)
            {
                items.Add(MenuItem("Online ansehen", () => { Open(ArtistView(null, item.Name)); return Task.CompletedTask; }, "\uE774"));
                items.Add(MenuItem("Beobachten", () => WatchArtist(item.Name), "\uE7B3"));
                items.Add(MenuItem("Künstler-Radio", () => ArtistRadio(item.Name), "\uE93E"));
            }
            else items.Add(MenuItem("Fehlende Titel online finden", () => FindAlbumOnline(item), "\uE774"));
        }
        // Beschreibt die Liste selbst: Sortieren gehört auf der Detailseite ins Menü.
        if (page == "Detail" && detail == item)
        {
            var sort = new MenuFlyoutSubItem { Text = "Sortieren", Icon = new FontIcon { Glyph = "\uE8CB" } };
            FillSort(sort.Items);
            items.Add(sort);
        }
        if (list == null && Zippable(item)) items.Add(MenuItem("Als ZIP herunterladen", () => SaveArchive(item), "\uE896"));
        if (list is { Mine: true, Liked: false })
        {
            items.Add(new MenuFlyoutSeparator());
            items.Add(DangerItem("Playlist löschen", () => DeleteList(list)));
        }
    }

    // Titel aus der Mediathek auswählen, die noch nicht in der Playlist sind.
    private async Task AddSongs(Playlist list)
    {
        var api = server;
        var have = list.TrackIds.ToHashSet();
        var pool = library.Where(t => t.InLibrary && !have.Contains(t.Id)).OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new ListEntry(t.Id, t.ToString())).ToArray();
        if (pool.Length == 0) { Message(Notice, "Alle Titel der Mediathek sind schon in dieser Playlist."); return; }

        var chosen = new HashSet<string>();
        var box = new TextBox { PlaceholderText = "Mediathek durchsuchen" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "Titel suchen");
        var view = new ListView { ItemsSource = pool, SelectionMode = ListViewSelectionMode.Multiple, Width = 460, Height = 360 };
        var count = new TextBlock { Text = "Nichts ausgewählt", Foreground = (Brush)Application.Current.Resources["Muted"] };
        var filtering = false;
        view.SelectionChanged += (_, e) =>
        {
            if (filtering) return;
            foreach (var entry in e.RemovedItems.OfType<ListEntry>()) chosen.Remove(entry.Id);
            foreach (var entry in e.AddedItems.OfType<ListEntry>()) chosen.Add(entry.Id);
            count.Text = chosen.Count == 0 ? "Nichts ausgewählt" : chosen.Count + " ausgewählt";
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
        if (!await ShowDialog("Titel hinzufügen · " + list.Title, panel, "Hinzufügen") || chosen.Count == 0 || api != server) return;

        var ids = pool.Where(x => chosen.Contains(x.Id)).Select(x => x.Id).ToArray();
        if (api != null)
            await api.Post("api/v1/playlists/tracks", new Dictionary<string, object> { ["name"] = list.Name, ["add"] = ids }, lifetime.Token);
        else playlists = playlists.Select(p => p.Name == list.Name ? p with { TrackIds = [.. p.TrackIds, .. ids] } : p).ToArray();
        await PlaylistsChanged(ids.Length == 1 ? "1 Titel hinzugefügt" : ids.Length + " Titel hinzugefügt");
    }
}
