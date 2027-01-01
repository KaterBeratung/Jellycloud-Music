using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// „Geräte“ in der Player-Leiste: wo die Musik gerade ist, und darunter die Geräte, zu denen sie mit einem Klick
// wechselt. Bedient wird ein anderes Gerät in der gespiegelten Player-Leiste.
public sealed partial class MainWindow
{
    // So heißt dieses Gerät gerade beim Server; das sehen die anderen.
    private string? knownName;
    private bool devicesChanged;
    private DevicesList? devices;

    private string MyDeviceName => settings.DeviceName ?? Device.DefaultName(Environment.MachineName);

    private async Task SyncDeviceName(Downtify api)
    {
        try
        {
            var chosen = settings.DeviceRenamePending ? MyDeviceName : null;
            var name = await api.SyncDeviceName(chosen, lifetime.Token);
            if (api != server) return;
            knownName = name;
            if (chosen != null && name == chosen && chosen == MyDeviceName)
            {
                settings.DeviceRenamePending = false;
                SaveSettings();
            }
        }
        catch (Exception) { /* Beim nächsten Start oder Öffnen der Liste noch einmal. */ }
    }

    private void ShowDevices(object sender, RoutedEventArgs e)
    {
        devices?.Close();
        devices = new DevicesList(this);
        devices.Open((FrameworkElement)sender);
    }

    private static string DeviceGlyph(DeviceKind kind) => kind switch
    {
        DeviceKind.Computer => "\uE977",
        DeviceKind.Phone => "\uE8EA",
        DeviceKind.Tablet => "\uE70A",
        DeviceKind.Browser => "\uE774",
        _ => "\uE7F5"
    };

    // Die Warteschlange, die ein anderes Gerät übernehmen kann: Titel der Mediathek und gestreamte, ohne Radio,
    // Podcasts und Videos. Index -1, wenn der laufende nicht dazugehört.
    private (Track[] Items, int Index) SharedQueue()
    {
        bool Shareable(Track t) => t.Stream != null || index.ContainsKey(t.Id);
        if (queue.Current is not { } current || !Shareable(current)) return ([], -1);
        var mine = queue.Items.Where(Shareable).ToArray();
        return Device.QueueWindow(mine, queue.Items.Take(queue.Index).Count(Shareable));
    }

