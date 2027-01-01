using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;

namespace JellycloudMusic;

// Rechtsklick und „⋯“ an Zeilen, Karten und Seiten außerhalb der Titelliste, überall mit denselben Einträgen.
public sealed partial class MainWindow
{
    // Rechtsklick, langer Druck oder Umschalt+F10; mit Maus und Finger öffnet das Menü an der Stelle.
    private static void RightClick(FrameworkElement element, Action<FrameworkElement, Point?> show) =>
        element.ContextRequested += (_, e) => { e.Handled = true; show(element, e.TryGetPosition(element, out var at) ? at : null); };

    private static void ShowMenu(MenuFlyout menu, FrameworkElement anchor, Point? at)
    {
        if (menu.Items.Count == 0) return;
        if (at is { } point) menu.ShowAt(anchor, new FlyoutShowOptions { Position = point });
        else menu.ShowAt(anchor);
    }

    // „⋯“, dessen Menü erst beim Öffnen entsteht. Am Tag erkennt eine Zeile, was sie beim Rechtsklick zeigt.
    private static Button MoreButton(Action<FrameworkElement, Point?> show, string? label = null, double size = 16)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = "\uE712", FontSize = size }, Style = (Style)Application.Current.Resources["IconButton"],
            VerticalAlignment = VerticalAlignment.Center, Tag = show
        };
        Label(button, label ?? Lang.T("Titeloptionen"));
        button.Click += (_, _) => show(button, null);
        return button.Press(1.12f, .9f);
    }

    // ---------- Titel ----------

    // Aus dem Netz: dasselbe wie in der Titelliste; was schon in der Mediathek liegt, wie dort.
    private void EntryMenu(CatalogEntry entry, FrameworkElement anchor, Point? at) =>
        ShowSongMenu(StreamTrack(entry), anchor, at: at, fromNet: true);

    // Ein Titel, von dem etwa die Statistik nur die Namen kennt. own: die Datei dazu, falls es sie gibt.
    private void NamedSongMenu(string title, string artist, Track? own, FrameworkElement anchor, Point? at)
    {
        if (own != null) { ShowSongMenu(own, anchor, at: at); return; }
        if (!Online) return;
        var menu = new MenuFlyout();
        var first = Names(artist).FirstOrDefault() ?? "";
        menu.Items.Add(Entry(Lang.T("Online suchen"), "\uE721", () => ShowSearch((first + " " + title).Trim())));
        if (first.Length > 0)
        {
            menu.Items.Add(Entry(Lang.T("Ähnliche Titel"), "\uE93E", () => Open(SimilarPage(first, title))));
            menu.Items.Add(Entry(Lang.T("Zum Künstler"), "\uE77B", () => ShowArtist(first, false)));
        }
        ShowMenu(menu, anchor, at);
    }

    // ---------- Alben ----------

    private void NamedAlbumMenu(string album, string artist, FrameworkElement anchor, Point? at)
    {
        if (LocalAlbum(artist, album) is { } local) { ShelfMenu(local, anchor, at); return; }
        if (!Online) return;
        var menu = new MenuFlyout();
        menu.Items.Add(Entry(Lang.T("Öffnen"), "\uE8A7", () => Run(() => FindAlbumOnline(artist, album))));
        var first = Names(artist).FirstOrDefault() ?? "";
        if (first.Length > 0) menu.Items.Add(Entry(Lang.T("Zum Künstler"), "\uE77B", () => ShowArtist(first, false)));
        ShowMenu(menu, anchor, at);
    }

    // „⋯“ im Kopf einer Liste aus dem Netz, mit dem, was bei Album und Playlist unter „Mehr“ steht.
    // link: ihre öffentliche Adresse; ohne sie wird die Titelliste geteilt. artist: nur bei Alben.
    private Button ListMore(CatalogEntry[] rows, string name, string? link = null, string artist = "") => MoreButton((anchor, at) =>
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Entry(Lang.T("Als Nächstes spielen"), "\uE893", () => AddQueue(rows.Select(StreamTrack).ToArray(), true)));
        menu.Items.Add(Entry(Lang.T("Zur Warteschlange hinzufügen"), "\uE8FD", () => AddQueue(rows.Select(StreamTrack).ToArray(), false)));
        menu.Items.Add(MenuItem(Lang.T("Teilen"), async () =>
        {
            if (link != null) Copy(link, Lang.T("Link kopiert · ") + name);
            else await ShareLines(name, rows.Select(r => r.ToTrack()).ToArray());
        }, "\uE72D"));
        if (artist.Length > 0)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Entry(Lang.T("Zum Künstler"), "\uE77B", () => ShowArtist(artist, false)));
            if (LocalAlbum(artist, name) is { } local) menu.Items.Add(Entry(Lang.T("In der Mediathek öffnen"), "\uE8F1", () => Enter(local)));
        }
        ShowMenu(menu, anchor, at);
    }, Lang.T("Weitere Optionen"));

    // ---------- Künstler ----------

    private void NamedArtistMenu(string name, FrameworkElement anchor, Point? at)
    {
        if (FindArtist(name) is { } local) ShelfMenu(local, anchor, at);
        else if (Online) NetArtistMenu(name, null, anchor, at);
    }

    // Die Kennung im Katalog; leer, wenn es dort niemanden dieses Namens gibt.
    private static async Task<string> ArtistId(Downtify api, string name, CancellationToken ct)
    {
        var found = await api.Get($"api/finder/search?query={Downtify.Q(name)}&limit=10", ct);
        return Music.Namesakes(found.Items("artists"), name, a => a.Str("name")).FirstOrDefault().Str("artist_id");
    }

    // Ein Künstler aus dem Netz. Abgespielt und eingereiht werden seine beliebten Titel.
    // here: auf seiner Seite selbst, wo Abspielen und Zufall schon groß danebenstehen.
    private void NetArtistMenu(string name, string? id, FrameworkElement anchor, Point? at, bool here = false)
    {
        async Task<string> Key(Downtify api) => string.IsNullOrEmpty(id) ? await ArtistId(api, name, lifetime.Token) : id;
        var list = new NetList(name, async api =>
        {
            var key = await Key(api);
            return key.Length == 0 ? []
                : Entries((await api.Get($"api/finder/artist?artist_id={Downtify.Q(key)}&lang=de", lifetime.Token)).Items("top_songs"));
        }, () => DownloadArtist(name, Key), () => ArtistView(id, name));

        var menu = new MenuFlyout();
        void Item(string label, string glyph, Func<Task> run) => menu.Items.Add(MenuItem(label, run, glyph));
        if (!here)
        {
            Item(Lang.T("Abspielen"), "\uF5B0", () => PlayNet(list));
            Item(Lang.T("Zufallswiedergabe"), "\uE8B1", () => PlayNet(list, true));
        }
        Item(Lang.T("Als Nächstes spielen"), "\uE893", () => QueueNet(list, true));
        Item(Lang.T("Zur Warteschlange hinzufügen"), "\uE8FD", () => QueueNet(list, false));
        menu.Items.Add(new MenuFlyoutSeparator());
        if (!here) menu.Items.Add(Entry(Lang.T("Öffnen"), "\uE8A7", () => Open(list.Page())));
        if (FindArtist(name) is { } local) menu.Items.Add(Entry(Lang.T("In der Mediathek öffnen"), "\uE8F1", () => Enter(local)));
        Item(Lang.T("Künstler-Radio"), "\uE93E", () => ArtistRadio(name));
        Item(Lang.T("Beobachten"), "\uE7B3", () => WatchArtist(name));
        Item(Lang.T("Alles auf den Server laden"), Icons.ToServer, list.Download);
        if (BlockEntry(name) is { } block) Item(block.Label, "\uE8F8", block.Run);
        ShowMenu(menu, anchor, at);
    }

    private async Task DownloadArtist(string name, Func<Downtify, Task<string>> key)
    {
        if (server is not { } api) return;
        var id = await key(api);
        var releases = id.Length == 0 ? [] : (await api.Get("api/finder/artist/albums?artist_id=" + Downtify.Q(id), lifetime.Token)).Items();
        var urls = releases.Select(a => a.Str("url")).Where(u => u.Length > 0).ToArray();
        if (api != server) return;
        if (urls.Length == 0) Message(Notice, Lang.T("Dazu wurde nichts gefunden."));
        else await DownloadReleases(name, urls);
    }
}
