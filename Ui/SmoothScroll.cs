using System.Diagnostics;
using System.Runtime.CompilerServices;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Das Mausrad gleitet, statt in Stufen zu springen. Touchpads bleiben bei Windows, die sind schon weich.
public static class SmoothScroll
{
    private sealed class State
    {
        public Glide Glide = new(0);
        public long Last;
        public EventHandler<object>? Frame;
    }

    private static readonly ConditionalWeakTable<ScrollViewer, State> states = new();
    private static readonly ConditionalWeakTable<FrameworkElement, object> hooked = new();
    private static long fine = -1000;

    public static void Attach(ScrollViewer scroll)
    {
        if (states.TryGetValue(scroll, out _)) return;
        var state = states.GetOrCreateValue(scroll);
        // Am ScrollViewer selbst wäre es zu spät, am Inhalt zu eng: Über Lücken zwischen Kacheln, neben den Zeilen
        // oder im Kopfbereich geht das Rad am Inhalt vorbei. Dann scrollte Windows selbst, während die laufende Fahrt
        // weiter ihre Stelle schrieb, und die Liste sprang zurück. Die Wurzel der Vorlage liegt um alles herum.
        void Hook()
        {
            if (VisualTreeHelper.GetChildrenCount(scroll) == 0
                || VisualTreeHelper.GetChild(scroll, 0) is not FrameworkElement root || hooked.TryGetValue(root, out _)) return;
            hooked.Add(root, root);
            // Ohne Hintergrund gäbe es dort, wo nichts steht, gar kein Ziel für das Rad.
            scroll.Background ??= new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
            root.PointerWheelChanged += (_, e) => { if (!e.Handled && Wheel(scroll, e)) e.Handled = true; };
        }
        scroll.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => { Stop(state); Hook(); });
        // Die Vorlage gibt es erst, wenn die Fläche einmal zu sehen war.
        scroll.Loaded += (_, _) => Hook();
        scroll.SizeChanged += (_, _) => Hook();
        // Wer die Leiste selbst anfasst oder das Touchpad benutzt, hat Vorrang.
        scroll.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Stop(state)), true);
        scroll.DirectManipulationStarted += (_, _) => Stop(state);
        Hook();
    }

    // Gibt an, ob das Rad hier etwas bewegt. Am Anschlag darf die Seite darum herum weiterscrollen.
    public static bool Wheel(ScrollViewer scroll, PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(scroll).Properties;
        var delta = wheel.MouseWheelDelta;
        if (wheel.IsHorizontalMouseWheel || e.KeyModifiers != Windows.System.VirtualKeyModifiers.None || delta == 0)
            return false;
        var state = states.GetOrCreateValue(scroll);
        // Krumme Werte kommen vom Touchpad oder von feinen Rädern, die scrollt Windows selbst; eine laufende Fahrt darf
        // ihm nicht dazwischenschreiben. Dazwischen liefern sie auch glatte 120: Die gehören zur selben Bewegung.
        if (delta % 120 != 0) fine = Environment.TickCount64;
        if (Environment.TickCount64 - fine < 500) { Stop(state); return false; }
        var from = state.Frame != null ? state.Glide.Target : scroll.VerticalOffset;
        var target = Math.Clamp(from - delta * 1.15, 0, scroll.ScrollableHeight);
        // Solange die Fahrt zum Anschlag noch läuft, gehört das Rad weiter ihr, sonst funkt Windows dazwischen.
        if (Math.Abs(target - from) < 0.5) return state.Frame != null;
        if (state.Frame != null) { state.Glide.Target = target; return true; }
        state.Glide = new(scroll.VerticalOffset) { Target = target };
        state.Last = Stopwatch.GetTimestamp();
        state.Frame = (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = Math.Min(50, (now - state.Last) * 1000.0 / Stopwatch.Frequency);
            state.Last = now;
            var next = state.Glide.Step(scroll.VerticalOffset, scroll.ScrollableHeight, elapsed, out var arrived);
            if (arrived) Stop(state);
            scroll.ChangeView(null, next, null, true);
        };
        CompositionTarget.Rendering += state.Frame;
        return true;
    }

    private static void Stop(State state)
    {
        if (state.Frame == null) return;
        CompositionTarget.Rendering -= state.Frame;
        state.Frame = null;
    }

    public static void Stop(ScrollViewer scroll)
    {
        if (states.TryGetValue(scroll, out var state)) Stop(state);
    }
}
