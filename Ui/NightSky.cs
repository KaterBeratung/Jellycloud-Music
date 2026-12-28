using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace JellycloudMusic;

// Ambient Glow und Sternenhimmel der Anmeldung, mit den Werten des Jellycloud Players (Verlauf Lila zu Blau,
// eine Umdrehung in 12 Minuten). Alles sind fertige Bilder, bewegt werden sie von der Grafikkarte; wird die
// Fläche nicht gezeigt, ist nichts angelegt. Beim Ändern der Fenstergröße wird nichts neu gerechnet: der Schein
// dehnt sich, der Himmel rückt nur mit seiner Mitte mit, die Drehung läuft weiter.
internal sealed class NightSky(Canvas host)
{
    private static readonly (double R, double G, double B) Violet = (94, 58, 190), Blue = (38, 78, 190);
    // Der Himmel besteht aus wiederholten Kacheln dieser Kantenlänge; ein Stern je 480 Quadratpunkte.
    private const int Tile = 1024, PerTile = Tile * Tile / 480;
    private readonly bool moves = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
    private readonly List<Storyboard> running = [];
    private double width, height;
    private bool shown;
    private Image? top, bottom;
    private Canvas? sky;
    private Canvas[] layers = [];
    private WriteableBitmap[] stars = [];
    private int ring;

