using System.Net.Http.Json;
using System.Text.Json;

namespace JellycloudMusic.Core;

public enum DeviceKind { Computer, Phone, Tablet, Browser, Other }

// Ein Titel, wie ihn die Geräte einander melden. Gestreamte heißen "stream-" + Video-ID, Adresse oder Kennung der Zeile;
// sie liegen nicht in der Mediathek und bringen deshalb alles mit, was zum Abspielen nötig ist.
public sealed record RemoteSong(string Id, string Title, string Artist = "", string Album = "", double Duration = 0, string? Cover = null)
{
    public const string Streamed = "stream-";

    public static RemoteSong From(JsonElement track) => new(track.Str("track_id"), track.Str("title"), track.Str("artist"),
        track.Str("album"), track.Num("duration"),
        track.Str("cover") is var cover && cover.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? cover : null);

    // Ein Titel dieser App, wie sie ihn meldet.
    public static RemoteSong Of(Track track) => new(track.Id, track.Title, track.Artist, track.Album, track.Duration,
        track.CoverUrl is { } cover && cover.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? cover : null);

    // Nur zum Anzeigen, etwa im großen Player: auch für Titel, die sich hier nicht abspielen lassen.
    public Track Display() => new(Id, Title.Length > 0 ? Title : Lang.T("Unbekannter Titel"), Artist, Album, Duration) { CoverUrl = Cover };

    // So geht er an den Server.
    public Dictionary<string, object> Item()
    {
        var song = new Dictionary<string, object>
        {
            ["track_id"] = Id, ["title"] = Title, ["artist"] = Artist, ["album"] = Album, ["duration"] = Math.Round(Duration)
        };
        if (Cover != null) song["cover"] = Cover;
        return song;
    }

    // Derselbe Titel, auch wenn das andere Gerät ihn unter eigener Kennung führt, etwa aus der Mediathek.
    public bool SameSong(RemoteSong other) => Id == other.Id || Title.Equals(other.Title, StringComparison.OrdinalIgnoreCase);

    // Ein gestreamter Titel als Katalogtreffer; null, wenn es keiner ist. Ohne Video-ID sucht die Wiedergabe ihn im Katalog.
    public CatalogEntry? Entry()
    {
        if (!Id.StartsWith(Streamed, StringComparison.Ordinal) || Title.Length == 0) return null;
        var data = new Dictionary<string, object>
        {
            ["name"] = Title, ["artists"] = Artist.Split(", ", StringSplitOptions.RemoveEmptyEntries),
            ["album_name"] = Album, ["duration"] = Duration
        };
        if (Cover != null) data["cover_url"] = Cover;
        var rest = Id[Streamed.Length..];
        if (Downtify.IsVideoId(rest))
        {
            data["song_id"] = rest;
            data["url"] = "https://music.youtube.com/watch?v=" + rest;
        }
        // Sonst steht dort die Adresse oder Kennung der Zeile; sie bleibt, damit der Titel hier genauso heißt.
        else if (rest.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) data["url"] = rest;
        else if (!rest.Contains('|')) data["song_id"] = rest;
        return new(JsonSerializer.SerializeToElement(data));
    }
}

// Ein anderer Player desselben Kontos, wie ihn api/playback/sessions nennt. Volume nur, wenn das Gerät eine meldet.
public sealed record PlayerSession(string Id, string Name, RemoteSong Track, double Position, bool Paused,
    double? Volume, RemoteSong[] Queue, int Index = -1)
{
    // So steht er auf dem Bildschirm. Name bleibt ganz, daran wird die Art des Geräts erkannt.
    public string ShownName => Device.ShownName(Name);

    // Aus api/playback/sessions und aus der Meldung „playback_state“, die keine Warteschlange mitbringt.
    public static PlayerSession From(JsonElement s) => new(s.Str("id"), s.Str("client", Lang.T("Gerät")), RemoteSong.From(s.Obj("track")),
        s.Num("position"), s.Bool("paused"), s.Has("volume") ? Math.Clamp(s.Num("volume"), 0, 1) : null,
        s.Obj("queue").Items("items").Select(RemoteSong.From).ToArray(), s.Obj("queue").Int("index", -1));
}

