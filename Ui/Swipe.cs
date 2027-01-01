using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace JellycloudMusic;

// Zwei Finger seitwärts über dem Titel in der Leiste: nach links der nächste, nach rechts der vorige.
public sealed partial class MainWindow
{
    // So weit muss gewischt werden; ein Touchpad schickt dafür viele kleine Drehungen.
    private const double SwipeStep = 240;
    private double swiped;
    private bool swipeDone;
    private DispatcherTimer? swipeRest;

    private void BarSwipe(object sender, PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(NowBlock).Properties;
        if (!wheel.IsHorizontalMouseWheel) return;
        e.Handled = true;
        Swipe(wheel.MouseWheelDelta);
    }

    private void Swipe(int delta)
    {
        if (swipeRest == null)
        {
            swipeRest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            swipeRest.Tick += (_, _) =>
            {
                swipeRest.Stop();
                // Zu kurz gewischt: Der Text gleitet zurück.
                if (!swipeDone && swiped != 0) Motion.Enter(NowText, 0, 180, (float)Lean(swiped), fade: false);
                swiped = 0;
                swipeDone = false;
            };
        }
        // Erst wenn das Touchpad ruht, zählt die nächste Geste; der Nachlauf springt nicht weiter.
        swipeRest.Stop();
        swipeRest.Start();
        if (swipeDone || !NextButton.IsEnabled) return;
        swiped += delta;
        if (Math.Abs(swiped) < SwipeStep) { Motion.Shift(NowText, (float)Lean(swiped)); return; }
        swipeDone = true;
        var step = Math.Sign(swiped);
        // Wischen meint immer den Nachbarn in der Warteschlange, nie den Anfang des laufenden Titels.
        BarSkip(step, title: true);
        // Der neue Titel kommt von der Seite, zu der er gehört.
        Motion.Enter(NowText, 0, 260, step * 32);
    }

    // Der Text geht mit den Fingern mit, aber nur ein Stück.
    private static double Lean(double travelled) => -Math.Clamp(travelled / SwipeStep, -1, 1) * 28;
}