    public void Show(bool visible)
    {
        if (visible == shown) return;
        shown = visible;
        host.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) { Build(); Place(); }
        else Clear();
    }

    public void Resize(double w, double h)
    {
        (width, height) = (w, h);
        host.Clip = new RectangleGeometry { Rect = new(0, 0, w, h) };
        if (shown) Place();
    }

    private void Clear()
    {
        foreach (var story in running) story.Stop();
        running.Clear();
        host.Children.Clear();
        (top, bottom, sky, layers, stars, ring) = (null, null, null, [], [], 0);
    }

    private void Build()
    {
        // Unten steht dasselbe Licht gespiegelt.
        var light = Light();
        top = new Image { Source = light, Stretch = Stretch.Fill };
        bottom = new Image
        {
            Source = light, Stretch = Stretch.Fill,
            RenderTransformOrigin = new(.5, .5), RenderTransform = new ScaleTransform { ScaleY = -1 }
        };
        host.Children.Add(top);
        host.Children.Add(bottom);

        var turn = new RotateTransform();
        sky = new Canvas { RenderTransform = turn };
        stars = Stars(Math.Clamp(host.XamlRoot?.RasterizationScale ?? 1, 1, 1.5));
        layers = [new Canvas(), new Canvas(), new Canvas()];
        for (var i = 0; i < layers.Length; i++)
        {
            sky.Children.Add(layers[i]);
            // Die erste Ebene leuchtet ruhig, die beiden anderen funkeln in eigenem Takt.
            if (i > 0 && moves) Run(layers[i], "Opacity", 1, .55, i == 1 ? 2.3 : 3.7, true);
        }
        host.Children.Add(sky);
        if (moves) Run(turn, "Angle", 0, 360, 720, false);
    }

    private void Place()
    {
        if (width < 1 || height < 1 || sky == null || top == null || bottom == null) return;
        var reach = Math.Min(760, height * .58) * .92;
        (top.Width, top.Height) = (bottom.Width, bottom.Height) = (width, reach);
        Canvas.SetTop(bottom, height - reach);

        // Der Himmel dreht sich um einen Punkt knapp über der Mitte; die Kacheln reichen bis in die fernste Ecke.
        double cx = width * .5, cy = height * .44;
        Canvas.SetLeft(sky, cx);
        Canvas.SetTop(sky, cy);
        var needed = (int)Math.Ceiling(Math.Sqrt(cx * cx + Math.Pow(Math.Max(cy, height - cy), 2)) / Tile);
        if (needed <= ring) return;
        for (var y = -needed; y < needed; y++)
            for (var x = -needed; x < needed; x++)
            {
                if (x >= -ring && x < ring && y >= -ring && y < ring) continue;
                for (var i = 0; i < layers.Length; i++)
                {
                    var image = new Image { Source = stars[i], Width = Tile, Height = Tile };
                    Canvas.SetLeft(image, x * Tile);
                    Canvas.SetTop(image, y * Tile);
                    layers[i].Children.Add(image);
                }
            }
        ring = needed;
    }

    private void Run(DependencyObject target, string property, double from, double to, double seconds, bool backAndForth)
    {
        var animation = new DoubleAnimation
        {
            From = from, To = to, Duration = TimeSpan.FromSeconds(seconds),
            AutoReverse = backAndForth, RepeatBehavior = RepeatBehavior.Forever
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        var story = new Storyboard { Children = { animation } };
        running.Add(story);
        story.Begin();
    }

    // Lichtschein vom oberen Rand: elliptisch, mit Glockenabfall, links violett, rechts blau. Die Höhe des
    // Bildes entspricht 92 % der Reichweite, die Breite der Fensterbreite.
    private static WriteableBitmap Light()
    {
        const int w = 1024, h = 512;
        var floor = Math.Exp(-3.4);
        var noise = new Random(7);
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            var vertical = (y + .5) / h * .92 + .08;
            for (var x = 0; x < w; x++)
            {
                var mix = (x + .5) / w;
                var share = (mix - .5) * (mix - .5) + vertical * vertical;
                if (share >= 1) continue;
                var alpha = .85 * (Math.Exp(-3.4 * share) - floor) / (1 - floor);
                var at = (y * w + x) * 4;
                // Leichtes Rauschen, sonst zeigen sich im dunklen Auslauf Stufen.
                var grain = noise.NextDouble() + noise.NextDouble() - 1;
                var a = Math.Clamp(alpha * 255 + grain, 0, 255);
                pixels[at] = (byte)Math.Clamp((Violet.B + (Blue.B - Violet.B) * mix) * a / 255 + grain * .5, 0, a);
                pixels[at + 1] = (byte)Math.Clamp((Violet.G + (Blue.G - Violet.G) * mix) * a / 255 + grain * .5, 0, a);
                pixels[at + 2] = (byte)Math.Clamp((Violet.R + (Blue.R - Violet.R) * mix) * a / 255 + grain * .5, 0, a);
                pixels[at + 3] = (byte)a;
            }
        }
        return Bitmap(w, h, pixels);
    }

    // Viele schwache und wenige helle Sterne, gleichmäßig verteilt, jedes Mal derselbe Himmel.
    private static WriteableBitmap[] Stars(double scale)
    {
        var size = (int)(Tile * scale);
        var random = new Random(0x57A25C7);
        var pixels = new[] { new byte[size * size * 4], new byte[size * size * 4], new byte[size * size * 4] };
        for (var i = 0; i < PerTile; i++)
        {
            double x = random.NextDouble() * size, y = random.NextDouble() * size;
            var brightness = Math.Pow(random.NextDouble(), 2.6);
            var layer = brightness > .4 ? 1 + random.Next(2) : 0;
            Dot(pixels[layer], size, x, y, (.6 + 1.5 * brightness) * scale, .16 + .84 * brightness, brightness > .82);
        }
        return pixels.Select(layer => Bitmap(size, size, layer)).ToArray();
    }

    // Was über den Rand reicht, erscheint gegenüber; so stoßen die Kacheln ohne Naht aneinander.
    private static void Dot(byte[] pixels, int size, double cx, double cy, double diameter, double opacity, bool halo)
    {
        double core = diameter / 2, outer = halo ? diameter * 2 : core + 1;
        for (var y = (int)Math.Floor(cy - outer); y <= (int)(cy + outer) + 1; y++)
            for (var x = (int)Math.Floor(cx - outer); x <= (int)(cx + outer) + 1; x++)
            {
                var distance = Math.Sqrt((x + .5 - cx) * (x + .5 - cx) + (y + .5 - cy) * (y + .5 - cy));
                var alpha = Math.Clamp(core - distance + .5, 0, 1);
                if (halo)
                {
                    var t = distance / outer;
                    var around = t < .3 ? .34 : t < .6 ? .34 - (t - .3) / .3 * .26 : t < 1 ? .08 * (1 - t) / .4 : 0;
                    alpha = Math.Max(alpha, around);
                }
                if (alpha <= 0) continue;
                var at = ((y + size) % size * size + (x + size) % size) * 4;
                var value = (byte)(pixels[at + 3] + alpha * opacity * (255 - pixels[at + 3]));
                pixels[at] = pixels[at + 1] = pixels[at + 2] = pixels[at + 3] = value;
            }
    }

    private static WriteableBitmap Bitmap(int w, int h, byte[] pixels)
    {
        var bitmap = new WriteableBitmap(w, h);
        using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(pixels);
        bitmap.Invalidate();
        return bitmap;
    }
}
