namespace JellycloudMusic.Core;

public sealed class PlayQueue
{
    // Die ungemischte Reihenfolge, solange gemischt ist.
    private List<Track>? original;
    public IReadOnlyList<Track> Items { get; private set; } = [];
    public int Index { get; private set; } = -1;
    public Track? Current => Index < 0 ? null : Items[Index];
    // Zufallswiedergabe ist eingeschaltet und gilt auch für neu gestartete Listen.
    public bool Shuffle { get; private set; }

    // keepOrder: Die Reihenfolge kommt schon fertig, etwa von der Fernsteuerung oder vom letzten Start.
    public void Set(IEnumerable<Track> tracks, Track? first = null, bool keepOrder = false)
    {
        var list = tracks.ToList();
        Items = list;
        Index = first == null ? -1 : list.FindIndex(t => ReferenceEquals(t, first));
        if (Index < 0 && first != null) Index = list.FindIndex(t => t.Id == first.Id);
        original = null;
        if (Shuffle && !keepOrder) Mix();
    }

    // Umschalten mischt die laufende Liste oder stellt ihre Reihenfolge wieder her.
    public void SetShuffle(bool on)
    {
        if (on == Shuffle) return;
        Shuffle = on;
        if (on) Mix();
        else Unmix();
    }

    public void Insert(Track track, bool next)
    {
        var items = Items.ToList();
        var copy = track with {};
        if (original != null)
        {
            var at = next && Current is { } song ? Position(original, song) + 1 : original.Count;
            original.Insert(at, copy);
        }
        items.Insert(next ? Index + 1 : items.Count, copy);
        Items = items;
    }

    // Liegt ein Titel aus dem Netz inzwischen auf dem Server, tritt die Datei an seine Stelle.
    public Track Replace(Track old, Track next)
    {
        var copy = next with {};
        var items = Items.ToList();
        if (items.FindIndex(t => ReferenceEquals(t, old)) is var at and >= 0) items[at] = copy;
        Items = items;
        if (original != null && Position(original, old) is var was and >= 0) original[was] = copy;
        return copy;
    }

    // Der laufende Titel bleibt stehen, er lässt sich nicht aus der Liste entfernen.
    public bool Remove(int index)
    {
        if (index < 0 || index >= Items.Count || index == Index) return false;
        var items = Items.ToList();
        if (original != null && Position(original, items[index]) is var at and >= 0) original.RemoveAt(at);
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

    // Der laufende Titel kommt an den Anfang, der Rest wird gemischt.
    public void Mix()
    {
        original ??= Items.ToList();
        var rest = Items.Where((_,i) => i != Index).ToArray();
        Random.Shared.Shuffle(rest);
        Items = Current is { } song ? [song, ..rest] : rest;
        if (Index >= 0) Index = 0;
    }

    private void Unmix()
    {
        if (original == null) return;
        var song = Current;
        Items = original;
        Index = song == null ? -1 : Position(original, song);
        original = null;
    }

    private static int Position(List<Track> list, Track track)
    {
        var i = list.FindIndex(t => ReferenceEquals(t, track));
        return i >= 0 ? i : list.FindIndex(t => t.Id == track.Id);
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
