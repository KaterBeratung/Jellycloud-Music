using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace JellycloudMusic;

public static class Program
{
    [STAThread]
    private static void Main()
    {
        // Muss vor allem anderen laufen: beim Installieren, Aktualisieren und Entfernen
        // startet Velopack die App mit eigenen Argumenten und beendet sie gleich wieder.
        VelopackApp.Build().Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}
