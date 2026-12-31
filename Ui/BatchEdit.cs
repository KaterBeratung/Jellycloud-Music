using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// „Mehrere bearbeiten“: erst Titel ankreuzen, dann die Angaben ausfüllen, rückfragen, schreiben. Alles in einem
// Dialog, dessen Inhalt wechselt.
public sealed partial class MainWindow
{
    private enum TagStep { Choose, Fill, Ask, Write, Failed }

    // Angaben ändern kann nur Downtify, und nur bei Titeln der eigenen Mediathek.
    private Track[] Editable(IEnumerable<Track> source) => OwnServer
        // Eine Playlist kann einen Titel zweimal enthalten, der Server nimmt ihn nur einmal.
        ? source.Where(t => t.InLibrary && t.LocalPath == null).DistinctBy(t => t.Id).ToArray() : [];

    private MenuFlyoutItem EditManyItem(IEnumerable<Track> tracks, bool preselected = false) =>
        MenuItem(Lang.T("Mehrere bearbeiten"), () => EditMany(tracks, preselected), "\uE70F");

    // Heißt das offene Album oder der offene Künstler jetzt anders, zeigt die Seite weiter dieselben Titel.
    private void KeepShowing(Shelf? open)
    {
        // Hat das Nachladen die Seite unter ihrem Namen wiedergefunden, steht dort schon etwas Neues.
        if (open is not { List: null, Podcast: null, Mix: null } || !ReferenceEquals(detail, open)) return;
        var ids = open.Tracks.Select(t => t.Id).ToHashSet();
        var found = open.Portrait
            ? FindArtist(library.Where(t => ids.Contains(t.Id)).GroupBy(t => t.Credit).MaxBy(g => g.Count())?.Key ?? "")
            : albums.Where(a => a.Tracks.Any(t => ids.Contains(t.Id))).MaxBy(a => a.Tracks.Count(t => ids.Contains(t.Id)));
        if (found == null) return;
        detail = found;
        headerKey = "";
        RefreshView();
    }

