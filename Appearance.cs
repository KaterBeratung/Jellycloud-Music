using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace JellycloudMusic;

// Die vier Designs des Jellycloud Players und wählbare Akzentfarben.
public sealed partial class MainWindow
{
    private sealed record Palette(string Name, uint Page, uint Side, uint Bar, uint Muted);
    private static readonly Palette[] Palettes =
    [
        new("Midnight", 0x08080A, 0x101012, 0x161618, 0xA1A1A8),
        new("Graphite", 0x131314, 0x19191B, 0x1E1E21, 0xA0A0A8),
        new("AMOLED", 0x000000, 0x060607, 0x0E0E10, 0x9B9BA3),
        new("Midnight Blue", 0x0C1426, 0x0F1829, 0x142036, 0xA3AEC4)
    ];
    private static readonly (string Name, uint Color)[] Accents =
    [
        ("Lavendel", 0xCBC2FF), ("Blau", 0x9CC7FF), ("Grün", 0x9BE3B0),
        ("Rosa", 0xFFB3CF), ("Orange", 0xFFC38A), ("Silber", 0xE8E8EE)
    ];

    private static Color Rgb(uint value, byte alpha = 255) =>
        Color.FromArgb(alpha, (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    private static void Paint(string key, Color color) =>
        ((SolidColorBrush)Application.Current.Resources[key]).Color = color;

    // Die Windows-Vorlage zeichnet den Ring eines Reglergriffs 2 px über den Griff hinaus. Je nach Skalierung wird
    // dieser Überstand abgeschnitten und der Punkt eckig. Hier ist der Ring genau so groß wie der Griff (App.xaml).
    private static void RoundThumb(Slider slider) => slider.SizeChanged += (_, _) =>
    {
        if (Descendant<Thumb>(slider) is not { } thumb) return;
        thumb.ApplyTemplate();
        if (Descendant<Border>(thumb) is { } ring) ring.Margin = new Thickness(0);
        // Die gefüllte Spur reicht dafür unter den Griff, sonst blitzt vor dem Kreis eine Lücke durch.
        if (VisualTreeHelper.GetParent(thumb) is Panel track
            && track.Children.OfType<Rectangle>().FirstOrDefault(r => r.Name == "HorizontalDecreaseRect") is { } filled)
            filled.Margin = new Thickness(0, 0, -4, 0);
    };

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref uint value, int size);

    // Windows zeichnet über der Titelleiste einen eigenen Rahmen, ohne Vorgabe fast weiß (#F3F3F3), auch bei dunklem
    // Windows-Design. Zu sehen ist er, sobald man das maximierte Fenster anzieht. TitleBar.PreferredTheme allein
    // ändert daran nichts, erst die beiden Angaben an die Fensterverwaltung.
    private void PaintFrame(uint page)
    {
        var window = WinRT.Interop.WindowNative.GetWindowHandle(this);
        // 20: dunkles Fenster.
        var dark = 1u;
        DwmSetWindowAttribute(window, 20, ref dark, sizeof(uint));
        // 35: Farbe der Titelleiste, erst ab Windows 11. COLORREF zählt Blau, Grün, Rot.
        var color = (page & 0xFF) << 16 | page & 0xFF00 | page >> 16;
        DwmSetWindowAttribute(window, 35, ref color, sizeof(uint));
    }

    private void ApplyAppearance()
    {
        var palette = Palettes.FirstOrDefault(p => p.Name == settings.Theme) ?? Palettes[0];
        PaintFrame(palette.Page);
        Paint("PageBrush", Rgb(palette.Page));
        Paint("SideBrush", Rgb(palette.Side));
        Paint("BarBrush", Rgb(palette.Bar));
        Paint("Muted", Rgb(palette.Muted));

        var accent = Accents.FirstOrDefault(a => a.Name == settings.Accent);
        var color = Rgb(accent.Name == null ? Accents[0].Color : accent.Color);
        foreach (var key in new[]
        {
            "Accent", "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed",
            "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed",
            "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchFillOnPressed",
            "ListViewItemSelectionIndicatorBrush", "TextControlBorderBrushFocused",
            "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
            "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillCheckedPressed",
            "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPressed",
            // Sonst blieben diese in der Akzentfarbe von Windows: Links, Auswahl in Listenfeldern, Markierung, Ladekreise.
            "HyperlinkButtonForeground", "HyperlinkButtonForegroundPointerOver", "HyperlinkButtonForegroundPressed",
            "ComboBoxItemPillFillBrush", "ToggleSwitchStrokeOn", "ToggleSwitchStrokeOnPointerOver", "ToggleSwitchStrokeOnPressed",
            "TextControlSelectionHighlightColor", "ProgressRingForegroundThemeBrush", "ProgressBarForeground"
        }) Paint(key, color);

        ShadeTop.Color = Rgb(palette.Page, 0x76);
        ShadeMiddle.Color = Rgb(palette.Page, 0xD0);
        ShadeBottom.Color = Rgb(palette.Page);
        ShadeLeft.Color = Rgb(palette.Page, 0xAC);
        ShadeRight.Color = Rgb(palette.Page, 0x17);
        Backdrop.Visibility = V(settings.CoverBackground);
    }
}
