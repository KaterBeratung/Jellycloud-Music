using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Der große Player füllt das ganze Fenster: Seitenleiste und Player-Leiste weichen, deren Regler stehen solange unter
// dem Cover. Es gibt sie also nur einmal, und hier wie auf einem anderen Gerät sieht alles gleich aus.
public sealed partial class MainWindow
{
    private bool docked;
    // Schmal ist nur Platz für Cover oder Liste; das hier wählt die Liste.
    private bool bigPanel;

    private bool NarrowBig => Root.ActualWidth < 860;

    // Die Regler ziehen aus der Leiste in den großen Player und wieder zurück.
    private void Dock(bool big)
    {
        if (docked == big) return;
        docked = big;
        NavShell.Visibility = BarShell.Visibility = V(!big);
        HideExpandHint(this, new RoutedEventArgs());
        static void Move(FrameworkElement part, Panel to, int at = -1)
        {
            ((Panel)part.Parent).Children.Remove(part);
            if (at < 0) to.Children.Add(part);
            else to.Children.Insert(at, part);
        }
        if (big)
        {
            // Über die Zeile mit den Knöpfen.
            foreach (var part in new FrameworkElement[] { ProgressBlock, Transport, SoundPanel }) Move(part, BigControls, BigControls.Children.Count - 1);
            foreach (var part in new FrameworkElement[] { CurrentServer, CurrentHeart, DevicesButton, QueueButton, CurrentMore }) Move(part, BigActions);
        }
        else
        {
            Move(Transport, PlayerBar, 1);
            Move(ProgressBlock, PlayerBar, 2);
            foreach (var part in new FrameworkElement[] { QueueButton, DevicesButton, SoundPanel }) Move(part, ExtraBlock);
            foreach (var part in new FrameworkElement[] { CurrentServer, CurrentHeart, CurrentMore }) Move(part, NowBlock);
            QueueButton.IsActive = false;
        }
        foreach (var button in new[] { PreviousButton, NextButton })
        {
            button.Width = button.Height = big ? 52 : 40;
            button.CornerRadius = new CornerRadius(big ? 26 : 20);
            ((FontIcon)button.Content).FontSize = big ? 22 : 20;
        }
        ToggleButton.Width = ToggleButton.Height = big ? 64 : 44;
        ToggleButton.CornerRadius = new CornerRadius(big ? 32 : 22);
        PlayIcon.FontSize = big ? 24 : 20;
        SoundPanel.HorizontalAlignment = big ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        SoundPanel.Margin = new Thickness(big ? 32 : 0, 0, big ? 32 : 0, 0);
        PlaceNotice();
        UpdateHeart();
    }

    // Wie sich Cover, Liste und Regler den Platz teilen. Nach jeder neuen Fensterbreite und wenn ein Video kommt.
    private void ArrangeBig()
    {
        if (!docked) return;
        var narrow = NarrowBig;
        var video = VideoBox.Visibility == Visibility.Visible;
        var list = narrow && bigPanel && !video;
        BigArt.Visibility = BigInfo.Visibility = SoundPanel.Visibility = V(!list);
        DetailPanel.Visibility = V(!narrow || list);
        // Breit stehen beide nebeneinander. Schmal steht die Liste über den Reglern.
        Grid.SetColumnSpan(LargeArt, narrow ? 2 : 1);
        Grid.SetRow(LargeArt, list ? 1 : 0);
        Grid.SetRowSpan(LargeArt, list ? 1 : 2);
        Grid.SetColumn(DetailPanel, narrow ? 0 : 1);
        Grid.SetColumnSpan(DetailPanel, narrow ? 2 : 1);
        Grid.SetRowSpan(DetailPanel, list ? 1 : 2);
        // Ein Video braucht Breite: Es bekommt den größeren Teil, schmal steht es allein.
        Expanded.ColumnDefinitions[0].Width = new GridLength(video ? 15 : 9, GridUnitType.Star);
        Expanded.ColumnDefinitions[1].Width = new GridLength(video ? 9 : 11, GridUnitType.Star);
        // Steht die Liste daneben, braucht es keinen Knopf dafür.
        QueueButton.Visibility = V(narrow && !video);
        QueueButton.IsActive = list;
        CurrentMore.Visibility = Shuffle.Visibility = Repeat.Visibility = Visibility.Visible;
        SoundPanel.Width = double.NaN;
        Transport.Spacing = Root.ActualWidth < 560 ? 6 : 16;
        // Schmal reicht das Videobild bis an den Rand, der Knopf zum Verkleinern bleibt darüber frei.
        VideoBox.Margin = new Thickness(0, narrow ? 44 : 0, 0, 0);
        SizeArt();
        // Wo die Teile nun stehen, ist erst nach dem Umbau bekannt.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, PlaceNotice);
    }

    private void SizeBig(object sender, SizeChangedEventArgs e) { SizeArt(); PlaceNotice(); }

