namespace JellycloudMusic.Core;

// Die Voreinstellungen des Equalizers, Kennungen und Werte wie in der iOS-App. Gerechnet wird in Native\Equalizer.h.
public static class Equalizer
{
    public const string Off = "off", Own = "custom";
    // Ein Regler geht von -Limit bis +Limit in diesen Schritten.
    public const double Limit = 12, Step = 0.5;
    // Die Mitten der Bänder in Hz.
    public static readonly int[] Bands = [32, 64, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    // In der Reihenfolge, in der sie zur Wahl stehen. „Eigene“ hat keine festen Werte.
    private static readonly (string Id, double[] Gains)[] Presets =
    [
        (Off, new double[10]),
        (Own, new double[10]),
        ("acoustic", [5, 4, 3, 1, 2, 2, 3, 3.5, 3, 2]),
        ("bassBoost", [6, 5, 4, 2.5, 1, 0, 0, 0, 0, 0]),
        ("bassReduce", [-6, -5, -4, -2.5, -1, 0, 0, 0, 0, 0]),
        ("trebleBoost", [0, 0, 0, 0, 0, 1, 2.5, 4, 5, 6]),
        ("trebleReduce", [0, 0, 0, 0, 0, -1, -2.5, -4, -5, -6]),
        ("classical", [4, 3, 2.5, 2, -1, -1, 0, 2, 3, 3.5]),
        ("dance", [4, 6, 5, 0, 2, 3.5, 5, 4.5, 3.5, 0]),
        ("deep", [5, 3.5, 1.5, 1, 3, 2.5, 1.5, -2, -3.5, -4.5]),
        ("electronic", [4, 4, 1, 0, -2, 2, 1, 1.5, 4, 5]),
        ("hiphop", [5, 4, 1.5, 3, -1, -1, 1.5, -0.5, 2, 3]),
        ("jazz", [4, 3, 1.5, 2, -1.5, -1.5, 0, 1.5, 3, 4]),
        ("latin", [4.5, 3, 0, 0, -1.5, -1.5, -1.5, 0, 3, 4.5]),
        ("loudness", [6, 4, 0, 0, -2, 0, -1, -4, 5, 1]),
        ("lounge", [-3, -1.5, -0.5, 1.5, 4, 2.5, 0, -1.5, 2, 1]),
        ("piano", [3, 2, 0, 2.5, 3, 1.5, 3.5, 4.5, 3, 3.5]),
        ("pop", [-1.5, -1, 0, 2, 4, 4, 2, 0, -1, -1.5]),
        ("rnb", [3, 7, 5.5, 1.5, -2, -1.5, 2, 2.5, 3, 3.5]),
        ("rock", [5, 4, 3, 1.5, -0.5, -1, 0.5, 2.5, 3.5, 4.5]),
        ("smallSpeakers", [5.5, 4, 3.5, 2.5, 1.5, 0, -1.5, -2.5, -3.5, -4]),
        ("spokenWord", [-3.5, -0.5, 0, 0.5, 3.5, 4.5, 5, 4, 2.5, 0]),
        ("vocalBoost", [-1.5, -3, -3, 1.5, 3.5, 3.5, 3, 1.5, 0, -1.5])
    ];

    public static string Name(string id) => id switch
    {
        Off => Lang.T("Aus"),
        Own => Lang.T("Eigene"),
        "acoustic" => Lang.T("Akustik"),
        "bassBoost" => Lang.T("Bass-Verstärkung"),
        "bassReduce" => Lang.T("Bass-Reduzierung"),
        "trebleBoost" => Lang.T("Höhen-Verstärkung"),
        "trebleReduce" => Lang.T("Höhen-Reduzierung"),
        "classical" => Lang.T("Klassik"),
        "dance" => "Dance",
        "deep" => "Deep",
        "electronic" => "Electronic",
        "hiphop" => "Hip-Hop",
        "jazz" => "Jazz",
        "latin" => "Latin",
        "loudness" => "Loudness",
        "lounge" => "Lounge",
        "piano" => "Piano",
        "pop" => "Pop",
        "rnb" => "R&B",
        "rock" => "Rock",
        "smallSpeakers" => Lang.T("Kleine Lautsprecher"),
        // „Sprache“ ist schon die Wahl der App-Sprache und heißt dort auf Englisch anders.
        "spokenWord" => Lang.English ? "Spoken Word" : "Sprache",
        "vocalBoost" => Lang.T("Stimmen-Verstärkung"),
        _ => id
    };

    // Was zur Wahl steht: „Eigene“ erst, wenn es eigene Werte gibt.
    public static string[] Choices(double[]? own) => Presets.Select(p => p.Id).Where(id => id != Own || own != null).ToArray();

    public static bool Known(string? id) => Presets.Any(p => p.Id == id);

    // Auf die Rasterschritte der Regler.
    public static double Snap(double decibels) =>
        double.IsFinite(decibels) ? Math.Clamp(Math.Round(decibels / Step, MidpointRounding.AwayFromZero) * Step, -Limit, Limit) : 0;

    // Gespeicherte eigene Werte; null, wenn sie nicht zu gebrauchen sind.
    public static double[]? Clean(double[]? own) => own?.Length == Bands.Length ? own.Select(Snap).ToArray() : null;

    // Die Werte zur Wahl, immer als eigene Kopie.
    public static double[] Gains(string id, double[]? own) => id == Own && own != null ? own.ToArray()
        : (Presets.FirstOrDefault(p => p.Id == id).Gains ?? Presets[0].Gains).ToArray();
}
