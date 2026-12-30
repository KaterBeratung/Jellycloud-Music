namespace JellycloudMusic.Core;

// Die Cover der Top-Listen, für alle Dienste gleich gestaltet wie auf dem iPhone. Farben als 0xRRGGBB.
public sealed record ChartLook(string Service, bool Germany, int Count, int Light, int Strong, int Dark)
{
    public static ChartLook Of(string service, bool germany, int count)
    {
        var (light, strong, dark) = (service, germany) switch
        {
            ("Spotify", true) => (0xFF4D7D, 0xC2185B, 0x3B0A3F),
            ("YouTube Music", true) => (0xFF9A2E, 0xE23B2E, 0x4A0711),
            ("Spotify", false) => (0x8B6CFF, 0x4B37C9, 0x140B42),
            ("YouTube Music", false) => (0x23D3A8, 0x0E7C93, 0x06203A),
            (_, false) => (0x22C1F1, 0x2457D6, 0x0B0F3D),
            _ => (0xC8102E, 0x6E0A18, 0x140609)
        };
        return new(service, germany, count, light, strong, dark);
    }

    // Stützpunkte des Verlaufs, zeilenweise von oben: hell oben rechts, dunkel unten links, wo die Schrift steht.
    private static readonly (double X, double Y)[] Points =
        [(0, 0), (.55, 0), (1, 0), (0, .45), (.62, .4), (1, .6), (0, 1), (.4, 1), (1, 1)];

    // Der Verlauf als Bild mit size × size Punkten, je vier Bytes Blau, Grün, Rot, Deckung. Ein Verlauf über ein
    // Netz von 3 × 3 Punkten: Die Fläche wird weich zwischen ihnen gespannt und in kleinen Dreiecken gefüllt.
    public byte[] Gradient(int size)
    {
        int[] colors = [Strong, Light, Light, Dark, Strong, Light, Dark, Dark, Strong];
        var nodes = Points.Select((p, i) => new[] { p.X, p.Y, colors[i] >> 16 & 255, colors[i] >> 8 & 255, colors[i] & 255 }).ToArray();

        // Weiche Kurve durch drei Werte, at von 0 bis 2.
        static double Curve(double a, double b, double c, double at)
        {
            var (from, to, before, after, t) = at <= 1 ? (a, b, 2 * a - b, c, at) : (b, c, a, 2 * c - b, at - 1);
            double m0 = (to - before) / 2, m1 = (after - from) / 2, t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * from + (t3 - 2 * t2 + t) * m0 + (3 * t2 - 2 * t3) * to + (t3 - t2) * m1;
        }

        const int Steps = 48;
        var mesh = new double[Steps + 1, Steps + 1][];
        for (var row = 0; row <= Steps; row++)
            for (var column = 0; column <= Steps; column++)
            {
                double across = 2.0 * column / Steps, down = 2.0 * row / Steps;
                mesh[row, column] = Enumerable.Range(0, 5).Select(k => Curve(
                    Curve(nodes[0][k], nodes[1][k], nodes[2][k], across), Curve(nodes[3][k], nodes[4][k], nodes[5][k], across),
                    Curve(nodes[6][k], nodes[7][k], nodes[8][k], across), down)).ToArray();
            }

        var pixels = new byte[size * size * 4];
        void Triangle(double[] a, double[] b, double[] c)
        {
            double ax = a[0] * size, ay = a[1] * size, bx = b[0] * size, by = b[1] * size, cx = c[0] * size, cy = c[1] * size;
            var area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
            if (Math.Abs(area) < 1e-9) return;
            for (var y = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy)))); y < Math.Min(size, Math.Ceiling(Math.Max(ay, Math.Max(by, cy)))); y++)
                for (var x = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)))); x < Math.Min(size, Math.Ceiling(Math.Max(ax, Math.Max(bx, cx)))); x++)
                {
                    double px = x + .5, py = y + .5;
                    var u = ((bx - px) * (cy - py) - (cx - px) * (by - py)) / area;
                    var v = ((cx - px) * (ay - py) - (ax - px) * (cy - py)) / area;
                    var w = 1 - u - v;
                    // Ein wenig Spiel, damit zwischen zwei Dreiecken kein Punkt leer bleibt.
                    if (u < -1e-6 || v < -1e-6 || w < -1e-6) continue;
                    var at = (y * size + x) * 4;
                    for (var channel = 0; channel < 3; channel++)
                        pixels[at + 2 - channel] = (byte)Math.Clamp(Math.Round(u * a[2 + channel] + v * b[2 + channel] + w * c[2 + channel]), 0, 255);
                    pixels[at + 3] = 255;
                }
        }
        for (var row = 0; row < Steps; row++)
            for (var column = 0; column < Steps; column++)
            {
                Triangle(mesh[row, column], mesh[row, column + 1], mesh[row + 1, column + 1]);
                Triangle(mesh[row, column], mesh[row + 1, column + 1], mesh[row + 1, column]);
            }
        return pixels;
    }
}
