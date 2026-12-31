using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Kopplungscode in Kacheln wie Quick Connect im Jellycloud Player, hier zweimal vier. Die Kacheln sind nur das
// Bild: darüber liegt unsichtbar ein Textfeld, so gehen Tippen, Löschen und Einfügen wie gewohnt.
public sealed class CodeInput : UserControl
{
    public const int Length = 8;
    // Downtify kennt kein I, L, O und U; wer sie tippt, meint das ähnliche Zeichen.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly SolidColorBrush Fill = White(0x14), Line = White(0x2A), Next = White(0xB3),
        Wrong = new(Windows.UI.Color.FromArgb(0xE6, 0xFF, 0x6B, 0x86));
    private readonly Border[] tiles = new Border[Length];
    private bool focused, invalid;

    public event TextChangedEventHandler? TextChanged;
    public TextBox Box { get; } = new()
    {
        Opacity = 0, Height = 54, MinWidth = 0, IsSpellCheckEnabled = false,
        // Umbrechend hat das Feld keinen unsichtbaren Löschknopf, der beim Anklicken alles leert.
        TextWrapping = TextWrapping.Wrap
    };

    public string Text { get => Box.Text; set => Box.Text = value; }
    public bool Invalid { get => invalid; set { invalid = value; Paint(); } }

    public CodeInput()
    {
        IsTabStop = false;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        for (var i = 0; i < Length; i++)
        {
            tiles[i] = new Border
            {
                // So schließt die Reihe bündig mit den Feldern darüber ab.
                Width = 43, Height = 54, CornerRadius = new(12), Background = Fill, BorderThickness = new(1.5),
                // Etwas Luft zwischen den beiden Vierergruppen.
                Margin = new(i == Length / 2 ? 10 : 0, 0, 0, 0),
                Child = new TextBlock
                {
                    FontSize = 26, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            AutomationProperties.SetAccessibilityView((TextBlock)tiles[i].Child, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            row.Children.Add(tiles[i]);
        }
        AutomationProperties.SetName(Box, Lang.T("Kopplungscode"));
        var area = new Grid();
        // In schmalen Spalten werden die Kacheln kleiner statt abgeschnitten.
        area.Children.Add(new Viewbox { Child = row, StretchDirection = StretchDirection.DownOnly });
        area.Children.Add(Box);
        Content = area;

        Box.TextChanged += (_, e) =>
        {
            var clean = Clean(Box.Text);
            if (clean != Box.Text)
            {
                Box.Text = clean;
                Box.SelectionStart = clean.Length;
                return;
            }
            invalid = false;
            Paint();
            TextChanged?.Invoke(Box, e);
        };
        // Die Kacheln zeigen keine Schreibmarke, deshalb wird immer hinten geschrieben.
        Box.SelectionChanged += (_, _) =>
        {
            if (Box.SelectionLength == 0 && Box.SelectionStart != Box.Text.Length) Box.SelectionStart = Box.Text.Length;
        };
        Box.GotFocus += (_, _) => { focused = true; Paint(); };
        Box.LostFocus += (_, _) => { focused = false; Paint(); };
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : .5;
        Paint();
    }

    // Kleinbuchstaben, Bindestrich und Leerzeichen aus eingefügtem Text stören nicht.
    private static string Clean(string text) => new(text.ToUpperInvariant()
        .Select(c => c switch { 'I' or 'L' => '1', 'O' => '0', 'U' => 'V', _ => c })
        .Where(Alphabet.Contains)
        .Take(Length)
        .ToArray());

    private void Paint()
    {
        var text = Box.Text;
        var next = Math.Min(text.Length, Length - 1);
        for (var i = 0; i < Length; i++)
        {
            ((TextBlock)tiles[i].Child).Text = i < text.Length ? text[i].ToString() : "";
            tiles[i].BorderBrush = invalid ? Wrong : focused && i == next ? Next : Line;
        }
    }

    private static SolidColorBrush White(byte alpha) => new(Windows.UI.Color.FromArgb(alpha, 255, 255, 255));
}
