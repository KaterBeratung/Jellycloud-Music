using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Alle Bewegungen an einer Stelle: kurz, weich auslaufend und überall gleich.
// Wer in Windows die Animationen abschaltet, bekommt keine.
public static class Motion
{
    private static readonly Windows.UI.ViewManagement.UISettings Preferences = new();
    public static bool On => Preferences.AnimationsEnabled;

    private static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);

    private static CompositionEasingFunction Ease(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(.2f, 0), new Vector2(0, 1));

    private static Visual Centered(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StartAnimation("CenterPoint",
            visual.Compositor.CreateExpressionAnimation("Vector3(this.Target.Size.X * 0.5, this.Target.Size.Y * 0.5, 0)"));
        return visual;
    }

    private static ScalarKeyFrameAnimation Value(Compositor compositor, float to, int milliseconds, float? from = null)
    {
        var animation = compositor.CreateScalarKeyFrameAnimation();
        if (from is { } start) animation.InsertKeyFrame(0, start);
        animation.InsertKeyFrame(1, to, Ease(compositor));
        animation.Duration = Ms(milliseconds);
        return animation;
    }

    // Wachsen oder schrumpfen um die Mitte.
    public static void Scale(UIElement element, float to, int milliseconds = 170)
    {
        if (!On) return;
        var visual = Centered(element);
        var grow = visual.Compositor.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(1, new Vector3(to, to, 1), Ease(visual.Compositor));
        grow.Duration = Ms(milliseconds);
        visual.StartAnimation("Scale", grow);
    }

    // Kurzer Sprung als Antwort auf einen Klick, etwa beim Herz.
    public static void Pop(UIElement element)
    {
        if (!On) return;
        var visual = Centered(element);
        var bounce = visual.Compositor.CreateVector3KeyFrameAnimation();
        bounce.InsertKeyFrame(0, Vector3.One);
        bounce.InsertKeyFrame(.4f, new Vector3(1.32f, 1.32f, 1), Ease(visual.Compositor));
        bounce.InsertKeyFrame(1, Vector3.One, Ease(visual.Compositor));
        bounce.Duration = Ms(340);
        visual.StartAnimation("Scale", bounce);
    }

    // Seitlich versetzt, solange eine Geste daran zieht.
    public static void Shift(UIElement element, float x)
    {
        if (!On) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Translation.X");
        visual.Properties.InsertVector3("Translation", new Vector3(x, 0, 0));
    }

    // Einmaliges Hereingleiten beim Wechseln von Seite, Reiter oder Titel.
    public static void Enter(UIElement element, float fromY = 14, int milliseconds = 260, float fromX = 0, bool fade = true)
    {
        if (!On) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StartAnimation("Translation.X", Value(visual.Compositor, 0, milliseconds, fromX));
        visual.StartAnimation("Translation.Y", Value(visual.Compositor, 0, milliseconds, fromY));
        if (fade) visual.StartAnimation("Opacity", Value(visual.Compositor, 1, milliseconds, 0));
    }

    public static void FadeIn(UIElement element, int milliseconds = 280)
    {
        if (!On) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StartAnimation("Opacity", Value(visual.Compositor, 1, milliseconds, 0));
    }

    // Wieder ganz sichtbar, etwa wenn ein Bild wiederverwendet wird, das noch auf sein Laden wartete.
    public static void Settle(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.Opacity = 1;
    }

    // Bilder aus dem Netz sind erst nach dem Laden da. Bis dahin bleiben sie unsichtbar und blenden
    // dann ein. Erst beim Fertigwerden anzufangen hieße: kurz sichtbar, weg, wieder da.
    public static void Arrive(Image image)
    {
        if (!On) return;
        var visual = ElementCompositionPreview.GetElementVisual(image);
        visual.Opacity = 0;
        var timer = image.DispatcherQueue.CreateTimer();
        var waiting = true;
        void Done()
        {
            if (!waiting) return;
            waiting = false;
            timer.Stop();
            if (visual.Opacity > 0) return;
            visual.Opacity = 1;
            FadeIn(image);
        }
        RoutedEventHandler? opened = null;
        ExceptionRoutedEventHandler? failed = null;
        opened = (_, _) => { image.ImageOpened -= opened; image.ImageFailed -= failed; Done(); };
        failed = (_, _) => { image.ImageOpened -= opened; image.ImageFailed -= failed; Done(); };
        image.ImageOpened += opened;
        image.ImageFailed += failed;
        // Meldet Windows nichts, bleibt das Bild trotzdem nicht für immer unsichtbar.
        timer.Interval = TimeSpan.FromSeconds(6);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => Done();
        timer.Start();
    }

    // Für Dinge, die ein- und ausgeblendet werden: Meldungen, Zurück-Knopf, Leisten.
    public static void Appear(UIElement element, float fromY = 10)
    {
        if (!On) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var compositor = ElementCompositionPreview.GetElementVisual(element).Compositor;
        var show = compositor.CreateAnimationGroup();
        var fade = Value(compositor, 1, 220, 0);
        fade.Target = "Opacity";
        var rise = Value(compositor, 0, 260, fromY);
        rise.Target = "Translation.Y";
        show.Add(fade);
        show.Add(rise);
        var hide = Value(compositor, 0, 140);
        hide.Target = "Opacity";
        ElementCompositionPreview.SetImplicitShowAnimation(element, show);
        ElementCompositionPreview.SetImplicitHideAnimation(element, hide);
    }

    // Knöpfe wachsen beim Überfahren leicht und geben beim Drücken nach.
    public static T Press<T>(this T control, float hover = 1.06f, float pressed = .94f) where T : Control
    {
        control.PointerEntered += (_, _) => { if (control.IsEnabled) Scale(control, hover); };
        control.PointerExited += (_, _) => Scale(control, 1);
        control.PointerCanceled += (_, _) => Scale(control, 1);
        control.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Scale(control, pressed, 90)), true);
        control.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) =>
        {
            var at = e.GetCurrentPoint(control).Position;
            var inside = at.X >= 0 && at.Y >= 0 && at.X <= control.ActualWidth && at.Y <= control.ActualHeight;
            Scale(control, inside ? hover : 1);
        }), true);
        return control;
    }

    // Weiches Überblenden statt harten Umschaltens.
    // Achtung: Ein Element mit OpacityTransition darf danach nicht mehr bewegt werden, Windows bricht dann ab.
    public static void Soft(UIElement element, int milliseconds = 180)
    {
        if (On) element.OpacityTransition = new ScalarTransition { Duration = Ms(milliseconds) };
    }

    public static void SoftBackground(Panel panel)
    {
        if (On) panel.BackgroundTransition = new BrushTransition { Duration = Ms(160) };
    }

    // Der Play-Knopf auf einem Cover erscheint und springt dabei auf seine Größe.
    public static void Reveal(UIElement element, bool show)
    {
        var shown = element.Opacity > 0;
        element.Opacity = show ? 1 : 0;
        if (!On || !show || shown) return;
        var visual = Centered(element);
        var grow = visual.Compositor.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(0, new Vector3(.6f, .6f, 1));
        grow.InsertKeyFrame(1, Vector3.One, Ease(visual.Compositor));
        grow.Duration = Ms(240);
        visual.StartAnimation("Scale", grow);
    }
}

