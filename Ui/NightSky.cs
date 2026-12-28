using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace JellycloudMusic;

// Ambient Glow und Sternenhimmel der Anmeldung, mit den Werten des Jellycloud Players (Verlauf Lila zu Blau,
// ein Stern je 420 Quadratpunkte, eine Umdrehung in 12 Minuten). Alles sind fertige Bilder, bewegt werden sie
// von der Grafikkarte; wird die Fläche nicht gezeigt, ist nichts angelegt.
internal sealed class NightSky(Canvas host)
{
    private static readonly (double R, double G, double B) Violet = (94, 58, 190), Blue = (38, 78, 190);
    private readonly bool moves = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
    private readonly List<Storyboard> running = [];
    private double width, height;
    private bool shown;
    private Image? glow;

    public void Show(bool visible)
    {
        if (visible == shown) return;
        shown = visible;
        host.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) Draw();
        else Clear();
    }

    public void Resize(double w, double h)
    {
        host.Clip = new RectangleGeometry { Rect = new(0, 0, w, h) };
        // Der Schein dehnt sich mit; neu gerechnet wird erst bei größeren Änderungen.
        if (glow != null) (glow.Width, glow.Height) = (w, h);
        if (Math.Abs(w - width) < 80 && Math.Abs(h - height) < 80) return;
        (width, height) = (w, h);
        if (!shown) return;
        Clear();
        Draw();
    }

    private void Clear()
    {
        foreach (var story in running) story.Stop();
        running.Clear();
        host.Children.Clear();
        glow = null;
    }

    private void Draw()
    {
        if (width < 1 || height < 1) return;
        host.Children.Add(glow = new Image { Source = Glow(), Width = width, Height = height, Stretch = Stretch.Fill });

        // Der Himmel dreht sich um einen Punkt knapp über der Mitte; sein Kreis reicht bis in die fernste Ecke.
        double cx = width * .5, cy = height * .44, cover = Math.Sqrt(cx * cx + Math.Pow(Math.Max(cy, height - cy), 2)) + 80;
        var scale = Math.Clamp(host.XamlRoot?.RasterizationScale ?? 1, 1, 1.5);
        var sky = new Canvas { Width = cover * 2, Height = cover * 2 };
        Canvas.SetLeft(sky, cx - cover);
        Canvas.SetTop(sky, cy - cover);
        var turn = new RotateTransform { CenterX = cover, CenterY = cover };
        sky.RenderTransform = turn;
        var layers = Stars((int)(cover * 2 * scale), scale);
        for (var i = 0; i < layers.Length; i++)
        {
            var image = new Image { Source = layers[i], Width = cover * 2, Height = cover * 2 };
            sky.Children.Add(image);
            // Die erste Ebene leuchtet ruhig, die beiden anderen funkeln in eigenem Takt.
            if (i > 0 && moves) Run(image, "Opacity", 1, .55, i == 1 ? 2.3 : 3.7, true);
        }
        host.Children.Add(sky);
        if (moves) Run(turn, "Angle", 0, 360, 720, false);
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

    // Je ein Lichtschein vom oberen und unteren Rand: elliptisch, mit Glockenabfall, links violett, rechts blau.
    private WriteableBitmap Glow()
    {
        int w = (int)width, h = (int)height;
        var reach = Math.Min(760, height * .58);
        var floor = Math.Exp(-3.4);
        var noise = new Random(7);
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            double top = (y + .08 * reach) / reach, bottom = (h - y + .08 * reach) / reach;
            var vertical = Math.Min(Math.Abs(top), Math.Abs(bottom));
            if (vertical >= 1) continue;
            for (var x = 0; x < w; x++)
            {
                var side = (x - width * .5) / width;
                var share = side * side + vertical * vertical;
                if (share >= 1) continue;
                var alpha = .85 * (Math.Exp(-3.4 * share) - floor) / (1 - floor);
                var mix = Math.Clamp(x / width, 0, 1);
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
    private WriteableBitmap[] Stars(int size, double scale)
    {
        var count = Math.Clamp((int)(width * height / 420), 700, 2600);
        var cover = size / 2.0;
        // Auf den sichtbaren Ausschnitt gerechnet: der Kreis ist größer als das Fenster.
        var total = (int)(count * Math.PI * Math.Pow(cover / scale, 2) / (width * height));
        var random = new Random(0x57A25C7);
        var layers = new[] { new byte[size * size * 4], new byte[size * size * 4], new byte[size * size * 4] };
        for (var i = 0; i < total; i++)
        {
            double radius = Math.Sqrt(random.NextDouble()) * cover, angle = random.NextDouble() * Math.PI * 2;
            var brightness = Math.Pow(random.NextDouble(), 2.6);
            var layer = brightness > .4 ? 1 + random.Next(2) : 0;
            Dot(layers[layer], size, cover + radius * Math.Cos(angle), cover + radius * Math.Sin(angle),
                (.6 + 1.5 * brightness) * scale, .16 + .84 * brightness, brightness > .82);
        }
        return layers.Select(pixels => Bitmap(size, size, pixels)).ToArray();
    }

    private static void Dot(byte[] pixels, int size, double cx, double cy, double diameter, double opacity, bool halo)
    {
        double core = diameter / 2, outer = halo ? diameter * 2 : core + 1;
        for (var y = Math.Max(0, (int)(cy - outer)); y <= Math.Min(size - 1, (int)(cy + outer) + 1); y++)
            for (var x = Math.Max(0, (int)(cx - outer)); x <= Math.Min(size - 1, (int)(cx + outer) + 1); x++)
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
                var at = (y * size + x) * 4;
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
