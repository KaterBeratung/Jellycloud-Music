using JellycloudMusic.Core;
using Microsoft.UI.Xaml;

namespace JellycloudMusic;

// „Zuletzt gehört“: je Server und Benutzer auf diesem PC, auch über Neustarts, Updates und Abmeldungen hinweg. Nennt
// der Server selbst, was zuletzt lief, steht auf allen Geräten dieselbe Liste (Core\SharedRecent.cs).
public sealed partial class MainWindow
{
    private List<RecentSong> recentSongs = [];
    // Was nicht in der Mediathek liegt, so wie diese Sitzung es kennt: Titel aus dem Netz, Radio und eigene Dateien.
    // Gespeichert werden davon nur die gestreamten Titel.
    private readonly Dictionary<string, Track> passing = new();
    private string? recentFile;
    // Der Abgleich mit dem Server.
    private RecentSync sync = new();
    private string? syncFile;
    private Dictionary<string, (string Stamp, RecentSong[] Songs)> recentAlbums = new();
    private DateTime recentAsked;
    private bool recentBusy, recentAgain;
    // Was andere Geräte gerade hören; danach wird die Liste kurz darauf neu geholt.
    private HeardElsewhere elsewhere = new();
    private DispatcherTimer? recentSoon;

    private static string SyncFile(string serverId, string user) => Memory.File(SessionStore.Folder, "RecentSync", serverId, user);

    // Wessen Mediathek gerade offen ist; offline die des gemerkten Kontos.
    private (string Server, string User)? ListeningAccount => server?.Current is { } now ? (now.ServerId, now.User)
        : offlineMode && remembered is { } kept ? (kept.ServerId, kept.User) : null;

    private void LoadRecent()
    {
        var account = ListeningAccount;
        var file = account is { } own ? Memory.File(SessionStore.Folder, "Recent", own.Server, own.User) : null;
        if (file == recentFile) return;
        ForgetRecent();
        recentFile = file;
        if (account is not { } now || file == null) return;
        syncFile = SyncFile(now.Server, now.User);
        sync = RecentSync.Load(syncFile);
        recentSongs = Memory.Load<RecentSong>(file);
        // Nach dem Update auf diese Version nicht mit leerer Liste anfangen: Für die Mixe merkte sich die App schon,
        // was zuletzt lief. Nur solange es noch nie eine Liste gab, sonst käme eine geleerte zurück.
        if (recentSongs.Count == 0 && !Directory.Exists(Path.GetDirectoryName(file)) && Book is { } mixes)
            recentSongs = mixes.Heard.Select(h => new RecentSong(h.Id, h.Title, h.Artist, "")).ToList();
    }

    private void ForgetRecent()
    {
        recentSongs = [];
        passing.Clear();
        recent.Clear();
        recentFile = null;
        sync = new();
        syncFile = null;
        // Ein noch laufender Abruf füllt weiter den alten Vorrat.
        recentAlbums = new();
        recentAsked = default;
        elsewhere = new();
        recentSoon?.Stop();
    }

    // Läuft woanders etwas Neues, steht es gleich auch hier, ohne auf die 30 Sekunden zu warten. Ein paar Sekunden
    // später, damit der Server das Mal schon kennt.
    private void ListenedElsewhere(ServerEvent value)
    {
        var changed = value.Session is { } other ? elsewhere.Changed(other.Id, other.Track, other.Paused, other.Position)
            : value is { Stopped: true, Player: { } gone } && elsewhere.Stopped(gone);
        if (!changed) return;
        if (recentSoon == null)
        {
            recentSoon = new() { Interval = TimeSpan.FromSeconds(5) };
            recentSoon.Tick += (_, _) => { recentSoon.Stop(); SyncRecent(true); };
        }
        recentSoon.Stop();
        recentSoon.Start();
    }

    private void RememberRecent(Track t)
    {
        if (t.InLibrary && !t.Id.StartsWith("radio:", StringComparison.Ordinal) && t.Id != t.LocalPath) passing.Remove(t.Id);
        else passing[t.Id] = t;
        Listened.Add(recentSongs, t, started);
        SaveRecent();
        ShowRecent();
    }

    // Lang genug gehört und gemeldet: Ab jetzt kennt auch der Server dieses Mal.
    private void CountRecent(Track t)
    {
        var at = recentSongs.FindIndex(s => s.Id == t.Id && s.At == started);
        if (at < 0) return;
        recentSongs[at] = recentSongs[at] with { CountedAt = started };
        SaveRecent();
    }

    private void SaveRecent()
    {
        if (recentFile != null) Memory.Save(recentFile, recentSongs.Where(h => h.Streamed || !passing.ContainsKey(h.Id)).ToList());
    }

