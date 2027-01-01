using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Media.Playback;

namespace JellycloudMusic;

// Spielt hier nichts, zeigt die Player-Leiste, was auf einem anderen Gerät läuft, und steuert es.
public sealed partial class MainWindow
{
    private PlayerSession[] others = [];
    private RemoteClock? mirror;
    // Der gezeigte Titel, soweit diese App ihn kennt; null etwa beim Radio.
    private Track? mirrorTrack;
    private string mirrorKey = "";
    // Das Gerät, dessen Lautstärke der Regler schon zeigt.
    private string? levelOf;
    private bool othersStale, pollingOthers, pausedThere, mirrorUpdating;
    // Zählt die gemeldeten Stände; eine ältere Antwort auf die Abfrage überschreibt keinen neueren.
    private int othersTold;
    // Die Pause ist verlangt, der Player meldet sie erst gleich.
    private bool pausing;
    private DateTime othersPolled;
    private double unmuted = .5;
    private readonly DispatcherTimer remoteSeek = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer remoteLevel = new() { Interval = TimeSpan.FromMilliseconds(350) };

    private bool LocalPlays
    {
        get
        {
            var paused = player.PlaybackSession.PlaybackState == MediaPlaybackState.Paused;
            if (paused) pausing = false;
            return loading != null || media != null && !paused && !pausing
                && (!hold || player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing);
        }
    }

    // Der Titel, den die Leiste gerade zeigt.
    private Track? Shown => mirror != null ? mirrorTrack : queue.Current;

    private void InitMirror()
    {
        // Erst wenn der Regler kurz ruht, geht der Befehl hinaus.
        remoteSeek.Tick += (_, _) =>
        {
            remoteSeek.Stop();
            var to = Position.Value;
            Run(() => SendRemote((api, id) => api.Command(id, "seek", lifetime.Token, position: to)));
        };
        remoteLevel.Tick += (_, _) =>
        {
            remoteLevel.Stop();
            var level = RemoteVolume.Value / 100;
            mirror?.VolumeSent(level);
            Run(() => SendRemote((api, id) => api.Command(id, "volume", lifetime.Token, level: level)));
        };
    }

