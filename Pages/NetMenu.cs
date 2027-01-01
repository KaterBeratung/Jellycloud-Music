using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Karten von Listen aus dem Netz: was ihr Play-Knopf und ihr Rechtsklick-Menü tun, wie auf dem iPhone.
// Die Titel werden erst geholt, wenn man etwas davon wählt.
public sealed partial class MainWindow
{
    // Download: wie der Laden-Knopf auf der Seite der Liste. Link: ihre öffentliche Adresse; ohne sie wird die
    // Titelliste geteilt. Remove: nur, was sich entfernen lässt.
    private sealed record NetList(string Name, Func<Downtify, Task<CatalogEntry[]>> Rows, Func<Task> Download, Func<View> Page,
        string? Link = null, (string Label, Func<Task> Run)? Remove = null, string? Loading = null)
    {
        // Bei Alben der Künstler.
        public string By { get; init; } = "";
    }

    // Eine Playlist oder ein Album unter ihrer Adresse.
    private NetList LinkList(string url, string name) => new(name,
        async api => Listed(url, Entries((await api.Get("api/url/resolve?url=" + Downtify.Q(url), lifetime.Token)).Items("tracks"))),
        () => DownloadLink(url, name), () => LinkView(url), url);

    private async Task WithRows(NetList list, Func<CatalogEntry[], Task> act)
    {
        if (server is not { } api) return;
        Message(Notice, list.Loading ?? Lang.T("Wird geladen …"));
        var rows = await FindOnServer(await list.Rows(api), lifetime.Token);
        if (api != server) return;
        Message(Notice, rows.Length == 0 ? Lang.T("Dazu wurde nichts gefunden.") : "");
        if (rows.Length > 0) await act(rows);
    }

    private Task PlayNet(NetList list, bool shuffle = false) => WithRows(list, rows =>
    {
        if (shuffle) SetShuffle(true);
        PlayEntries(rows, queue.Shuffle ? -1 : 0, list.Name, () => Open(list.Page()));
        return Task.CompletedTask;
    });

    private Task QueueNet(NetList list, bool next) => WithRows(list, rows =>
    {
        AddQueue(rows.Select(StreamTrack).ToArray(), next);
        return Task.CompletedTask;
    });

    private async Task ShareNet(NetList list)
    {
        if (list.Link is { } link) Copy(link, Lang.T("Link kopiert · ") + list.Name);
        else await WithRows(list, rows => ShareLines(list.Name, rows.Select(r => r.ToTrack()).ToArray()));
    }

    private void NetMenu(NetList list, FrameworkElement anchor)
    {
        var menu = new MenuFlyout();
        void Item(string label, string glyph, Func<Task> run) => menu.Items.Add(MenuItem(label, run, glyph));
        Item(Lang.T("Abspielen"), "\uF5B0", () => PlayNet(list));
        Item(Lang.T("Zufallswiedergabe"), "\uE8B1", () => PlayNet(list, true));
        Item(Lang.T("Als Nächstes spielen"), "\uE893", () => QueueNet(list, true));
        Item(Lang.T("Zur Warteschlange hinzufügen"), "\uE8FD", () => QueueNet(list, false));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Entry(Lang.T("Öffnen"), "\uE8A7", () => Open(list.Page())));
        if (list.By.Length > 0)
        {
            menu.Items.Add(Entry(Lang.T("Zum Künstler"), "\uE77B", () => ShowArtist(list.By, false)));
            if (LocalAlbum(list.By, list.Name) is { } local) menu.Items.Add(Entry(Lang.T("In der Mediathek öffnen"), "\uE8F1", () => Enter(local)));
        }
        Item(Icons.ServerText, Icons.ToServer, list.Download);
        Item(Lang.T("Teilen"), "\uE72D", () => ShareNet(list));
        if (list.Remove is { } remove)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            Item(remove.Label, "\uE74D", remove.Run);
        }
        menu.ShowAt(anchor);
    }

    private void Attach(NetList list, FrameworkElement card) =>
        card.ContextRequested += (_, e) => { e.Handled = true; NetMenu(list, card); };
}
