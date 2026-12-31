using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Alle Rückfragen und Eingaben laufen über diese Bausteine.
public sealed partial class MainWindow
{
    // Ein Eingabefeld im Dialog. Mit Options wird daraus eine Auswahlliste.
    private sealed record Input(string Label, string Value = "", string Placeholder = "", bool Secret = false,
        (string Value, string Label)[]? Options = null);

    private bool dialogOpen;

    private async Task<bool> ShowDialog(string title, object content, string? action, string? close = null, bool danger = false)
    {
        // Windows erlaubt nur einen Dialog gleichzeitig.
        if (dialogOpen) return false;
        dialogOpen = true;
        try
        {
            var dialog = NewDialog(title, content);
            dialog.CloseButtonText = close ?? Lang.T("Abbrechen");
            // Beim Löschen ist Abbrechen vorausgewählt.
            dialog.DefaultButton = action == null || danger ? ContentDialogButton.Close : ContentDialogButton.Primary;
            if (action != null) dialog.PrimaryButtonText = action;
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally { dialogOpen = false; }
    }

    // Jeder Dialog entsteht hier, damit seine Knöpfe gleich aussehen.
    private ContentDialog NewDialog(string title, object content)
    {
        var dialog = new ContentDialog { Title = title, Content = content, XamlRoot = Root.XamlRoot, RequestedTheme = ElementTheme.Dark };
        // Je nachdem, ob die Vorlage schon geladen war, kommt das eine oder das andere zuerst, und die Knöpfe
        // gibt es erst beim späteren.
        void Dress() => Shape(dialog, content is FrameworkElement { Tag: FocusDefault } ? dialog.DefaultButton + "Button" : null);
        dialog.Loaded += (_, _) => Dress();
        dialog.Opened += (_, _) => Dress();
        return dialog;
    }

    // Kennzeichnet Inhalt, bei dem der Fokus auf den Standardknopf gehört statt auf das erste Feld darin.
    private const string FocusDefault = "FocusDefault";

    // Gleich große Kapseln wie im Rest der App. Windows gibt dem vorausgewählten Knopf einen eigenen Stil;
    // was direkt am Knopf steht, gilt trotzdem.
    private static void Shape(DependencyObject at, string? focus)
    {
        if (at is Button { Name: "PrimaryButton" or "SecondaryButton" or "CloseButton" } button)
        {
            button.CornerRadius = new CornerRadius(20);
            button.Height = 40;
            button.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            if (button.Name == focus) button.Focus(FocusState.Programmatic);
            return;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Shape(VisualTreeHelper.GetChild(at, i), focus);
    }

    // Formulare sind überall gleich breit; in schmalen Fenstern so breit, wie hineinpasst.
    private double FormWidth => Math.Min(460, Root.ActualWidth - 72);

    // Der Rollbalken liegt im rechten Rand des Dialogs statt quer über Feldern und Zeilen.
    private static ScrollViewer Scrolling(UIElement content, double maxHeight) =>
        new() { Content = content, MaxHeight = maxHeight, Padding = new(0, 0, 16, 0), Margin = new(0, 0, -16, 0) };

    // Die Rückfragen, die sich mit „Nicht mehr anzeigen“ abstellen lassen: nur solche, bei denen nichts
    // endgültig verloren geht. Der Name steht in den Einstellungen.
    private static readonly Dictionary<string, string> Skippable = new()
    {
        ["trash"] = Lang.T("In den Papierkorb"), ["playlist"] = Lang.T("Playlist löschen"), ["watch"] = Lang.T("Nicht mehr beobachten"),
        ["copy"] = Lang.T("Lokale Kopie entfernen"), ["offline"] = Lang.T("Offline-Titel entfernen"), ["queue"] = Lang.T("Warteschlange leeren"),
        ["orphans"] = Lang.T("Verwaiste Playlists entfernen")
    };

    // Der Haken gilt nur, wenn man bestätigt. danger: Abbrechen ist vorausgewählt.
    private async Task<bool> ConfirmOnce(string key, string title, string text, string? action = null, bool danger = true)
    {
        if (settings.Unasked.Contains(key)) return true;
        var never = new CheckBox { Content = Lang.T("Nicht mehr anzeigen") };
        var panel = new StackPanel { Spacing = 12, Tag = FocusDefault };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(never);
        if (!await ShowDialog(title, panel, action ?? Lang.T("Löschen"), danger: danger)) return false;
        if (never.IsChecked == true)
        {
            settings.Unasked.Add(key);
            SaveSettings();
        }
        return true;
    }

    private void ShowAsking()
    {
        var off = Skippable.Where(x => settings.Unasked.Contains(x.Key)).Select(x => x.Value).ToArray();
        AskHint.Text = off.Length == 0 ? Lang.T("Alle sind eingeschaltet") : Lang.T("Ausgeschaltet: ") + string.Join(", ", off);
        AskAgainButton.IsEnabled = off.Length > 0;
    }

    private void AskAgain(object sender, RoutedEventArgs e)
    {
        settings.Unasked.Clear();
        SaveSettings();
        ShowAsking();
    }

    private Task<bool> Confirm(string title, string text, string action) =>
        ShowDialog(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, action);

    private Task<bool> ConfirmDelete(string title, string text, string? action = null) =>
        ShowDialog(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, action ?? Lang.T("Löschen"), danger: true);

    private async Task<string[]?> Ask(string title, string action, params Input[] inputs)
    {
        var panel = new StackPanel { Spacing = 12, Width = FormWidth };
        var readers = new List<Func<string>>();
        foreach (var input in inputs)
        {
            if (input.Options is { } options)
            {
                var box = new ComboBox { Header = input.Label, HorizontalAlignment = HorizontalAlignment.Stretch };
                foreach (var option in options) box.Items.Add(option.Label);
                box.SelectedIndex = Math.Max(0, Array.FindIndex(options, o => o.Value == input.Value));
                panel.Children.Add(box);
                readers.Add(() => options[Math.Max(0, box.SelectedIndex)].Value);
            }
            else if (input.Secret)
            {
                var box = new PasswordBox { Header = input.Label, PlaceholderText = input.Placeholder, Password = input.Value };
                panel.Children.Add(box);
                readers.Add(() => box.Password);
            }
            else
            {
                var box = new TextBox { Header = input.Label, PlaceholderText = input.Placeholder, Text = input.Value };
                panel.Children.Add(box);
                readers.Add(() => box.Text.Trim());
            }
        }
        return await ShowDialog(title, Scrolling(panel, 480), action) ? readers.Select(r => r()).ToArray() : null;
    }

    private async Task<string?> Prompt(string title, string label, string value = "", string? action = null, string placeholder = "")
    {
        var result = await Ask(title, action ?? Lang.T("Speichern"), new Input(label, value, placeholder));
        return result?[0] is { Length: > 0 } text ? text : null;
    }

    private Task Info(string title, string text) =>
        ShowDialog(title, Scrolling(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, 440),
            null, Lang.T("Schließen"));
}