    // Die Liste im jetzigen Stand der Mediathek; was darin gerade nicht zu finden ist, bleibt gemerkt.
    private void ShowRecent()
    {
        var found = Listened.Find(recentSongs, library, out var renamed, passing);
        if (renamed) SaveRecent();
        // Gestreamte Titel nur, solange der Server Online-Inhalte erlaubt.
        var streams = CatalogAllowed ? sync.Streams ?? [] : [];
        if (sync.Songs is { } listed)
            found = Listened.Find([.. SharedRecent.Merge([.. listed, .. streams], recentSongs, Unshared, sync.Cleared)], library, out _, passing);
        else if (streams.Length > 0)
            found = Listened.Find([.. SharedRecent.Merge(streams, recentSongs, _ => true, sync.Cleared)], library, out _, passing);
        if (!CatalogAllowed) found = found.Where(t => t.Stream == null).ToArray();
        recent.Clear();
        recent.AddRange(found);
        ShowClearRecent();
    }

    // Was vom eigenen Stand neben der Liste des Servers steht, auch ohne gemeldet zu sein.
    private bool Unshared(RecentSong song) => !settings.ReportListens || song.Streamed || passing.ContainsKey(song.Id)
        || song.Id == queue.Current?.Id && song.At == started;

    // In den Einstellungen; ohne Einträge gibt es nichts zu leeren.
    private void ShowClearRecent() => ClearRecentButton.IsEnabled = recentSongs.Count > 0 || recent.Count > 0;

    // ---------- Abgleich ----------

    // Den Prüfwert behält nur, wer auch angemeldet bleibt; die Kennung genügt, um den Zugang später abzumelden.
    private void SaveSync()
    {
        if (syncFile != null && ListeningAccount is { } account)
            RecentSync.Save(syncFile, Remembered(account.Server, account.User) ? sync : sync with { Access = null });
    }

    private void TakeSync(RecentSync next)
    {
        var before = recent.Select(t => t.Id).ToArray();
        sync = next;
        SaveSync();
        ShowRecent();
        if (page is "Home" or "Recent" && !before.SequenceEqual(recent.Select(t => t.Id))) RefreshView();
    }

