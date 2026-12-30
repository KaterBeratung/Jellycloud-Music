using System.Text.Json;

namespace JellycloudMusic.Core;

public enum DownloadTab { Running, Done, Problems }

// Die Warteschlange des Servers und das Gescheiterte, so wie die Seite „Downloads“ sie unterteilt.
public sealed record DownloadList(JsonElement[] Loading, JsonElement[] Waiting, JsonElement[] Done, JsonElement[] Failed, JsonElement[] Missing)
{
    public int Running => Loading.Length + Waiting.Length;

    // Die ausgeschlossenen Titel zählen nicht mit: Sie fehlen mit Absicht.
    public int Problems(int incomplete) => Failed.Length + Missing.Length + incomplete;

    // missing sind die Titel aus api/queue/missing. Was fehlgeschlagen dasteht, gerade lädt oder wartet, fällt dort weg.
    public static DownloadList Of(JsonElement[] queue, JsonElement[] missing)
    {
        JsonElement[] Having(string status) => queue.Where(job => job.Str("status") == status).ToArray();
        static JsonElement[] InTurn(IEnumerable<JsonElement> jobs) => jobs.OrderBy(job => job.Num("position")).ToArray();
        var failed = Having("error");
        var known = queue.Where(job => job.Str("status") != "done").Select(job => new CatalogEntry(job.Obj("song"))).Select(song => Key(song.Name, song.By))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(InTurn(Having("downloading")),
            InTurn(queue.Where(job => job.Str("status") is not ("downloading" or "done" or "error"))),
            // Der Server nennt keine Zeit, führt die Aufträge aber in der Reihenfolge, in der sie dazukamen.
            Having("done").AsEnumerable().Reverse().ToArray(),
            failed,
            missing.Where(row => !known.Contains(Key(row.Str("name"), ArtistsOf(row)))).ToArray());
    }

    // api/queue/missing nennt die Künstler in einem Text, sonst sind sie eine Liste.
    public static string ArtistsOf(JsonElement row) => row.Str("artists") is { Length: > 0 } text ? text : string.Join(", ", row.Strings("artists"));

    private static string Key(string title, string artists) => title.Trim() + "\n" + artists.Trim();

    // Welcher Reiter beim Öffnen vorn ist.
    public DownloadTab Start(int problems) => Running > 0 ? DownloadTab.Running
        : Done.Length == 0 && problems > 0 ? DownloadTab.Problems : DownloadTab.Done;
}
