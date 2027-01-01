using System.Collections.ObjectModel;
using System.Collections.Specialized;
using JellycloudMusic.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

public enum QueueKind { HistoryTitle, History, Now, Heading, Own, RepeatNote, AutoTitle, Auto, There, Empty, Room }

// Eine Zeile der Wiedergabeliste: ein Titel oder etwas dazwischen.
public sealed class QueueRow(QueueKind kind, Track? track = null)
{
    public QueueKind Kind { get; } = kind;
    public Track? Track { get; } = track;
    // Lässt sich durch Ziehen umsortieren und entfernen.
    public bool Movable => Kind is QueueKind.Own or QueueKind.Auto;
    public bool Same(QueueRow other) => Kind == other.Kind && ReferenceEquals(Track, other.Track);
    public override string ToString() => Track?.ToString() ?? "";
}

public sealed partial class QueueTemplates : DataTemplateSelector
{
    public DataTemplate? Song { get; set; }
    public DataTemplate? Now { get; set; }
    public DataTemplate? Part { get; set; }

    protected override DataTemplate SelectTemplateCore(object item) => (item as QueueRow)?.Kind switch
    {
        QueueKind.History or QueueKind.Own or QueueKind.Auto => Song!,
        QueueKind.Now => Now!,
        _ => Part!
    };
    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

// Die Wiedergabeliste in einem Stück: oben der Verlauf, dann der laufende Titel, was noch folgt und dahinter die
// ähnlichen Titel.
public sealed partial class MainWindow
{
    private static string AutoplayNote => Lang.T("Ähnliche Titel werden weiter abgespielt");
    private const double NowHeight = 68, SongHeight = 60;

    private readonly ObservableCollection<QueueRow> queueRows = new();
    private readonly QueueRow historyTitle = new(QueueKind.HistoryTitle), heading = new(QueueKind.Heading),
        repeatNote = new(QueueKind.RepeatNote), autoTitle = new(QueueKind.AutoTitle), nothing = new(QueueKind.Empty),
        room = new(QueueKind.Room), thereHeading = new(QueueKind.There);
    // Die Liste des anderen Geräts als Titel von hier, neu nur, wenn sich dort etwas ändert.
    private string thereKey = "";
    private Track[] thereTracks = [];
    // Was zuletzt dorthin ging und woraus: Nur für genau diese Liste ist die Quelle bekannt.
    private (string Songs, string? Source) sentThere;
    private static string Ids(IEnumerable<RemoteSong> songs) => string.Join('|', songs.Select(s => s.Id));
    // Die Überschrift in der Liste und ihre stehende Zwillingsschwester darüber.
    private QueueHeading? inlineHeading, pinnedHeading;
    // Die Liste wird gerade neu gesetzt oder von Hand gezogen.
    private bool rowsSyncing, dragging, queueDirty, queueScroll, watchingQueue;
    private Track? queueTop;
    private double roomHeight;
    private int scrollRound;

    private void InitQueueView()
    {
        QueueList.ItemTemplateSelector = new QueueTemplates
        {
            Song = (DataTemplate)QueueList.Resources["QueueSong"],
            Now = (DataTemplate)QueueList.Resources["QueueNow"],
            Part = (DataTemplate)QueueList.Resources["QueuePart"]
        };
        QueueList.ItemsSource = queueRows;
        QueuePin.Child = pinnedHeading = new QueueHeading(this);
        QueuePin.SizeChanged += (_, _) => ShowQueuePin();
        inlineHeading = new QueueHeading(this);
        QueueList.ContainerContentChanging += QueueContainer;
        QueueList.KeyDown += QueueKey;
        QueueList.DragItemsStarting += (_, e) =>
        {
            if (e.Items.FirstOrDefault() is not QueueRow { Movable: true }) e.Cancel = true;
            else dragging = true;
        };
        QueueList.DragItemsCompleted += (_, _) =>
        {
            dragging = false;
            if (queueDirty) RefreshQueue();
        };
        queueRows.CollectionChanged += QueueMoved;
        QueueList.SizeChanged += (_, e) =>
        {
            if (!watchingQueue && Descendant<ScrollViewer>(QueueList) is { } inner)
            {
                watchingQueue = true;
                inner.ViewChanged += (_, _) => ShowQueuePin();
            }
            // Gerade erst sichtbar geworden.
            if (e.PreviousSize.Height == 0) queueScroll = true;
            RefreshQueue();
        };
    }

