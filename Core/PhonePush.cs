using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace JellycloudMusic.Core;

// Live-Aktivität auf dem iPhone, auch wenn die App dort zu ist: Dieser PC meldet, was läuft, an unseren Dienst,
// der es über Apple weiterschickt. Titel und Künstler sind mit einem Schlüssel verschlüsselt, den nur die beiden
// Geräte aus dem Kopplungscode ableiten.
public sealed record PushKeys(string Channel, string Auth, byte[] Key)
{
    private static readonly byte[] Salt = "jellycloud-music-push"u8.ToArray();

    public static PushKeys Of(string code)
    {
        byte[] Derive(string info, int length) =>
            HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(code), length, Salt, Encoding.UTF8.GetBytes(info));
        return new(Convert.ToHexStringLower(Derive("channel", 16)), Convert.ToHexStringLower(Derive("auth", 32)), Derive("key", 32));
    }
}

// Was dieser PC gerade tut. Track erkennt den Titelwechsel; Loading: lädt noch, die Stelle steht also. Id: die Kennung
// des Titels beim Server, leer bei eigenen Dateien; Cover: die Adresse, nur bei gestreamten Titeln; Volume: 0 bis 1.
public sealed record PushState(string State, string Track = "", string Title = "", string Artist = "",
    double Position = 0, double Duration = 0, bool Loading = false, string Id = "", string? Cover = null, double? Volume = null)
{
    public static readonly PushState Stopped = new("stopped");
}

public static class PhonePush
{
    // So kommt der Code vom iPhone: als erster Titel eines „load“, der nicht abgespielt wird.
    public const string Pairing = "jellycloud-pair";
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static bool IsPairing(RemoteSong[] songs) => songs.Length > 0 && songs[0].Id == Pairing;
    public static bool IsCode(string? code) => code is { Length: 16 } && code.All(Alphabet.Contains);

