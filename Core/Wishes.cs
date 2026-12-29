using System.Text.Json;

namespace JellycloudMusic.Core;

// Ein Titel, der beim Herunterladen schon als Favorit vorgemerkt ist: die Zeile, wie der Server sie kennt.
public sealed record Wish(JsonElement Row, DateTime Since)
{
    public CatalogEntry Entry() => new(Row);
}

// Die Vormerkungen eines Kontos. Sie gelten sieben Tage; danach kommt der Titel wohl nicht mehr.
public sealed record WishBook(string ServerId, string User, Wish[] Wishes)
{
    public static readonly TimeSpan Life = TimeSpan.FromDays(7);

    // Woran derselbe Titel wiedererkannt wird, in der Warteschlange des Servers wie hier.
    public static string KeyOf(CatalogEntry entry) => entry.Data.Str("song_id", entry.Data.Str("url")) is { Length: > 0 } id
        ? id : entry.Name + "\n" + entry.By + "\n" + entry.Album;

    public bool Has(string key, DateTime now) => Wishes.Any(w => Alive(w, now) && KeyOf(w.Entry()) == key);

    public CatalogEntry[] Open(DateTime now) => Wishes.Where(w => Alive(w, now)).Select(w => w.Entry()).ToArray();

    public WishBook With(CatalogEntry entry, DateTime now)
    {
        var rest = Without(KeyOf(entry), now);
        return rest with { Wishes = [.. rest.Wishes, new Wish(entry.Data, now)] };
    }

    public WishBook Without(string key, DateTime now) =>
        this with { Wishes = Wishes.Where(w => Alive(w, now) && KeyOf(w.Entry()) != key).ToArray() };

    private static bool Alive(Wish wish, DateTime now) => now - wish.Since < Life;
}

// Neben dem gemerkten Stand der Mediathek, damit eine Vormerkung den Neustart übersteht.
public static class WishStore
{
    public static WishBook Load(string file, string serverId, string user, DateTime now)
    {
        var empty = new WishBook(serverId, user, []);
        try
        {
            if (!File.Exists(file)) return empty;
            var book = JsonSerializer.Deserialize<WishBook>(File.ReadAllBytes(file));
            if (book is not { Wishes: not null } || book.ServerId != serverId || book.User != user
                || !book.Wishes.All(w => w is { Row.ValueKind: JsonValueKind.Object })) return empty;
            var alive = book with { Wishes = book.Wishes.Where(w => now - w.Since < WishBook.Life).ToArray() };
            if (alive.Wishes.Length < book.Wishes.Length) Save(file, alive);
            return alive;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return empty; }
    }

    public static void Save(string file, WishBook book)
    {
        try
        {
            if (book.Wishes.Length == 0) { File.Delete(file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(book));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Clear(string file) => LibraryCache.Clear(file);
}
