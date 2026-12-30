using Microsoft.UI.Xaml;
using Windows.Media;
using Windows.Media.Playback;

namespace JellycloudMusic;

// Die Mediensteuerung von Windows (Kachel, Sperrbildschirm, Medientasten). Für den eigenen Titel füllt Windows sie
// selbst. Läuft die Musik auf einem anderen Gerät, füllt die App sie mit dessen Titel und reicht die Knöpfe dorthin
// weiter. Ohne Titel ist sie aus, sonst stünde dort nur die Kennung der App.
public sealed partial class MainWindow
{
    private enum MediaTile { Off, Own, There }
    private MediaTile? mediaTile;
    private string tileKey = "";

    // Jeder der beiden Player hat seine eigene Steuerung; eingeschaltet ist nur die des laufenden.
    private void WireMediaControls(MediaPlayer source)
    {
        var ui = DispatcherQueue;
        var system = source.SystemMediaTransportControls;
        // Beide melden sich auf einem fremden Faden.
        system.ButtonPressed += (_, args) =>
        {
            var button = args.Button;
            ui.TryEnqueue(() => PressThere(button));
        };
        system.PlaybackPositionChangeRequested += (_, args) =>
        {
            var at = args.RequestedPlaybackPosition.TotalSeconds;
            ui.TryEnqueue(() => { if (!closed && mediaTile == MediaTile.There && mirror != null) Position.Value = at; });
        };
    }

    // Die Knöpfe, solange die Kachel das andere Gerät zeigt; für den eigenen Titel nimmt Windows sie selbst an.
    private void PressThere(SystemMediaTransportControlsButton button)
    {
        if (closed || mediaTile != MediaTile.There || mirror is not { } clock) return;
        if (button == SystemMediaTransportControlsButton.Next) BarSkip(1);
        else if (button == SystemMediaTransportControlsButton.Previous) BarSkip(-1);
        else if (button == SystemMediaTransportControlsButton.Play && clock.Paused
            || button == SystemMediaTransportControlsButton.Pause && !clock.Paused) BarToggle(this, new RoutedEventArgs());
    }

    private void SyncMediaControls()
    {
        if (closed) return;
        // Ein Gerät, das schon beim Zeigen pausiert war, zählt nicht: Die Medientasten meinen dann diesen PC.
        if (mirror is { Active: true }) ShowThereControls();
        // Während ein Titel lädt, bleibt die Kachel, wie sie ist, außer sie zeigt noch das andere Gerät.
        else if (loading == null || mediaTile == MediaTile.There) SetMediaTile(media != null ? MediaTile.Own : MediaTile.Off);
    }

    private void SetMediaTile(MediaTile next)
    {
        if (mediaTile == next) return;
        var was = mediaTile;
        mediaTile = next;
        var system = player.SystemMediaTransportControls;
        if (next != MediaTile.Own) player.CommandManager.IsEnabled = false;
        if (was == MediaTile.There)
        {
            system.DisplayUpdater.ClearAll();
            system.DisplayUpdater.Update();
            system.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties());
            tileKey = "";
        }
        system.IsEnabled = next != MediaTile.Off;
        if (next != MediaTile.Own) return;
        player.CommandManager.IsEnabled = true;
        // Nach einem anderen Gerät stehen wieder die eigenen Angaben da.
        if (player.Source is MediaPlaybackItem item) item.ApplyDisplayProperties(item.GetDisplayProperties());
    }

    private void ShowThereControls()
    {
        if (mirror is not { } clock) return;
        var song = clock.Session.Track;
        var system = player.SystemMediaTransportControls;
        if (mediaTile != MediaTile.There)
        {
            SetMediaTile(MediaTile.There);
            system.IsPlayEnabled = system.IsPauseEnabled = system.IsNextEnabled = system.IsPreviousEnabled = true;
        }
        system.PlaybackStatus = clock.Paused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Playing;
        var duration = TimeSpan.FromSeconds(song.Duration);
        system.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            Position = TimeSpan.FromSeconds(Math.Floor(clock.Position(DateTime.UtcNow))), EndTime = duration, MaxSeekTime = duration
        });
        if (tileKey == mirrorKey) return;
        tileKey = mirrorKey;
        var updater = system.DisplayUpdater;
        updater.ClearAll();
        updater.Type = MediaPlaybackType.Music;
        updater.MusicProperties.Title = TitleOf(song);
        updater.MusicProperties.Artist = song.Artist;
        updater.MusicProperties.AlbumTitle = song.Album;
        updater.Update();
        ShowThereThumbnail(mirrorTrack ?? (song.Cover == null ? null : song.Display()), tileKey);
    }

    private async void ShowThereThumbnail(JellycloudMusic.Core.Track? track, string key)
    {
        if (track == null) return;
        try
        {
            var image = await SystemCover(track);
            if (image == null || closed || mediaTile != MediaTile.There || tileKey != key) return;
            var updater = player.SystemMediaTransportControls.DisplayUpdater;
            updater.Thumbnail = image;
            updater.Update();
        }
        catch { /* Die Steuerung braucht kein Bild. */ }
    }
}
