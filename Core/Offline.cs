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
        foreach (var file in Directory.EnumerateFiles(folder,"*.json"))
        {
            try
            {
                var t = JsonSerializer.Deserialize<Track>(SealedFile.Read(file));
                if (t != null && !string.IsNullOrEmpty(t.Id) && Find(t) is { } path)
                    items.Add(t with { LocalPath=path,HasCover=false });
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
    }
    public bool Any => Directory.Exists(folder) && Directory.EnumerateFiles(folder,"*.json").Any();
    public string Folder => folder;
    public long Size() => !Directory.Exists(folder) ? 0
        : new DirectoryInfo(folder).EnumerateFiles().Sum(f => f.Length);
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
    }
}