    // Die Meldung steht unten mittig: über der Leiste, im großen Player unter der Liste, so dass sie weder Regler
    // noch Knöpfe verdeckt.
    private void PlaceNotice()
    {
        var width = Root.ActualWidth;
        Alert.MaxWidth = docked || width < 760 ? 640 : Math.Min(640, width - 2 * (NavShell.Width + 8) - 24);
        // Sonst rückt sie über die Leiste der Auswahl.
        var margin = new Thickness(20, 0, 20, selecting ? 78 : 14);
        if (docked && Alert.Visibility == Visibility.Visible)
        {
            double Left(FrameworkElement part) => part.TransformToVisual(Root).TransformPoint(new(0, 0)).X;
            double FromBottom(FrameworkElement part) =>
                Math.Max(14, Expanded.ActualHeight - part.TransformToVisual(Expanded).TransformPoint(new(0, 0)).Y + 8);
            // Die Knöpfe unter dem Liedtext, schmal außerdem Titel und Regler, bleiben darunter frei.
            var below = DetailPanel.Visibility == Visibility.Visible && LyricsTools.Visibility == Visibility.Visible ? LyricsTools
                : !NarrowBig ? null : BigInfo.Visibility == Visibility.Visible ? BigInfo : (FrameworkElement)BigControls;
            if (below is { ActualHeight: > 0 }) margin.Bottom = FromBottom(below);
            // Breit mittig unter der Liste: Links stehen die Regler bis ganz unten.
            if (!NarrowBig && DetailPanel.ActualWidth > 0)
            {
                margin.Left = Left(DetailPanel);
                margin.Right = Math.Max(20, width - margin.Left - DetailPanel.ActualWidth);
            }
        }
        Alert.Margin = margin;
    }

    // Das Cover nimmt, was Angaben und Regler darunter übrig lassen.
    private void SizeArt()
    {
        var width = Expanded.ActualWidth - Expanded.Padding.Left - Expanded.Padding.Right;
        var height = Expanded.ActualHeight - Expanded.Padding.Top - Expanded.Padding.Bottom;
        if (!docked || width <= 0 || height <= 0) return;
        var video = VideoBox.Visibility == Visibility.Visible;
        var column = NarrowBig ? width : (width - Expanded.ColumnSpacing) * (video ? 15d / 24 : 9d / 20);
        var rest = BigInfo.ActualHeight + BigControls.ActualHeight + 2 * LargeArt.RowSpacing;
        var side = Math.Round(Math.Clamp(Math.Min(column, height - rest), 80, 560));
        if (BigFrame.Width != side) BigFrame.Width = BigFrame.Height = side;
        var controls = Math.Round(Math.Min(column, Math.Max(side, 420)));
        if (BigControls.Width != controls) BigControls.Width = controls;
        var picture = Math.Round(Math.Min(column * 9 / 16, Math.Max(120, height - rest - VideoBox.Margin.Top)));
        if (VideoBox.Height != picture) VideoBox.Height = picture;
    }

    // Das Gerätesymbol sagt selbst, wo die Musik gerade ist.
    private void ShowDeviceLabel()
    {
        var clock = mirror;
        var where = clock == null ? null : (clock.Active ? Lang.T("Wiedergabe über ") : Lang.T("Pausiert auf ")) + clock.Session.ShownName;
        var width = Root.ActualWidth;
        // In der Leiste ist nicht immer Platz: mittelbreit nur der Name, noch enger nur das Symbol in der Akzentfarbe.
        var room = docked || width is >= 600 and < 760 || width >= 1000;
        var text = clock == null || !room ? "" : docked || width >= 1400 ? where! : clock.Session.ShownName;
        var most = docked ? 240 : width >= 1400 ? 220 : 90;
        var label = where == null ? Lang.T("Geräte") : where + Lang.T(" · Geräte öffnen");
        if (DeviceLabel.Text == text && DeviceLabel.MaxWidth == most && AutomationProperties.GetName(DevicesButton) == label) return;
        DeviceLabel.Text = text;
        DeviceLabel.MaxWidth = most;
        DeviceLabel.Visibility = V(text.Length > 0);
        DevicesButton.Width = text.Length > 0 ? double.NaN : 40;
        DevicesButton.Padding = new Thickness(text.Length > 0 ? 14 : 0, 0, text.Length > 0 ? 14 : 0, 0);
        if (where == null)
        {
            DevicesButton.ClearValue(Control.ForegroundProperty);
            DevicesButton.Background = Ink(0, 0, 0, 0);
        }
        else
        {
            DevicesButton.Foreground = (Brush)Application.Current.Resources["Accent"];
            DevicesButton.Background = Ink(255, 255, 255, 28);
        }
        Label(DevicesButton, label);
    }

    // Jeden Takt, während der große Player ein anderes Gerät zeigt: Liedtext und Liste wandern mit.
    private void FollowThere()
    {
        if (page != "Player" || mirror is not { } clock) return;
        if (playerTab == 1) Highlight(clock.Position(DateTime.UtcNow));
        else if (playerTab == 0 && QueueKey(clock.Session) != thereKey) RenderQueue();
    }
}
