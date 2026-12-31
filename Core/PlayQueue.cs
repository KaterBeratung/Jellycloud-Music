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
    // Woraus die Liste stammt, etwa der Name der Playlist.
    public string? Source { get; set; }

    // „Endlos weiterspielen“: So viele Titel kommen auf einmal dazu, sobald weniger als AutoplayLow anstehen.
    public const int AutoplayBatch = 15, AutoplayLow = 6;
    // Was noch aus der eigenen Liste kommt, und dahinter die angehängten ähnlichen Titel.
    public Track[] UpcomingOwn => Items.Skip(Index + 1).Take(OwnEnd - Index - 1).ToArray();
    public Track[] UpcomingAuto => Items.Skip(OwnEnd).ToArray();
    // Nur die Anzahl, ohne die Listen dafür zu kopieren.
    public int OwnCount => Math.Max(0, OwnEnd - Index - 1);
    public int AutoCount => Items.Count - OwnEnd;
    private int OwnEnd
    {
        get
        {
            for (var i = Index + 1; i < Items.Count; i++)
                if (Items[i].Auto) return i;
            return Items.Count;
        }
    }

    // keepOrder: Die Reihenfolge kommt schon fertig, etwa von der Fernsteuerung oder vom letzten Start.
    public void Set(IEnumerable<Track> tracks, Track? first = null, bool keepOrder = false)
    {
        var list = tracks.Select(t => t.Suggested || t.Auto ? t with { Suggested = false, Auto = false } : t).ToList();
        Items = list;
        Source = null;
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
        if (!on) SetSmart(false);
        KeepingAutoplay(on ? Mix : Unmix);
    }

    // Die ähnlichen Titel hinten bleiben beim Mischen, wie sie sind; schon gespielte fallen weg.
    private void KeepingAutoplay(Action change)
    {
        var song = Current;
        var tail = Items.Skip(Index + 1).Where(t => t.Auto).ToArray();
        Items = Items.Where(t => !t.Auto || ReferenceEquals(t, song)).ToList();
        Index = song == null ? -1 : IndexOf(song);
        change();
        Items = [.. Items, .. tail];
    }

    public int IndexOf(Track track)
    {
        for (var i = 0; i < Items.Count; i++)
            if (ReferenceEquals(Items[i], track)) return i;
        return -1;
    }

    public void AppendAutoplay(IEnumerable<Track> tracks) =>
        Items = [.. Items, .. tracks.Select(t => t with { Auto = true, Suggested = false })];

    // Nimmt die ähnlichen Titel bis auf den laufenden heraus und gibt die noch nicht gespielten zurück.
    public Track[] DropAutoplay()
    {
        var song = Current;
        var dropped = Items.Skip(Index + 1).Where(t => t.Auto).ToArray();
        Items = Items.Where(t => !t.Auto || ReferenceEquals(t, song)).ToList();
        Index = song == null ? -1 : IndexOf(song);
        return dropped;
    }

    // Ausgangspunkte für ähnliche Titel: der laufende und bis zu drei eigene.
    public Track[] Seeds(Func<Track, bool> fits)
    {
        var own = Items.Where((t, i) => i != Index && !t.Auto && !t.Suggested && fits(t)).ToArray();
        Random.Shared.Shuffle(own);
        return Current is { } song ? [song, .. own.Take(3)] : own.Take(3).ToArray();
    }

    // Was hinten angehängt wird: reihum aus den Listen, noch nicht Gehörtes zuerst. Zufälliges aus der Mediathek nur,
    // wenn sich nichts Ähnliches findet und sonst nichts mehr käme.
    public Track[] Autoplay(IReadOnlyList<Track[]> similar, IReadOnlySet<string> rejected, PlayedSongs played, IReadOnlyList<Track> library)
    {
        var picked = played.Order(Fresh(similar, rejected)).Take(AutoplayBatch).ToArray();
        if (picked.Length > 0 || Index < Items.Count - 1) return picked;
        var queued = Items.Select(t => t.Id).ToHashSet();
        var more = library.Where(t => !queued.Contains(t.Id)).ToArray();
        if (more.Length == 0) more = library.Where(t => t.Id != Current?.Id).ToArray();
        Random.Shared.Shuffle(more);
        return more.Take(AutoplayBatch).ToArray();
    }

    // Von Hand umsortiert: Eigene Titel bleiben vor den ähnlichen, keiner rückt vor den laufenden.
    public bool Reorder(int from, int to)
    {
        if (from <= Index || from >= Items.Count) return false;
        var end = OwnEnd;
        var (low, high) = from < end ? (Index + 1, end - 1) : (end, Items.Count - 1);
        to = Math.Clamp(to, low, high);
        if (to == from) return false;
        var items = Items.ToList();
        var track = items[from];
        items.RemoveAt(from);
        items.Insert(to, track);
        Items = items;
        return true;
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
            var following = UpcomingOwn;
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
        // Nur im eigenen Teil, die ähnlichen Titel dahinter bleiben, wie sie sind.
        var (at, end) = (Index + 1, OwnEnd);
        for (var i = 0; i < count; i++, at++, end++)
        {
            at = Math.Min(at + 3, end);
            items.Insert(at, found[i] with { Suggested = true });
        }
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
        var copy = track with { Suggested = false, Auto = false };
        if (original != null)
        {
            var was = next && Current is { } song ? Position(original, song) : -1;
            original.Insert(was < 0 ? original.Count : was + 1, copy);
        }
        // „Zuletzt spielen“ heißt: hinter den eigenen, vor den ähnlichen Titeln.
        items.Insert(next ? Index + 1 : OwnEnd, copy);
        Items = items;
    }

    // Liegt ein Titel aus dem Netz inzwischen auf dem Server, tritt die Datei an seine Stelle.
    public Track Replace(Track old, Track next)
    {
        var copy = next with { Suggested = old.Suggested, Auto = old.Auto };
        var items = Items.ToList();
        if (items.FindIndex(t => ReferenceEquals(t, old)) is var at and >= 0) items[at] = copy;
        Items = items;
        if (!old.Suggested && !old.Auto && original != null && Position(original, old) is var was and >= 0) original[was] = copy;
        return copy;
    }

    // Läuft gerade der Titel dieser Zeile? owned: seine Fassung auf dem Server, falls es eine gibt. Für eine Zeile
    // aus dem Netz spielt dann die Datei, mit anderer Kennung.
    public static bool Runs(Track? running, Track row, Track? owned) =>
        running != null && (running.Id == row.Id || running.Id == owned?.Id);

    // Der laufende Titel bleibt stehen, er lässt sich nicht aus der Liste entfernen.
    public bool Remove(int index)
    {
        if (index < 0 || index >= Items.Count || index == Index) return false;
        var items = Items.ToList();
        if (!items[index].Suggested && !items[index].Auto && original != null && Position(original, items[index]) is var at and >= 0) original.RemoveAt(at);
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
        original ??= Items.Where(t => !t.Suggested && !t.Auto).ToList();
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
            var before = Items.Take(Index).LastOrDefault(t => !t.Suggested && !t.Auto);
            original.Insert(before == null ? 0 : Position(original, before) + 1, song);
        }
        // Ein laufender ähnlicher Titel kommt hinter die eigene Liste.
        else if (song is { Auto: true }) original.Add(song);
        Items = original;
        Index = song == null ? -1 : Position(original, song);
        original = null;
    }

    private static int Position(List<Track> list, Track track)
    {
        var i = list.FindIndex(t => ReferenceEquals(t, track));
        return i >= 0 ? i : list.FindIndex(t => t.Id == track.Id);
    }

    // Der Titel, auf dem Move landen würde.
    public Track? Peek(int step, bool wrap) => Target(step, wrap) is var next and >= 0 ? Items[next] : null;

    public Track? Move(int step, bool wrap)
    {
        if (Target(step, wrap) is not (var next and >= 0)) return null;
        Index = next;
        return Current;
    }

    private int Target(int step, bool wrap)
    {
        if (Items.Count == 0) return -1;
        var next = Index + step;
        if (!wrap && (next < 0 || next >= Items.Count)) return -1;
        return (next + Items.Count) % Items.Count;
    }

    public static Track[] Filter(IEnumerable<Track> source, string query)
    {
        var q = query.Trim();
        return source.Where(t => t.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
            || t.Artist.Contains(q, StringComparison.OrdinalIgnoreCase)
            || t.Album.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}
