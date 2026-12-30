using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Windows.Storage;

namespace JellycloudMusic;

// Zwischenspeicher für gehörte Songs: Was einmal ganz geladen war, kommt beim nächsten Mal von der Platte.
public sealed partial class MainWindow
{
    private static readonly (string Name, int Megabytes)[] CacheSizes =
        [("Aus", 0), ("500 MB", 500), ("1 GB", 1024), ("2 GB", 2048), ("5 GB", 5120), ("10 GB", 10240)];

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
    private (string Account, string Key, string Version)? CacheId(Track track)
    {
        if (server?.Current is not { } now || track.Id == "radio:live" || track.Podcast != null || track.Video != null
            || track.LocalPath != null) return null;
        var account = now.ServerId + "\n" + now.User;
        // „online2“: Was früher nur nach der Länge gesucht und vielleicht falsch geladen wurde, läuft so nicht weiter.
        if (track.Stream is { } entry) return (account, "online2\n" + WishBook.KeyOf(entry), "");
        // Größe und Bitrate, wie die Mediathek sie jetzt nennt; die Warteschlange kann älter sein.
        var current = index.GetValueOrDefault(track.Id) ?? track;
        return (account, "library\n" + track.Id, FormattableString.Invariant($"{current.Size}|{current.Bitrate}"));
    }

    private string? Cached(Track track) => CacheId(track) is { } id ? audioCache.Find(id.Account, id.Key, id.Version) : null;

    private async Task<StorageFile?> Stored(Track track)
    {
        if (Cached(track) is not { } path) return null;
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
        Downtify api, Track track, Uri source)
    {
        if (CacheId(track) is not { } id
            || audioCache.Begin(id.Account, id.Key, id.Version, Offline.Ext(track)) is not { } writer) return (source, null, null);
        var relay = new MediaRelay((range, ct) => api.OpenStream(source, range, ct), writer);
        return (relay.Address, relay, (writer, api, source));
    }

    // Ganz geladene Songs, etwa die aus dem Netz, werden gleich abgelegt.
    private void Keep(Track track, string type, byte[] bytes)
    {
        if (CacheId(track) is { } id) _ = audioCache.Store(id.Account, id.Key, id.Version, type, bytes);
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
        CacheText.Text = "Belegt: " + (bytes == 0 ? "0 MB" : Bytes(bytes));
        ClearCacheButton.IsEnabled = bytes > 0;
    }

    private static string Bytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{Math.Ceiling(bytes / (double)(1 << 20)):0} MB";

    private void ClearCache(object sender, RoutedEventArgs e)
    {
        audioCache.Clear();
        ShowCache();
        Message(Notice, "Zwischenspeicher geleert");
    }
}
