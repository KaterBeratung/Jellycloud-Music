using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace JellycloudMusic.Core;

// Never derive local paths from a server filename or remote track metadata.
public sealed class Offline
{
    private readonly string folder;
    private static string Key(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    // Der Ordner der App unter LOCALAPPDATA. Eine Testversion hat ihren eigenen und lässt die installierte App in Ruhe.
    internal const string AppFolder =
#if TEST_BUILD
        "JellycloudMusic-Test";
#else
        "JellycloudMusic";
#endif

    public Offline(Session session, string? root = null)
    {
        folder = Path.Combine(root == null ? Root : Path.Combine(root,AppFolder,"Offline"),
            Key(session.ServerId+"\n"+session.User));
    }
    // Wie bei den übrigen Dateien verlegt JELLYCLOUD_DATA im Testbuild auch die Offline-Titel.
    internal static string Root =>
#if DEBUG
        Environment.GetEnvironmentVariable("JELLYCLOUD_DATA") is { Length: > 0 } test ? Path.Combine(test,"Offline") :
#endif
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),AppFolder,"Offline");
    private string Prefix(string id) => Path.Combine(folder,Key(id));
    internal static string Ext(Track t) => (t.NeedsConversion ? "MP3" : t.Format) switch
    {
        "FLAC"=>".flac", "WAV"=>".wav", "OPUS"=>".opus", "OGG" or "VORBIS"=>".ogg",
        "MP4" or "M4A" or "AAC" or "ALAC"=>".m4a", _=>".mp3"
    };
    public string? Find(Track t)
    {
        var path = Prefix(t.Id) + Ext(t);
        return File.Exists(path) && File.Exists(Prefix(t.Id)+".json") ? path : null;
    }
    // Welche der Titel als Kopie hier liegen. Liest den Ordner einmal, statt für jeden Titel zweimal nachzusehen.
    public Track[] Kept(IEnumerable<Track> tracks)
    {
        if (!Directory.Exists(folder)) return [];
        var files = Directory.EnumerateFiles(folder).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return tracks.Where(t => Key(t.Id) is var key && files.Contains(key + Ext(t)) && files.Contains(key + ".json")).ToArray();
    }
    public Track[] Read()
    {
        if (!Directory.Exists(folder)) return [];
        var items = new List<Track>();
        var covered = Covered();
        foreach (var file in Directory.EnumerateFiles(folder,"*.json"))
        {
            try
            {
                var t = JsonSerializer.Deserialize<Track>(SealedFile.Read(file));
                if (t != null && !string.IsNullOrEmpty(t.Id) && Find(t) is { } path)
                    items.Add(t with { LocalPath=path,HasCover=covered.Contains(Key(t.Id)) });
            }
            catch (Exception ex) when (ex is IOException or JsonException) { }
        }
        return items.ToArray();
    }
    public async Task Save(Downtify api, Track track, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var path = Prefix(track.Id);
        var tmp = path + "." + Guid.NewGuid() + ".part";
        try
        {
            await using (var file = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                await api.CopyAudio(track,file,ct);
            ct.ThrowIfCancellationRequested();
            File.Move(tmp,path+Ext(track),true);
            await File.WriteAllBytesAsync(tmp,SealedFile.Seal(JsonSerializer.SerializeToUtf8Bytes(track with {LocalPath=null})),ct);
            File.Move(tmp,path+".json",true);
        }
        finally { File.Delete(tmp); }
        // Ohne Bild bleibt die Kopie brauchbar; der nächste Stand der Mediathek holt es nach.
        try { await SaveCover(api,track,ct); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or HttpRequestException
            or ApiException || ex is OperationCanceledException && !ct.IsCancellationRequested) { }
    }

    // Das Cover liegt neben der Kopie. Im Namen steht, zu welcher Dateigröße des Titels es gehört: Weicht die in der
    // Mediathek ab, hat sich die Datei auf dem Server geändert und vielleicht auch ihr Bild.
    private string CoverFile(Track t) => Prefix(t.Id) + "." + FormattableString.Invariant($"{t.Size ?? 0}") + ".cover";
    private string[] CoverFiles(string id) => Directory.Exists(folder) ? Directory.GetFiles(folder, Key(id) + ".*.cover") : [];
    public string? Cover(Track t) => File.Exists(CoverFile(t)) ? CoverFile(t) : CoverFiles(t.Id).FirstOrDefault();
    // Für welche Titel überhaupt eines da ist, mit einem Blick in den Ordner.
    private HashSet<string> Covered() => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.cover")
        .Select(f => Path.GetFileName(f).Split('.')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];

    public async Task SaveCover(Downtify api, Track track, CancellationToken ct)
    {
        if (!track.HasCover) { foreach (var gone in CoverFiles(track.Id)) File.Delete(gone); return; }
        var bytes = await api.CoverAsync(track,ct,600);
        // Eine Fehlerseite ersetzt kein Bild.
        if (!PictureCache.IsPicture(bytes)) return;
        Directory.CreateDirectory(folder);
        var target = CoverFile(track);
        var tmp = target + "." + Guid.NewGuid() + ".part";
        try
        {
            await File.WriteAllBytesAsync(tmp,bytes,ct);
            File.Move(tmp,target,true);
        }
        finally { File.Delete(tmp); }
        foreach (var old in CoverFiles(track.Id))
            if (!string.Equals(old,target,StringComparison.OrdinalIgnoreCase)) File.Delete(old);
    }

    // Welche Kopien ihr Cover neu brauchen; die Mediathek sagt, was gilt. all: auch ohne Änderung an der Größe.
    public Track[] StaleCovers(IEnumerable<Track> library, bool all)
    {
        var covered = Covered();
        return Kept(library).DistinctBy(t => t.Id)
            .Where(t => t.HasCover ? all || !File.Exists(CoverFile(t)) : covered.Contains(Key(t.Id))).ToArray();
    }
    public bool Any => Directory.Exists(folder) && Directory.EnumerateFiles(folder,"*.json").Any();
    public string Folder => folder;
    // Die Merkliste zählt nicht als belegter Platz.
    public long Size() => !Directory.Exists(folder) ? 0
        : new DirectoryInfo(folder).EnumerateFiles().Where(f => f.Name != MarkName).Sum(f => f.Length);

    // Welche Playlists aktuell bleiben sollen und welche Kopien der Nutzer selbst entfernt hat. Liegt bei den
    // Kopien, also je Server und Benutzer, und geht mit „alle Kopien löschen“.
    public sealed record Marks(HashSet<string> Lists, HashSet<string> Removed);
    private const string MarkName = "behalten.dat";
    private string MarkFile => Path.Combine(folder, MarkName);

    public Marks Marked()
    {
        try
        {
            if (File.Exists(MarkFile) && JsonSerializer.Deserialize<Marks>(SealedFile.Read(MarkFile)) is { Lists: not null, Removed: not null } marks)
                return marks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new([], []);
    }

    // Jedes Mal frisch gelesen: Ein zweites Fenster behält so seine Einträge.
    public void Change(Action<Marks> change)
    {
        var marks = Marked();
        var (lists, removed) = (marks.Lists.Count, marks.Removed.Count);
        var before = marks.Lists.Order().Concat(marks.Removed.Order()).ToArray();
        change(marks);
        if (lists == marks.Lists.Count && removed == marks.Removed.Count
            && before.SequenceEqual(marks.Lists.Order().Concat(marks.Removed.Order()))) return;
        try
        {
            if (marks.Lists.Count == 0 && marks.Removed.Count == 0) { File.Delete(MarkFile); return; }
            Directory.CreateDirectory(folder);
            SealedFile.Write(MarkFile, JsonSerializer.SerializeToUtf8Bytes(marks));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Was in den gemerkten Playlists steht und noch fehlt. failed: erst beim nächsten Start wieder.
    public Track[] Missing(IEnumerable<(string Name, IEnumerable<Track> Tracks)> lists, IReadOnlySet<string> failed)
    {
        var marks = Marked();
        if (marks.Lists.Count == 0) return [];
        var wanted = lists.Where(l => marks.Lists.Contains(l.Name)).SelectMany(l => l.Tracks)
            .Where(t => t.InLibrary && !marks.Removed.Contains(t.Id) && !failed.Contains(t.Id)).DistinctBy(t => t.Id).ToArray();
        var kept = Kept(wanted).Select(t => t.Id).ToHashSet();
        return wanted.Where(t => !kept.Contains(t.Id)).ToArray();
    }
    public void Clear()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file);
    }

    public void Remove(Track track)
    {
        var path = Prefix(track.Id);
        File.Delete(path+Ext(track));
        File.Delete(path+".json");
        foreach (var cover in CoverFiles(track.Id)) File.Delete(cover);
    }
}
