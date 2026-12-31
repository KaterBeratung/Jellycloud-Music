using System.Runtime.InteropServices.WindowsRuntime;
using JellycloudMusic.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.UI;
using Windows.UI.Text;

namespace JellycloudMusic;

// Die Cover der eigenen Mixe und Radios: Künstlerfoto oder Albumcover und darauf der Name. Wie in der Apple-App.
public sealed partial class MainWindow
{
    private static readonly HttpClient PictureWeb = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 8 << 20 };
    // Fotos der Künstler, je Name eine Anfrage, und die daraus fertigen Bilder.
    private readonly Dictionary<string, Task<byte[]?>> photos = new();
    private readonly Dictionary<string, ImageSource> faces = new();

    private void ForgetFaces()
    {
        photos.Clear();
        faces.Clear();
    }

    // Gezeichnet wird auf 1000 × 1000, die Viewbox bringt es auf die gewünschte Kantenlänge.
    private FrameworkElement TasteCover(Mix mix, Track[] tracks, double side)
    {
        var face = new Grid { Width = 1000, Height = 1000, Clip = new RectangleGeometry { Rect = new Rect(0, 0, 1000, 1000) } };
        // Bilder nur so groß laden, wie sie gezeigt werden.
        var pixels = side > 180 ? 500 : 320;
        if (mix.Kind == MixKind.Weekly) BlockCover(face, side, [Lang.T("DEIN MIX"), Lang.T("DER WOCHE")], 0xB57BFF, 0xFF4632);
        else if (mix.Kind == MixKind.Radar) BlockCover(face, side, ["RELEASE", "RADAR"], 0x3BE8B0, 0x2F74DB);
        else if (mix.IsRadio) RadioCover(face, mix, tracks, side, pixels);
        else PhotoCover(face, mix, tracks, side, pixels);
        var box = new Viewbox { Width = side, Height = side, Child = face };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, mix.Title);
        return box;
    }

    // Ein Titel dieses Künstlers aus dem Mix, sonst irgendeiner mit Cover.
    private static Track? CoverOf(Track[] tracks, string artist)
    {
        bool Pictured(Track t) => t.HasCover || t.CoverUrl != null;
        return tracks.FirstOrDefault(t => Pictured(t) && artist.Length > 0 && t.Artist.Contains(artist, StringComparison.OrdinalIgnoreCase))
            ?? tracks.FirstOrDefault(Pictured);
    }

    private static SolidColorBrush Solid(int rgb) => new(Rgb(rgb));

    private static TextBlock CoverWord(string text, double size, FontWeight weight, Brush color) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, FontFamily = new FontFamily("Segoe UI"), Foreground = color,
        IsTextScaleFactorEnabled = false, TextTrimming = TextTrimming.CharacterEllipsis
    };

    // Kreis mit dem Notenzeichen oben links.
    private static FrameworkElement CoverMark(Color circle, Color note)
    {
        var mark = new Grid
        {
            Width = 120, Height = 120, Margin = new Thickness(55),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        mark.Children.Add(new Ellipse { Fill = new SolidColorBrush(circle) });
        mark.Children.Add(NoteSign(note, 76));
        return mark;
    }

    // Das Notenzeichen der App (Assets/Note.png) als Form, damit es sich in jeder Farbe zeichnen lässt.
    private static FrameworkElement NoteSign(Color color, double size)
    {
        var ink = new SolidColorBrush(color);
        var canvas = new Canvas { Width = 381, Height = 366 };
        // Balken und beide Hälse in einem Zug.
        var stems = new PointCollection();
        foreach (var (x, y) in new[] { (117, 54), (121, 48), (127, 45), (366, 0), (377, 2), (381, 11), (381, 256), (345, 256),
                     (345, 92), (152, 129), (152, 299), (117, 299) })
            stems.Add(new Point(x, y));
        canvas.Children.Add(new Polygon { Points = stems, Fill = ink });
        foreach (var (x, y) in new[] { (76.0, 299.0), (305.0, 256.0) })
        {
            var head = new Ellipse
            {
                Width = 154, Height = 120, Fill = ink, RenderTransformOrigin = new Point(.5, .5),
                RenderTransform = new RotateTransform { Angle = -12 }
            };
            Canvas.SetLeft(head, x - 77);
            Canvas.SetTop(head, y - 60);
            canvas.Children.Add(head);
        }
        return new Viewbox
        {
            Width = size, Height = size, Child = canvas,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
    }

    // Mixtape, „Meistgehört“ und Genre: Foto und unten ein farbiger Balken mit dem Namen.
    private void PhotoCover(Grid face, Mix mix, Track[] tracks, double side, int pixels)
    {
        var artist = mix.Artists.FirstOrDefault() ?? "";
        face.Background = Solid(0x23232B);
        var faint = NoteSign(Color.FromArgb(70, 255, 255, 255), 280);
        face.Children.Add(faint);
        var picture = new Image { Width = 1000, Height = 1000, Stretch = Stretch.UniformToFill };
        face.Children.Add(picture);
        LoadFace(artist, CoverOf(tracks, artist), mix.Kind == MixKind.Tape, pixels, source => picture.Source = source);

        var color = Solid(mix.Tint);
        if (side <= 100)
        {
            face.Children.Add(new Border { Height = 90, Background = color, VerticalAlignment = VerticalAlignment.Bottom });
            return;
        }
        var tape = mix.Kind == MixKind.Tape;
        var title = CoverWord(mix.Title, 98, FontWeights.ExtraBold, Solid(0x000000));
        var strip = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 75) };
        strip.Children.Add(new Border
        {
            Background = color, Margin = new Thickness(75, 0, tape ? 75 : 0, 0), Padding = new Thickness(40, 20, 40, 24),
            // Lange Namen werden kleiner, höchstens auf 60 Prozent, danach abgeschnitten.
            Child = new Viewbox
            {
                Child = title, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
                MaxWidth = 1000 - 75 - (tape ? 75 : 0) - 80, Height = 130
            }
        });
        title.MaxWidth = (1000 - 75 - (tape ? 75 : 0) - 80) / .6;
        // Genre und „Meistgehört“ tragen links am Rand noch einen Streifen.
        if (!tape) strip.Children.Add(new Border { Width = 35, Background = color, HorizontalAlignment = HorizontalAlignment.Left });
        face.Children.Add(strip);
        face.Children.Add(CoverMark(Rgb(mix.Tint), Rgb(0x000000)));
    }

    // Große schmale Schrift vor versetzten Blöcken mit Verlauf.
    private static void BlockCover(Grid face, double side, string[] lines, int from, int to)
    {
        face.Background = Solid(0x1D1D22);
        var blocks = new Canvas { Width = 1000, Height = 1000 };
        foreach (var (x, y, width, height) in new[] { (0, 0, 110, 200), (340, -20, 130, 250), (660, 0, 130, 170), (930, 20, 100, 260),
                     (0, 800, 100, 220), (240, 760, 130, 120), (500, 860, 130, 160), (800, 780, 120, 240) })
        {
            var points = new PointCollection { new(x, y), new(x + width, y + 40), new(x + width, y + height + 40), new(x, y + height) };
            blocks.Children.Add(new Polygon { Points = points, Fill = Gradient(new Point(0, 0), new Point(0, 1), Rgb(from), Rgb(to)) });
        }
        face.Children.Add(blocks);
        if (side <= 80) return;

        var words = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var line in lines)
        {
            var word = CoverWord(line, 220, FontWeights.Bold, Solid(0xFFFFFF));
            word.FontFamily = new FontFamily("Bahnschrift");
            word.FontStretch = FontStretch.Condensed;
            word.HorizontalAlignment = HorizontalAlignment.Center;
            word.LineHeight = 205;
            word.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            words.Children.Add(word);
        }
        face.Children.Add(new Viewbox
        {
            Child = words, StretchDirection = StretchDirection.DownOnly, MaxWidth = 880,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform { Angle = -4 }
        });
        face.Children.Add(CoverMark(Rgb(0xFFFFFF), Rgb(0x000000)));
    }

    // Drei Kreise: in der Mitte, worum es geht, daneben, wer noch dazukommt.
    private void RadioCover(Grid face, Mix mix, Track[] tracks, double side, int pixels)
    {
        var background = Solid(mix.Tint);
        face.Background = background;
        var circles = new Canvas { Width = 1000, Height = 1000 };
        string Who(int index) => index < mix.Artists.Length ? mix.Artists[index] : "";

        void Circle(double x, double y, double diameter, string artist, Track? fallback, double ring = 0)
        {
            void Put(Shape shape)
            {
                Canvas.SetLeft(shape, x - diameter / 2);
                Canvas.SetTop(shape, y - diameter / 2);
                circles.Children.Add(shape);
            }
            var fill = new ImageBrush { Stretch = Stretch.UniformToFill };
            Put(new Ellipse { Width = diameter, Height = diameter, Fill = Solid(0x23232B) });
            Put(new Ellipse { Width = diameter, Height = diameter, Fill = fill });
            if (ring > 0) Put(new Ellipse { Width = diameter, Height = diameter, Stroke = background, StrokeThickness = ring });
            LoadFace(artist, fallback, false, pixels, source => fill.ImageSource = source);
        }
        Circle(110, 440, 420, Who(1), CoverOf(tracks, Who(1)));
        Circle(890, 440, 420, Who(2), CoverOf(tracks, Who(2)));
        // Beim Titel-Radio steht sein Cover in der Mitte, beim Künstler-Radio dessen Foto.
        var song = mix.Kind == MixKind.SongRadio;
        Circle(500, 430, 540, song ? "" : Who(0), song ? tracks.FirstOrDefault() : CoverOf(tracks, Who(0)), 14);
        face.Children.Add(circles);
        if (side <= 100) return;

        face.Children.Add(CoverMark(Rgb(0x000000), Rgb(mix.Tint)));
        var radio = CoverWord("RADIO", 70, FontWeights.ExtraBold, Solid(0x000000));
        radio.CharacterSpacing = 170;
        radio.Margin = new Thickness(75);
        radio.HorizontalAlignment = HorizontalAlignment.Right;
        radio.VerticalAlignment = VerticalAlignment.Top;
        face.Children.Add(radio);
        var title = CoverWord(mix.Title, 105, FontWeights.ExtraBold, Solid(0x000000));
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxLines = 2;
        title.LineHeight = 118;
        title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        title.Margin = new Thickness(65, 0, 65, 50);
        title.VerticalAlignment = VerticalAlignment.Bottom;
        face.Children.Add(title);
    }

    // Foto des Künstlers vom eigenen Server; gibt es keines, das Cover eines seiner Titel.
    private async void LoadFace(string artist, Track? fallback, bool gray, int pixels, Action<ImageSource> show)
    {
        var source = server;
        var key = artist + "\n" + fallback?.Id + "\n" + gray + pixels;
        if (faces.TryGetValue(key, out var ready)) { show(ready); return; }
        try
        {
            var bytes = artist.Length > 0 ? await Photo(artist) : null;
            bytes ??= fallback == null ? null : await CoverBytes(fallback, pixels);
            if (bytes == null || source != server) return;
            await coverSlots.WaitAsync(lifetime.Token);
            try
            {
                var picture = await Decoded(bytes, gray, pixels);
                if (faces.Count >= 120) faces.Clear();
                faces[key] = picture;
                show(picture);
            }
            finally { coverSlots.Release(); }
        }
        // Ohne Bild bleibt die Fläche mit dem blassen Notenzeichen.
        catch when (!closed) { }
    }

    private async Task<byte[]?> Photo(string artist)
    {
        if (server is not { IsSubsonic: false } api || offlineMode) return null;
        if (!photos.TryGetValue(artist, out var pending)) photos[artist] = pending = Fetch();
        try { return await pending; }
        catch { photos.Remove(artist); return null; }

        async Task<byte[]?> Fetch()
        {
            try
            {
                // Ein neu gespeichertes Foto hat einen neuen Stand und wird damit neu geholt.
                var (bytes, _) = await ServerPicture(api, "photo\n" + artist + (artistPhotos.TryGetValue(artist, out var saved) ? "\n" + saved.Version : ""),
                    token => api.Bytes("api/artists/photo-proxy?name=" + Downtify.Q(artist), token), lifetime.Token);
                // Für Unbekannte liefert Deezer eine graue Silhouette von wenigen Kilobyte.
                return bytes.Length > 5000 ? bytes : null;
            }
            catch (ApiException) { return null; }
        }
    }

    private async Task<byte[]?> CoverBytes(Track track, int pixels)
    {
        if (track.CoverUrl is { } address)
            return address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? (await WebPicture(address, lifetime.Token)).Bytes : null;
        if (track.LocalPath != null && offline?.Cover(track) is { } kept) return await File.ReadAllBytesAsync(kept, lifetime.Token);
        if (track.LocalPath is { } path)
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.MusicView, (uint)pixels, ThumbnailOptions.None);
            if (thumbnail?.Type != ThumbnailType.Image) return null;
            using var copy = new MemoryStream();
            await thumbnail.AsStreamForRead().CopyToAsync(copy);
            return copy.ToArray();
        }
        return track.HasCover && server is { } api ? (await CoverPicture(api, track, pixels > 300 ? 600 : 300, lifetime.Token)).Bytes : null;
    }

    private static async Task<ImageSource> Decoded(byte[] bytes, bool gray, int pixels)
    {
        using var stream = new MemoryStream(bytes).AsRandomAccessStream();
        if (!gray)
        {
            var picture = new BitmapImage { DecodePixelWidth = pixels };
            await picture.SetSourceAsync(stream);
            return picture;
        }
        // XAML kennt keine Sättigung: Die Bildpunkte werden selbst auf Grau gerechnet.
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var scale = Math.Min(1.0, (double)pixels / Math.Max(1, Math.Min(decoder.PixelWidth, decoder.PixelHeight)));
        var width = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale));
        var height = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale));
        var data = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant },
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
        for (var i = 0; i < data.Length; i += 4)
            data[i] = data[i + 1] = data[i + 2] = (byte)((data[i] * 29 + data[i + 1] * 150 + data[i + 2] * 77) >> 8);
        var bitmap = new WriteableBitmap((int)width, (int)height);
        data.CopyTo(bitmap.PixelBuffer);
        return bitmap;
    }
}
