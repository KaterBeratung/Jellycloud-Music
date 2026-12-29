using JellycloudMusic.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace JellycloudMusic;

// Selbst gezeichnete Cover für Top 100 und Genre-Mixe, ohne Bilddateien.
public sealed partial class MainWindow
{
    // Gezeichnet wird auf 1000 × 1000, die Viewbox bringt es auf die gewünschte Kantenlänge.
    private static FrameworkElement MixCover(MixStyle style, double side)
    {
        var face = new Grid
        {
            Width = 1000, Height = 1000, Clip = new RectangleGeometry { Rect = new Rect(0, 0, 1000, 1000) },
            Background = Gradient(new Point(0, 0), new Point(1, 1), Rgb(style.Top), Rgb(style.Bottom))
        };
        var art = new Canvas { Width = 1000, Height = 1000 };
        DrawMotif(art, style.Motif, Rgb(style.Ink));
        face.Children.Add(art);
        // Sehr klein, etwa in der Seitenleiste, bleibt nur das Muster und bei den Charts die Zahl.
        if (side > 80)
        {
            // Unter der Schrift etwas dunkler, damit sie auf jedem Muster lesbar bleibt.
            face.Children.Add(new Rectangle { Fill = Gradient(new Point(.5, .5), new Point(.5, 1), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(140, 0, 0, 0)) });
            face.Children.Add(MixWords(style));
        }
        else if (style.Chart)
        {
            var hundred = MixWord("100", 380, FontWeights.Black);
            hundred.HorizontalAlignment = HorizontalAlignment.Center;
            hundred.VerticalAlignment = VerticalAlignment.Center;
            face.Children.Add(hundred);
        }
        return new Viewbox { Width = side, Height = side, Child = face };
    }

    private static StackPanel MixWords(MixStyle style)
    {
        var words = new StackPanel { Margin = new Thickness(80), Spacing = 0, VerticalAlignment = VerticalAlignment.Bottom };
        if (style.Chart)
        {
            words.Children.Add(MixWord("TOP", 130, FontWeights.Black));
            words.Children.Add(MixWord("100", 360, FontWeights.Black, 1.0));
        }
        // Lange Namen werden kleiner, höchstens auf die Hälfte, danach abgeschnitten.
        var label = MixWord(style.Label, style.Chart ? 110 : 180, FontWeights.Black);
        label.MaxWidth = 1680;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        words.Children.Add(new Viewbox { Child = label, StretchDirection = StretchDirection.DownOnly, MaxWidth = 840, HorizontalAlignment = HorizontalAlignment.Left });
        // Unter dem Namen eines Genre-Mixes steht „MIX“.
        if (!style.Chart)
        {
            var mix = MixWord("MIX", 90, FontWeights.Bold);
            mix.CharacterSpacing = 222;
            mix.Opacity = .8;
            words.Children.Add(mix);
        }
        return words;
    }

