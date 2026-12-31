using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace JellycloudMusic;

// Liedtext: Nur die gesungene Zeile ist weiß, der Rest blass. Wer selbst blättert, holt sie mit „Synchronisieren“ zurück.
public sealed partial class MainWindow
{
    private int lyricLine = -1;
    private bool lyricFollow = true;
    private double lyricOffset;
    private string lyricTrack = "";

    private bool Synced => lines.Length > 0 && lines[0].Seconds >= 0;

    private void InitLyrics()
    {
        // Das Mausrad oder Wischen beendet das Mitlaufen, bis man wieder synchronisiert.
        LyricsList.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => Follow(false)), true);
        LyricsList.Loaded += (_, _) =>
        {
            if (Descendant<ScrollViewer>(LyricsList) is { } scroll) scroll.DirectManipulationStarted += (_, _) => Follow(false);
        };
    }

    private async void LoadText(Track t)
    {
        if (server is not { } api) return;
        var request = ++lyricRequest;
        var ct = view.Token;
        lines = [];
        LyricsList.ItemsSource = null;
        LyricsTools.Visibility = Visibility.Collapsed;
        TextStatus.Text = "Liedtext wird geladen …";
        try
        {
            var value = await api.Text(t, ct);
            if (request != lyricRequest || ct.IsCancellationRequested || playerTab != 1) return;
            lines = Line.Parse(value);
            lyricTrack = t.Id;
            lyricOffset = settings.LyricOffsets.GetValueOrDefault(t.Id);
            lyricLine = -1;
            lyricFollow = true;
            LyricsList.ItemsSource = lines;
            TextStatus.Text = lines.Length == 0 ? "Für diesen Titel ist kein Liedtext verfügbar." : "";
            ShowLyricTools();
            Highlight(mirror?.Position(DateTime.UtcNow) ?? (media != null ? player.PlaybackSession.Position.TotalSeconds : 0));
        }
        catch (Exception ex)
        {
            if (request == lyricRequest && !ct.IsCancellationRequested && playerTab == 1)
            { TextStatus.Text = "Liedtext konnte nicht geladen werden."; HandleError(ex); }
        }
    }

    // Nur zeitgenauer Text kann mitlaufen und verschoben werden.
    private void ShowLyricTools()
    {
        LyricsTools.Visibility = V(Synced && playerTab == 1);
        LyricsSync.Visibility = V(!lyricFollow);
        LyricsOffsetLabel.Text = lyricOffset == 0 ? "0,0 s" : lyricOffset.ToString("+0.0;−0.0", German) + " s";
        LyricsStore.Visibility = V(lyricOffset != 0 && Synced && StorableLyrics() != null);
    }

    private static readonly System.Globalization.CultureInfo German = System.Globalization.CultureInfo.GetCultureInfo("de-DE");

    // Nur Titel der Mediathek, und nur mit einer Anmeldung, die der Server dafür gelten lässt.
    private Track? StorableLyrics() => server is { IsSubsonic: false, SignedIn: true }
        && index.GetValueOrDefault(lyricTrack) is { InLibrary: true, LocalPath: null, File.Length: > 0 } track ? track : null;

    private void StoreLyricsOffset(object sender, RoutedEventArgs e) => Run(StoreOffset, LyricsStore);

    private async Task StoreOffset()
    {
        if (server is not { } api || StorableLyrics() is not { } track || lyricOffset == 0) return;
        var (id, offset) = (lyricTrack, lyricOffset);
        var milliseconds = (int)Math.Round(offset * 1000);
        if (Math.Abs(milliseconds) > Downtify.MaxLyricsShift) { Message(Notice, "Auf einmal lassen sich höchstens 60 Sekunden verschieben."); return; }
        var by = Math.Abs(offset).ToString("0.0", German) + " Sekunden " + (offset > 0 ? "später" : "früher");
        if (!await Confirm("Auf dem Server speichern?", "Der Liedtext in der Datei von „" + track.Title + "“ erscheint dann für alle "
                + by + ".", "Speichern") || api != server) return;
        await api.ShiftLyrics(track.File!, milliseconds, lifetime.Token);
        // Die Datei trägt die Verschiebung jetzt selbst.
        settings.LyricOffsets.Remove(id);
        SaveSettings();
        Message(Notice, "Liedtext auf dem Server verschoben");
        if (id == lyricTrack && page == "Player" && playerTab == 1) DisplayPlayer();
    }

    private void Follow(bool on)
    {
        if (lyricFollow == on || !Synced) return;
        lyricFollow = on;
        ShowLyricTools();
    }

    private void Highlight(double position)
    {
        if (page != "Player" || playerTab != 1 || !Synced || LyricsList.ItemsSource == null) return;
        // Ein kleiner Vorlauf, damit die Zeile nicht nachhinkt.
        var i = Array.FindLastIndex(lines, l => l.Seconds + lyricOffset <= position + 0.15);
        if (i == lyricLine) return;
        var previous = lyricLine;
        lyricLine = i;
        Tint(previous);
        Tint(i);
        if (lyricFollow) ShowLine();
    }

    private void Tint(int index)
    {
        if (index >= 0 && LyricsList.ContainerFromIndex(index) is ListViewItem { ContentTemplateRoot: TextBlock text })
            text.Opacity = !Synced || index == lyricLine ? 1 : 0.34;
    }

    private void LyricRow(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer.ContentTemplateRoot is not TextBlock text) return;
        text.OpacityTransition ??= new ScalarTransition { Duration = TimeSpan.FromMilliseconds(220) };
        text.Opacity = !Synced || args.ItemIndex == lyricLine ? 1 : 0.34;
    }

    // Die gesungene Zeile steht etwas über der Mitte.
    private void ShowLine()
    {
        var index = Math.Max(0, lyricLine);
        if (index >= lines.Length) return;
        void Bring()
        {
            if (LyricsList.ContainerFromIndex(index) is UIElement item)
                item.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.4, AnimationDesired = true });
        }
        if (LyricsList.ContainerFromIndex(index) != null) { Bring(); return; }
        // Weit entfernte Zeilen gibt es noch nicht: erst hinspringen, dann ausrichten.
        LyricsList.ScrollIntoView(lines[index]);
        DispatcherQueue.TryEnqueue(Bring);
    }

    private void SyncLyrics(object sender, RoutedEventArgs e)
    {
        lyricFollow = true;
        if (Descendant<ScrollViewer>(LyricsList) is { } scroll) SmoothScroll.Stop(scroll);
        ShowLyricTools();
        ShowLine();
    }

    private void JumpLine(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Line { Seconds: >= 0 } l) return;
        var to = Math.Max(0, l.Seconds + lyricOffset);
        // Auf dem anderen Gerät springt der Regler hin; er schickt die Stelle dorthin.
        if (mirror != null) Position.Value = to;
        else if (media == null || !player.PlaybackSession.CanSeek) return;
        else player.PlaybackSession.Position = TimeSpan.FromSeconds(to);
        lyricFollow = true;
        ShowLyricTools();
    }

    // Läuft der Text vor oder nach der Stimme, lässt er sich hier schieben. Gemerkt wird das je Titel.
    private void ShiftShownLyrics(double seconds)
    {
        if (!Synced) return;
        lyricOffset = seconds == 0 ? 0 : Math.Round(lyricOffset + seconds, 1);
        if (lyricOffset == 0) settings.LyricOffsets.Remove(lyricTrack);
        else settings.LyricOffsets[lyricTrack] = lyricOffset;
        SaveSettings();
        lyricFollow = true;
        lyricLine = -2;
        Highlight(mirror?.Position(DateTime.UtcNow) ?? (media != null ? player.PlaybackSession.Position.TotalSeconds : 0));
        for (var i = 0; i < lines.Length; i++) Tint(i);
        ShowLyricTools();
    }
    private void LyricsEarlier(object sender, RoutedEventArgs e) => ShiftShownLyrics(-0.5);
    private void LyricsLater(object sender, RoutedEventArgs e) => ShiftShownLyrics(0.5);
    private void LyricsReset(object sender, RoutedEventArgs e) => ShiftShownLyrics(0);
}