    // Holt die Liste des Servers; ohne besonderen Anlass höchstens alle 30 Sekunden.
    private async void SyncRecent(bool now = false)
    {
        if (!now && DateTime.UtcNow - recentAsked < TimeSpan.FromSeconds(30)) return;
        if (server is not { } api || offlineMode || syncFile is not { } file) return;
        // Läuft noch ein Abruf, etwa für das vorige Konto, folgt dieser danach.
        if (recentBusy) { recentAgain = true; return; }
        recentBusy = true;
        recentAsked = DateTime.UtcNow;
        var signedIn = api.SignedIn;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            limit.CancelAfter(TimeSpan.FromMinutes(1));
            await FetchRecent(api, file, limit.Token);
        }
        // Nicht erreichbar oder abgelehnt: Der letzte Stand bleibt.
        catch (Exception ex) when (ex is ApiException or HttpRequestException or System.Text.Json.JsonException
            or InvalidDataException or IOException or OperationCanceledException) { }
        // Nach dem Abmelden ist die Verbindung geschlossen; das ist kein Fehler.
        catch (Exception ex) { if (api == server) CrashLog.Error("Zuletzt gehört", ex); }
        finally
        {
            recentBusy = false;
            // Eine abgelaufene Web-Sitzung hat der Aufruf dabei vergessen.
            if (signedIn && !api.SignedIn && api == server) KeepSession();
            if (recentAgain) { recentAgain = false; SyncRecent(true); }
        }
    }

    private bool StillSyncing(Downtify api, string file) => api == server && file == syncFile && !closed;

    private async Task FetchRecent(Downtify api, string file, CancellationToken ct)
    {
        if (!api.IsSubsonic)
        {
            await FetchStreams(api, file, ct);
            if (!StillSyncing(api, file)) return;
            if (sync.Access == null)
            {
                // Ohne Web-Sitzung, nach einer Kopplung oder ohne Subsonic auf dem Server bleibt es beim eigenen Stand.
                var access = api.SignedIn && !sync.Refused
                    ? await api.CreateRecentAccess(MyDeviceName + " · " + Lang.T("Zuletzt gehört"), ct) : null;
                if (!StillSyncing(api, file))
                {
                    if (access != null) _ = api.Release([access.Device]);
                    return;
                }
                if (access == null) { TakeSync(sync with { Songs = null }); return; }
                sync = sync with { Access = access, Devices = [.. sync.Devices, access.Device] };
                SaveSync();
            }
            // Abgelöste Zugänge abmelden, sobald der neue steht.
            var old = sync.Devices.Where(id => id != sync.Access!.Device).ToArray();
            if (old.Length > 0)
            {
                var gone = await api.Release(old);
                if (!StillSyncing(api, file)) return;
                sync = sync with { Devices = sync.Devices.Except(gone).ToArray() };
                SaveSync();
            }
        }
        try
        {
            var songs = await api.RecentlyPlayed(sync.Access, recentAlbums, ct);
            if (StillSyncing(api, file)) TakeSync(sync with { Songs = songs });
        }
        // Der eigene Zugang wurde unter „Geräte und Apps“ abgemeldet.
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized && !api.IsSubsonic
            && StillSyncing(api, file))
        {
            TakeSync(sync with
            {
                Access = null, Devices = sync.Devices.Where(id => id != sync.Access?.Device).ToArray(), Refused = true, Songs = null
            });
        }
        // Subsonic ist auf dem Server inzwischen ausgeschaltet.
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Forbidden && StillSyncing(api, file))
        { TakeSync(sync with { Songs = null }); }
    }

    // Gestreamte Titel anderer Geräte kennt nur das Wiedergabeprotokoll, und das liest nur ein Admin. Ohne Web-Sitzung
    // bleibt der letzte Stand; ist das Konto kein Admin mehr, fällt er weg.
    private async Task FetchStreams(Downtify api, string file, CancellationToken ct)
    {
        if (!api.SignedIn) return;
        RecentSong[]? streams = null;
        if (api.Admin && !api.LibraryOnly)
        {
            try { streams = await api.PlayedStreams(ct); }
            catch (Exception ex) when (ex is ApiException or HttpRequestException or System.Text.Json.JsonException) { return; }
        }
        if (StillSyncing(api, file) && !(sync.Streams ?? []).SequenceEqual(streams ?? []))
            TakeSync(sync with { Streams = streams });
    }

    // Nach jeder neuen Anmeldung entsteht ein neuer Zugang; den alten meldet der Abgleich ab, sobald der neue steht.
    // Mit Kopplungscode gibt es keinen, dann gilt nur der eigene Stand.
    private static void ResetRecentAccess(Session session, bool password)
    {
        var file = SyncFile(session.ServerId, session.User);
        if (!File.Exists(file)) return;
        var kept = RecentSync.Load(file);
        RecentSync.Save(file, kept with { Access = null, Refused = !password && kept.Refused, Songs = password ? kept.Songs : null, Streams = password ? kept.Streams : null });
    }

    // Das Passwort wurde für die Verwaltung eingegeben: Damit darf auch wieder ein Zugang entstehen.
    private void RecentUnlocked()
    {
        if (sync.Refused) { sync = sync with { Refused = false }; SaveSync(); }
        SyncRecent(true);
    }

    // Beim Abmelden: den eigenen Zugang am Server abmelden und hier vergessen. Die Liste selbst bleibt.
    private async void ReleaseRecent()
    {
        if (server is not { } api || syncFile is not { } file) return;
        var releasing = api.Release(sync.Devices);
        sync = sync with { Access = null, Refused = false };
        SaveSync();
        var gone = await releasing;
        if (gone.Length == 0) return;
        // Inzwischen ist die Mediathek meist geschlossen.
        var kept = file == syncFile ? sync : RecentSync.Load(file);
        var left = kept with { Devices = kept.Devices.Except(gone).ToArray() };
        if (file == syncFile) { sync = left; SaveSync(); }
        else RecentSync.Save(file, left);
    }

    private async void ClearRecent(object sender, RoutedEventArgs e)
    {
        if (recentFile is not { } file) return;
        var what = sync.Songs == null && sync.Streams is not { Length: > 0 } ? Lang.T("Die Liste auf diesem Gerät wird gelöscht.")
            : Lang.T("Alles bisher Gehörte wird auf diesem Gerät ausgeblendet. Deine anderen Geräte behalten ihre Liste.");
        if (!await ConfirmDelete(Lang.T("„Zuletzt gehört“ leeren?"), what, Lang.T("Leeren")) || file != recentFile) return;
        // Was der Server bis jetzt kennt, bleibt auf diesem Gerät ausgeblendet.
        sync = sync with { Cleared = DateTime.UtcNow };
        SaveSync();
        recentSongs.Clear();
        passing.Clear();
        recent.Clear();
        try
        {
            // Der Ordner bleibt: Er zeigt, dass nichts mehr aus den Mixen übernommen werden soll.
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Delete(file);
            Message(Notice, Lang.T("„Zuletzt gehört“ ist geleert"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Message(Notice, Lang.T("Die Liste konnte nicht gelöscht werden.")); }
        ShowClearRecent();
    }

    private void DropRecent(IReadOnlySet<string> ids)
    {
        if (recentSongs.RemoveAll(h => ids.Contains(h.Id)) > 0) SaveRecent();
    }
}