// Was ein anderes Gerät gerade tut, mit der Uhr, die zwischen zwei Meldungen weiterläuft.
public sealed class RemoteClock
{
    // Kurz nach einer Bedienung zählt, was hier eingestellt wurde; das Gerät meldet es erst danach.
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(4);
    // Die Lautstärke meldet es manchmal viel später. So lange gilt ein alter Stand höchstens nicht.
    private static readonly TimeSpan VolumeHold = TimeSpan.FromSeconds(15);
    private DateTime seen, holdState, holdPosition, holdVolume, expected, jumped;
    private double at, volumeBefore;
    private readonly List<double> volumeSent = [];
    // Vor und Zurück zeigen sofort den erwarteten Titel. Was das Gerät bis dahin noch von einem übersprungenen
    // meldet, zählt höchstens so lange nicht.
    private static readonly TimeSpan SkipHold = TimeSpan.FromSeconds(8);
    private readonly HashSet<string> skipped = new(StringComparer.Ordinal);
    private DateTime skipUntil, settleUntil;
    // Das Gerät hat den erwarteten Titel noch nicht gemeldet, steht also an dessen Anfang.
    private bool unconfirmed;
    // Die Bahnen von vor dem Spulen. Bis zur nächsten Meldung des Geräts rechnet der Server dort weiter.
    private static readonly TimeSpan JumpHold = TimeSpan.FromSeconds(5);
    private readonly List<(double At, DateTime Seen)> before = [];

    public RemoteClock(PlayerSession session, DateTime now)
    {
        Session = session;
        Update(session, now);
    }

    public PlayerSession Session { get; private set; }
    public bool Paused { get; private set; }
    public double? Volume { get; private set; }
    // Aktiv ist ein Gerät, das spielt oder beim Zeigen schon gespielt hat; nur dorthin geht, was man hier wählt.
    public bool Active { get; private set; }

    // Gerade dorthin gewechselt: next gilt sofort, der alte Stand des Geräts zählt nicht mehr.
    public void Expect(PlayerSession next, DateTime now, TimeSpan? wait = null)
    {
        Session = next;
        Paused = false;
        Active = true;
        (at, seen) = (next.Position, now);
        holdState = holdPosition = now + Hold;
        // Gestreamtes muss das Gerät erst holen, bis dahin meldet es noch den alten Titel.
        expected = now + (wait ?? TimeSpan.FromSeconds(10));
    }

    // Das Gerät hat den erwarteten Titel noch nicht gemeldet.
    public bool Expecting(DateTime now) => now < expected;

    public void Update(PlayerSession next, DateTime now)
    {
        if (Expecting(now) && next.Track.Id != Session.Track.Id) return;
        // Noch der Stand von vor dem Weiterschalten.
        if (now < skipUntil && skipped.Contains(next.Track.Id)) return;
        expected = default;
        if (next.Track.Id == Session.Track.Id) unconfirmed = false;
        // Ein anderer Titel gilt sofort, auch kurz nach dem Spulen.
        var changed = Session.Track.Id != next.Track.Id;
        // Ein neuer Titel steht pausiert am Anfang, solange das Gerät ihn lädt.
        if (changed) { unconfirmed = false; if (next.Paused && next.Position < 1) settleUntil = now + SkipHold; }
        Session = next;
        if (now >= holdState) Paused = next.Paused;
        Active |= !Paused;
        if (changed) before.Clear();
        if (changed || now >= holdPosition && !Behind(next.Position, now))
        {
            (at, seen) = (next.Position, now);
            before.Clear();
        }
        // Gleich nach dem Verstellen kommt noch der Stand von vorher oder ein Zwischenschritt. Beides ließe den
        // Regler zurückspringen. Alles andere, etwa am Gerät selbst verstellt, gilt sofort.
        if (next.Volume is not { } level || now >= holdVolume || !Outdated(level))
            Volume = next.Volume;
    }

