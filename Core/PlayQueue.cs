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
    // Smarte Wiedergabe: gemischt, dazwischen passende Vorschläge. Sie gehören nicht zur eigentlichen Liste.
    public bool Smart { get; private set; }
    // Zählt jede neue Liste.
    public int Version { get; private set; }

    // keepOrder: Die Reihenfolge kommt schon fertig, etwa von der Fernsteuerung oder vom letzten Start.
    public void Set(IEnumerable<Track> tracks, Track? first = null, bool keepOrder = false)
    {
        var list = tracks.Select(t => t.Suggested ? t with { Suggested = false } : t).ToList();
        Items = list;
        Version++;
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
        if (on) { Mix(); return; }
        SetSmart(false);
        Unmix();
    }

    // Ausschalten nimmt die Vorschläge heraus, nur ein gerade laufender bleibt.
    public void SetSmart(bool on)
    {
        if (on) SetShuffle(true);
        Smart = on;
        if (on || !Items.Any(t => t.Suggested)) return;
        var song = Current;
        Items = Items.Where((t, i) => !t.Suggested || i == Index).ToList();
        if (song != null) Index = Items.ToList().FindIndex(t => ReferenceEquals(t, song));
    }

    // So viele Vorschläge fehlen: keiner, solange noch einer folgt, sonst je drei folgende Titel einer.
    public int Wanted
    {
        get
        {
            if (!Smart || Current == null) return 0;
            var following = Items.Skip(Index + 1).ToArray();
            if (following.Length == 0 || following.Any(t => t.Suggested)) return 0;
            return Math.Clamp(following.Length / 3, 1, 10);
        }
    }

    // Nach je drei folgenden Titeln kommt ein Vorschlag; folgen weniger, steht er dahinter.
    public Track[] Suggest(IReadOnlyList<Track> found)
    {
        var count = Math.Min(Wanted, found.Count);
        if (count == 0) return [];
        var items = Items.ToList();
        for (var i = 0; i < count; i++)
            items.Insert(Math.Min(Index + 1 + (i + 1) * 3 + i, items.Count), found[i] with { Suggested = true });
        Items = items;
        return found.Take(count).ToArray();
    }

    // Aus jeder Quelle reihum einer, ohne was schon in der Liste steht oder gerade entfernt wurde.
    public Track[] Fresh(IReadOnlyList<Track[]> sources, IReadOnlySet<string> rejected)
    {
        var seen = Items.Select(SongKey).ToHashSet();
        seen.UnionWith(rejected);
        return Enumerable.Range(0, sources.Count == 0 ? 0 : sources.Max(s => s.Length))
            .SelectMany(i => sources.Where(s => i < s.Length).Select(s => s[i]))
            .Where(t => seen.Add(SongKey(t))).ToArray();
    }

    // Derselbe Titel desselben Hauptkünstlers zählt nur einmal, egal aus welcher Quelle, auch mit „feat.“ oder als Remaster.
    public static string SongKey(Track track) => Mixes.Key(track.Title, track.Artist);

    public void Insert(Track track, bool next)
    {
        var items = Items.ToList();
        // Wer einen Vorschlag selbst einreiht, hat ihn gewählt.
        var copy = track with { Suggested = false };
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
        var copy = next with { Suggested = old.Suggested };
        var items = Items.ToList();
        if (items.FindIndex(t => ReferenceEquals(t, old)) is var at and >= 0) items[at] = copy;
        Items = items;
        if (!old.Suggested && original != null && Position(original, old) is var was and >= 0) original[was] = copy;
        return copy;
    }

    // Der laufende Titel bleibt stehen, er lässt sich nicht aus der Liste entfernen.
    public bool Remove(int index)
    {
        if (index < 0 || index >= Items.Count || index == Index) return false;
        var items = Items.ToList();
        if (!items[index].Suggested && original != null && Position(original, items[index]) is var at and >= 0) original.RemoveAt(at);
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
        original ??= Items.Where(t => !t.Suggested).ToList();
        var rest = Items.Where((_,i) => i != Index).ToArray();
        Random.Shared.Shuffle(rest);
        Items = Current is { } song ? [song, ..rest] : rest;
        if (Index >= 0) Index = 0;
    }

    private void Unmix()
    {
        if (original == null) return;
        var song = Current;
        // Ein laufender Vorschlag steht nicht in der eigentlichen Liste: Er bleibt hinter dem Titel, nach dem er kam.
        if (song is { Suggested: true })
        {
            var before = Items.Take(Index).LastOrDefault(t => !t.Suggested);
            original.Insert(before == null ? 0 : Position(original, before) + 1, song);
        }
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
