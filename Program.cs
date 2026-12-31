using JellycloudMusic.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace JellycloudMusic;

public static class Program
{
    [STAThread]
    private static void Main()
    {
        CrashLog.Open(Path.Combine(SessionStore.Folder, "protokoll.log"));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Error("Programm", e.ExceptionObject as Exception);

        // Muss vor der Oberfläche laufen: beim Installieren, Aktualisieren und Entfernen
        // startet Velopack die App mit eigenen Argumenten und beendet sie gleich wieder.
        VelopackApp.Build().Run();

        // Erst danach, damit die Aufrufe von Velopack immer durchlaufen, aber vor dem Startzähler:
        // Ein zweiter Start ist weder ein Start noch ein Absturz.
        if (HandOver()) return;

        CrashLog.Note($"Start{typeof(Program).Assembly.GetName().Version?.ToString(3)} · Windows {Environment.OSVersion.Version} · {Kind()}");
        Guard = StartGuard.Begin(SessionStore.Folder);
        UseLanguage();
        if (Guard.Failures > 0)
        {
            CrashLog.Note($"Der vorige Start ist abgestürzt ({Guard.Failures} in Folge) · {StartGuard.SetAside(SessionStore.Folder)} Dateien beiseitegelegt");
            OfferRescue();
        }
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new NotingContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread())));
            new App();
        });
    }

    internal static StartGuard Guard { get; private set; } = null!;

    // Vor der ersten Beschriftung, auch vor dem Fenster von Windows nach einem Absturz.
    private static void UseLanguage()
    {
        var choice = Lang.Auto;
        try { choice = Settings.Load(Path.Combine(SessionStore.Folder, "settings.json")).Language; }
        catch (Exception ex) { CrashLog.Error("Sprache", ex); }
        Lang.Use(choice, System.Globalization.CultureInfo.CurrentUICulture);
        // Auch die Texte, die Windows selbst in Bedienelemente schreibt (etwa im Kontextmenü eines Textfelds).
        try
        {
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = Lang.Culture.Name;
            // Die eingebauten Texte der Bedienelemente richten sich nach der Anzeigesprache des Prozesses.
            SetProcessPreferredUILanguages(ByName, Lang.Culture.Name + "\0\0", out _);
        }
        catch (Exception ex) { CrashLog.Error("Sprache der Bedienelemente", ex); }
    }

    private const uint ByName = 0x8;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SetProcessPreferredUILanguages(uint flags, string languages, out uint count);

    internal static SingleInstance? Instance { get; private set; }

    // Wahr, wenn die App für diesen Datenordner schon läuft: Sie kommt nach vorn, dieser Start endet.
    private static bool HandOver()
    {
        try
        {
            Instance = SingleInstance.Claim(SessionStore.Folder);
            if (Instance.First) return false;
            CrashLog.Note("Läuft schon · vorhandenes Fenster nach vorn");
            // Nur ein gerade gestartetes Programm darf den Vordergrund weitergeben.
            AllowSetForegroundWindow(-1);
            Instance.Call();
            Instance.Dispose();
            return true;
        }
        // Die Sperre darf nie verhindern, dass die App überhaupt startet.
        catch (Exception ex)
        {
            CrashLog.Error("Zweitstart", ex);
            return false;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int process);

    // Wer beim Start abstürzt, erreicht den Update-Knopf nicht. Deshalb fragt die installierte App dann noch vor
    // der Oberfläche nach einer neuen Version, mit einem Fenster von Windows selbst.
    private static void OfferRescue()
    {
        try
        {
            if (!Settings.Load(Path.Combine(SessionStore.Folder, "settings.json")).AutoUpdate) return;
            var updates = new UpdateManager(MainWindow.UpdateSource());
            if (!updates.IsInstalled) return;
            if (updates.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult() is not { } found) return;
            const int YesNo = 0x4, Question = 0x20, Yes = 6;
            if (MessageBox(IntPtr.Zero, Lang.F("Jellycloud Music ist beim letzten Start abgestürzt. Es gibt Version {0}.\n\n", found.TargetFullRelease.Version) +
                Lang.T("Jetzt aktualisieren? Das Laden kann eine Minute dauern, danach startet die App von selbst."), "Jellycloud Music", YesNo | Question) != Yes) return;
            updates.DownloadUpdatesAsync(found).GetAwaiter().GetResult();
            // Die neue Version fängt ohne die Marke an, sonst hielte sie diesen Start für einen weiteren Absturz.
            Guard.Stable();
            updates.ApplyUpdatesAndRestart(found.TargetFullRelease);
        }
        catch (Exception ex) { CrashLog.Error("Update nach Absturz", ex); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBox(IntPtr window, string text, string title, int flags);

    // Ein Fehler in einem „async void“-Ablauf kommt an keinem der beiden Meldewege vorbei. Er wird hier nur
    // festgehalten und nimmt dann denselben Lauf wie ohne diese Hülle.
    private sealed class NotingContext(SynchronizationContext inner) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => inner.Post(_ =>
        {
            try { callback(state); }
            catch (Exception ex)
            {
                CrashLog.Error("Ablauf", ex);
                throw;
            }
        }, null);

        public override void Send(SendOrPostCallback callback, object? state) => inner.Send(callback, state);

        public override SynchronizationContext CreateCopy() => this;
    }

    // Per Setup installiert, portabel oder aus einem bloßen Ordner: Velopack legt das eine Ebene darüber ab.
    private static string Kind()
    {
        var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) ?? "";
        return File.Exists(Path.Combine(root, ".portable")) ? "portabel"
            : File.Exists(Path.Combine(root, "Update.exe")) ? "installiert" : "ohne Installation";
    }
}
