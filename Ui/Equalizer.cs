using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Equalizer: die Seite unter den Einstellungen und die Werte für den Audioeffekt.
public sealed partial class MainWindow
{
    private bool Equalizing => settings.EqualizerGains().Any(gain => gain != 0);

    // Der Effekt liest die Bänder als eq0 bis eq9 und folgt ihnen weich.
    private void SetEqualizer(Deck target)
    {
        var gains = settings.EqualizerGains();
        for (var band = 0; band < gains.Length; band++) target.Levels["eq" + band] = gains[band];
    }

    // Wirkt sofort, auch mitten im Titel und in der Blende.
    private void EqualizerChanged()
    {
        foreach (var target in Decks) SetEqualizer(target);
        if (!Equalizing) return;
        // Hing noch kein Effekt am Player, kommt er jetzt dazu, auch beim ausklingenden oder bereitliegenden Titel.
        if (spare is { Leveling: false, Track: { } also } other && (leaving != null || upcoming?.Item != null)) SwitchLeveling(other, also);
        if (!deck.Leveling && media != null && queue.Current is { } track) SwitchLeveling(deck, track);
    }

    private void OpenEqualizer(object sender, RoutedEventArgs e) => Open(EqualizerView());

    private View EqualizerView() => new("Settings", kit =>
    {
        kit.Title("Equalizer");
        var sliders = new Slider[Core.Equalizer.Bands.Length];
        var values = new TextBlock[sliders.Length];
        var showing = false;
        var checks = new List<(string Id, Button Row, FontIcon Check)>();

        // Regler, Zahlen und Häkchen nach dem, was gewählt ist.
        void Show()
        {
            var gains = settings.EqualizerGains();
            showing = true;
            for (var band = 0; band < sliders.Length; band++)
            {
                if (sliders[band].Value != gains[band]) sliders[band].Value = gains[band];
                values[band].Text = gains[band].ToString("+0.#;−0.#;0", Lang.Culture);
            }
            showing = false;
            var choices = Core.Equalizer.Choices(settings.EqualizerOwn);
            foreach (var (id, row, check) in checks)
            {
                var chosen = id == settings.EqualizerPreset;
                row.Visibility = V(choices.Contains(id));
                check.Visibility = V(chosen);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row,
                    chosen ? Lang.F("{0}, gewählt", Core.Equalizer.Name(id)) : Core.Equalizer.Name(id));
            }
        }

        void Changed()
        {
            Show();
            EqualizerChanged();
            SaveSettings();
        }

        var muted = (Brush)Application.Current.Resources["Muted"];
        var bands = new Grid { MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Stretch };
        for (var i = 0; i < sliders.Length; i++)
        {
            var band = i;
            var hertz = Core.Equalizer.Bands[band];
            bands.ColumnDefinitions.Add(new ColumnDefinition());
            values[band] = new TextBlock { FontSize = 12, Foreground = muted, HorizontalAlignment = HorizontalAlignment.Center };
            var slider = sliders[band] = new Slider
            {
                Orientation = Orientation.Vertical, Minimum = -Core.Equalizer.Limit, Maximum = Core.Equalizer.Limit,
                StepFrequency = Core.Equalizer.Step, SmallChange = Core.Equalizer.Step, LargeChange = 3,
                IsThumbToolTipEnabled = false, Height = 200, HorizontalAlignment = HorizontalAlignment.Center
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, Lang.F("{0} Hz", hertz));
            slider.ValueChanged += (_, e) => { if (!showing && settings.DragEqualizer(band, e.NewValue)) Changed(); };
            var column = new StackPanel { Spacing = 8 };
            column.Children.Add(values[band]);
            column.Children.Add(slider);
            column.Children.Add(new TextBlock
            {
                Text = hertz < 1000 ? $"{hertz}" : $"{hertz / 1000}k", FontSize = 12, Foreground = muted, HorizontalAlignment = HorizontalAlignment.Center
            });
            Grid.SetColumn(column, band);
            bands.Children.Add(column);
        }
        kit.Card().Children.Add(bands);

        kit.Heading(Lang.T("Voreinstellungen"));
        var list = kit.Card();
        foreach (var id in Core.Equalizer.Choices(new double[sliders.Length]))
        {
            var line = new Grid { ColumnSpacing = 12 };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(new TextBlock { Text = Core.Equalizer.Name(id), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var check = new FontIcon { Glyph = "\uE73E", FontSize = 14, Foreground = (Brush)Application.Current.Resources["Accent"] };
            Grid.SetColumn(check, 1);
            line.Children.Add(check);
            var row = new Button
            {
                Content = line, MinHeight = 44, Margin = new Thickness(-8, 0, -4, 0), Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            row.Click += (_, _) =>
            {
                if (settings.EqualizerPreset == id) return;
                settings.EqualizerPreset = id;
                Changed();
            };
            checks.Add((id, row, check));
            list.Children.Add(row);
        }
        Show();
        return Task.CompletedTask;
    }, NeedsServer: false);
}
