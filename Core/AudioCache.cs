using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace JellycloudMusic.Core;

// Gehörte Songs, damit sie beim nächsten Mal sofort starten. Je Server und Konto ein Ordner; die Dateinamen verraten
// nichts über den Inhalt. Die Änderungszeit einer Datei sagt, wann sie zuletzt gehört wurde.
public sealed class AudioCache(string root)
{
    // In Byte; 0 heißt aus.
    public long Limit { get; set; }
    // Zählt jedes Leeren: Was davor angefangen wurde, wird danach nicht mehr behalten.
    internal int Cleared { get; private set; }
    // Unbrauchbare Dateien, die sich noch nicht löschen ließen.
    internal HashSet<string> Spoiled { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32];
    private string Folder(string account) => Path.Combine(root, Hash(account));
    private static string Name(string key, string version) => Hash(key) + "-" + Hash(version)[..12];

    // Die Datei, wenn sie noch zur Fassung des Servers passt. Eine ältere Fassung fliegt gleich raus.
    public string? Find(string account, string key, string version)
    {
        if (Limit <= 0) return null;
        string? hit = null;
        foreach (var file in Files(Folder(account), Hash(key) + "-*"))
        {
            if (file.Extension == ".part") continue;
            if (file.Name.StartsWith(Name(key, version) + ".", StringComparison.Ordinal) && !Spoiled.Contains(file.FullName)) hit = file.FullName;
            else Delete(file.FullName);
        }
        if (hit != null)
            try { File.SetLastWriteTimeUtc(hit, DateTime.UtcNow); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return hit;
    }

    // Nur nachsehen: ändert nichts daran, wann der Titel zuletzt gehört wurde.
    public bool Has(string account, string key, string version) => Limit > 0
        && Files(Folder(account), Hash(key) + "-*").Any(f => f.Extension != ".part"
            && f.Name.StartsWith(Name(key, version) + ".", StringComparison.Ordinal) && !Spoiled.Contains(f.FullName));

    // Nimmt eine Datei auf, während sie ankommt. fallback: Endung, falls die Antwort keine nennt.
    public CacheWriter? Begin(string account, string key, string version, string? fallback = null)
    {
        if (Limit <= 0) return null;
        try
        {
            var folder = Folder(account);
            Directory.CreateDirectory(folder);
            return new CacheWriter(this, Path.Combine(folder, Name(key, version)), fallback);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // Eine schon ganz geladene Datei. Geschrieben wird nebenher.
    public Task Store(string account, string key, string version, string type, byte[] bytes)
    {
        if (Begin(account, key, version) is not { } writer) return Task.CompletedTask;
        return Task.Run(() =>
        {
            using (writer)
            {
                writer.Expect(bytes.Length, type);
                writer.Write(0, bytes);
            }
        });
    }

    // Lässt sich eine Datei nicht abspielen, wird sie auch dann nicht wieder angeboten, wenn das Löschen noch scheitert.
    public void Remove(string path)
    {
        if (!Delete(path)) Spoiled.Add(path);
    }

    public long Size() => Complete().Sum(f => f.Length);

    // Über der Grenze geht zuerst, was am längsten nicht gehört wurde. Gerade geöffnete Dateien bleiben bis zum
    // nächsten Mal.
    public void Trim()
    {
        var files = Complete().OrderBy(f => f.LastWriteTimeUtc).ToArray();
        var total = files.Sum(f => f.Length);
        foreach (var file in files)
        {
            if (total <= Limit) return;
            var length = file.Length;
            if (Delete(file.FullName)) total -= length;
        }
    }

    // Angefangene Dateien eines früheren Laufs.
    public void Sweep()
    {
        foreach (var file in Files(root, "*.part", deep: true)) Delete(file.FullName);
    }

    public void Clear()
    {
        Cleared++;
        foreach (var file in Files(root, "*", deep: true)) Delete(file.FullName);
    }

    private IEnumerable<FileInfo> Complete() => Files(root, "*", deep: true).Where(f => f.Extension != ".part");

    private static FileInfo[] Files(string folder, string pattern, bool deep = false)
    {
        try
        {
            return !Directory.Exists(folder) ? [] : new DirectoryInfo(folder)
                .GetFiles(pattern, deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool Delete(string path)
    {
        try { File.Delete(path); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // Endung nach dem Inhalt; an ihr erkennt Windows die Datei beim Abspielen.
    public static string? Extension(string? type) => type?.ToLowerInvariant() switch
    {
        "audio/mpeg" or "audio/mp3" => ".mp3",
        "audio/mp4" or "audio/m4a" or "audio/x-m4a" or "audio/aac" => ".m4a",
        "video/mp4" => ".mp4",
        "audio/flac" or "audio/x-flac" => ".flac",
        "audio/wav" or "audio/x-wav" or "audio/wave" => ".wav",
        "audio/ogg" or "application/ogg" => ".ogg",
        "audio/opus" => ".opus",
        "audio/webm" => ".webm",
        _ => null
    };
}

// Eine Datei im Entstehen. Die Teile dürfen in beliebiger Reihenfolge kommen; erst wenn keine Lücke mehr bleibt,
// gehört sie zum Zwischenspeicher.
public sealed class CacheWriter : IDisposable
{
    private readonly AudioCache cache;
    private readonly string target, part;
    private readonly string? fallback;
    private readonly SafeFileHandle handle;
    private readonly object gate = new();
    // Schon vorhandene Bereiche, sortiert und ohne Überschneidung; To gehört nicht mehr dazu.
    private readonly List<(long From, long To)> have = [];
    private string? extension;
    private readonly int generation;
    private long total = -1;
    private bool closed, finishing;

    public bool Complete { get; private set; }

    internal CacheWriter(AudioCache cache, string target, string? fallback)
    {
        this.cache = cache;
        this.target = target;
        this.fallback = fallback;
        generation = cache.Cleared;
        part = target + "." + Guid.NewGuid().ToString("N") + ".part";
        handle = File.OpenHandle(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    // Größe und Art, wie der Server sie nennt. Was nicht passt, wird nicht behalten.
    public void Expect(long? length, string? type)
    {
        lock (gate)
        {
            if (closed || Complete) return;
            var text = type != null && (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
                || type.EndsWith("json", StringComparison.OrdinalIgnoreCase));
            var ending = text ? null : AudioCache.Extension(type) ?? fallback;
            if (ending == null || length is not > 0 || length > cache.Limit || total >= 0 && total != length) { Close(); return; }
            (total, extension) = (length.Value, ending);
        }
    }

    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        lock (gate)
        {
            if (closed || total < 0 || data.Length == 0 || offset < 0) return;
            if (generation != cache.Cleared || offset + data.Length > total) { Close(); return; }
            try { RandomAccess.Write(handle, data, offset); }
            catch (IOException) { Close(); return; }
            Add(offset, offset + data.Length);
            if (have is [var only] && only.From == 0 && only.To == total) Commit();
        }
    }

    // Holt nur, was noch fehlt, etwa weil gespult wurde.
    public async Task Finish(Func<string, CancellationToken, Task<HttpResponseMessage>> fetch, CancellationToken ct)
    {
        (long From, long To)[] gaps;
        lock (gate)
        {
            if (closed || Complete || total < 0 || finishing) return;
            finishing = true;
            var missing = new List<(long, long)>();
            long at = 0;
            foreach (var (from, to) in have)
            {
                if (from > at) missing.Add((at, from));
                at = to;
            }
            if (at < total) missing.Add((at, total));
            gaps = missing.ToArray();
        }
        try
        {
            var buffer = new byte[64 * 1024];
            foreach (var (from, to) in gaps)
            {
                using var response = await fetch($"bytes={from}-{to - 1}", ct);
                if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != from) return;
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                var offset = from;
                int read;
                while (offset < to && (read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, to - offset)), ct)) > 0)
                {
                    Write(offset, buffer.AsSpan(0, read));
                    offset += read;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            lock (gate) { finishing = false; Close(); }
        }
    }

    private void Add(long from, long to)
    {
        var i = 0;
        while (i < have.Count && have[i].To < from) i++;
        while (i < have.Count && have[i].From <= to)
        {
            (from, to) = (Math.Min(from, have[i].From), Math.Max(to, have[i].To));
            have.RemoveAt(i);
        }
        have.Insert(i, (from, to));
    }

    private void Commit()
    {
        handle.Dispose();
        try { File.Move(part, target + extension, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Close(); return; }
        closed = Complete = true;
        cache.Spoiled.Remove(target + extension);
        cache.Trim();
    }

    private void Close()
    {
        if (closed) return;
        closed = true;
        handle.Dispose();
        try { File.Delete(part); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Was beim Wechseln noch unvollständig ist, geht. Ein laufendes Nachholen darf zu Ende kommen.
    public void Dispose()
    {
        lock (gate) if (!finishing) Close();
    }
}
