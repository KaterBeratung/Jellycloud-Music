namespace JellycloudMusic.Core;

// Kritisch gedämpfte Feder, dieselbe wie unter iOS (.smooth(duration: 0.3)). Sie rechnet die Bewegung
// genau aus, deshalb ist die Bildrate egal. Werte sind Anteile von 0 bis 1.
public sealed class Spring(double duration = .3)
{
    private readonly double omega = 2 * Math.PI / duration;
    private double speed;

    public double Value { get; private set; }
    public double Target { get; private set; }
    public bool Resting => Value == Target && speed == 0;

    // Ohne Bewegung dorthin.
    public void Jump(double to) { Value = Target = to; speed = 0; }

    // Neues Ziel; eine laufende Bewegung geht mit ihrem Schwung weiter.
    public void Aim(double to) => Target = to;

    public void Step(double seconds)
    {
        if (Resting || seconds <= 0) return;
        var off = Value - Target;
        var pull = speed + omega * off;
        var fade = Math.Exp(-omega * seconds);
        off = (off + pull * seconds) * fade;
        speed = (speed - omega * pull * seconds) * fade;
        Value = Target + off;
        // Weniger als ein Zehntel Pixel: angekommen.
        if (Math.Abs(off) < .0005 && Math.Abs(speed) < .01) Jump(Target);
    }
}
