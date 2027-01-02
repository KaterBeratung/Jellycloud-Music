using JellycloudMusic.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace JellycloudMusic;

// Einstellungsseite, gemerkter Zustand und Einschlaf-Timer.
public sealed partial class MainWindow
{
    private static readonly string SettingsFile = Path.Combine(
#if DEBUG
        Environment.GetEnvironmentVariable("JELLYCLOUD_UI_FIXTURE") == "1"
            ? Path.Combine(Environment.CurrentDirectory, "obj", "fixture", "JellycloudMusic") :
#endif
        SessionStore.Folder, "settings.json");
    private readonly Settings settings = Settings.Load(SettingsFile);
    private readonly DispatcherTimer sleep = new();
    private bool sleepAfterTrack, filling;

    private void SaveSettings() => settings.Save(SettingsFile);

    private void InitPreferences()
    {
        ApplyQuality();
        Volume.Value = settings.Volume;
        repeatMode = settings.Repeat;
        queue.SetShuffle(settings.Shuffle);
        if (settings.Shuffle && settings.SmartShuffle) queue.SetSmart(true);
        ShowModes();
        ApplyAppearance();
        sleep.Tick += (_, _) =>
        {
            sleep.Stop();
            SleepBox.SelectedIndex = 0;
            PausePlayback();
            UpdatePlayer();
            Message(Notice, Lang.T("Einschlaf-Timer · Wiedergabe angehalten"));
        };
        ThemeBox.ItemsSource = Palettes.Select(p => p.Name).ToArray();
        AccentBox.ItemsSource = Accents.Select(a => Lang.T(a.Name)).ToArray();
        SleepBox.ItemsSource = new[] { Lang.T("Aus"), Lang.T("15 Minuten"), Lang.T("30 Minuten"), Lang.T("45 Minuten"), Lang.T("60 Minuten"), Lang.T("90 Minuten"), Lang.T("Nach diesem Titel") };
        SleepBox.SelectedIndex = 0;
        CacheBox.ItemsSource = CacheSizes.Select(s => s.Name).ToArray();
        FillSettings();
    }

    private void FillSettings()
    {
        filling = true;
        FillLanguage();
        ThemeBox.SelectedItem = Palettes.Any(p => p.Name == settings.Theme) ? settings.Theme : Palettes[0].Name;
        AccentBox.SelectedIndex = Math.Max(0, Array.FindIndex(Accents, a => a.Name == settings.Accent));
        BackdropSwitch.IsOn = settings.CoverBackground;
        ResumeSwitch.IsOn = settings.ResumeQueue;
        AutoplaySwitch.IsOn = settings.KeepPlaying;
        ReportSwitch.IsOn = settings.ReportListens;
        LiveSwitch.IsOn = settings.LiveActivity;
        PhoneSwitch.IsOn = settings.ShowOnPhone;
        DiscordSwitch.IsOn = settings.ShowOnDiscord;
        NormalizeSwitch.IsOn = settings.NormalizeVolume;
        CrossfadeSlider.Value = settings.Crossfade;
        CrossfadeText.Text = Core.Fade.Label(settings.Crossfade);
        DiscordRow.Visibility = V(Core.DiscordPresence.ApplicationId.Length > 0);
        AutoUpdateSwitch.IsOn = settings.AutoUpdate;
        SaveDataSwitch.IsOn = settings.SaveData;
        FreeOnlySwitch.IsOn = settings.DownloadOnlyFree;
        CacheBox.SelectedIndex = Array.FindIndex(CacheSizes, s => s.Megabytes == settings.CacheMegabytes) is var size and >= 0 ? size : 2;
        filling = false;
    }

