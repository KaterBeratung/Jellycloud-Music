using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Alle Rückfragen und Eingaben laufen über diese Bausteine.
public sealed partial class MainWindow
{
    // Ein Eingabefeld im Dialog. Mit Options wird daraus eine Auswahlliste.
    private sealed record Input(string Label, string Value = "", string Placeholder = "", bool Secret = false,
        (string Value, string Label)[]? Options = null);

    private bool dialogOpen;

    private async Task<bool> ShowDialog(string title, object content, string? action, string close = "Abbrechen", bool danger = false)
    {
        // Windows erlaubt nur einen Dialog gleichzeitig.
        if (dialogOpen) return false;
        dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = title, Content = content, CloseButtonText = close, XamlRoot = Root.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
                // Beim Löschen ist Abbrechen vorausgewählt.
                DefaultButton = action == null || danger ? ContentDialogButton.Close : ContentDialogButton.Primary
            };
            if (action != null) dialog.PrimaryButtonText = action;
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally { dialogOpen = false; }
    }

    private Task<bool> Confirm(string title, string text, string action) =>
        ShowDialog(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, action);

    private Task<bool> ConfirmDelete(string title, string text, string action = "Löschen") =>
        ShowDialog(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, action, danger: true);

    private async Task<string[]?> Ask(string title, string action, params Input[] inputs)
    {
        var panel = new StackPanel { Spacing = 12, MinWidth = 340 };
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
        var content = new ScrollViewer { Content = panel, MaxHeight = 480 };
        return await ShowDialog(title, content, action) ? readers.Select(r => r()).ToArray() : null;
    }

    private async Task<string?> Prompt(string title, string label, string value = "", string action = "Speichern", string placeholder = "")
    {
        var result = await Ask(title, action, new Input(label, value, placeholder));
        return result?[0] is { Length: > 0 } text ? text : null;
    }

    private Task Info(string title, string text) =>
        ShowDialog(title, new ScrollViewer
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, MaxHeight = 440
        }, null, "Schließen");
}
