using System.Diagnostics;
using System.Runtime.CompilerServices;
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
        public double Target, Current;
        public long Last;
        public EventHandler<object>? Frame;
    }

    private static readonly ConditionalWeakTable<ScrollViewer, State> states = new();
    private static readonly ConditionalWeakTable<FrameworkElement, object> hooked = new();

    public static void Attach(ScrollViewer scroll)
    {
        if (states.TryGetValue(scroll, out _)) return;
        var state = states.GetOrCreateValue(scroll);
        // Der Inhalt muss das Rad abfangen, am ScrollViewer selbst wäre es zu spät. Er wechselt je nach Seite.
        void Hook()
        {
            Stop(state);
            if (scroll.Content is not FrameworkElement content || hooked.TryGetValue(content, out _)) return;
            hooked.Add(content, content);
            // Ohne Hintergrund gingen die Lücken zwischen den Elementen am Inhalt vorbei.
            if (content is Panel { Background: null } panel)
                panel.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
            content.PointerWheelChanged += (_, e) => { if (!e.Handled && Wheel(scroll, e)) e.Handled = true; };
        }
        scroll.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => Hook());
        scroll.Loaded += (_, _) => Hook();
        // Wer die Leiste selbst anfasst, hat Vorrang.
        scroll.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Stop(state)), true);
        Hook();
    }

    // Gibt an, ob das Rad hier etwas bewegt. Am Anschlag darf die Seite darum herum weiterscrollen.
    public static bool Wheel(ScrollViewer scroll, PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(scroll).Properties;
        var delta = wheel.MouseWheelDelta;
        if (wheel.IsHorizontalMouseWheel || e.KeyModifiers != Windows.System.VirtualKeyModifiers.None
            || delta == 0 || delta % 120 != 0) return false;
        var state = states.GetOrCreateValue(scroll);
        var from = state.Frame != null ? state.Target : scroll.VerticalOffset;
        var target = Math.Clamp(from - delta * 1.15, 0, scroll.ScrollableHeight);
        if (Math.Abs(target - from) < 0.5) return false;
        state.Target = target;
        if (state.Frame != null) return true;
        state.Current = scroll.VerticalOffset;
        state.Last = Stopwatch.GetTimestamp();
        state.Frame = (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = Math.Min(50, (now - state.Last) * 1000.0 / Stopwatch.Frequency);
            state.Last = now;
            var goal = Math.Min(state.Target, scroll.ScrollableHeight);
            state.Current += (goal - state.Current) * (1 - Math.Exp(-elapsed / 70));
            if (Math.Abs(goal - state.Current) < 0.6) { state.Current = goal; Stop(state); }
            scroll.ChangeView(null, state.Current, null, true);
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
