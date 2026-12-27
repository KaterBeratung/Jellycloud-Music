using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private readonly MediaPlayer player = new();
    private readonly PlayQueue queue = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private CancellationTokenSource? loading;
    private MediaSource? media;
    private IRandomAccessStream? audioBuffer;
    private bool updating;

    private void InitPlayer()
    {
        player.Volume = Volume.Value / 100;
        var ui = DispatcherQueue;
        UpdateHeart();
        player.MediaOpened += (_,_) => ui.TryEnqueue(() =>
        {
            if (closed || media == null || queue.Current?.Podcast is not { } ep) return;
            var seconds=resume.GetValueOrDefault(ep.Id,ep.Played ? 0 : ep.PositionSeconds ?? 0);
            if(seconds>0 && player.PlaybackSession.CanSeek)
                player.PlaybackSession.Position=TimeSpan.FromSeconds(seconds);
        });
        player.MediaEnded += (_, _) => ui.TryEnqueue(() =>
        {
            if (closed || media == null || loading != null) return;
            if(queue.Current is {Podcast:not null} finished)ReportProgress(finished,player.PlaybackSession.NaturalDuration.TotalSeconds,true);
            if(repeatMode==2 && queue.Current is { } same)StartTrack(same);
            else if (queue.Move(1, repeatMode==1) is { } next) StartTrack(next);
            else { player.Pause(); player.PlaybackSession.Position = TimeSpan.Zero; UpdatePlayer(); }
        });
        player.MediaFailed += (_, error) => ui.TryEnqueue(() =>
        {
            if (closed || media == null) return;
            StopSource();
            var id = Windows.Media.Devices.MediaDevice.GetDefaultAudioRenderId(Windows.Media.Devices.AudioDeviceRole.Default);
            Message(Notice, string.IsNullOrEmpty(id)
                ? "Kein Audioausgabegerät gefunden. Verbinde Lautsprecher oder Kopfhörer und starte den Titel erneut."
                : $"Wiedergabe fehlgeschlagen ({error.ExtendedErrorCode?.HResult:X8}). Prüfe Verbindung, Datei und Audiocodec.");
            UpdatePlayer();
        });
        player.CommandManager.NextBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        player.CommandManager.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        player.CommandManager.NextReceived += (_, args) =>
        {
            args.Handled = true;
            ui.TryEnqueue(() => { if (!closed) Skip(1); });
        };
        player.CommandManager.PreviousReceived += (_, args) =>
        {
            args.Handled = true;
            ui.TryEnqueue(() => { if (!closed) Skip(-1); });
        };
        timer.Tick += (_, _) => UpdatePlayer();
        UpdatePlayer();
    }

    private void StopSource()
    {
        loading?.Cancel();
        loading = null;
        timer.Stop();
        player.Pause();
        player.Source = null;
        media?.Dispose();
        media = null;
        audioBuffer?.Dispose();
        audioBuffer = null;
    }

    private void ResetPlayer()
    {
        StopSource();
        queue.Set([]);
        SongTitle.Text = "Keine Wiedergabe";
        NowArtist.Text = "";
        ShowCover(Artwork, null);
        UpdatePlayer();
    }

    private void ShutdownPlayer()
    {
        StopSource();
        player.Dispose();
    }

    private void SelectSong(object sender, ItemClickEventArgs e) => PlayFrom((Track)e.ClickedItem);
    private void PlayVisible(object sender, RoutedEventArgs e)
    {
        if (visible.Length > 0) PlayFrom(visible.FirstOrDefault(t => t.Podcast==null || t.Podcast.Filename!=null) ?? visible[0]);
    }

    private void PlayFrom(Track track)
    {
        if(track.Podcast is {Filename:null}) {DownloadEpisode(track,true);return;}
        queue.Set(visible.Where(t=>t.Podcast==null || t.Podcast.Filename!=null), track);
        StartTrack(track);
    }

    private void Skip(int step)
    {
        if (queue.Move(step, true) is { } track) StartTrack(track);
    }

    private void Next(object sender, RoutedEventArgs e) => Skip(1);
    private void Previous(object sender, RoutedEventArgs e) => Skip(-1);

    private async void StartTrack(Track track)
    {
        StopSource();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        loading = request;
        BeginReport();
        var ct = request.Token;
        SongTitle.Text = track.Title;
        NowArtist.Text = track.Artist;
        Songs.SelectedItem = track;
        ShowCover(Artwork, track);
        if(page=="Player")DisplayPlayer();
        Message(Notice);
        UpdatePlayer();
        try
        {
            if ((track.LocalPath ?? offline?.Find(track)) is { } path)
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                ct.ThrowIfCancellationRequested();
                media = MediaSource.CreateFromStorageFile(file);
            }
            else if (server?.CanSign == true)
            {
                var url = await server.StreamAsync(track, ct);
                ct.ThrowIfCancellationRequested();
                media = MediaSource.CreateFromUri(url);
            }
            else if (server != null)
            {
                var audio = await server.AudioAsync(track, ct);
                ct.ThrowIfCancellationRequested();
                audioBuffer = new MemoryStream(audio.Bytes).AsRandomAccessStream();
                media = MediaSource.CreateFromStream(audioBuffer, audio.Type);
            }
            else return;
            var item = new MediaPlaybackItem(media);
            var info = item.GetDisplayProperties();
            info.Type = Windows.Media.MediaPlaybackType.Music;
            info.MusicProperties.Title = track.Title;
            info.MusicProperties.Artist = track.Artist;
            info.MusicProperties.AlbumTitle = track.Album;
            item.ApplyDisplayProperties(info);
            player.Source = item;
            player.Play();
            timer.Start();
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return;
            StopSource();
            HandleError(ex);
        }
        finally
        {
            if (loading == request) loading = null;
            if (!closed) UpdatePlayer();
        }
    }

    private void Toggle(object sender, RoutedEventArgs e)
    {
        if (loading != null) { StopSource(); UpdatePlayer(); return; }
        if (media == null)
        {
            if (queue.Current is { } track) StartTrack(track);
            else if(queue.Items.Count>0)StartTrack(queue.Pick(0)); else PlayVisible(sender, e);
        }
        else if (player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing) player.Pause();
        else player.Play();
        UpdatePlayer();
    }

    private void UpdatePlayer()
    {
        var session = player.PlaybackSession;
        var duration = media == null ? 0 : session.NaturalDuration.TotalSeconds;
        var position = media == null ? 0 : session.Position.TotalSeconds;
        Observe(position,duration);
        if (queue.Current?.Id != heartId) UpdateHeart();
        ExpandButton.IsEnabled=QueueButton.IsEnabled=queue.Current!=null;
        PreviousButton.IsEnabled=NextButton.IsEnabled=queue.Items.Count>0;
        updating = true;
        Position.IsEnabled = duration > 0 && session.CanSeek;
        Position.Maximum = Math.Max(1, duration);
        Position.Value = position;
        updating = false;
        Elapsed.Text = Track.Clock(position);
        Total.Text = Track.Clock(duration);
        PlayIcon.Glyph = loading != null ? "\uE71A" : media != null &&
            session.PlaybackState == MediaPlaybackState.Playing ? "\uE769" : "\uE768";
    }

    private void Seek(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!updating && media != null && player.PlaybackSession.CanSeek)
            player.PlaybackSession.Position = TimeSpan.FromSeconds(e.NewValue);
    }

    private void Mute(object sender, RoutedEventArgs e)
    {
        player.IsMuted = !player.IsMuted;
        Speaker.Glyph = player.IsMuted || player.Volume == 0 ? "\uE74F" : "\uE767";
    }

    private void VolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        player.Volume = e.NewValue / 100;
        player.IsMuted = false;
        if (Speaker != null) Speaker.Glyph = e.NewValue == 0 ? "\uE74F" : "\uE767";
    }
}
