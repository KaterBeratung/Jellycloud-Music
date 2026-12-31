using JellycloudMusic.Core;
using Microsoft.UI.Xaml.Controls;
using System.Net;

namespace JellycloudMusic;

// Offline-Kopien: Playlists aktuell halten, Kopien wieder entfernen und auf eine nicht getaktete Verbindung warten.
public sealed partial class MainWindow
{
    private bool keepingUp, keepAgain;
    // Nach „Aktualisieren“: auch die Cover, deren Datei gleich groß geblieben ist.
    private bool renewKept;
    // Was nicht geklappt hat, kommt erst beim nächsten Start wieder dran.
    private readonly HashSet<string> keepFailed = new();
    // Downloads dieser Anmeldung; beim Abmelden brechen sie ab.
    private CancellationTokenSource storing = new();

    private void StopStoring()
    {
        storing.Cancel();
        storing = new();
    }

    private bool Waiting => settings.DownloadOnlyFree && Thrift.Metered;

    private async Task FreeNetwork(CancellationToken ct)
    {
        if (!Waiting) return;
        Message(Notice, Lang.T("Der Download wartet auf eine nicht getaktete Verbindung"));
        while (Waiting) await Task.Delay(TimeSpan.FromSeconds(2), ct);
    }

    // Der Server hat abgelehnt oder etwas Unbrauchbares geschickt; anders als ein fehlendes Netz trifft das nur diesen Titel.
    private static bool Refused(Exception ex) => ex is InvalidDataException or ApiException
        || ex is HttpRequestException { StatusCode: not null };

