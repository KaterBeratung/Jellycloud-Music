using System.Net;
using System.Net.Sockets;
using System.Text;

namespace JellycloudMusic.Core;

// Der Player von Windows kann keine Anmeldung mitschicken. Für Radio und Musikvideos reicht diese Weiterleitung den
// Strom deshalb auf diesem Rechner durch: nur auf 127.0.0.1 und nur mit einer zufälligen Adresse. Wünscht der Player
// einen Ausschnitt (zum Spulen), geht der Wunsch mit an den Server.
public sealed class MediaRelay : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly string secret = "/" + Guid.NewGuid().ToString("N");
    private readonly Func<string?, CancellationToken, Task<HttpResponseMessage>> open;

    public Uri Address { get; }

    public MediaRelay(Func<string?, CancellationToken, Task<HttpResponseMessage>> open)
    {
        this.open = open;
        listener.Start();
        Address = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{secret}");
        // Ohne Task.Run liefe jeder Block des Videos über den Oberflächen-Thread.
        _ = Task.Run(Accept);
    }

    private async Task Accept()
    {
        try
        {
            while (!stop.IsCancellationRequested) _ = Serve(await listener.AcceptTcpClientAsync(stop.Token));
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task Serve(TcpClient client)
    {
        try
        {
            using var _ = client;
            var network = client.GetStream();
            var reader = new StreamReader(network, Encoding.ASCII, false, 1024, leaveOpen: true);
            var request = (await reader.ReadLineAsync(stop.Token))?.Split(' ');
            string? range = null;
            while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 } header)
                if (header.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = header[6..].Trim();
            if (request is not [var method, var path, ..] || path != secret)
            {
                await network.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), stop.Token);
                return;
            }
            using var response = await open(range, stop.Token);
            var content = response.Content.Headers;
            var head = new StringBuilder(response.StatusCode == HttpStatusCode.PartialContent ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
            head.Append("Content-Type: ").Append(content.ContentType?.MediaType ?? "audio/mpeg").Append("\r\n");
            if (content.ContentLength is { } length) head.Append("Content-Length: ").Append(length).Append("\r\nAccept-Ranges: bytes\r\n");
            if (content.ContentRange is { } part) head.Append("Content-Range: ").Append(part).Append("\r\n");
            head.Append("Cache-Control: no-store\r\nConnection: close\r\n\r\n");
            await network.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), stop.Token);
            if (method == "HEAD") return;
            await using var source = await response.Content.ReadAsStreamAsync(stop.Token);
            await source.CopyToAsync(network, stop.Token);
        }
        catch { /* Der Player hat die Verbindung geschlossen oder die Quelle ist weg. */ }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }
}
