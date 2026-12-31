using System.Xml;
using System.Xml.Linq;

namespace JellycloudMusic.Core;

// Bilder zu Podcasts. Der Server nennt nur das der Sendung; die der einzelnen Folgen stehen allein im Feed.
public static class PodcastArt
{
    private const string Itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";
    private const int Largest = 40 << 20;

    // Unter welcher Adresse ein Bild zu holen ist. Feeds nennen auch http, „//rechner/…“ oder Pfade neben dem Feed.
    public static string? Address(string? image, string? feed)
    {
        var text = image?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.StartsWith("//", StringComparison.Ordinal)) text = "https:" + text;
        if (Web(text) != null) return text;
        return !Uri.TryCreate(text, UriKind.Absolute, out _) && Web(feed) is { } from && Uri.TryCreate(from, text, out var near)
            ? near.AbsoluteUri : null;
    }

    private static Uri? Web(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp) ? url : null;

    // Je Folge ihr Bild, zu finden über die GUID und über die Adresse der Tondatei, so wie der Server beide führt.
    public static Dictionary<string, string> Read(Stream feed, string address)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var reader = XmlReader.Create(feed, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            reader.MoveToContent();
            while (!reader.EOF)
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName is not ("item" or "entry")) { reader.Read(); continue; }
                // ReadFrom steht danach schon hinter der Folge.
                var item = (XElement)XNode.ReadFrom(reader);
                var image = item.Elements().FirstOrDefault(x => x.Name.LocalName == "image"
                    && x.Name.NamespaceName.Equals(Itunes, StringComparison.OrdinalIgnoreCase));
                if (Address((string?)image?.Attribute("href"), address) is not { } picture) continue;
                foreach (var child in item.Elements())
                {
                    var key = child.Name.LocalName switch
                    {
                        "guid" or "id" => child.Value,
                        "enclosure" => (string?)child.Attribute("url"),
                        "link" when (string?)child.Attribute("rel") == "enclosure" => (string?)child.Attribute("href"),
                        _ => null
                    };
                    if (key?.Trim() is { Length: > 0 } name) found.TryAdd(name, picture);
                }
            }
        }
        // Ein beschädigter Feed gibt her, was bis dahin zu lesen war.
        catch (XmlException) { }
        return found;
    }

    // Holt den Feed direkt beim Anbieter, ohne Anmeldung und ohne Angaben zum eigenen Server.
    public static async Task<Dictionary<string, string>> Load(HttpClient http, string feed, CancellationToken ct)
    {
        if (Web(feed) is not { } url) return new();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        // Manche Anbieter weisen Anfragen ohne Angabe ab.
        request.Headers.UserAgent.ParseAdd("JellycloudMusic");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(limit.Token);
        var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while (copy.Length < Largest && (read = await body.ReadAsync(buffer, limit.Token)) > 0) copy.Write(buffer, 0, read);
        copy.Position = 0;
        return await Task.Run(() => Read(copy, feed), limit.Token);
    }

    public static Episode[] Dress(Episode[] episodes, IReadOnlyDictionary<string, string> images) => episodes.Select(e =>
        (images.GetValueOrDefault(e.Guid?.Trim() ?? "") ?? images.GetValueOrDefault(e.EnclosureUrl?.Trim() ?? "")) is { } own
            ? e with { ArtworkUrl = own } : e).ToArray();
}
