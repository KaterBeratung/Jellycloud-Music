using System.Globalization;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Die Sprache der Oberfläche. Der deutsche Wortlaut steht im Code und ist zugleich der Schlüssel; die englischen
// Fassungen stehen in Lang.En.cs. Nutzerdaten (Titel, Playlists, Genres) gehen nie durch diese Übersetzung.
public static partial class Lang
{
    // Was in den Einstellungen gewählt ist: "auto", "de" oder "en".
    public const string Auto = "auto", German = "de", EnglishCode = "en";
    // Trennt in einer englischen Fassung die Einzahl von der Mehrzahl; es zählt die erste Zahl unter den Werten.
    private const char Plural = '‖';

    public static bool English { get; private set; }
    // Die Anzeigesprache von Windows, wie sie beim Start war; danach stehen die Threads auf der gewählten.
    public static CultureInfo Windows { get; private set; } = CultureInfo.CurrentUICulture;
    // Zahlen und Daten richten sich nach der gewählten Sprache.
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("de-DE");

    public static bool InEnglish(string? choice, CultureInfo system) =>
        choice == EnglishCode || choice != German && system.TwoLetterISOLanguageName != German;

    // Gehört vor alles andere: Texte, die einmal gebildet sind, bleiben bis zum nächsten Start.
    public static void Use(string? choice, CultureInfo system)
    {
        Windows = system;
        English = InEnglish(choice, system);
        var language = English ? EnglishCode : German;
        // Passt Windows zur Sprache, gelten seine Gewohnheiten (etwa de-CH oder en-GB).
        Culture = system.TwoLetterISOLanguageName == language ? system : CultureInfo.GetCultureInfo(English ? "en-US" : "de-DE");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = Culture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Culture;
    }

    public static string T(string german) => English && En.TryGetValue(german, out var english) ? english : german;

    // „Titel“ als Bezeichnung eines Felds; für die Anzahl steht dasselbe deutsche Wort, auf Englisch aber „Songs“.
    public static string TitleField => English ? "Title" : "Titel";

    public static string F(string german, params object?[] values)
    {
        var text = T(german);
        var split = text.IndexOf(Plural);
        if (split >= 0)
            text = values.FirstOrDefault(v => v is int or long) is { } count && One(count) ? text[..split] : text[(split + 1)..];
        // Stehen mehrere Zahlen in einem Satz, wählt „{1?album:albums}“ die Form nach dem genannten Wert.
        text = Forms().Replace(text, m => m.Groups[One(values[int.Parse(m.Groups[1].Value)]) ? 2 : 3].Value);
        return string.Format(Culture, text, values);
    }

    private static bool One(object? value) => value is int or long && Convert.ToInt64(value) == 1;

    [GeneratedRegex(@"\{(\d+)\?([^:{}]*):([^{}]*)\}")]
    private static partial Regex Forms();

    // Die englische Fassung unabhängig von der Wahl, etwa um Namen wiederzuerkennen, die in einer anderen Sprache
    // gespeichert wurden.
    public static string InBoth(string german) => En.GetValueOrDefault(german, german);

    public static IReadOnlyDictionary<string, string> Table => En;
}
