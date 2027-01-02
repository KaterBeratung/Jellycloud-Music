using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Net;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Windows.System;

namespace JellycloudMusic;

public sealed partial class MainWindow : Window
{
    private Downtify? server;
    private readonly CancellationTokenSource lifetime = new();
    private NightSky? sky;
    private Track[] library = [], visible = [];
    private bool pairing, busy, closed;
    // Meldungen verschwinden nach einer Weile von selbst.
    private readonly DispatcherTimer fade = new() { Interval = TimeSpan.FromSeconds(7) };
    private readonly SemaphoreSlim coverSlots = new(6);
    private readonly Dictionary<string, BitmapImage> covers = new();

    public MainWindow()
    {
        InitializeComponent();
        fade.Tick += (_, _) => { fade.Stop(); Message(Notice); };
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleArea);
        // Die App ist immer dunkel, gleich was Windows eingestellt hat: Rahmen und Fensterknöpfe ebenso.
        AppWindow.TitleBar.PreferredTheme = Microsoft.UI.Windowing.TitleBarTheme.Dark;
        AppWindow.TitleBar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Jellycloud.ico"));
        // Nach einem Absturz beim Start weder die alte Fensterlage noch die alte Warteschlange zurückholen.
        if (Program.Guard.Failures > 0) (settings.Window, settings.Last) = (null, null);
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id,
            Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        int w = Math.Min((int)(1180 * scale), area.Width - 40);
        int h = Math.Min((int)(760 * scale), area.Height - 40);
        // Vor allem anderen, was am Fenster scheitern kann: Danach lässt sich ein Absturz nachstellen.
        CrashLog.Note($"Bildschirm {area.Width}×{area.Height} · Skalierung {scale:0.##} · Textgröße {new Windows.UI.ViewManagement.UISettings().TextScaleFactor:0.##}");
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min(w, (int)(490 * scale));
            presenter.PreferredMinimumHeight = Math.Min(h, (int)(480 * scale));
        }
        if (!RestoreWindow())
            AppWindow.MoveAndResize(new(area.X + (area.Width-w)/2, area.Y + (area.Height-h)/2, w, h));
        foreach (var slider in new[] { Position, Volume, RemoteVolume }) RoundThumb(slider);
        ownGlide = new(Volume);
        remoteGlide = new(RemoteVolume);
        // Noch im Klartext liegende Dateien früherer Versionen jetzt alle verschlüsseln.
        SealedFile.Upgrade([SettingsFile, CacheFile, MixFile, WishFile, PlayedFile, HistoryFile, LoudnessFile, SavedFile], Offline.Root);
        InitPlayer();
        InitBrowser();
        InitLive();
        InitPreferences();
        InitTaskbar();
        InitLastState();
        DownloadsIcon.Child = Icons.Make(Icons.ToServer, 17);
        try { remembered = SessionStore.Read(); }
        catch (Exception ex)
        {
            CrashLog.Error("Gespeicherte Anmeldung", ex);
            Message(LoginError, Lang.T("Die gespeicherte Anmeldung konnte nicht gelesen werden."));
        }
        CrashLog.Hide(remembered?.Address, remembered?.User);
        InitCache();
#if TEST_BUILD
        InitTestBuild();
#endif
        // Schon vor dem ersten Bild entscheiden, damit weder Formular noch Wartebildschirm aufblitzen.
        if (remembered != null)
        {
            if ((loaded = LibraryCache.Load(CacheFile, remembered)) != null) Welcome.Visibility = Visibility.Collapsed;
            else ShowStart();
        }
        Closed += (_, _) =>
        {
            SaveState();
            RememberState();
            writing.Wait();
            StopLive();
            sleep.Stop();
            closed = true;
            StopDiscord();
            taskbar?.Dispose();
            lifetime.Cancel();
            StopStoring();
            server?.Dispose();
            ShutdownPlayer();
            // Wer vor dem Wartebildschirm nach zwei Abstürzen schließt, soll ihn beim nächsten Mal wieder sehen.
            if (Program.Guard.Failures < 2 || steady) Program.Guard.Stable();
            CrashLog.Note("Beendet");
            // Ab hier gilt ein neuer Start wieder als erster. Beim Update bleibt der Name belegt, bis der
            // Prozess wirklich weg ist, damit niemand die alte Version dazwischen startet.
            if (!installing) Program.Instance?.Dispose();
            StartAgain();
        };
        Root.Loaded += NoteStart;
        Root.Loaded += Restore;
        Root.Loaded += (_, _) => Breathe(Welcome.Visibility == Visibility.Visible);
        Root.Loaded += StartUpdates;
