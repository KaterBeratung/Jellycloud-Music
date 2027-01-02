using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace JellycloudMusic;

// Baukasten für die Seiten der Serverfunktionen: Überschriften, Karten, Zeilen, Regler und Coverreihen.
public sealed partial class MainWindow
{
    // Eine Seite besteht aus ihrem Bauplan. Neu laden heißt: noch einmal bauen.
    private sealed record View(string Nav, Func<PageKit, Task> Build, bool NeedsServer = true);

    private sealed record Tile(string Title, string Subtitle, string? Image, Func<Task> Open,
        bool Round = false, bool OnServer = false, FrameworkElement? Line = null, Track? Art = null,
        PickedList? Drawn = null, Action<FrameworkElement, Windows.Foundation.Point?>? Menu = null, MixStyle? Style = null, NetList? Net = null);

    private sealed class PageKit(MainWindow window, StackPanel panel, Downtify? api, CancellationToken token)
    {
        // Nur Seiten mit NeedsServer: false kommen ohne Server hierher, und die fragen nicht danach.
        public Downtify Api => api!;
        public CancellationToken Ct => token;
        public StackPanel Panel => panel;

        private static Brush Muted => (Brush)Application.Current.Resources["Muted"];

        public T Add<T>(T element) where T : UIElement
        {
            panel.Children.Add(element);
            return element;
        }