    // Geräte runden auf eigene Stufen (das iPhone auf Sechzehntel), deshalb genügt „ungefähr“.
    private bool Outdated(double level) => volumeSent.Append(volumeBefore)
        .Any(old => Math.Abs(level - old) < .035 && Math.Abs(level - old) < Math.Abs(level - (Volume ?? level)));

    // Ein erwarteter Titel wartet am Anfang, bis das Gerät ihn meldet; sonst liefe die Uhr vor und spränge zurück.
    public double Position(DateTime now) => unconfirmed && now < skipUntil ? 0 : Along(at, seen, now);

    private double Along(double from, DateTime since, DateTime now)
    {
        var value = from + (Paused ? 0 : (now - since).TotalSeconds);
        return Session.Track.Duration > 0 ? Math.Min(value, Session.Track.Duration) : value;
    }

    // Noch die alte Bahn: Die Meldung liegt näher an einer Stelle von vor dem Spulen als an der gewählten.
    private bool Behind(double reported, DateTime now) => now < jumped
        && before.Any(old => Math.Abs(reported - Along(old.At, old.Seen, now)) < Math.Abs(reported - Position(now)));

    // Hält die Uhr an oder lässt sie weiterlaufen, ohne auf die Antwort zu warten; nennt den Befehl dafür.
    public string Toggle(DateTime now)
    {
        (at, seen) = (Position(now), now);
        Paused = !Paused;
        Active = true;
        holdState = now + Hold;
        return Paused ? "pause" : "play";
    }

    public void Seek(double to, DateTime now, TimeSpan? hold = null)
    {
        if (now >= jumped) before.Clear();
        before.Add((at, seen));
        (at, seen) = (Math.Max(0, to), now);
        jumped = now + (hold ?? JumpHold);
        holdPosition = default;
        unconfirmed = false;
    }

    // Das Gerät ist gerade beim Titelwechsel; solange bleibt die Leiste bei ihm, auch wenn es „pausiert“ meldet.
    public bool Changing(DateTime now) => now < skipUntil || Paused && now < settleUntil;

    // Vor (1) und Zurück (-1): zeigt sofort, was das Gerät gleich melden wird. Zurück geht wie am Gerät selbst
    // nach den ersten drei Sekunden an den Anfang des Titels; die Windows-App geht immer zum vorigen.
    // Lässt sich das Ziel nicht vorhersagen, bleibt alles stehen, bis das Gerät es meldet.
    public void Skip(int step, DateTime now)
    {
        if (now >= skipUntil) { skipped.Clear(); unconfirmed = false; }
        var restarts = step < 0 && !Session.Name.StartsWith("Windows · ", StringComparison.OrdinalIgnoreCase);
        if (restarts && !unconfirmed && Position(now) > 3) { Seek(0, now, SkipHold); return; }
        var songs = Session.Queue;
        var current = Device.Nearest(songs, Session.Track.Id, Session.Index);
        var target = current + step;
        if (current < 0 || target < 0 || target >= songs.Length)
        {
            if (restarts) Seek(0, now, SkipHold);
            return;
        }
        var song = songs[target];
        if (song.Id != Session.Track.Id) skipped.Add(Session.Track.Id);
        skipped.Remove(song.Id);
        Session = Session with { Track = song, Index = target, Position = 0 };
        (at, seen) = (0, now);
        before.Clear();
        jumped = holdPosition = expected = default;
        skipUntil = now + SkipHold;
        unconfirmed = true;
    }

    public void SetVolume(double level, DateTime now)
    {
        if (now >= holdVolume) { volumeBefore = Volume ?? level; volumeSent.Clear(); }
        Volume = Math.Clamp(level, 0, 1);
        holdVolume = now + VolumeHold;
    }