    private sealed class DevicesList
    {
        private readonly MainWindow window;
        private readonly Downtify? api;
        private readonly Flyout flyout;
        private readonly FontIcon whereIcon = new() { FontSize = 26, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock where = new() { FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock song = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock heading = new() { Text = Lang.T("Wechseln zu"), FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(2, 4, 0, -6) };
        private readonly StackPanel rows = new() { Spacing = 4 };
        private readonly Dictionary<string, Row> known = new();
        private readonly TextBlock status = Muted("");
        private readonly TextBlock own = Muted("");
        private readonly TextBlock renameNote = Muted("");
        private readonly Grid editor = new() { ColumnSpacing = 8, Visibility = Visibility.Collapsed };
        private readonly StackPanel unlock = new() { Spacing = 8, Visibility = Visibility.Collapsed };
        private readonly PasswordBox password = new() { PlaceholderText = Lang.T("Passwort") };
        private readonly TextBlock wrong = Muted("");
        private readonly TextBlock trouble = Muted("");
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
        private Dictionary<string, string> platforms = new();
        private PlayerSession[] sessions = [];
        private DateTime polled;
        private bool polling, asked, switching, closed;

        public DevicesList(MainWindow window)
        {
            this.window = window;
            api = window.server;
            var content = new StackPanel { Width = 320, Spacing = 12, Padding = new Thickness(0, 0, 12, 0) };
            content.Children.Add(new TextBlock { Text = Lang.T("Geräte"), FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
            content.Children.Add(Current());
            content.Children.Add(trouble);
            content.Children.Add(heading);
            content.Children.Add(rows);
            content.Children.Add(status);
            if (api != null && !window.settings.LiveActivity) content.Children.Add(Off());
            content.Children.Add(Footer());
            var scroll = new ScrollViewer { Content = content, MaxHeight = Math.Max(240, window.Root.ActualHeight - 170) };
            var style = new Style(typeof(FlyoutPresenter));
            style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 400.0));
            style.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, 2000.0));
            style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(20)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(18, 16, 6, 16)));
            flyout = new Flyout { Content = scroll, FlyoutPresenterStyle = style, Placement = FlyoutPlacementMode.Top };
            flyout.Closed += (_, _) => { closed = true; timer.Stop(); };
            timer.Tick += (_, _) => Tick();
        }

        public void Open(FrameworkElement at)
        {
            // Was die gespiegelte Leiste schon weiß, steht sofort da.
            sessions = window.others;
            Draw();
            flyout.ShowAt(at);
            timer.Start();
            Start();
        }

        public void Close() => flyout.Hide();

        private async void Start()
        {
            if (api == null) return;
            await window.SyncDeviceName(api);
            try { platforms = await api.DevicePlatforms(window.lifetime.Token); }
            catch (Exception) { /* Ohne Liste richtet sich das Zeichen nach dem Namen. */ }
            await Poll();
        }

        private void Tick()
        {
            // Nach dem Abmelden gehört die Liste zu niemandem mehr.
            if (window.server != api) { Close(); return; }
            Draw();
            var age = DateTime.UtcNow - polled;
            if (window.devicesChanged && age > TimeSpan.FromSeconds(1) || age > TimeSpan.FromSeconds(4)) _ = Poll();
        }

        private async Task Poll()
        {
            if (api == null || polling || switching || closed || window.closed) return;
            polling = true;
            window.devicesChanged = false;
            try
            {
                var found = await api.Players(window.settings.PlayerId, window.lifetime.Token);
                if (closed || switching || window.server != api) return;
                sessions = found;
                asked = true;
                polled = DateTime.UtcNow;
                // Die Leiste dahinter zeigt denselben Stand.
                if (!window.LocalPlays) { window.others = found; window.ChooseMirror(); }
                Draw();
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            { Close(); window.HandleError(ex); }
            catch (Exception ex) when (!closed) { status.Text = window.Describe(ex); status.Visibility = Visibility.Visible; polled = DateTime.UtcNow; }
            catch (Exception) { }
            finally { polling = false; }
        }

        private DeviceKind KindOf(PlayerSession s) => KindOf(s.Id, s.Name);

        private DeviceKind KindOf(string id, string name) => Device.KindOf(id, name, platforms.GetValueOrDefault(id.Split(':')[0], ""));

        // Oben das Gerät mit der Musik, darunter alle anderen. Vorhandene Zeilen bleiben stehen, damit nichts springt.
        private void Draw()
        {
            if (switching) return;
            var source = window.Elsewhere(sessions);
            string title, artist;
            var paused = false;
            if (source != null)
            {
                (title, artist) = (TitleOf(source.Track), source.Track.Artist);
                paused = window.mirror is { } clock && clock.Session.Id == source.Id ? clock.Paused : source.Paused;
            }
            else
            {
                var track = window.queue.Current;
                (title, artist) = (track?.Title ?? "", track?.Artist ?? "");
                paused = !window.LocalPlays;
            }
            whereIcon.Glyph = source != null ? DeviceGlyph(KindOf(source)) : DeviceGlyph(DeviceKind.Computer);
            var active = source == null || (window.mirror is { } shown && shown.Session.Id == source.Id ? shown.Active : !source.Paused);
            where.Text = source == null ? Lang.T("Dieser PC") : (active ? Lang.T("Wiedergabe über ") : Lang.T("Pausiert auf ")) + source.ShownName;
            song.Text = title.Length == 0 ? Lang.T("Gerade läuft nichts")
                : string.Join("  ·  ", new[] { title, artist, paused && active ? Lang.T("Pausiert") : "" }.Where(x => x.Length > 0));

            // Was sich übergeben lässt, hängt davon ab, was wo läuft.
            string? blocked = null;
            var streamed = false;
            if (source != null)
            {
                if (!window.index.ContainsKey(source.Track.Id) && !source.Track.Id.StartsWith(RemoteSong.Streamed, StringComparison.Ordinal))
                    blocked = Lang.T("Radio, Podcasts und Videos lassen sich nicht übergeben.");
                streamed = !window.index.ContainsKey(source.Track.Id);
            }
            else
            {
                var (items, current) = window.SharedQueue();
                if (current < 0) blocked = window.queue.Current == null ? Lang.T("Starte erst etwas, dann kannst du es auf ein anderes Gerät geben.")
                    : Lang.T("Radio, Podcasts und Videos lassen sich nicht übergeben.");
                else streamed = items[current].Stream != null;
            }

            // Erst wer gerade etwas spielt oder pausiert hat, dann wer nur die App offen hat.
            var targets = sessions.Where(s => s.Id != source?.Id).Select(s => (Key: s.Id, Label: s.ShownName, Kind: KindOf(s)))
                .Concat(window.Idle(sessions).Select(d => (Key: d.Id, Label: Device.ShownName(d.Name), Kind: KindOf(d.Id, d.Name)))).ToList();
            if (source != null) targets.Insert(0, (Key: "", Label: Lang.T("Dieser PC"), Kind: DeviceKind.Computer));
            foreach (var gone in known.Keys.Except(targets.Select(t => t.Key)).ToArray())
            {
                rows.Children.Remove(known[gone].Root);
                known.Remove(gone);
            }
            for (var i = 0; i < targets.Count; i++)
            {
                var (key, label, kind) = targets[i];
                if (!known.TryGetValue(key, out var row))
                {
                    known[key] = row = new Row(this, key);
                    rows.Children.Insert(Math.Min(i, rows.Children.Count), row.Root);
                }
                // Der Browser-Player von Downtify übernimmt nur Titel der Mediathek.
                var browser = key.Length > 0 && streamed && kind == DeviceKind.Browser;
                row.Show(DeviceGlyph(kind), label, browser ? Lang.T("Nur Titel aus der Mediathek") : "", blocked == null && !browser);
            }
            heading.Visibility = V(targets.Count > 0);
            var empty = api == null ? Lang.T("Andere Geräte erscheinen, sobald du mit deinem Server verbunden bist.")
                : !asked && targets.Count == 0 ? Lang.T("Suche andere Geräte …")
                : targets.Count == 0 ? Lang.T("Gerade ist kein anderes Gerät verbunden.") : blocked ?? "";
            status.Text = empty;
            status.Visibility = V(empty.Length > 0);
            trouble.Text = window.reportProblem is { } problem ? Lang.T("Andere Geräte sehen diesen PC gerade nicht. ") + problem : "";
            trouble.Visibility = V(trouble.Text.Length > 0);
            UpdateOwn();
        }

        private async Task Switch(string key)
        {
            if (api == null || switching) return;
            var source = window.Elsewhere(sessions);
            var target = key.Length == 0 ? null : sessions.FirstOrDefault(s => s.Id == key);
            var idle = key.Length > 0 && target == null ? window.Idle(sessions).FirstOrDefault(d => d.Id == key) : null;
            if (key.Length > 0 && target == null && idle == null) return;
            var position = source == null ? 0
                : window.mirror is { } clock && clock.Session.Id == source.Id ? clock.Position(DateTime.UtcNow)
                : source.Position + (source.Paused ? 0 : (DateTime.UtcNow - polled).TotalSeconds);
            switching = true;
            var row = known[key];
            row.Busy(true);
            try
            {
                if (await (idle != null ? window.SendToIdle(api, source, position, idle) : window.SwitchTo(api, source, position, target))) Close();
            }
            catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound)
            {
                window.Message(window.Notice, Lang.F("„{0}“ ist nicht mehr verbunden.", idle != null ? Device.ShownName(idle.Name) : target?.ShownName));
                polled = default;
            }
            finally
            {
                switching = false;
                row.Busy(false);
            }
        }

        // Das Gerät, auf dem die Musik gerade ist, hervorgehoben in der Akzentfarbe.
        private Border Current()
        {
            var ink = Ink(21, 17, 39);
            whereIcon.Foreground = where.Foreground = song.Foreground = ink;
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(where);
            text.Children.Add(song);
            var grid = new Grid { ColumnSpacing = 14 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(whereIcon);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            return new Border
            {
                Background = (Brush)Application.Current.Resources["Accent"], CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16, 14, 16, 14), Child = grid
            };
        }

        // Klein unten: wann Geräte erscheinen, und unauffällig der eigene Name.
        private StackPanel Footer()
        {
            var panel = new StackPanel { Spacing = 6 };
            var hint = Muted(Lang.T("Ein Gerät erscheint, sobald dort die App geöffnet ist."));
            hint.FontSize = 12;
            panel.Children.Add(hint);

            var box = new TextBox { MaxLength = Device.NameLimit, PlaceholderText = Device.DefaultName(Environment.MachineName) };
            AutomationProperties.SetName(box, Lang.T("Name dieses Geräts"));
            editor.ColumnDefinitions.Add(new ColumnDefinition());
            editor.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            editor.Children.Add(box);
            async Task Save()
            {
                var name = Device.CleanName(box.Text);
                var standard = Device.DefaultName(Environment.MachineName);
                window.settings.DeviceName = name.Length == 0 || name == standard ? null : name;
                window.settings.DeviceRenamePending = true;
                window.SaveSettings();
                editor.Visibility = Visibility.Collapsed;
                if (api != null)
                {
                    api.DeviceName = window.MyDeviceName;
                    await Rename(api);
                    // Umbenennen darf nur eine Web-Sitzung. Fehlt sie oder ist sie abgelaufen, einmal nach dem Passwort fragen.
                    if (window.settings.DeviceRenamePending && !api.SignedIn && window.server == api)
                    {
                        password.Password = wrong.Text = "";
                        wrong.Visibility = Visibility.Collapsed;
                        unlock.Visibility = Visibility.Visible;
                        password.Focus(FocusState.Programmatic);
                    }
                }
                UpdateOwn();
            }
            var save = Pill(Lang.T("Speichern"), Save);
            Grid.SetColumn(save, 1);
            editor.Children.Add(save);
            box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; window.Run(Save); } };

            own.FontSize = renameNote.FontSize = 12;
            own.VerticalAlignment = VerticalAlignment.Center;
            own.TextTrimming = TextTrimming.CharacterEllipsis;
            own.TextWrapping = TextWrapping.NoWrap;
            var rename = new HyperlinkButton { Content = Lang.T("Umbenennen"), FontSize = 12, Padding = new Thickness(6, 2, 6, 2) };
            AutomationProperties.SetName(rename, Lang.T("Diesen PC umbenennen"));
            rename.Click += (_, _) =>
            {
                box.Text = window.settings.DeviceRenamePending ? window.MyDeviceName : window.knownName ?? window.MyDeviceName;
                editor.Visibility = V(editor.Visibility != Visibility.Visible);
                UpdateOwn();
                if (editor.Visibility == Visibility.Visible) box.Focus(FocusState.Programmatic);
            };
            var line = new Grid { ColumnSpacing = 6 };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(own);
            Grid.SetColumn(rename, 1);
            line.Children.Add(rename);
            panel.Children.Add(line);
            panel.Children.Add(editor);
            panel.Children.Add(Unlock());
            panel.Children.Add(renameNote);
            return panel;
        }

        // Gleicht den Namen ab. Was dabei an der Web-Sitzung passiert ist, bleibt gespeichert, und die anderen
        // sehen den neuen Namen mit der nächsten Meldung, die deshalb gleich kommt.
        private async Task Rename(Downtify server)
        {
            var signedIn = server.SignedIn;
            await window.SyncDeviceName(server);
            if (signedIn && !server.SignedIn && window.server == server) window.KeepSession();
            if (!window.settings.DeviceRenamePending)
            {
                window.pace.Again();
                // Bei verbundenen Geräten ohne Wiedergabe liest der Server den Namen nur beim Verbinden.
                window.reconnect?.Cancel();
            }
        }

        private StackPanel Unlock()
        {
            var why = Muted(Lang.T("Damit der Name sofort gilt, verlangt Downtify einmal dein Passwort. Es wird nicht gespeichert."));
            AutomationProperties.SetName(password, Lang.T("Passwort"));
            async Task SignIn()
            {
                if (api == null || window.server != api || password.Password.Length == 0) return;
                try
                {
                    await api.SignInWeb(api.Current!.User, password.Password, window.lifetime.Token);
                    window.KeepSession();
                    window.RecentUnlocked();
                    await Rename(api);
                    unlock.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex) when (ex is ApiException or HttpRequestException)
                {
                    wrong.Text = window.Describe(ex);
                    wrong.Visibility = Visibility.Visible;
                }
                password.Password = "";
                UpdateOwn();
            }
            password.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; window.Run(SignIn); } };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(Pill(Lang.T("Anmelden"), SignIn));
            buttons.Children.Add(Pill(Lang.T("Abbrechen"), () =>
            {
                password.Password = "";
                unlock.Visibility = Visibility.Collapsed;
                UpdateOwn();
                return Task.CompletedTask;
            }));
            unlock.Children.Add(why);
            unlock.Children.Add(password);
            unlock.Children.Add(wrong);
            unlock.Children.Add(buttons);
            return unlock;
        }

        private void UpdateOwn()
        {
            var shown = api == null ? window.MyDeviceName : window.knownName ?? window.MyDeviceName;
            own.Text = Lang.F("Dieser PC heißt „{0}“", shown);
            // Wer die Passwortfrage abbricht, bekommt den neuen Namen erst mit der nächsten Anmeldung.
            var waiting = (window.settings.DeviceRenamePending || shown == Device.OldName) && shown != window.MyDeviceName;
            renameNote.Text = waiting ? Lang.F("Der neue Name „{0}“ gilt ab der nächsten Anmeldung.", window.MyDeviceName) : "";
            renameNote.Visibility = V(waiting && unlock.Visibility != Visibility.Visible);
        }

        private StackPanel Off()
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(Muted(Lang.T("„Live-Aktivität und Fernsteuerung“ ist aus: Andere Geräte sehen diesen PC nicht und können ihn nicht steuern.")));
            panel.Children.Add(Pill(Lang.T("Einschalten"), () =>
            {
                window.settings.LiveActivity = true;
                window.LiveSwitch.IsOn = true;
                window.SaveSettings();
                panel.DispatcherQueue.TryEnqueue(() => panel.Visibility = Visibility.Collapsed);
                return Task.CompletedTask;
            }));
            return panel;
        }

        // Eine Zeile unter „Wechseln zu“: ein Klick genügt.
        private sealed class Row
        {
            private readonly FontIcon icon = new() { FontSize = 20 };
            private readonly TextBlock name = new() { FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            private readonly TextBlock note = Muted("");
            private readonly ProgressRing ring = new() { Width = 18, Height = 18, MinWidth = 0, MinHeight = 0, IsActive = false, Visibility = Visibility.Collapsed };

            public Button Root { get; }

            public Row(DevicesList list, string key)
            {
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(name);
                text.Children.Add(note);
                var grid = new Grid { ColumnSpacing = 14 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(icon);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                Grid.SetColumn(ring, 2);
                grid.Children.Add(ring);
                Root = new Button
                {
                    Content = grid, MinHeight = 48, Padding = new Thickness(14, 8, 14, 8), CornerRadius = new CornerRadius(14),
                    Background = Ink(255, 255, 255, 14), BorderThickness = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                Root.Click += (_, _) => list.window.Run(() => list.Switch(key));
            }

            public void Show(string glyph, string label, string hint, bool enabled)
            {
                icon.Glyph = glyph;
                name.Text = label;
                note.Text = hint;
                note.Visibility = V(hint.Length > 0);
                Root.IsEnabled = enabled;
                AutomationProperties.SetName(Root, Lang.F("Zu {0} wechseln", label));
            }

            public void Busy(bool on)
            {
                ring.IsActive = on;
                ring.Visibility = V(on);
            }
        }

        private static TextBlock Muted(string text) => new()
        {
            Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["Muted"]
        };

        private Button Pill(string label, Func<Task> action)
        {
            var button = new PillButton
            {
                Content = label, Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(16, 0, 16, 0),
                MinHeight = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Left
            };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => window.Run(action, button);
            return button;
        }
    }
}
