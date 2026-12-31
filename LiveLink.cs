using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Windows.Media.Playback;

namespace JellycloudMusic;

// Verbindung zum Server: Live-Aktivität melden, Fernsteuerung und automatische Aktualisierung.
public sealed partial class MainWindow
{
    private CancellationTokenSource? live;
    private readonly DispatcherTimer activity = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly ActivityPace pace = new();
    private bool libraryStale, listsStale, refreshing;
    private DateTime staleSince;

    private void InitLive()
    {
        activity.Tick += (_, _) => { ReportActivity(); ApplyChanges(); WatchOthers(); };
        InitMirror();
    }

    private void StartLive()
    {
        StopLive();
        // Live-Aktivität, Fernsteuerung und Gerätewechsel gibt es nur mit Downtify.
        if (server is not { IsSubsonic: false } api) return;
        live = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        activity.Start();
        Listen(api, live.Token);
        knownName = null;
        othersStale = true;
        _ = SyncDeviceName(api);
    }

    // Meldet "gestoppt", solange die Verbindung noch besteht.
    private void StopLive()
    {
        activity.Stop();
        live?.Cancel();
        live = null;
        libraryStale = listsStale = false;
        reportProblem = null;
        present = [];
        reconnect = null;
        others = [];
        LeaveMirror();
        if (pace.Idle || server is not { } api) return;
        pace.Reset();
        var player = settings.PlayerId;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));
            Task.Run(() => api.ReportPlayback(player, new("stopped", null, 0, 0), limit.Token)).Wait(limit.Token);
        }
        catch { /* Der Server vergisst stille Geräte nach kurzer Zeit selbst. */ }
    }

    private NowState CurrentState()
    {
        var state = media == null || queue.Current == null ? "stopped"
            : this.player.PlaybackSession.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Buffering ? "playing" : "paused";
        var (items, at) = SharedQueue();
        return new(state, queue.Current, media == null ? 0 : this.player.PlaybackSession.Position.TotalSeconds,
            this.player.IsMuted ? 0 : this.level) { Queue = items, Index = at };
    }

    // Warum dieser PC sich gerade nicht melden kann; null, solange es klappt.
    private string? reportProblem;

    private void Reported(Exception? error)
    {
        if (error == null == (reportProblem == null))
        {
            if (error != null) reportProblem = Describe(error);
            return;
        }
        // Ins Protokoll nur der Wechsel, nicht jede Meldung.
        CrashLog.Note(error == null ? "Live-Aktivität: Melden klappt wieder" : "Live-Aktivität: Melden fehlgeschlagen · "
            + CrashLog.Clean($"{error.GetType().Name} {(error as System.Net.Http.HttpRequestException)?.StatusCode} {error.Message}"));
        reportProblem = error == null ? null : Describe(error);
    }

    private async void ReportActivity()
    {
        if (server is not { } api || loading != null) return;
        if (!settings.LiveActivity)
        {
            if (pace.Idle) return;
            pace.Reset();
            try { await api.ReportPlayback(settings.PlayerId, new("stopped", null, 0, 0), lifetime.Token); } catch { }
            return;
        }
        var now = CurrentState();
        if (!pace.Due(now, DateTime.UtcNow)) return;
        var withQueue = pace.WithQueue;
        try
        {
            await api.ReportPlayback(settings.PlayerId, now, lifetime.Token, withQueue);
            if (api == server) Reported(null);
        }
        catch (Exception ex)
        {
            if (api != server || closed) return;
            pace.Missed();
            Reported(ex);
        }
    }

    // Beendet nur die Echtzeitverbindung, die dann gleich neu aufgebaut wird.
    private CancellationTokenSource? reconnect;

    private async void Listen(Downtify api, CancellationToken ct)
    {
        var wait = 3;
        var connectedBefore = false;
        // Nach einem gewollten Neuaufbau ist nichts verpasst worden.
        var planned = false;
        while (!ct.IsCancellationRequested && server == api)
        {
            var started = DateTime.UtcNow;
            using var one = CancellationTokenSource.CreateLinkedTokenSource(ct);
            reconnect = one;
            try
            {
                if (connectedBefore && !planned) { Changed(library: true, lists: true); othersStale = true; }
                connectedBefore = true;
                await api.Events(settings.PlayerId, value => DispatcherQueue.TryEnqueue(() =>
                { if (!ct.IsCancellationRequested && server == api) Handle(value); }), () => settings.LiveActivity, one.Token);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            { if (server == api) HandleError(ex); return; }
            catch (Exception) { /* Ohne Echtzeitverbindung bleibt die App voll nutzbar. */ }
            if (ct.IsCancellationRequested || server != api) return;
            // Wer gerade da ist, weiß nur die laufende Verbindung.
            present = [];
            devicesChanged = true;
            planned = one.IsCancellationRequested;
            wait = planned ? 1 : DateTime.UtcNow - started > TimeSpan.FromMinutes(1) ? 3 : Math.Min(wait * 2, 60);
            try { await Task.Delay(TimeSpan.FromSeconds(wait), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private void Changed(bool library = false, bool lists = false)
    {
        libraryStale |= library;
        listsStale |= lists;
        staleSince = DateTime.UtcNow;
    }

    private void Handle(ServerEvent value)
    {
        switch (value.Type)
        {
            case "library_changed": Changed(library: true); break;
            // Ein Gerät hat sich gemeldet: Die offene Geräteliste und die gespiegelte Leiste holen den Stand gleich.
            case "playback_state":
                devicesChanged = true;
                if (!value.IsFor(settings.PlayerId)) othersStale = true;
                break;
            case "playlists_changed":
            case "likes":
            case "podcasts": Changed(lists: true); break;
            case "playback_transferred" when settings.LiveActivity && value.IsFor(settings.PlayerId):
                PausePlayback(); UpdatePlayer(); break;
            // Welche Geräte verbunden sind, auch ohne etwas zu spielen.
            case "presence": present = value.Devices ?? []; devicesChanged = true; break;
            // Ein anderes Gerät hat diesen PC als Ausgabe gewählt, während hier nichts lief.
            case "playback_sync" when settings.LiveActivity && value.IsFor(settings.PlayerId) && value is { Action: "output", From: { } from }:
                Run(() => TakeOver(from)); break;
            case "playback_command" when settings.LiveActivity && value.IsFor(settings.PlayerId):
                Command(value); break;
        }
    }

    private void Command(ServerEvent value)
    {
        var playing = media != null && player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;
        switch (value.Action)
        {
            // Was andere Geräte befehlen, läuft hier und geht nie über PlayChosen weiter.
            case "play" when !playing && (loading == null || hold) && !(Awaiting && ranOut) && queue.Items.Count > 0: Toggle(this, new RoutedEventArgs()); break;
            case "pause": StopWaiting(); hold = true; PausePlayback(); UpdatePlayer(); break;
            case "next": Skip(1); break;
            case "previous": Skip(-1); break;
            case "seek" when value.Position is { } to && media != null && player.PlaybackSession.CanSeek:
                SeekTo(to);
                // Auch ein kleiner Sprung geht gleich zurück, sonst zeigt das steuernde Gerät wieder die alte Stelle.
                pace.Again(); break;
            case "volume" when value.Level is { } level: Volume.Value = Math.Clamp(level, 0, 1) * 100; break;
            case "load" when value.Queue is { Length: > 0 } songs:
                PlayRemote(songs, value.Index, value.Position ?? 0);
                break;
        }
    }

    // Mehrere Meldungen kurz hintereinander führen zu einer Aktualisierung.
    private async void ApplyChanges()
    {
        if (refreshing || (!libraryStale && !listsStale) || DateTime.UtcNow - staleSince < TimeSpan.FromSeconds(2)) return;
        if (server is not { } api || busy || editing) return;
        // Steht noch der gemerkte Stand da, ist jede neue Verbindung des Live-Kanals ein stiller neuer Versuch.
        if (behind) { libraryStale = listsStale = false; await CatchUp(say: false); return; }
        refreshing = true;
        var (reload, lists) = (libraryStale, listsStale);
        libraryStale = listsStale = false;
        try
        {
            var changed = false;
            if (reload)
            {
                var tracks = await api.LibraryAsync(false, lifetime.Token);
                if (server != api || closed) return;
                if (!tracks.SequenceEqual(library)) { library = tracks; changed = lists = true; }
            }
            if (!lists) return;
            // Läuft gerade ein Abgleich, kommt dieser danach noch einmal dran; neue Titel zeigen sich schon jetzt.
            if (syncing)
            {
                if (changed) { Reindex(); RefreshView(); }
                listsStale = true;
                staleSince = DateTime.UtcNow;
            }
            // Meldungen kommen auch ohne Änderung, etwa nach dem eigenen Herz: Dann bleibt alles stehen.
            else await SyncExtras(redraw: changed);
        }
        catch (Exception) { /* Die nächste Änderung oder "Aktualisieren" holt es nach. */ }
        finally { refreshing = false; }
    }
}
