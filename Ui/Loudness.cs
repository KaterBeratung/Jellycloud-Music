using System.Text.Json;
using JellycloudMusic.Core;
using Windows.Foundation.Collections;

namespace JellycloudMusic;

// Lautstärke angleichen: die Messwerte des Servers holen und als Verstärkung an den Audioeffekt geben.
public sealed partial class MainWindow
{
    // Die Klasse aus Native\Loudness.cpp.
    private const string LoudnessEffect = "Jellycloud.LoudnessEffect";
    private static readonly string LoudnessFile = Path.Combine(SessionStore.Folder, "loudness.json");

    private readonly PropertySet levels = new();
    // Der Effekt hängt nur am Player, solange angeglichen wird.
    private bool leveling;
    private LoudnessBook? loudness;

    // Die Messungen der jetzigen Anmeldung. Auf der Platte liegen sie nur zu einer gemerkten.
    private LoudnessBook Loudnesses
    {
        get
        {
            var now = server?.Current ?? remembered;
            string id = now?.ServerId ?? "", user = now?.User ?? "";
            if (loudness == null || loudness.ServerId != id || loudness.User != user)
                loudness = Remembered(id, user) ? LoudnessStore.Load(LoudnessFile, id, user) : new(id, user, new());
            return loudness;
        }
    }

    // Titel, die der Server messen kann: die der Mediathek, keine eigenen Dateien und nichts aus dem Netz.
    private static bool Measurable(Track track) => track.Stream == null && track.Podcast == null && track.Video == null
        && track.Id != "radio:live" && !string.Equals(track.Id, track.LocalPath, StringComparison.OrdinalIgnoreCase);

    // Radio, Videos und Podcasts bleiben, wie sie sind.
    private double LevelFor(Track track) =>
        track.Id == "radio:live" || track.Podcast != null || ClipFor(track) != null ? 0
        : Loudnesses.GainFor(Measurable(track) ? track.Id : null);

    // Vor jedem neuen Titel, solange noch nichts zu hören ist.
    private void LevelNext(Track track)
    {
        if (!settings.NormalizeVolume)
        {
            if (leveling) player.RemoveAllEffects();
            leveling = false;
            return;
        }
        levels.Remove("from");
        levels["gain"] = LevelFor(track);
        levels["title"] = turn;
        AttachLeveling();
    }

    private void AttachLeveling()
    {
        if (leveling) return;
        // Fehlt der Effekt, spielt der Titel eben unverändert.
        player.AddAudioEffect(LoudnessEffect, true, levels);
        leveling = true;
    }

    // Während des Titels: Der Effekt wechselt weich auf den neuen Wert.
    private void LevelAgain(Track track)
    {
        if (leveling && settings.NormalizeVolume && queue.Current?.Id == track.Id) levels["gain"] = LevelFor(track);
    }

    // Der Schalter wurde umgelegt, womöglich mitten im Titel.
    private void LevelingChanged()
    {
        if (!settings.NormalizeVolume)
        {
            if (leveling) levels["gain"] = 0d;
            return;
        }
        if (queue.Current is not { } track) return;
        if (!leveling && media != null)
        {
            levels["from"] = 0d;
            levels["gain"] = LevelFor(track);
            levels["title"] = turn;
            AttachLeveling();
        }
        else if (leveling) levels["gain"] = LevelFor(track);
        _ = Measure(track);
    }

    // Holt die Messung eines Titels und merkt sie. Der gemerkte Wert gilt schon, während aufgefrischt wird.
    private async Task Measure(Track track)
    {
        if (server is not { } api || !Measurable(track) || !index.ContainsKey(track.Id)) return;
        var book = Loudnesses;
        try
        {
            var (measured, missing) = await api.TrackLoudness(track, lifetime.Token);
            // Inzwischen abgemeldet oder angemeldet als jemand anders.
            if (api != server || book != loudness) return;
            var known = book.Tracks.GetValueOrDefault(track.Id);
            if (known != measured)
            {
                book.Note(track.Id, measured);
                if (Remembered(book.ServerId, book.User)) LoudnessStore.Save(LoudnessFile, book);
                LevelAgain(track);
            }
            if (missing) await AskForScan(api);
        }
        // Ohne Antwort bleibt es beim gemerkten Wert.
        catch (Exception ex) when (ex is ApiException or HttpRequestException or OperationCanceledException or JsonException
            or InvalidDataException or ObjectDisposedException) { }
    }

#if TEST_BUILD
    // Nur Testversion: oben anzeigen, was die Angleichung gerade tut, damit man beim Anhören Bescheid weiß.
    private void InitTestBuild()
    {
        // Der Effekt meldet dann unter „heard“, für welchen Titel er wirklich Ton verarbeitet.
        levels["report"] = true;
        AppWindow.Title = "Jellycloud Music · Testversion";
        var probe = new Microsoft.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        probe.Tick += (_, _) => BrandText.Text = "Jellycloud Music · Test · " + LevelState();
        probe.Start();
    }

    private string LevelState()
    {
        if (!settings.NormalizeVolume) return "Angleichen aus";
        if (queue.Current is not { } track || media == null) return "Angleichen an";
        var gain = levels.TryGetValue("gain", out var value) ? (double)value : 0;
        var source = track.Id == "radio:live" || track.Podcast != null || ClipFor(track) != null ? "bleibt unverändert"
            : Measurable(track) && Loudnesses.Tracks.ContainsKey(track.Id) ? "gemessen" : "nicht gemessen";
        var running = levels.TryGetValue("heard", out var heard) && levels.TryGetValue("title", out var title) && (int)heard == (int)title;
        return $"{gain:+0.0;-0.0;0.0} dB · {source} · Effekt {(running ? "läuft" : "läuft nicht")}";
    }
#endif

    private async Task AskForScan(Downtify api)
    {
        if (!settings.NormalizeVolume || !api.Admin || !LoudnessBook.Due(settings.LoudnessAsked, DateTime.UtcNow)) return;
        settings.LoudnessAsked = DateTime.UtcNow;
        SaveSettings();
        await api.StartLoudnessScan(lifetime.Token);
    }
}
