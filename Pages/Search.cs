using JellycloudMusic.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Eine Suche für beides: oben die Treffer der Mediathek, darunter die aus dem Katalog.
public sealed partial class MainWindow
{
    // So viele Titel, Künstler und Alben der Mediathek stehen über dem Katalog.
    private const int SongsShown = 5, ArtistsShown = 3, AlbumsShown = 4;
    // Nach dieser Pause beim Tippen sucht der Katalog mit.
    private static readonly TimeSpan CatalogPause = TimeSpan.FromMilliseconds(800);

    private StackPanel? searchFooter;
    private readonly Border catalogHost = new();
    private PillButton? moreSongs, openLink;
    private DispatcherQueueTimer? catalogTimer;
    private (Downtify? Api, string Query) catalogFor;
    private CancellationTokenSource? catalogRequest;
    private string searchShown = "", awaited = "";
    private bool searchAll;

    private bool CatalogAllowed => server is { LibraryOnly: false };

    private static bool IsLink(string query) => query.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || query.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private (Shelf[] People, Shelf[] Records) LibraryShelves(string query) => (
        artists.Where(a => a.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray(),
        albums.Where(a => a.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || a.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray());

    private static TextBlock SearchTitle(string text) => new()
    {
        Text = text, FontSize = 25, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
    };

    // ---------- Seite ----------

    // Die Titel unter dem Kopf: mit Suchbegriff erst nur die ersten.
    private Track[] SearchRows(string query) =>
        page == "Search" && query.Length > 0 && !searchAll ? visible.Take(SongsShown).ToArray() : visible;

    // Unter den Titeln der Mediathek: die übrigen aufklappen, darunter der Katalog.
    private void ArrangeSearch()
    {
        var query = Search.Text.Trim();
        if (page != "Search" || query.Length == 0)
        {
            Songs.Footer = null;
            catalogTimer?.Stop();
            return;
        }
        Songs.Footer = SearchFooter();
        moreSongs!.Content = Lang.F("Alle {0} Titel anzeigen", visible.Length);
        moreSongs.Visibility = V(!searchAll && visible.Length > SongsShown);
        openLink!.Visibility = V(CatalogAllowed && IsLink(query));
        var shown = CatalogAllowed && catalogFor == (server, query);
        catalogHost.Visibility = V(shown);
        if (shown || !CatalogAllowed || query.Length < 2 || IsLink(query)) { catalogTimer?.Stop(); return; }
        if (catalogTimer == null)
        {
            catalogTimer = DispatcherQueue.CreateTimer();
            catalogTimer.Interval = CatalogPause;
            catalogTimer.IsRepeating = false;
            catalogTimer.Tick += (_, _) => { if (page == "Search") LoadCatalog(Search.Text.Trim()); };
        }
        // Nur Tippen beginnt die Pause neu, nicht jedes Auffrischen der Seite.
        if (catalogTimer.IsRunning && awaited == query) return;
        awaited = query;
        catalogTimer.Stop();
        catalogTimer.Start();
    }

    private StackPanel SearchFooter()
    {
        if (searchFooter != null) return searchFooter;
        PillButton Pill(string label, Action run)
        {
            var button = new PillButton
            {
                Content = label, Style = (Style)Application.Current.Resources["Pill"], HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(20, 0, 20, 0), MinHeight = 38, Height = 38
            };
            button.Click += (_, _) => run();
            return button;
        }
        moreSongs = Pill("", () =>
        {
            searchAll = true;
            Songs.ItemsSource = visible;
            SelectRunning();
            moreSongs!.Visibility = Visibility.Collapsed;
        });
        openLink = Pill(Lang.T("Link öffnen"), SearchNow);
        searchFooter = new StackPanel { Spacing = 18, Margin = new Thickness(12, 4, 12, 24) };
        searchFooter.Children.Add(moreSongs);
        searchFooter.Children.Add(openLink);
        searchFooter.Children.Add(catalogHost);
        return searchFooter;
    }

    // Bei Enter: sofort, und ein Link öffnet sich.
    private void SearchNow()
    {
        var query = Search.Text.Trim();
        if (!CatalogAllowed || query.Length == 0) return;
        if (IsLink(query)) Open(LinkView(query));
        else LoadCatalog(query);
    }

    // Von anderen Seiten aus: die Suche mit diesem Begriff, ohne Pause.
    private void ShowSearch(string query)
    {
        Go("Search", remember: true, query: query);
        NoteSearch(query);
        LoadCatalog(query);
    }

    private void ResetSearch()
    {
        catalogTimer?.Stop();
        catalogRequest?.Cancel();
        catalogFor = default;
        catalogHost.Child = null;
        searchShown = awaited = "";
        searchAll = false;
        Songs.Footer = null;
    }

    // ---------- Katalog ----------

    private async void LoadCatalog(string query)
    {
        catalogTimer?.Stop();
        if (server is not { LibraryOnly: false } api || query.Length == 0 || IsLink(query)) return;
        catalogHost.Visibility = Visibility.Visible;
        if (catalogFor == (api, query)) return;
        catalogRequest?.Cancel();
        catalogRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct = catalogRequest.Token;
        catalogFor = (api, query);
        var panel = new StackPanel { Spacing = 18 };
        var wait = new ProgressRing { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left };
        var whole = new StackPanel { Spacing = 18 };
        whole.Children.Add(panel);
        whole.Children.Add(wait);
        catalogHost.Child = whole;
        var kit = new PageKit(this, panel, api, ct);
        panel.Children.Add(SearchTitle(Lang.T("Treffer außerhalb deiner Mediathek")));
        try
        {
            // Passt schon etwas aus der Mediathek, ist wohl das gemeint: Dann genügt vom Katalog der erste Treffer.
            var ahead = PlayQueue.Filter(library, query).Any() ? 1 : Prefetch.PerSearch;
            void Again() => ShowSearch(query);
            var playlists = FindPlaylists(query, ct);
            var finder = await Optional(api.Get($"api/finder/search?query={Downtify.Q(query)}&limit=25", ct), ct);
            var songs = await FindOnServer(Entries(finder.Items("songs")), ct);
            ct.ThrowIfCancellationRequested();
            kit.Rail(Lang.T("Künstler"), finder.Items("artists").Select(ArtistTile));
            if (songs.Length > 0)
            {
                kit.Heading("Songs");
                OnlineSongs(kit, songs.Take(10).ToArray(), Lang.F("Suche „{0}“", query), Again, ahead: ahead);
            }
            kit.Rail(Lang.T("Alben, Singles und EPs"), finder.Items("albums").Select(AlbumTile));
            var found = await playlists;
            ct.ThrowIfCancellationRequested();
            panel.Children.Add(Live(part => part.Rail(Lang.T("Spotify und YouTube Music"), PickedFor(query).Select(PickedTile))));
            kit.Rail(Lang.T("Playlists bei Deezer"), found.Select(DeezerTile));
            var video = await FindOnServer(await api.SearchCatalog(query, ct), ct);
            ct.ThrowIfCancellationRequested();
            if (video.Length > 0)
            {
                kit.Heading(Lang.T("Auf YouTube Music"));
                OnlineSongs(kit, video.Take(12).ToArray(), Lang.F("Suche „{0}“", query), Again, ahead: songs.Length > 0 ? 0 : ahead);
            }
            if (songs.Length == 0 && video.Length == 0 && found.Length == 0 && PickedFor(query).Length == 0) kit.Note(Lang.T("Im Katalog wurde nichts gefunden."));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested || api != server || closed) return;
            // Beim nächsten Enter oder Tippen noch einmal.
            catalogFor = default;
            if (ex is System.Net.Http.HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized }
                or ApiException { Status: System.Net.HttpStatusCode.Unauthorized }) HandleError(ex);
            else kit.Note(Lang.T("Der Katalog ist gerade nicht erreichbar."), true);
        }
        finally { wait.Visibility = Visibility.Collapsed; }
    }
}
