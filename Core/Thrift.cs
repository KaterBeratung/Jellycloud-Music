using Windows.Networking.Connectivity;

namespace JellycloudMusic.Core;

// Datenvolumen sparen: wann die Verbindung etwas kostet und welche Titel dann kleiner kommen.
public static class Thrift
{
    // Was darüber liegt, holt die App sparsam als Umwandlung mit 256 kbit/s.
    public const int Threshold = 281_000;

#if DEBUG
    // Zum Prüfen: eine getaktete Verbindung vortäuschen.
    internal static bool? Pretend = Environment.GetEnvironmentVariable("JELLYCLOUD_METERED") == "1" ? true : null;
#endif

    public static bool Metered
    {
        get
        {
#if DEBUG
            if (Pretend is { } pretended) return pretended;
#endif
            try
            {
                if (NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost() is not { } cost) return false;
                return cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable || cost.Roaming;
            }
            // Ohne Auskunft gilt die Verbindung als frei.
            catch (Exception) { return false; }
        }
    }

    public static bool Large(Track track) => track.Bitrate > Threshold || track.Format is "FLAC" or "ALAC" or "WAV" or "AIFF"
        || Path.GetExtension(track.File ?? "").ToLowerInvariant() is ".flac" or ".wav" or ".aif" or ".aiff";
}