// Welche festen Teile des Fensters sich bewegen.
public sealed partial class MainWindow
{
    private void InitMotion()
    {
        foreach (var button in new Control[] { PreviousButton, NextButton, ToggleButton, MuteButton, CurrentMore, CollapseButton, BackBar,
            HeroOpen, HeroNext, ShuffleAll, NewList, DetailMenu, Order, SettingsButton, Menu, Dismiss, ExpandButton })
            button.Press(1.08f, .92f);

        // In der Seitenleiste bewegt sich nur das Symbol, damit die Auswahlfläche ruhig bleibt.
        foreach (var button in Tabs.Children.OfType<Button>())
        {
            if (button.Content is not StackPanel { Children: [FontIcon icon, ..] }) continue;
            button.PointerEntered += (_, _) => Motion.Scale(icon, 1.18f);
            button.PointerExited += (_, _) => Motion.Scale(icon, 1);
            button.Click += (_, _) => Motion.Pop(icon);
        }

        // In Listen wächst das Play-Zeichen der Zeile unter dem Zeiger.
        foreach (var list in new ListViewBase[] { Songs, QueueList })
            list.ContainerContentChanging += (_, e) =>
            {
                if (e.ItemContainer is not { Tag: null } row) return;
                row.Tag = "motion";
                // Auch die kleinen Knöpfe am Zeilenende reagieren; die Zustandsknöpfe tun das von selbst.
                if (row.ContentTemplateRoot is Grid line)
                    foreach (var buttons in line.Children.OfType<StackPanel>())
                        foreach (var button in buttons.Children.OfType<Button>())
                            if (button is not StateButton) button.Press(1.14f, .9f);
                row.PointerEntered += (_, _) => PlayBadge.Lift(row, true);
                row.PointerExited += (_, _) => PlayBadge.Lift(row, false);
                row.PointerCanceled += (_, _) => PlayBadge.Lift(row, false);
            };

        Hover.Card(HeroArt, HeroArt);

        ViewPane.ViewChanged += (_, _) => ShowPin();
        SettingsPane.ViewChanged += (_, _) => ShowPin();
        var watching = false;
        Songs.SizeChanged += (_, _) =>
        {
            if (watching || Descendant<ScrollViewer>(Songs) is not { } inner) return;
            watching = true;
            inner.ViewChanged += (_, _) => ShowPin();
        };
        PinnedPlay.Press(1.1f, .92f);
        Motion.Appear(Pinned, 0);
        Motion.Appear(Alert, 16);
        Motion.Appear(BackBar, 0);
        Motion.Appear(LyricsTools, 14);
        Motion.Soft(ExpandHint);
        Motion.Scale(ExpandGlyph, .6f, 1);
    }
}