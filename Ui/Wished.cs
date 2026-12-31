using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Das Herz. Bei Titeln der Mediathek ist es der Favorit; liegt ein Titel noch nicht auf dem Server, lädt es ihn
// dorthin und merkt ihn vor. Sobald die Mediathek ihn kennt, wird daraus ein Favorit.
public sealed partial class MainWindow
{
    private static readonly string WishFile = Path.Combine(SessionStore.Folder, "wishes.json");
    private WishBook? wishes;
    // Gerade an den Server geschickt, noch ohne Antwort.
    private readonly HashSet<string> posting = [];
    private bool resolving, resolveAgain, awaiting;

    private WishBook? Wishes
    {
        get
        {
            if (server is not { Current: { } now, LibraryOnly: false } || offlineMode) return null;
            if (wishes == null || wishes.ServerId != now.ServerId || wishes.User != now.User)
                wishes = WishStore.Load(WishFile, now.ServerId, now.User, DateTime.UtcNow);
            return wishes;
        }
    }

    // Auf die Platte nur zu einer gemerkten Anmeldung, wie der Stand der Mediathek.
    private void KeepWishes(WishBook value)
    {
        wishes = value;
        if (remembered is { } kept && kept.ServerId == value.ServerId && kept.User == value.User) WishStore.Save(WishFile, value);
    }

    private bool Wished(CatalogEntry entry) => Wishes?.Has(WishBook.KeyOf(entry), DateTime.UtcNow) == true;

    private void Unwish(CatalogEntry entry)
    {
        if (Wishes is not { } book) return;
        KeepWishes(book.Without(WishBook.KeyOf(entry), DateTime.UtcNow));
        ShowLoads();
    }

    // Der Titel der Mediathek, um dessen Favorit es geht; bei Titeln aus dem Netz die erkannte Fassung.
    private Track? InStock(Track track) => track.InLibrary ? track : track.Stream is { } entry ? Known(entry) : null;

    // Radio, Podcasts, Videos und reine Mediathek-Server haben für nicht vorhandene Titel kein Herz.
    private bool HasHeart(Track track) => track.Podcast == null && track.Id != "radio:live"
        && (InStock(track) != null || track.Stream != null && server is { LibraryOnly: false });

    private bool Liked(Track track) =>
        InStock(track) is { } own && likes.Contains(own.Id) || track.Stream is { } entry && Wished(entry);

    private void Heart(StateButton button, Track track)
    {
        var liked = Liked(track);
        var possible = HasHeart(track);
        button.Glyph = "\uEB51";
        button.ActiveGlyph = "\uEB52";
        button.IsActive = liked;
        button.Opacity = possible ? 1 : 0;
        button.IsEnabled = possible;
        Label(button, track.Stream != null && InStock(track) == null
            ? liked ? Lang.T("Als Favorit vorgemerkt · Vormerkung entfernen") : Lang.T("Zu Favoriten hinzufügen · lädt den Titel auf den Server")
            : liked ? Lang.T("Aus Favoriten entfernen") : Lang.T("Zu Favoriten hinzufügen"));
    }

    private void ToggleHeart(Track track)
    {
        if (!HasHeart(track)) return;
        if (track.Stream is not { } entry) { ToggleLike(track); return; }
        var own = Known(entry);
        if (Wished(entry))
        {
            // Nur die Vormerkung geht; ein laufender Download läuft weiter.
            Unwish(entry);
            if (own != null && likes.Contains(own.Id)) ToggleLike(own);
            else Message(Notice, Lang.T("Vormerkung entfernt · ") + entry.Name);
        }
        else if (own != null) ToggleLike(own);
        else Run(() => Want(entry));
    }

    private async Task Want(CatalogEntry entry)
    {
        if (Wishes is not { } book) return;
        var key = WishBook.KeyOf(entry);
        KeepWishes(book.With(entry, DateTime.UtcNow));
        ShowLoads();
        if (!Sending(entry) && !Arrived(entry))
        {
            posting.Add(key);
            try { await Download([entry], entry.Name); }
            catch when (!lifetime.IsCancellationRequested) { Unwish(entry); throw; }
            finally { posting.Remove(key); }
            // Nichts zu laden heißt: Der Server hat den Titel schon.
            if (!Sending(entry)) arrived.Add(key);
        }
        if (Sending(entry))
        {
            if (Wished(entry)) Message(Notice, Lang.T("Wird auf den Server geladen und dann als Favorit gemerkt · ") + entry.Name);
        }
        else { ShowLoads(); await AwaitArrivals(); }
    }

    // Das Herz wird wieder leer.
    private void Failed(string key)
    {
        if (posting.Contains(key)) return;
        if (Wishes?.Open(DateTime.UtcNow).FirstOrDefault(e => WishBook.KeyOf(e) == key) is not { } entry || Known(entry) != null) return;
        Unwish(entry);
        Message(Notice, Lang.T("Nicht geladen, deshalb kein Favorit · ") + entry.Name);
    }

