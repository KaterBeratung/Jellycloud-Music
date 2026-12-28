using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Unten in den Einstellungen: Info mit Version, Datenschutz, Lizenzen und Impressum. Alles geht auch ohne Server.
public sealed partial class MainWindow
{
    private const string PrivacyPage = "https://jellycloud.de/datenschutz/music/";

    // Die Liste schreibt Tools/Licenses.ps1 zusammen mit den Texten.
    private sealed record Component(string Name, string Version, string License, string Copyright, string Note, string Link, LicenseFile[] Texts);
    private sealed record LicenseFile(string Title, string File);

    private static string AppVersion => typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
    private static string Shipped(params string[] parts) => File.ReadAllText(Path.Combine([AppContext.BaseDirectory, "Assets", .. parts]));

    private void FillAbout()
    {
        AboutArea.Children.Clear();
        var kit = new PageKit(this, AboutArea, null, lifetime.Token);
        NavRow(kit, kit.Card(), "\uE946", "Info", "Version, Datenschutz, Lizenzen, Impressum", InfoView);
    }

    // Eine Zeile, die auf eine Unterseite führt.
    private void NavRow(PageKit kit, StackPanel card, string glyph, string title, string subtitle, Func<View> page) =>
        kit.Row(card, title, subtitle, new FontIcon { Glyph = glyph, FontSize = 18, Width = 34 }, () => { Open(page()); return Task.CompletedTask; },
            new FontIcon { Glyph = "\uE76C", FontSize = 12 });

    // Lesetext bleibt schmal und steht bündig unter dem Zurück-Knopf.
    private PageKit Reading(PageKit kit)
    {
        var column = new StackPanel { Spacing = 14 };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 780 });
        grid.Children.Add(column);
        kit.Add(grid);
        return new PageKit(this, column, null, kit.Ct);
    }

    private View InfoView() => new("Settings", kit =>
    {
        var page = Reading(kit);
        page.Title("Info");
        var card = page.Card();
        var icon = new Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/Jellycloud.png")), Width = 34, Height = 34 };
        page.Row(card, "Jellycloud Music", "Version " + AppVersion, icon);
        NavRow(page, card, "\uE72E", "Datenschutz", "Was die App speichert und wohin sie sich verbindet", PrivacyView);
        NavRow(page, card, "\uE8A5", "Lizenzen", "Enthaltene Bausteine und Marken", LicensesView);

        page.Heading("Impressum");
        var imprint = page.Card();
        imprint.Padding = new Thickness(0, 6, 0, 6);
        imprint.Spacing = 10;
        imprint.Children.Add(new TextBlock { Text = "Angaben nach § 5 DDG", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        imprint.Children.Add(Prose("Alexander Schulze\nAm Tyrol 3\n58675 Hemer"));
        imprint.Children.Add(Prose("E-Mail: info@jellycloud.de"));
        return Task.CompletedTask;
    }, NeedsServer: false);

    private View PrivacyView() => new("Settings", kit =>
    {
        var page = Reading(kit);
        page.Title("Datenschutz");
        page.Actions(page.Button("Im Browser öffnen", () => OpenWeb(PrivacyPage), "\uE8A7"));
        Article(page, Shipped("Datenschutz.md"));
        return Task.CompletedTask;
    }, NeedsServer: false);

    private View LicensesView() => new("Settings", kit =>
    {
        var page = Reading(kit);
        page.Title("Lizenzen");
        page.Add(Prose("Jellycloud Music ist eine unabhängige App für Downtify und nicht Teil dieses Projekts."));
        page.Add(Prose("Downtify läuft auf deinem Server, ist nicht in der App enthalten und steht unter der GNU Affero General Public License 3.0:\nhttps://github.com/henriquesebastiao/downtify"));

        page.Heading("In der App enthalten");
        var card = page.Card();
        var components = JsonSerializer.Deserialize<Component[]>(Shipped("Licenses", "components.json"),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        foreach (var part in components)
            NavRow(page, card, "\uE8A5", part.Name, $"Version {part.Version} · {part.License}\n{part.Copyright}", () => LicenseView(part));
        page.Note("Schriften und Symbole stammen aus Windows und werden nicht mitgeliefert. Logo und Ersatzcover gehören zur App.");

        page.Heading("Marken");
        page.Add(Prose("Microsoft und Windows sind Marken der Microsoft-Unternehmensgruppe. Spotify, YouTube, Deezer, Discord und andere Namen gehören ihren jeweiligen Inhabern."));
        return Task.CompletedTask;
    }, NeedsServer: false);

    private View LicenseView(Component part) => new("Settings", kit =>
    {
        var page = Reading(kit);
        page.Title(part.Name, $"Version {part.Version} · {part.License}");
        page.Add(Prose(part.Copyright));
        if (part.Note.Length > 0) page.Add(Prose(part.Note));
        if (part.Link.Length > 0) page.Add(Prose(part.Link));
        foreach (var text in part.Texts)
        {
            page.Heading(text.Title);
            // Manche Hinweise sind hunderte Kilobyte lang. Ein einzelner Textblock dafür wäre zu groß, deshalb Stücke zu 30 Zeilen.
            // Ohne Virtualisierung: Eine ItemsRepeater-Liste verschätzt sich hier und zeigt nach einem Sprung eine leere Seite.
            var body = new StackPanel();
            foreach (var lines in Shipped("Licenses", text.File).Replace("\r", "").TrimEnd().Split('\n').Chunk(30))
                body.Children.Add(new TextBlock { Text = string.Join("\n", lines), FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Foreground = (Brush)Application.Current.Resources["Muted"] });
            page.Add(body);
        }
        return Task.CompletedTask;
    }, NeedsServer: false);

    // Der kleine Ausschnitt von Markdown aus Datenschutz.md: Überschriften, Aufzählungen und Absätze.
    private void Article(PageKit page, string text)
    {
        foreach (var block in text.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Trim('\n').Split('\n').Select(line => line.TrimEnd()).ToArray();
            if (lines[0].StartsWith("## ", StringComparison.Ordinal)) page.Heading(lines[0][3..]);
            else if (lines[0].StartsWith("- ", StringComparison.Ordinal))
                foreach (var line in lines)
                {
                    var row = new Grid { ColumnSpacing = 10 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.Children.Add(new TextBlock { Text = "•" });
                    var words = Prose(line[2..]);
                    Grid.SetColumn(words, 1);
                    row.Children.Add(words);
                    page.Add(row);
                }
            else page.Add(Prose(string.Join("\n", lines)));
        }
    }

    // Absatz zum Lesen und Markieren; Adressen darin lassen sich anklicken.
    private static TextBlock Prose(string text)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, LineHeight = 22 };
        // Geklammert, damit die Trennstücke, also die Adressen, an den ungeraden Stellen stehen.
        var parts = Regex.Split(text, @"(https://[^\s)]*[^\s).,:]|[\w.-]+@[\w-]+\.\w+)");
        for (var i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 0) { block.Inlines.Add(new Run { Text = parts[i] }); continue; }
            var link = new Hyperlink
            {
                NavigateUri = new Uri(parts[i].Contains('@') ? "mailto:" + parts[i] : parts[i]),
                Foreground = (Brush)Application.Current.Resources["Accent"]
            };
            link.Inlines.Add(new Run { Text = parts[i] });
            block.Inlines.Add(link);
        }
        return block;
    }

    private async Task OpenWeb(string address)
    {
        if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(address)))
            Message(Notice, "Der Browser konnte nicht geöffnet werden.");
    }
}
