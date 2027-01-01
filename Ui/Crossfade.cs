using JellycloudMusic.Core;
using Windows.Foundation.Collections;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace JellycloudMusic;

// Titel überblenden. Kurz vor dem Ende liegt der nächste Titel im zweiten Player bereit; beim Start der Blende tauschen
// beide die Rollen. „Der Player“ ist damit immer der des angezeigten Titels, der andere klingt nur noch aus.
public sealed partial class MainWindow
{
    // Ein Player mit eigenem Effekt zum Angleichen: Beide Titel haben ihre eigene Verstärkung.
    private sealed class Deck
    {
        public readonly MediaPlayer Player = new();
        public readonly PropertySet Levels = new();
        // Der Effekt hängt nur am Player, solange angeglichen oder der Klang geregelt wird.
        public bool Leveling;
        public Track? Track;
    }

    // Der nächste Titel, während er sich im zweiten Player bereit macht.
    private sealed class Upcoming(Track queued, CancellationTokenSource stop) : IDisposable
    {
        public readonly Track Queued = queued;
        public readonly CancellationTokenSource Stop = stop;
        public Track Track = queued;
        public MediaSource? Media;
        public IRandomAccessStream? Buffer;
        public MediaRelay? Relay;
        public (CacheWriter Writer, Downtify Api, Uri Source)? Keeping;
        public string? Cached;
        public MediaPlaybackItem? Item;
        public bool Ready;

        public void Dispose()
        {
            Stop.Cancel();
            Stop.Dispose();
            Media?.Dispose();
            Buffer?.Dispose();
            Relay?.Dispose();
        }
    }

    // Was zur auslaufenden Quelle gehört und erst nach der Blende gehen darf.
    private sealed record Leaving(MediaSource? Media, IRandomAccessStream? Buffer, MediaRelay? Relay) : IDisposable
    {
        public void Dispose()
        {
            Media?.Dispose();
            Buffer?.Dispose();
            Relay?.Dispose();
        }
    }

    // So viele Sekunden vor der Blende macht sich der nächste Titel bereit.
    private const double FadeLead = 15;

    private Deck deck = new();
    private Deck? spare;
    private Upcoming? upcoming;
    // Gesetzt, solange beide Titel zu hören sind.
    private Leaving? leaving;
    private readonly System.Diagnostics.Stopwatch fadeClock = new();
    private double fadeLength;
    // Läuft nur kurz vor und während der Blende, der Anzeige-Takt wäre dafür zu grob.
    private readonly Microsoft.UI.Xaml.DispatcherTimer fader = new() { Interval = TimeSpan.FromMilliseconds(30) };
    // Der Regler, 0 bis 1. In der Blende bekommt jeder Player nur seinen Anteil davon.
    private double level = .7;

    private MediaPlayer player => deck.Player;

    private Deck SecondDeck()
    {
        if (spare != null) return spare;
        var other = new Deck();
        // Er meldet sich erst bei Windows, wenn er die Rolle übernimmt.
        other.Player.CommandManager.IsEnabled = false;
        other.Player.SystemMediaTransportControls.IsEnabled = false;
        if (deck.Levels.ContainsKey("report")) other.Levels["report"] = true;
        Wire(other);
        return spare = other;
    }

    private void ApplyVolume()
    {
        if (leaving == null || spare == null) { player.Volume = level; return; }
        var (old, now) = Fade.Gains(fadeClock.Elapsed.TotalSeconds / fadeLength);
        player.Volume = level * now;
        spare.Player.IsMuted = player.IsMuted;
        spare.Player.Volume = level * old;
    }

    // Jede Pause beendet auch eine laufende Blende.
    private void PausePlayback()
    {
        EndFade();
        player.Pause();
    }

    private double Left => player.PlaybackSession.NaturalDuration.TotalSeconds - player.PlaybackSession.Position.TotalSeconds;

    // Der Titel, in den der laufende gleich übergehen soll; null: Es wechselt wie ohne Blende.
    private Track? FadeTo()
    {
        var fade = settings.Crossfade;
        if (fade <= 0 || closed || media == null || loading != null || mirror != null || clip != null || radio != null
            || repeatMode == 2 || sleepAfterTrack || queue.Current == null
            || queue.Peek(1, repeatMode == 1) is not { } next || next.Id == "radio:live" || ClipFor(next) != null) return null;
        return Fade.Fits(fade, player.PlaybackSession.NaturalDuration.TotalSeconds)
            && (next.Duration <= 0 || Fade.Fits(fade, next.Duration)) ? next : null;
    }

    // Mit jedem Anzeige-Takt: rechtzeitig bereitlegen und kurz vor der Blende genau hinsehen.
    private void WatchCrossfade()
    {
        if (leaving != null) return;
        if (FadeTo() is not { } next) { DropUpcoming(); return; }
        if (upcoming != null && upcoming.Queued.Id != next.Id) DropUpcoming();
        var left = Left;
        if (left > settings.Crossfade + FadeLead) return;
        if (upcoming == null) Prepare(next);
        else if (upcoming.Ready && Playing && left <= settings.Crossfade + 1) fader.Start();
    }

    private void FadeStep()
    {
        if (leaving != null)
        {
            if (fadeClock.Elapsed.TotalSeconds >= fadeLength) EndFade();
            else ApplyVolume();
            return;
        }
        var left = Left;
        if (upcoming is not { Ready: true } || !Playing || FadeTo()?.Id != upcoming.Queued.Id
            || left > settings.Crossfade + 2 || left < .2) { fader.Stop(); return; }
        if (left <= settings.Crossfade) StartFade(Math.Min(settings.Crossfade, left));
    }

