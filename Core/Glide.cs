namespace JellycloudMusic.Core;

// Eine Radfahrt: von der jetzigen Stelle weich zum Ziel, je Bild eine neue Stelle.
public sealed class Glide
{
    // Die zuletzt geschriebenen Stellen; was davon abweicht, hat jemand anderes verschoben.
    private readonly Queue<double> written = new();

    public double Target { get; set; }
    public double Current { get; private set; }

    public Glide(double from)
    {
        Current = Target = from;
        written.Enqueue(from);
    }

    // seen ist, wo die Fläche gerade steht, max, wie weit sie reicht, elapsed die Zeit seit dem letzten Bild in ms.
    public double Step(double seen, double max, double elapsed, out bool arrived)
    {
        // Lange Listen schätzen ihre Höhe beim Scrollen neu und verschieben dabei selbst die Stelle, ohne dass sich das
        // Bild bewegt. Das geht die Fahrt mit, sonst schriebe sie die alte Stelle zurück und die Liste spränge. Eine
        // Stelle von eben ist keine Verschiebung: Die Fläche kommt nur noch nicht hinterher.
        if (!written.Any(w => Math.Abs(w - seen) < 1.5))
        {
            Target += seen - Current;
            Current = seen;
            written.Clear();
        }
        var goal = Math.Clamp(Target, 0, Math.Max(0, max));
        Current += (goal - Current) * (1 - Math.Exp(-elapsed / 70));
        arrived = Math.Abs(goal - Current) < 0.6;
        if (arrived) Current = goal;
        written.Enqueue(Current);
        while (written.Count > 16) written.Dequeue();
        return Current;
    }
}
