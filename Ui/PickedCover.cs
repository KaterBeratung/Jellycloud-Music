using JellycloudMusic.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace JellycloudMusic;

// Die Cover der festen Auswahl, wie auf dem iPhone: Verlauf, Lichtfleck, Dienst und Überschrift, unten rechts ein
// großes Zeichen oder die Zahl. Alles selbst gezeichnet, ohne Logos und ohne Netz.
public sealed partial class MainWindow
{
    // Gezeichnet wird auf 1000 × 1000, die Viewbox bringt es auf die gewünschte Kantenlänge.
    private static FrameworkElement PickedCover(PickedList list, double side)
    {
        var face = new Grid
        {
            Width = 1000, Height = 1000, Clip = new RectangleGeometry { Rect = new Rect(0, 0, 1000, 1000) },
            Background = Gradient(new Point(0, 0), new Point(1, 1), Rgb(list.From), Rgb(list.To))
        };
        // Weicher Lichtfleck oben rechts, in der Mitte zu 28 % weiß.
        var light = new Microsoft.UI.Xaml.Media.RadialGradientBrush
        { Center = new Point(.86, .12), GradientOrigin = new Point(.86, .12), RadiusX = .62, RadiusY = .62 };
        light.GradientStops.Add(new GradientStop { Color = Color.FromArgb(71, 255, 255, 255), Offset = 0 });
        light.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 255, 255, 255), Offset = 1 });
        face.Children.Add(new Rectangle { Fill = light });

        var art = new Canvas { Width = 1000, Height = 1000 };
        art.Children.Add(list.Number > 0 ? Numerals(list.Number) : Emblem(list.Symbol));
        face.Children.Add(art);

        var words = new StackPanel { Margin = new Thickness(80), Spacing = 20, VerticalAlignment = VerticalAlignment.Top };
        var service = MixWord(list.Service.ToUpperInvariant(), 58, FontWeights.SemiBold);
        service.CharacterSpacing = 160;
        service.Opacity = .75;
        words.Children.Add(service);
        // Eine lange Zeile verkleinert die Überschrift, statt umzubrechen oder abgeschnitten zu werden.
        words.Children.Add(new Viewbox
        {
            Child = MixWord(list.Headline, 140, FontWeights.Bold, 1.08), StretchDirection = StretchDirection.DownOnly,
            MaxWidth = 840, HorizontalAlignment = HorizontalAlignment.Left
        });
        face.Children.Add(words);
        return new Viewbox { Width = side, Height = side, Child = face };
    }

    private static Geometry Shaped(string data) => (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data);

    // Rund und sehr fett. Die Schriften von Windows haben keine solchen Ziffern, deshalb Striche mit runden Enden.
    private static FrameworkElement Numerals(int number)
    {
        var (data, width) = number == 100
            ? ("M14,28 L34,13 L34,88 M80,12 C95,12 99,30 99,50 C99,70 95,88 80,88 C65,88 61,70 61,50 C61,30 65,12 80,12 Z " +
               "M146,12 C161,12 165,30 165,50 C165,70 161,88 146,88 C131,88 127,70 127,50 C127,30 131,12 146,12 Z", 178.0)
            : ("M48,12 L18,12 L15,47 C20,42 26,40 32,40 C45,40 52,50 52,63 C52,78 43,88 31,88 C23,88 17,85 12,80 " +
               "M98,12 C113,12 117,30 117,50 C117,70 113,88 98,88 C83,88 79,70 79,50 C79,30 83,12 98,12 Z", 130.0);
        const double Tall = 340, Edge = 70;
        var digits = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = Shaped(data), Width = width, Height = 100, Opacity = .92,
            Stroke = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)), StrokeThickness = 22,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        var box = new Viewbox { Width = width * Tall / 100, Height = Tall, Child = digits };
        Canvas.SetLeft(box, 1000 - Edge - box.Width);
        Canvas.SetTop(box, 1000 - Edge - Tall);
        return box;
    }

    // Groß, blass, leicht gedreht und unten rechts über den Rand hinaus.
    private static FrameworkElement Emblem(PickedSymbol symbol)
    {
        var shape = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = Shaped(Outlines(symbol)), Width = 100, Height = 100, Opacity = .3,
            Fill = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255))
        };
        var box = new Viewbox
        {
            Width = 640, Height = 640, Child = shape,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform { Angle = -12 }
        };
        Canvas.SetLeft(box, 470);
        Canvas.SetTop(box, 455);
        return box;
    }

    // Jedes Zeichen ist eine Fläche in einem Feld von 100. F0: Was sich überdeckt, wird zum Loch.
    private static string Outlines(PickedSymbol symbol) => symbol switch
    {
        PickedSymbol.Star => "M50,4 L62.3,35 L95.7,37.2 L70,58.5 L78.2,90.8 L50,73 L21.8,90.8 L30,58.5 L4.3,37.2 L37.7,35 Z",
        PickedSymbol.Flame => "F0 M52,3 C58,22 83,34 83,63 C83,83 69,97 50,97 C31,97 17,83 17,64 C17,49 25,39 31,32 C32,42 37,47 44,48 " +
            "C39,31 43,15 52,3 Z M50,56 C56,65 65,70 65,79 C65,87 58,92 50,92 C42,92 35,87 35,79 C35,71 44,65 50,56 Z",
        PickedSymbol.Sparkle => "M42,14 C46,39 55,48 80,52 C55,56 46,65 42,90 C38,65 29,56 4,52 C29,48 38,39 42,14 Z " +
            "M78,3 C80,13 84,17 94,19 C84,21 80,25 78,35 C76,25 72,21 62,19 C72,17 76,13 78,3 Z " +
            "M82,66 C83,73 86,76 93,77 C86,78 83,81 82,88 C81,81 78,78 71,77 C78,76 81,73 82,66 Z",
        PickedSymbol.Disc => "F0 " + Circle(50, 50, 48) + Circle(50, 50, 18) + Circle(50, 50, 12) + Circle(50, 50, 5),
        PickedSymbol.Microphone => "M50,3 C60,3 67,10 67,20 L67,50 C67,60 60,67 50,67 C40,67 33,60 33,50 L33,20 C33,10 40,3 50,3 Z " +
            "M20,45 L28,45 C28,61 37,72 50,72 C63,72 72,61 72,45 L80,45 C80,64 69,77 54,79.5 L54,88 L69,88 L69,96 L31,96 L31,88 " +
            "L46,88 L46,79.5 C31,77 20,64 20,45 Z",
        PickedSymbol.Waveform => Pill(2, 37, 63) + Pill(16, 23, 77) + Pill(30, 9, 91) + Pill(44, 2, 98) + Pill(58, 17, 83) +
            Pill(72, 28, 72) + Pill(86, 40, 60),
        PickedSymbol.Crown => "F1 M8,30 L30,50 L50,15 L70,50 L92,30 L84,75 L16,75 Z M16,81 L84,81 L84,92 L16,92 Z " +
            Circle(8, 27, 6.5) + Circle(50, 12, 6.5) + Circle(92, 27, 6.5),
        PickedSymbol.Headphones => "M9,58 C9,26 27,8 50,8 C73,8 91,26 91,58 L80,58 C80,33 67,19 50,19 C33,19 20,33 20,58 Z " +
            "M9,58 L27,58 C30,58 33,61 33,64 L33,89 C33,92 30,95 27,95 L19,95 C13,95 9,91 9,85 Z " +
            "M91,58 L73,58 C70,58 67,61 67,64 L67,89 C67,92 70,95 73,95 L81,95 C87,95 91,91 91,85 Z",
        PickedSymbol.Speaker => "F0 M25,3 L75,3 C80,3 83,6 83,11 L83,89 C83,94 80,97 75,97 L25,97 C20,97 17,94 17,89 L17,11 C17,6 20,3 25,3 Z " +
            Circle(50, 25, 9) + Circle(50, 65, 23) + Circle(50, 65, 9),
        PickedSymbol.Guitar => "F0 M43,1 L57,1 L55.5,14 L53.5,14 L53.5,42 C63,42 71,48 71,56 C71,62 67,64 67,68 C67,72 78,73 78,82 " +
            "C78,92 65,99 50,99 C35,99 22,92 22,82 C22,73 33,72 33,68 C33,64 29,62 29,56 C29,48 37,42 46.5,42 L46.5,14 L44.5,14 Z " +
            Circle(50, 63, 8.5) + "M39,80 L61,80 L61,86 L39,86 Z",
        _ => "M58,2 L17,57 L45,57 L35,98 L84,40 L55,40 L68,2 Z"
    };

    private static string Circle(double x, double y, double r) => FormattableString.Invariant(
        $"M{x},{y - r} A{r},{r} 0 1 1 {x},{y + r} A{r},{r} 0 1 1 {x},{y - r} Z ");

    // Senkrechter Balken mit runden Enden, 10 breit.
    private static string Pill(double x, double top, double bottom) => FormattableString.Invariant(
        $"M{x},{top + 5} A5,5 0 0 1 {x + 10},{top + 5} L{x + 10},{bottom - 5} A5,5 0 0 1 {x},{bottom - 5} Z ");
}
