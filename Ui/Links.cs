using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Künstler und Alben sind überall anklickbar, egal ob sie auf dem Server liegen.
public sealed partial class MainWindow
{
    // „A, B“ sind zwei Künstler, außer die Mediathek kennt genau diesen Namen.
    private string[] Names(string credit)
    {
        if (string.IsNullOrWhiteSpace(credit)) return [];
        if (artists.Any(a => a.Name.Equals(credit, StringComparison.OrdinalIgnoreCase))) return [credit];
        return credit.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private string[] Names(CatalogEntry entry) => entry.Data.Items("artists") is { Length: > 0 } list
        ? list.Select(CatalogEntry.NameOf).Where(n => n.Length > 0).ToArray() : Names(entry.By);

    // Bei gestreamten Titeln nennt der Katalog die Künstler schon einzeln.
    private string[] Names(Track track) => track.Stream is { } entry && track.Artist == entry.By ? Names(entry) : Names(track.Artist);

    private bool Online =>server is { LibraryOnly: false };

    // library: Wer in der Mediathek steht, wird dort geöffnet. Sonst zeigt die Seite aus dem Netz mehr.
    private void ShowArtist(string name, bool library)
    {
        var local = FindArtist(name);
        if (local != null && (library || !Online)) Enter(local);
        else if (Online) Open(ArtistView(null, name));
    }

    private void ShowAlbum(string artist, string album, bool library)
    {
        var local = LocalAlbum(artist, album);
        if (local != null && (library || !Online)) Enter(local);
        else if (Online) Run(() => FindAlbumOnline(artist, album));
    }

    private Shelf? LocalAlbum(string artist, string album) => albums.FirstOrDefault(a => a.Name.Equals(album, StringComparison.OrdinalIgnoreCase)
        && (artist.Length == 0 || a.Subtitle.Contains(artist, StringComparison.OrdinalIgnoreCase) || artist.Contains(a.Subtitle, StringComparison.OrdinalIgnoreCase)));

    // Bei mehreren Namen hinter einem Link fragt ein kleines Menü, wer gemeint ist.
    private void PickArtist(string[] names, FrameworkElement at, bool library)
    {
        var menu = new MenuFlyout();
        foreach (var name in names)
        {
            var item = new MenuFlyoutItem { Text = name };
            item.Click += (_, _) => ShowArtist(name, library);
            menu.Items.Add(item);
        }
        menu.ShowAt(at);
    }

    // Unterzeile einer Listenzeile. Lange Hinweise bekommen eine eigene Zeile, damit nichts abgeschnitten wird.
    private FrameworkElement Under(string[] names, string note, bool wrap = false, bool library = false)
    {
        if (!wrap) return ByLine(names, rest: note, library: library);
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(ByLine(names, library: library));
        stack.Children.Add(new TextBlock { Text = note, FontSize = 13, Foreground = (Brush)Application.Current.Resources["Muted"], TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis });
        return stack;
    }

    // Unterzeile: jeder Künstler für sich anklickbar, dahinter wahlweise das Album und weiterer Text.
    private LinkLine ByLine(IEnumerable<string> names, string album = "", string rest = "", bool library = false, double size = 13)
    {
        var line = new LinkLine();
        var muted = (Brush)Application.Current.Resources["Muted"];
        void Text(string text, double left, double right) => line.Children.Add(new TextBlock
        { Text = text, FontSize = size, Foreground = muted, Margin = new Thickness(left, 0, right, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        void Link(string text, Action open)
        {
            var link = new LinkButton { Content = text, Style = (Style)Application.Current.Resources["Link"], FontSize = size };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link, text);
            link.Click += (_, _) => open();
            line.Children.Add(link);
        }
        var all = names.Where(n => n.Length > 0).ToArray();
        for (var i = 0; i < all.Length; i++)
        {
            var name = all[i];
            if (i > 0) Text(",", 0, 4);
            Link(name, () => ShowArtist(name, library));
        }
        if (album.Length > 0)
        {
            if (line.Children.Count > 0) Text("·", 6, 6);
            Link(album, () => ShowAlbum(all.FirstOrDefault() ?? "", album, library));
        }
        if (rest.Length > 0)
        {
            if (line.Children.Count > 0) Text("·", 6, 6);
            Text(rest, 0, 0);
        }
        return line;
    }
}