    private void RefreshQueue()
    {
        WishNext();
        if (page == "Player" && playerTab == 0) RenderQueue();
    }

    private void ClearQueueView()
    {
        rowsSyncing = true;
        queueRows.Clear();
        rowsSyncing = false;
        queueTop = null;
        ShowQueuePin();
    }

    private void RenderQueue()
    {
        // Während jemand zieht, bleibt die Liste, wie sie ist.
        if (dragging) { queueDirty = true; return; }
        queueDirty = false;
        if (mirror is { } clock) { RenderThereQueue(clock.Session); return; }
        if (queue.Current is not { } current) { ClearQueueView(); return; }
        var past = History.Tracks(index);
        // Der laufende Titel steht schon darunter.
        if (past.Length > 0 && past[^1].Id == current.Id) past = past[..^1];
        var (own, auto) = (queue.UpcomingOwn, queue.UpcomingAuto);

        var next = new List<QueueRow>();
        if (past.Length > 0)
        {
            next.Add(historyTitle);
            next.AddRange(past.Select(t => new QueueRow(QueueKind.History, t)));
        }
        next.Add(new QueueRow(QueueKind.Now, current));
        next.Add(heading);
        next.AddRange(own.Select(t => new QueueRow(QueueKind.Own, t)));
        var repeats = repeatMode == 1 && queue.Items.Count(t => !t.Auto) > 1;
        if (repeats) next.Add(repeatNote);
        if (own.Length > 0 && auto.Length > 0) next.Add(autoTitle);
        next.AddRange(auto.Select(t => new QueueRow(QueueKind.Auto, t)));
        var empty = own.Length == 0 && auto.Length == 0 && repeatMode != 1;
        if (empty) next.Add(nothing);
        next.Add(room);

        // Platz, damit der laufende Titel auch bei kurzer Liste oben stehen kann.
        var head = inlineHeading is { ActualHeight: > 0 } shown ? shown.ActualHeight : 112;
        roomHeight = Math.Max(0, QueueList.ActualHeight - NowHeight - head - (own.Length + auto.Length) * SongHeight
            - (repeats ? 44 : 0) - (own.Length > 0 && auto.Length > 0 ? 56 : 0) - (empty ? 60 : 0) - 8);

        ShowRows(next);
        ShowHeadings();
        ShowRunning(current);
    }

    // Auf einem anderen Gerät: dessen laufender Titel und was dort folgt. Ein Klick lässt das Gerät dorthin springen.
    private void RenderThereQueue(PlayerSession there)
    {
        var (songs, at) = Device.QueueOf(there);
        if (QueueKey(there) is var key && key != thereKey)
        {
            thereKey = key;
            thereTracks = songs.Select(s => FromRemote(s) ?? s.Display()).ToArray();
        }
        var next = new List<QueueRow> { new(QueueKind.Now, thereTracks[at]), thereHeading };
        next.AddRange(thereTracks.Skip(at + 1).Select(t => new QueueRow(QueueKind.History, t)));
        var after = thereTracks.Length - at - 1;
        if (after == 0) next.Add(nothing);
        next.Add(room);
        roomHeight = Math.Max(0, QueueList.ActualHeight - NowHeight - 52 - after * SongHeight - (after == 0 ? 60 : 0) - 8);
        ShowRows(next);
        ShowRunning(thereTracks[at]);
    }

    private static string QueueKey(PlayerSession there)
    {
        var (songs, at) = Device.QueueOf(there);
        return there.Id + "|" + at + "|" + string.Join('|', songs.Select(s => s.Id));
    }

    private void PickThere(Track picked)
    {
        var at = Array.FindIndex(thereTracks, t => ReferenceEquals(t, picked));
        if (at < 0 || mirror is not { } clock) return;
        var target = clock.Session;
        var songs = Device.QueueOf(target).Songs;
        if (at >= songs.Length) return;
        Adopt(target, songs, at, 0);
        Run(() => SendRemote((api, id) => api.Load(id, songs, at, 0, lifetime.Token)));
    }

