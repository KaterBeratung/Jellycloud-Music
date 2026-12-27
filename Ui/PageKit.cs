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
    private sealed record View(string Nav, Func<PageKit, Task> Build);

    private sealed record Tile(string Title, string Subtitle, string? Image, Func<Task> Open,
        Func<Task>? Play = null, bool Round = false, string? Badge = null, FrameworkElement? Line = null, Track? Art = null);

    private sealed class PageKit(MainWindow window, StackPanel panel, Downtify api, CancellationToken token)
    {
        public Downtify Api => api;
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
            stack.Children.Add(new TextBlock { Text = title, FontSize = 32, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (subtitle.Length > 0) stack.Children.Add(new TextBlock { Text = subtitle, Foreground = Muted, TextWrapping = TextWrapping.Wrap });
            return Add(stack);
        }

        // Kopf mit großem Bild, etwa für Künstler und Alben aus dem Netz.
        public StackPanel Hero(string kicker, string title, string subtitle, string? image, bool round, params UIElement[] actions)
        {
            var grid = new Grid { ColumnSpacing = 22 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(Cover(image, title, 156, round));
            var stack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new TextBlock { Text = kicker, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 115, Foreground = Muted });
            stack.Children.Add(new TextBlock { Text = title, FontSize = 32, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
            if (subtitle.Length > 0) stack.Children.Add(new TextBlock { Text = subtitle, Foreground = Muted, TextWrapping = TextWrapping.Wrap });
            if (actions.Length > 0) stack.Children.Add(Wrap(new Thickness(0, 10, 0, 0), actions));
            Grid.SetColumn(stack, 1);
            grid.Children.Add(stack);
            Add(grid);
            return stack;
        }

        private static WrapPanel Wrap(Thickness margin, params UIElement[] elements)
        {
            var wrap = new WrapPanel { Margin = margin };
            foreach (var element in elements) wrap.Children.Add(element);
            return wrap;
        }

        public void Actions(params UIElement[] buttons) => Add(Wrap(default, buttons));

        public Button Button(string label, Func<Task> action, string? glyph = null, bool primary = false, bool enabled = true)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (glyph != null) content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
            content.Children.Add(new TextBlock { Text = label });
            var button = new PillButton
            {
                Content = content, Style = (Style)Application.Current.Resources["Pill"], Padding = new Thickness(18, 0, 18, 0),
                MinHeight = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = enabled,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (primary) { button.Background = (Brush)Application.Current.Resources["Accent"]; button.Foreground = Ink(21, 17, 39); }
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
            button.Click += (_, _) => window.Run(action, button);
            return button;
        }

        public Button Icon(string glyph, string label, Func<Task> action, bool enabled = true)
        {
            var button = new Button
            {
                Content = new FontIcon { Glyph = glyph, FontSize = 16 }, Style = (Style)Application.Current.Resources["IconButton"],
                IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center
            };
            Label(button, label);
            button.Click += (_, _) => window.Run(action, button);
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
            Label(button, "Weitere Optionen");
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

        public void Heading(string text, params UIElement[] actions)
        {
            var grid = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 10, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = text, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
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
            if (source != null && source.StartsWith("//", StringComparison.Ordinal)) source = "https:" + source;
            if (source != null && source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                image.Source = new BitmapImage(new Uri(source)) { DecodePixelWidth = (int)(size * 2) };
            else image.Source = Fallback(seed);
            image.ImageOpened += (_, _) => Motion.FadeIn(image);
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(round ? size / 2 : size > 100 ? 18 : 10), Child = image, VerticalAlignment = VerticalAlignment.Center };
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
                if (links) { button.MinHeight = 0; text.Children.Add(button); }
                else middle = button;
                // Bild, Text und Pfeil leuchten gemeinsam auf; der Rand gleicht den Innenabstand wieder aus.
                grid.Margin = new Thickness(-8, 3, -6, 3);
                grid.Padding = new Thickness(8, 5, 8, 5);
                grid.CornerRadius = new CornerRadius(14);
                Hover.Quiet(button);
                Hover.Whole(grid, () => window.Run(open));
            }
            if (below != null && links) text.Children.Add(below);
            Grid.SetColumn(middle, 1);
            grid.Children.Add(middle);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            foreach (var element in trail)
                if (element != null) buttons.Children.Add(element);
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);
            if (card.Children.Count > 0)
                card.Children.Add(new Border { Height = 1, Background = Ink(255, 255, 255, 16) });
            card.Children.Add(grid);
            return grid;
        }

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
            if (title.Length > 0) Heading(title, actions);
            Add(window.Arrows(cards));
        }

        // Eine Reihe ohne eigene Überschrift, etwa unter Filtern.
        public FrameworkElement Reel(IEnumerable<Tile> tiles) => window.Arrows(tiles.Take(40).Select(TileCard).ToArray());

        // Alle Cover untereinander, ohne Obergrenze.
        public void Wall(IEnumerable<Tile> tiles)
        {
            var wrap = new WrapPanel { Spacing = 14 };
            foreach (var tile in tiles) wrap.Children.Add(TileCard(tile));
            Add(wrap);
        }

        private FrameworkElement TileCard(Tile tile)
        {
            var card = new StackPanel { Width = 164, Spacing = 3 };
            var picture = (Border)(tile.Art is { } own ? Cover(own, tile.Title, 156) : Cover(tile.Image, tile.Title, 156, tile.Round));
            var open = new Button
            {
                Padding = new Thickness(4), CornerRadius = new CornerRadius(tile.Round ? 82 : 22),
                Background = Ink(0, 0, 0, 0), BorderThickness = new Thickness(0), Content = picture
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(open, tile.Title + ", " + tile.Subtitle);
            open.Click += (_, _) => window.Run(tile.Open);
            card.CornerRadius = new CornerRadius(22);
            card.Padding = new Thickness(0, 0, 0, 8);
            Hover.Quiet(open);
            Hover.Whole(card, () => window.Run(tile.Open));
            var art = new Grid();
            art.Children.Add(open);
            if (tile.Play is { } start)
            {
                var play = new Button
                {
                    Content = new FontIcon { Glyph = "\uE768", FontSize = 16 }, Width = 42, Height = 42, Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(21), Background = (Brush)Application.Current.Resources["Accent"],
                    Foreground = Ink(21, 17, 39), BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 11, 11), Opacity = 0
                };
                Label(play, tile.Title + " abspielen");
                play.Click += (_, _) => window.Run(start);
                art.Children.Add(play);
                Hover.Card(card, open, play);
            }
            else Hover.Card(card, open);
            card.Children.Add(art);
            card.Children.Add(new TextBlock { Text = tile.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 2, 4, 0) });
            if (tile.Line is { } line) { line.Margin = new Thickness(4, 0, 4, 0); card.Children.Add(line); }
            else card.Children.Add(new TextBlock { Text = tile.Subtitle, FontSize = 13, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 4, 0) });
            if (tile.Badge is { Length: > 0 } badge)
                card.Children.Add(new TextBlock { Text = badge, FontSize = 12, Foreground = (Brush)Application.Current.Resources["Accent"], Margin = new Thickness(4, 0, 4, 0) });
            return card;
        }

        // Neu bauen, ohne zu springen. Etwa nach einer Änderung.
        public Task Reload() => window.BuildView(true);

        // Aktualisiert die Seite regelmäßig, solange sie offen ist.
        public void Every(int seconds) => window.RefreshAfter(seconds, token);
    }
}
