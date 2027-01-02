using JellycloudMusic.Core;
using Windows.Media.Playback;

namespace JellycloudMusic;

// „Auf dem iPhone mitzeigen“: Kopplung und Meldungen an den Push-Dienst.
public sealed partial class MainWindow
{
    private static readonly string PhoneFile = Path.Combine(Path.GetDirectoryName(SettingsFile)!, "phone.json");
    private readonly PushRelay relay = new();
    private readonly PushPace phonePace = new();
    private PushKeys? phone;
    private string? phoneCode;
    private bool phoneBusy;
    // Beim Anhalten der Verbindung verfällt, was noch unterwegs ist.
    private CancellationTokenSource phoneSending = new();

    private void LoadPhone()
    {
        phoneCode = AccountKey is { } account ? PhoneLink.Load(PhoneFile, account) : null;
        phone = phoneCode == null ? null : PushKeys.Of(phoneCode);
        ShowPhoneRow();
    }

    // Kommt vom iPhone alle zehn Minuten, auch mit demselben Code. Hier ändert sich sonst nichts.
    private void Pair(string code)
    {
        if (!PhonePush.IsCode(code) || code == phoneCode || AccountKey is not { } account) return;
        (phoneCode, phone) = (code, PushKeys.Of(code));
        PhoneLink.Save(PhoneFile, account, code);
        phonePace.Reset();
        phonePace.Again();
        ShowPhoneRow();
        ReportPhone();
    }

    private void ForgetPhone()
    {
        (phoneCode, phone) = (null, null);
        phonePace.Reset();
        PhoneLink.Forget(PhoneFile);
        ShowPhoneRow();
    }

    private void ShowPhoneRow()
    {
        PhoneRow.Visibility = V(phone != null && server is { IsSubsonic: false });
        PhoneSwitch.IsEnabled = settings.LiveActivity;
    }

    private PushState PhoneState()
    {
        if (!settings.LiveActivity || !settings.ShowOnPhone || queue.Current is not { } track || media == null && loading == null)
            return PushState.Stopped;
        // Laden zählt als Spielen, außer wenn angehalten weitergeschaltet wurde.
        var playing = loading != null ? !hold
            : player.PlaybackSession.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Buffering;
        var length = loading == null ? player.PlaybackSession.NaturalDuration.TotalSeconds : 0;
        // Bei einer eigenen Datei ist die Kennung ihr Pfad auf diesem PC, der bleibt hier.
        var song = RemoteSong.Of(track);
        var id = track.Id == track.LocalPath || track.Id.StartsWith("radio:", StringComparison.Ordinal) ? "" : song.Id;
        return new(playing ? "playing" : "paused", track.Id + "\n" + track.Title + "\n" + track.Artist, track.Title, track.Artist,
            loading != null ? seekAfterOpen : player.PlaybackSession.Position.TotalSeconds,
            length > 0 ? length : track.Duration, loading != null, id, song.Cover, player.IsMuted ? 0 : level);
    }

    // Einmal je Sekunde, nach der Meldung an den Server.
    private async void ReportPhone()
    {
        if (phoneBusy || closed || !activity.IsEnabled || server is not { } api || phone is not { } keys) return;
        var now = PhoneState();
        // Die Sitzung soll schon beim Server stehen, ihre Kennung geht mit.
        if (now.State != "stopped" && reporting) return;
        if (!phonePace.Due(now, DateTime.UtcNow)) return;
        phoneBusy = true;
        var round = phoneSending;
        try
        {
            var session = "";
            if (now.State != "stopped")
            {
                try { session = await api.OwnSession(settings.Player, round.Token) ?? ""; }
                // Ohne sie geht die Meldung trotzdem hinaus.
                catch (Exception ex) when (ex is ApiException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException or OperationCanceledException) { }
            }
            if (round != phoneSending || keys != phone) return;
            var answer = await relay.Report(keys, PhonePush.Body(keys, settings.Player, now, session, api.DeviceName), round.Token);
            if (round != phoneSending || keys != phone) return;
            if (answer == PushAnswer.Unpaired) ForgetPhone();
            else if (answer == PushAnswer.Failed) phonePace.Missed();
        }
        finally { phoneBusy = false; }
    }

    // Beim Abmelden und Beenden: „gestoppt“ hinterher, ohne lange darauf zu warten.
    private void StopPhone()
    {
        phoneSending.Cancel();
        phoneSending = new();
        if (phone is not { } keys || phonePace.Idle) return;
        phonePace.Reset();
        var body = PhonePush.Body(keys, settings.Player, PushState.Stopped, "", "");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        Task.Run(() => relay.Report(keys, body, limit.Token)).Wait(TimeSpan.FromSeconds(2));
    }
}
