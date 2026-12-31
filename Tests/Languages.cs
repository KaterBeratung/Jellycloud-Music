using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using JellycloudMusic.Core;

// Prüfungen zur Sprache: Fehlt eine Übersetzung, steht hier welche und wo.
internal static partial class Languages
{
    // Deutscher Wortlaut, der absichtlich nicht übersetzt wird: Kennungen, gespeicherte oder vom Server erwartete
    // Werte und Namen, die erst beim Zeigen übersetzt werden.
    private static readonly HashSet<string> Kept =
    [
        // Gespeicherte Werte und Kennungen: Akzentfarben, Gruppen der Server-Einstellungen, Namen der Mixe.
        "Lavendel", "Blau", "Grün", "Rosa", "Silber",
        "Allgemein", "Audioquellen", "Downloads und Dateien", "Musikvideos", "Drosselung", "Tags und Songtexte", "Bibliothek und Apps",
        "Mix der Woche", "Meistgehört", "Dein Mixtape ", "Unbekannt",
        // Werden auch auf anderen Geräten so erkannt.
        "Unknown Artist", "Various Artists", "Top 100 ", "Hot Hits Deutschland",
        // Die Sprache nennt sich selbst.
        "Deutsch",
        // Buchstabe in der Suche und Angaben, die nur der Testbau anzeigt.
        "ß", "bleibt unverändert", "nicht gemessen"
    ];

    // Woran ein deutscher Text zu erkennen ist.
    [GeneratedRegex(@"[äöüÄÖÜß„]|\b([Dd]er|[Dd]ie|[Dd]as|[Dd]en|[Dd]em|[Uu]nd|[Oo]der|[Nn]icht|[Ii]st|[Ee]in|[Ee]ine|[Mm]it|[Vv]on|[Zz]u|[Zz]um|[Zz]ur|[Aa]uf|[Ii]m|[Ff]ür|[Bb]ei|wird|werden|[Kk]ein|[Kk]eine|[Nn]ur|[Nn]och|[Dd]ein|[Dd]eine|[Dd]u|[Bb]itte|[Dd]iese[mnrs]?|Titel|Alben|Datei|Dateien|Liste|Weiter|Suchen|[Ss]peichern|Abbrechen|[Ll]aden|Einstellungen|Wiedergabe|Anmelden|Entfernen|Abspielen|Fehler)\b")]
    private static partial Regex German();

    public static string Root([CallerFilePath] string here = "") => Path.GetDirectoryName(Path.GetDirectoryName(here))!;

    private static IEnumerable<string> Sources() => new[] { "", "Core", "Ui", "Pages" }
        .SelectMany(folder => Directory.GetFiles(Path.Combine(Root(), folder), "*.cs"))
        .Where(file => Path.GetFileName(file) is var name && !name.StartsWith("Lang", StringComparison.Ordinal)
            && name is not ("UiCheck.cs" or "CrashLog.cs" or "ChartCountries.cs"));

