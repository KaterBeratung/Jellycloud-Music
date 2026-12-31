using JellycloudMusic.Core;
using Microsoft.UI.Xaml;

namespace JellycloudMusic;

// „Zuletzt gehört“: je Server und Benutzer auf diesem PC, auch über Neustarts, Updates und Abmeldungen hinweg.
public sealed partial class MainWindow
{
    private List<RecentSong> recentSongs = [];
    // Was nur diese Sitzung kennt: Titel aus dem Netz, Radio und eigene Dateien. Sie werden nicht gespeichert.
    private readonly Dictionary<string, Track> passing = new();
    private string? recentFile;

    // Wessen Mediathek gerade offen ist; offline die des gemerkten Kontos.
    private (string Server, string User)? ListeningAccount => server?.Current is { } now ? (now.ServerId, now.User)
        : offlineMode && remembered is { } kept ? (kept.ServerId, kept.User) : null;

    private void LoadRecent()
    {
        var file = ListeningAccount is { } account ? Memory.File(SessionStore.Folder, "Recent", account.Server, account.User) : null;
        if (file == recentFile) return;
        ForgetRecent();
        recentFile = file;
        if (file == null) return;
        recentSongs = Memory.Load<RecentSong>(file);
        // Nach dem Update auf diese Version nicht mit leerer Liste anfangen: Für die Mixe merkte sich die App schon,
        // was zuletzt lief. Nur solange es noch nie eine Liste gab, sonst käme eine geleerte zurück.
        if (recentSongs.Count == 0 && !Directory.Exists(Path.GetDirectoryName(file)) && Book is { } mixes)
            recentSongs = mixes.Heard.Select(h => new RecentSong(h.Id, h.Title, h.Artist, "")).ToList();
    }

    private void ForgetRecent()
    {
        recentSongs = [];
        passing.Clear();
        recent.Clear();
        recentFile = null;
    }

    private void RememberRecent(Track t)
    {
        if (t.InLibrary && !t.Id.StartsWith("radio:", StringComparison.Ordinal) && t.Id != t.LocalPath) passing.Remove(t.Id);
        else passing[t.Id] = t;
        Listened.Add(recentSongs, t);
        SaveRecent();
        ShowRecent();
    }

    private void SaveRecent()
    {
        if (recentFile != null) Memory.Save(recentFile, recentSongs.Where(h => !passing.ContainsKey(h.Id)).ToList());
    }

    // Die Liste im jetzigen Stand der Mediathek; was darin gerade nicht zu finden ist, bleibt gemerkt.
    private void ShowRecent()
    {
        var found = Listened.Find(recentSongs, library, out var renamed, passing);
        recent.Clear();
        recent.AddRange(found);
        if (renamed) SaveRecent();
        ShowClearRecent();
    }

    // In den Einstellungen; ohne Einträge gibt es nichts zu leeren.
    private void ShowClearRecent() => ClearRecentButton.IsEnabled = recentSongs.Count > 0;

    private async void ClearRecent(object sender, RoutedEventArgs e)
    {
        if (recentFile is not { } file) return;
        if (!await ConfirmDelete(Lang.T("„Zuletzt gehört“ leeren?"), Lang.T("Die Liste auf diesem Gerät wird gelöscht."), Lang.T("Leeren"))
            || file != recentFile) return;
        recentSongs.Clear();
        passing.Clear();
        recent.Clear();
        try
        {
            // Der Ordner bleibt: Er zeigt, dass nichts mehr aus den Mixen übernommen werden soll.
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Delete(file);
            Message(Notice, Lang.T("„Zuletzt gehört“ ist geleert"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Message(Notice, Lang.T("Die Liste konnte nicht gelöscht werden.")); }
        ShowClearRecent();
    }

    private void DropRecent(IReadOnlySet<string> ids)
    {
        if (recentSongs.RemoveAll(h => ids.Contains(h.Id)) > 0) SaveRecent();
    }
}
