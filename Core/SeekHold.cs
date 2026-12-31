namespace JellycloudMusic.Core;

// Nach dem Spulen kann ein Player noch einmal die alte Stelle melden, bevor er fertig ist (so unter iOS
// beobachtet). Bis dahin gilt für die Leiste die gewählte, höchstens drei Sekunden lang.
public sealed class SeekHold
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
    private double to;
    private DateTime until;

    public void Start(double target, DateTime now) => (to, until) = (target, now + Limit);
    // Fertig ist der Sprung erst, wenn der Player auch dort steht; sonst war es ein früherer.
    public void Done(double reported) { if (Math.Abs(reported - to) < 2) until = default; }
    public void Reset() => until = default;
    public double Shown(double reported, DateTime now) => now < until ? to : reported;
}
