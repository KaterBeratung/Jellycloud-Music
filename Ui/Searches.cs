using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Suchverlauf: die letzten Begriffe je Server und Benutzer, bei leerem Suchfeld. Er bleibt wie „Zuletzt gehört“
// auch nach dem Abmelden.
public sealed partial class MainWindow
{
    private List<string> searches = [];
    private string? searchesFile;
    private bool leaveSearch;

    private static string SearchesFile(string serverId, string user) => Memory.File(SessionStore.Folder, "Searches", serverId, user);

    private List<string> Recalled()
    {
        var file = ListeningAccount is { } account ? SearchesFile(account.Server, account.User) : null;
        if (file == searchesFile) return searches;
        searchesFile = file;
        return searches = file != null ? Memory.Load<string>(file) : [];
    }

    private void SaveSearches()
    {
        if (searchesFile != null) Memory.Save(searchesFile, searches);
        headerKey = "";
    }

    // Beim Absenden und beim Öffnen eines Treffers, nicht bei jedem Buchstaben.
    private void NoteSearch(string? query = null)
    {
        var list = Recalled();
        if (searchesFile != null && Searches.Add(list, query ?? Search.Text)) SaveSearches();
    }

    // Beim Abmelden geht nur, was im Speicher steht; die Datei bleibt für dasselbe Konto.
    private void ForgetSearches()
    {
        searches = [];
        searchesFile = null;
    }

    // Nach dem Antippen eines Eintrags geht der Fokus zum ersten Treffer, nicht zurück ins Suchfeld. Die Liste
    // selbst nimmt keinen Fokus an, nur ihre Zeilen.
    private void LeaveSearchBox()
    {
        if (page != "Search") return;
        Songs.UpdateLayout();
        if (Songs.ContainerFromIndex(0) is Control first) first.Focus(FocusState.Programmatic);
    }

    private FrameworkElement? SearchHistory()
    {
        var list = Recalled();
        if (list.Count == 0) return null;
        var head = new Grid { ColumnSpacing = 10 };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = Lang.T("Zuletzt gesucht"), FontSize = 19, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var clear = TextLink(Lang.T("Verlauf löschen"));
        clear.Click += (_, _) =>
        {
            searches.Clear();
            SaveSearches();
            if (page == "Search") Filter();
        };
        Grid.SetColumn(clear, 1);
        head.Children.Add(clear);
        var terms = new WrapPanel { Spacing = 8 };
        foreach (var term in list)
        {
            var chip = new PillButton
            {
                Content = new TextBlock { Text = term, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis },
                Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(16, 0, 16, 0), MinHeight = 34, Height = 34
            };
            Label(chip, Lang.T("Erneut suchen: ") + term);
            chip.Click += (_, _) =>
            {
                leaveSearch = true;
                Search.Text = term;
                Search.Select(term.Length, 0);
                NoteSearch(term);
                SearchNow();
            };
            terms.Children.Add(chip);
        }
        return new StackPanel { Spacing = 10, Children = { head, terms } };
    }
}
