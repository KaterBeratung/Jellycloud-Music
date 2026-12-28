using JellycloudMusic.Core;
using Windows.Media.Playback;

namespace JellycloudMusic;

// Verbindet die Wiedergabe mit dem Discord-Status, solange der Schalter an ist.
public sealed partial class MainWindow
{
    private DiscordPresence? discord;
    private readonly DiscordCovers discordCovers = new();

    // Aus UpdatePlayer aufgerufen, das jede Änderung der Wiedergabe sieht.
    private void ShowDiscord()
    {
        if (closed || !settings.ShowOnDiscord || DiscordPresence.ApplicationId.Length == 0) { StopDiscord(); return; }
        // Während der nächste Titel lädt, bleibt der bisherige stehen.
        if (loading != null) return;
        var session = player.PlaybackSession;
        if (media != null && session.PlaybackState == MediaPlaybackState.Opening) return;
        DiscordStatus? status = null;
        if (media != null && queue.Current is { } track
            && session.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Buffering)
        {
            var length = radio != null ? 0 : session.NaturalDuration.TotalSeconds;
            // Ein später gefundenes Cover kommt mit einem der nächsten Aufrufe an.
            status = DiscordPresence.Status(track, session.Position.TotalSeconds,
                length > 0 ? length : track.Duration, radio != null, DateTimeOffset.UtcNow, discordCovers.Of(track));
        }
        if (status != null) discord ??= new DiscordPresence();
        discord?.Show(status);
    }

    private void StopDiscord()
    {
        discord?.Dispose();
        discord = null;
    }
}
