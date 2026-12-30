using System.Globalization;

namespace JellycloudMusic.Core;

// Titel überblenden: wie lang die Blende ist und wie laut beide Titel darin sind.
public static class Fade
{
    public const double Longest = 5, Step = 0.5;

    // Gespeichert wird in halben Sekunden; 0 heißt aus.
    public static double Clean(double seconds) =>
        double.IsFinite(seconds) ? Math.Clamp(Math.Round(seconds / Step, MidpointRounding.AwayFromZero) * Step, 0, Longest) : 0;

    public static string Label(double seconds) =>
        seconds <= 0 ? "Aus" : seconds.ToString("0.#", CultureInfo.GetCultureInfo("de-DE")) + " s";

    // Titel, die kürzer als die doppelte Blende sind, wechseln wie bisher.
    public static bool Fits(double fade, double duration) => fade > 0 && duration >= 2 * fade;

    // Gleiche Leistung: Beide Anteile zusammen klingen über die ganze Blende gleich laut. t läuft von 0 bis 1.
    public static (double Old, double New) Gains(double t)
    {
        var angle = (double.IsNaN(t) ? 1 : Math.Clamp(t, 0, 1)) * Math.PI / 2;
        return (Math.Cos(angle), Math.Sin(angle));
    }
}
