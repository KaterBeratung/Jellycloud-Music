using System.Text;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Die Versionshinweise eines Updates sind Markdown. Hier wird daraus, was die App darstellen kann: Absätze,
// Überschriften und Listen mit fettem und kursivem Text, Code und Links. Was nicht dazugehört, bleibt Text.
public static partial class ReleaseNotes
{
    public enum Kind { Text, Heading, Item }
    public sealed record Span(string Text, bool Bold = false, bool Italic = false, bool Code = false, Uri? Link = null);
    // Mark: Punkt oder Nummer eines Listeneintrags. Level: Stufe der Überschrift oder Einrückung in der Liste.
    public sealed record Block(Kind Kind, IReadOnlyList<Span> Spans, string Mark = "", int Level = 0);

    public static IReadOnlyList<Block> Parse(string markdown)
    {
        var blocks = new List<Block>();
        var text = new StringBuilder();
        var (kind, mark, level, open) = (Kind.Text, "", 0, false);
        List<string>? code = null;

        void Close()
        {
            if (open) blocks.Add(new(kind, Inline(text.ToString()), mark, level));
            text.Clear();
            open = false;
        }
        void Start(Kind what, string content, string sign = "", int depth = 0)
        {
            Close();
            (kind, mark, level, open) = (what, sign, depth, true);
            text.Append(content);
        }
        void EndCode()
        {
            if (code is { Count: > 0 }) blocks.Add(new(Kind.Text, [new(string.Join('\n', code), Code: true)]));
            code = null;
        }

        foreach (var raw in Comment().Replace(markdown, "").ReplaceLineEndings("\n").Split('\n'))
        {
            if (raw.TrimStart().StartsWith("```"))
            {
                Close();
                if (code == null) code = []; else EndCode();
                continue;
            }
            if (code != null) { code.Add(raw); continue; }
            var line = Quote().Replace(raw.TrimEnd(), "");
            if (line.Length == 0 || Rule().IsMatch(line)) { Close(); continue; }
            if (Heading().Match(line) is { Success: true } head)
            {
                Start(Kind.Heading, head.Groups[2].Value, depth: head.Groups[1].Length);
                Close();
            }
            else if (Item().Match(line) is { Success: true } item)
            {
                var sign = item.Groups[2].Value;
                Start(Kind.Item, item.Groups[3].Value, char.IsDigit(sign[0]) ? sign[..^1] + "." : "•", item.Groups[1].Length / 2);
            }
            // Eingerückt gehört die Zeile noch zum Listeneintrag; in einem Absatz bleibt der Umbruch stehen.
            else if (open && kind == Kind.Item && char.IsWhiteSpace(line[0])) text.Append(' ').Append(line.TrimStart());
            else if (open && kind == Kind.Text) text.Append('\n').Append(line.TrimStart());
            else Start(Kind.Text, line.TrimStart());
        }
        Close();
        EndCode();
        return blocks;
    }

    private static List<Span> Inline(string text)
    {
        var spans = new List<Span>();
        Read(text, new Span(""), spans);
        return spans;
    }

    private static void Add(List<Span> into, Span span)
    {
        if (span.Text.Length == 0) return;
        if (into.Count > 0 && into[^1] with { Text = "" } == span with { Text = "" }) into[^1] = span with { Text = into[^1].Text + span.Text };
        else into.Add(span);
    }

