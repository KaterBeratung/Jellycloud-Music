using System.Security.Cryptography;
using System.Text;

namespace JellycloudMusic.Core;

// Cover und Künstlerfotos auf der Platte, damit sie beim nächsten Mal sofort da sind. Die Dateinamen verraten
// nichts; über der Grenze gehen die ältesten zuerst.
public sealed class PictureCache(string folder, long limit = PictureCache.DefaultLimit, Func<DateTime>? now = null)
{
    public const long DefaultLimit = 250L << 20;
    // Was länger liegt, wird noch gezeigt, aber dahinter neu geholt.
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(1);

    private readonly Func<DateTime> now = now ?? (() => DateTime.UtcNow);
    private readonly object gate = new();
    private readonly Dictionary<string, Task<byte[]?>> renewing = [];
    // Das Nachholen läuft nebenher und lässt neuen Bildern den Vortritt.
    private readonly SemaphoreSlim renewals = new(2);
    private long? size;
    private int generation;
    // Was davor geschrieben wurde, gilt als alt, auch wenn es noch keinen Tag liegt.
    private DateTime expired;

    // Bilder beginnen mit einer festen Kennung; eine Fehlerseite oder eine leere Antwort nicht.
    public static bool IsPicture(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) || bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])
        || bytes.StartsWith("GIF8"u8) || bytes.StartsWith("BM"u8)
        || bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8);

    // Wer selbst aktualisiert, bekommt alles Liegende beim nächsten Zeigen nachgeholt.
    public void Expire() => expired = now();

    // Das Bild zum Schlüssel, von der Platte oder mit fetch geholt. Ist es alt, kommt es sofort, und Renewed holt
    // es dahinter neu; dessen Ergebnis ist null, wenn sich nichts geändert hat.
    public async Task<(byte[] Bytes, Task<byte[]?>? Renewed)> Get(string key, Func<CancellationToken, Task<byte[]>> fetch,
        CancellationToken ct, CancellationToken lifetime = default)
    {
        var path = Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..40] + ".bild");
        var at = Volatile.Read(ref generation);
        try
        {
            if (File.Exists(path) && await File.ReadAllBytesAsync(path, ct) is var stored && IsPicture(stored))
            {
                var written = File.GetLastWriteTimeUtc(path);
                var old = now() - written > Fresh || written < expired;
                return (stored, old ? Renew(path, stored, fetch, at, lifetime) : null);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var bytes = await fetch(ct);
        await Task.Run(() => Write(path, bytes, at), CancellationToken.None);
        return (bytes, null);
    }

    // Zeigen mehrere Stellen zugleich dasselbe alte Bild, warten alle auf dasselbe neue.
    private Task<byte[]?> Renew(string path, byte[] old, Func<CancellationToken, Task<byte[]>> fetch, int at, CancellationToken ct)
    {
        lock (gate)
            return renewing.TryGetValue(path, out var running) ? running : renewing[path] = Fetch(path, old, fetch, at, ct);
    }

    private async Task<byte[]?> Fetch(string path, byte[] old, Func<CancellationToken, Task<byte[]>> fetch, int at, CancellationToken ct)
    {
        // Erst wenn der Eintrag oben steht, darf das Ende ihn wieder austragen.
        await Task.Yield();
        try
        {
            await renewals.WaitAsync(ct);
            try
            {
                var bytes = await fetch(ct);
                if (!IsPicture(bytes)) return null;
                await Task.Run(() => Write(path, bytes, at), CancellationToken.None);
                return bytes.AsSpan().SequenceEqual(old) ? null : bytes;
            }
            finally { renewals.Release(); }
        }
        // Kommt nichts, bleibt das bisherige Bild.
        catch (Exception) { return null; }
        finally
        {
            lock (gate) renewing.Remove(path);
        }
    }

    // at ist der Stand beim Anfragen: Wurde seitdem geleert, gehört die Antwort nicht mehr hierher.
    private void Write(string path, byte[] bytes, int at)
    {
        if (!IsPicture(bytes) || bytes.Length > limit) return;
        var part = path + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(part, bytes);
            lock (gate)
            {
                if (at != generation) { File.Delete(part); return; }
                var before = File.Exists(path) ? new FileInfo(path).Length : 0;
                File.Move(part, path, true);
                File.SetLastWriteTimeUtc(path, now());
                size = size is { } known ? known + bytes.Length - before : Files().Sum(f => f.Length);
                if (size > limit) Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private IEnumerable<FileInfo> Files() => new DirectoryInfo(folder).EnumerateFiles("*.bild");

    // Etwas unter die Grenze, damit nicht jedes neue Bild wieder aufräumen muss.
    private void Trim()
    {
        var files = Files().OrderBy(f => f.LastWriteTimeUtc).ToArray();
        var left = files.Sum(f => f.Length);
        foreach (var file in files)
        {
            if (left <= limit / 10 * 9) break;
            var length = file.Length;
            if (Delete(file.FullName)) left -= length;
        }
        size = left;
    }

    // Beim Start: halb geschriebene Dateien vom letzten Mal weg.
    public void Sweep() => Remove("*.part");

    public void Clear()
    {
        lock (gate)
        {
            generation++;
            size = null;
            Remove("*");
        }
    }

    private void Remove(string pattern)
    {
        try
        {
            if (Directory.Exists(folder))
                foreach (var file in Directory.GetFiles(folder, pattern)) Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool Delete(string path)
    {
        try { File.Delete(path); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