#if DEBUG
        if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_FIXTURE")=="1") Root.Loaded+=ShowFixture;
#endif
    }

    // Fehlt im Protokoll nach „geladen“ das „läuft“, ist die App beim Start gescheitert, auch ohne Fehlermeldung.
    private async void NoteStart(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= NoteStart;
        CrashLog.Note($"Oberfläche geladen · gemerkte Anmeldung: {(remembered != null ? "ja" : "nein")}");
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), lifetime.Token);
            CrashLog.Note("Läuft seit 10 Sekunden");
            // Ohne gemerkte Anmeldung kommt nichts mehr, was beim Start noch scheitern könnte.
            if (remembered == null) Program.Guard.Stable();
        }
        catch (OperationCanceledException) { }
    }

    private bool steady;
    // Eine Weile mit der Mediathek gelaufen: Der Start hat geklappt.
    private async void Settle()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), lifetime.Token);
            steady = true;
            Program.Guard.Stable();
        }
        catch (OperationCanceledException) { }
    }

    private void StartUpdates(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= StartUpdates;
        InitUpdates();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    private void OnResize(object sender, SizeChangedEventArgs e)
    {
        sky ??= new NightSky(Sky);
        sky.Resize(e.NewSize.Width, e.NewSize.Height);
        // Schein und Sterne gehören zur Anmeldung. Wer angemeldet ist, sieht sie beim Start nie.
        sky.Show(Welcome.Visibility == Visibility.Visible);
        // Niedrige Fenster: die Marke gibt Platz ab, damit die Felder ohne Scrollen passen.
        WelcomeMark.Width = WelcomeMark.Height = e.NewSize.Height < 720 ? 96 : 132;
        Adapt(e.NewSize.Width);
    }

    // Wer weitertippt, braucht die alte Meldung nicht mehr. Von der App gesetzte Werte räumen nichts weg.
    private void LoginTyped(object sender, TextChangedEventArgs e) => ClearLoginError(sender);

    private void PasswordTyped(object sender, RoutedEventArgs e) => ClearLoginError(sender);

    private void ClearLoginError(object sender)
    {
        if (((Control)sender).FocusState != FocusState.Unfocused) Message(LoginError);
    }

    private void AddressChanged(object sender, TextChangedEventArgs e)
    {
        ClearLoginError(sender);
        if (Insecure != null) Insecure.Visibility = Address.Text.TrimStart().StartsWith("http://",
            StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Message(TextBlock box, string message = "")
    {
        if (box == Notice) { Alert.Visibility = V(message.Length > 0); ToolTipService.SetToolTip(Notice,message); PlaceNotice(); }
        box.Text = message;
        box.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (box != Notice) return;
        fade.Stop();
        if (message.Length > 0) fade.Start();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Address.IsEnabled = User.IsEnabled = Password.IsEnabled = Code.IsEnabled = Remember.IsEnabled = SwitchMode.IsEnabled = Local.IsEnabled = Refresh.IsEnabled = Disconnect.IsEnabled = !value;
        Busy.IsActive = value;
        Busy.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        ConnectLabel.Text = value ? Lang.T("Abbrechen") : Lang.T("Anmelden");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ConnectButton, ConnectLabel.Text);
    }

    private string Describe(Exception e) => e switch
    {
        InvalidDataException => e.Message,
        ApiException => e.Message,
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => Lang.T("Zugangsdaten oder Kopplungscode ungültig. Bitte erneut anmelden."),
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => Lang.T("Zu viele Versuche. Bitte warte einen Moment."),
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } when server != null => Lang.T("Eintrag oder Funktion nicht gefunden. Bitte aktualisieren."),
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => Lang.T("Unter dieser Adresse wurde weder Downtify noch Subsonic gefunden."),
        HttpRequestException { StatusCode: { } s } => Lang.F("Der Server antwortet mit HTTP {0}.", (int)s),
        HttpRequestException => Lang.T("Server nicht erreichbar. Prüfe Adresse, Verbindung und Zertifikat."),
        OperationCanceledException => Lang.T("Zeitüberschreitung beim Verbindungsaufbau."),
        System.Text.Json.JsonException => Lang.T("Unerwartete Antwort. Prüfe die Adresse und die Version des Servers."),
        _ => Lang.T("Die Aktion ist fehlgeschlagen. Bitte versuche es erneut.")
    };

    private void ToggleMode(object sender, RoutedEventArgs e)
    {
        pairing = !pairing;
        PasswordMode.Visibility = pairing ? Visibility.Collapsed : Visibility.Visible;
        CodeMode.Visibility = V(pairing);
        SwitchLabel.Text = pairing ? Lang.T("Mit Passwort anmelden") : Lang.T("Mit Code anmelden");
        SwitchIcon.Glyph = pairing ? "\uE8D7" : "\uE8EA";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SwitchMode, SwitchLabel.Text);
        Password.Password = Code.Text = "";
        Message(LoginError);
        // Erst nach dem Einblenden nimmt das Feld den Fokus an.
        if (pairing) DispatcherQueue.TryEnqueue(() => Code.Box.Focus(FocusState.Programmatic));
    }

    private CancellationTokenSource? connecting;
    private Session? remembered;
    private async void Restore(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= Restore;
        if (remembered == null) return;
        // Erst wenn die Oberfläche steht. Noch innerhalb von „Loaded“ stürzte die App auf manchen PCs ohne Meldung
        // ab, sobald sie mit dem gemerkten Stand auch die letzte Warteschlange zurückholte.
        var settled = new TaskCompletionSource();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, settled.SetResult);
        await settled.Task;
        if (closed) return;
        // Zweimal in Folge abgestürzt, auch ohne den gespeicherten Stand: nicht wieder von selbst laden.
        if (Program.Guard.Failures >= 2)
        {
            ShowStart(Lang.T("Jellycloud Music ist zuletzt beim Laden abgestürzt. „Erneut versuchen“ lädt deine Mediathek wieder."));
            return;
        }
        await Reconnect(remembered);
    }

    private async Task Reconnect(Session saved)
    {
        Address.Text = saved.Address;
        User.Text = saved.User;
        try
        {
            offline = new Offline(saved);
            // Nur ob es Kopien gibt; sie alle zu entschlüsseln, braucht erst der Offline-Modus.
            OpenOffline.Visibility = V(offline.Any);
        }
        catch { OpenOffline.Visibility = Visibility.Collapsed; }
        if (OpenLastState(saved)) { CrashLog.Note("Letzter Stand angezeigt"); return; }
        ShowStart();
        await LoginAsync(saved);
    }

    // Wartebildschirm für die gespeicherte Anmeldung; mit Meldung, wenn der Server nicht antwortet.
    private void ShowStart(string? problem = null)
    {
        Welcome.Visibility = Visibility.Collapsed;
        Starting.Visibility = Visibility.Visible;
        TitleBrand.Visibility = Visibility.Collapsed;
        sky?.Show(false);
        Breathe(false);
        StartRing.IsActive = problem == null;
        StartRing.Visibility = V(problem == null);
        StartText.Text = problem ?? Lang.T("Verbinde mit deinem Server …");
        StartRetry.Visibility = V(problem != null);
        StartOffline.Visibility = OpenOffline.Visibility;
        StartChange.Content = Lang.T("Anmeldung ändern");
    }

    private void ShowForm()
    {
        Starting.Visibility = Visibility.Collapsed;
        StartRing.IsActive = false;
        Welcome.Visibility = Visibility.Visible;
        TitleBrand.Visibility = Visibility.Collapsed;
        sky?.Show(true);
        Breathe(true);
    }

    private async void RetryStart(object sender, RoutedEventArgs e)
    {
        if (!busy && remembered != null) await Reconnect(remembered);
    }

    private void ChangeLogin(object sender, RoutedEventArgs e)
    {
        connecting?.Cancel();
        ShowForm();
    }

    private void SubmitKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || busy) return;
        e.Handled = true;
        Connect_Click(sender, e);
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (busy) { connecting?.Cancel(); return; }
        if (string.IsNullOrWhiteSpace(Address.Text))
        { Missing(Address, Lang.T("Bitte gib die Adresse deines Servers ein.")); return; }
        if (pairing && Code.Text.Length < CodeInput.Length)
        { Missing(Code.Box, Lang.T("Bitte gib die acht Zeichen deines Kopplungscodes ein.")); return; }
        if (!pairing && (string.IsNullOrWhiteSpace(User.Text) || Password.Password.Length == 0))
        { Missing(string.IsNullOrWhiteSpace(User.Text) ? User : Password, Lang.T("Bitte gib Benutzername und Passwort ein.")); return; }
        await LoginAsync(null);
    }

    // Zeigt die Meldung und springt in das Feld, in dem noch etwas fehlt.
    private void Missing(Control input, string message)
    {
        input.Focus(FocusState.Programmatic);
        Message(LoginError, message);
        Shake();
    }

    // Kurzes Kopfschütteln wie im Player, wenn die Anmeldung so nicht geht.
    private void Shake()
    {
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        var moves = new DoubleAnimationUsingKeyFrames();
        foreach (var (at, x) in new[] { (0, 0), (90, -9), (180, 8), (270, -5), (360, 3), (450, 0) })
            moves.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(at), Value = x });
        Storyboard.SetTarget(moves, SignInShift);
        Storyboard.SetTargetProperty(moves, "X");
        new Storyboard { Children = { moves } }.Begin();
    }

    // Die Marke atmet leise, solange die Anmeldung zu sehen ist.
    private Storyboard? breathing;
    private void Breathe(bool on)
    {
        breathing?.Stop();
        breathing = null;
        if (!on || !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        breathing = new Storyboard();
        foreach (var axis in new[] { "ScaleX", "ScaleY" })
        {
            var grow = new DoubleAnimation
            {
                To = 1.035, Duration = TimeSpan.FromSeconds(3.2), AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(grow, MarkScale);
            Storyboard.SetTargetProperty(grow, axis);
            breathing.Children.Add(grow);
        }
        breathing.Begin();
    }

    private async Task LoginAsync(Session? saved)
    {
        SetBusy(true);
        Message(LoginError);
        connecting = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        // Auch nach „Anmelden“ steht der Wartebildschirm, statt dass die Maske sekundenlang stehen bleibt.
        if (saved == null)
        {
            ShowStart();
            StartChange.Content = Lang.T("Abbrechen");
        }
        Downtify? candidate = null;
        try
        {
            // Nur beim Anmelden wird gesucht, wohin eine Adresse weiterleitet; eine gemerkte Anmeldung bleibt bei ihrer.
            var address = saved == null ? await Downtify.LocateAsync(Address.Text, connecting.Token) : Address.Text;
            candidate = new Downtify(address) { DeviceName = MyDeviceName };
            var session = await candidate.ConnectAsync(User.Text.Trim(), Password.Password,
                pairing ? Code.Text.Trim() : null, saved, connecting.Token);
            CrashLog.Hide(session.Address, session.User);
            var tracks = await candidate.LibraryAsync(false, connecting.Token);
            connecting.Token.ThrowIfCancellationRequested();
            // Erst jetzt leeren: Scheitert es vorher, stehen die Eingaben wieder in der Maske.
            Password.Password = Code.Text = "";
            if (Remember.IsChecked == true) SessionStore.Save(session);
            else SessionStore.Clear();
            remembered = Remember.IsChecked == true ? session : null;
            // Nach einer neuen Anmeldung bleibt nichts vom vorigen Konto liegen.
            if (saved == null || remembered == null) ForgetLibrary();
            if (saved == null) ResetRecentAccess(session, password: !pairing);
            server = candidate;
            candidate = null;
            offline = new Offline(session);
            ShowLibrary(tracks);
            if (saved != null && server is { SignedIn: true } api)
            {
                await api.KeepWebAlive(lifetime.Token);
                if (api != server) return;
                if (!api.SignedIn) KeepSession();
            }
            await SyncExtras();
        }
        catch (OperationCanceledException) when (connecting.IsCancellationRequested)
        {
            if (saved == null && server == null && !closed) ShowForm();
        }
        catch (Exception ex)
        {
            if (saved != null && ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
            {
                ClearSession();
                OpenOffline.Visibility = Visibility.Collapsed;
                offline = null;
            }
            // Nur eine ungültige Anmeldung führt zum Formular zurück, ein stummer Server nicht.
            var retry = saved != null && server == null && ex is not InvalidDataException
                and not HttpRequestException { StatusCode: HttpStatusCode.Unauthorized };
            if (retry) ShowStart(Describe(ex));
            else
            {
                Message(LoginError, Describe(ex));
                if (server == null) ShowForm();
                // Ein abgelehnter Code färbt die Kacheln, bis man wieder tippt.
                Code.Invalid = pairing;
                Shake();
            }
        }
        finally
        {
            connecting.Dispose();
            connecting = null;
            candidate?.Dispose();
            if (!closed) SetBusy(false);
            // Zurück in der Maske gehört der Fokus wieder auf „Anmelden“, nicht auf das erstbeste Feld.
            if (saved == null && !closed && Welcome.Visibility == Visibility.Visible) ConnectButton.Focus(FocusState.Programmatic);
        }
    }

    private void ClearSession()
    {
        remembered = null;
        ForgetLibrary();
        ForgetPhone();
        try { SessionStore.Clear(); }
        catch { Message(LoginError, Lang.T("Gespeicherte Anmeldung konnte nicht entfernt werden.")); }
    }

    private void Logout(object sender, RoutedEventArgs e)
    {
        StopLive();
        if (server != null) { ReleaseRecent(); settings.Last = null; SaveSettings(); ClearSession(); OpenOffline.Visibility = Visibility.Collapsed; offline = null; }
        else offline = null;
        CloseLibrary();
        // Nach dem Offline-Betrieb ist man noch angemeldet: gleich wieder verbinden.
        if (remembered != null && !busy) _ = Reconnect(remembered);
    }

    private void CloseLibrary()
    {
        User.Text = "";
        // Laufende Downloads enden mit der Anmeldung; was schon da ist, bleibt für dasselbe Konto liegen.
        StopStoring();
        server?.Dispose();
        server = null;
        behind = false;
        Ahead.Reset();
        sending.Clear();
        arrived.Clear();
        queued.Clear();
        posting.Clear();
        wishes = null;
        saved = null;
        savedFor = null;
        ResetBrowser();
        covers.Clear();
        ResetPlayer();
        if (remembered == null) { audioCache.Clear(); pictures.Clear(); }
        videos = [];
        posters.Clear();
        library = visible = [];
        Songs.ItemsSource = null;
        Library.Visibility = BackdropLayer.Visibility = Visibility.Collapsed;
        ShowForm();
        Password.Password = Code.Text = "";
        Message(Notice);
    }

    private void HandleError(Exception ex)
    {
        // Unter der Adresse läuft ein anderer Server. Der gemerkte Stand geht; die Anmeldung bleibt auf der
        // Platte, falls es nur das falsche Netz war.
        if (server is { ServerChanged: true })
        {
            StopLive();
            ForgetLibrary();
            remembered = null;
            CloseLibrary();
            Message(LoginError, Lang.T("Der Server hat sich geändert. Bitte neu anmelden."));
        }
        else if (ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
        {
            Logout(this, new RoutedEventArgs());
            Message(LoginError, Describe(ex));
        }
        else Message(Notice, Describe(ex));
    }

    private async void Reload(object sender, RoutedEventArgs e)
    {
        if (server == null) { OpenFiles(sender, e); return; }
        SyncRecent(true);
        SetBusy(true);
        Message(Notice);
        var source = server;
        if (behind)
        {
            await CatchUp(say: true, rescan: true);
            if (!closed) SetBusy(false);
            return;
        }
        try
        {
            var tracks = await source.LibraryAsync(true, lifetime.Token);
            // Wer selbst aktualisiert, will auch neue Cover: Die Reihe der neuen Alben bliebe sonst stehen.
            if (source == server && !closed) { pictures.Expire(); renewKept = true; drawnParts.Remove(HomeAdded); library = tracks; Reindex(); RenewCovers(all: true); RefreshView(); await SyncExtras(); }
        }
        catch (Exception ex) { if (!closed && server == source) HandleError(ex); }
        finally { if (!closed) SetBusy(false); }
    }

    private async void OpenFiles(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        SetBusy(true);
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            foreach (var ext in new[] { ".mp3", ".flac", ".m4a", ".aac", ".wav", ".wma", ".ogg", ".opus" })
                picker.FileTypeFilter.Add(ext);
            var files = await picker.PickMultipleFilesAsync();
            if (files.Count == 0) return;
            var tracks = new List<Track>(library);
            foreach (var file in files)
            {
                if (closed) return;
                if (tracks.Any(t => t.Id.Equals(file.Path, StringComparison.OrdinalIgnoreCase))) continue;
                MusicProperties? meta = null;
                try { meta = await file.Properties.GetMusicPropertiesAsync(); }
                catch { /* Missing tags do not prevent playback. */ }
                tracks.Add(new(file.Path, string.IsNullOrWhiteSpace(meta?.Title) ? file.DisplayName : meta.Title,
                    meta?.Artist ?? "", meta?.Album ?? "", meta?.Duration.TotalSeconds ?? 0,
                    true, file.Path, file.FileType.TrimStart('.'), AlbumArtist:meta?.AlbumArtist, TrackNumber:(int?)meta?.TrackNumber));
            }
            ShowLibrary(tracks.ToArray());
        }
        catch { Message(Library.Visibility == Visibility.Visible ? Notice : LoginError, Lang.T("Diese Dateien konnten nicht geöffnet werden.")); }
        finally { if (!closed) SetBusy(false); }
    }

    private void ShowLibrary(Track[] tracks)
    {
        library = tracks;
        Search.Text = "";
        Welcome.Visibility = Starting.Visibility = Visibility.Collapsed;
        StartRing.IsActive = false;
        TitleBrand.Visibility = Visibility.Visible;
        sky?.Show(false);
        Breathe(false);
        Library.Visibility = BackdropLayer.Visibility = Visibility.Visible;
        // Verschwindet die Anmeldung, landet der Fokus sonst sichtbar auf „Start“ und sieht wie eine zweite Auswahl aus.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => NavHome.Focus(FocusState.Pointer));
        SourceName.Text = server?.Current?.User ?? (offlineMode ? "Offline" : Lang.T("Lokale Musik"));
        Refresh.Text = server == null ? Lang.T("Dateien hinzufügen") : Lang.T("Aktualisieren");
        Refresh.Visibility = V(!offlineMode);
        Disconnect.Text = server == null ? Lang.T("Schließen") : Lang.T("Abmelden");
        ShowCapabilities();
        LoadRecent();
        Reindex();
        Go("Home");
        RestoreQueue();
        CrashLog.Note($"Mediathek gezeigt: {tracks.Length} Titel");
        StartLive();
        Settle();
    }

    private void ShowCapabilities()
    {
        PodcastLink.Visibility = V(server?.HasPodcasts == true);
        DownloadsLink.Visibility = V(server is { IsSubsonic: false });
        DevicesButton.Visibility = V(server is not { IsSubsonic: true });
        VideosLink.Visibility = V(server is { LibraryOnly: false });
        DiscoverLink.Visibility = V(server is { LibraryOnly: false });
    }

    private void UnloadCover(object sender, RoutedEventArgs e)
    {
        // Beim Umhängen, etwa in einen Dialog, meldet Windows das Entfernen erst nach dem erneuten Laden.
        if (!((Image)sender).IsLoaded) Drop((Image)sender);
    }

    private void Drop(Image image)
    {
        if (image.Tag is CancellationTokenSource pending) pending.Cancel();
        image.Tag = null;
        image.Source = null;
        Motion.Settle(image);
        if (image == Backdrop) backdropId = null;
    }

    private string? backdropId;
    // Der Seitenhintergrund wird winzig geladen und dadurch weich. Schrift auf Covern stünde sonst riesig hinter den Überschriften.
    private int Decode(Image image, int size) => image == Backdrop ? 48 : size;

    private void LoadCover(FrameworkElement sender, DataContextChangedEventArgs e) =>
        ShowCover((Image)sender, e.NewValue as Track);

    private async void ShowCover(Image image, Track? track)
    {
        // Neu laden würde den Hintergrund bei jedem Seitenwechsel aufblitzen lassen.
        if (image == Backdrop && track != null && image.Source != null && backdropId == track.Id) return;
        // Große Bilder tauschen erst, wenn das neue da ist. Zeilen und Kacheln werden wiederverwendet
        // und leeren sofort, sonst stünde kurz ein falsches Cover da.
        var large = image == Backdrop || image == LargeImage || image == Artwork;
        if (track == null) { Drop(image); return; }
        if (image.Tag is CancellationTokenSource pending) pending.Cancel();
        image.Tag = null;
        Motion.Settle(image);
        if (image == Backdrop) backdropId = track.Id;
        var seed = track.Key + (track.Album.Length == 0 ? track.Title : "");
        // Katalogtitel bringen ihre Bildadresse selbst mit.
        if (track.CoverUrl is { } address)
        {
            if (!large && !covers.ContainsKey("web:" + Decode(image, 300) + ":" + address)) image.Source = null;
            ShowWebCover(image, address, large ? 600 : 300);
            return;
        }
        if (!track.HasCover) { image.Source = Fallback(seed); return; }
        int size = image == LargeImage || image == Backdrop ? 600 :
            image.Parent is Canvas ? 600 : image == Artwork || image.Parent is Grid ? 150 : 300;
        var key = Decode(image, size) + ":" + track.Id;
        // Schon geladene Cover stehen sofort da. Ein Ersatzbild dazwischen würde flackern.
        if (covers.TryGetValue(key, out var cached)) { image.Source = cached; return; }
        if (!large) image.Source = null;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        image.Tag = request;
        var source = server;
        try
        {
            var bmp = new BitmapImage { DecodePixelWidth = Decode(image, size) };
            Task<byte[]?>? renewed = null;
            if (covers.TryGetValue(key, out var ready)) bmp = ready;
            // Eine Offline-Kopie bringt ihr Cover neben der Datei mit; das in der Datei kann veraltet sein.
            else if (track.LocalPath != null && offline?.Cover(track) is { } kept)
                await SetPicture(bmp, await File.ReadAllBytesAsync(kept, request.Token));
            else if (track.LocalPath is { } path)
            {
                await coverSlots.WaitAsync(request.Token);
                try
                {
                    var file = await StorageFile.GetFileFromPathAsync(path);
                    using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.MusicView, (uint)size, ThumbnailOptions.None);
                    if (thumbnail?.Type != ThumbnailType.Image) { if (!request.IsCancellationRequested) Put(image, Fallback(seed)); return; }
                    await bmp.SetSourceAsync(thumbnail);
                }
                finally { coverSlots.Release(); }
            }
            else if (source != null)
            {
                (var bytes, renewed) = await CoverPicture(source, track, size, request.Token);
                await SetPicture(bmp, bytes);
            }
            if (!request.IsCancellationRequested && source == server)
            {
                // Fragen zwei Stellen zugleich, bekommen beide dasselbe Bild: Nur so erreicht ein neues Cover jede.
                if (covers.TryGetValue(key, out var first)) bmp = first;
                else
                {
                    Keep(key, bmp);
                    if (track.LocalPath == null) coverOrigins[key] = (track, size, Stamp(track));
                }
                Put(image, bmp);
                Renew(bmp, renewed);
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (source == server && !closed) HandleError(ex);
        }
        catch (OperationCanceledException) { }
        // Fehlt das Bild, steht das Ersatzcover da.
        catch { if (!request.IsCancellationRequested) Put(image, Fallback(seed)); }
        finally { if (image.Tag == request) image.Tag = null; }
    }

    // Nur ein bisher leeres Bild blendet ein; ein Wechsel von Bild zu Bild geschieht ohne Lücke.
    private static void Put(Image image, Microsoft.UI.Xaml.Media.ImageSource source)
    {
        var empty = image.Source == null;
        image.Source = source;
        if (empty) Motion.FadeIn(image);
    }

    private void Keep(string key, BitmapImage picture)
    {
        if (covers.Count >= 300 && !covers.ContainsKey(key)) covers.Remove(covers.Keys.First());
        covers[key] = picture;
    }
}
