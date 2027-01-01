using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using System.Net;

namespace JellycloudMusic;

// Mit gemerktem Stand öffnet die App gleich in der Mediathek; der Server wird dahinter geprüft.
public sealed partial class MainWindow
{
    private static readonly string CacheFile = Path.Combine(SessionStore.Folder, "library.json");
    // Gezeigt wird noch der Stand vom letzten Mal; "missed", wenn inzwischen ein Versuch gescheitert ist.
    private bool behind, missed;
    private Task? catching;
    private DateTime tried;
    private string why = "";
    // Schon vor dem ersten Bild gelesen; bei großer Mediathek lohnt es nicht, die Datei zweimal zu entschlüsseln.
    private Snapshot? loaded;
    // Geschrieben wird nebenher, eins nach dem anderen.
    private Task writing = Task.CompletedTask;

    private void InitLastState() => Activated += (_, e) =>
    {
        if (e.WindowActivationState == WindowActivationState.Deactivated) return;
        // Wer zurückkommt, sieht auch, was inzwischen auf anderen Geräten lief.
        SyncRecent();
        if (behind && !busy && DateTime.UtcNow - tried > TimeSpan.FromSeconds(3)) _ = CatchUp(say: true);
    };

    private bool OpenLastState(Session saved)
    {
        var early = loaded;
        loaded = null;
        if ((early != null && early.Address == saved.Address && early.ServerId == saved.ServerId && early.User == saved.User
            ? early : LibraryCache.Load(CacheFile, saved)) is not { } state) return false;
        Downtify api;
        try
        {
            api = new Downtify(saved.Address) { DeviceName = MyDeviceName };
            api.Resume(saved, state.Features);
        }
        catch (InvalidDataException) { return false; }
        server = api;
        behind = true;
        missed = false;
        playlists = state.Playlists;
        likes = state.Likes.ToList();
        shows = ShowShelves(state.Shows);
        videos = state.Videos;
        ShowLibrary(state.Tracks);
        UpdateHeart();
        _ = CatchUp(say: true);
        return true;
    }

    // Holt den frischen Stand. Gelingt das nicht, bleibt der gemerkte stehen; "say" meldet es dann.
    private async Task CatchUp(bool say, bool rescan = false)
    {
        if (server is not { } api || !behind) return;
        if (catching is not { IsCompleted: false }) catching = Fetch(api, rescan);
        await catching;
        if (say && behind && server == api && !closed) Message(Notice, why);
    }

    private async Task Fetch(Downtify api, bool rescan)
    {
        tried = DateTime.UtcNow;
        try
        {
            var known = api.Features;
            await api.VerifyAsync(lifetime.Token, now: true);
            if (server != api || closed) return;
            var tracks = await api.LibraryAsync(rescan, lifetime.Token);
            if (server != api || closed) return;
            behind = false;
            if (missed) SyncRecent(true);
            if (Notice.Text == why) Message(Notice);
            // Neu gezeichnet wird nur bei Änderungen, oder wenn während der Störung Bilder gefehlt haben.
            var redraw = missed || known != api.Features || !tracks.SequenceEqual(library);
            if (redraw)
            {
                library = tracks;
                ShowCapabilities();
                Reindex();
                RefreshView();
                if (missed && mirror == null && queue.Current is { } current) ShowCover(Artwork, current);
            }
            if (api.SignedIn)
            {
                await api.KeepWebAlive(lifetime.Token);
                if (server != api) return;
                if (!api.SignedIn) KeepSession();
            }
            await SyncExtras(redraw: false);
        }
        catch (Exception ex)
        {
            if (server != api || closed) return;
            if (api.ServerChanged || ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }) { HandleError(ex); return; }
            missed = true;
            why = (ex is InvalidDataException ? ex.Message : Lang.T("Server nicht erreichbar")) + Lang.T(" · gezeigt wird der letzte Stand");
        }
    }

    // Nur was vom Server kommt, und nur zu einer gemerkten Anmeldung.
    private void RememberState()
    {
        if (behind || server is not { Verified: true, Current: { } now } api
            || remembered is not { } kept || kept.ServerId != now.ServerId || kept.User != now.User) return;
        // Verschlüsseln und Schreiben dauert bei Tausenden Titeln spürbar lange, also nicht auf der Oberfläche.
        // Die Listen werden nie an Ort und Stelle geändert, sondern ersetzt.
        var state = new Snapshot(now.Address, now.ServerId, now.User, api.Features, library, playlists,
            likes.ToArray(), shows.Select(s => s.Podcast!).ToArray(), videos);
        writing = writing.ContinueWith(_ =>
        {
            try { LibraryCache.Save(CacheFile, state); }
            catch (Exception ex) { CrashLog.Error("Stand speichern", ex); }
        }, TaskScheduler.Default);
    }
}
