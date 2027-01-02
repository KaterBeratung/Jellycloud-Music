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
    public PillButton()
    {
        SizeChanged += (_, e) => CornerRadius = new CornerRadius(e.NewSize.Height / 2);
        this.Press(1.03f, .96f);
    }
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

    // Wächst, solange die Zeile unter dem Zeiger liegt.
    public static void Lift(DependencyObject area, bool over)
    {
        if (area is PlayBadge badge) { Motion.Scale(badge, over ? 1.25f : 1); return; }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(area); i++) Lift(VisualTreeHelper.GetChild(area, i), over);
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
        Motion.SoftBackground(area);
        void Show(bool on) { area.Background = on ? over : idle; PlayBadge.Lift(area, on); }
        area.PointerEntered += (_, _) => Show(true);
        area.PointerExited += (_, _) => Show(false);
        area.PointerCanceled += (_, _) => Show(false);
        if (open == null) return;
        area.Tapped += (_, e) =>
        {
            // Knöpfe darin behalten ihre eigene Aufgabe.
            for (var node = e.OriginalSource as DependencyObject; node != null && node != area; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
                if (node is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or ToggleSwitch or ComboBox) return;
            open();
        };
    }

    // Kacheln heben ihr Cover an und holen den Play-Knopf ins Bild.
    public static void Card(FrameworkElement card, UIElement cover, Button? play = null, float lift = 1.04f)
    {
        if (play != null)
        {
            play.Press(1.12f, .94f);
            Motion.Reveal(play, false);
            play.GotFocus += (_, _) => Motion.Reveal(play, true);
            play.LostFocus += (_, _) => Motion.Reveal(play, false);
        }
        void Show(bool over)
        {
            Motion.Scale(cover, over ? lift : 1, 240);
            if (play != null) Motion.Reveal(play, over);
        }
        card.PointerEntered += (_, _) => Show(true);
        card.PointerExited += (_, _) => Show(false);
        card.PointerCanceled += (_, _) => Show(false);
        cover.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => Motion.Scale(cover, .98f, 90)), true);
        cover.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => Motion.Scale(cover, lift)), true);
    }

    // Der Knopf in einer solchen Fläche zeichnet keine eigene mehr.
    public static void Quiet(Button button)
    {
        button.Resources["ButtonShade"] = White(0);
    }
}

// Symbolknopf, der seinen Zustand zeigt:Akzentfarbe, Punkt darunter und auf Wunsch ein anderes Symbol.
public sealed class StateButton : Button
{
    // Zeichen der Schrift oder eine der Wolken; neu gebaut nur, wenn es wechselt.
    private readonly Grid face = new();
    private string drawn = "";
    private readonly ProgressRing ring = Icons.Ring();
    private readonly Ellipse disc = new() { Width = 22, Height = 22, Visibility = Visibility.Collapsed };
    private bool busy;
    private readonly Ellipse dot = new()
    {
        Width = 4, Height = 4, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3),
        Visibility = Visibility.Collapsed
    };
    // Das Funkeln der smarten Wiedergabe.
    private readonly PathIcon spark = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 5, 0),
        Visibility = Visibility.Collapsed,
        Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry),
            "M5,0 C5.4,3 7,4.6 10,5 C7,5.4 5.4,7 5,10 C4.6,7 3,5.4 0,5 C3,4.6 4.6,3 5,0 Z")
    };
    private string glyph = "";
    private string? activeGlyph;
    private bool active;

    public StateButton()
    {
        var grid = new Grid();
        ring.IsActive = false;
        ring.Visibility = Visibility.Collapsed;
        grid.Children.Add(disc);
        grid.Children.Add(face);
        grid.Children.Add(ring);
        grid.Children.Add(dot);
        grid.Children.Add(spark);
        Content = grid;
        Padding = new Thickness(0);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        dot.Fill = disc.Fill = (Brush)Application.Current.Resources["Accent"];
        spark.Foreground = (Brush)Application.Current.Resources["Accent"];
        this.Press(1.1f, .9f);
        Click += (_, _) => Motion.Pop(face);
    }

    // Zeilen setzen beim Scrollen alles neu; gezeichnet wird nur, wenn sich etwas ändert.
    public string Glyph { get => glyph; set { if (glyph == value) return; glyph = value; Show(); } }
    public string? ActiveGlyph { get => activeGlyph; set { if (activeGlyph == value) return; activeGlyph = value; Show(); } }
    public bool Dot { get; set; } = true;
    // Aktiv dunkel auf gefülltem Kreis statt nur farbig.
    private bool filled;
    public bool Filled { get => filled; set { if (filled == value) return; filled = value; Show(); } }
    // Läuft gerade: Ring statt Zeichen.
    public bool Busy { get => busy; set { if (busy == value) return; busy = value; Show(); } }
    public bool IsActive { get => active; set { if (active == value) return; active = value; Show(); } }
    public bool Sparkle { set => spark.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    private void Show()
    {
        var shown = active && activeGlyph != null ? activeGlyph : glyph;
        var full = active && Filled;
        var key = shown + full;
        if (key != drawn && shown.Length > 0)
        {
            face.Children.Clear();
            face.Children.Add(Icons.Make(shown, full ? 13 : 17));
            drawn = key;
        }
        if (face.Children.FirstOrDefault() is IconElement icon)
        {
            if (full) icon.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 21, 17, 39));
            else if (active) icon.Foreground = (Brush)Application.Current.Resources["Accent"];
            else icon.ClearValue(IconElement.ForegroundProperty);
        }
        disc.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        face.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        ring.IsActive = busy;
        ring.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        dot.Visibility = active && Dot ? Visibility.Visible : Visibility.Collapsed;
    }
}

// Bricht Elemente in die nächste Zeile um, wenn das Fenster schmal ist.
public sealed class WrapPanel : Panel
{
    public double Spacing { get; set; } = 10;
    public bool Centered { get; set; }
    // Jede Zeile endet am rechten Rand.
    public bool End { get; set; }

    protected override Size MeasureOverride(Size available) => Lay(available.Width, false);
    protected override Size ArrangeOverride(Size size) { Lay(size.Width, true); return size; }

    private Size Lay(double width, bool arrange)
    {
        double x = 0, y = 0, line = 0, widest = 0;
        var row = new List<(UIElement Child, double X, Size Size)>();
        // Mit Centered stehen die Teile einer Zeile auf gleicher Mitte, sonst oben bündig.
        void Place()
        {
            var shift = End && row.Count > 0 ? Math.Max(0, width - row[^1].X - row[^1].Size.Width) : 0;
            if (arrange) foreach (var item in row) item.Child.Arrange(new Rect(item.X + shift, y + (Centered ? (line - item.Size.Height) / 2 : 0), item.Size.Width, item.Size.Height));
            row.Clear();
        }
        foreach (var child in Children)
        {
            if (!arrange) child.Measure(new Size(width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (size.Width == 0) continue;
            // Bei vergrößerter Anzeige ist die zugeteilte Breite durchs Runden manchmal knapp kleiner als die gemessene.
            if (x > 0 && x + size.Width > width + 1) { Place(); y += line + Spacing; x = 0; line = 0; }
            row.Add((child, x, size));
            x += size.Width + Spacing;
            line = Math.Max(line, size.Height);
            widest = Math.Max(widest, x - Spacing);
        }
        Place();
        return new Size(widest, y + line);
    }
}
