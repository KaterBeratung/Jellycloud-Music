using JellycloudMusic.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Die Startseite zeigt nur Persönliches, in fester Reihenfolge: Für dich gemixt, Zuletzt gehört, Zuletzt hinzugefügt,
// Deine Playlists, Radios für dich, Deine Genre-Mixe, Mixe aus deinen Playlists, Aus deinen Favoriten.
public sealed partial class MainWindow
{
    private readonly Dictionary<StackPanel, object?[]> drawnParts = [];
    private StackPanel[] HomeSections => [ForYou, HomeRecent, HomeAdded, HomeLists, HomeStations, HomeBlends, HomeLiked];

    // Neu gebaut wird ein Abschnitt nur, wenn sich etwas ändert, wovon er abhängt. Bei großer Mediathek
    // kostet die ganze Seite sonst bei jedem Öffnen eine spürbare Pause.
    private void Fill(StackPanel host, object?[] state, Func<IEnumerable<UIElement>> build)
    {
        if (drawnParts.TryGetValue(host, out var last) && last.SequenceEqual(state)) return;
        drawnParts[host] = state;
        host.Children.Clear();
        foreach (var element in build()) host.Children.Add(element);
        host.Visibility = V(host.Children.Count > 0);
    }

    private void ResetHome()
    {
        drawnParts.Clear();
        foreach (var host in HomeSections.Append(HomeEmpty))
        {
            host.Children.Clear();
            host.Visibility = Visibility.Collapsed;
        }
    }

    private void DrawHome()
    {
        Backdrop.Opacity = .36;
        ShowCover(Backdrop, albums.FirstOrDefault()?.Art ?? library.FirstOrDefault());
        ShowForYou();
        Fill(HomeRecent, [index, server, .. recent.Select(t => t.Id)],
            () => CoverRow(Lang.T("Zuletzt gehört"), recent.Select(t => new Shelf(t.Title, t.Artist, [t], Song: true)), "Recent"));
        // Wie die Seite „Zuletzt hinzugefügt“: albums steht schon mit dem Neuesten vorn. Eigene Dateien haben kein
        // Datum, da gäbe es kein „zuletzt“. Verglichen werden die gezeigten Titel selbst: Ändert sich anderswo etwas,
        // bleibt die Reihe stehen, wie sie ist.
        var added = albums.FirstOrDefault()?.Tracks.Any(t => t.Added > 0) == true ? albums.Take(24).ToArray() : [];
        Fill(HomeAdded, [server, .. added.SelectMany(a => a.Tracks)], () => CoverRow(Lang.T("Zuletzt hinzugefügt"), added, "Added"));
        // lists ist schon sortiert: angeheftete vorn, dann die eigenen.
        Fill(HomeLists, [lists, server], () => CoverRow(Lang.T("Deine Playlists"), lists.Where(l => l.Tracks.Length > 0), "Lists"));
        // Was erst beim Blättern zu sehen ist, entsteht gleich danach, damit die Seite sofort steht.
        Later(ShowStations);
        Later(() => Fill(HomeBlends, [lists, server, offlineMode, Liked()], HomeBlendRows));
        Later(() => Fill(HomeLiked, [albums, server, Liked()],
            () => CoverRow(Lang.T("Aus deinen Favoriten"), Music.LikedAlbums(albums, likes, index), "Likes")));
        Later(ShowFallback);
        RefreshMixes();

        string Liked() => string.Join('\n', likes);
        void Later(Action draw) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => { if (!closed) draw(); });
    }

    private IEnumerable<UIElement> CoverRow(string title, IEnumerable<Shelf> items, string destination)
    {
        var shown = items.Take(24).ToArray();
        if (shown.Length > 0) yield return Section(title, shown, destination);
    }

    // Ohne Mediathek steht hier der Weg zur Musik; ohne alles Persönliche, etwa bei eigenen Dateien, die Alben.
    private void ShowFallback()
    {
        var nothing = HomeSections.All(part => part.Children.Count == 0);
        Fill(HomeEmpty, [nothing, library.Length == 0, albums, server], Build);

        IEnumerable<UIElement> Build()
        {
            if (library.Length == 0)
            {
                yield return new TextBlock { Text = Lang.T("Deine Mediathek ist leer."), FontSize = 22, Margin = new Thickness(0, 24, 0, 0) };
                if (server is not { LibraryOnly: false }) yield break;
                var discover = new PillButton
                {
                    Content = Lang.T("Musik entdecken und laden"), Style = (Style)Application.Current.Resources["Pill"],
                    HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(22, 0, 22, 0)
                };
                discover.Click += (_, _) => Go("View", remember: true, view: DiscoverView());
                yield return discover;
            }
            else if (nothing)
            {
                var row = albums.Length > 0 ? CoverRow(Lang.T("Deine Alben"), albums, "Albums")
                    : CoverRow(Lang.T("Deine Titel"), library.Take(24).Select(t => new Shelf(t.Title, t.Artist, [t], Song: true)), "Tracks");
                foreach (var element in row) yield return element;
            }
        }
    }
}