    // Die Schrift gehört zum Bild: Die Textgröße von Windows vergrößert sie nicht mit.
    private static TextBlock MixWord(string text, double size, FontWeight weight, double line = 1.12) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, FontFamily = new FontFamily("Segoe UI"),
        Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)), IsTextScaleFactorEnabled = false,
        LineHeight = size * line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight
    };

    private static Color Rgb(int value) => Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    private static LinearGradientBrush Gradient(Point from, Point to, Color first, Color last)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        brush.GradientStops.Add(new GradientStop { Color = first, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = last, Offset = 1 });
        return brush;
    }

    // Die Muster auf dem Verlauf. Alle Maße sind Anteile der Kantenlänge.
    private static void DrawMotif(Canvas canvas, MixMotif motif, Color ink)
    {
        const double S = 1000;
        var white = Color.FromArgb(255, 255, 255, 255);
        var black = Color.FromArgb(255, 0, 0, 0);
        static SolidColorBrush Paint(Color color, double opacity = 1) => new(color) { Opacity = opacity };

        T Put<T>(T shape, double x = 0, double y = 0) where T : UIElement
        {
            Canvas.SetLeft(shape, x * S);
            Canvas.SetTop(shape, y * S);
            canvas.Children.Add(shape);
            return shape;
        }
        Ellipse Disc(double x, double y, double radius, Brush fill) =>
            Put(new Ellipse { Width = radius * 2 * S, Height = radius * 2 * S, Fill = fill }, x - radius, y - radius);
        // Die Linie liegt mittig auf dem Rand; XAML zeichnet sie innerhalb der Form, deshalb ist diese um die Breite größer.
        T Outline<T>(T shape, double x, double y, double halfWidth, double halfHeight, double width, Brush stroke) where T : Shape
        {
            shape.Width = (halfWidth * 2 + width) * S;
            shape.Height = (halfHeight * 2 + width) * S;
            shape.Stroke = stroke;
            shape.StrokeThickness = width * S;
            return Put(shape, x - halfWidth - width / 2, y - halfHeight - width / 2);
        }
        static PointCollection Points(IEnumerable<(double X, double Y)> points)
        {
            var collection = new PointCollection();
            foreach (var (x, y) in points) collection.Add(new Point(x * S, y * S));
            return collection;
        }
        void Area(Brush fill, params (double, double)[] points) => Put(new Polygon { Points = Points(points), Fill = fill });
        void Stroke(IEnumerable<(double, double)> points, double width, double opacity) => Put(new Polyline
        {
            Points = Points(points), Stroke = Paint(ink, opacity), StrokeThickness = width * S, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        });

        switch (motif)
        {
            case MixMotif.Bubbles:
                foreach (var (x, y, r, o) in new[] { (.72, .28, .22, .85), (.38, .2, .1, .6), (.9, .62, .14, .5), (.52, .5, .07, .75), (.18, .44, .13, .35), (.86, .08, .06, .7) })
                    Disc(x, y, r, Paint(ink, o));
                break;
            case MixMotif.Records:
                // Eine Schallplatte, halb aus dem Bild.
                Disc(.72, .32, .4, Paint(black, .75));
                foreach (var ring in new[] { .34, .29, .24, .19 }) Outline(new Ellipse(), .72, .32, ring, ring, .006, Paint(white, .14));
                Disc(.72, .32, .12, Paint(ink));
                Disc(.72, .32, .018, Paint(black));
                break;
            case MixMotif.Stripes:
                foreach (var (offset, width, o) in new[] { (.15, .16, .9), (.45, .07, .6), (.66, .03, .9) })
                    Area(Paint(ink, o), (offset + .35, 0), (offset + .35 + width, 0), (offset + width - .15, 1), (offset - .15, 1));
                break;
            case MixMotif.Tunnel:
                for (var step = 0; step < 7; step++)
                {
                    var half = .06 + step * .085;
                    Outline(new Rectangle(), .62, .38, half, half, .012, Paint(ink, 1 - step * .12));
                }
                break;
            case MixMotif.Spikes:
                double[] heights = [.04, .12, .07, .3, .1, .38, .16, .24, .05, .34, .12, .2, .06];
                var spikes = new List<(double, double)> { (-.02, .38) };
                for (var i = 0; i < heights.Length; i++)
                {
                    var x = (double)i / (heights.Length - 1);
                    spikes.Add((x, .38 - heights[i]));
                    spikes.Add((x + .035, .38 + heights[i]));
                }
                Stroke(spikes, .022, 1);
                break;
            case MixMotif.Sunset:
                // Die Sonne ist nach unten hin in Streifen zerlegt: je ein Ausschnitt zwischen den Lücken.
                foreach (var (from, to) in new[] { (0.0, .42), (.432, .50), (.518, .57), (.594, .63), (.66, 1.0) })
                {
                    var sun = Disc(.64, .4, .27, Paint(ink, .95));
                    sun.Clip = new RectangleGeometry { Rect = new Rect(0, (from - .13) * S, .54 * S, (to - from) * S) };
                }
                break;
            case MixMotif.Bolt:
                Area(Paint(ink), (.66, .04), (.38, .46), (.56, .46), (.46, .78), (.86, .3), (.66, .3), (.82, .04));
                break;
            case MixMotif.Heart:
                for (var ray = 0; ray < 14; ray++)
                {
                    var angle = ray / 14.0 * 2 * Math.PI;
                    Stroke([(.64 + Math.Cos(angle) * .29, .34 + Math.Sin(angle) * .29), (.64 + Math.Cos(angle) * .46, .34 + Math.Sin(angle) * .46)], .02, .45);
                }
                var heart = new PathFigure { StartPoint = new Point(.64 * S, .54 * S), IsClosed = true };
                heart.Segments.Add(new BezierSegment { Point1 = new(.3 * S, .34 * S), Point2 = new(.46 * S, .08 * S), Point3 = new(.64 * S, .24 * S) });
                heart.Segments.Add(new BezierSegment { Point1 = new(.82 * S, .08 * S), Point2 = new(.98 * S, .34 * S), Point3 = new(.64 * S, .54 * S) });
                var outline = new PathGeometry();
                outline.Figures.Add(heart);
                Put(new Microsoft.UI.Xaml.Shapes.Path { Data = outline, Fill = Paint(ink) });
                break;
            case MixMotif.Waves:
                for (var row = 0; row < 5; row++)
                    Stroke(Enumerable.Range(0, 41).Select(i => (i / 40.0, .16 + row * .11 + Math.Sin(i / 40.0 * 2.4 * Math.PI + row * .7) * .055)), .022, 1 - row * .17);
                break;
            case MixMotif.Lasers:
                foreach (var (x, o) in new[] { (-.1, .5), (.15, .9), (.4, .4), (.7, .8), (.95, .55), (1.15, .7) })
                    Area(Paint(ink, o * .55), (.55, -.02), (x - .035, 1), (x + .035, 1));
                Disc(.55, .02, .09, Paint(ink));
                break;
            case MixMotif.Breakbeat:
                double[] frequencies = [3, 7, 12];
                for (var row = 0; row < frequencies.Length; row++)
                    Stroke(Enumerable.Range(0, 91).Select(i => i / 90.0)
                        .Select(x => (x, .2 + row * .17 + Math.Sin(x * frequencies[row] * Math.PI) * .06 * Math.Sin(x * Math.PI))), .016, 1 - row * .2);
                break;
            case MixMotif.Shards:
                Area(Paint(ink, .85), (.45, 0), (.7, 0), (.52, .62));
                Area(Paint(ink, .55), (.75, 0), (1, .1), (.64, .5));
                Area(Paint(ink, .7), (1, .25), (1, .55), (.6, .66));
                Area(Paint(ink, .4), (.2, 0), (.36, 0), (.44, .4));
                break;
            case MixMotif.Bars:
                double[] levels = [.22, .4, .3, .52, .36, .46, .26];
                for (var i = 0; i < levels.Length; i++)
                    Put(new Rectangle { Width = .075 * S, Height = levels[i] * S, RadiusX = .035 * S, RadiusY = .035 * S, Fill = Paint(ink, .9) },
                        .1 + i * .12, .62 - levels[i]);
                break;
            case MixMotif.Flag:
                foreach (var (y, band) in new[] { (.12, black), (.24, Rgb(0xDD0000)), (.36, Rgb(0xFFCE00)) })
                    Area(Paint(band, .95), (.4, y + .1), (1, y - .06), (1, y + .06), (.4, y + .22));
                break;
            case MixMotif.Globe:
                const double X = .68, Y = .34, Radius = .28;
                Outline(new Ellipse(), X, Y, Radius, Radius, .014, Paint(ink));
                foreach (var width in new[] { .1, .2 }) Outline(new Ellipse(), X, Y, width, Radius, .01, Paint(ink, .7));
                foreach (var y in new[] { -.14, 0, .14 })
                {
                    var half = Math.Sqrt(Radius * Radius - y * y);
                    Stroke([(X - half, Y + y), (X + half, Y + y)], .01, .7);
                }
                break;
        }
    }

    // Playlists ohne eigenes Bild: aus den Charts oder einem Genre-Mix geladene zeigen dasselbe Cover wie dort,
    // alle anderen die Kachel aus vier Alben. Sonst null, dann steht an der Stelle ein einzelnes Bild.
    private FrameworkElement? DrawnCover(Shelf item, double side)
    {
        if (item.List is not { } list) return null;
        if (MixCovers.OfPlaylist(list.Name, list.Cover) is { } style) return MixCover(style, side);
        return OwnPicture(item) || FourAlbums(item).Length < 4 ? null : Mosaic(item, side);
    }

    private bool OwnPicture(Shelf item) => server != null && item.List is { Cover.Length: > 0 };

    // Die ersten vier Cover aus verschiedenen Alben, in der Reihenfolge der Liste.
    private static Track[] FourAlbums(Shelf item) =>
        item.Tracks.Where(t => t.HasCover || t.CoverUrl != null).DistinctBy(t => t.Key).Take(4).ToArray();
}
