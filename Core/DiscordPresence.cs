using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;

namespace JellycloudMusic.Core;

// Was im Discord-Status steht. Start und Ende in Millisekunden seit 1970; ohne Ende zählt Discord nur hoch.
public sealed record DiscordStatus(string Title, string Artist, string Album, string Image, long Start, long? End);

// „Hört zu“ im Discord-Profil, direkt über die Pipe des Discord-Programms auf diesem Rechner.
// Verbunden wird nur, wenn es etwas anzuzeigen gibt. Läuft Discord nicht, passiert nichts.
public sealed class DiscordPresence : IDisposable
{
    // Die Application ID aus discord.com/developers/applications („Jellycloud Music“). Leer blendet den Schalter aus.
    public const string ApplicationId = "1587113726497263677";
    // Das App-Symbol, im Developer Portal unter Rich Presence > Art Assets hochgeladen, als Adresse bei Discord.
    public const string Logo = "https://cdn.discordapp.com/app-assets/" + ApplicationId + "/1587114733335609475.png";

    // Nur diese öffentlichen Bildserver. So geht weder die Adresse des eigenen Servers noch ein privater Link
    // (etwa aus einem Podcast-Feed) an Discord.
    private static readonly string[] CoverDomains = ["scdn.co", "spotifycdn.com", "ytimg.com", "dzcdn.net", "mzstatic.com"];
    private static readonly string[] CoverHosts = ["lh3.googleusercontent.com", "yt3.googleusercontent.com", "yt3.ggpht.com"];

    private const int Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4;

    private readonly string clientId, prefix;
    private readonly TimeSpan settle, spacing, retry;
    private readonly object gate = new();
    private readonly SemaphoreSlim changed = new(0);
    private readonly CancellationTokenSource stop = new();
    private DiscordStatus? wanted;
    private DateTime since;
    private Task? worker;
    // Hat Discord eine Meldung abgelehnt, geht es schlichter weiter: ohne fremdes Bild und ohne Zusatzfeld.
    private volatile bool plain, rejected;

    public DiscordPresence(string clientId = ApplicationId, string prefix = "discord-ipc-",
        TimeSpan? settle = null, TimeSpan? spacing = null, TimeSpan? retry = null)
    {
        this.clientId = clientId;
        this.prefix = prefix;
        this.settle = settle ?? TimeSpan.FromMilliseconds(700);
        // Discord nimmt höchstens fünf Änderungen in 20 Sekunden an.
        this.spacing = spacing ?? TimeSpan.FromSeconds(4);
        this.retry = retry ?? TimeSpan.FromSeconds(15);
    }

    public static string? PublicCover(string? address) =>
        address is { Length: <= 256 } && Uri.TryCreate(address, UriKind.Absolute, out var url)
        && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0
        && (CoverHosts.Contains(url.Host) || CoverDomains.Any(d => url.Host == d || url.Host.EndsWith("." + d, StringComparison.Ordinal)))
            ? address : null;

    // cover ist das bei Deezer gefundene Bild für Titel ohne eigene öffentliche Adresse.
    public static DiscordStatus Status(Track track, double position, double duration, bool live, DateTimeOffset now,
        string? cover = null)
    {
        var start = now.ToUnixTimeMilliseconds() - (long)(Math.Max(0, position) * 1000);
        return new(Fit(track.Title), Fit(track.Artist), Fit(track.Album), PublicCover(track.CoverUrl) ?? PublicCover(cover) ?? Logo,
            start, !live && double.IsFinite(duration) && duration > 0 ? start + (long)(duration * 1000) : null);
    }

    // Discord verlangt zwei bis 128 Zeichen; leere Angaben bleiben leer und werden weggelassen.
    private static string Fit(string? text)
    {
        var value = text?.Trim() ?? "";
        if (value.Length == 1) return value + "\u200B";
        if (value.Length <= 128) return value;
        var cut = char.IsHighSurrogate(value[126]) ? 126 : 127;
        return value[..cut] + "…";
    }

    // Kleine Schwankungen der gemessenen Zeit sind keine Änderung, ein Sprung schon.
    private static bool Same(DiscordStatus? a, DiscordStatus? b) =>
        a == null || b == null ? a == b :
        a with { Start = 0, End = null } == b with { Start = 0, End = null } && Math.Abs(a.Start - b.Start) < 3000
        && (a.End == null) == (b.End == null) && Math.Abs((a.End ?? 0) - (b.End ?? 0)) < 3000;

    // null entfernt den Status. Kehrt sofort zurück.
    public void Show(DiscordStatus? status)
    {
        lock (gate)
        {
            if (stop.IsCancellationRequested || Same(wanted, status)) return;
            wanted = status;
            since = DateTime.UtcNow;
            if (status != null) worker ??= Task.Run(Run);
        }
        changed.Release();
    }

    // Nimmt den Status zurück und schließt die Verbindung; wartet darauf höchstens eine Sekunde.
    public void Dispose()
    {
        lock (gate)
        {
            if (stop.IsCancellationRequested) return;
            stop.Cancel();
        }
        try { worker?.Wait(TimeSpan.FromSeconds(1)); } catch (AggregateException) { }
    }

