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

// Symbolknopf, der seinen Zustand zeigt: Akzentfarbe, Punkt darunter und auf Wunsch ein anderes Symbol.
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
