using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Vom Server löschen: ein Titel, ein Album oder die ausgewählten Titel, immer mit Rückfrage.
public sealed partial class MainWindow
{
    // ---------- Mehrfachauswahl in der Titelliste ----------

    private bool selecting, repainting, removing;
    // Die Auswahl merkt sich die Titel selbst: Sie bleibt, wenn der Filter Zeilen ausblendet oder die Liste neu kommt.
    private readonly HashSet<string> chosen = [];

    // Löschen lässt sich nur auf Downtify.
    private bool OwnServer => server is { IsSubsonic: false } && !offlineMode;

    // In „Titel“ (auch nur eines Künstlers), bei den Favoriten und auf der Albumseite.
    private bool CanSelect => OwnServer
        && (page is "Tracks" or "ArtistTracks" or "Likes" || page == "Detail" && detail is { List: null, Podcast: null, Mix: null, Portrait: false });

    private void StartSelection(Track? first = null)
    {
        if (!CanSelect) return;
        selecting = true;
        chosen.Clear();
        if (first != null) chosen.Add(first.Id);
        repainting = true;
        Songs.SelectedItem = null;
        Songs.SelectionMode = ListViewSelectionMode.Multiple;
        // Ein Klick auf die Zeile wählt sie, statt zu spielen.
        Songs.IsItemClickEnabled = false;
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
        SelectBar.Visibility = Visibility.Collapsed;
        Alert.Margin = new Thickness(20, 0, 20, 14);
        Songs.SelectionMode = ListViewSelectionMode.Single;
        Songs.IsItemClickEnabled = true;
        SelectRunning();
    }

    private void SelectDoneClick(object sender, RoutedEventArgs e) => EndSelection();

    private void RestoreSelection()
    {
        if (Songs.SelectionMode != ListViewSelectionMode.Multiple) return;
        repainting = true;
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

    private void ShowSelection()
    {
        SelectCount.Text = chosen.Count + " ausgewählt";
        SelectDelete.IsEnabled = Downtify.Deletable(Picked()).Length > 0;
        SelectAllButton.Content = AllChosen ? "Keine" : "Alle";
    }

    private bool AllChosen => visible.Length > 0 && visible.All(t => chosen.Contains(t.Id));

    // In der Reihenfolge der Liste, danach, was der Filter gerade ausblendet.
    private Track[] Picked() => visible.Concat(library).Where(t => chosen.Contains(t.Id)).DistinctBy(t => t.Id).ToArray();

    private void SelectAllClick(object sender, RoutedEventArgs e) => SelectAllRows(!AllChosen);

    private void SelectAllRows(bool all)
    {
        foreach (var track in visible)
            if (all) chosen.Add(track.Id); else chosen.Remove(track.Id);
        repainting = true;
        Songs.SelectedItems.Clear();
        repainting = false;
        RestoreSelection();
    }

    private void SelectDeleteClick(object sender, RoutedEventArgs e) => DeleteSelection();

    private void DeleteSelection()
    {
        // Ist das ganze Album ausgewählt, nennt die Rückfrage das Album.
        var album = page == "Detail" && detail is { } open && AlbumOf(open) is { } whole
            && Downtify.Deletable(whole.Tracks).All(t => chosen.Contains(t.Id)) ? whole.Name : null;
        Run(() => DeleteFromServer(Picked(), album));
    }

    // ---------- Löschen ----------

    // Das Album hinter einer Kachel oder Seite; null bei allem, was kein ganzes Album der Mediathek ist.
    private Shelf? AlbumOf(Shelf item) => item is { List: null, Podcast: null, Mix: null, Portrait: false }
        ? albums.FirstOrDefault(a => a.Name == item.Name && a.Tracks.SequenceEqual(item.Tracks)) : null;

    private static string Tracks(int count) => count == 1 ? "1 Titel" : count + " Titel";

    private static string Listed(IEnumerable<string> lines)
    {
        var all = lines.ToArray();
        const int shown = 6;
        return string.Join("\n", all.Take(shown).Select(l => "• " + l)) + (all.Length > shown ? $"\n… und {all.Length - shown} weitere" : "");
    }

    // Mit eingerichtetem Papierkorb lässt sich das Löschen rückgängig machen, sonst nicht.
    private async Task DeleteFromServer(Track[] picked, string? album = null)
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
            var what = album != null ? "Album „" + album + "“ · " + Tracks(tracks.Length)
                : tracks.Length == 1 ? tracks[0].ToString()
                : Tracks(tracks.Length) + "\n" + Listed(tracks.Select(t => t.ToString()));
            var sure = trash.Enabled
                ? await ConfirmDelete("In den Papierkorb?", what + "\n\nUnter Verwaltung › Papierkorb lässt sich das rückgängig machen.", "Verschieben")
                : await ConfirmDelete("Endgültig vom Server löschen?", what + "\n\nDas lässt sich nicht rückgängig machen."
                    + (api.Admin ? "" : " Was auch andere in ihrer Mediathek haben, wird nur aus deiner entfernt."));
            if (!sure || api != server) return;
            if (tracks.Length > 1) Message(Notice, "Wird gelöscht …");
            var result = trash.Enabled ? await api.TrashTracks(tracks, lifetime.Token) : await api.DeleteTracks(tracks, lifetime.Token);
            if (api != server || closed) return;
            var name = album != null ? "Album „" + album + "“" : result.Gone.Length == 1 ? result.Gone[0].Title : Tracks(result.Gone.Length);
            var done = result.Gone.Length == 0 ? ""
                : trash.Enabled ? "In den Papierkorb verschoben · " + name
                : result.Released == result.Gone.Length ? "Aus deiner Mediathek entfernt · " + name
                : result.Released > 0 ? $"Gelöscht · {name}, davon {result.Released} nur aus deiner Mediathek entfernt"
                : "Gelöscht · " + name;
            Message(Notice, done);
            if (result.Gone.Length > 0)
            {
                Forget(result.Gone);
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
    private void Forget(Track[] gone)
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
        var kept = trail.Where(e => !Emptied(e.Shelf)).Reverse().ToArray();
        trail.Clear();
        foreach (var entry in kept) trail.Push(entry);

        library = library.Where(t => !ids.Contains(t.Id)).ToArray();
        Reindex();
        chosen.ExceptWith(ids);
        if (chosen.Count == 0) EndSelection();
        ShowLoads();
        ShowSideGroups();
        KeepAutoplay();
        RefreshQueue();
        RememberState();
        if (open is { List: null, Podcast: null, Mix: null })
        {
            if (Emptied(open)) { Back(this, new RoutedEventArgs()); return; }
            var left = open.Tracks.Where(t => !ids.Contains(t.Id)).ToArray();
            detail = (wasAlbum ? albums.FirstOrDefault(a => a.Tracks.Any(left.Contains)) : null)
                ?? (open.Portrait ? FindArtist(open.Name) : null) ?? open with { Tracks = left };
        }
        RefreshView();
    }
}