    private async Task Run()
    {
        Link? link = null;
        DiscordStatus? shown = null;
        DateTime nextSend = default, nextTry = default;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (link is { Lost: true }) { link.Dispose(); link = null; shown = null; nextTry = DateTime.UtcNow + retry; }
                    if (rejected) { rejected = false; shown = null; }
                    DiscordStatus? status; DateTime at;
                    lock (gate) (status, at) = (wanted, since);
                    // Ohne Verbindung steht bei Discord nichts, dann ist auch nichts zurückzunehmen.
                    if (link == null ? status == null : Same(shown, status)) { await changed.WaitAsync(stop.Token); continue; }

                    var due = at + settle;
                    if (link == null && nextTry > due) due = nextTry;
                    if (link != null && nextSend > due) due = nextSend;
                    var wait = due - DateTime.UtcNow;
                    if (wait > TimeSpan.Zero) { await changed.WaitAsync(wait, stop.Token); continue; }

                    if (link == null)
                    {
                        link = await Connect(stop.Token);
                        if (link == null) nextTry = DateTime.UtcNow + retry;
                        continue;
                    }
                    // Nicht mit stop abbrechen: Eine halb geschriebene Meldung ließe sich nicht mehr zurücknehmen.
                    await Send(link, status, CancellationToken.None);
                    shown = status;
                    nextSend = DateTime.UtcNow + spacing;
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                catch (Exception)
                {
                    // Discord beendet oder Pipe gestört: still bleiben und später neu versuchen.
                    link?.Dispose();
                    link = null;
                    shown = null;
                    nextTry = DateTime.UtcNow + retry;
                }
            }
            if (link is { Lost: false } && shown != null)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await Send(link, null, limit.Token);
            }
        }
        catch (Exception) { /* Beim Schließen der Pipe entfernt Discord den Status ohnehin. */ }
        finally { link?.Dispose(); }
    }

    private Task Send(Link link, DiscordStatus? status, CancellationToken ct)
    {
        Dictionary<string, object> args = new() { ["pid"] = Environment.ProcessId };
        // Ohne „activity“ nimmt Discord den Status zurück.
        if (status != null)
        {
            Dictionary<string, object> assets = new() { ["large_image"] = plain ? Logo : status.Image };
            if (status.Album.Length > 0) assets["large_text"] = status.Album;
            Dictionary<string, object> times = new() { ["start"] = status.Start };
            if (status.End is { } end) times["end"] = end;
            Dictionary<string, object> activity = new()
            {
                ["type"] = 2,
                ["details"] = status.Title.Length > 0 ? status.Title : Lang.T("Ohne Titel"),
                ["timestamps"] = times,
                ["assets"] = assets,
                ["instance"] = false
            };
            if (status.Artist.Length > 0) activity["state"] = status.Artist;
            // Was in der Mitgliederliste hinter „Hört“ steht: 1 der Interpret, 2 der Titel.
            if (!plain) activity["status_display_type"] = status.Artist.Length > 0 ? 1 : 2;
            args["activity"] = activity;
        }
        return link.Write(Frame, JsonSerializer.SerializeToUtf8Bytes(new { cmd = "SET_ACTIVITY", args, nonce = Guid.NewGuid().ToString() }), ct);
    }

    private async Task<Link?> Connect(CancellationToken ct)
    {
        // Erst nachsehen, welche Pipes es gibt: Auf eine fehlende zu warten würde nur Rechenzeit kosten.
        var names = Directory.EnumerateFiles(@"\\.\pipe\").Select(Path.GetFileName)
            .Where(n => n != null && n.Length == prefix.Length + 1 && n.StartsWith(prefix, StringComparison.Ordinal) && char.IsAsciiDigit(n[^1]))
            .Order(StringComparer.Ordinal).ToArray();
        foreach (var name in names)
        {
            var pipe = new NamedPipeClientStream(".", name!, PipeDirection.InOut, PipeOptions.Asynchronous);
            var link = new Link(pipe);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                await pipe.ConnectAsync(1000, limit.Token);
                await link.Write(Handshake, JsonSerializer.SerializeToUtf8Bytes(new { v = 1, client_id = clientId }), limit.Token);
                var (op, data) = await link.Read(limit.Token);
                if (op == Frame && Event(data) == "READY")
                {
                    plain = rejected = false;
                    _ = Listen(link);
                    return link;
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            link.Dispose();
        }
        return null;
    }

    // Antworten abholen, sonst läuft die Pipe voll; so fällt auch auf, wenn Discord beendet wird.
    private async Task Listen(Link link)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var (op, data) = await link.Read(stop.Token);
                if (op == Close) break;
                if (op == Ping) await link.Write(Pong, data, stop.Token);
                else if (op == Frame && !plain && Event(data) == "ERROR")
                {
                    plain = rejected = true;
                    changed.Release();
                }
            }
        }
        catch (Exception) { }
        // Beim Beenden bleibt die Verbindung offen, bis der Status zurückgenommen ist.
        if (stop.IsCancellationRequested) return;
        link.Lost = true;
        changed.Release();
    }

    private static string? Event(byte[] data)
    {
        try
        {
            using var document = JsonDocument.Parse(data);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("evt", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    // Ein Paket: Art und Länge als 32-Bit-Zahlen (Little Endian), dann JSON.
    private sealed class Link(NamedPipeClientStream pipe) : IDisposable
    {
        private readonly SemaphoreSlim writing = new(1);
        public volatile bool Lost;

        public async Task Write(int op, byte[] data, CancellationToken ct)
        {
            var frame = new byte[8 + data.Length];
            BinaryPrimitives.WriteInt32LittleEndian(frame, op);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), data.Length);
            data.CopyTo(frame, 8);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            await writing.WaitAsync(limit.Token);
            try { await pipe.WriteAsync(frame, limit.Token); }
            finally { writing.Release(); }
        }

        public async Task<(int Op, byte[] Data)> Read(CancellationToken ct)
        {
            var head = new byte[8];
            await pipe.ReadExactlyAsync(head, ct);
            var length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
            if (length is < 0 or > 65536) throw new InvalidDataException();
            var data = new byte[length];
            await pipe.ReadExactlyAsync(data, ct);
            return (BinaryPrimitives.ReadInt32LittleEndian(head), data);
        }

        public void Dispose()
        {
            Lost = true;
            pipe.Dispose();
        }
    }
}