    // Der Befehl ist draußen: Meldet das Gerät diesen Wert nach einem späteren, ist er überholt.
    public void VolumeSent(double level) => volumeSent.Add(level);
}

// Namen und Art der Geräte.
public static class Device
{
    public const int NameLimit = 40;
    // So hieß jede Installation bis 0.8.3; diesen Namen ersetzt die App durch den des Rechners.
    public const string OldName = "Jellycloud Music";

    public static string CleanName(string? value)
    {
        var text = string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= NameLimit) return text;
        // Nicht mitten in einem Emoji abschneiden.
        return text[..(char.IsHighSurrogate(text[NameLimit - 1]) ? NameLimit - 1 : NameLimit)].TrimEnd();
    }

#if TEST_BUILD
    private const string Mark = " (Test)";
#else
    private const string Mark = "";
#endif
    public static string DefaultName(string machine) => CleanName("Windows · " + machine + Mark);

    // Ohne die Zusätze, die nichts unterscheiden, wie in der iOS-App: „iPhone · Jellycloud“ heißt „iPhone“,
    // „Windows · KI-WIN“ heißt „KI-WIN“.
    public static string ShownName(string name)
    {
        var shown = name;
        if (shown.EndsWith(" · Jellycloud", StringComparison.OrdinalIgnoreCase)) shown = shown[..^" · Jellycloud".Length];
        if (shown.StartsWith("Windows · ", StringComparison.OrdinalIgnoreCase)) shown = shown["Windows · ".Length..];
        return shown.Trim() is { Length: > 0 } rest ? rest : name;
    }

    // Die Sitzungskennung beginnt mit der Gerätekennung; ein Browser hat keine.
    public static DeviceKind KindOf(string sessionId, string name, string platform = "")
    {
        if (sessionId.StartsWith(':')) return DeviceKind.Browser;
        bool Says(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        bool Is(string value) => platform.Equals(value, StringComparison.OrdinalIgnoreCase);
        if (Says("iPad") || Is("ipados")) return DeviceKind.Tablet;
        if (Is("ios") || Is("android") || Says("iPhone") || Says("Android")) return DeviceKind.Phone;
        if (Is("windows") || Is("macos") || Is("linux") || Says("Windows") || Says("Mac") || Says("Linux")) return DeviceKind.Computer;
        return Says("iOS") ? DeviceKind.Phone : DeviceKind.Other;
    }

    // Welches andere Gerät die Player-Leiste zeigt, während hier nichts läuft: eines, das spielt. Das bisherige
    // bleibt, auch pausiert, solange es sich meldet und kein anderes spielt, oder wenn es von hier angehalten wurde.
    // Ist hier gar nichts geladen (idle), zeigt sie auch ein schon pausiertes.
    public static PlayerSession? Mirrored(IReadOnlyList<PlayerSession> others, string? current, bool pausedHere, bool idle = false)
    {
        var kept = others.FirstOrDefault(s => s.Id == current);
        if (kept != null && (!kept.Paused || pausedHere)) return kept;
        return others.FirstOrDefault(s => !s.Paused) ?? kept ?? (idle ? others.FirstOrDefault() : null);
    }

    // Die Meldung eines Geräts einarbeiten. Sie kommt ohne Warteschlange; die zuletzt bekannte bleibt.
    public static PlayerSession[] Apply(IReadOnlyList<PlayerSession> others, PlayerSession told)
    {
        var known = others.FirstOrDefault(s => s.Id == told.Id);
        if (known == null) return [.. others, told];
        var merged = told with { Queue = told.Queue.Length > 0 ? told.Queue : known.Queue, Index = told.Queue.Length > 0 ? told.Index : known.Index };
        return others.Select(s => s.Id == told.Id ? merged : s).ToArray();
    }

    // Der Eintrag mit dieser Kennung, der der gemeldeten Stelle am nächsten ist; -1, wenn keiner.
    public static int Nearest(IReadOnlyList<RemoteSong> songs, string id, int index)
    {
        var best = -1;
        for (var i = 0; i < songs.Count; i++)
            if (songs[i].Id == id && (best < 0 || Math.Abs(i - index) < Math.Abs(best - index))) best = i;
        return best;
    }

    // Die Warteschlange eines anderen Geräts samt Stelle darin. Der Server behält die zuletzt gemeldete; sie zählt
    // nur, wenn der laufende Titel darin steht, sonst gibt es nur diesen.
    public static (RemoteSong[] Songs, int Index) QueueOf(PlayerSession session)
    {
        var (songs, at) = (session.Queue, session.Index);
        if (at < 0 || at >= songs.Length || songs[at].Id != session.Track.Id) at = Nearest(songs, session.Track.Id, at);
        if (at < 0) return ([session.Track], 0);
        // Zum laufenden Titel meldet das Gerät mehr, als in seiner Warteschlange stehen muss.
        var items = songs.ToArray();
        items[at] = session.Track;
        return (items, at);
    }

    // Was sich aus einer gemeldeten Warteschlange hier abspielen lässt; Unbekanntes fällt weg. Beginnt beim Eintrag
    // index, sonst beim nächsten abspielbaren; exact sagt, ob es der gemeinte ist, seine Stelle also noch gilt.
    public static (T[] Items, T? Start, bool Exact) Received<T>(IReadOnlyList<RemoteSong> songs, int index, Func<RemoteSong, T?> resolve)
        where T : class
    {
        var found = songs.Select(resolve).ToArray();
        if (index < 0 || index >= found.Length) index = 0;
        var start = found.Skip(index).FirstOrDefault(t => t != null) ?? found.Take(index).LastOrDefault(t => t != null);
        return (found.OfType<T>().ToArray(), start, start != null && ReferenceEquals(start, found[index]));
    }

    // Der Server behält höchstens 500 Titel rund um den laufenden.
    public static (T[] Items, int Index) QueueWindow<T>(IReadOnlyList<T> items, int index, int max = 500)
    {
        if (items.Count <= max) return (items.ToArray(), index);
        var start = Math.Clamp(index - 50, 0, items.Count - max);
        return (items.Skip(start).Take(max).ToArray(), index - start);
    }
}

