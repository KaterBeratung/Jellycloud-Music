using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Vom Server löschen: ein Titel, ein Album, ein Künstler oder die ausgewählten Titel und Alben, immer mit Rückfrage.
public sealed partial class MainWindow
{
    // ---------- Mehrfachauswahl in der Titelliste und bei den Alben ----------

    private bool selecting, repainting, removing;
    // Die Auswahl merkt sich die Titel selbst: Sie bleibt, wenn der Filter Zeilen ausblendet oder die Liste neu kommt.
    private readonly HashSet<string> chosen = [];
    // Bei den Alben ebenso, mit dem Schlüssel des Albums.
    private readonly HashSet<string> chosenAlbums = new(StringComparer.OrdinalIgnoreCase);

    // Löschen lässt sich nur auf Downtify.
    private bool OwnServer => server is { IsSubsonic: false } && !offlineMode;

    // In „Alben“ werden ganze Alben gewählt, auch in denen eines Künstlers.
    private bool SelectsAlbums => page is "Albums" or "ArtistAlbums";

    // Außerdem in „Titel“ (auch nur eines Künstlers), bei den Favoriten und auf der Albumseite.
    private bool CanSelect => OwnServer
        && (SelectsAlbums || page is "Tracks" or "ArtistTracks" or "Likes"
            || page == "Detail" && detail is { List: null, Podcast: null, Mix: null, Portrait: false });

    private void StartSelection(Track? first = null, Shelf? album = null)
    {
        if (!CanSelect) return;
        selecting = true;
        chosen.Clear();
        chosenAlbums.Clear();
        if (first != null) chosen.Add(first.Id);
        if (album != null) chosenAlbums.Add(album.Tracks[0].Key);
        repainting = true;
        // Ein Klick auf Zeile oder Kachel wählt sie, statt zu spielen oder zu öffnen.
        if (SelectsAlbums)
        {
            Tiles.SelectionMode = ListViewSelectionMode.Multiple;
            Tiles.IsItemClickEnabled = false;
        }
        else
        {
            Songs.SelectedItem = null;
            Songs.SelectionMode = ListViewSelectionMode.Multiple;
            Songs.IsItemClickEnabled = false;
        }
        repainting = false;
        RestoreSelection();
        SelectBar.Visibility = Visibility.Visible;
        // Meldungen rücken über die Leiste, damit sie keinen Knopf verdecken.
        Alert.Margin = new Thickness(20, 0, 20, 78);
    }

    private void SelectStartClick(object sender, RoutedEventArgs e) => StartSelection();

    private void EndSelection()
    {
        if (!selecting) return;
        selecting = false;
        chosen.Clear();
        chosenAlbums.Clear();
        SelectBar.Visibility = Visibility.Collapsed;
        Alert.Margin = new Thickness(20, 0, 20, 14);
        Songs.SelectionMode = ListViewSelectionMode.Single;
        Songs.IsItemClickEnabled = true;
        Tiles.SelectionMode = ListViewSelectionMode.None;
        Tiles.IsItemClickEnabled = true;
        SelectRunning();
    }

    private void SelectDoneClick(object sender, RoutedEventArgs e) => EndSelection();

    private void RestoreSelection()
    {
        if (!selecting) return;
        repainting = true;
        if (SelectsAlbums)
        {
            foreach (var album in ShownAlbums)
                if (chosenAlbums.Contains(album.Tracks[0].Key) && !Tiles.SelectedItems.Contains(album)) Tiles.SelectedItems.Add(album);
        }
        else
            foreach (var track in Songs.Items.OfType<Track>())
                if (chosen.Contains(track.Id) && !Songs.SelectedItems.Contains(track)) Songs.SelectedItems.Add(track);
        repainting = false;
        ShowSelection();
    }

