using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace JellycloudMusic;

// Der große Player, während die Musik auf einem anderen Gerät läuft: Cover, Titel und Steuerung dafür. Liedtext und
// Warteschlange gehören nicht dazu. Die Werte kommen aus derselben Uhr wie die der Leiste (Ui/Mirror.cs).
public sealed partial class MainWindow
{
    private string thereCover = "";

    // Beim Öffnen und bei jedem neuen Titel.
    private void DisplayThere()
    {
        if (mirror is not { } clock) return;
        var song = clock.Session.Track;
        // Auch Titel, die sich hier nicht abspielen lassen, werden gezeigt.
        var shown = mirrorTrack ?? song.Display();
        ThereTitle.Content = TitleOf(song);
        ThereArtist.Content = song.Artist;
        // Ein unbekannter Titel führt weder zum Album noch zum Künstler.
        ThereTitle.IsHitTestVisible = ThereArtist.IsHitTestVisible = mirrorTrack != null;
        ThereTitle.IsTabStop = ThereArtist.IsTabStop = mirrorTrack != null;
        if (mirrorTrack == null && shown.CoverUrl == null) Drop(ThereImage);
        else
        {
            // Ein anderes Stück nimmt nicht das Bild des vorigen mit.
            if (thereCover != mirrorKey) Drop(ThereImage);
            ShowCover(ThereImage, shown);
        }
        thereCover = mirrorKey;
        ShowCover(Backdrop, shown);
        Backdrop.Opacity = .42;
        ShowVideo();
        ShowThere();
    }

    // Jeden Takt: Stand, Restzeit, Wiedergabe oder Pause, Lautstärke und Gerät.
    private void ShowThere()
    {
        if (page != "Player" || mirror is not { } clock) return;
        var duration = clock.Session.Track.Duration;
        var position = clock.Position(DateTime.UtcNow);
        var was = mirrorUpdating;
        mirrorUpdating = true;
        TherePosition.IsEnabled = duration > 0;
        TherePosition.Maximum = Math.Max(1, duration);
        if (!remoteSeek.IsEnabled)
        {
            // Ohne Länge, etwa beim Radio, bleibt der Regler leer am Anfang.
            TherePosition.Value = duration > 0 ? position : 0;
            ShowThereTime(position);
        }
        ThereVolumeRow.Visibility = V(clock.Volume != null);
        if (clock.Volume is { } level && !remoteLevel.IsEnabled) ThereVolume.Value = level * 100;
        mirrorUpdating = was;
        ThereSpeaker.Glyph = Speaker.Glyph;
        var glyph = clock.Paused ? "\uF5B0" : "\uF8AE";
        if (TherePlayIcon.Glyph != glyph)
        {
            TherePlayIcon.Glyph = glyph;
            TherePlayIcon.Margin = new Thickness(clock.Paused ? 3 : 0, 0, 0, 0);
            Motion.Pop(TherePlayIcon);
        }
        var where = (clock.Active ? "Wiedergabe über " : "Pausiert auf ") + clock.Session.ShownName;
        if (ThereDeviceName.Text != where)
        {
            ThereDeviceName.Text = where;
            Label(ThereDevice, where + " · Geräte öffnen");
        }
        SizeThereArt();
    }

    private void ShowThereTime(double position)
    {
        var duration = mirror?.Session.Track.Duration ?? 0;
        ThereElapsed.Text = Track.Clock(position);
        ThereLeft.Text = duration > 0 ? "−" + Track.Clock(Math.Max(0, duration - position)) : "";
    }

    private void SizeThere(object sender, SizeChangedEventArgs e) => SizeThereArt();

    // Das Cover nimmt, was die Steuerung darunter übrig lässt; angehalten ist es etwas kleiner.
    private void SizeThereArt()
    {
        var width = ThereStage.ActualWidth;
        var height = ThereStage.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var rest = ThereVolumeRow.Visibility == Visibility.Visible ? 330 : 286;
        var side = Math.Round(Math.Clamp(Math.Min(width - 40, height - rest), 80, 460));
        var inset = mirror is { Paused: true } ? Math.Round(side * .06) : 0;
        var column = Math.Min(Math.Max(side, 420), width);
        if (ThereColumn.Width != column) ThereColumn.Width = column;
        if (ThereArt.Width == side - 2 * inset) return;
        ThereArt.Width = ThereArt.Height = side - 2 * inset;
        ThereArt.Margin = new Thickness(inset);
    }

    // Beide Regler gehen über die der Leiste; so wirkt und sendet alles nur an einer Stelle.
    private void SeekThere(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (mirrorUpdating || updating || mirror == null) return;
        ShowThereTime(e.NewValue);
        Position.Value = e.NewValue;
    }

    private void ThereVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (mirrorUpdating || mirror == null) return;
        RemoteVolume.Value = e.NewValue;
        ThereSpeaker.Glyph = Speaker.Glyph;
    }
}
