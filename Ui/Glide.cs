using System.Diagnostics;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private Glide ownGlide = null!, remoteGlide = null!;

    // Die Lautstärkeregler gleiten wie in Apple Music: Springt der Wert (Taste, Rad, Klick, anderes Gerät),
    // laufen Füllung und Griff weich nach. Der Wert selbst gilt sofort, nur die Anzeige folgt.
    // Beim Ziehen und ohne Windows-Animationen steht der Regler wie immer gleich dort.
    private sealed class Glide
    {
        private readonly Slider slider;
        private readonly Spring shown = new();
        private readonly Stopwatch clock = new();
        private bool running, dragging;
        private double? pressed;

        public Glide(Slider slider)
        {
            this.slider = slider;
            shown.Jump(Share());
            slider.ValueChanged += (_, _) => Follow();
            // Der Regler behandelt die Zeiger-Ereignisse selbst, deshalb auch die schon erledigten annehmen.
            slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
                pressed = e.GetCurrentPoint(slider).Position.X), true);
            slider.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
            {
                if (dragging || !e.Pointer.IsInContact) return;
                var at = e.GetCurrentPoint(slider).Position.X;
                // Ein Klick wackelt um ein paar Pixel, erst darüber ist es Ziehen.
                if (Math.Abs(at - (pressed ??= at)) <= 3) return;
                dragging = true;
                Snap();
            }), true);
            foreach (var ended in new[] { UIElement.PointerReleasedEvent, UIElement.PointerCanceledEvent, UIElement.PointerCaptureLostEvent })
                slider.AddHandler(ended, new PointerEventHandler((_, _) => { pressed = null; dragging = false; }), true);
        }

        private double Share() => slider.Maximum > slider.Minimum
            ? (slider.Value - slider.Minimum) / (slider.Maximum - slider.Minimum) : 0;

        // Ist der Regler oder etwas um ihn herum ausgeblendet, gibt es nichts zu bewegen.
        private bool Seen()
        {
            if (!slider.IsLoaded || slider.ActualWidth <= 0) return false;
            for (DependencyObject? at = slider; at != null; at = VisualTreeHelper.GetParent(at))
                if (at is UIElement { Visibility: Visibility.Collapsed }) return false;
            return true;
        }

        private void Follow()
        {
            if (dragging || !Motion.On || !Seen()) { Snap(); return; }
            shown.Aim(Share());
            if (running) return;
            running = true;
            clock.Restart();
            CompositionTarget.Rendering += Frame;
        }

        // Sofort an die richtige Stelle, ohne Bewegung.
        public void Snap()
        {
            shown.Jump(Share());
            if (!running) return;
            Stop();
            Draw();
        }

        private void Stop()
        {
            running = false;
            CompositionTarget.Rendering -= Frame;
        }

        private void Frame(object? sender, object e)
        {
            if (!Seen()) { Snap(); return; }
            var seconds = clock.Elapsed.TotalSeconds;
            clock.Restart();
            shown.Step(seconds);
            Draw();
            if (shown.Resting) Stop();
        }

        // Die gefüllte Spur der Windows-Vorlage trägt den Griff; ihre Breite rechnet der Regler selbst genauso.
        private void Draw()
        {
            if (Descendant<Thumb>(slider) is not { } thumb || VisualTreeHelper.GetParent(thumb) is not Panel track
                || track.Children.OfType<Rectangle>().FirstOrDefault(r => r.Name == "HorizontalDecreaseRect") is not { } filled) return;
            filled.Width = Math.Clamp(shown.Value, 0, 1) * Math.Max(0, slider.ActualWidth - thumb.ActualWidth);
        }
    }
}