    // Läuft im Sekundentakt der Verbindung. Neues meldet der Server als „playback_state“, dazwischen läuft die Uhr.
    private async void WatchOthers()
    {
        if (server is not { } api) return;
        if (LocalPlays)
        {
            LeaveMirror();
            others = [];
            // Sobald hier nichts mehr läuft, gleich nachfragen.
            othersStale = true;
            return;
        }
        var age = DateTime.UtcNow - othersPolled;
        // Der große Player steuert das andere Gerät, dann alle zwei Sekunden; der Takt kommt jede Sekunde.
        var pause = TimeSpan.FromSeconds(mirror == null ? 20 : page == "Player" ? 1.5 : 5);
        if (pollingOthers || !(othersStale && age >= TimeSpan.FromSeconds(1) || age >= pause))
        {
            if (mirror != null) ShowMirror();
            return;
        }
        pollingOthers = true;
        othersStale = false;
        try
        {
            var told = othersTold;
            var found = await api.Players(settings.PlayerId, lifetime.Token);
            if (api != server || closed || LocalPlays) return;
            if (told != othersTold) { othersStale = true; return; }
            others = found;
            ChooseMirror();
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        { if (api == server) HandleError(ex); }
        catch (Exception) { /* Die nächste Abfrage holt es nach. */ }
        finally { pollingOthers = false; othersPolled = DateTime.UtcNow; }
    }

    // Ein anderes Gerät hat sich gemeldet: sofort übernehmen, die Warteschlange bleibt die zuletzt bekannte.
    private void StateOfOther(ServerEvent value)
    {
        othersTold++;
        // Die Warteschlange fehlt in der Meldung und wird gleich nachgeholt.
        othersStale = true;
        if (value.Session is { } session) others = Device.Apply(others, session);
        else if (value.Stopped) others = others.Where(s => s.Id != value.Player).ToArray();
        else return;
        if (!LocalPlays) ChooseMirror();
        ShowTaskbar();
    }

    private void ChooseMirror()
    {
        var now = DateTime.UtcNow;
        // Kurz nach einem Wechsel bleibt es beim Ziel, auch wenn das alte Gerät noch spielt.
        if (mirror is { } switched && (switched.Expecting(now) || switched.Changing(now) && others.Any(s => s.Id == switched.Session.Id)))
        {
            if (others.FirstOrDefault(s => s.Id == switched.Session.Id) is { } target) switched.Update(target, now);
            ShowMirror();
            return;
        }
        if (Device.Mirrored(others, mirror?.Session.Id, pausedThere, queue.Current == null) is not { } session) { LeaveMirror(); return; }
        if (mirror?.Session.Id != session.Id)
        {
            var fresh = mirror == null;
            mirror = new(session, now);
            pausedThere = false;
            if (fresh) EnterMirror();
        }
        else mirror.Update(session, now);
        ShowMirror();
    }

    private void EnterMirror()
    {
        HideExpandHint(this, new RoutedEventArgs());
        SetFullScreen(false);
        Volume.Visibility = Visibility.Collapsed;
        RemoteVolume.Visibility = Visibility.Visible;
    }

    // Zurück zur eigenen Leiste.
    private void LeaveMirror()
    {
        if (mirror == null) return;
        mirror = null;
        mirrorTrack = null;
        mirrorKey = "";
        levelOf = null;
        pausedThere = false;
        remoteSeek.Stop();
        remoteLevel.Stop();
        thereKey = "";
        if (closed) return;
        ShowDeviceLabel();
        RemoteVolume.Visibility = Visibility.Collapsed;
        Volume.Visibility = Visibility.Visible;
        MuteButton.IsEnabled = Shuffle.IsEnabled = Repeat.IsEnabled = true;
        ShowSpeaker();
        if (queue.Current is { } track) ShowCurrent(track);
        else ShowNothing();
        marked = "";
        MarkSource();
        UpdateHeart();
        UpdatePlayer();
        // Der große Player kehrt zum eigenen Titel zurück; gibt es keinen, schließt er sich.
        if (page != "Player") return;
        if (queue.Current != null) DisplayPlayer();
        else Back(this, new RoutedEventArgs());
    }

    private void ShowMirror()
    {
        if (mirror is not { } clock) return;
        var session = clock.Session;
        var song = session.Track;
        var key = session.Id + "|" + song.Id + "|" + song.Title + "|" + song.Cover;
        if (key != mirrorKey)
        {
            mirrorKey = key;
            mirrorTrack = FromRemote(song);
            SongTitle.Content = TitleOf(song);
            NowArtist.Content = song.Artist;
            NowSpark.Visibility = Visibility.Collapsed;
            ShowCover(Artwork, mirrorTrack
                ?? (song.Cover == null ? null : new Track(song.Id, song.Title, song.Artist, song.Album, 0) { CoverUrl = song.Cover }));
            Motion.Enter(NowText, 10);
            UpdateHeart();
            // Die eigene Liste läuft mit, damit Markierung und Warteschlange zum Gehörten passen.
            if (media == null && loading == null && queue.Current?.Id != song.Id
                && queue.Items.ToList().FindIndex(t => t.Id == song.Id) is var row and >= 0)
            {
                queue.Pick(row);
                // Die gemerkte Stelle gehörte zum vorigen Titel.
                seekAfterOpen = 0;
                MarkRows();
            }
            if (page == "Player") DisplayPlayer();
        }
        var now = DateTime.UtcNow;
        var position = clock.Position(now);
        mirrorUpdating = updating = true;
        Position.IsEnabled = song.Duration > 0;
        Position.Maximum = Math.Max(1, song.Duration);
        if (!remoteSeek.IsEnabled && !scrubbing)
        {
            Position.Value = position;
            Elapsed.Text = Track.Clock(position);
        }
        if (clock.Volume is { } level && !remoteLevel.IsEnabled)
        {
            RemoteVolume.Value = level * 100;
            // Beim ersten Stand eines Geräts steht der Regler sofort richtig, er gleitet nicht vom alten heran.
            if (levelOf != session.Id) { levelOf = session.Id; remoteGlide.Snap(); }
        }
        mirrorUpdating = updating = false;
        Total.Text = Track.Clock(song.Duration);
        var glyph = PlayIcon.Glyph;
        PlayIcon.Glyph = clock.Paused ? "\uF5B0" : "\uF8AE";
        PlayIcon.Margin = new Thickness(clock.Paused ? 2 : 0, 0, 0, 0);
        if (glyph != PlayIcon.Glyph) Motion.Pop(PlayIcon);
        // Zufall und Wiederholung gehören zu diesem Gerät.
        Shuffle.IsEnabled = Repeat.IsEnabled = false;
        ExpandButton.IsEnabled = QueueButton.IsEnabled = PreviousButton.IsEnabled = NextButton.IsEnabled = true;
        RemoteVolume.IsEnabled = MuteButton.IsEnabled = clock.Volume != null;
        ShowSpeakerLevel(clock.Volume ?? 1);
        NowQuality.Visibility = NowSource.Visibility = Visibility.Collapsed;
        ShowDeviceLabel();
        FollowThere();
        SyncMediaControls();
        TrackState();
    }

    private static string TitleOf(RemoteSong song) => song.Title.Length > 0 ? song.Title : Lang.T("Unbekannter Titel");

    // ---------- Bedienung der Leiste: hier oder auf dem anderen Gerät ----------

    private void BarToggle(object sender, RoutedEventArgs e)
    {
        if (mirror is not { } clock) { Toggle(sender, e); return; }
        turn++;
        var action = clock.Toggle(DateTime.UtcNow);
        pausedThere = action == "pause";
        ShowMirror();
        ShowTaskbar();
        Run(() => SendRemote((api, id) => api.Command(id, action, lifetime.Token)));
    }

    private void BarSkip(int step, bool title = false)
    {
        if (mirror is not { } clock) { Skip(step, title); return; }
        turn++;
        // Zurück geht auf dem Gerät erst an den Anfang. Wer den vorigen Titel will, spult dafür vorher dorthin, wie das iPhone.
        var rewind = title && step < 0;
        var now = DateTime.UtcNow;
        if (rewind) clock.Seek(0, now);
        // Der erwartete Titel steht sofort da, nicht erst mit der Antwort des Geräts.
        clock.Skip(step, now);
        ShowMirror();
        ShowTaskbar();
        Run(() => SendRemote(async (api, id) =>
        {
            if (rewind) await api.Command(id, "seek", lifetime.Token, position: 0);
            await api.Command(id, step > 0 ? "next" : "previous", lifetime.Token);
        }));
    }

    private void RemoteVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (mirrorUpdating || mirror is not { } clock) return;
        clock.SetVolume(e.NewValue / 100, DateTime.UtcNow);
        ShowSpeakerLevel(e.NewValue / 100);
        remoteLevel.Stop();
        remoteLevel.Start();
    }