    // Alle Zeichenketten einer Datei mit Zeile und dem, was davor steht; Kommentare zählen nicht.
    private static IEnumerable<(string Text, int Line, string Before)> Literals(string code)
    {
        var line = 1;
        for (var i = 0; i < code.Length; i++)
        {
            var c = code[i];
            if (c == '\n') line++;
            else if (c == '/' && i + 1 < code.Length && code[i + 1] == '/') { while (i < code.Length && code[i] != '\n') i++; line++; }
            else if (c == '\'') { i += code[i + 1] == '\\' ? 3 : 2; }
            else if (c == '"')
            {
                var verbatim = i > 0 && (code[i - 1] == '@' || i > 1 && code[i - 1] == '$' && code[i - 2] == '@');
                var start = i;
                var text = new StringBuilder();
                for (i++; i < code.Length; i++)
                {
                    if (verbatim && code[i] == '"' && i + 1 < code.Length && code[i + 1] == '"') { text.Append('"'); i++; }
                    else if (code[i] == '"') break;
                    else if (!verbatim && code[i] == '\\') { i++; text.Append(code[i] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', var other => other }); }
                    else text.Append(code[i]);
                }
                var from = code.LastIndexOf('\n', start) + 1;
                yield return (text.ToString(), line, code[from..start]);
            }
        }
    }

    private static string Unescape(string text) => Regex.Replace(text, @"\\(.)", m => m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value);

    // Schlüssel, die der Code und die Oberfläche an die Übersetzung geben, mit ihrer Fundstelle.
    private static IEnumerable<(string Key, string Where)> Keys()
    {
        foreach (var file in Sources())
            foreach (var (text, line, before) in Literals(File.ReadAllText(file)))
                if (Regex.IsMatch(before, @"Lang\.(T|F|InBoth)\(\s*$"))
                    yield return (text, Path.GetFileName(file) + ":" + line);
        foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(Root(), "MainWindow.xaml")), @"\{local:Tr De='((?:[^'\\]|\\.)*)'\}"))
            yield return (Unescape(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)), "MainWindow.xaml");
        // Diese Namen werden erst beim Zeigen übersetzt und stehen deshalb nicht als Lang.T("…") im Code.
        foreach (var name in Kept.Take(12).Concat([Mixes.WeeklyName, Mixes.TopName])) yield return (name, "beim Zeigen");
        foreach (var country in ChartLists.Countries.Values) yield return (country.Name, "ChartCountries.cs");
        using var parts = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "Assets", "Licenses", "components.json")));
        foreach (var part in parts.RootElement.EnumerateArray())
            foreach (var field in new[] { "name", "note" })
                if (part.GetProperty(field).GetString() is { } text && German().IsMatch(text)) yield return (text, "components.json");
    }

    public static string[] Missing() => Keys().Where(x => !Lang.Table.ContainsKey(x.Key))
        .Select(x => x.Where + " · " + x.Key).Distinct().ToArray();

    // Deutscher Text, der an der Übersetzung vorbei in die Oberfläche geriete.
    public static string[] Unwrapped()
    {
        var found = new List<string>();
        foreach (var file in Sources())
        {
            var code = File.ReadAllText(file);
            foreach (var (text, line, before) in Literals(code))
            {
                if (!German().IsMatch(text) || Kept.Contains(text)) continue;
                // Protokolle bleiben deutsch; Lang.… ist übersetzt.
                if (before.Contains("CrashLog.") || Regex.IsMatch(before, @"Lang\.(T|F|InBoth)\(\s*$")) continue;
                found.Add(Path.GetFileName(file) + ":" + line + " · " + text);
            }
        }
        var xaml = File.ReadAllText(Path.Combine(Root(), "MainWindow.xaml"));
        foreach (Match m in Regex.Matches(xaml, @"(?<![\w.:])(?:Text|Content|Header|PlaceholderText|ToolTipService\.ToolTip|AutomationProperties\.Name|OnContent|OffContent)=""([^""{]*)"""))
            if (German().IsMatch(m.Groups[1].Value)) found.Add("MainWindow.xaml · " + m.Groups[1].Value);
        return found.Distinct().ToArray();
    }

    // Jede englische Fassung braucht dieselben Platzhalter wie das Deutsche.
    public static string[] WrongPlaceholders() => Lang.Table.Where(pair =>
        !Places(pair.Key).SetEquals(Places(pair.Value))).Select(pair => pair.Key).ToArray();

    // „1 Alben“: Steht eine Zahl vor einem Wort, das in der Einzahl anders lautet, braucht es beide Formen.
    [GeneratedRegex(@"\{\d(:N0)?\} (Alben|Folgen|Tage|Tagen|Wiedergaben|Veröffentlichungen|Dateien|Einträge|Playlists|Pfade|Versuche|Beobachtungen|Restdateien|Songs|Minuten|Fans|Titeln)\b")]
    private static partial Regex Counted();

    public static string[] WithoutSingular() => Lang.Table.Keys.Where(key => Counted().IsMatch(key)).Select(key => "„" + key + "“").ToArray();

    // Viele Texte werden an andere angehängt: Leerzeichen und Umbrüche am Rand müssen auch englisch dastehen.
    public static string[] WrongSpacing() => Lang.Table.Where(pair => pair.Value.Split('‖')
        .Any(form => Edges(form) != Edges(pair.Key))).Select(pair => "„" + pair.Key + "“").ToArray();

    private static (string, string) Edges(string text) => (text[..^text.TrimStart().Length], text[text.TrimEnd().Length..]);

    private static HashSet<string> Places(string text) => Regex.Matches(text.Replace("{{", "").Replace("}}", ""), @"\{(\d+)[^}]*\}")
        .Select(m => m.Groups[1].Value).ToHashSet();
}
