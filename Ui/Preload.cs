using JellycloudMusic.Core;

namespace JellycloudMusic;

// Vorausholen: Was wohl als Nächstes angeklickt wird, holt der Server schon vorher.
public sealed partial class MainWindow
{
    private Prefetch? prefetch;

    private Prefetch Ahead => prefetch ??= new(async (entry, ct) =>
    {
        if (server is not { } api) return;
        await api.PrepareStream(await api.ResolveVideo(entry, ct), entry.Duration, ct);
    }, entry => server is not { LibraryOnly: false } || Known(entry) != null || InCache(entry));

    private bool InCache(CatalogEntry entry) => CacheId(entry.ToTrack()) is { } id && audioCache.Has(id.Account, id.Key, id.Version);

    // Die ersten Treffer einer Suche oder einer geöffneten Liste.
    private void WishAhead(IEnumerable<CatalogEntry> rows, int count = 5) => Ahead.Want(rows.Take(count));

    // Die beiden nächsten der Wiedergabe.
    private void WishNext()
    {
        if (media == null || mirror != null) return;
        Ahead.Want(queue.Items.Skip(queue.Index + 1).Take(2).Select(t => t.Stream).OfType<CatalogEntry>());
    }
}
