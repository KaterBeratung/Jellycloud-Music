using System.Net;
using System.Net.Sockets;
using System.Text;

namespace JellycloudMusic.Core;

// Der Player von Windows kann keine Anmeldung mitschicken. Für das Radio reicht diese Weiterleitung den Strom
// deshalb auf diesem Rechner durch: nur auf 127.0.0.1 und nur mit einer zufälligen Adresse.
public sealed class RadioRelay : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly string secret = "/" + Guid.NewGuid().ToString("N");
    private readonly Func<CancellationToken, Task<HttpResponseMessage>> open;

    public Uri Address { get; }

    public RadioRelay(Func<CancellationToken, Task<HttpResponseMessage>> open)
    {
        this.open = open;
        listener.Start();
        Address = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{secret}");
        _ = Accept();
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
            while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 }) { }
            if (request is not [var method, var path, ..] || path != secret)
            {
                await network.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), stop.Token);
                return;
            }
            using var response = await open(stop.Token);
            var type = response.Content.Headers.ContentType?.MediaType ?? "audio/mpeg";
            await network.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"), stop.Token);
            if (method == "HEAD") return;
            await using var source = await response.Content.ReadAsStreamAsync(stop.Token);
            await source.CopyToAsync(network, stop.Token);
        }
        catch { /* Der Player hat die Verbindung geschlossen oder der Sender ist weg. */ }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }
}