    private void ShowSettings()
    {
        var session = server?.Current;
        AccountTitle.Text = session?.User ?? (offlineMode ? "Offline" : Lang.T("Lokale Musik"));
        AccountDetail.Text = session?.Address ?? (offlineMode ? Lang.T("Gespeicherte Titel ohne Serververbindung") : Lang.T("Dateien von diesem Computer"));
        AccountButton.Content = session != null ? Lang.T("Abmelden") : Lang.T("Schließen");
        ReportRow.Visibility = DataSection.Visibility = V(server != null);
        var subsonic = server is { IsSubsonic: true };
        ServerHeading.Text = subsonic ? "Server" : "Downtify";
        LiveRow.Visibility = V(!subsonic);
        ShowPhoneRow();
        ReportHint.Text = subsonic ? Lang.T("Für Wiedergabezähler und Verlauf auf deinem Server") : Lang.T("Für Verlauf und Statistik in Downtify");
        FillServerAreas();
        FillAbout();
        EqualizerName.Text = Core.Equalizer.Name(settings.EqualizerPreset);
        OfflineSection.Visibility = V(offline != null);
        ShowStorage();
        CacheSection.Visibility = V(server != null);
        ShowCache();
        ShowAsking();
        ShowClearRecent();
    }

    private void ShowStorage()
    {
        if (offline is not { } cache) return;
        try
        {
            var bytes = cache.Size();
            StorageText.Text = bytes == 0 ? Lang.T("Keine Titel gespeichert.") :
                Lang.F("{0} Titel · {1}", cache.Read().Length, Bytes(bytes));
            ClearOfflineButton.IsEnabled = bytes > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { StorageText.Text = Lang.T("Der Speicher konnte nicht gelesen werden."); }
    }

    private void SettingChanged(object sender, object e)
    {
        if (filling) return;
        settings.Theme = ThemeBox.SelectedItem as string ?? settings.Theme;
        if (AccentBox.SelectedIndex >= 0) settings.Accent = Accents[AccentBox.SelectedIndex].Name;
        settings.CoverBackground = BackdropSwitch.IsOn;
        settings.ResumeQueue = ResumeSwitch.IsOn;
        if (settings.KeepPlaying != AutoplaySwitch.IsOn)
        {
            settings.KeepPlaying = AutoplaySwitch.IsOn;
            AutoplayChanged();
        }
        settings.ReportListens = ReportSwitch.IsOn;
        ShowRecent();
        settings.LiveActivity = LiveSwitch.IsOn;
        settings.ShowOnPhone = PhoneSwitch.IsOn;
        ShowPhoneRow();
        settings.ShowOnDiscord = DiscordSwitch.IsOn;
        settings.AutoUpdate = AutoUpdateSwitch.IsOn;
        settings.SaveData = SaveDataSwitch.IsOn;
        settings.DownloadOnlyFree = FreeOnlySwitch.IsOn;
        if (settings.NormalizeVolume != NormalizeSwitch.IsOn)
        {
            settings.NormalizeVolume = NormalizeSwitch.IsOn;
            LevelingChanged();
        }
        CacheSizeChanged();
        if (!settings.ResumeQueue) settings.Last = null;
        ApplyAppearance();
        SaveSettings();
        ShowDiscord();
    }

    // Ein eigener Weg: Beim Ziehen des Reglers soll nicht jedes Mal das Aussehen neu aufgebaut werden.
    private void CrossfadeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (filling) return;
        settings.Crossfade = Core.Fade.Clean(e.NewValue);
        CrossfadeText.Text = Core.Fade.Label(settings.Crossfade);
        if (settings.Crossfade == 0) StopCrossfade();
        SaveSettings();
    }

    private void SleepChanged(object sender, SelectionChangedEventArgs e)
    {
        sleep.Stop();
        var minutes = new[] { 0, 15, 30, 45, 60, 90, 0 };
        var i = Math.Max(0, SleepBox.SelectedIndex);
        sleepAfterTrack = i == minutes.Length - 1;
        if (minutes[i] == 0) return;
        sleep.Interval = TimeSpan.FromMinutes(minutes[i]);
        sleep.Start();
    }

    private void OpenSettings(object sender, RoutedEventArgs e) => Go("Settings", remember: true);

