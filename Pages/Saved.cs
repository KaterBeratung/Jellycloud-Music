using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Playlists und Alben von Spotify, YouTube Music und Deezer: die feste Auswahl und was man selbst gemerkt hat.
public sealed partial class MainWindow
{
    private static readonly string SavedFile = Path.Combine(SessionStore.Folder, "saved-links.json");
    private SavedShelf? saved;
    private Downtify? savedFor;
    private event Action? SavedChanged;

    private SavedShelf? Bookmarks
    {
        get
        {
            if (server is not { Current: { } now, LibraryOnly: false } api || offlineMode) return null;
            if (saved != null && savedFor == api) return saved;
            // Auf die Platte nur zu einer gemerkten Anmeldung, wie der Stand der Mediathek.
            var keep = remembered is { } kept && kept.ServerId == now.ServerId && kept.User == now.User;
            savedFor = api;
            return saved = new(api, new SavedDevice(keep ? SavedFile : null, now.ServerId, now.User));
        }
    }

    // Beim Öffnen neu laden: Gemerkt wird auch in der Weboberfläche und am iPhone.
    private Task RefreshSaved(CancellationToken ct) => ChangeSaved(shelf => shelf.Refresh(ct));

    private async Task ChangeSaved(Func<SavedShelf, Task> change)
    {
        if (Bookmarks is not { } shelf || server is not { } api) return;
        var before = shelf.Links;
        var signedIn = api.SignedIn;
        await change(shelf);
        // Eine abgelaufene Web-Sitzung hat der Aufruf dabei vergessen.
        if (signedIn && !api.SignedIn) KeepSession();
        if (shelf == saved && !before.SequenceEqual(shelf.Links)) SavedChanged?.Invoke();
    }

    // Ein Stück Seite, das sich neu füllt, sobald sich „Gemerkt“ ändert. Leer nimmt es keinen Platz ein.
    private StackPanel Live(Action<PageKit> fill)
    {
        var panel = new StackPanel { Spacing = 14 };
        SavedLink[]? shown = null;
        void Fill()
        {
            var links = Bookmarks?.Links ?? [];
            if (shown?.SequenceEqual(links) == true) return;
            shown = links;
            panel.Children.Clear();
            fill(new PageKit(this, panel, server, view.Token));
            panel.Visibility = V(panel.Children.Count > 0);
        }
        WhileShown(panel, Fill);
        Fill();
        return panel;
    }

    // Solange das Element zu sehen ist, folgt es Änderungen an „Gemerkt“; beim Zurückkommen holt es sie nach.
    private void WhileShown(FrameworkElement element, Action update)
    {
        element.Loaded += (_, _) => { SavedChanged -= update; SavedChanged += update; update(); };
        element.Unloaded += (_, _) => { if (!element.IsLoaded) SavedChanged -= update; };
    }

    // ---------- Kacheln ----------

    private Tile SavedTile(SavedLink link) => new(link.Name.Length > 0 ? link.Name : Lang.T("Ohne Namen"), OnlineLinks.Service(link.Url), link.Cover,
        () => { Open(LinkView(link.Url)); return Task.CompletedTask; }, () => PlayLink(link.Url, link.Name),
        Context:
        [
            (Lang.T("Abspielen"), "\uE768", () => PlayLink(link.Url, link.Name)),
            (Icons.ServerText, Icons.ToServer, () => DownloadLink(link.Url, link.Name)),
            (Lang.T("Entfernen"), "\uE74D", () => ChangeSaved(shelf => shelf.Remove(link.Url, lifetime.Token)))
        ]);

    private Tile PickedTile(PickedList list) => new(list.Name, list.Service, null,
        () => { Open(LinkView(list.Url)); return Task.CompletedTask; }, () => PlayLink(list.Url, list.Name),
        Drawn: list,
        Context:
        [
            (Lang.T("Abspielen"), "\uE768", () => PlayLink(list.Url, list.Name)),
            (Icons.ServerText, Icons.ToServer, () => DownloadLink(list.Url, list.Name))
        ]);

    // Wie „Alles laden“ auf der Seite der Liste.
    private async Task DownloadLink(string url, string name)
    {
        if (server is not { } api) return;
        Message(Notice, Lang.T("Wird geladen …"));
        var data = await api.Get("api/url/resolve?url=" + Downtify.Q(url), lifetime.Token);
        if (api != server) return;
        var rows = Listed(url, Entries(data.Items("tracks")));
        Message(Notice, rows.Length == 0 ? Lang.T("Unter diesem Link wurden keine Titel gefunden.") : "");
        var (title, cover) = (data.Str("name", name), data.Str("cover_url"));
        if (data.Str("kind") == "album") await Download(rows, title, asAlbum: true);
        else await Download(rows, title, title, cover.Length > 0 ? cover : null, url);
    }

    // ---------- Reihen ----------

    // Die Reihe „Gemerkt“, in der Suche nur mit den passenden. Was nicht auf den ersten Blick passt, steht auf einer eigenen Seite.
    private void SavedRail(PageKit kit, string query)
    {
        var links = Bookmarks?.Links.Where(l => OnlineLinks.Matches(query, l.Name, OnlineLinks.Service(l.Url))).ToArray() ?? [];
        UIElement[] actions = links.Length <= 8 ? [] :
            [kit.Button(Lang.F("Alle {0} anzeigen", links.Length), () => { Open(SavedView()); return Task.CompletedTask; })];
        kit.Rail(Lang.T("Gemerkt"), links.Select(SavedTile), actions);
    }

    private View SavedView() => new("Discover", async kit =>
    {
        kit.Title(Lang.T("Gemerkt"), Lang.T("Playlists und Alben von Spotify, YouTube Music und Deezer"));
        await RefreshSaved(kit.Ct);
        kit.Add(Live(part =>
        {
            if (Bookmarks is { Links.Length: > 0 } shelf) part.Wall(shelf.Links.Select(SavedTile));
            else part.Note(Lang.T("Noch nichts gemerkt."));
        }));
    });

    // Treffer der festen Auswahl; schon Gemerktes steht bereits oben.
    private PickedList[] PickedFor(string query) => OnlineLinks.AllPicked
        .Where(l => OnlineLinks.Matches(query, l.Name, l.Headline.Replace('\n', ' '), l.Service) && Bookmarks?.Has(l.Url) != true).ToArray();

    // „Merken“ und „Gemerkt“ im Kopf einer Playlist oder eines Albums.
    private Button SaveButton(PageKit kit, SavedLink link)
    {
        Button? button = null;
        void Show()
        {
            var kept = Bookmarks?.Has(link.Url) == true;
            var content = (StackPanel)button!.Content;
            content.Children[0] = Icons.Make(kept ? Icons.Bookmarked : Icons.Bookmark, 14);
            ((TextBlock)content.Children[1]).Text = kept ? Lang.T("Gemerkt") : Lang.T("Merken");
            Label(button, kept ? Lang.T("Gemerkt") : Lang.T("Merken"));
            ToolTipService.SetToolTip(button, kept ? Lang.T("Aus „Gemerkt“ entfernen") : Lang.T("Unter „Entdecken“ und in der Suche merken"));
        }
        button = kit.Button(Lang.T("Merken"), () => ChangeSaved(shelf => shelf.Has(link.Url)
            ? shelf.Remove(link.Url, lifetime.Token) : shelf.Add(link, lifetime.Token)), Icons.Bookmark);
        WhileShown(button, Show);
        Show();
        return button;
    }
}
