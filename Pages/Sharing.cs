using System.Text;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace JellycloudMusic;

// Teilen: ein öffentlicher Link zum Titel, zur Playlist ihr Originallink oder eine Textliste.
public sealed partial class MainWindow
{
    // In den Prüfläufen ersetzt, damit sie die Zwischenablage nicht überschreiben.
    private Action<string> toClipboard = text =>
    {
        var data = new DataPackage();
        data.SetText(text);
        Clipboard.SetContent(data);
        Clipboard.Flush();
    };
    private bool collecting;

    private void Copy(string text, string done)
    {
        try { toClipboard(text); }
        // Belegt gerade ein anderes Programm die Zwischenablage, hilft nur ein zweiter Versuch.
        catch (System.Runtime.InteropServices.COMException) { done = Lang.T("Die Zwischenablage ist gerade belegt. Versuch es noch einmal."); }
        Message(Notice, done);
    }

    private async Task<string?> LinkFor(Track track) => track.Stream is { } entry
        ? ShareLinks.Of(entry) ?? await ShareLinks.Find(track.Title, entry.Artists, track.Duration, lifetime.Token)
        : await ShareLinks.Find(track.Title, [track.Artist], track.Duration, lifetime.Token);

    private async Task ShareTrack(Track track)
    {
        Message(Notice, Lang.T("Link wird gesucht …"));
        string? link;
        try { link = await LinkFor(track); }
        catch (HttpRequestException) { link = null; }
        if (link != null) Copy(link, Lang.T("Link kopiert · ") + track.Title);
        else Copy(track.Artist + " – " + track.Title, Lang.T("Kein Link gefunden · Künstler und Titel kopiert"));
    }

    private IEnumerable<MenuFlyoutItemBase> ShareEntries(Shelf item)
    {
        if (item.List is not { } list) yield break;
        if (Linked(list)) yield return MenuItem(Lang.T("Originallink kopieren"), () => ShareSource(list), "\uE71B");
        if (item.Tracks.Length > 0) yield return MenuItem(Lang.T("Als Textliste mit Links kopieren"), () => ShareText(item), "\uE8C8");
        if (server is { IsSubsonic: false } && list is { Mine: true, Liked: false, Manual: true })
            yield return MenuItem(Lang.T("Für Benutzer freigeben …"), () => ShareList(list), "\uE716");
    }

    private void ShareMenu(Shelf item, FrameworkElement anchor)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var entry in ShareEntries(item)) menu.Items.Add(entry);
        menu.ShowAt(anchor);
    }

    // Die Adresse, von der eine importierte Playlist stammt, sofern Downtify sie noch kennt.
    private async Task ShareSource(Playlist list)
    {
        if (server is not { } api) return;
        var key = ListKey(list.Name);
        var batch = await Batch(api, key);
        var url = batch.Str("playlist_url");
        if (url.Length == 0 && batch.Str("spotify_playlist_id") is { Length: > 0 } id) url = "https://open.spotify.com/playlist/" + id;
        if (url.Length == 0) url = (await Watched(api, key)).Str("url");
        if (api != server) return;
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) Copy(url, Lang.T("Originallink kopiert · ") + list.Title);
        else Message(Notice, Lang.T("Kein Originallink gespeichert. Teile die Playlist als Textliste."));
    }

    // Titel für Titel mit Link. Ist Deezer nicht erreichbar, kommt der Rest ohne.
    private Task ShareText(Shelf item) => item.List is { } list ? ShareLines(list.Title, Arranged(item)) : Task.CompletedTask;

    // Ein Mix hat keinen eigenen Link, er geht als Textliste mit den Links seiner Titel weiter.
    private Task ShareMix(Shelf item) => ShareLines(item.Name, Arranged(item));

    private async Task ShareLines(string title, Track[] tracks)
    {
        if (collecting) return;
        collecting = true;
        try
        {
            var text = new StringBuilder(title).Append(" · ").AppendLine(tracks.Length == 1 ? Lang.T("1 Titel") : tracks.Length + Lang.T(" Titel"));
            var found = 0;
            var reachable = true;
            for (var i = 0; i < tracks.Length; i++)
            {
                var track = tracks[i];
                Message(Notice, Lang.F("Links werden gesucht … {0} von {1}", i + 1, tracks.Length));
                string? link = null;
                if (reachable)
                    try { link = await LinkFor(track); }
                    catch (HttpRequestException) { reachable = false; }
                text.AppendLine().Append(i + 1).Append(". ").Append(track.Artist).Append(" – ").AppendLine(track.Title);
                if (link == null) continue;
                text.AppendLine(link);
                found++;
            }
            Copy(text.ToString(), Lang.F("Textliste kopiert · {0} von {1} mit Link", found, tracks.Length));
        }
        finally { collecting = false; }
    }
}