    private void AccountAction(object sender, RoutedEventArgs e) => Logout(sender, e);

    private async void OpenOfflineFolder(object sender, RoutedEventArgs e)
    {
        if (offline is not { } cache) return;
        try
        {
            Directory.CreateDirectory(cache.Folder);
            await Windows.System.Launcher.LaunchFolderPathAsync(cache.Folder);
        }
        catch { Message(Notice, Lang.T("Der Ordner konnte nicht geöffnet werden.")); }
    }

    private async void ClearOffline(object sender, RoutedEventArgs e)
    {
        if (offline is not { } cache) return;
        if (!await ConfirmOnce("offline", Lang.T("Alle Offline-Titel entfernen?"), Lang.T("Die lokalen Kopien werden gelöscht. Auf dem Server bleibt alles erhalten."), Lang.T("Entfernen"), danger: false)) return;
        // Was gerade lädt oder wartet, soll nicht gleich wieder etwas ablegen.
        StopStoring();
        try { cache.Clear(); Message(Notice, Lang.T("Offline-Speicher geleert")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Message(Notice, Lang.T("Nicht alle Dateien konnten entfernt werden. Läuft gerade eine davon?")); }
        ShowStorage();
        ShowSideGroups();
    }

    // ---------- Zustand merken ----------

    private string? AccountKey => server?.Current is { } s ? s.ServerId + "\n" + s.User : null;

    private void SaveState()
    {
        settings.Volume = Volume.Value;
        settings.Repeat = repeatMode;
        if (settings.ResumeQueue && AccountKey is { } account && queue.Items.Count > 0)
        {
            // Vorschläge und angehängte Titel gehören nicht dazu, nur der gerade laufende, wenn er in der Mediathek
            // liegt. Sonst zählt der eigene Titel davor.
            bool Own(Track t) => t.Podcast == null && !t.Suggested && !t.Auto;
            var running = queue.Current is { } now && (Own(now) || index.ContainsKey(now.Id)) ? now : null;
            var own = queue.Items.Where(t => ReferenceEquals(t, running) || Own(t)).ToArray();
            var at = running ?? queue.Items.Take(queue.Index).LastOrDefault(Own) ?? own.FirstOrDefault();
            settings.Last = new(account, own.Select(t => t.Id).Take(500).ToArray(), at?.Id, queue.Source);
        }
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State != OverlappedPresenterState.Minimized)
        {
            var maximized = presenter.State == OverlappedPresenterState.Maximized;
            // Maximiert bleibt die vorige normale Größe erhalten.
            settings.Window = maximized && settings.Window is { } before ? before with { Maximized = true }
                : new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height, maximized);
        }
        SaveSettings();
    }

    private bool RestoreWindow()
    {
        if (settings.Window is not { Width: > 300, Height: > 300 } saved) return false;
        var rect = new RectInt32(saved.X, saved.Y, saved.Width, saved.Height);
        var area = DisplayArea.GetFromRect(rect, DisplayAreaFallback.None)?.WorkArea;
        if (area is not { } work) return false; // Der Bildschirm von damals fehlt.
        rect.Width = Math.Min(rect.Width, work.Width);
        rect.Height = Math.Min(rect.Height, work.Height);
        AppWindow.MoveAndResize(rect);
        if (saved.Maximized && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
        return true;
    }

    // Zeigt den zuletzt gehörten Titel wieder an, ohne von selbst loszuspielen.
    private void RestoreQueue()
    {
        if (!settings.ResumeQueue || queue.Current != null || settings.Last is not { } last || last.Account != AccountKey) return;
        var tracks = Music.Resolve(last.TrackIds, index);
        if (tracks.FirstOrDefault(t => t.Id == last.CurrentId) is not { } current) return;
        queue.Set(tracks, current, keepOrder: true);
        queue.Source = last.Source;
        ShowCurrent(current);
        UpdatePlayer();
    }
}
