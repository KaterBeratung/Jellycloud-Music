using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Velopack;
using Velopack.Sources;

namespace JellycloudMusic;

// Updates kommen aus den Releases des öffentlichen GitHub-Repos.
// Gesucht wird automatisch, geladen und installiert erst nach Bestätigung.
public sealed partial class MainWindow
{
    private const string Repository = "https://github.com/KaterBeratung/Jellycloud-Music";
    private UpdateManager? updates;
    private UpdateInfo? available;
    private bool checking, installing;

    internal static IUpdateSource UpdateSource()
    {
#if UPDATE_TEST
        // Nur in Testpaketen: Updates aus einem lokalen Ordner statt von GitHub.
        if (Environment.GetEnvironmentVariable("JELLYCLOUD_UPDATE_DIR") is { Length: > 0 } folder)
            return new SimpleFileSource(new DirectoryInfo(folder));
#endif
        return new GithubSource(Repository, null, false);
    }

    private async void InitUpdates()
    {
        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
#if TEST_BUILD
        version += " · Testversion";
#endif
        VersionItem.Text = WelcomeVersion.Text = SettingsVersion.Text = "Version " + version;
        try { updates = new UpdateManager(UpdateSource()); }
        catch { return; }
        // Aus dem Build-Ordner oder als kopierter Ordner gibt es nichts zu aktualisieren.
        if (!updates.IsInstalled) return;
        CheckItem.Visibility = WelcomeCheck.Visibility = SettingsCheck.Visibility = Visibility.Visible;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4), lifetime.Token);
            while (true)
            {
                if (settings.AutoUpdate) await CheckForUpdate(false);
                await Task.Delay(TimeSpan.FromHours(6), lifetime.Token);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async void CheckUpdateClick(object sender, RoutedEventArgs e) => await CheckForUpdate(true);

    private async Task CheckForUpdate(bool manual)
    {
        if (updates == null || checking || installing) return;
        checking = true;
        try
        {
            var found = await updates.CheckForUpdatesAsync();
            if (closed) return;
            available = found;
            UpdateButton.Visibility = V(found != null);
            if (found != null) UpdateLabel.Text = $"Update {found.TargetFullRelease.Version}";
            if (manual)
            {
                if (found != null) await OfferUpdate();
                else await Inform(Lang.T("Kein Update verfügbar"), Lang.T("Jellycloud Music ist auf dem neuesten Stand."));
            }
        }
        catch
        {
            // Die automatische Suche bleibt ohne Netz still.
            if (manual && !closed) await Inform(Lang.T("Suche fehlgeschlagen"),
                Lang.T("GitHub ist nicht erreichbar. Bitte prüfe die Verbindung und versuche es später erneut."));
        }
        finally { checking = false; }
    }

    private async void UpdateClick(object sender, RoutedEventArgs e) => await OfferUpdate();

    private async Task OfferUpdate()
    {
        if (updates == null || available is not { } update || installing) return;
        var notes = update.TargetFullRelease.NotesMarkdown?.Trim();
        var content = new StackPanel { Spacing = 20 };
        if (!string.IsNullOrEmpty(notes)) content.Children.Add(NotesView(notes));
        content.Children.Add(new TextBlock { Text = Lang.T("Die App lädt das Update und startet danach neu. Eine laufende Wiedergabe wird beendet."), TextWrapping = TextWrapping.Wrap });
        var view = Scrolling(content, 320);
        // Ein Link in den Hinweisen zieht den Fokus nicht auf sich: Er bleibt auf „Installieren“.
        view.Tag = FocusDefault;
        var dialog = NewDialog(Lang.F("Version {0} installieren", update.TargetFullRelease.Version), view);
        dialog.PrimaryButtonText = Lang.T("Installieren");
        dialog.CloseButtonText = Lang.T("Später");
        dialog.DefaultButton = ContentDialogButton.Primary;
        try { if (await dialog.ShowAsync() != ContentDialogResult.Primary) return; }
        catch { return; } // Es ist schon ein anderer Dialog offen.

        installing = true;
        UpdateButton.IsEnabled = CheckItem.IsEnabled = WelcomeCheck.IsEnabled = SettingsCheck.IsEnabled = false;
        UpdateLabel.Text = Lang.T("Lädt …");
        try
        {
            await updates.DownloadUpdatesAsync(update, percent => DispatcherQueue.TryEnqueue(() =>
            {
                if (installing && !closed) UpdateLabel.Text = Lang.F("Lädt {0} %", percent);
            }), lifetime.Token);
            UpdateLabel.Text = Lang.T("Installiert …");
            // Velopack wartet, bis die App beendet ist, tauscht die Dateien und startet neu.
            updates.WaitExitThenApplyUpdates(update.TargetFullRelease);
            // Ein Neustart für ein Update ist kein Absturz, auch wenn die App gerade erst offen war.
            Program.Guard.Stable();
            Close();
        }
        catch (OperationCanceledException) { }
        catch
        {
            installing = false;
            if (closed) return;
            UpdateButton.IsEnabled = CheckItem.IsEnabled = WelcomeCheck.IsEnabled = SettingsCheck.IsEnabled = true;
            UpdateLabel.Text = $"Update {update.TargetFullRelease.Version}";
            await Inform(Lang.T("Update fehlgeschlagen"),
                Lang.T("Die neue Version konnte nicht geladen oder installiert werden. Die bisherige Version bleibt erhalten."));
        }
    }

    private async Task Inform(string title, string text)
    {
        var dialog = NewDialog(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        dialog.CloseButtonText = Lang.T("Schließen");
        try { await dialog.ShowAsync(); }
        catch { /* Es ist schon ein anderer Dialog offen. */ }
    }
}
