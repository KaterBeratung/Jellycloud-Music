namespace JellycloudMusic.Core;

public sealed class PlayQueue
{
    public IReadOnlyList<Track> Items { get; private set; } = [];
    public int Index { get; private set; } = -1;
    public Track? Current => Index < 0 ? null : Items[Index];
    public void Set(IEnumerable<Track> tracks, Track? first = null)
    {
        var list = tracks.ToList();
        Items = list;
        Index = first == null ? -1 : list.FindIndex(t => ReferenceEquals(t, first));
        if (Index < 0 && first != null) Index = list.FindIndex(t => t.Id == first.Id);
    }

    public void Insert(Track track, bool next)
    {
        var items = Items.ToList();
        items.Insert(next ? Index + 1 : items.Count, track with {});
        Items = items;
    }

    // Der laufende Titel bleibt stehen, er lässt sich nicht aus der Liste entfernen.
    public bool Remove(int index)
    {
        if (index < 0 || index >= Items.Count || index == Index) return false;
        var items = Items.ToList();
        items.RemoveAt(index);
        Items = items;
        if (index < Index) Index--;
        return true;
    }

    public Track Pick(int index)
    {
        Index = index;
        return Items[Index];
    }

    public void Mix()
    {
        var rest = Items.Where((_,i) => i != Index).ToArray();
        Random.Shared.Shuffle(rest);
        Items = Current is { } song ? [song, ..rest] : rest;
        if (Index >= 0) Index = 0;
    }

    public Track? Move(int step, bool wrap)
    {
        if (Items.Count == 0) return null;
        var next = Index + step;
        if (!wrap && (next < 0 || next >= Items.Count)) return null;
        Index = (next + Items.Count) % Items.Count;
        return Current;
    }

    public static Track[] Filter(IEnumerable<Track> source, string query)
    {
        var q = query.Trim();
        return source.Where(t => t.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
            || t.Artist.Contains(q, StringComparison.OrdinalIgnoreCase)
            || t.Album.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}