    private static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static byte[] Json(Action<Utf8JsonWriter> fill)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, Plain))
        {
            writer.WriteStartObject();
            fill(writer);
            writer.WriteEndObject();
        }
        return buffer.ToArray();
    }

    // Höchstens max Zeichen, ohne ein Zeichenpaar zu zerschneiden.
    private static string Cut(string text, int max) =>
        text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];

    private static double Seconds(double value) => double.IsFinite(value) ? Math.Round(Math.Clamp(value, 0, 86400), 1) : 0;

    // Nonce (12 Byte), Chiffrat, Prüfwert (16 Byte); AES-256-GCM.
    private static byte[] Seal(byte[] key, byte[] plain)
    {
        var result = new byte[12 + plain.Length + 16];
        RandomNumberGenerator.Fill(result.AsSpan(0, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(result.AsSpan(0, 12), plain, result.AsSpan(12, plain.Length), result.AsSpan(12 + plain.Length));
        return result;
    }

    // source: die Player-Kennung; session: wie der Downtify-Server die Sitzung führt; device: Name des Geräts.
    public static byte[] Body(PushKeys keys, string source, PushState now, string session, string device)
    {
        const string mark = " · Jellycloud";
        if (device.EndsWith(mark, StringComparison.OrdinalIgnoreCase)) device = device[..^mark.Length];
        // Gekürzt nützten Kennung und Adresse nichts; zu lange bleiben weg.
        var cover = now.Id.StartsWith(RemoteSong.Streamed, StringComparison.Ordinal) && now.Cover is { Length: <= 1000 } address
            && address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? address : null;
        byte[] Secret(int max) => Json(secret =>
        {
            secret.WriteString("s", Cut(session, 200));
            secret.WriteString("d", Cut(device, 64));
            secret.WriteString("t", Cut(now.Title, max));
            secret.WriteString("a", Cut(now.Artist, max));
            if (now.Id is { Length: > 0 and <= 300 }) secret.WriteString("i", now.Id);
            if (cover != null) secret.WriteString("c", cover);
            if (now.Volume is { } volume && double.IsFinite(volume)) secret.WriteNumber("v", Math.Round(Math.Clamp(volume, 0, 1), 2));
        });
        return Json(body =>
        {
            body.WriteString("source", Cut(source, 64));
            body.WriteString("state", now.State);
            if (now.State == "stopped") return;
            // Zeichen wie Emoji brauchen in JSON viel Platz: dann so weit kürzen, dass alles in 4096 Byte passt.
            var max = 200;
            var secret = Secret(max);
            while (secret.Length > 2700 && max > 100) secret = Secret(max = max * 3 / 4);
            // Eher fehlt das Cover, als dass die Namen noch kürzer werden.
            if (secret.Length > 2700 && cover != null) { cover = null; secret = Secret(max); }
            while (secret.Length > 2700 && max > 20) secret = Secret(max = max * 3 / 4);
            body.WriteBase64String("sealed", Seal(keys.Key, secret));
            body.WriteNumber("position", Seconds(now.Position));
            body.WriteNumber("duration", Seconds(now.Duration));
        });
    }
}

// Wann eine Meldung an den Dienst fällig ist, wie in der iOS-App: bei neuem Titel oder Zustand, nach einem Sprung,
// bei anderer Lautstärke und beim Spielen sonst alle fünf Minuten.
public sealed class PushPace
{
    private PushState last = PushState.Stopped;
    private DateTime sent;
    private bool missed, again;

    public bool Idle => last.State == "stopped";
    public void Reset() { last = PushState.Stopped; missed = again = false; }
    // Die letzte Meldung kam nicht an.
    public void Missed() => missed = true;
    // Gleich melden, auch ohne Änderung, etwa nach einer neuen Kopplung.
    public void Again() => again = true;

    public bool Due(PushState now, DateTime time)
    {
        var since = (time - sent).TotalSeconds;
        var stopped = now.State == "stopped";
        var changed = now.State != last.State || !stopped && now.Track != last.Track;
        // So weit wäre das iPhone jetzt. Nach einer gerade erst geschickten Meldung ruckelt die Stelle noch.
        var expected = last.Position + (last.State == "playing" ? since : 0);
        var jumped = !stopped && !now.Loading && Math.Abs(now.Position - expected) >= (since < 5 ? 8 : 3);
        // Die Länge steht manchmal erst fest, wenn der Titel geladen ist.
        var measured = !stopped && Math.Abs(now.Duration - last.Duration) > 1;
        var beat = now.State == "playing" && since >= 300;
        var retry = missed && since >= 5;
        // Ab 5 % Unterschied zur zuletzt gemeldeten Lautstärke.
        var turned = !stopped && now.Volume is { } volume && (last.Volume is not { } before || Math.Abs(volume - before) > 0.0499);
        if (!changed && !jumped && !measured && !beat && !retry && !turned && !again) return false;
        missed = again = false;
        (last, sent) = (now, time);
        return true;
    }
}

// Unpaired: Das iPhone hat entkoppelt, der Code gilt nicht mehr. Failed: später noch einmal.
public enum PushAnswer { Sent, Unpaired, Failed }

public sealed class PushRelay(HttpMessageHandler? handler = null) : IDisposable
{
    public const string Address = "https://jellycloud-music-push.jellycloud-player.workers.dev/";

    // Eigene Verbindung: Weder Schlüssel noch Cookies des Downtify-Servers gehen an den Dienst.
    private readonly HttpClient http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { BaseAddress = new Uri(Address), Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "JellycloudMusic" } } };
    // Eine Meldung nach der anderen, sonst könnte eine ältere die neuere überholen.
    private readonly SemaphoreSlim turn = new(1, 1);

    public async Task<PushAnswer> Report(PushKeys keys, byte[] body, CancellationToken ct)
    {
        try { await turn.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return PushAnswer.Failed; }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "v1/c/" + keys.Channel + "/state") { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new("application/json");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", keys.Auth);
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            return response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized ? PushAnswer.Unpaired
                : response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500 ? PushAnswer.Failed
                // Was der Dienst sonst ablehnt, wird auch beim nächsten Mal abgelehnt.
                : PushAnswer.Sent;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return PushAnswer.Failed; }
        finally { turn.Release(); }
    }

    public void Dispose() => http.Dispose();
}

// Der Kopplungscode, je Konto und mit dem Windows-Datenschutz versiegelt.
public static class PhoneLink
{
    private sealed record Stored(string Account, string Code);

    // null: kein Code für dieses Konto. Der eines anderen Kontos wird dabei vergessen.
    public static string? Load(string file, string account)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var stored = JsonSerializer.Deserialize<Stored>(SealedFile.Read(file));
            if (stored?.Account == account && PhonePush.IsCode(stored.Code)) return stored.Code;
            Forget(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    public static void Save(string file, string account, string code)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            SealedFile.Write(file, JsonSerializer.SerializeToUtf8Bytes(new Stored(account, code)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Forget(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
