using System.Diagnostics;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Die Wahl der Sprache. Sie gilt ab dem nächsten Start; bis dahin steht ein Knopf zum Neustarten darunter.
public sealed partial class MainWindow
{
    private static readonly string[] Languages = [Lang.Auto, Lang.German, Lang.EnglishCode];
    private bool restarting;

    private void FillLanguage()
    {
        // Die Sprachen heißen in jeder Fassung so, wie sie sich selbst nennen.
        LanguageBox.ItemsSource ??= new[] { Lang.T("Automatisch (Systemsprache)"), "Deutsch", "English" };
        LanguageBox.SelectedIndex = Math.Max(0, Array.IndexOf(Languages, settings.Language));
        ShowRestart();
    }

    private void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (filling || LanguageBox.SelectedIndex < 0) return;
        settings.Language = Languages[LanguageBox.SelectedIndex];
        SaveSettings();
        ShowRestart();
    }

    private void ShowRestart()
    {
        var differs = Lang.InEnglish(settings.Language, Lang.Windows) != Lang.English;
        RestartRow.Visibility = V(differs);
        if (!differs) return;
        // Wer sich nicht anmelden lässt, merkt das sonst erst nach dem Neustart.
        RestartHint.Text = server != null && remembered == null
            ? Lang.T("Gilt nach einem Neustart. Weil „Angemeldet bleiben“ aus ist, meldest du dich danach neu an.")
            : Lang.T("Gilt nach einem Neustart. Deine Anmeldung bleibt erhalten.");
    }

    // Der neue Start kommt erst, wenn dieses Fenster gespeichert und seinen Platz geräumt hat.
    private void Restart(object sender, RoutedEventArgs e)
    {
        restarting = true;
        Close();
    }

    private void StartAgain()
    {
        if (!restarting || Environment.ProcessPath is not { } app) return;
        try { Process.Start(new ProcessStartInfo(app) { UseShellExecute = false }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { CrashLog.Error("Neustart", ex); }
    }
}
