using JellycloudMusic.Core;
using Microsoft.UI.Xaml;

namespace JellycloudMusic;

public sealed partial class App : Application
{
    private Window? window;
    public App()
    {
        // Nur festhalten; die App verhält sich bei einem Fehler wie bisher.
        UnhandledException += (_, e) => CrashLog.Error("Oberfläche", e.Exception, e.Message);
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            window = new MainWindow();
            window.Activate();
        }
        catch (Exception ex)
        {
            CrashLog.Error("Fensteraufbau", ex);
            throw;
        }
        CrashLog.Note("Fenster geöffnet");

        var queue = window.DispatcherQueue;
        var shown = (MainWindow)window;
        Program.Instance?.Listen(() => queue.TryEnqueue(shown.ComeForward));
    }
}
