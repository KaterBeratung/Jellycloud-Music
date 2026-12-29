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

        CrashLog.Note($"Start {typeof(Program).Assembly.GetName().Version?.ToString(3)} · Windows {Environment.OSVersion.Version} · {Kind()}");
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new NotingContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread())));
            new App();
        });
    }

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