    // preselected: Beim Album und bei markierten Titeln ist gleich alles angehakt.
    private async Task EditMany(IEnumerable<Track> source, bool preselected = false)
    {
        var tracks = Editable(source);
        if (tracks.Length == 0 || dialogOpen || server is not { } api) return;
        var chosen = preselected ? tracks.Select(t => t.Id).ToHashSet() : [];
        Track[] Selected() => tracks.Where(t => chosen.Contains(t.Id)).ToArray();
        var muted = (Brush)Application.Current.Resources["Muted"];

        // ---------- Titel ankreuzen ----------
        var filter = new TextBox { PlaceholderText = Lang.T("Titel filtern") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(filter, Lang.T("Titel filtern"));
        var all = new Button { CornerRadius = new CornerRadius(16) };
        var count = new TextBlock { Foreground = muted, VerticalAlignment = VerticalAlignment.Center };
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Multiple, Height = 340,
            ItemTemplate = (DataTemplate)Root.Resources["BatchRow"]
        };
        var tools = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        tools.Children.Add(count);
        Grid.SetColumn(all, 1);
        tools.Children.Add(all);
        var width = FormWidth;
        var choose = new StackPanel { Spacing = 10, Width = width };
        choose.Children.Add(filter);
        choose.Children.Add(tools);
        choose.Children.Add(list);

        // ---------- Angaben ausfüllen ----------
        TextBox Field(string label) => new() { Header = label };
        var fields = new (TextBox Box, string Label, Func<Track, string?> Value)[]
        {
            (Field(Lang.T("Interpret")), Lang.T("Interpret"), t => t.Artist), (Field("Album"), "Album", t => t.Album),
            (Field(Lang.T("Albumkünstler")), Lang.T("Albumkünstler"), t => t.AlbumArtist),
            (Field(Lang.T("Erschienen (Jahr oder Datum)")), Lang.T("Erschienen (Jahr oder Datum)"), t => t.ReleaseDate),
            (Field("Genre"), "Genre", t => t.Genre)
        };
        var again = new Button { Content = Lang.T("Auswahl ändern"), CornerRadius = new CornerRadius(16) };
        var form = new StackPanel { Spacing = 10, Width = width };
        foreach (var field in fields) form.Children.Add(field.Box);
        form.Children.Add(new TextBlock { Text = Lang.T("Leere Felder bleiben, wie sie sind."), Foreground = muted, FontSize = 12 });
        form.Children.Add(again);
        var formView = Scrolling(form, 460);
        Dictionary<string, string> Changes() =>
            Downtify.TagChanges(fields[0].Box.Text, fields[1].Box.Text, fields[2].Box.Text, fields[3].Box.Text, fields[4].Box.Text);

        // ---------- Schreiben ----------
        var bar = new ProgressBar { Width = width };
        var progress = new TextBlock { Foreground = muted };
        // Ohne Knöpfe rutschte der Fokus sonst hinter den Dialog.
        var writing = new StackPanel { Spacing = 10, IsTabStop = true };
        writing.Children.Add(progress);
        writing.Children.Add(bar);

        var dialog = NewDialog("", choose);
        var step = TagStep.Choose;
        var filtering = false;

        void Counted()
        {
            var shown = (Track[])list.ItemsSource;
            var every = shown.Length > 0 && shown.All(t => chosen.Contains(t.Id));
            all.Content = every ? Lang.T("Keine auswählen") : Lang.T("Alle auswählen");
            all.IsEnabled = shown.Length > 0;
            count.Text = chosen.Count == 0 ? Lang.T("Nichts ausgewählt") : chosen.Count + Lang.T(" ausgewählt");
            if (step == TagStep.Choose) dialog.IsPrimaryButtonEnabled = chosen.Count > 0;
        }

        void Found()
        {
            var word = filter.Text.Trim();
            bool Has(string text) => text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
            filtering = true;
            var shown = tracks.Where(t => word.Length == 0 || Has(t.Title) || Has(t.Artist) || Has(t.Album)).ToArray();
            list.ItemsSource = shown;
            foreach (var track in shown.Where(t => chosen.Contains(t.Id))) list.SelectedItems.Add(track);
            filtering = false;
            Counted();
        }

        void Show(TagStep next, string? problem = null)
        {
            step = next;
            var many = Tracks(chosen.Count);
            (dialog.Title, dialog.PrimaryButtonText, dialog.CloseButtonText) = next switch
            {
                TagStep.Choose => (Lang.T("Titel auswählen"), Lang.T("Weiter"), Lang.T("Abbrechen")),
                TagStep.Fill => (many, Lang.T("Ändern"), Lang.T("Abbrechen")),
                TagStep.Ask => (Lang.F("{0} ändern?", many), Lang.T("Ändern"), Lang.T("Zurück")),
                TagStep.Write => (Lang.F("{0} ändern", many), "", ""),
                _ => (Lang.T("Nicht alles geändert"), "", Lang.T("Schließen"))
            };
            dialog.Content = next switch
            {
                TagStep.Choose => choose,
                TagStep.Fill => formView,
                TagStep.Ask => new TextBlock { Text = Lang.T("Die Angaben werden in die Dateien auf dem Server geschrieben."), TextWrapping = TextWrapping.Wrap },
                TagStep.Write => writing,
                _ => new TextBlock { Text = problem, TextWrapping = TextWrapping.Wrap }
            };
            dialog.DefaultButton = next == TagStep.Failed ? ContentDialogButton.Close : ContentDialogButton.Primary;
            if (next == TagStep.Choose) Counted();
            else if (next == TagStep.Fill)
            {
                var selected = Selected();
                foreach (var (box, label, value) in fields)
                    box.PlaceholderText = Downtify.CurrentTag(selected, value) is { Length: > 0 } now ? now : label;
                dialog.IsPrimaryButtonEnabled = Changes().Count > 0;
            }
            else dialog.IsPrimaryButtonEnabled = next == TagStep.Ask;
            // Verschwindet der Knopf mit dem Fokus, springt er sonst auf „Abbrechen“ bzw. „Zurück“.
            if (next == TagStep.Ask) DispatcherQueue.TryEnqueue(() => Shape(dialog, "PrimaryButton"));
            else if (next == TagStep.Failed) DispatcherQueue.TryEnqueue(() => Shape(dialog, "CloseButton"));
        }

        async void Write()
        {
            var ids = Selected().Select(t => t.Id).ToArray();
            var changes = Changes();
            Show(TagStep.Write);
            bar.Maximum = ids.Length;
            void Done(int done) { bar.Value = done; progress.Text = done + Lang.T(" von ") + ids.Length; }
            Done(0);
            try
            {
                var result = await api.EditTracks(ids, changes, Done, lifetime.Token);
                // Erst schreiben, dann nachladen: Die Listen zeigen den neuen Stand, auch wenn nicht alles ging.
                if (result.Written > 0 && api == server)
                {
                    var open = page is "Detail" or "ArtistAlbums" or "ArtistTracks" ? detail : null;
                    await RefreshLibrary();
                    if (api == server) KeepShowing(open);
                }
                if (result.Errors.Length == 0)
                {
                    EndSelection();
                    step = TagStep.Choose;
                    dialog.Hide();
                    Message(Notice, Tracks(result.Written) + Lang.T(" geändert"));
                }
                else Show(TagStep.Failed, Lang.F("{0} geändert, nicht alle · {1}", Tracks(result.Written), result.Errors[0]));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Show(TagStep.Failed, Describe(ex)); }
        }

        filter.TextChanged += (_, _) => Found();
        list.SelectionChanged += (_, e) =>
        {
            if (filtering) return;
            foreach (var track in e.RemovedItems.OfType<Track>()) chosen.Remove(track.Id);
            foreach (var track in e.AddedItems.OfType<Track>()) chosen.Add(track.Id);
            Counted();
        };
        all.Click += (_, _) =>
        {
            var shown = (Track[])list.ItemsSource;
            if (shown.All(t => chosen.Contains(t.Id))) foreach (var track in shown) chosen.Remove(track.Id);
            else foreach (var track in shown) chosen.Add(track.Id);
            Found();
        };
        again.Click += (_, _) => Show(TagStep.Choose);
        // Erst was im Dialog steht, kann den Fokus nehmen.
        foreach (var first in new Control[] { filter, fields[0].Box })
            first.Loaded += (_, _) => DispatcherQueue.TryEnqueue(() => first.Focus(FocusState.Programmatic));
        writing.Loaded += (_, _) => DispatcherQueue.TryEnqueue(() => writing.Focus(FocusState.Programmatic));
        foreach (var field in fields)
            field.Box.TextChanged += (_, _) => { if (step == TagStep.Fill) dialog.IsPrimaryButtonEnabled = Changes().Count > 0; };

        // Die Knöpfe blättern weiter, statt den Dialog zu schließen.
        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            if (step == TagStep.Choose && chosen.Count > 0) Show(TagStep.Fill);
            else if (step == TagStep.Fill && Changes().Count > 0) Show(TagStep.Ask);
            else if (step == TagStep.Ask) Write();
        };
        dialog.CloseButtonClick += (_, args) =>
        {
            if (step != TagStep.Ask) return;
            args.Cancel = true;
            Show(TagStep.Fill);
        };
        // Während geschrieben wird, bleibt er offen.
        dialog.Closing += (_, args) => { if (step == TagStep.Write && !closed) args.Cancel = true; };

        Found();
        Show(TagStep.Choose);
        dialogOpen = true;
        try { await dialog.ShowAsync(); }
        finally { dialogOpen = false; }
    }
}
