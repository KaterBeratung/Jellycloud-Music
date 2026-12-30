using JellycloudMusic.Core;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace JellycloudMusic;

// Cover und Künstlerfotos: erst von der Platte, sonst geholt und dort abgelegt.
public sealed partial class MainWindow
{
    private readonly PictureCache pictures = new(Path.Combine(SessionStore.Folder, "Covers"));
    // Bilder aus dem Netz haben ihre eigenen Plätze, neben denen für den eigenen Server.
    private readonly SemaphoreSlim webSlots = new(8);

    // Höchstens so viele Anfragen zugleich, wie es Plätze gibt. Was auf der Platte liegt, braucht keinen.
    private static async Task<byte[]> InTurn(SemaphoreSlim slots, Func<Task<byte[]>> fetch, CancellationToken ct)
    {
        await slots.WaitAsync(ct);
        try { return await fetch(); }
        finally { slots.Release(); }
    }

    // Vom eigenen Server. Derselbe Titel eines anderen Servers oder Kontos ist ein anderes Bild.
    private Task<(byte[] Bytes, Task<byte[]?>? Renewed)> ServerPicture(Downtify api, string key,
        Func<CancellationToken, Task<byte[]>> fetch, CancellationToken ct) =>
        pictures.Get(api.Current?.ServerId + "\n" + api.Current?.User + "\n" + key,
            token => InTurn(coverSlots, () => fetch(token), token), ct, lifetime.Token);

    // Mit Größe und Bitrate im Schlüssel: Eine neu geladene Datei bringt ihr Cover neu mit.
    private Task<(byte[] Bytes, Task<byte[]?>? Renewed)> CoverPicture(Downtify api, Track track, int size, CancellationToken ct)
    {
        var current = index.GetValueOrDefault(track.Id) ?? track;
        return ServerPicture(api, FormattableString.Invariant($"cover\n{size}\n{track.Id}\n{current.Size}|{current.Bitrate}"),
            token => api.CoverAsync(track, token, size), ct);
    }

    private Task<byte[]> Download(string address, CancellationToken ct) =>
        InTurn(webSlots, () => PictureWeb.GetByteArrayAsync(address, ct), ct);

    private Task<(byte[] Bytes, Task<byte[]?>? Renewed)> WebPicture(string address, CancellationToken ct) =>
        pictures.Get("web\n" + address, token => Download(address, token), ct, lifetime.Token);

    private static async Task SetPicture(BitmapImage picture, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes).AsRandomAccessStream();
        await picture.SetSourceAsync(stream);
    }

    // Ein nachgeholtes, anderes Bild ersetzt das gezeigte an Ort und Stelle.
    private async void Renew(BitmapImage picture, Task<byte[]?>? renewed)
    {
        if (renewed == null) return;
        try
        {
            if (await renewed is { } bytes && !closed) await SetPicture(picture, bytes);
        }
        catch { /* Dann bleibt das bisherige. */ }
    }

    // Ein Bild aus dem Netz. Klappt das so nicht, lädt Windows die Adresse selbst.
    private async void ShowWebCover(Image image, string address, int width)
    {
        if (image.Tag is CancellationTokenSource pending) pending.Cancel();
        image.Tag = null;
        width = Decode(image, width);
        var key = "web:" + width + ":" + address;
        if (covers.TryGetValue(key, out var cached)) { if (image.Source != cached) image.Source = cached; return; }
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        image.Tag = request;
        try
        {
            var (bytes, renewed) = await WebPicture(address, request.Token);
            var bmp = new BitmapImage { DecodePixelWidth = width };
            await SetPicture(bmp, bytes);
            if (request.IsCancellationRequested) return;
            Keep(key, bmp);
            Put(image, bmp);
            Renew(bmp, renewed);
        }
        catch
        {
            if (request.IsCancellationRequested || closed) return;
            try { image.Source = new BitmapImage(new Uri(address)) { DecodePixelWidth = width }; }
            catch (UriFormatException) { }
        }
        finally { if (ReferenceEquals(image.Tag, request)) image.Tag = null; }
    }
}