    private static bool Expired(Exception ex) => ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }
        or ApiException { Status: HttpStatusCode.Unauthorized };

    private IEnumerable<(string, IEnumerable<Track>)> ListTracks() => lists.Select(l => (l.List!.Name, (IEnumerable<Track>)l.Tracks));

    // Nach jedem neuen Stand der Mediathek oder der Playlists: nachholen, was in gemerkten Playlists noch fehlt.
    private async void KeepUp()
    {
        if (keepingUp) { keepAgain = true; return; }
        keepingUp = true;
        try
        {
            do keepAgain = false;
            while (await KeepRound() && keepAgain);
        }
        catch (OperationCanceledException) { }
        finally
        {
            keepingUp = false;
            // Inzwischen neu angemeldet: Der Wunsch soll nicht mit dem abgebrochenen Lauf verloren gehen.
            if (keepAgain && !closed) { keepAgain = false; DispatcherQueue.TryEnqueue(KeepUp); }
        }
    }

    private async Task<bool> KeepRound()
    {
        // Solange noch der Stand vom letzten Mal zu sehen ist, wird nichts geholt.
        if (offlineMode || behind || server is not { } api || offline is not { } cache) return false;
        var ct = storing.Token;
        var stored = 0;
        foreach (var track in cache.Missing(ListTracks(), keepFailed))
        {
            await FreeNetwork(ct);
            ct.ThrowIfCancellationRequested();
            if (api != server) return false;
            // Während des Ladens kann sich geändert haben, was gewünscht ist.
            var marks = cache.Marked();
            if (marks.Removed.Contains(track.Id) || cache.Find(track) != null
                || !lists.Any(l => marks.Lists.Contains(l.List!.Name) && l.List.TrackIds.Contains(track.Id))
                || !saving.Add(track.Id)) continue;
            try
            {
                ShowLoads();
                await cache.Save(api, track, ct);
                _ = Measure(track);
                stored++;
            }
            catch (Exception ex) when (Expired(ex)) { if (api == server) HandleError(ex); return false; }
            catch (Exception ex) when (Refused(ex)) { keepFailed.Add(track.Id); }
            // Ohne Netz oder bei voller Platte bringt der nächste Titel nichts; der nächste neue Stand versucht es wieder.
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
                || ex is OperationCanceledException && !ct.IsCancellationRequested) { return false; }
            finally { saving.Remove(track.Id); ShowLoads(); }
        }
        if (stored > 0)
        {
            ShowSideGroups();
            if (page == "Offline") Filter();
            Message(Notice, stored == 1 ? Lang.T("1 neuer Titel offline gespeichert") : Lang.F("{0} neue Titel offline gespeichert", stored));
        }
        return await RenewKeptCovers(api, cache, ct);
    }

    // Die Kopien bekommen ein geändertes Cover nach; der Ton bleibt, wie er ist. Ohne Meldung: Wartet die
    // Verbindung, holt es der nächste Stand der Mediathek nach.
    private async Task<bool> RenewKeptCovers(Downtify api, Offline cache, CancellationToken ct)
    {
        var all = renewKept;
        foreach (var track in cache.StaleCovers(library, all))
        {
            if (Waiting) return true;
            ct.ThrowIfCancellationRequested();
            if (api != server) return false;
            if (keepFailed.Contains("cover " + track.Id)) continue;
            try { await cache.SaveCover(api, track, ct); }
            catch (Exception ex) when (Expired(ex)) { if (api == server) HandleError(ex); return false; }
            catch (Exception ex) when (Refused(ex)) { keepFailed.Add("cover " + track.Id); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
                || ex is OperationCanceledException && !ct.IsCancellationRequested) { return false; }
        }
        if (all) renewKept = false;
        return true;
    }

    private void KeepList(Shelf item)
    {
        if (offline is not { } cache || item.List is not { } list) return;
        var ids = item.Tracks.Select(t => t.Id).ToArray();
        cache.Change(m => { m.Lists.Add(list.Name); m.Removed.ExceptWith(ids); });
        // Ausdrücklich verlangt: auch das noch einmal versuchen, was vorhin nicht ging.
        keepFailed.ExceptWith(ids);
        Message(Notice, Lang.T("Wird offline aktuell gehalten · ") + item.Name);
        KeepUp();
    }

    // Im Menü von Playlists, Alben und Künstlern.
    private void OfflineEntries(Shelf item, IList<MenuFlyoutItemBase> items)
    {
        if (server == null || offline is not { } cache || item.Podcast != null || item.Mix != null) return;
        var any = cache.Kept(item.Tracks).Length > 0;
        var marked = item.List is { } list && cache.Marked().Lists.Contains(list.Name);
        if (item.List is { } named && (marked || any))
        {
            var keep = new ToggleMenuFlyoutItem { Text = Lang.T("Offline aktuell halten"), IsChecked = marked };
            keep.Click += (_, _) =>
            {
                if (keep.IsChecked) KeepList(item);
                else cache.Change(m => m.Lists.Remove(named.Name));
            };
            items.Add(keep);
        }
        if (any || marked) items.Add(MenuItem(Lang.T("Lokale Kopien entfernen"), () => RemoveCopies(item), "\uE74D"));
    }

    private async Task RemoveCopies(Shelf item)
    {
        if (offline is not { } cache || server is not { } api) return;
        var list = item.List?.Name;
        // Was eine andere gemerkte Playlist braucht, bleibt, sonst käme es gleich wieder.
        var marks = cache.Marked();
        var needed = list == null ? [] : lists.Where(l => l.List!.Name != list && marks.Lists.Contains(l.List.Name))
            .SelectMany(l => l.List!.TrackIds).ToHashSet();
        var gone = cache.Kept(item.Tracks).DistinctBy(t => t.Id).Where(t => !needed.Contains(t.Id)).ToArray();
        if (gone.Length > 0 && (!await Confirm(gone.Length == 1 ? Lang.T("1 lokale Kopie entfernen?") : Lang.F("{0} lokale Kopien entfernen?", gone.Length),
                item.Name + Lang.T(" bleibt auf dem Server verfügbar."), Lang.T("Entfernen")) || api != server)) return;
        // Bei einer Playlist geht nur ihre Markierung. Bei Album und Künstler werden die Titel nicht wieder nachgeladen.
        cache.Change(m =>
        {
            if (list != null) m.Lists.Remove(list);
            else m.Removed.UnionWith(gone.Select(t => t.Id));
        });
        try { foreach (var track in gone) cache.Remove(track); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Message(Notice, Lang.T("Nicht alle Kopien konnten entfernt werden. Läuft gerade eine davon?")); return; }
        finally { ShowLoads(); ShowSideGroups(); if (page == "Offline") Filter(); }
        Message(Notice, Lang.T("Lokale Kopien entfernt · ") + item.Name);
    }
}