    private void SongsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!selecting || repainting) return;
        foreach (var track in e.RemovedItems.OfType<Track>()) chosen.Remove(track.Id);
        foreach (var track in e.AddedItems.OfType<Track>()) chosen.Add(track.Id);
        ShowSelection();
    }

    private void TilesSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!selecting || repainting) return;
        foreach (var album in e.RemovedItems.OfType<Shelf>()) chosenAlbums.Remove(album.Tracks[0].Key);
        foreach (var album in e.AddedItems.OfType<Shelf>()) chosenAlbums.Add(album.Tracks[0].Key);
        ShowSelection();
    }

    private void ShowSelection()
    {
        // Schmal nennt die Leiste nur, was und wie viel.
        SelectCount.Text = SelectDelete.Content is FontIcon ? (SelectsAlbums ? Albums(chosenAlbums.Count) : Tracks(chosen.Count))
            : (SelectsAlbums ? Albums(chosenAlbums.Count) : chosen.Count.ToString()) + " ausgewählt";
        SelectDelete.IsEnabled = Downtify.Deletable(Picked()).Length > 0;
        SelectAllButton.Content = AllChosen ? "Keine" : "Alle";
        // Bearbeitet werden Titel; bei Alben führt der Weg über deren Menü.
        SelectEdit.Visibility = V(!SelectsAlbums);
        SelectEdit.IsEnabled = !SelectsAlbums && Editable(Picked()).Length > 0;
    }

    private void SelectEditClick(object sender, RoutedEventArgs e) => Run(() => EditMany(Picked(), preselected: true));

    // Im schmalen Fenster stehen für Bearbeiten und Löschen nur Zeichen da, sonst fiele die Anzahl weg.
    private void SelectBarSized(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 500;
        foreach (var (button, label, glyph) in new[] { (SelectEdit, "Bearbeiten", "\uE70F"), (SelectDelete, "Löschen", "\uE74D") })
        {
            if (narrow == button.Content is FontIcon) continue;
            button.Content = narrow ? new FontIcon { Glyph = glyph, FontSize = 15 } : label;
            Label(button, label);
        }
        foreach (var button in new[] { SelectAllButton, SelectDone }) button.Padding = new Thickness(narrow ? 12 : 16, 0, narrow ? 12 : 16, 0);
        if (selecting) ShowSelection();
    }

    private Shelf[] ShownAlbums => Tiles.ItemsSource as Shelf[] ?? [];

    private bool AllChosen => SelectsAlbums
        ? ShownAlbums.Length > 0 && ShownAlbums.All(a => chosenAlbums.Contains(a.Tracks[0].Key))
        : visible.Length > 0 && visible.All(t => chosen.Contains(t.Id));

    // In der Reihenfolge der Ansicht, danach, was der Filter gerade ausblendet.
    private Shelf[] PickedAlbums() => ShownAlbums.Concat(albums).Where(a => chosenAlbums.Contains(a.Tracks[0].Key))
        .DistinctBy(a => a.Tracks[0].Key, StringComparer.OrdinalIgnoreCase).ToArray();

    private Track[] Picked() => (SelectsAlbums ? PickedAlbums().SelectMany(a => a.Tracks)
        : visible.Concat(library).Where(t => chosen.Contains(t.Id))).DistinctBy(t => t.Id).ToArray();

    private void SelectAllClick(object sender, RoutedEventArgs e) => SelectAllRows(!AllChosen);

    private void SelectAllRows(bool all)
    {
        if (SelectsAlbums)
            foreach (var album in ShownAlbums)
                if (all) chosenAlbums.Add(album.Tracks[0].Key); else chosenAlbums.Remove(album.Tracks[0].Key);
        else
            foreach (var track in visible)
                if (all) chosen.Add(track.Id); else chosen.Remove(track.Id);
        repainting = true;
        if (SelectsAlbums) Tiles.SelectedItems.Clear(); else Songs.SelectedItems.Clear();
        repainting = false;
        RestoreSelection();
    }

    private void SelectDeleteClick(object sender, RoutedEventArgs e) => DeleteSelection();

    private void DeleteSelection()
    {
        if (SelectsAlbums)
        {
            // Die Rückfrage zählt nur Alben, von denen wirklich etwas gelöscht wird.
            var picked = PickedAlbums().Where(a => Downtify.Deletable(a.Tracks).Length > 0).ToArray();
            if (picked.Length == 0) return;
            var label = picked.Length == 1 ? AlbumLabel(picked[0]) : Albums(picked.Length);
            Run(() => DeleteFromServer(picked.SelectMany(a => a.Tracks).ToArray(), label));
            return;
        }
        // Ist das ganze Album ausgewählt, nennt die Rückfrage das Album.
        var album = page == "Detail" && detail is { } open && AlbumOf(open) is { } whole
            && Downtify.Deletable(whole.Tracks).All(t => chosen.Contains(t.Id)) ? AlbumLabel(whole) : null;
        Run(() => DeleteFromServer(Picked(), album));
    }

    // Nur die eigenen Titel: Gastauftritte auf Titeln anderer und Sampler bleiben, und die Rückfrage sagt es.
    private Task DeleteArtist(string name)
    {
        var own = Music.Own(library, name);
        var ids = own.Select(t => t.Id).ToHashSet();
        var guest = FindArtist(name)?.Tracks.Any(t => !ids.Contains(t.Id)) == true;
        return DeleteFromServer(own, "Künstler „" + name + "“",
            guest ? "\n\nGastauftritte auf Titeln anderer und Sampler bleiben." : "", name);
    }

    // ---------- Löschen ----------

    // Das Album hinter einer Kachel oder Seite; null bei allem, was kein ganzes Album der Mediathek ist.
    private Shelf? AlbumOf(Shelf item) => item is { List: null, Podcast: null, Mix: null, Portrait: false }
        ? albums.FirstOrDefault(a => a.Name == item.Name && a.Tracks.SequenceEqual(item.Tracks)) : null;

    private static string Tracks(int count) => count == 1 ? "1 Titel" : count + " Titel";

    private static string Albums(int count) => count == 1 ? "1 Album" : count + " Alben";

    private static string AlbumLabel(Shelf album) => "Album „" + album.Name + "“";

    private static string Listed(IEnumerable<string> lines)
    {
        var all = lines.ToArray();
        const int shown = 6;
        return string.Join("\n", all.Take(shown).Select(l => "• " + l)) + (all.Length > shown ? $"\n… und {all.Length - shown} weitere" : "");
    }

    // Mit eingerichtetem Papierkorb lässt sich das Löschen rückgängig machen, sonst nicht.
    // label: wie die Rückfrage das Ganze nennt (Album, mehrere Alben, Künstler), note: was dazu noch zu sagen ist,
    // artist: der Künstler, der als Ganzes gelöscht wird.
    private async Task DeleteFromServer(Track[] picked, string? label = null, string note = "", string? artist = null)
    {
        var tracks = Downtify.Deletable(picked);
        if (removing || tracks.Length == 0 || server is not { } api || !OwnServer) return;
        removing = true;
        try
        {
            if (!await EnsureWeb()) return;
            var trash = await api.TrashAccess(lifetime.Token);
            if (api != server) return;
            if (trash.Enabled && !trash.Manage)
            {
                await Info("Löschen nicht möglich", "Auf diesem Server wird über den Papierkorb gelöscht. Das darf nur ein Administrator.");
                return;
            }
            var what = (label != null ? label + " · " + Tracks(tracks.Length)
                : tracks.Length == 1 ? tracks[0].ToString()
                : Tracks(tracks.Length) + "\n" + Listed(tracks.Select(t => t.ToString()))) + note;
            var sure = trash.Enabled
                ? await ConfirmOnce("trash", "In den Papierkorb?", what + "\n\nUnter Verwaltung › Papierkorb lässt sich das rückgängig machen.", "Verschieben")
                : await ConfirmDelete("Endgültig vom Server löschen?", what + "\n\nDas lässt sich nicht rückgängig machen."
                    + (api.Admin ? "" : " Was auch andere in ihrer Mediathek haben, wird nur aus deiner entfernt."));
            if (!sure || api != server) return;
            if (tracks.Length > 1) Message(Notice, "Wird gelöscht …");
            var result = trash.Enabled ? await api.TrashTracks(tracks, lifetime.Token) : await api.DeleteTracks(tracks, lifetime.Token);
            if (api != server || closed) return;
            var name = label != null && result.Failed.Length == 0 ? label : result.Gone.Length == 1 ? result.Gone[0].Title : Tracks(result.Gone.Length);
            var done = result.Gone.Length == 0 ? ""
                : trash.Enabled ? "In den Papierkorb verschoben · " + name
                : result.Released == result.Gone.Length ? "Aus deiner Mediathek entfernt · " + name
                : result.Released > 0 ? $"Gelöscht · {name}, davon {result.Released} nur aus deiner Mediathek entfernt"
                : "Gelöscht · " + name;
            Message(Notice, done);
            if (result.Gone.Length > 0)
            {
                Forget(result.Gone, artist);
                await Task.Delay(800, lifetime.Token);
                await RefreshLibrary();
                await SyncExtras();
                if (api == server) Message(Notice, done);
            }
            else if (api.Current?.Web == null) KeepSession();
            if (result.Failed.Length == 0 || api != server) return;
            // Gleiche Gründe stehen einmal da, darunter die Titel.
            var why = string.Join("\n\n", result.Failed.GroupBy(f => f.Reason)
                .Select(g => g.Key + "\n" + Listed(g.Select(f => f.Track.ToString()))));
            var head = result.Gone.Length == 0 ? "" : $"{result.Gone.Length} von {tracks.Length} Titeln sind weg, der Rest nicht:\n\n";
            await Info(result.Gone.Length == 0 ? "Nicht gelöscht" : "Nicht alles gelöscht", head + why);
        }
        finally { removing = false; }
    }

    // Was weg ist, verschwindet gleich überall: auch die Kopien auf diesem PC, der Verlauf und die Warteschlange.
    private void Forget(Track[] gone, string? artist = null)
    {
        var ids = gone.Select(t => t.Id).ToHashSet();
        foreach (var track in gone)
            try { offline?.Remove(track); }
            // Läuft die Kopie gerade, bleibt sie liegen; unter „Offline“ erscheint sie ohne den Titel nicht mehr.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        recent.RemoveAll(t => ids.Contains(t.Id));
        likes.RemoveAll(ids.Contains);
        // Der laufende Titel lässt sich nicht herausnehmen.
        for (var i = queue.Items.Count - 1; i >= 0; i--)
            if (ids.Contains(queue.Items[i].Id)) queue.Remove(i);

        bool Emptied(Shelf? shelf) => shelf is { List: null, Podcast: null, Mix: null, Tracks.Length: > 0 }
            && shelf.Tracks.All(t => ids.Contains(t.Id));
        var open = page is "Detail" or "ArtistAlbums" or "ArtistTracks" ? detail : null;
        var wasAlbum = open != null && AlbumOf(open) != null;
        var left = library.Where(t => !ids.Contains(t.Id)).ToArray();
        // Ein gelöschter Künstler hat keine Seite mehr, auch wenn er noch als Gast auf fremden Titeln steht.
        var goneArtist = artist != null && Music.Own(left, artist).Length == 0 ? artist : null;
        bool Vanished(Shelf? shelf) => Emptied(shelf)
            || shelf is { Portrait: true } && shelf.Name.Equals(goneArtist, StringComparison.OrdinalIgnoreCase);
        var kept = trail.Where(e => !Vanished(e.Shelf)).Reverse().ToArray();
        trail.Clear();
        foreach (var entry in kept) trail.Push(entry);

        library = left;
        Reindex();
        chosen.ExceptWith(ids);
        chosenAlbums.IntersectWith(albums.Select(a => a.Tracks[0].Key));
        if (chosen.Count == 0 && chosenAlbums.Count == 0) EndSelection();
        ShowLoads();
        ShowSideGroups();
        KeepAutoplay();
        RefreshQueue();
        RememberState();
        if (open is { List: null, Podcast: null, Mix: null })
        {
            if (Vanished(open))
            {
                // Zurück zur Liste; ohne Weg zurück ist das die der Künstler.
                if (trail.Count == 0 && goneArtist != null) Go("Artists");
                else Back(this, new RoutedEventArgs());
                return;
            }
            var rest = open.Tracks.Where(t => !ids.Contains(t.Id)).ToArray();
            detail = (wasAlbum ? albums.FirstOrDefault(a => a.Tracks.Any(rest.Contains)) : null)
                ?? (open.Portrait ? FindArtist(open.Name) : null) ?? open with { Tracks = rest };
        }
        RefreshView();
    }
}
