using JellycloudMusic.Core;

namespace JellycloudMusic;

// „Endlos weiterspielen“ und der Verlauf der Wiedergabeliste.
public sealed partial class MainWindow
{
    private static readonly string HistoryFile = Path.Combine(SessionStore.Folder, "history.json");
    private PlayHistory? history;
    // Für welche Liste gerade ähnliche Titel gesucht werden.
    private int? searchingFor;
    // Am Ende angekommen, bevor die ähnlichen Titel da waren: Sobald sie es sind, geht es weiter.
    private (int List, string Track)? similarWait;
    // Dabei war der Titel schon zu Ende.
    private bool ranOut;
    // Bei Wiederholen zurückgelegt, danach stehen dieselben ähnlichen Titel wieder da.
    private (int List, Track[] Tracks) parked = (-1, []);
    // So viele Vorschläge hintereinander ließen sich nicht abspielen.
    private int skipped;

    // Der Verlauf der jetzigen Anmeldung. Auf der Platte liegt er nur zu einer gemerkten.
    private PlayHistory History
    {
        get
        {
            var now = server?.Current ?? remembered;
            string id = now?.ServerId ?? "", user = now?.User ?? "";
            if (history == null || history.ServerId != id || history.User != user)
                history = Remembered(id, user) ? HistoryStore.Load(HistoryFile, id, user) : new(id, user);
            return history;
        }
    }

    private void SaveHistory()
    {
        if (history is { } kept && Remembered(kept.ServerId, kept.User)) HistoryStore.Save(HistoryFile, kept);
    }

    private void NoteHistory(Track track)
    {
        if (!History.Add(track)) return;
        SaveHistory();
        RefreshQueue();
    }

    private void ClearHistory()
    {
        History.Clear(queue.Current?.Id);
        SaveHistory();
        RefreshQueue();
    }

    // Aus dem Verlauf: als Nächstes einreihen und dorthin springen.
    private void Replay(Track track)
    {
        queue.Insert(track, true);
        sought = default;
        if (queue.Current == null) PlayChosen(queue.Pick(0));
        else if (queue.Move(1, true) is { } next) PlayChosen(next);
    }

    // Zu Radio, Podcasts und eigenen Dateien gibt es keine ähnlichen Titel.
    private static bool Suggestible(Track t) => t.Podcast == null && t.Id != "radio:live"
        && !string.Equals(t.Id, t.LocalPath, StringComparison.OrdinalIgnoreCase);

    private bool WantsAutoplay => settings.KeepPlaying && repeatMode == 0 && mirror == null
        && queue.Current is { } track && Suggestible(track);

    private bool Searching => searchingFor == queue.Version;

    private bool Awaiting => similarWait is { } wait && wait.List == queue.Version && wait.Track == queue.Current?.Id;

    // Hält hinter der eigenen Liste ähnliche Titel bereit.
    private async void KeepAutoplay()
    {
        if (closed || !WantsAutoplay || Searching || queue.UpcomingAuto.Length >= PlayQueue.AutoplayLow) return;
        var list = queue.Version;
        searchingFor = list;
        var seeds = queue.Seeds(Suggestible);
        RefreshQueue();
        try
        {
            // Nicht gleichzeitig mit dem Laden des Titels, außer es wird schon gewartet.
            if (queue.Index + 1 < queue.Items.Count) await Task.Delay(2000, lifetime.Token);
            var lanes = new List<Track[]>();
            foreach (var seed in seeds)
            {
                if (list != queue.Version) return;
                try
                {
                    var found = (await SimilarTracks(seed)).ToArray();
                    Random.Shared.Shuffle(found);
                    lanes.Add(found);
                }
                // Was sich nicht erfragen lässt, fehlt eben.
                catch (Exception) when (!lifetime.IsCancellationRequested) { }
            }
            // Inzwischen läuft eine andere Liste: Für die sucht schon der nächste Durchgang.
            if (closed || list != queue.Version) return;
            searchingFor = null;
            if (!WantsAutoplay) { StopWaiting(); return; }
            var picked = queue.Autoplay(lanes, rejected, Played, library);
            NotePlayed(picked);
            queue.AppendAutoplay(picked);
            var waited = Awaiting;
            similarWait = null;
            if (waited && queue.Move(1, false) is { } next) StartTrack(next, paused: !ranOut && Resting);
            else if (waited && ranOut) Halt();
            UpdatePlayer();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (searchingFor == list) searchingFor = null;
            if (!closed) RefreshQueue();
        }
    }

    private void WaitForSimilar(bool atEnd)
    {
        similarWait = (queue.Version, queue.Current!.Id);
        ranOut = atEnd;
        KeepAutoplay();
        UpdatePlayer();
    }

    // Es kommt doch nichts mehr: Die Wiedergabe steht am Ende.
    private void StopWaiting()
    {
        var stop = Awaiting && ranOut;
        similarWait = null;
        if (stop) Halt();
    }

    // Nach dem Schalter „Endlos weiterspielen“.
    private void AutoplayChanged()
    {
        if (settings.KeepPlaying) KeepAutoplay();
        else
        {
            queue.DropAutoplay();
            parked = (-1, []);
            StopWaiting();
        }
        RefreshQueue();
    }

    private void ToggleAutoplay()
    {
        settings.KeepPlaying = !settings.KeepPlaying;
        filling = true;
        AutoplaySwitch.IsOn = settings.KeepPlaying;
        filling = false;
        SaveSettings();
        AutoplayChanged();
    }

    // Beim Wiederholen folgt nichts Ähnliches.
    private void RepeatChanged()
    {
        if (repeatMode != 0)
        {
            var dropped = queue.DropAutoplay();
            if (dropped.Length > 0) parked = (queue.Version, dropped);
            StopWaiting();
        }
        else if (settings.KeepPlaying && queue.UpcomingAuto.Length == 0)
        {
            if (parked.List == queue.Version)
            {
                var queued = queue.Items.Select(t => t.Id).ToHashSet();
                queue.AppendAutoplay(parked.Tracks.Where(t => !queued.Contains(t.Id)));
            }
            parked = (-1, []);
            KeepAutoplay();
        }
        RefreshQueue();
    }

    // Ein Vorschlag, den es nicht gibt, hält die Musik nicht an: weiter zum nächsten, höchstens dreimal am Stück.
    private bool SkipUnavailable()
    {
        if (hold || skipped >= 3 || queue.Current is not { } track || !(track.Auto || track.Suggested)
            || queue.Move(1, repeatMode == 1) is not { } next) return false;
        skipped++;
        StartTrack(next);
        return true;
    }
}