public sealed partial class Downtify
{
    // Unter diesem Namen meldet sich die App an; danach kennt der Server das Gerät so.
    public string DeviceName { get; set; } = Device.DefaultName(Environment.MachineName);

    // Wiedergabe und Fernsteuerung gehen immer mit dem Geräteschlüssel, nie mit der Web-Sitzung:
    // Sie brauchen kein Passwort und dürfen nicht an einer abgelaufenen Sitzung scheitern.
    private async Task<JsonElement> AsDevice(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path)
        { Content = body == null ? null : JsonContent.Create(body, body.GetType(), options: Json) };
        using var response = await http.SendAsync(request, ct);
        await Ensure(response, false, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length == 0) return default;
        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.Clone();
    }

    // Die anderen Player. Was auf die eigene Kennung endet, ist diese App selbst.
    public async Task<PlayerSession[]> Players(string player, CancellationToken ct) =>
        (await AsDevice(HttpMethod.Get, "api/playback/sessions?player=" + Q(player), null, ct)).Items()
            .Where(s => !s.Bool("current") && !s.Str("id").EndsWith(":" + player, StringComparison.Ordinal))
            .Select(PlayerSession.From)
            .Where(s => s.Id.Length > 0).ToArray();

    // play, pause, next, previous; seek mit position, volume mit level (0 bis 1).
    public Task Command(string id, string action, CancellationToken ct, double? position = null, double? level = null)
    {
        var body = new Dictionary<string, object> { ["id"] = id, ["action"] = action };
        if (position is { } seconds) body["position"] = Math.Round(Math.Max(0, seconds));
        if (level is { } volume) body["level"] = Math.Round(Math.Clamp(volume, 0, 1), 2);
        return AsDevice(HttpMethod.Post, "api/playback/command", body, ct);
    }

    // Das andere Gerät spielt diese Titel ab, beginnend bei index an der Stelle position.
    public Task Load(string id, IReadOnlyList<RemoteSong> songs, int index, double position, CancellationToken ct)
    {
        // Ohne Kennung, etwa eine dem Server unbekannte Datei, kann das Gerät einen Eintrag nicht finden.
        var known = songs.Where(s => s.Id.Length > 0).ToArray();
        var (items, at) = Device.QueueWindow(known, songs.Take(index).Count(s => s.Id.Length > 0));
        return AsDevice(HttpMethod.Post, "api/playback/command", new
        {
            id,
            action = "load",
            queue = new { items = items.Select(s => s.Item()).ToArray(), index = at },
            position = Math.Round(Math.Max(0, position))
        }, ct);
    }

    // Unter dieser Kennung führt der Server die eigene Sitzung; null, solange er keine hat.
    public async Task<string?> OwnSession(string player, CancellationToken ct) =>
        (await AsDevice(HttpMethod.Get, "api/playback/sessions?player=" + Q(player), null, ct)).Items()
            .Where(s => s.Bool("current")).Select(s => s.Str("id")).FirstOrDefault(id => id.Length > 0);

    // An ein Gerät, das nichts spielt, geht kein Befehl. Es bekommt die Wiedergabe so: eine Gruppe mit der
    // spielenden Sitzung als Leiter, dann nur noch das Ziel als Ausgabe. Damit führt es und übernimmt.
    public async Task HandOver(string source, string target, CancellationToken ct)
    {
        await AsDevice(HttpMethod.Post, "api/playback/sync", new { leader = source, members = new[] { target } }, ct);
        await AsDevice(HttpMethod.Post, "api/playback/sync/output", new { ids = new[] { target } }, ct);
    }

    public Task EndSync(CancellationToken ct) => AsDevice(HttpMethod.Delete, "api/playback/sync", null, ct);

    // Diese App hat die Wiedergabe übernommen, das andere Gerät pausiert.
    public Task Transfer(string id, CancellationToken ct) =>
        AsDevice(HttpMethod.Post, "api/playback/transfer", new { id, deviceName = DeviceName }, ct);

    // Gleicht den Namen dieses Geräts beim Server ab und gibt zurück, wie er dort heißt (null: unbekannt).
    // chosen ist ein selbst vergebener Name, der noch nicht angekommen ist. Umbenennen darf nur eine Web-Sitzung.
    public async Task<string?> SyncDeviceName(string? chosen, CancellationToken ct)
    {
        var device = (await AsDevice(HttpMethod.Get, "api/auth/status", null, ct)).Obj("device");
        var id = device.Str("id");
        if (id.Length == 0) return null;
        var name = device.Str("name");
        var wanted = chosen ?? (name == Device.OldName ? DeviceName : null);
        if (wanted == null || wanted == name || !SignedIn) return name;
        try
        {
            await Patch("api/auth/devices/" + Q(id), new { name = wanted }, ct);
            return wanted;
        }
        catch (ApiException) { return name; }
    }

    // Gerätekennung → Plattform, für das Zeichen in der Geräteliste. Die Liste gibt es nur mit Web-Sitzung.
    public async Task<Dictionary<string, string>> DevicePlatforms(CancellationToken ct)
    {
        var platforms = new Dictionary<string, string>();
        if (!SignedIn) return platforms;
        try
        {
            foreach (var device in (await Get("api/auth/devices", ct)).Items())
                platforms[device.Str("id")] = device.Str("platform");
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or JsonException) { }
        return platforms;
    }
}
