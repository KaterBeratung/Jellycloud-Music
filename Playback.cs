using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private readonly PlayQueue queue = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private CancellationTokenSource? loading;
    private MediaSource? media;
    private IRandomAccessStream? audioBuffer;
    private MediaRelay? radio;
    private bool updating;
    // Solange die Maustaste auf dem Balken liegt, gehört er der Hand.
    private bool scrubbing;
    private readonly SeekHold seeking = new();
    private double seekAfterOpen;
    // Geladen wird, ohne loszuspielen: Wer pausiert weiterschaltet, bleibt pausiert.
    private bool hold;
    // Der letzte Titel ließ sich nicht abspielen; „Weiter“ versucht den nächsten dann wieder mit Ton.
    private bool broke;

    private static string NoSpeaker => Lang.T("Kein Audioausgabegerät gefunden. Verbinde Lautsprecher oder Kopfhörer und starte die Wiedergabe erneut.");
    private static bool HasSpeaker => !string.IsNullOrEmpty(Windows.Media.Devices.MediaDevice.GetDefaultAudioRenderId(Windows.Media.Devices.AudioDeviceRole.Default));

    private void InitPlayer()
    {
        level = Volume.Value / 100;
        ApplyVolume();
        UpdateHeart();
        Wire(deck);
        timer.Tick += (_, _) => { UpdatePlayer(); WatchCrossfade(); };
        // Der Regler behandelt die Zeiger-Ereignisse selbst, deshalb auch die schon erledigten annehmen.
        Position.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => scrubbing = true), true);
        foreach (var ended in new[] { UIElement.PointerReleasedEvent, UIElement.PointerCanceledEvent, UIElement.PointerCaptureLostEvent })
            Position.AddHandler(ended, new PointerEventHandler((_, _) => scrubbing = false), true);
        // Ging das Loslassen verloren, zeigt es die nächste Bewegung.
        Position.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) => { if (!e.Pointer.IsInContact) scrubbing = false; }), true);
        fader.Tick += (_, _) => FadeStep();
        UpdatePlayer();
    }

    // Beide Player melden sich. Was nicht der laufende sagt, betrifft nur die Blende.
    private void Wire(Deck own)
    {
        var player = own.Player;
        var ui = DispatcherQueue;
        player.MediaOpened += (_,_) => ui.TryEnqueue(() =>
        {
            if (closed) return;
            if (own != deck) { UpcomingOpened(own); return; }
            if (media == null) return;
            if (seekAfterOpen > 0 && player.PlaybackSession.CanSeek)
            { player.PlaybackSession.Position = TimeSpan.FromSeconds(seekAfterOpen); seekAfterOpen = 0; }
            if (queue.Current?.Podcast is not { } ep) return;
            var seconds=resume.GetValueOrDefault(ep.Id,ep.Played ? 0 : ep.PositionSeconds ?? 0);
            if(seconds>0 && player.PlaybackSession.CanSeek)
                player.PlaybackSession.Position=TimeSpan.FromSeconds(seconds);
        });
        player.MediaEnded += (_, _) => ui.TryEnqueue(() =>
        {
            if (closed) return;
            if (own != deck) { EndFade(); return; }
            if (media == null || loading != null) return;
            FinishKeeping();
            if(queue.Current is {Podcast:not null} finished)ReportProgress(finished,player.PlaybackSession.NaturalDuration.TotalSeconds,true);
            if(sleepAfterTrack)
            {
                SleepBox.SelectedIndex = 0;
                Halt();
                Message(Notice, Lang.T("Einschlaf-Timer · Wiedergabe angehalten"));
                return;
            }
            if(repeatMode==2 && queue.Current is { } same)StartTrack(same);
            else if (queue.Move(1, repeatMode==1) is { } next) StartTrack(next);
            // Gleich geht es weiter, sobald die ähnlichen Titel da sind.
            else if (WantsAutoplay) WaitForSimilar(atEnd: true);
            else Halt();
        });
        player.MediaFailed += (_, error) => ui.TryEnqueue(() =>
        {
            if (closed) return;
            if (own != deck) { UpcomingFailed(own); EndFade(); return; }
            if (media == null) return;
            // Taugt die Datei im Zwischenspeicher nicht, geht sie, und der Titel kommt neu vom Server.
            if (playingCached is { } spoiled && HasSpeaker && queue.Current is { } again)
            {
                var at = player.PlaybackSession.Position.TotalSeconds;
                StopSource();
                audioCache.Remove(spoiled);
                StartTrack(again, at, hold);
                return;
            }
            StopSource();
            broke = true;
            // Ohne Tongerät läge es nicht am Vorschlag.
            if (HasSpeaker && SkipUnavailable()) return;
            ShowVideo();
            Message(Notice, !HasSpeaker
                ? NoSpeaker
                : Lang.F("Wiedergabe fehlgeschlagen ({0:X8}). Prüfe Verbindung, Datei und Audiocodec.", error.ExtendedErrorCode?.HResult));
            UpdatePlayer();
        });
        player.CommandManager.NextBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        player.CommandManager.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        player.CommandManager.NextReceived += (_, args) =>
        {
            args.Handled = true;
            ui.TryEnqueue(() => { if (!closed) BarSkip(1); });
        };
        player.CommandManager.PreviousReceived += (_, args) =>
        {
            args.Handled = true;
            ui.TryEnqueue(() => { if (!closed) BarSkip(-1); });
        };
        // Pause und Springen über die Mediensteuerung von Windows erledigt sie selbst; die Blende endet dabei mit.
        player.CommandManager.PauseReceived += (_, _) => ui.TryEnqueue(() => { if (!closed && own == deck) EndFade(); });
        player.PlaybackSession.SeekCompleted += (_, _) => ui.TryEnqueue(() =>
        {
            if (closed || own != deck) return;
            seeking.Done(player.PlaybackSession.Position.TotalSeconds);
            EndFade();
        });
        WireMediaControls(player);
    }

    private void Halt()
    {
        PausePlayback();
        SeekTo(0);
        UpdatePlayer();
    }

    private void StopSource()
    {
        loading?.Cancel();
        loading = null;
        similarWait = null;
        pausing = false;
        seeking.Reset();
        timer.Stop();
        StopCrossfade();
        player.Pause();
        player.Source = null;
        media?.Dispose();
        media = null;
        audioBuffer?.Dispose();
        audioBuffer = null;
        clip?.Dispose();
        clip = null;
        preparing = null;
        radio?.Dispose();
        radio = null;
        LeaveCache();
    }

    // Das Radio läuft ohne Ende: eine Zeile in der Warteschlange, die der Server weiterleitet.
    private void PlayRadio(Downtify api, string title, string artist)
    {
        if (api != server) return;
        var station = new Track("radio:live", title, artist, "Radio", 0);
        queue.Set([station], station);
        playSource = null;
        PlayChosen(station);
    }

    private void ResetPlayer()
    {
        StopSource();
        queue.Set([]);
        playSource = null;
        history = null;
        parked = (-1, []);
        others = [];
        LeaveMirror();
        ShowNothing();
        UpdatePlayer();
    }

    private void ShowNothing()
    {
        SongTitle.Content = Lang.T("Keine Wiedergabe");
        NowArtist.Content = "";
        NowSpark.Visibility = Visibility.Collapsed;
        ShowQuality(null);
        ShowCover(Artwork, null);
    }

    private void ShutdownPlayer()
    {
        StopSource();
        VideoFrame.SetMediaPlayer(null);
        FullFrame.SetMediaPlayer(null);
        player.Dispose();
        spare?.Player.Dispose();
        if (remembered == null) { audioCache.Clear(); pictures.Clear(); }
    }

    private void SelectSong(object sender, ItemClickEventArgs e) => PlayFrom((Track)e.ClickedItem);
    private void PlayVisible(object sender, RoutedEventArgs e)
    {
        if (IsSource(PageKey)) { BarToggle(sender,e); return; }
        var all = Collection();
        if (all.Length == 0) return;
        var tracks = Playable(all);
        PlayFrom(tracks.Length == 0 ? all[0] : tracks[queue.Shuffle ? Random.Shared.Next(tracks.Length) : 0]);
    }

    // Auf Album und Playlist gilt die ganze Sammlung, auch wenn die Suche nur Treffer zeigt; sonst, was zu sehen ist.
    private Track[] Collection() => page == "Detail" && detail != null && IsAlbumOrList(detail)
        ? Sorted(detail.Tracks, CurrentSort) : visible;

    private void PlayFrom(Track track)
    {
        if(track.Podcast is {Filename:null}) {DownloadEpisode(track,true);return;}
        if(page=="Search") NoteSearch();
        queue.Set(Playable(Collection()), track);
        SourceFromPage();
        PlayChosen(queue.Current ?? track);
    }

    private void ShuffleVisible(object sender, RoutedEventArgs e)
    {
        var tracks = Playable(Collection());
        if (tracks.Length == 0) return;
        SetShuffle(true);
        queue.Set(tracks, tracks[Random.Shared.Next(tracks.Length)]);
        SourceFromPage();
        PlayChosen(queue.Current!);
    }

    private void ShowCurrent(Track track)
    {
        // Die Leiste zeigt gerade ein anderes Gerät.
        if (mirror != null) return;
        SongTitle.Content = track.Title;
        NowArtist.Content = track.Artist;
        ShowSuggested();
        ShowQuality(track);
        ShowCover(Artwork, track);
        Motion.Enter(NowText, 10);
    }

    // title: wirklich der vorige Titel (Wischen), auch mitten im laufenden.
    private void Skip(int step, bool title = false)
    {
        if (step < 0 && !title && Rewind()) return;
        // Auch wer am Ende weiterklickt, bekommt Neues statt wieder den ersten Titel. Sind die ähnlichen Titel noch
        // unterwegs, geht es mit ihnen weiter.
        if (step > 0 && queue.Index == queue.Items.Count - 1 && WantsAutoplay) { WaitForSimilar(atEnd: Awaiting && ranOut); return; }
        var paused = Resting;
        if (queue.Move(step, true) is { } track) StartTrack(track, paused: paused);
    }

    // Zurück wie am iPhone, ob Knopf, Taste oder Befehl eines anderen Geräts: Nach den ersten drei Sekunden
    // geht es nur an den Anfang des Titels. Radio hat keinen.
    private bool Rewind()
    {
        // Solange geladen wird, zählt die Stelle, an der es weitergehen soll. Während eines Sprungs gilt dessen Ziel:
        // Wer erst an den Anfang spult und dann zurückgeht, will den vorigen Titel.
        var at = loading != null ? seekAfterOpen : media == null ? 0
            : seeking.Shown(player.PlaybackSession.Position.TotalSeconds, DateTime.UtcNow);
        if (radio != null || at <= 3 || loading == null && !player.PlaybackSession.CanSeek) return false;
        similarWait = null;
        seekAfterOpen = 0;
        if (loading == null) { EndFade(); SeekTo(0); }
        pace.Again();
        UpdatePlayer();
        return true;
    }

    // Steht die Wiedergabe gerade, und soll sie das nach einem Titelwechsel auch?
    private bool Resting => loading != null ? hold : media == null ? !broke
        : player.PlaybackSession.PlaybackState is not (MediaPlaybackState.Playing or MediaPlaybackState.Buffering)
            && (hold || player.PlaybackSession.PlaybackState == MediaPlaybackState.Paused);

    private void Next(object sender, RoutedEventArgs e) => BarSkip(1);
    private void Previous(object sender, RoutedEventArgs e) => BarSkip(-1);

    // Das Video, als das der Titel gerade spielen würde; null: nur Ton.
    private MusicVideo? ClipFor(Track track) => videoMode && page == "Player" ? VideoOf(track) : track.Video;

    // at: Stelle, an der der Titel weiterläuft, etwa nach der Übernahme von einem anderen Gerät.
    private async void StartTrack(Track track, double at = 0, bool paused = false)
    {
        turn++;
        hold = paused;
        broke = false;
        seekAfterOpen = at;
        // Auch wenn die Warteschlange älter ist als der Download: erst in der Mediathek nachsehen.
        if (track.Stream is { } wanted && Known(wanted) is { } here) track = queue.Replace(track, here);
        StopSource();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        loading = request;
        // Wer hier etwas startet, sieht wieder die eigene Leiste.
        LeaveMirror();
        var ct = request.Token;
        Announce(track);
        // Die anderen Geräte erfahren den neuen Titel jetzt, nicht erst mit dem ersten Ton.
        ReportActivity();
        try
        {
            // Liegt er schon im Zwischenspeicher, startet er sofort, ohne beim Server nachzufragen.
            if (track.Stream is { } unknown && Cached(track) == null)
            {
                await FindOnServer([unknown], ct);
                ct.ThrowIfCancellationRequested();
                if (Known(unknown) is { } owned)
                {
                    track = queue.Replace(track, owned);
                    ShowCurrent(track);
                    MarkRows();
                    if (page == "Player") DisplayPlayer();
                    UpdatePlayer();
                }
            }
            // Die Messung läuft neben dem Laden her.
            var measuring = settings.NormalizeVolume ? Measure(track) : Task.CompletedTask;
            if (track.Id == "radio:live")
            {
                if (server is not { } station) return;
                radio = station.OpenRadio();
                media = MediaSource.CreateFromUri(radio.Address);
            }
            else if (ClipFor(track) is { } show && server is { } host)
            {
                // Ohne Tongerät kann der Video-Player von Windows die App einfrieren, statt einen Fehler zu melden.
                if (!HasSpeaker) { Message(Notice, NoSpeaker); ShowVideo(); return; }
                if (show.Path.StartsWith("api/music-video/preview", StringComparison.Ordinal))
                {
                    // Der Server holt eine Vorschau erst ganz. Erst danach bekommt der Player die Adresse, damit er nicht
                    // in eine Zeitgrenze läuft und eine Absage des Servers im Klartext ankommt.
                    preparing = System.Diagnostics.Stopwatch.StartNew();
                    timer.Start();
                    ShowVideo();
                    await host.Prepare(show.Path, ct);
                    ct.ThrowIfCancellationRequested();
                    preparing = null;
                }
                clip = host.OpenMedia(show.Path);
                media = MediaSource.CreateFromUri(clip.Address);
            }
            else if ((track.LocalPath ?? offline?.Find(track)) is { } path)
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                ct.ThrowIfCancellationRequested();
                media = MediaSource.CreateFromStorageFile(file);
            }
            else if (await Stored(track) is { } saved)
            {
                ct.ThrowIfCancellationRequested();
                media = MediaSource.CreateFromStorageFile(saved);
                playingCached = saved.Path;
            }
            else if (track.Stream is { } entry && server is { } source)
            {
                Message(Notice, Lang.T("Wird vom Server vorbereitet · ") + track.Title);
                // Solange der Player wartet, holt nichts anderes; diesen Titel holt er selbst.
                using var waiting = Ahead.Hold();
                Ahead.Tried(entry);
                var video = await source.ResolveVideo(entry, ct);
                var audio = await source.StreamedAudioAsync(video, entry.Duration, ct);
                ct.ThrowIfCancellationRequested();
                Keep(track, audio.Type, audio.Bytes);
                audioBuffer = new MemoryStream(audio.Bytes).AsRandomAccessStream();
                media = MediaSource.CreateFromStream(audioBuffer, audio.Type);
                Message(Notice);
            }
            else if (Economize(track) && server is { } thrifty && await Economical(thrifty, track, ct) is { } small)
            {
                (relayed, keeping, playingCached, audioBuffer) = (small.Relay, small.Keeping, small.Cached, small.Buffer);
                media = small.Media;
                ct.ThrowIfCancellationRequested();
            }
            else if (server?.CanSign == true)
            {
                var url = await server.StreamAsync(track, ct);
                ct.ThrowIfCancellationRequested();
                var way = Through(server, track, url);
                (relayed, keeping) = (way.Relay, way.Keeping);
                media = MediaSource.CreateFromUri(way.Address);
            }
            else if (server != null)
            {
                var audio = await server.AudioAsync(track, ct);
                ct.ThrowIfCancellationRequested();
                Keep(track, audio.Type, audio.Bytes);
                audioBuffer = new MemoryStream(audio.Bytes).AsRandomAccessStream();
                media = MediaSource.CreateFromStream(audioBuffer, audio.Type);
            }
            else return;
            ShowVideo();
            var item = PlaybackItem(media, track);
            // Noch nie gemessen: kurz auf die Antwort warten, damit die Lautstärke ab dem ersten Ton stimmt.
            if (settings.NormalizeVolume && !measuring.IsCompleted && !Loudnesses.Tracks.ContainsKey(track.Id))
            {
                await Task.WhenAny(measuring, Task.Delay(250, ct));
                ct.ThrowIfCancellationRequested();
            }
            LevelNext(track);
            // Vor der Quelle, damit Windows Titel und Interpret gleich übernimmt.
            SetMediaTile(MediaTile.Own);
            player.Source = item;
            if (!hold) player.Play();
            timer.Start();
            ShowSystemCover(item, track);
            WishNext();
            MeasureFollowing();
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return;
            StopSource();
            broke = true;
            // Eine abgelaufene Anmeldung träfe den nächsten genauso.
            if (ex is not (HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized }
                or ApiException { Status: System.Net.HttpStatusCode.Unauthorized }) && server?.ServerChanged != true && SkipUnavailable()) return;
            ShowVideo();
            HandleError(ex);
        }
        finally
        {
            if (loading == request) loading = null;
            if (!closed) UpdatePlayer();
        }
    }

    // Ein neuer Titel ist dran, ob frisch gestartet oder eingeblendet: Leiste, Listen und Zählung ziehen nach.
    private void Announce(Track track)
    {
        BeginReport();
        // Beim Wiederholen gehört ein gespielter ähnlicher Titel nicht zur Liste.
        if (repeatMode != 0) queue.DropAutoplay();
        ShowCurrent(track);
        SelectRunning();
        MarkRows();
        if(page=="Player")DisplayPlayer();
        Message(Notice);
        UpdatePlayer();
        KeepAutoplay();
    }

    private static MediaPlaybackItem PlaybackItem(MediaSource source, Track track)
    {
        var item = new MediaPlaybackItem(source);
        var info = item.GetDisplayProperties();
        info.Type = Windows.Media.MediaPlaybackType.Music;
        info.MusicProperties.Title = track.Title;
        info.MusicProperties.Artist = track.Artist;
        info.MusicProperties.AlbumTitle = track.Album;
        item.ApplyDisplayProperties(info);
        return item;
    }

    // Der folgende Titel steht dann schon fest.
    private void MeasureFollowing()
    {
        if (settings.NormalizeVolume && queue.Index + 1 < queue.Items.Count && queue.Items[queue.Index + 1] is var next
            && !Loudnesses.Tracks.ContainsKey(next.Id)) _ = Measure(next);
    }

    // Cover für die Mediensteuerung von Windows (Lautstärke-Anzeige und Sperrbildschirm).
    private async Task<RandomAccessStreamReference?> SystemCover(Track track)
    {
        if (track.CoverUrl is { } url) return RandomAccessStreamReference.CreateFromUri(new Uri(url));
        if (track.LocalPath != null && offline?.Cover(track) is { } kept)
            return RandomAccessStreamReference.CreateFromFile(await StorageFile.GetFileFromPathAsync(kept));
        if (track.LocalPath is { } path)
            return RandomAccessStreamReference.CreateFromStream(await (await StorageFile.GetFileFromPathAsync(path))
                .GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.MusicView, 300));
        if (!track.HasCover || server is not { } api) return null;
        // Windows liest das Bild aus einem anderen Prozess; dafür braucht es einen eigenen Speicherstrom von Windows.
        var (bytes, _) = await CoverPicture(api, track, 300, lifetime.Token);
        var memory = new InMemoryRandomAccessStream();
        await memory.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes));
        memory.Seek(0);
        return RandomAccessStreamReference.CreateFromStream(memory);
    }

    private async void ShowSystemCover(MediaPlaybackItem item, Track track)
    {
        try
        {
            var image = await SystemCover(track);
            if (image == null || closed || media == null || queue.Current?.Id != track.Id) return;
            var info = item.GetDisplayProperties();
            info.Thumbnail = image;
            item.ApplyDisplayProperties(info);
        }
        catch { /* Die Wiedergabe braucht kein Bild. */ }
    }

    private void Toggle(object sender, RoutedEventArgs e)
    {
        // Wartet das Ende auf ähnliche Titel, heißt ein Druck: anhalten.
        if (Awaiting && ranOut) { StopWaiting(); return; }
        // Beim pausierten Weiterschalten heißt ein Druck während des Ladens: doch gleich abspielen.
        if (loading != null) { if (hold) hold = false; else StopSource(); UpdatePlayer(); return; }
        if (media == null)
        {
            if (queue.Current is { } track) StartTrack(track, seekAfterOpen);
            else if(queue.Items.Count>0)StartTrack(queue.Pick(0)); else PlayVisible(sender, e);
        }
        // In der Blende öffnet der neue Player womöglich noch: Auch dann heißt ein Druck anhalten.
        else if (player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing || leaving != null) PausePlayback();
        else { pausing = hold = false; player.Play(); }
        UpdatePlayer();
    }

    private void UpdatePlayer()
    {
        var session = player.PlaybackSession;
        var duration = media == null || radio != null ? 0 : session.NaturalDuration.TotalSeconds;
        if (VideoBox.Visibility == Visibility.Visible) UpdateVideoWait();
        var position = media == null ? 0 : session.Position.TotalSeconds;
        Observe(position,duration);
        if (mirror != null && LocalPlays) { LeaveMirror(); return; }
        KeepSuggestions();
        if (Shown?.Id != heartId) UpdateHeart();
        if (mirror != null)
        {
            ShowMirror();
            TrackState();
            ShowTaskbar();
            ShowDiscord();
            return;
        }
        ExpandButton.IsEnabled=QueueButton.IsEnabled=queue.Current!=null;
        PreviousButton.IsEnabled=NextButton.IsEnabled=queue.Items.Count>0;
        updating = true;
        Position.IsEnabled = duration > 0 && session.CanSeek;
        Position.Maximum = Math.Max(1, duration);
        // Während ein Sprung läuft, gilt die gewählte Stelle; beim Ziehen schreibt hier niemand hinein.
        var shownAt = media == null ? 0 : seeking.Shown(position, DateTime.UtcNow);
        if (!scrubbing) Position.Value = shownAt;
        updating = false;
        if (!scrubbing) Elapsed.Text = Track.Clock(shownAt);
        Total.Text = Track.Clock(duration);
        var shown = PlayIcon.Glyph;
        PlayIcon.Glyph = loading != null && !hold || Awaiting && ranOut ? "\uE71A" : media != null &&
            (session.PlaybackState == MediaPlaybackState.Playing || leaving != null) ? "\uF8AE" : "\uF5B0";
        PlayIcon.Margin = new Thickness(PlayIcon.Glyph == "\uF5B0" ? 2 : 0, 0, 0, 0);
        if (shown != PlayIcon.Glyph) Motion.Pop(PlayIcon);
        SyncMediaControls();
        TrackState();
        ShowTaskbar();
        ShowDiscord();
    }

    private void Seek(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (updating) return;
        if (mirror is { } clock)
        {
            clock.Seek(e.NewValue, DateTime.UtcNow);
            Elapsed.Text = Track.Clock(e.NewValue);
            remoteSeek.Stop();
            remoteSeek.Start();
        }
        else if (media != null && player.PlaybackSession.CanSeek)
        {
            // Wer zurückspult, wartet nicht mehr auf den nächsten.
            similarWait = null;
            EndFade();
            Elapsed.Text = Track.Clock(e.NewValue);
            SeekTo(e.NewValue);
        }
    }

    // Jeder Sprung im eigenen Titel läuft hier durch, damit die Leiste nicht zurückfällt.
    private void SeekTo(double seconds)
    {
        seeking.Start(Math.Max(0, seconds), DateTime.UtcNow);
        player.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Max(0, seconds));
    }

    private void Mute(object sender, RoutedEventArgs e)
    {
        if (mirror != null) { MuteThere(); return; }
        player.IsMuted = !player.IsMuted;
        ApplyVolume();
        ShowSpeaker();
    }

    private void VolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        level = e.NewValue / 100;
        player.IsMuted = false;
        ApplyVolume();
        // Kommt die Lautstärke als Befehl, während die Leiste ein anderes Gerät zeigt, bleibt dessen Zeichen stehen.
        if (Speaker != null && mirror == null) ShowSpeaker();
    }

    // Was vom Drehen noch keinen ganzen Schritt ergeben hat.
    private double wheelRest;

    // Mausrad über einem der beiden Lautstärkeregler: eine Raste sind 5 Prozent. Ein Touchpad schickt viele
    // kleine Drehungen, sie sammeln sich bis zu ganzen Prozent.
    private void VolumeWheel(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var slider = (Slider)sender;
        TurnVolume(slider, e.GetCurrentPoint(slider).Properties.MouseWheelDelta);
        // Das Rad gehört hier dem Regler, darunter scrollt nichts mit.
        e.Handled = true;
    }

    private void TurnVolume(Slider slider, int delta)
    {
        var turned = delta / 120.0 * 5;
        if (Math.Sign(turned) != Math.Sign(wheelRest)) wheelRest = 0;
        wheelRest += turned;
        var step = Math.Truncate(wheelRest);
        wheelRest -= step;
        if (step != 0) slider.Value = Math.Clamp(Math.Round(slider.Value) + step, slider.Minimum, slider.Maximum);
    }
}
