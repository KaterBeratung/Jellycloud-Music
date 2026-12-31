using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Windows.Media.Core;
using Windows.Storage;
using Windows.Storage.Streams;

namespace JellycloudMusic;

// Zwischenspeicher für gehörte Songs: Was einmal ganz geladen war, kommt beim nächsten Mal von der Platte.
public sealed partial class MainWindow
{
    private static readonly (string Name, int Megabytes)[] CacheSizes =
        [(Lang.T("Aus"), 0), ("500 MB", 500), ("1 GB", 1024), ("2 GB", 2048), ("5 GB", 5120), ("10 GB", 10240)];

    private readonly AudioCache audioCache = new(Path.Combine(SessionStore.Folder, "Cache"));
    // Der Strom, der gerade beim Abspielen mitgeschrieben wird.
    private MediaRelay? relayed;
    private (CacheWriter Writer, Downtify Api, Uri Source)? keeping;
    // Gesetzt, solange der Player eine Datei aus dem Zwischenspeicher spielt.
    private string? playingCached;

    // Erst wenn feststeht, ob es eine gemerkte Anmeldung gibt: Ohne sie bleibt nichts von früher liegen.
    private void InitCache()
    {
        audioCache.Limit = settings.CacheMegabytes * 1048576L;
        if (remembered == null) audioCache.Clear();
        else audioCache.Sweep();
        audioCache.Trim();
        if (remembered == null) pictures.Clear();
        else pictures.Sweep();
    }

    // Woran ein Song wiedererkannt wird. Radio, Videos, Podcasts und eigene oder gespeicherte Dateien nicht.
    // compact: die kleinere Fassung für getaktete Verbindungen. Sie steht für sich und gilt nie als das Original.
    private (string Account, string Key, string Version)? CacheId(Track track, bool compact = false)
    {
        if (server?.Current is not { } now || track.Id == "radio:live" || track.Podcast != null || track.Video != null
            || track.LocalPath != null) return null;
        var account = now.ServerId + "\n" + now.User;
        // „online2“: Was früher nur nach der Länge gesucht und vielleicht falsch geladen wurde, läuft so nicht weiter.
        if (track.Stream is { } entry) return (account, "online2\n" + WishBook.KeyOf(entry), "");
        // Größe und Bitrate, wie die Mediathek sie jetzt nennt; die Warteschlange kann älter sein.
        var current = index.GetValueOrDefault(track.Id) ?? track;
        return (account, (compact ? "aac256\n" : "library\n") + track.Id, FormattableString.Invariant($"{current.Size}|{current.Bitrate}"));
    }

    private string? Cached(Track track, bool compact = false) =>
        CacheId(track, compact) is { } id ? audioCache.Find(id.Account, id.Key, id.Version) : null;

    private async Task<StorageFile?> Stored(Track track, bool compact = false)
    {
        if (Cached(track, compact) is not { } path) return null;
        try { return await StorageFile.GetFileFromPathAsync(path); }
        catch (Exception)
        {
            audioCache.Remove(path);
            return null;
        }
    }

    // Läuft der Strom über die Weiterleitung auf diesem Rechner, schreibt sie ihn dabei mit. Sonst holt der Player
    // ihn wie immer selbst.
    private (Uri Address, MediaRelay? Relay, (CacheWriter Writer, Downtify Api, Uri Source)? Keeping) Through(
        Downtify api, Track track, Uri source, bool compact = false)
    {
        // Die kleine Fassung kommt von Downtify als AAC, von Subsonic als MP3.
        var kind = !compact ? Offline.Ext(track) : api.IsSubsonic ? ".mp3" : ".m4a";
        if (CacheId(track, compact) is not { } id
            || audioCache.Begin(id.Account, id.Key, id.Version, kind) is not { } writer) return (source, null, null);
        var relay = new MediaRelay((range, ct) => api.OpenStream(source, range, ct), writer);
        return (relay.Address, relay, (writer, api, source));
    }

    // Ganz geladene Songs, etwa die aus dem Netz, werden gleich abgelegt.
    private void Keep(Track track, string type, byte[] bytes, bool compact = false)
    {
        if (CacheId(track, compact) is { } id) _ = audioCache.Store(id.Account, id.Key, id.Version, type, bytes);
    }

    // „Daten sparen“: Große Titel der Mediathek kommen über eine getaktete Verbindung in kleinerer Fassung.
    private bool Economize(Track track) => settings.SaveData && server != null && track.Id != "radio:live"
        && track is { Stream: null, Podcast: null, Video: null, LocalPath: null }
        && Thrift.Large(index.GetValueOrDefault(track.Id) ?? track) && Thrift.Metered;

    private sealed record Compact(MediaSource Media, MediaRelay? Relay = null,
        (CacheWriter Writer, Downtify Api, Uri Source)? Keeping = null, string? Cached = null, IRandomAccessStream? Buffer = null);

    // null: Dieser Server wandelt nicht um, dann läuft das Original.
    private async Task<Compact?> Economical(Downtify api, Track track, CancellationToken ct)
    {
        if (await Stored(track, compact: true) is { } saved)
            return new(MediaSource.CreateFromStorageFile(saved), Cached: saved.Path);
        if (api.CanSign)
        {
            if (await api.CompactAsync(track, ct) is not { } url) return null;
            ct.ThrowIfCancellationRequested();
            var way = Through(api, track, url, compact: true);
            return new(MediaSource.CreateFromUri(way.Address), way.Relay, way.Keeping);
        }
        var audio = await api.AudioAsync(track, ct, compact: true);
        ct.ThrowIfCancellationRequested();
        Keep(track, audio.Type, audio.Bytes, compact: true);
        var buffer = new MemoryStream(audio.Bytes).AsRandomAccessStream();
        return new(MediaSource.CreateFromStream(buffer, audio.Type), Buffer: buffer);
    }

    // Zu Ende gehört: Was durchs Spulen noch fehlt, wird nachgeholt.
    private void FinishKeeping()
    {
        if (keeping is not var (writer, api, source)) return;
        _ = writer.Finish((range, ct) => api.OpenStream(source, range, ct), lifetime.Token);
    }

    private void LeaveCache()
    {
        relayed?.Dispose();
        relayed = null;
        keeping = null;
        playingCached = null;
        // Bei „Aus“ geht auch die Datei, die eben noch offen war.
        if (audioCache.Limit == 0) audioCache.Trim();
    }

    private void CacheSizeChanged()
    {
        if (CacheBox.SelectedIndex < 0 || CacheSizes[CacheBox.SelectedIndex].Megabytes == settings.CacheMegabytes) return;
        settings.CacheMegabytes = CacheSizes[CacheBox.SelectedIndex].Megabytes;
        audioCache.Limit = settings.CacheMegabytes * 1048576L;
        audioCache.Trim();
        ShowCache();
    }

    private void ShowCache()
    {
        var bytes = audioCache.Size();
        CacheText.Text = Lang.T("Belegt: ") + (bytes == 0 ? "0 MB" : Bytes(bytes));
        ClearCacheButton.IsEnabled = bytes > 0;
    }

    private static string Bytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{Math.Ceiling(bytes / (double)(1 << 20)):0} MB";

    private void ClearCache(object sender, RoutedEventArgs e)
    {
        audioCache.Clear();
        ShowCache();
        Message(Notice, Lang.T("Zwischenspeicher geleert"));
    }
}