    private async void Prepare(Track queued)
    {
        // Was der Server inzwischen hat, kommt von dort. Ein Titel aus dem Netz, der noch nirgends liegt, ist nicht
        // bereit: Er wechselt wie bisher.
        var track = queued.Stream is { } wanted && Known(wanted) is { } here ? here : queued;
        var path = track.LocalPath ?? offline?.Find(track);
        if (path == null && Cached(track) == null && (track.Stream != null || server == null)) return;
        var next = upcoming = new Upcoming(queued, CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) { Track = track };
        var ct = next.Stop.Token;
        try
        {
            if (path != null)
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                ct.ThrowIfCancellationRequested();
                next.Media = MediaSource.CreateFromStorageFile(file);
            }
            else if (await Stored(track) is { } saved)
            {
                ct.ThrowIfCancellationRequested();
                next.Media = MediaSource.CreateFromStorageFile(saved);
                next.Cached = saved.Path;
            }
            else if (Economize(track) && server is { } thrifty && await Economical(thrifty, track, ct) is { } small)
            {
                (next.Relay, next.Keeping, next.Cached, next.Buffer) = (small.Relay, small.Keeping, small.Cached, small.Buffer);
                next.Media = small.Media;
                ct.ThrowIfCancellationRequested();
            }
            else if (track.Stream == null && server is { CanSign: true } signing)
            {
                var url = await signing.StreamAsync(track, ct);
                ct.ThrowIfCancellationRequested();
                var way = Through(signing, track, url);
                (next.Relay, next.Keeping) = (way.Relay, way.Keeping);
                next.Media = MediaSource.CreateFromUri(way.Address);
            }
            else if (track.Stream == null && server is { } source)
            {
                var audio = await source.AudioAsync(track, ct);
                ct.ThrowIfCancellationRequested();
                Keep(track, audio.Type, audio.Bytes);
                next.Buffer = new MemoryStream(audio.Bytes).AsRandomAccessStream();
                next.Media = MediaSource.CreateFromStream(next.Buffer, audio.Type);
            }
            else return;
            var other = SecondDeck();
            next.Item = PlaybackItem(next.Media, track);
            if (settings.NormalizeVolume) _ = Measure(track);
            LevelNext(track, other);
            other.Player.Volume = 0;
            other.Player.Source = next.Item;
        }
        // Dann wechselt es am Ende wie bisher, und dort zeigt sich auch der Grund. Der Eintrag bleibt stehen, damit nicht
        // jeder Takt neu fragt.
        catch (Exception) { }
    }

    private void UpcomingOpened(Deck other)
    {
        if (other != spare || upcoming is not { Item: not null } next) return;
        var session = other.Player.PlaybackSession;
        if (!Fade.Fits(settings.Crossfade, session.NaturalDuration.TotalSeconds)) return;
        if (next.Track.Podcast is { } episode && session.CanSeek
            && resume.GetValueOrDefault(episode.Id, episode.Played ? 0 : episode.PositionSeconds ?? 0) is var at and > 0)
            session.Position = TimeSpan.FromSeconds(at);
        next.Ready = true;
    }

    private void UpcomingFailed(Deck other)
    {
        if (other == spare && upcoming != null) upcoming.Ready = false;
    }

    private void StartFade(double length)
    {
        if (upcoming is not { Item: { } item, Media: { } source } next || spare is not { } to || queue.Current is not { } ending) return;
        var from = deck;
        var duration = from.Player.PlaybackSession.NaturalDuration.TotalSeconds;
        if (queue.Move(1, repeatMode == 1) is not { } track) return;
        upcoming = null;
        next.Stop.Dispose();
        // Der alte Titel läuft zu Ende, als wäre er ganz gehört.
        FinishKeeping();
        if (ending.Podcast != null) ReportProgress(ending, duration, true);
        // Die Mediensteuerung von Windows zieht mit um.
        SetMediaTile(MediaTile.Off);
        leaving = new(media, audioBuffer, relayed);
        (media, audioBuffer, relayed, keeping, playingCached) = (source, next.Buffer, next.Relay, next.Keeping, next.Cached);
        (deck, spare) = (to, from);
        if (track.Stream != null && next.Track.Stream == null) track = queue.Replace(track, next.Track);
        turn++;
        hold = broke = pausing = false;
        seekAfterOpen = 0;
        similarWait = null;
        fadeLength = length;
        fadeClock.Restart();
        player.IsMuted = from.Player.IsMuted;
        ApplyVolume();
        if (deck.Leveling) deck.Levels["title"] = turn;
        SetMediaTile(MediaTile.Own);
        player.Play();
        Announce(track);
        ShowVideo();
        ShowSystemCover(item, track);
        WishNext();
        MeasureFollowing();
        fader.Start();
    }

    private void EndFade()
    {
        if (leaving == null) return;
        fader.Stop();
        fadeClock.Reset();
        if (spare is { } other)
        {
            other.Player.Pause();
            other.Player.Source = null;
        }
        leaving.Dispose();
        leaving = null;
        ApplyVolume();
    }

    private void DropUpcoming()
    {
        if (upcoming == null) return;
        if (spare != null) spare.Player.Source = null;
        upcoming.Dispose();
        upcoming = null;
    }

    private void StopCrossfade()
    {
        EndFade();
        DropUpcoming();
        fader.Stop();
    }
}