    private void MuteThere()
    {
        if (mirror?.Volume is not { } level) return;
        if (level > 0) unmuted = level;
        RemoteVolume.Value = level > 0 ? 0 : unmuted * 100;
    }

    private async Task SendRemote(Func<Downtify, string, Task> command)
    {
        if (server is not { } api || mirror is not { } clock) return;
        try { await command(api, clock.Session.Id); }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound)
        {
            Message(Notice, Lang.F("„{0}“ ist nicht mehr verbunden.", clock.Session.ShownName));
            others = others.Where(s => s.Id != clock.Session.Id).ToArray();
            if (mirror == clock) LeaveMirror();
        }
        othersStale = true;
    }

    // ---------- Selbst Gewähltes ----------

    // So lange darf ein pausiertes Gerät brauchen, bis es den geschickten Titel als spielend meldet.
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(15);
    // Zählt jedes Abspielen und jede Bedienung; wer noch auf das andere Gerät wartet, lässt es dann gut sein.
    private int turn;

    // Was man hier wählt, spielt auf dem anderen Gerät, solange die Musik dort ist. Die Warteschlange ist dafür
    // schon gesetzt. Befehle anderer Geräte gehen nie hierüber, sonst reichte dieser PC sie weiter.
    private void PlayChosen(Track track, double at = 0)
    {
        if (mirror is not { Active: true } clock || server is not { } api) { StartTrack(track, at); return; }
        if (track.Stream is { } wanted && Known(wanted) is { } owned) track = queue.Replace(track, owned);
        var (items, current) = SharedQueue();
        if (current >= 0 && ClipFor(track) == null)
        {
            SendThere(api, clock, track, items.Select(RemoteSong.Of).ToArray(), current, at);
            return;
        }
        // Radio, Podcasts und Videos lassen sich nicht übergeben: hier spielen und dort anhalten, damit nie zwei spielen.
        StartTrack(track, at);
        _ = Silence(api, clock.Session.Id);
    }

    private async void SendThere(Downtify api, RemoteClock clock, Track track, RemoteSong[] songs, int at, double position)
    {
        var target = clock.Session;
        var paused = clock.Paused;
        StopSource();
        seekAfterOpen = position;
        sentThere = (Ids(songs), queue.Source);
        Adopt(target, songs, at, position, paused ? Answer : null);
        var mine = turn;
        ShowVideo();
        MarkRows();
        if (page == "Player") DisplayPlayer();
        Message(Notice, Lang.T("Spielt auf ") + target.ShownName);
        try
        {
            await api.Load(target.Id, songs, at, position, lifetime.Token);
            if (!paused) return;
            // Ein pausiertes iPhone im Hintergrund empfängt nichts: Meldet es den Titel nicht bald, spielt er hier.
            for (var end = DateTime.UtcNow + Answer; DateTime.UtcNow < end;)
            {
                await Task.Delay(500, lifetime.Token);
                if (mine != turn || api != server) return;
                if (others.Any(s => s.Id == target.Id && !s.Paused && s.Track.SameSong(songs[at]))) return;
                othersStale = true;
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized) { HandleError(ex); return; }
        catch (Exception) { /* Dann spielt er hier. */ }
        if (mine != turn || api != server || closed) return;
        _ = Silence(api, target.Id);
        others = others.Where(s => s.Id != target.Id).ToArray();
        StartTrack(track, position);
        Message(Notice, Lang.F("„{0}“ antwortet nicht, der Titel spielt hier.", target.ShownName));
    }

    // Hält das andere Gerät an, ohne dass ein Fehlschlag stört: Ist es weg, spielt es auch nicht.
    private async Task Silence(Downtify api, string id)
    {
        try { await api.Command(id, "pause", lifetime.Token); }
        catch (Exception) { }
    }

    // ---------- Wechseln zwischen den Geräten ----------

    // Das Gerät, auf dem die Musik gerade ist, wenn das nicht dieser PC ist. Ein pausiertes zählt nur, wenn hier
    // nichts geladen ist.
    private PlayerSession? Elsewhere(PlayerSession[] seen) => LocalPlays ? null
        : mirror?.Session ?? seen.FirstOrDefault(s => !s.Paused) ?? (queue.Current == null ? seen.FirstOrDefault() : null);

    // Die Musik wechselt von source (null: dieser PC) nach target (null: hierher). position ist die Stelle bei source.
    // false: Es gab nichts zu übergeben.
    private async Task<bool> SwitchTo(Downtify api, PlayerSession? source, double position, PlayerSession? target)
    {
        if (source != null)
        {
            var (songs, at) = Device.QueueOf(source);
            if (target == null)
            {
                if (!PlayRemote(songs, at, position)) return false;
            }
            else await api.Load(target.Id, songs, at, position, lifetime.Token);
            try { await api.Transfer(source.Id, lifetime.Token); }
            // Hat sich das alte Gerät inzwischen abgemeldet, spielt es auch nicht mehr.
            catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound) { }
            if (target != null) Adopt(target, songs, at, position);
            return true;
        }
        if (target == null) return false;
        var (items, current) = SharedQueue();
        if (current < 0) return false;
        var mine = items.Select(RemoteSong.Of).ToArray();
        var from = media == null ? seekAfterOpen : player.PlaybackSession.Position.TotalSeconds;
        await api.Load(target.Id, mine, current, from, lifetime.Token);
        if (loading != null) { StopSource(); seekAfterOpen = from; }
        else if (media != null) { PausePlayback(); pausing = true; }
        Adopt(target, mine, current, from);
        return true;
    }

    // Nach dem Senden zeigt die Leiste sofort das Ziel, nicht erst nach dessen Meldung.
    private void Adopt(PlayerSession target, RemoteSong[] songs, int at, double position, TimeSpan? wait = null)
    {
        turn++;
        var now = DateTime.UtcNow;
        var fresh = mirror == null;
        mirror = new(target, now);
        mirror.Expect(target with { Track = songs[at], Position = position, Paused = false, Queue = songs, Index = at }, now, wait);
        pausedThere = false;
        othersStale = true;
        if (fresh) EnterMirror();
        ShowMirror();
        UpdatePlayer();
    }

    // Verbundene Geräte ohne eigene Sitzung: Sie spielen nichts, lassen sich aber wählen.
    private PresentDevice[] present = [];

    private PresentDevice[] Idle(PlayerSession[] seen) =>
        present.Where(d => d.Player != settings.PlayerId && seen.All(s => s.Id != d.Id)).ToArray();

    // So lange darf das gewählte Gerät brauchen, bis es als spielend erscheint.
    private static readonly TimeSpan HandOverLimit = TimeSpan.FromSeconds(15);

    // Die Musik geht an ein Gerät, das gerade nichts spielt. false: Es gab nichts zu übergeben.
    private async Task<bool> SendToIdle(Downtify api, PlayerSession? source, double position, PresentDevice target)
    {
        var from = source?.Id;
        var playing = source is { Paused: false };
        if (source == null)
        {
            var now = CurrentState();
            // Liegt der letzte Titel nur bereit, meldet ihn dieser PC als pausiert; lädt er noch, als spielend.
            if (now.State == "stopped" && now.Index >= 0) now = now with { State = loading == null ? "paused" : "playing", Position = seekAfterOpen };
            if (now.State == "stopped" || now.Index < 0) return false;
            await api.ReportPlayback(settings.PlayerId, now, lifetime.Token);
            from = await api.OwnSession(settings.PlayerId, lifetime.Token);
            (position, playing) = (now.Position, now.State == "playing");
        }
        if (from == null) return false;
        var started = DateTime.UtcNow;
        PlayerSession? there = null;
        var mine = turn;
        try
        {
            await api.HandOver(from, target.Id, lifetime.Token);
            while (there == null && DateTime.UtcNow - started < HandOverLimit)
            {
                await Task.Delay(500, lifetime.Token);
                // Inzwischen hier etwas anderes gewählt: nichts mehr anfassen.
                if (mine != turn || api != server || closed) return false;
                there = (await api.Players(settings.PlayerId, lifetime.Token)).FirstOrDefault(s => s.Id == target.Id && !s.Paused);
            }
        }
        finally
        {
            // Die Gruppe war nur der Weg dorthin.
            try { await api.EndSync(lifetime.Token); }
            catch (Exception) { }
        }
        if (there == null)
        {
            Message(Notice, Lang.F("„{0}“ hat nicht übernommen.", Device.ShownName(target.Name)));
            return false;
        }
        // Der Web-Player beginnt vorn: an die Stelle springen.
        var expected = position + (playing ? (DateTime.UtcNow - started).TotalSeconds : 0);
        if (expected - there.Position > 5)
        {
            await api.Command(target.Id, "seek", lifetime.Token, position: expected);
            there = there with { Position = expected };
        }
        if (source == null) Rest();
        else
        {
            try { await api.Transfer(source.Id, lifetime.Token); }
            catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound) { }
        }
        var (songs, at) = Device.QueueOf(there);
        Adopt(there, songs, at, there.Position);
        return true;
    }

    // Die eigene Wiedergabe hält an, weil sie jetzt woanders läuft.
    private void Rest()
    {
        if (loading != null) { var at = seekAfterOpen; StopSource(); seekAfterOpen = at; }
        else if (media != null) { PausePlayback(); pausing = true; }
    }

    // Dieser PC wurde als Ausgabe gewählt: die Warteschlange an der Stelle der bisherigen Sitzung übernehmen.
    private async Task TakeOver(string from)
    {
        if (server is not { } api) return;
        var source = (await api.Players(settings.PlayerId, lifetime.Token)).FirstOrDefault(s => s.Id == from);
        if (source == null || api != server || closed) return;
        var (songs, at) = Device.QueueOf(source);
        if (!PlayRemote(songs, at, source.Position)) return;
        try { await api.Transfer(from, lifetime.Token); }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound) { }
    }

    // ---------- Titel von anderen Geräten ----------

    // Ein Titel eines anderen Geräts, den diese App nicht zuordnen kann, etwa hier noch nicht eingelesen oder
    // gestreamt bei „nur Mediathek“: Künstler und Album führen dann über den Namen. Sender und Folgen haben keine.
    private Track? Unmatched => mirrorTrack == null && mirror?.Session.Track is { Artist.Length: > 0 } song
        && !song.Id.StartsWith("radio:", StringComparison.Ordinal) && !song.Id.StartsWith("episode-", StringComparison.Ordinal)
        ? song.Display() : null;

    // Ein gemeldeter Titel als hiesiger: aus der Mediathek, sonst gestreamt, falls der Server das erlaubt.
    private Track? FromRemote(RemoteSong song)
    {
        if (index.TryGetValue(song.Id, out var own)) return own with { };
        if (song.Entry() is not { } entry) return null;
        if (Known(entry) is { } copy) return copy with { };
        return server is { LibraryOnly: false } && !offlineMode ? entry.ToTrack() : null;
    }

    // Gemeldete Titel hier abspielen, ab dem Eintrag at an der Stelle position. false: Nichts davon geht hier.
    private bool PlayRemote(RemoteSong[] songs, int at, double position)
    {
        var (tracks, first, exact) = Device.Received(songs, at, FromRemote);
        if (first == null) { Message(Notice, Lang.T("Davon lässt sich hier nichts abspielen.")); return false; }
        queue.Set(tracks, first, keepOrder: true);
        playSource = null;
        StartTrack(first, exact ? position : 0);
        return true;
    }
}
