using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// „Geräte“ in der Player-Leiste: dieses Gerät und die anderen Player des Kontos, mit Fernsteuerung.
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

    // Die Warteschlange, die ein anderes Gerät übernehmen kann: nur Titel der Mediathek. Index -1, wenn der laufende keiner ist.
    private (Track[] Items, int Index) SharedQueue()
    {
        if (queue.Current is not { } current || !index.ContainsKey(current.Id)) return ([], -1);
        var mine = queue.Items.Where(t => index.ContainsKey(t.Id)).ToArray();
        return Device.QueueWindow(mine, queue.Items.Take(queue.Index).Count(t => index.ContainsKey(t.Id)));
    }

    // Die Wiedergabe eines anderen Geräts hier fortsetzen; dort wird dann pausiert.
    private async Task TakeOver(Downtify api, PlayerSession session, double position)
    {
        var ids = session.Queue.Contains(session.TrackId) ? session.Queue : [session.TrackId];
        var tracks = Music.Resolve(ids, index);
        var first = tracks.FirstOrDefault(t => t.Id == session.TrackId);
        if (first == null) { Message(Notice, "Der Titel liegt nicht in dieser Mediathek."); return; }
        queue.Set(tracks, first, keepOrder: true);
        playSource = null;
        seekAfterOpen = position;
        StartTrack(queue.Current!);
        await api.Transfer(session.Id, lifetime.Token);
    }

    private sealed class DevicesList
    {
        private readonly MainWindow window;
        private readonly Downtify? api;
        private readonly Flyout flyout;
        private readonly StackPanel others = new() { Spacing = 10 };
        private readonly TextBlock status = Muted("");
        private readonly TextBlock ownName = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock ownSong = Muted("");
        private readonly TextBlock renameNote = Muted("");
        private readonly Dictionary<string, Card> cards = new();
        private readonly Grid editor = Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
        private Dictionary<string, string> platforms = new();
        private DateTime polled;
        private bool polling, closed;

        public DevicesList(MainWindow window)
        {
            this.window = window;
            api = window.server;
            var content = new StackPanel { Width = 360, Spacing = 12, Padding = new Thickness(0, 0, 12, 0) };
            content.Children.Add(new TextBlock { Text = "Geräte", FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
            content.Children.Add(Own());
            if (api != null && !window.settings.LiveActivity) content.Children.Add(Off());
            content.Children.Add(others);
            content.Children.Add(status);
            status.Text = api == null ? "Andere Geräte erscheinen, sobald du mit deinem Server verbunden bist." : "Suche andere Geräte …";
            var scroll = new ScrollViewer { Content = content, MaxHeight = Math.Max(240, window.Root.ActualHeight - 170) };
            var style = new Style(typeof(FlyoutPresenter));
            style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 440.0));
            style.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, 2000.0));
            style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(20)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(18, 16, 6, 16)));
            flyout = new Flyout { Content = scroll, FlyoutPresenterStyle = style, Placement = FlyoutPlacementMode.Top };
            flyout.Closed += (_, _) => { closed = true; timer.Stop(); };
            timer.Tick += (_, _) => Tick();
        }

        public void Open(FrameworkElement at)
        {
            UpdateOwn();
            flyout.ShowAt(at);
            timer.Start();
            Start();
        }

        public void Close() => flyout.Hide();

        private async void Start()
        {
            if (api == null) return;
            await window.SyncDeviceName(api);
            UpdateOwn();
            try { platforms = await api.DevicePlatforms(window.lifetime.Token); }
            catch (Exception) { /* Ohne Liste richtet sich das Zeichen nach dem Namen. */ }
            await Poll();
        }

        private void Tick()
        {
            // Nach dem Abmelden gehört die Liste zu niemandem mehr.
            if (window.server != api) { Close(); return; }
            UpdateOwn();
            foreach (var card in cards.Values) card.Advance();
            var age = DateTime.UtcNow - polled;
            if (window.devicesChanged && age > TimeSpan.FromSeconds(1) || age > TimeSpan.FromSeconds(4)) _ = Poll();
        }

        private async Task Poll()
        {
            if (api == null || polling || closed || window.closed) return;
            polling = true;
            window.devicesChanged = false;
            try
            {
                var sessions = await api.Players(window.settings.PlayerId, window.lifetime.Token);
                if (closed || window.server != api) return;
                Show(sessions);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            { Close(); window.HandleError(ex); }
            catch (Exception ex) when (!closed) { status.Text = window.Describe(ex); status.Visibility = Visibility.Visible; }
            catch (Exception) { }
            finally { polling = false; polled = DateTime.UtcNow; }
        }

        // Bestehende Karten werden nur aufgefrischt, damit kein Regler unter den Fingern springt.
        private void Show(PlayerSession[] sessions)
        {
            foreach (var gone in cards.Keys.Except(sessions.Select(s => s.Id)).ToArray())
            {
                others.Children.Remove(cards[gone].Root);
                cards.Remove(gone);
            }
            foreach (var session in sessions)
            {
                if (!cards.TryGetValue(session.Id, out var card))
                {
                    cards[session.Id] = card = new Card(this, session.Id);
                    others.Children.Add(card.Root);
                }
                card.Update(session);
            }
            status.Text = "Gerade ist kein anderes Gerät aktiv. Starte dort etwas, dann erscheint es hier.";
            status.Visibility = V(sessions.Length == 0);
        }

        private UIElement Own()
        {
            var panel = new StackPanel { Spacing = 8 };
            var head = new Grid { ColumnSpacing = 12 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var accent = (Brush)Application.Current.Resources["Accent"];
            head.Children.Add(new FontIcon { Glyph = DeviceGlyph(DeviceKind.Computer), FontSize = 26, Foreground = accent, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) });
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock { Text = "Dieses Gerät", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = accent });
            text.Children.Add(ownName);
            text.Children.Add(ownSong);
            Grid.SetColumn(text, 1);
            head.Children.Add(text);

            var box = new TextBox { MaxLength = Device.NameLimit, Text = window.MyDeviceName, PlaceholderText = Device.DefaultName(Environment.MachineName) };
            AutomationProperties.SetName(box, "Name dieses Geräts");
            editor.ColumnSpacing = 8;
            editor.Visibility = Visibility.Collapsed;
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
                    await window.SyncDeviceName(api);
                }
                UpdateOwn();
            }
            var save = Pill("Speichern", null, Save);
            Grid.SetColumn(save, 1);
            editor.Children.Add(save);
            box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; window.Run(Save); } };

            var rename = Icon("\uE70F", "Name ändern", () =>
            {
                box.Text = window.settings.DeviceRenamePending ? window.MyDeviceName : window.knownName ?? window.MyDeviceName;
                editor.Visibility = V(editor.Visibility != Visibility.Visible);
                UpdateOwn();
                if (editor.Visibility == Visibility.Visible) box.Focus(FocusState.Programmatic);
                return Task.CompletedTask;
            });
            rename.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(rename, 2);
            head.Children.Add(rename);

            panel.Children.Add(head);
            panel.Children.Add(editor);
            panel.Children.Add(renameNote);
            return Frame(panel);
        }

        private void UpdateOwn()
        {
            var shown = api == null ? window.MyDeviceName : window.knownName ?? window.MyDeviceName;
            ownName.Text = shown;
            var state = window.CurrentState();
            ownSong.Text = state.Track is not { } track || state.State == "stopped" ? "Gerade läuft nichts"
                : $"{(state.State == "playing" ? "Läuft" : "Pausiert")}: {Line(track.Title, track.Artist)}";
            // Ohne Passwort darf die App den Namen beim Server nicht ändern.
            var later = api != null && !api.SignedIn;
            var waiting = (window.settings.DeviceRenamePending || shown == Device.OldName) && shown != window.MyDeviceName;
            renameNote.Text = waiting ? $"Der neue Name „{window.MyDeviceName}“ gilt ab der nächsten Anmeldung."
                : later ? "Ein neuer Name gilt ab der nächsten Anmeldung." : "";
            renameNote.Visibility = V(renameNote.Text.Length > 0 && (waiting || editor.Visibility == Visibility.Visible));
        }

        private UIElement Off()
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(Muted("„Live-Aktivität und Fernsteuerung“ ist aus: Andere Geräte sehen diesen PC nicht und können ihn nicht steuern."));
            panel.Children.Add(Pill("Einschalten", null, () =>
            {
                window.settings.LiveActivity = true;
                window.LiveSwitch.IsOn = true;
                window.SaveSettings();
                others.DispatcherQueue.TryEnqueue(() => panel.Visibility = Visibility.Collapsed);
                return Task.CompletedTask;
            }));
            return panel;
        }

        // Ein anderes Gerät mit allem, was sich dort bedienen lässt.
        private sealed class Card
        {
            private readonly DevicesList list;
            private readonly string id;
            private readonly FontIcon icon = new() { FontSize = 26, VerticalAlignment = VerticalAlignment.Center };
            private readonly TextBlock name = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            private readonly TextBlock title = new() { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            private readonly TextBlock detail = Muted("");
            private readonly TextBlock elapsed = Muted(""), total = Muted("");
            private readonly Slider position = new() { Minimum = 0, Maximum = 1, IsThumbToolTipEnabled = false };
            private readonly Slider volume = new() { Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
            private readonly Grid volumeRow;
            private readonly Button toggle, send;
            private readonly DispatcherTimer seek = new() { Interval = TimeSpan.FromMilliseconds(350) };
            private readonly DispatcherTimer louder = new() { Interval = TimeSpan.FromMilliseconds(350) };
            private PlayerSession? session;
            // Kurz nach einer Bedienung zählt, was hier eingestellt wurde; das Gerät meldet es erst danach.
            private DateTime seen, holdState, holdPosition, holdVolume;
            private double at;
            private bool paused, updating;

            public Border Root { get; }

            public Card(DevicesList list, string id)
            {
                this.list = list;
                this.id = id;
                var panel = new StackPanel { Spacing = 8 };

                var head = Columns(GridLength.Auto, new GridLength(1, GridUnitType.Star));
                head.ColumnSpacing = 12;
                head.Children.Add(icon);
                Grid.SetColumn(name, 1);
                head.Children.Add(name);
                panel.Children.Add(head);

                var song = new StackPanel();
                song.Children.Add(title);
                song.Children.Add(detail);
                panel.Children.Add(song);

                var time = Columns(GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
                time.ColumnSpacing = 10;
                elapsed.VerticalAlignment = total.VerticalAlignment = VerticalAlignment.Center;
                elapsed.FontSize = total.FontSize = 12;
                Grid.SetColumn(position, 1);
                Grid.SetColumn(total, 2);
                time.Children.Add(elapsed);
                time.Children.Add(position);
                time.Children.Add(total);
                panel.Children.Add(time);

                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
                toggle = list.Icon("\uF5B0", "Wiedergabe", () =>
                {
                    var action = paused ? "play" : "pause";
                    // Die Uhr hält an oder läuft weiter, ohne auf die Antwort zu warten.
                    at = Now;
                    seen = DateTime.UtcNow;
                    paused = !paused;
                    holdState = DateTime.UtcNow.AddSeconds(4);
                    Draw();
                    return Send(api => api.Command(id, action, list.window.lifetime.Token));
                });
                buttons.Children.Add(list.Icon("\uE892", "Zurück", () => Send(api => api.Command(id, "previous", list.window.lifetime.Token))));
                buttons.Children.Add(toggle);
                buttons.Children.Add(list.Icon("\uE893", "Weiter", () => Send(api => api.Command(id, "next", list.window.lifetime.Token))));
                panel.Children.Add(buttons);

                volumeRow = Columns(GridLength.Auto, new GridLength(1, GridUnitType.Star));
                volumeRow.ColumnSpacing = 12;
                volumeRow.Children.Add(new FontIcon { Glyph = "\uE767", FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(volume, 1);
                volumeRow.Children.Add(volume);
                panel.Children.Add(volumeRow);

                var actions = new WrapPanel();
                send = list.Pill("Meinen Titel dort abspielen", "\uE72A", Hand);
                actions.Children.Add(send);
                actions.Children.Add(list.Pill("Hier weiterhören", "\uE896", () =>
                    list.api is { } api && session is { } now ? list.window.TakeOver(api, now, Now) : Task.CompletedTask));
                panel.Children.Add(actions);
                Root = Frame(panel);

                position.ValueChanged += (_, e) =>
                {
                    if (updating) return;
                    at = e.NewValue;
                    seen = DateTime.UtcNow;
                    holdPosition = DateTime.UtcNow.AddSeconds(4);
                    elapsed.Text = Track.Clock(at);
                    seek.Stop();
                    seek.Start();
                };
                seek.Tick += (_, _) =>
                {
                    seek.Stop();
                    var to = position.Value;
                    list.window.Run(() => Send(api => api.Command(id, "seek", list.window.lifetime.Token, position: to)));
                };
                volume.ValueChanged += (_, _) =>
                {
                    if (updating) return;
                    holdVolume = DateTime.UtcNow.AddSeconds(4);
                    louder.Stop();
                    louder.Start();
                };
                louder.Tick += (_, _) =>
                {
                    louder.Stop();
                    var level = volume.Value / 100;
                    list.window.Run(() => Send(api => api.Command(id, "volume", list.window.lifetime.Token, level: level)));
                };
            }

            private double Now
            {
                get
                {
                    var value = at + (paused || session == null ? 0 : (DateTime.UtcNow - seen).TotalSeconds);
                    return session is { Duration: > 0 } s ? Math.Min(value, s.Duration) : value;
                }
            }

            public void Update(PlayerSession next)
            {
                // Ein anderer Titel gilt sofort, auch kurz nach dem Spulen.
                var changed = session?.TrackId != next.TrackId;
                session = next;
                var now = DateTime.UtcNow;
                if (now >= holdState) paused = next.Paused;
                if (changed || now >= holdPosition) { at = next.Position; seen = now; }
                var platform = list.platforms.GetValueOrDefault(next.Id.Split(':')[0], "");
                icon.Glyph = DeviceGlyph(Device.KindOf(next.Id, next.Name, platform));
                name.Text = next.Name;
                title.Text = next.Title;
                updating = true;
                position.IsEnabled = next.Duration > 0;
                position.Maximum = Math.Max(1, next.Duration);
                total.Text = Track.Clock(next.Duration);
                if (next.Volume is { } level && now >= holdVolume) volume.Value = level * 100;
                updating = false;
                volumeRow.Visibility = V(next.Volume != null);
                AutomationProperties.SetName(position, "Position auf " + next.Name);
                AutomationProperties.SetName(volume, "Lautstärke auf " + next.Name);
                var shared = list.window.SharedQueue().Index >= 0;
                send.IsEnabled = shared;
                ToolTipService.SetToolTip(send, shared ? null : "Geht mit einem Titel aus der Mediathek");
                Draw();
            }

            public void Advance() => Draw();

            private void Draw()
            {
                if (session is not { } s) return;
                detail.Text = string.Join("  ·  ", new[] { s.Artist, paused ? "Pausiert" : "Läuft" }.Where(x => x.Length > 0));
                ((FontIcon)toggle.Content).Glyph = paused ? "\uF5B0" : "\uF8AE";
                AutomationProperties.SetName(toggle, paused ? "Fortsetzen" : "Anhalten");
                ToolTipService.SetToolTip(toggle, paused ? "Fortsetzen" : "Anhalten");
                if (seek.IsEnabled) return;
                var value = Now;
                updating = true;
                position.Value = value;
                updating = false;
                elapsed.Text = Track.Clock(value);
            }

            private async Task Send(Func<Downtify, Task> command)
            {
                if (list.api is not { } api) return;
                try { await command(api); }
                catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound)
                { list.window.Message(list.window.Notice, $"„{session?.Name}“ ist nicht mehr verbunden."); }
                list.window.devicesChanged = true;
            }

            // Den laufenden Titel samt Warteschlange dort abspielen und hier pausieren.
            private async Task Hand()
            {
                var window = list.window;
                var (items, current) = window.SharedQueue();
                if (current < 0) return;
                var from = window.media == null ? 0 : window.player.PlaybackSession.Position.TotalSeconds;
                await Send(async api =>
                {
                    await api.Load(id, items.Select(t => t.Id).ToArray(), current, from, window.lifetime.Token);
                    if (window.loading != null) window.StopSource();
                    else window.player.Pause();
                    window.UpdatePlayer();
                });
            }
        }

        private static Border Frame(UIElement child) => new()
        {
            Background = Ink(255, 255, 255, 14), CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 12, 14, 12), Child = child
        };

        private static TextBlock Muted(string text) => new()
        {
            Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["Muted"]
        };

        private static Grid Columns(params GridLength[] widths)
        {
            var grid = new Grid();
            foreach (var width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            return grid;
        }

        private static string Line(string title, string artist) => artist.Length == 0 ? title : title + " – " + artist;

        private Button Icon(string glyph, string label, Func<Task> action)
        {
            var button = new Button
            {
                Content = new FontIcon { Glyph = glyph, FontSize = 16 }, Style = (Style)Application.Current.Resources["IconButton"],
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(button, label);
            ToolTipService.SetToolTip(button, label);
            button.Click += (_, _) => window.Run(action);
            return button.Press(1.12f, .9f);
        }

        private Button Pill(string label, string? glyph, Func<Task> action)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (glyph != null) content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
            content.Children.Add(new TextBlock { Text = label });
            var button = new PillButton
            {
                Content = content, Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(16, 0, 16, 0),
                MinHeight = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Left
            };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => window.Run(action, button);
            return button;
        }
    }
}