    // Was inzwischen in der Mediathek liegt, wird Favorit; die Vormerkung ist damit erledigt.
    private async Task ResolveWishes()
    {
        if (resolving) { resolveAgain = true; return; }
        resolving = true;
        var changed = false;
        try
        {
            do
            {
                resolveAgain = false;
                if (behind || server is not { } api || Wishes is not { } book) break;
                var entries = book.Open(DateTime.UtcNow);
                if (entries.Length == 0) break;
                // Was Downtify beim letzten Mal nicht kannte, kann inzwischen da sein.
                foreach (var entry in entries) if (Known(entry) == null) asked.Remove(Mark(entry));
                await FindOnServer(entries, lifetime.Token);
                foreach (var entry in entries)
                {
                    if (server != api || closed) return;
                    if (!Wished(entry) || Known(entry) is not { } own) continue;
                    if (!likes.Contains(own.Id))
                    {
                        await api.Like(own.Id, true, lifetime.Token);
                        if (server != api) return;
                        // Inzwischen zurückgenommen: am Server wieder austragen.
                        if (!Wished(entry)) { await api.Like(own.Id, false, lifetime.Token); continue; }
                        likes.Insert(0, own.Id);
                        Message(Notice, Lang.T("Zu Favoriten hinzugefügt · ") + own.Title);
                    }
                    Unwish(entry);
                    changed = true;
                }
            } while (resolveAgain);
        }
        // Die Vormerkung bleibt und wird beim nächsten Stand wieder versucht.
        catch (Exception) { }
        finally
        {
            resolving = false;
            if (changed && !closed)
            {
                ShowLikes();
                RememberState();
            }
        }
    }

    // Fertig geladen heißt noch nicht, dass die Mediathek den Titel schon führt; ein paar Mal nachsehen.
    private async Task AwaitArrivals()
    {
        if (awaiting || server is not { } api) return;
        awaiting = true;
        try
        {
            for (var attempt = 0; attempt < 6; attempt++)
            {
                await ResolveWishes();
                if (server != api || closed
                    || Wishes?.Open(DateTime.UtcNow).Any(e => arrived.Contains(WishBook.KeyOf(e))) != true) return;
                await Task.Delay(TimeSpan.FromSeconds(2 + attempt * 4), lifetime.Token);
                var tracks = await api.LibraryAsync(false, lifetime.Token);
                if (server != api || closed) return;
                if (tracks.SequenceEqual(library)) continue;
                library = tracks;
                Reindex();
                RefreshView();
            }
        }
        // Die nächste Änderung am Server holt es nach.
        catch (Exception) { }
        finally { awaiting = false; }
    }

    // Nach einem Neustart oder einer Lücke weiß die App nicht mehr, was aus den Downloads geworden ist.
    private async Task FollowWishes()
    {
        if (behind || server is not { } api || Wishes is not { } book) return;
        var open = book.Open(DateTime.UtcNow);
        if (open.Length == 0) return;
        try
        {
            if (open.Any(e => !Sending(e) && !Arrived(e)))
            {
                var states = await QueueStates(api);
                if (server != api || closed) return;
                foreach (var entry in open)
                {
                    var key = WishBook.KeyOf(entry);
                    if (posting.Contains(key) || Sending(entry) || Arrived(entry)) continue;
                    var state = states.GetValueOrDefault(key);
                    if (state is "queued" or "downloading") sending.Add(key);
                    else if (state == "done") arrived.Add(key);
                    else if (GaveUp(state)) Failed(key);
                }
                ShowLoads();
                WatchSends();
            }
            await ResolveWishes();
        }
        catch (Exception) { }
    }

    private static bool GaveUp(string? state) => state is "error" or "failed" or "cancelled";

    // Herz an einem Titel aus dem Netz. Mit quiet ist es nur beim Überfahren zu sehen, solange es leer ist.
    private (FrameworkElement Button, Action<bool> Over) EntryHeart(CatalogEntry entry, bool quiet = false)
    {
        var button = new StateButton
        {
            Glyph = "\uEB51", ActiveGlyph = "\uEB52", Dot = false, Width = 36, Height = 36,
            Style = (Style)Application.Current.Resources["IconButton"]
        };
        var holder = new Grid { VerticalAlignment = VerticalAlignment.Center };
        holder.Children.Add(button);
        var over = false;
        void Paint()
        {
            Heart(button, entry.ToTrack());
            holder.Opacity = !quiet || over || button.IsActive ? 1 : 0;
        }
        button.Click += (_, _) => ToggleHeart(entry.ToTrack());
        Follow(holder, Paint);
        return (holder, on => { over = on; Paint(); });
    }

    // Derselbe Favorit im Menü eines Titels aus dem Netz.
    private void AddFavoriteItem(MenuFlyout menu, CatalogEntry entry, int at)
    {
        var item = new MenuFlyoutItem();
        void Paint() => item.Text = Liked(entry.ToTrack()) ? Lang.T("Aus Favoriten entfernen") : Lang.T("Zu Favoriten hinzufügen");
        Paint();
        menu.Opening += (_, _) => Paint();
        item.Click += (_, _) => ToggleHeart(entry.ToTrack());
        menu.Items.Insert(at, item);
    }
}