    private void ShowRows(List<QueueRow> next)
    {
        SyncRows(next);
        foreach (var row in queueRows)
            if (QueueList.ContainerFromItem(row) is ListViewItem { ContentTemplateRoot: Border host }) FillPart(host, row);
    }

    // Beim Öffnen und bei jedem neuen Titel steht der laufende oben, der Verlauf darüber.
    private void ShowRunning(Track current)
    {
        var scroll = queueScroll || !ReferenceEquals(queueTop, current);
        queueScroll = false;
        queueTop = current;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (scroll) ScrollToCurrent();
            else ShowQueuePin();
        });
    }

    // ScrollIntoView allein greift nicht immer: Nach einem weiten Sprung kennt die Liste ihre Höhe noch nicht.
    // Deshalb die Zeile selbst an den Rand rücken und kurz darauf nachsehen, ob sie dort steht.
    private async void ScrollToCurrent()
    {
        var round = ++scrollRound;
        for (var tries = 0; tries < 8; tries++)
        {
            // Inzwischen gibt es einen neueren Anlass.
            if (closed || round != scrollRound || queueRows.FirstOrDefault(r => r.Kind == QueueKind.Now) is not { } now) return;
            QueueList.UpdateLayout();
            if (QueueList.ContainerFromItem(now) == null)
            {
                QueueList.ScrollIntoView(now, ScrollIntoViewAlignment.Leading);
                QueueList.UpdateLayout();
            }
            if (QueueList.ContainerFromItem(now) is FrameworkElement box && Descendant<ScrollViewer>(QueueList) is { } view)
            {
                var off = box.TransformToVisual(QueueList).TransformPoint(new(0, 0)).Y;
                if (Math.Abs(off) <= 1) break;
                view.ChangeView(null, view.VerticalOffset + off, null, true);
            }
            await Task.Delay(40);
        }
        ShowQueuePin();
    }

    // Nur das Geänderte bewegen, damit die Stelle beim Blättern bleibt.
    private void SyncRows(List<QueueRow> next)
    {
        rowsSyncing = true;
        for (var i = 0; i < next.Count; i++)
        {
            var at = -1;
            for (var j = i; j < queueRows.Count && at < 0; j++)
                if (queueRows[j].Same(next[i])) at = j;
            if (at < 0) queueRows.Insert(i, next[i]);
            else if (at != i) queueRows.Move(at, i);
        }
        while (queueRows.Count > next.Count) queueRows.RemoveAt(queueRows.Count - 1);
        rowsSyncing = false;
    }

    // Von Hand gezogen (oder mit Alt+Umschalt+Pfeil geschoben): die Warteschlange zieht nach.
    private void QueueMoved(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (rowsSyncing || e.Action is not (NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Move)
            || e.NewItems?[0] is not QueueRow row) return;
        var track = row.Movable ? row.Track : null;
        // Das Ziel: hinter so vielen beweglichen Titeln, wie jetzt darüber stehen.
        var before = queueRows.TakeWhile(r => r != row).Count(r => r.Movable);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (track != null) queue.Reorder(queue.IndexOf(track), queue.Index + 1 + before);
            RefreshQueue();
        });
    }

    private void QueueContainer(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is not QueueRow row) return;
        if (args.ItemContainer.ContentTemplateRoot is Border host)
        {
            if (args.InRecycleQueue) host.Child = null;
            else FillPart(host, row);
        }
        else if (row.Kind != QueueKind.Now && args.ItemContainer.ContentTemplateRoot is Grid { Tag: null } line)
        {
            line.Tag = "hover";
            Hover.Whole(line);
        }
        // Überschriften sind keine Einträge zum Anklicken.
        args.ItemContainer.IsTabStop = row.Track != null;
    }

    private void FillPart(Border host, QueueRow row)
    {
        switch (row.Kind)
        {
            case QueueKind.HistoryTitle:
                if (host.Child is not Grid { Tag: "history" }) host.Child = HistoryHeading();
                break;
            case QueueKind.Heading when inlineHeading is { } head:
                if (head.Parent == host) break;
                if (head.Parent is Border old) old.Child = null;
                host.Child = head;
                break;
            case QueueKind.RepeatNote:
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Height = 44 };
                line.Children.Add(new FontIcon { Glyph = "\uE8EE", FontSize = 13, Foreground = MutedBrush() });
                line.Children.Add(new TextBlock { Text = Lang.F("{0} Titel wiederholen …", queue.Items.Count(t => !t.Auto)), VerticalAlignment = VerticalAlignment.Center, Foreground = MutedBrush() });
                host.Child = line;
                break;
            case QueueKind.AutoTitle:
                var title = SectionTitle(Lang.T("∞  Endlos weiterspielen"), AutoplayNote);
                title.Padding = new Thickness(8, 8, 8, 6);
                host.Child = title;
                break;
            case QueueKind.There:
                var from = mirror is { } there && sentThere.Source is { Length: > 0 } sent
                    && sentThere.Songs == Ids(Device.QueueOf(there.Session).Songs) ? Lang.T("Von ") + sent : null;
                var up = SectionTitle(Lang.T("Wiedergabe fortsetzen"), from);
                up.Padding = from == null ? new Thickness(8, 14, 8, 8) : new Thickness(8, 6, 8, 4);
                up.Height = 52;
                host.Child = up;
                break;
            case QueueKind.Empty:
                var note = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Height = 60 };
                var looking = Searching && mirror == null;
                if (looking) note.Children.Add(new ProgressRing { IsActive = true, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center });
                note.Children.Add(new TextBlock { Text = looking ?Lang.T("Ähnliche Titel werden gesucht …") : Lang.T("Danach kommt nichts mehr"), VerticalAlignment = VerticalAlignment.Center, Foreground = MutedBrush() });
                host.Child = note;
                break;
            case QueueKind.Room:
                host.Child = new Border { Height = roomHeight };
                break;
        }
    }

    private static Brush MutedBrush() => (Brush)Application.Current.Resources["Muted"];

    private static StackPanel SectionTitle(string name, string? detail)
    {
        var panel = new StackPanel { Spacing = 1 };
        panel.Children.Add(new TextBlock { Text = name, FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        if (detail != null) panel.Children.Add(new TextBlock { Text = detail, FontSize = 13, Foreground = MutedBrush(), TextTrimming = TextTrimming.CharacterEllipsis });
        return panel;
    }

    private Grid HistoryHeading()
    {
        var grid = new Grid { Tag = "history", Padding = new Thickness(8, 6, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = Lang.T("Verlauf"), FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var clear = new PillButton { Content = Lang.T("Entfernen"), Style = (Style)Application.Current.Resources["Pill"], Height = 32, MinHeight = 0, Padding = new Thickness(14, 0, 14, 0) };
        Label(clear, Lang.T("Verlauf entfernen"));
        clear.Click += (_, _) => ClearHistory();
        Grid.SetColumn(clear, 1);
        grid.Children.Add(clear);
        return grid;
    }

    private void ShowHeadings(bool inAutoplay = false)
    {
        if (queue.Current is not { } current) return;
        var (own, auto) = (queue.OwnCount, queue.AutoCount);
        var note = own == 0 && auto > 0 ? AutoplayNote : queue.Source is { Length: > 0 } source ? Lang.T("Von ") + source : null;
        inlineHeading?.Show(current, Lang.T("Wiedergabe fortsetzen"), note);
        if (inAutoplay && own > 0 && auto > 0) pinnedHeading?.Show(current, Lang.T("∞  Endlos weiterspielen"), AutoplayNote);
        else pinnedHeading?.Show(current, Lang.T("Wiedergabe fortsetzen"), note);
    }

    // Steht die Überschrift der Liste oberhalb des Randes, übernimmt die stehende.
    private void ShowQueuePin()
    {
        var pin = queueRows.Contains(heading) && Above(heading, 0);
        QueuePin.Visibility = V(pin);
        if (pin) ShowHeadings(queueRows.Contains(autoTitle) && Above(autoTitle, QueuePin.ActualHeight));
        CutBelow(pin ? QueuePin.ActualHeight : 0);
    }

    // Statt einer Fläche unter der stehenden Überschrift endet die Liste an ihrer Unterkante, und die Zeilen
    // blenden auf dem Weg dorthin aus. So bleibt der Hintergrund durchgehend.
    // Läuft bei jedem Bild des Scrollens: Neue XAML-Objekte je Bild lösen Speicherbereinigungen aus, die man als
    // Ruckler sieht. Deshalb ein einziger Zuschnitt, eine Umrechnung für alle Zeilen und geschrieben nur, was sich ändert.
    private readonly RectangleGeometry queueCut = new();
    private bool queueIsCut;
    private void CutBelow(double line)
    {
        if (line > 0)
        {
            var rect = new Windows.Foundation.Rect(0, line, QueueList.ActualWidth, Math.Max(0, QueueList.ActualHeight - line));
            if (queueCut.Rect != rect) queueCut.Rect = rect;
        }
        if (queueIsCut != line > 0) QueueList.Clip = (queueIsCut = line > 0) ? queueCut : null;
        if (QueueList.ItemsPanelRoot is not { } panel) return;
        var shift = line > 0 ? panel.TransformToVisual(QueueList).TransformPoint(new(0, 0)).Y : 0;
        foreach (var box in panel.Children.OfType<ListViewItem>())
        {
            var height = line > 0 ? box.ActualHeight : 0;
            var opacity = height > 0 ? Math.Clamp((shift + box.ActualOffset.Y + height - line) / height, 0, 1) : 1;
            if (box.Opacity != opacity) box.Opacity = opacity;
        }
    }

    private bool Above(QueueRow row, double line)
    {
        if (QueueList.ContainerFromItem(row) is FrameworkElement { ActualHeight: > 0 } box)
            return box.TransformToVisual(QueueList).TransformPoint(new(0, 0)).Y < line - .5;
        return QueueList.ItemsPanelRoot is ItemsStackPanel panel && panel.FirstVisibleIndex > queueRows.IndexOf(row);
    }

    private void PickQueue(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not QueueRow { Track: { } track } row) return;
        if (mirror != null) { if (row.Kind == QueueKind.History) PickThere(track); }
        else if (row.Kind == QueueKind.History) Replay(track);
        else if (row.Movable && queue.IndexOf(track) is var i and >= 0) PlayChosen(queue.Pick(i));
    }

    private void RemoveQueued(Track track)
    {
        if (!queue.Remove(queue.IndexOf(track))) return;
        // Ein entfernter Vorschlag kommt nicht gleich wieder.
        if (track.Suggested || track.Auto) rejected.Add(PlayQueue.SongKey(track));
        KeepAutoplay();
        RefreshQueue();
        UpdatePlayer();
    }

    private void QueueKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Delete || e.OriginalSource is not ListViewItem item
            || QueueList.ItemFromContainer(item) is not QueueRow { Movable: true, Track: { } track }) return;
        e.Handled = true;
        RemoveQueued(track);
    }

    private void QueueContext(UIElement sender, ContextRequestedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement source) return;
        var container = source as ListViewItem ?? Ancestor<ListViewItem>(source);
        if (container == null || QueueList.ItemFromContainer(container) is not QueueRow { Track: not null }) return;
        e.Handled = true;
        QueueMenu(container, container, e.TryGetPosition(container, out var at) ? at : null);
    }

    private void QueueMore(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && Ancestor<ListViewItem>(button) is { } container) QueueMenu(container, button, null);
    }

    // Das Menü eines Titels, bei dem, was noch folgt, mit den Einträgen der Warteschlange vorn.
    private void QueueMenu(ListViewItem container, FrameworkElement anchor, Windows.Foundation.Point? at)
    {
        if (QueueList.ItemFromContainer(container) is not QueueRow { Track: { } t } row) return;
        // Ein Titel des anderen Geräts, den es hier nicht gibt: nur, was mit seinen Namen geht.
        if (mirror != null && t.InLibrary && !index.ContainsKey(t.Id)) { NamedSongMenu(t.Title, t.Artist, null, anchor, at); return; }
        var lead = new List<(string Label, string Glyph, Action Run)>();
        if (row.Movable)
        {
            lead.Add((Lang.T("Aus der Warteschlange entfernen"), "\uE738", () => RemoveQueued(t)));
            if (queue.IndexOf(t) > queue.Index + 1)
                lead.Add((Lang.T("Als Nächstes spielen"), "\uE893", () => { queue.Reorder(queue.IndexOf(t), queue.Index + 1); RefreshQueue(); }));
        }
        ShowSongMenu(t, anchor, current: row.Kind == QueueKind.Now, at: at, lead: lead.ToArray(), queued: row.Movable);
    }
    // Zufall, Wiederholen, Endlos und Ähnliche, darunter, was folgt.
    private sealed partial class QueueHeading : StackPanel
    {
        private readonly MainWindow window;
        private readonly PillButton shuffle, repeat, autoplay, similar;
        private readonly FontIcon repeatIcon = new() { Glyph = "\uE8EE", FontSize = 15 };
        private readonly PathIcon spark = new()
        {
            Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry),
                "M5,0 C5.4,3 7,4.6 10,5 C7,5.4 5.4,7 5,10 C4.6,7 3,5.4 0,5 C3,4.6 4.6,3 5,0 Z"),
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
        };
        private readonly TextBlock title = new() { FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        private readonly TextBlock detail = new() { FontSize = 13, Foreground = MutedBrush(), TextTrimming = TextTrimming.CharacterEllipsis };

        public QueueHeading(MainWindow window)
        {
            this.window = window;
            Spacing = 10;
            Padding = new Thickness(8, 10, 8, 8);
            var modes = new Grid { ColumnSpacing = 8 };
            PillButton Mode(UIElement face, RoutedEventHandler click)
            {
                var button = new PillButton
                {
                    Content = face, Style = (Style)Application.Current.Resources["Pill"], Height = 36, MinHeight = 0,
                    Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch
                };
                button.Click += click;
                Grid.SetColumn(button, modes.ColumnDefinitions.Count);
                modes.ColumnDefinitions.Add(new ColumnDefinition());
                modes.Children.Add(button);
                return button;
            }
            var mixed = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            mixed.Children.Add(new FontIcon { Glyph = "\uE8B1", FontSize = 15 });
            mixed.Children.Add(spark);
            shuffle = Mode(mixed, window.ShuffleClick);
            repeat = Mode(repeatIcon, window.RepeatClick);
            autoplay = Mode(new TextBlock { Text = "∞", FontSize = 22, Margin = new Thickness(0, -5, 0, 0) }, (_, _) => window.ToggleAutoplay());
            similar = Mode(new FontIcon { Glyph = "\uE93E", FontSize = 15 }, window.SimilarView);
            Children.Add(modes);
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(title);
            text.Children.Add(detail);
            Children.Add(text);
        }

        // Die stehende Überschrift wird beim Scrollen bei jedem Bild gezeigt; neu gesetzt wird nur, was sich ändert.
        private readonly Dictionary<Button, (bool Active, string Label)> shown = new();
        private (string Title, string? Note) words;

        private void Set(Button button, bool active, string label)
        {
            if (shown.TryGetValue(button, out var last) && last == (active, label)) return;
            shown[button] = (active, label);
            // Eingeschaltet hell gefüllt mit dunklem Zeichen, so sieht man es auf jedem Hintergrund.
            button.Background = active ? (Brush)Application.Current.Resources["Accent"] : Ink(255, 255, 255, 30);
            button.Foreground = active ? Ink(21, 17, 39) : Ink(245, 245, 247);
            Label(button, label);
        }

        public void Show(Track current, string heading, string? note)
        {
            var radio = current.Id == "radio:live";
            var mixed = window.queue.Shuffle;
            var smart = window.queue.Smart && SmartFits(current);
            Set(shuffle, mixed, smart ? Lang.T("Smarte Wiedergabe an") : mixed ? Lang.T("Zufallswiedergabe an") : Lang.T("Zufallswiedergabe aus"));
            spark.Visibility = V(smart);
            repeatIcon.Glyph = window.repeatMode == 2 ? "\uE8ED" : "\uE8EE";
            Set(repeat, window.repeatMode != 0, window.repeatMode switch { 1 => Lang.T("Warteschlange wird wiederholt"), 2 => Lang.T("Titel wird wiederholt"), _ => Lang.T("Wiederholung aus") });
            Set(autoplay, window.settings.KeepPlaying, window.settings.KeepPlaying ? Lang.T("Endlos weiterspielen an") : Lang.T("Endlos weiterspielen aus"));
            Set(similar, false, Lang.T("Ähnliche Titel"));
            shuffle.IsEnabled = repeat.IsEnabled = !radio;
            similar.IsEnabled = window.server != null && Suggestible(current);
            if (words == (heading, note)) return;
            words = (heading, note);
            title.Text = heading;
            detail.Text = note ?? "";
            detail.Visibility = V(note != null);
        }
    }
}