    private static void Read(string s, Span style, List<Span> into)
    {
        var plain = new StringBuilder();
        void Flush()
        {
            Add(into, style with { Text = plain.ToString() });
            plain.Clear();
        }
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length && (char.IsPunctuation(s[i + 1]) || char.IsSymbol(s[i + 1]))) { plain.Append(s[++i]); continue; }
            if (c == '`')
            {
                var ticks = Run(s, i);
                var end = CodeEnd(s, i + ticks, ticks);
                if (end < 0) plain.Append('`', ticks);
                else
                {
                    Flush();
                    Add(into, style with { Text = s[(i + ticks)..end], Code = true });
                }
                i = (end < 0 ? i : end) + ticks - 1;
                continue;
            }
            if (c is '[' or '!' && LinkMark().Match(s, i) is { Success: true } link)
            {
                // Bilder zeigt die App nicht, nur ihre Beschreibung. Andere Adressen als Web und Post bleiben Text.
                Flush();
                Read(link.Groups[1].Value, c == '!' ? style : style with { Link = Web(link.Groups[2].Value) }, into);
                i += link.Length - 1;
                continue;
            }
            if (c is '<' or 'h' && style.Link == null && (i == 0 || !char.IsLetterOrDigit(s[i - 1])) && Address().Match(s, i) is { Success: true } found)
            {
                var angled = c == '<';
                var address = angled ? found.Groups[1].Value : found.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '"', '“', '”', '\'');
                if (address.Length > 0 && Web(address) is { } uri)
                {
                    Flush();
                    Add(into, style with { Text = address, Link = uri });
                    i += (angled ? found.Length : address.Length) - 1;
                    continue;
                }
            }
            if (c is '*' or '_')
            {
                var run = Run(s, i);
                var size = Math.Min(run, 2);
                // Unterstriche mitten im Wort, etwa in Dateinamen, sind keine Auszeichnung.
                var opens = i + size < s.Length && !char.IsWhiteSpace(s[i + size]) && (c == '*' || i == 0 || !char.IsLetterOrDigit(s[i - 1]));
                var end = opens ? Closing(s, i + size, c, size) : -1;
                if (end < 0) { plain.Append(c, run); i += run - 1; continue; }
                Flush();
                Read(s[(i + size)..end], size == 2 ? style with { Bold = true } : style with { Italic = true }, into);
                i = end + size - 1;
                continue;
            }
            plain.Append(c);
        }
        Flush();
    }

    private static int Run(string s, int at)
    {
        var end = at;
        while (end < s.Length && s[end] == s[at]) end++;
        return end - at;
    }

    private static int CodeEnd(string s, int from, int ticks)
    {
        for (var i = from; i < s.Length; i++)
        {
            if (s[i] != '`') continue;
            var run = Run(s, i);
            if (run == ticks) return i;
            i += run - 1;
        }
        return -1;
    }

    private static int Closing(string s, int from, char mark, int size)
    {
        for (var i = from; i < s.Length; i++)
        {
            if (s[i] == '\\') { i++; continue; }
            if (s[i] == '`')
            {
                var ticks = Run(s, i);
                var end = CodeEnd(s, i + ticks, ticks);
                i = (end < 0 ? i : end) + ticks - 1;
                continue;
            }
            if (s[i] != mark) continue;
            var run = Run(s, i);
            var fits = size == 2 ? run >= 2 : run == 1;
            if (fits && i > from && !char.IsWhiteSpace(s[i - 1]) && (mark == '*' || i + run >= s.Length || !char.IsLetterOrDigit(s[i + run])))
                return i + run - size;
            i += run - 1;
        }
        return -1;
    }

    private static Uri? Web(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto" ? uri : null;

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)] private static partial Regex Comment();
    [GeneratedRegex(@"^\s{0,3}>\s?")] private static partial Regex Quote();
    [GeneratedRegex(@"^\s{0,3}([-*_])(\s*\1){2,}$")] private static partial Regex Rule();
    [GeneratedRegex(@"^\s{0,3}(#{1,6})\s+(.*?)(?:\s+#+)?$")] private static partial Regex Heading();
    [GeneratedRegex(@"^(\s*)([-*+]|\d{1,3}[.)])\s+(.*)$")] private static partial Regex Item();
    [GeneratedRegex(@"\G!?\[((?:[^\[\]]|\[[^\[\]]*\])*)\]\(\s*<?((?:[^\s()<>]|\([^\s()<>]*\))*)>?(?:\s+""[^""]*"")?\s*\)")] private static partial Regex LinkMark();
    [GeneratedRegex(@"\G(?:<((?:https?|mailto):[^\s<>]+)>|https?://[^\s<>]+)")] private static partial Regex Address();
}
