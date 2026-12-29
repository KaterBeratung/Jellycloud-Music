using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Media.Playback;

namespace JellycloudMusic;

// Zeigt überall, was gerade läuft: Zustände der Knöpfe, Quelle, Pause statt Abspielen und markierte Einträge.
public sealed partial class MainWindow
{
    private (string Key, string Name, Action? Open)? playSource;
    private string marked = "";

    private static string SourceKey(Shelf s) => s.Mix is { } mix ? "mix:" + mix
        : s.List is { } list ? "list:" + list.Name
        : s.Podcast is { } show ? "show:" + show.Id
        : s.Portrait ? "artist:" + s.Name : "album:" + s.Name + "|" + s.Subtitle;

    private bool Playing => media != null && player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;
    // Die Liste von hier läuft auf dem anderen Gerät.
    private bool OursThere => mirror is { Active: true } there && queue.Items.Any(t => t.Id == there.Session.Track.Id);
    private bool Sounding => Playing || OursThere && mirror is { Paused: false };
    private bool IsSource(string key) => playSource?.Key == key && queue.Current != null && (mirror == null || OursThere);

    private void SetSource(string key, string name, Action? open)
    {
        playSource = (key, name, open);
        queue.Source = name;
        MarkSource();
    }

    // Die gerade sichtbare Liste wird zur Quelle der Wiedergabe.
    private void SourceFromPage()
    {
        if (page == "Detail" && detail is { } item) SetSource(SourceKey(item), item.Name, () => Go("Detail", item, true));
        else if (page != "Player")
        {
            var (shown, name) = (page, Headline.Text);
            SetSource("page:" + shown, name, () => Go(shown, remember: true));
        }
    }

    private void OpenSource(object sender, RoutedEventArgs e) => playSource?.Open?.Invoke();

    private void MarkSource()
    {
        var playing = Sounding;
        static void Show(FontIcon icon, TextBlock label, bool pause, string idle)
        {
            icon.Glyph = pause ? "\uF8AE" : "\uF5B0";
            label.Text = pause ? "Pause" : idle;
        }
        // Runde Knöpfe tragen nur das Zeichen; das Dreieck rückt für die optische Mitte etwas nach rechts.
        static void Round(FontIcon icon, FrameworkElement button, bool pause)
        {
            icon.Glyph = pause ? "\uF8AE" : "\uF5B0";
            icon.Margin = new Thickness(pause ? 0 : 2, 0, 0, 0);
            Label(button, pause ? "Pause" : "Abspielen");
        }
        var here = playing && playSource?.Key == (page == "Detail" && detail != null ? SourceKey(detail) : "page:" + page);
        Round(PlayAllIcon, PlayAll, here);
        Show(HeroPlayIcon, HeroPlayLabel, playing && features.Length > 0 && playSource?.Key == SourceKey(features[featureIndex % features.Length]), "Abspielen");
        if (headPlay?.Content is StackPanel { Children.Count: > 0 } content && content.Children[0] is FontIcon icon)
            Round(icon, headPlay, here && page == "Detail");
        // In der mitlaufenden Kopfzeile zeigt der Knopf bei Alben und Playlists denselben Zustand.
        Round(PinnedPlayIcon, PinnedPlay, here && page == "Detail");
        NowSource.Visibility = V(mirror == null && playSource != null && queue.Current != null);
        NowSource.Content = playSource is { } source ? "♪ " + source.Name : "";
        HighlightSidebar();
    }

    private void ShowModes()
    {
        var smart = queue.Smart && SmartFits(queue.Current);
        Shuffle.IsActive = queue.Shuffle;
        Shuffle.Sparkle = smart;
        Label(Shuffle, smart ? "Smarte Wiedergabe an" : queue.Shuffle ? "Zufallswiedergabe an" : "Zufallswiedergabe aus");
        Repeat.ActiveGlyph = repeatMode == 2 ? "\uE8ED" : "\uE8EE";
        Repeat.IsActive = repeatMode != 0;
        Label(Repeat, repeatMode switch { 1 => "Warteschlange wird wiederholt", 2 => "Titel wird wiederholt", _ => "Wiederholung aus" });
        QueueButton.IsActive = page == "Player";
    }

    private void SetShuffle(bool on)
    {
        queue.SetShuffle(on);
        SaveShuffle();
    }

    private void ShowSpeaker() => ShowSpeakerLevel(player.IsMuted ? 0 : player.Volume);

    private void ShowSpeakerLevel(double level)
    {
        Speaker.Glyph = level <= 0 ? "\uE74F" : level < .34 ? "\uE993" : level < .67 ? "\uE994" : "\uE995";
    }

    private void UpdateHeart()
    {
        heartId = Shown?.Id;
        CurrentHeart.IsEnabled = false;
        if (Shown is not { } track) CurrentHeart.IsActive = false;
        else Heart(CurrentHeart, track);
        if (Shown?.Stream is { } entry && server is { LibraryOnly: false }) Cloud(CurrentServer, entry, roomyBar);
        else CurrentServer.Visibility = Visibility.Collapsed;
        ShowTaskbar();
    }

    // Läuft mit dem Takt der Wiedergabe, zeichnet aber nur bei einem Wechsel neu.
    private void TrackState()
    {
        var state = queue.Current?.Id + "|" + Sounding + "|" + playSource?.Key;
        if (state == marked) return;
        var changed = !marked.StartsWith(queue.Current?.Id + "|", StringComparison.Ordinal);
        marked = state;
        MarkSource();
        if (!changed) return;
        MarkRows();
        // Bei Radio und Podcasts trägt der Knopf kein Funkeln.
        ShowModes();
    }

    private void CurrentMenu(object sender, RoutedEventArgs e)
    {
        if (Shown is { } track) ShowSongMenu(track, (FrameworkElement)sender, current: true);
    }

    // Rechtsklick (oder langer Druck, Umschalt+F10) auf Cover, Titel oder Künstler in der Leiste.
    private void CurrentContext(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Shown is not { } track) return;
        e.Handled = true;
        ShowSongMenu(track, (FrameworkElement)sender, current: true, at: e.TryGetPosition(sender, out var point) ? point : null);
    }
}
