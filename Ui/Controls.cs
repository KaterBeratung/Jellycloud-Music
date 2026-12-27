using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace JellycloudMusic;

// Wiederverwendbare Bedienelemente der App.

// Immer sauber rund: Ein fester Eckenradius über der halben Höhe macht die Enden eiförmig.
public class PillButton : Button
{
    public PillButton() => SizeChanged += (_, e) => CornerRadius = new CornerRadius(e.NewSize.Height / 2);
}

// Suchfelder sind Kapseln: Der Radius folgt der tatsächlichen Höhe.
public static class Shapes
{
    public static T Capsule<T>(this T control) where T : Control
    {
        control.SizeChanged += (_, e) => control.CornerRadius = new CornerRadius(e.NewSize.Height / 2);
        return control;
    }
}

// Play-Zeichen auf Covern: zeigt, dass ein Klick auf das Bild abspielt. Selbst fängt es keine Klicks ab.
public sealed class PlayBadge : UserControl
{
    public PlayBadge()
    {
        IsHitTestVisible = false;
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Content = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(175, 0, 0, 0)),
            Child = new FontIcon
            {
                Glyph = "\uF5B0", FontSize = 11, Margin = new Thickness(2, 0, 0, 0),
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White)
            }
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
    }
}

// Eine Textzeile aus Links und normalem Text nebeneinander. Wird es eng, wird das letzte Stück gekürzt.
public sealed class LinkLine : Panel
{
    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
    {
        double x = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Windows.Foundation.Size(Math.Max(0, available.Width - x), available.Height));
            x += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Windows.Foundation.Size(Math.Min(x, available.Width), height);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size size)
    {
        double x = 0;
        foreach (var child in Children)
        {
            var width = Math.Min(child.DesiredSize.Width, Math.Max(0, size.Width - x));
            child.Arrange(new Windows.Foundation.Rect(x, 0, width, size.Height));
            x += width;
        }
        return size;
    }
}

// Zeilen und Kacheln reagieren als Ganzes:eine Fläche beim Überfahren, ein Klick irgendwo darauf öffnet.
public static class Hover
{
    private static Microsoft.UI.Xaml.Media.SolidColorBrush White(byte alpha) => new(Windows.UI.Color.FromArgb(alpha, 255, 255, 255));

    public static void Whole(Panel area, Action? open = null)
    {
        var idle = White(0);
        var over = White(22);
        area.Background = idle;
        area.PointerEntered += (_, _) => area.Background = over;
        area.PointerExited += (_, _) => area.Background = idle;
        area.PointerCanceled += (_, _) => area.Background = idle;
        if (open == null) return;
        area.Tapped += (_, e) =>
        {
            // Knöpfe darin behalten ihre eigene Aufgabe.
            for (var node = e.OriginalSource as DependencyObject; node != null && node != area; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
                if (node is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or ToggleSwitch or ComboBox) return;
            open();
        };
    }

    // Der Knopf in einer solchen Fläche zeichnet keine eigene mehr.
    public static void Quiet(Button button)
    {
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" })
            button.Resources[key] = White(0);
    }
}

// Symbolknopf, der seinen Zustand zeigt:Akzentfarbe, Punkt darunter und auf Wunsch ein anderes Symbol.
public sealed class StateButton : Button
{
    private readonly FontIcon icon = new() { FontSize = 17 };
    private readonly Ellipse dot = new()
    {
        Width = 4, Height = 4, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3),
        Visibility = Visibility.Collapsed
    };
    private string glyph = "";
    private string? activeGlyph;
    private bool active;

    public StateButton()
    {
        var grid = new Grid();
        grid.Children.Add(icon);
        grid.Children.Add(dot);
        Content = grid;
        Padding = new Thickness(0);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        dot.Fill = (Brush)Application.Current.Resources["Accent"];
    }

    public string Glyph { get => glyph; set { glyph = value; Show(); } }
    public string? ActiveGlyph { get => activeGlyph; set { activeGlyph = value; Show(); } }
    public bool Dot { get; set; } = true;
    public bool IsActive { get => active; set { active = value; Show(); } }

    private void Show()
    {
        icon.Glyph = active && activeGlyph != null ? activeGlyph : glyph;
        if (active) icon.Foreground = (Brush)Application.Current.Resources["Accent"];
        else icon.ClearValue(IconElement.ForegroundProperty);
        dot.Visibility = active && Dot ? Visibility.Visible : Visibility.Collapsed;
    }
}

// Bricht Elemente in die nächste Zeile um, wenn das Fenster schmal ist.
public sealed class WrapPanel : Panel
{
    public double Spacing { get; set; } = 10;

    protected override Size MeasureOverride(Size available) => Lay(available.Width, false);
    protected override Size ArrangeOverride(Size size) { Lay(size.Width, true); return size; }

    private Size Lay(double width, bool arrange)
    {
        double x = 0, y = 0, line = 0, widest = 0;
        foreach (var child in Children)
        {
            if (!arrange) child.Measure(new Size(width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (size.Width == 0) continue;
            if (x > 0 && x + size.Width > width) { y += line + Spacing; x = 0; line = 0; }
            if (arrange) child.Arrange(new Rect(x, y, size.Width, size.Height));
            x += size.Width + Spacing;
            line = Math.Max(line, size.Height);
            widest = Math.Max(widest, x - Spacing);
        }
        return new Size(widest, y + line);
    }
}
