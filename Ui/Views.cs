using System.Net.Http;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Öffnet Seiten aus dem Baukasten, lädt sie neu und kümmert sich um Fehler und Anmeldung.
public sealed partial class MainWindow
{
    private View? current;
    private double? returnTo;
    private CancellationTokenSource building = new();

    private void Open(View view) => Go("View", remember: true, view: view);

    // Das Bild, dessen Farben hinter einer Seite aus dem Baukasten liegen; sonst bleibt es beim ruhigen Grund.
    private Track? viewArt;

    private void ShowViewArt(Track? art)
    {
        viewArt = art;
        if (page != "View" || art == null) return;
        ShowCover(Backdrop, art);
        Backdrop.Opacity = .36;
    }

    // Jede Aktion eines Knopfs läuft hier durch.
    private async void Run(Func<Task> action, Control? source = null)
    {
        var api = server;
        if (source != null) source.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (closed || api != server) return;
            HandleError(ex);
            if (ex is ApiException { Status: System.Net.HttpStatusCode.Unauthorized }) { KeepSession(); await BuildView(true); }
        }
        finally { if (source != null) source.IsEnabled = true; }
    }

    private async Task BuildView(bool keep)
    {
        if (page != "View" || current is not { } view || view.NeedsServer && server == null) return;
        var api = server;
        building.Cancel();
        building = CancellationTokenSource.CreateLinkedTokenSource(this.view.Token);
        var ct = building.Token;
        // Padding statt Margin: Auch am Rand soll das Mausrad weich gleiten.
        var panel = new StackPanel { Spacing = 14, Padding = new Thickness(30, 10, 30, 90) };
        var offset = ViewPane.VerticalOffset;
        var kit = new PageKit(this, panel, api, ct);
        var back = keep ? null : returnTo;
        returnTo = null;
        // Nur beim ersten Öffnen gleitet der Inhalt herein, beim Zurückgehen und Auffrischen bleibt alles ruhig.
        if (!keep && back == null && Motion.On)
            panel.ChildrenTransitions = [new Microsoft.UI.Xaml.Media.Animation.EntranceThemeTransition { FromVerticalOffset = 16, IsStaggeringEnabled = false }];
        var attached = keep;
        void Attach()
        {
            if (attached || ct.IsCancellationRequested) return;
            attached = true;
            ViewPane.Content = panel;
            ViewPane.ChangeView(null, 0, null, true);
        }
        try
        {
            var work = view.Build(kit);
            if (!keep)
            {
                // Schnelle Seiten erscheinen gleich fertig. Erst wenn es dauert, kommt der Ladering.
                await Task.WhenAny(work, Task.Delay(180));
                if (!work.IsCompleted && !ct.IsCancellationRequested)
                {
                    Attach();
                    Loading(true);
                    ct.Register(() => Loading(false));
                }
            }
            await work;
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return;
            if (ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized }) { HandleError(ex); return; }
            if (ex is ApiException { Status: System.Net.HttpStatusCode.Unauthorized }) KeepSession();
            kit.Note(Describe(ex), true);
            kit.Actions(kit.Button(Lang.T("Erneut versuchen"), () => BuildView(false), "\uE72C"));
        }
        if (ct.IsCancellationRequested) return;
        Loading(false);
        if (keep) ViewPane.Content = panel;
        else
        {
            Attach();
            if (back == null) return;
            offset = back.Value;
        }
        ViewPane.UpdateLayout();
        ViewPane.ChangeView(null, offset, null, true);
    }

    private void Loading(bool value)
    {
        if (closed) return;
        PageRing.IsActive = value;
        PageRing.Visibility = V(value);
    }

    private async void RefreshAfter(int seconds, CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(seconds), ct); }
        catch (OperationCanceledException) { return; }
        // Während eines Dialogs oder einer Eingabe nichts unter den Fingern wegziehen.
        while (dialogOpen || MenuOpen || Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox or PasswordBox)
        {
            try { await Task.Delay(1000, ct); }
            catch (OperationCanceledException) { return; }
        }
        if (!ct.IsCancellationRequested) await BuildView(true);
    }

    private bool MenuOpen => Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(p => p.Child is MenuFlyoutPresenter);

    // Die geänderte Anmeldung nur behalten, wenn sie schon gespeichert war.
    private void KeepSession()
    {
        try { if (server?.Current is { } session && SessionStore.Read() != null) SessionStore.Save(session); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }
    }

    // Für Funktionen, die Downtify nur einem angemeldeten Browser erlaubt.
    private bool Unlocked(PageKit kit, bool admin = false)
    {
        if (kit.Api.Admin || !admin && kit.Api.SignedIn) return true;
        if (kit.Api.SignedIn)
        {
            kit.Note(Lang.T("Diese Funktion ist Administratoren vorbehalten."));
            return false;
        }
        kit.Note(Lang.T("Downtify verlangt dafür einmal dein Passwort. Danach bleibt die App angemeldet; das Passwort selbst wird nicht gespeichert."));
        var card = kit.Card();
        var password = new PasswordBox { Width = 260, PlaceholderText = Lang.T("Passwort") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(password, Lang.T("Passwort"));
        async Task Unlock()
        {
            if (password.Password.Length == 0) return;
            await kit.Api.SignInWeb(kit.Api.Current!.User, password.Password, kit.Ct);
            KeepSession();
            _ = SyncDeviceName(kit.Api);
            RecentUnlocked();
            await BuildView(false);
        }
        password.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Run(Unlock); };
        kit.Row(card, Lang.T("Anmelden als ") + kit.Api.Current!.User, Lang.T("Schaltet die Verwaltungsfunktionen frei"), null, null,
            password, kit.Button(Lang.T("Freischalten"), Unlock, primary: true));
        return false;
    }
}
