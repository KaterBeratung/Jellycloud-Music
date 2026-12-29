using System.Text;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Hält fest, wie weit ein Start kam und woran die App gescheitert ist. Ohne das bleibt von einem Absturz nur
// ein Fenster, das verschwindet. Adressen, Schlüssel und Benutzernamen kommen nicht hinein.
public static class CrashLog
{
    private const int Limit = 64 * 1024;
    private static readonly object Gate = new();
    private static readonly List<string> Secrets = new();
    private static string? file;

    public static void Open(string path) => file = path;

    // Was die App als privat kennt, etwa Serveradresse und Konto, wird auch mitten in Fehlertexten ersetzt.
    public static void Hide(params string?[] values)
    {
        lock (Gate)
            foreach (var value in values)
            {
                if (value is not { Length: > 2 }) continue;
                Secrets.Add(value.TrimEnd('/'));
                if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Host.Length > 2) Secrets.Add(uri.Host);
            }
    }

    public static void Note(string text) => Append(text);

    public static void Error(string where, Exception? error, string? detail = null)
    {
        var text = new StringBuilder("FEHLER · ").Append(where);
        if (detail is { Length: > 0 } && detail != error?.Message) text.Append("\n  ").Append(Clean(detail));
        for (var depth = 0; error != null && depth < 4; error = error.InnerException, depth++)
        {
            text.Append($"\n  {error.GetType().FullName} (0x{error.HResult:X8}): {Clean(error.Message)}");
            // Der Aufrufweg nennt nur Programmstellen; er bleibt vollständig lesbar.
            if (error.StackTrace is { } stack) text.Append('\n').Append(Personal(stack));
        }
        Append(text.ToString());
    }

    public static string Clean(string text)
    {
        lock (Gate)
            foreach (var secret in Secrets.OrderByDescending(s => s.Length))
                text = text.Replace(secret, "<privat>", StringComparison.OrdinalIgnoreCase);
        text = Regex.Replace(text, @"\b(?:https?|wss?|ftp)://[^\s'""<>)]+", "<Adresse>", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"(?<!Version=)\b\d{1,3}(?:\.\d{1,3}){3}(?::\d+)?\b", "<Adresse>");
        text = Regex.Replace(text, @"\b[a-z0-9-]+(?:\.[a-z0-9-]+)+:\d{2,5}\b", "<Adresse>", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\b(bearer\s+|(?:token|sig|apikey|api_key|key|password|secret|code)=)[^\s&'""]+",
            "$1<geheim>", RegexOptions.IgnoreCase);
        // Lange Zeichenfolgen mit Ziffern sind Schlüssel oder Kennungen, keine Wörter.
        text = Regex.Replace(text, @"\b(?=[A-Za-z_-]*\d)[A-Za-z0-9_-]{32,}\b", "<geheim>");
        return Personal(text);
    }

    private static string Personal(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 3) text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return Environment.UserName is { Length: > 2 } user
            ? Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(user)}(?![\p{{L}}\p{{N}}])", "<Benutzer>", RegexOptions.IgnoreCase)
            : text;
    }

    // Das Protokoll darf selbst nie der Grund sein, dass etwas scheitert.
    private static void Append(string text)
    {
        if (file is not { } path) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // Zu lang geworden: die ältere Hälfte fällt weg.
                if (new FileInfo(path) is { Exists: true, Length: > Limit })
                {
                    var old = File.ReadAllText(path);
                    File.WriteAllText(path, old[(old.IndexOf('\n', old.Length - Limit / 2) + 1)..]);
                }
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{Environment.ProcessId}] {text}\n");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }
}