        public StackPanel Title(string title, string subtitle = "", string? kicker = null)
        {
            var stack = new StackPanel { Spacing = 2 };
            if (kicker != null)
                stack.Children.Add(new TextBlock { Text = kicker, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 115, Foreground = Muted });
            var head = new TextBlock { Text = title, FontSize = 32, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            stack.Children.Add(head);
            if (subtitle.Length > 0) stack.Children.Add(new TextBlock { Text = subtitle, Foreground = Muted, TextWrapping = TextWrapping.Wrap });
            window.Pin(title, head);
            return Add(stack);
        }

        // Kopf mit großem Bild, etwa für Künstler und Alben aus dem Netz.
        public StackPanel Hero(string kicker, string title, string subtitle, string? image, bool round, params UIElement[] actions) =>
            Hero(kicker, title, subtitle, Cover(image, title, 156, round), actions);

        // Kopf mit so großem Bild wie auf den Album-Seiten.
        public StackPanel LargeHero(string kicker, string title, string subtitle, string? image, params UIElement[] actions) =>
            Hero(kicker, title, subtitle, Cover(image, title, Math.Clamp(window.Stage.ActualWidth * .24, 110, 220)), actions);

        // Kopf von Top 100 und Genre-Mix mit dem selbst gezeichneten Cover, so groß wie auf den Playlist-Seiten.
        public StackPanel Hero(string kicker, string title, string subtitle, MixStyle style)
        {
            var side = Math.Clamp(window.Stage.ActualWidth * .24, 110, 220);
            var frame = new Border { Width = side, Height = side, CornerRadius = new CornerRadius(18), Child = MixCover(style, side) };
            return Hero(kicker, title, subtitle, frame, []);
        }

        private StackPanel Hero(string kicker, string title, string subtitle, UIElement art, UIElement[] actions)
        {
            var grid = new Grid { ColumnSpacing = 22 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(art);
            var stack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new TextBlock { Text = kicker, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 115, Foreground = Muted });
            var head = new TextBlock { Text = title, FontSize = 32, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
            stack.Children.Add(head);
            if (subtitle.Length > 0) stack.Children.Add(new TextBlock { Text = subtitle, Foreground = Muted, TextWrapping = TextWrapping.Wrap });
            if (actions.Length > 0) stack.Children.Add(Wrap(new Thickness(0, 10, 0, 0), actions));
            window.Pin(title, head);
            Grid.SetColumn(stack, 1);
            grid.Children.Add(stack);
            Add(grid);
            return stack;
        }

        private static WrapPanel Wrap(Thickness margin, params UIElement[] elements)
        {
            var wrap = new WrapPanel { Margin = margin, Centered = true };
            foreach (var element in elements) wrap.Children.Add(element);
            return wrap;
        }

        public void Actions(params UIElement[] buttons) => Add(Wrap(default, buttons));

        // Runder Play-Knopf und daneben Zufall, wie auf den Seiten der Künstler.
        public Button Play(Action play, bool enabled = true)
        {
            var button = RoundPlay();
            button.IsEnabled = enabled;
            button.Click += (_, _) => play();
            return button;
        }

        public Button Shuffle(Action play, bool enabled = true)
        {
            var button = BigIcon("\uE8B1", Lang.T("Zufällig abspielen"), play);
            button.IsEnabled = enabled;
            return button;
        }

        public Button Button(string label, Func<Task> action, string? glyph = null, bool primary = false, bool enabled = true)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (glyph != null) content.Children.Add(Icons.Make(glyph, 14));
            content.Children.Add(new TextBlock { Text = label });
            var button = new PillButton
            {
                Content = content, Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(18, 0, 18, 0),
                MinHeight = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = enabled,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (primary) { button.Background = (Brush)Application.Current.Resources["Accent"]; button.Foreground = Ink(21, 17, 39); }
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
            // Die Wolke nennt ihr Ziel und dreht, bis der Server geantwortet hat; ebenso beim Speichern auf den PC.
            if (glyph == Icons.ToServer) ToolTipService.SetToolTip(button, Icons.ServerText);
            if (glyph == Icons.ToPc) ToolTipService.SetToolTip(button, Icons.PcText);
            var run = glyph == Icons.ToServer ? () => Spinning(action, icon => content.Children[0] = icon, Icons.Make(glyph, 14), 14) : action;
            button.Click += (_, _) => window.Run(run, button);
            return button;
        }

        private static async Task Spinning(Func<Task> action, Action<UIElement> show, UIElement rest, double size)
        {
            show(Icons.Ring(size));
            try { await action(); }
            finally { show(rest); }
        }

        public Button Icon(string glyph, string label, Func<Task> action, bool enabled = true)
        {
            var button = new Button
            {
                Content = Icons.Make(glyph, 16), Style = (Style)Application.Current.Resources["IconButton"],
                IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center
            };
            Label(button, label);
            var run = glyph == Icons.ToServer ? () => Spinning(action, icon => button.Content = icon, Icons.Make(glyph, 16), 16) : action;
            button.Click += (_, _) => window.Run(run, button);
            return button.Press(1.12f, .9f);
        }

        // „…“ mit den selteneren Aktionen einer Zeile.
        public Button Menu(params (string Label, Func<Task> Action)[] items)
        {
            var button = new Button
            {
                Content = new FontIcon { Glyph = "\uE712", FontSize = 16 }, Style = (Style)Application.Current.Resources["IconButton"],
                VerticalAlignment = VerticalAlignment.Center
            };
            Label(button, Lang.T("Weitere Optionen"));
            var flyout = new MenuFlyout();
            foreach (var (label, action) in items)
            {
                var item = new MenuFlyoutItem { Text = label };
                item.Click += (_, _) => window.Run(action);
                flyout.Items.Add(item);
            }
            button.Flyout = flyout;
            return button.Press(1.12f, .9f);
        }

        public void Heading(string text, params UIElement[] actions) => Heading(text, 12, actions);

        // edge: Abstand rechts, damit die Knöpfe auf einer Linie mit denen in den Karten darunter stehen.
        private void Heading(string text, double edge, UIElement[] actions)
        {
            var grid = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 10, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = text, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, edge, 0) };
            foreach (var action in actions) buttons.Children.Add(action);
            Grid.SetColumn(buttons, 1);
            grid.Children.Add(buttons);
            Add(grid);
        }

