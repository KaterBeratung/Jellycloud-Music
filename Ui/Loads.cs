using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Was gerade gespeichert wird oder auf dem Weg zum Server ist, und wie die Knöpfe das zeigen.
public sealed partial class MainWindow
{
    // An den Server geschickt und noch nicht fertig; fertig Gemeldetes zählt, bis die Mediathek es kennt.
    private readonly HashSet<string> sending = [];
    private readonly HashSet<string> arrived = [];
    private bool watchingSends;
    private event Action? LoadsChanged;

    private static string LoadKey(CatalogEntry entry) => entry.Data.Str("song_id", entry.Data.Str("url")) is { Length: > 0 } id ? id : Mark(entry);
    private bool Sending(CatalogEntry entry) => sending.Contains(LoadKey(entry));
    private bool Arrived(CatalogEntry entry) => arrived.Contains(LoadKey(entry)) || Known(entry) != null;

    private void ShowLoads()
    {
        MarkRows();
        UpdateHeart();
        LoadsChanged?.Invoke();
    }

    private void Sent(IEnumerable<CatalogEntry> rows)
    {
        foreach (var row in rows)
            if (!Arrived(row)) sending.Add(LoadKey(row));
        ShowLoads();
        WatchSends();
    }

    // Solange etwas unterwegs ist, sagt die Warteschlange des Servers, wann es angekommen ist oder gescheitert.
    private async void WatchSends()
    {
        if (watchingSends || server is not { } api) return;
        watchingSends = true;
        try
        {
            while (sending.Count > 0 && api == server)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), lifetime.Token);
                var jobs = (await api.Get("api/queue", lifetime.Token)).Items();
                var states = new Dictionary<string, string>();
                foreach (var job in jobs) states[LoadKey(new CatalogEntry(job.Obj("song")))] = job.Str("status");
                var before = sending.Count;
                foreach (var key in sending.ToArray())
                {
                    var state = states.GetValueOrDefault(key);
                    if (state is "queued" or "downloading") continue;
                    sending.Remove(key);
                    if (state == "done") arrived.Add(key);
                }
                if (sending.Count != before) ShowLoads();
            }
        }
        // Ohne Auskunft lieber wieder anbieten als endlos drehen.
        catch (Exception) { sending.Clear(); if (!closed) ShowLoads(); }
        finally { watchingSends = false; }
    }

    // Zeichnet ein Element neu, solange es zu sehen ist.
    private void Follow(FrameworkElement element, Action paint)
    {
        element.Loaded += (_, _) => { LoadsChanged -= paint; LoadsChanged += paint; paint(); };
        element.Unloaded += (_, _) => LoadsChanged -= paint;
        if (element.IsLoaded) { LoadsChanged -= paint; LoadsChanged += paint; }
        paint();
    }

    // Knopf an einem Titel aus dem Netz: Wolke, Ring, solange der Server lädt, danach das Zeichen „auf dem Server“.
    // Mit quiet ist er nur beim Überfahren zu sehen, solange sich nichts tut; over sagt ihm, wann das ist.
    private (Button Button, Action<bool> Over) ServerButton(CatalogEntry entry, double size = 16, bool quiet = false)
    {
        var button = new Button { Style = (Style)Application.Current.Resources["IconButton"], VerticalAlignment = VerticalAlignment.Center };
        var over = false;
        void Paint()
        {
            var (there, busy) = (Arrived(entry), Sending(entry));
            button.Content = there ? ServerMark() : busy ? Icons.Ring() : Icons.Make(Icons.ToServer, size);
            Label(button, there ? "Auf deinem Server" : busy ? "Wird auf den Server geladen …" : Icons.ServerText);
            button.Opacity = !quiet || over || there || busy ? 1 : 0;
        }
        button.Click += (_, _) => { if (!Arrived(entry) && !Sending(entry)) Run(() => Download([entry], entry.Name), button); };
        Follow(button, Paint);
        return (button.Press(1.12f, .9f), on => { over = on; Paint(); });
    }

    // Gefüllter Kreis mit Pfeil nach unten: liegt auf diesem PC.
    private static FrameworkElement SavedMark(double size = 20) => new Border
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), HorizontalAlignment = HorizontalAlignment.Center,
        Background = (Brush)Application.Current.Resources["Accent"],
        Child = new FontIcon { Glyph = Icons.ToPc, FontSize = size * .6, Foreground = Ink(21, 17, 39) }
    };
}