        public void Note(string text, bool warning = false) => Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = warning ? Ink(255, 212, 153) : Muted
        });

        public StackPanel Card()
        {
            var stack = new StackPanel();
            Add(new Border { Background = Ink(255, 255, 255, 14), CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 8, 12, 8), Child = stack });
            return stack;
        }

        public UIElement Cover(string? url, string seed, double size = 46, bool round = false)
        {
            var image = new Image { Stretch = Stretch.UniformToFill, Width = size, Height = size };
            var source = url;
            // Podcast-Feeds nennen ihre Bilder auch ohne https.
            if (PodcastArt.Address(source, null) is { } address)
                window.ShowWebCover(image, address, (int)(size * 2));
            else image.Source = Fallback(seed);
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(round ? size / 2 : size > 100 ? 18 : 10), Child = image, VerticalAlignment = VerticalAlignment.Center };
        }

        // Für lange Listen: Das Bild wird erst geholt, wenn die Zeile in die Nähe des Sichtbaren kommt.
        public UIElement LaterCover(string? url, string seed, double size = 46)
        {
            var image = new Image { Stretch = Stretch.UniformToFill, Width = size, Height = size, Source = Fallback(seed) };
            var asked = url == null;
            image.EffectiveViewportChanged += (_, e) =>
            {
                if (asked || e.BringIntoViewDistanceY > 600) return;
                asked = true;
                window.ShowWebCover(image, url!, (int)(size * 2));
            };
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(10), Child = image, VerticalAlignment = VerticalAlignment.Center };
        }

        // Rundes Bild eines Künstlers: sein Foto vom Server, ersatzweise ein eigenes Cover.
        public UIElement Face(string name, double size = 44) => Fetched("face:" + name, name, size, size / 2, async image =>
        {
            if (await window.Photo(name) is { } bytes) return await Decoded(bytes, size);
            if (window.library.FirstOrDefault(t => t.HasCover && (t.Artist == name || t.Credit == name)) is { } own) window.ShowCover(image, own);
            return null;
        });

        // Bild einer beobachteten Playlist. Die Liste selbst nennt keins, es hat eine eigene Adresse.
        public UIElement WatchCover(int id, string url, string name, Lazy<Task<Playlist[]>> lists, double size = 44) => Fetched($"watch:{id}:{url}", name, size, 10, async _ =>
        {
            var api = Api;
            var (bytes, renewed) = await window.ServerPicture(api, $"watch\n{id}\n{url}", async token =>
            {
                // Diese Adresse gibt Downtify nur einer Anmeldung mit Passwort. Ein gekoppeltes Gerät nimmt
                // deshalb das Bild der gleichnamigen Playlist.
                if (!api.SignedIn)
                {
                    var cover = (await lists.Value).FirstOrDefault(p => ListKey(p.Name) == ListKey(name))?.Cover;
                    return cover is { Length: > 0 } ? await api.Bytes("playlist-cover?file=" + Downtify.Q(cover), token) : [];
                }
                var (own, elsewhere) = await api.WatchCover(id, token);
                return elsewhere == null ? own : await window.Download(elsewhere, token);
            }, window.lifetime.Token);
            if (!PictureCache.IsPicture(bytes)) return null;
            var picture = await Decoded(bytes, size);
            window.Renew(picture, renewed);
            return picture;
        });

        private static async Task<BitmapImage> Decoded(byte[] bytes, double size)
        {
            var picture = new BitmapImage { DecodePixelWidth = (int)(size * 2) };
            await SetPicture(picture, bytes);
            return picture;
        }

        // Erst das Ersatzbild, dann das geholte; klappt das nicht, bleibt das Ersatzbild. Was schon einmal da war,
        // steht sofort, damit beim Neuladen der Seite nichts flackert.
        private Border Fetched(string key, string seed, double size, double corner, Func<Image, Task<BitmapImage?>> load)
        {
            var known = window.covers.TryGetValue(key, out var cached);
            var image = new Image { Stretch = Stretch.UniformToFill, Width = size, Height = size, Source = known ? cached : Fallback(seed) };
            var asked = known;
            image.Loaded += async (_, _) =>
            {
                if (asked) return;
                asked = true;
                try
                {
                    if (await load(image) is not { } picture) return;
                    window.Keep(key, picture);
                    image.Source = picture;
                }
                catch (Exception) when (!window.closed) { }
            };
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(corner), Child = image, VerticalAlignment = VerticalAlignment.Center };
        }

        // Cover eines Titels aus der Mediathek.
        public UIElement Cover(Track? track, string seed, double size = 46)
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            image.Source = Fallback(seed);
            if (track != null)
            {
                image.Loaded += (_, _) => window.ShowCover(image, track);
                image.Unloaded += window.UnloadCover;
            }
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size > 100 ? 18 : 10), Child = image, VerticalAlignment = VerticalAlignment.Center };
        }

        // Die Zeile: Bild, Titel mit Unterzeile und rechts die Bedienelemente. Mit open ist sie anklickbar.
        public Grid Row(StackPanel card, string title, string subtitle = "", UIElement? lead = null, Func<Task>? open = null, params UIElement?[] trail) =>
            Line(card, title, subtitle.Length == 0 ? null : new TextBlock { Text = subtitle, FontSize = 13, Foreground = Muted, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis },
                false, lead, open, trail);

        // Wie Row, aber die Unterzeile hat eigene Links, etwa auf Künstler und Album.
        public Grid LinkedRow(StackPanel card, string title, FrameworkElement below, UIElement? lead = null, Func<Task>? open = null, params UIElement?[] trail) =>
            Line(card, title, below, true, lead, open, trail);

        private Grid Line(StackPanel card, string title, FrameworkElement? below, bool links, UIElement? lead, Func<Task>? open, UIElement?[] trail)
        {
            var grid = new Grid { ColumnSpacing = 12, MinHeight = 58, Padding = new Thickness(0, 5, 0, 5), Background = Ink(0, 0, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (lead != null) grid.Children.Add(lead);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
            var head = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            text.Children.Add(head);
            if (below != null && !links) text.Children.Add(below);
            FrameworkElement middle = text;
            if (open != null)
            {
                // Links dürfen nicht im Knopf liegen, sonst bekommt er ihre Klicks. Dann trägt er nur den Titel,
                // der dafür erst aus dem Stapel heraus muss.
                if (links) text.Children.Remove(head);
                var button = new Button
                {
                    Content = links ? head : text, Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0), Padding = new Thickness(0, links ? 0 : 4, 0, links ? 0 : 4),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(8)
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, title);
                button.Click += (_, _) => window.Run(open);
                // Zum nachträglichen Markieren, siehe Head.
                grid.Tag = (head, button);
                if (links) { button.MinHeight = 0; text.Children.Add(button); }
                else middle = button;
                // Bild, Text und Pfeil leuchten gemeinsam auf; der Rand gleicht den Innenabstand wieder aus.
                grid.Margin = new Thickness(-8, 1, -8, 1);
                grid.Padding = new Thickness(8);
                grid.MinHeight = 62;
                grid.CornerRadius = new CornerRadius(16);
                Hover.Quiet(button);
                Hover.Whole(grid, () => window.Run(open));
            }
            if (below != null && links) text.Children.Add(below);
            Grid.SetColumn(middle, 1);
            grid.Children.Add(middle);
            var buttons = new WrapPanel { Spacing = 6, Centered = true, VerticalAlignment = VerticalAlignment.Center };
            foreach (var element in Aligned(trail)) buttons.Children.Add(element);
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);
            // Was „⋯“ zeigt, zeigt auch der Rechtsklick auf die Zeile.
            if (trail.OfType<Button>().FirstOrDefault(b => b.Tag is Action<FrameworkElement, Windows.Foundation.Point?> || b.Flyout is MenuFlyout) is { } more)
                RightClick(grid, more.Tag as Action<FrameworkElement, Windows.Foundation.Point?> ?? ((anchor, at) => ShowMenu((MenuFlyout)more.Flyout, anchor, at)));
            // Breite Eingaben drückten in schmalen Fenstern den Text weg und ragten hinaus: Dann stehen sie darunter.
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.SizeChanged += (_, e) =>
            {
                var need = buttons.Children.Sum(c => c.DesiredSize.Width + 6) - 6;
                var room = e.NewSize.Width - grid.Padding.Left - grid.Padding.Right - ((lead as FrameworkElement)?.ActualWidth ?? 0) - 2 * grid.ColumnSpacing - need;
                var below = need > 90 && room < 150;
                if (below == (Grid.GetRow(buttons) == 1)) return;
                Grid.SetRow(buttons, below ? 1 : 0);
                Grid.SetColumn(buttons, below ? 1 : 2);
                Grid.SetColumnSpan(buttons, below ? 2 : 1);
                grid.RowSpacing = below ? 8 : 0;
                // Auch darunter enden Knöpfe an derselben Kante; Eingabefelder bleiben links beim Titel.
                buttons.End = below && buttons.Children.Any(c => c is Button);
                buttons.InvalidateArrange();
            };
            if (card.Children.Count > 0)
                card.Children.Add(new Border { Height = 1, Background = Ink(255, 255, 255, 16) });
            card.Children.Add(grid);
            return grid;
        }

        // Alle Zeilen enden an derselben Kante: „⋯“ und andere reine Zeichen stehen deshalb links neben den Knöpfen.
        // Steht ein Zeichen oder ein Schalter ganz außen, rückt er um seinen unsichtbaren Rand hinaus.
        private static List<UIElement> Aligned(UIElement?[] trail)
        {
            var parts = trail.OfType<UIElement>().ToList();
            var pill = parts.FindIndex(p => p is PillButton);
            if (pill >= 0)
            {
                var icons = parts.Skip(pill).Where(p => p is Button { Width: 40 }).ToArray();
                foreach (var icon in icons) parts.Remove(icon);
                parts.InsertRange(pill, icons);
            }
            if (parts.LastOrDefault() is ToggleSwitch toggle) toggle.Margin = new Thickness(0, 0, -12, 0);
            else if (parts.LastOrDefault() is Button { Width: 40 } bare) bare.Margin = new Thickness(0, 0, -10, 0);
            return parts;
        }

        // Titel und Knopf einer anklickbaren Zeile.
        public static (TextBlock Title, Button Button) Head(Grid row) => ((TextBlock, Button))row.Tag;

        public TextBlock Value(string text) => new() { Text = text, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };

        public void Fact(StackPanel card, string label, string value)
        {
            if (value.Length > 0) Row(card, label, "", trail: Value(value));
        }

        public ToggleSwitch Toggle(StackPanel card, string label, string help, bool value, Func<bool, Task> save, bool enabled = true)
        {
            var toggle = new ToggleSwitch { IsOn = value, OnContent = "", OffContent = "", MinWidth = 0, IsEnabled = enabled };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, label);
            var restoring = false;
            toggle.Toggled += (_, _) =>
            {
                if (restoring) return;
                var wanted = toggle.IsOn;
                window.Run(async () =>
                {
                    try { await save(wanted); }
                    catch { restoring = true; toggle.IsOn = !wanted; restoring = false; throw; }
                });
            };
            Row(card, label, help, trail: toggle);
            return toggle;
        }

        public ComboBox Choice(StackPanel card, string label, string help, (string Value, string Label)[] options, string current,
            Func<string, Task> save, bool enabled = true)
        {
            var box = new ComboBox { Width = 210, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
            foreach (var option in options) box.Items.Add(option.Label);
            box.SelectedIndex = Array.FindIndex(options, o => o.Value == current);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, label);
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedIndex >= 0) window.Run(() => save(options[box.SelectedIndex].Value));
            };
            Row(card, label, help, trail: box);
            return box;
        }

        // Text und Zahlen werden übernommen, sobald das Feld verlassen oder Enter gedrückt wird.
        public void Field(StackPanel card, string label, string help, string value, Func<string, Task> save, bool secret = false, string placeholder = "")
        {
            var last = value;
            void Commit(string text)
            {
                if (text == last) return;
                last = text;
                window.Run(() => save(text));
            }
            Control box;
            if (secret)
            {
                var hidden = new PasswordBox { Width = 260, PlaceholderText = placeholder, Password = value };
                hidden.LostFocus += (_, _) => Commit(hidden.Password);
                hidden.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Commit(hidden.Password); };
                box = hidden;
            }
            else
            {
                var plain = new TextBox { Width = 260, PlaceholderText = placeholder, Text = value };
                plain.LostFocus += (_, _) => Commit(plain.Text.Trim());
                plain.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Commit(plain.Text.Trim()); };
                box = plain;
            }
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, label);
            Row(card, label, help, trail: box);
        }

        public void Bar(StackPanel card, double percent) => card.Children.Add(new ProgressBar
        {
            Value = Math.Clamp(percent, 0, 100), Margin = new Thickness(0, 0, 4, 8), Foreground = (Brush)Application.Current.Resources["Accent"]
        });

        public void Stats(params (string Value, string Label)[] items)
        {
            var wrap = new WrapPanel();
            foreach (var (value, label) in items)
            {
                var stack = new StackPanel { Spacing = 2 };
                stack.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
                stack.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Muted });
                wrap.Children.Add(new Border { Background = Ink(255, 255, 255, 14), CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 14, 18, 14), MinWidth = 150, Child = stack });
            }
            Add(wrap);
        }

        // Coverreihe mit Pfeilen an den Seiten.
        public void Rail(string title, IEnumerable<Tile> tiles, params UIElement[] actions)
        {
            var cards = tiles.Take(40).Select(TileCard).ToArray();
            if (cards.Length == 0) return;
            if (title.Length > 0) Heading(title, 0, actions);
            Add(window.Arrows(cards));
        }

        // Eine Reihe ohne eigene Überschrift, etwa unter Filtern.
        public FrameworkElement Reel(IEnumerable<Tile> tiles) => window.Arrows(tiles.Take(40).Select(TileCard).ToArray());

        // Alle Cover untereinander, ohne Obergrenze.
        public void Wall(IEnumerable<Tile> tiles)
        {
            var wrap = new WrapPanel { Spacing = CardGap, Margin = new Thickness(-CardPadding, -8, -CardPadding, 0) };
            foreach (var tile in tiles) wrap.Children.Add(TileCard(tile));
            Add(wrap);
        }

        private FrameworkElement TileCard(Tile tile)
        {
            var picture = tile.Drawn is { } list ? new Border { Width = CardCover, Height = CardCover, Child = PickedCover(list, CardCover) }
                : tile.Style is { } style ? new Border { Width = CardCover, Height = CardCover, Child = MixCover(style, CardCover) }
                : (Border)(tile.Art is { } own ? Cover(own, tile.Title, CardCover) : Cover(tile.Image, tile.Title, CardCover, tile.Round));
            // Listen aus dem Netz bringen Play-Knopf und Menü selbst mit.
            Action? play = tile.Net is { } net ? () => window.Run(() => window.PlayNet(net)) : null;
            var card = window.CardShell(picture, tile.Round, tile.Title + ", " + tile.Subtitle + (tile.OnServer ? Lang.T(", auf deinem Server") : ""),
                () => window.Run(tile.Open), play, tile.Title, tile.OnServer);
            card.Children.Add(new TextBlock { Text = tile.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0) });
            if (tile.Line is { } line) card.Children.Add(line);
            else card.Children.Add(new TextBlock { Text = tile.Subtitle, FontSize = 13, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis });
            if (tile.Net is { } menuFor) window.Attach(menuFor, card);
            if (tile.Menu is { } show) RightClick(card, show);
            return card;
        }
        // Neu bauen, ohne zu springen. Etwa nach einer Änderung.
        public Task Reload() => window.BuildView(true);

        // Aktualisiert die Seite regelmäßig, solange sie offen ist.
        public void Every(int seconds) => window.RefreshAfter(seconds, token);
    }
}
