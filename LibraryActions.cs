using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private readonly HashSet<string> saving = new();
    private bool syncing, editing;
    private string? heartId;

    private static Shelf[] ShowShelves(Show[] data) =>
        data.Select(s=>new Shelf(s.Name,s.Author.Length>0 ? s.Author : s.EpisodeCount==1 ? Lang.T("1 Folge") : s.EpisodeCount+Lang.T(" Folgen"),[],Podcast:s)).ToArray();

    private static bool SameLists(Playlist[] a, Playlist[] b) => a.Length==b.Length
        && a.Zip(b).All(p=>p.First.TrackIds.SequenceEqual(p.Second.TrackIds) && p.First with {TrackIds=[]} == p.Second with {TrackIds=[]});

    // Ohne "redraw" wird nur neu gezeichnet, wenn sich wirklich etwas geändert hat.
    private async Task SyncExtras(bool redraw = true)
    {
        if (server is not { } api || syncing) return;
        syncing=true;
        var (oldLikes, oldLists, oldShows, oldVideos) = (likes.ToArray(), playlists, shows, videos);
        var (oldBlocked, oldPhotos) = (blockedKeys.ToHashSet(), artistPhotos.Select(p => (p.Key, p.Value.Version)).ToHashSet());
        var errors=new List<string>();
        async Task Read(string name, Func<Task> load)
        {
            try { await load(); }
            catch(HttpRequestException e) when (e.StatusCode==System.Net.HttpStatusCode.Unauthorized)
            { if(server==api)HandleError(e); }
            catch { errors.Add(name); }
        }
        try
        {
            var ct=lifetime.Token;
            await Task.WhenAll(
                Read(Lang.T("Favoriten"),async()=>{var data=await api.Favorites(ct);if(server==api)likes=data.ToList();}),
                Read("Playlists",async()=>{var data=await api.Playlists(ct);if(server==api)playlists=data;}),
                Read("Podcasts",async()=>{
                    var data=api.HasPodcasts ? await api.Podcasts(ct) : [];
                    if(server==api)shows=ShowShelves(data);
                }),
                Read(Lang.T("Musikvideos"),async()=>{if(!api.LibraryOnly)await LoadVideos(api,ct); else if(server==api)videos=[];}),
                Read(Lang.T("Gesperrte Künstler"),()=>LoadBlocked(api,ct)),
                Read(Lang.T("Künstlerfotos"),()=>LoadArtistPhotos(api,ct)));
            if(server!=api || closed)return;
            if(redraw || !blockedKeys.SetEquals(oldBlocked) || !oldPhotos.SetEquals(artistPhotos.Select(p=>(p.Key,p.Value.Version))) ||!likes.SequenceEqual(oldLikes) || !SameLists(playlists,oldLists) || !videos.SequenceEqual(oldVideos)
                || !shows.Select(s=>s.Podcast).SequenceEqual(oldShows.Select(s=>s.Podcast)))
            { Reindex(); RefreshView(); }
            ShowLoads();
            RememberState();
            KeepUp();
            _ = FollowWishes();
            mixReady=true;
            RefreshMixes();
            if(errors.Count>0)Message(Notice,Lang.T("Nicht geladen · ")+string.Join(", ",errors));
        }
        finally {syncing=false;}
    }

    private void UseOffline(object sender,RoutedEventArgs e)
    {
        connecting?.Cancel();
        try
        {
            var items=offline?.Read() ?? [];
            if(items.Length==0){Message(LoginError,Lang.T("Keine gespeicherten Titel vorhanden."));return;}
            offlineMode=true; ShowLibrary(items);
        }
        catch {Message(LoginError,Lang.T("Die lokalen Kopien konnten nicht gelesen werden."));}
    }

    private async void NewPlaylist(object sender,RoutedEventArgs e)
    {
        var api=server;
        var name=await Prompt(api==null?Lang.T("Playlist für diese Sitzung"):Lang.T("Playlist erstellen"),"Name",action:Lang.T("Erstellen"),placeholder:Lang.T("Meine Playlist"));
        if(name==null || api!=server)return;
        if(playlists.Any(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)))
        {Message(Notice,Lang.T("Bitte wähle einen neuen, eindeutigen Namen."));return;}
        await ChangeList(name,null,false);
    }
    private async Task ChangeList(string name,Track? track,bool remove)
    {
        if(editing)return;
        var api=server;
        editing=true;
        try
        {
            int occurrence=track==null ? 0 : detail?.Tracks.TakeWhile(t=>!ReferenceEquals(t,track)).Count(t=>t.Id==track.Id) ?? 0;
            if(api!=null)
            {
                if(track==null)await api.Create(name,lifetime.Token);
                else
                {
                    var list=playlists.FirstOrDefault(p=>p.Name==name) ?? throw new InvalidDataException(Lang.T("Diese Playlist gibt es nicht mehr."));
                    if(remove)await api.Remove(list,[(track.Id,occurrence)],lifetime.Token);
                    else await api.Add(list,[track.Id],lifetime.Token);
                }
                if(api!=server)return;
                var updated=await api.Playlists(lifetime.Token);
                if(api!=server)return;
                playlists=updated;
            }
            else if(track==null)
                playlists=[..playlists,new Playlist(name,[],true,true,true,null,false)];
            else
            {
                var old=playlists.Single(p=>p.Name==name);
                var ids=old.TrackIds.ToList();
                if(remove)ids.Remove(track.Id);
                else if(!ids.Contains(track.Id))ids.Add(track.Id);
                playlists=playlists.Select(p=>p==old?p with {TrackIds=ids.ToArray()}:p).ToArray();
            }
            Reindex(); Render();
            Message(Notice, track==null ? Lang.T("Playlist erstellt · ")+name : Lang.T("Playlist aktualisiert · ")+name);
        }
        catch(Exception ex){if(server==api)HandleError(ex);}
        finally {editing=false;}
    }

    private void SongMenu(object sender,RoutedEventArgs e)
    {
        if(sender is Button {DataContext:Track t} button) ShowSongMenu(t,button);
    }
    private void SongContext(UIElement sender,ContextRequestedEventArgs e)
    {
        if(e.OriginalSource is not FrameworkElement source)return;
        var container=source as ListViewItem ?? Ancestor<ListViewItem>(source);
        if(container==null || Songs.ItemFromContainer(container) is not Track t)return;
        e.Handled=true;
        ShowSongMenu(t,container);
    }
    // current: das Menü des laufenden Titels. Ihn reiht man nicht noch einmal ein; dafür stehen Album und
    // Künstler mit Namen da.
    // fromNet: aus einer Liste aus dem Netz, dort gehört „nicht mehr vorschlagen“ auch zu Titeln der Mediathek.
    // lead: Einträge, die vorn stehen. queued: Der Titel steht schon in der Warteschlange und wird nicht noch einmal eingereiht.
    private void ShowSongMenu(Track t,FrameworkElement anchor,bool current=false,Windows.Foundation.Point? at=null,
        bool fromNet=false,(string Label,string Glyph,Action Run)[]? lead=null,bool queued=false)
    {
        var fly=new MenuFlyout();
        void Item(string label,string glyph,Action action)=>fly.Items.Add(Entry(label,glyph,action));
        void Under(string label,string name,string glyph,Action action)=>fly.Items.Add(current?Named(label,name,glyph,action):Entry(label,glyph,action));
        // Ein Radiosender ist kein Titel der Mediathek: kein Speichern, keine Playlist, keine Angaben zur Datei.
        var station=t.Id=="radio:live";
        var own=t.InLibrary && !station;
        foreach(var (label,glyph,action) in lead ?? []) Item(label,glyph,action);
        if(t.Podcast is {Filename:null})
            Item(Lang.T("Folge auf den Server laden"),Icons.ToServer,()=>DownloadEpisode(t,false));
        else if(!current && !queued)
        {
            Item(Lang.T("Als Nächstes spielen"),"\uE893",()=>AddQueue(t,true));
            Item(Lang.T("Zur Warteschlange hinzufügen"),"\uE8FD",()=>AddQueue(t,false));
        }
        if(t.Podcast==null && !station && t.Artist.Length>0) Item(Lang.T("Link zum Teilen kopieren"),"\uE72D",()=>Run(()=>ShareTrack(t)));
        if(current && Shown?.Id==t.Id) Item(Lang.T("Angaben zum Titel"),"\uE946",ShowFacts);
        if(current && t.Podcast!=null) Item(Lang.T("Zur Sendung"),"\uE8D6",()=>OpenArtist(t,anchor));
        if(t.Stream is {} entry && server!=null)
        {
            if(HasHeart(t)) Item(Liked(t)?Lang.T("Aus Favoriten entfernen"):Lang.T("Zu Favoriten hinzufügen"),Liked(t)?"\uEB52":"\uEB51",()=>ToggleHeart(t));
            fly.Items.Add(ServerItem(entry,true));
            if(t.Album.Length>0) Under(Lang.T("Zum Album"),t.Album,"\uE93C",()=>OpenAlbum(t));
            Under(Lang.T("Zum Künstler"),t.Artist,"\uE77B",()=>OpenArtist(t,anchor));
            if(BlockEntry(Names(t).FirstOrDefault()) is { } block) fly.Items.Add(MenuItem(block.Label,block.Run,"\uE8F8"));
        }
        if(own && server is {LibraryOnly:false})
        {
            if(VideoOf(t)!=null) Item(Lang.T("Musikvideo ansehen"),"\uE714",()=>ShowVideoOf(t));
            else Item(Lang.T("Musikvideo suchen"),"\uE714",()=>Open(VideoSearchView(t.Artist+" "+t.Title)));
        }
        if(own)
        {
            if(HasHeart(t)) Item(likes.Contains(t.Id)?Lang.T("Aus Favoriten entfernen"):Lang.T("Zu Favoriten hinzufügen"),likes.Contains(t.Id)?"\uEB52":"\uEB51",()=>ToggleLike(t));
            var choices=playlists.Where(p=>p.Writable).ToArray();
            if(choices.Length>0)
            {
                var sub=new MenuFlyoutSubItem{Text=Lang.T("Zu Playlist hinzufügen"),Icon=new FontIcon{Glyph="\uE710"}};
                foreach(var list in choices)
                {
                    var option=new MenuFlyoutItem{Text=list.Title,IsEnabled=!list.TrackIds.Contains(t.Id)};
                    option.Click+=async(_,_)=>await ChangeList(list.Name,t,false);
                    sub.Items.Add(option);
                }
                fly.Items.Add(sub);
            }
            if(!current && detail?.List is {Writable:true} open)
                Item(Lang.T("Aus dieser Playlist entfernen"),"\uE738",async()=>await ChangeList(open.Name,t,true));
            if(!current && !selecting && CanSelect && Downtify.Deletable([t]).Length>0)
                Item(Lang.T("Auswählen"),"\uE762",()=>StartSelection(t));
            if(server!=null && offline!=null)
                {
                var kept=offline.Find(t)!=null;
                var busy=!kept && saving.Contains(t.Id);
                var item=Entry(kept?Lang.T("Lokale Kopie entfernen"):busy?Waiting?Lang.T("Wartet auf eine nicht getaktete Verbindung"):Lang.T("Wird auf diesem PC gespeichert …"):Icons.PcText,kept?"\uE74D":Icons.ToPc,()=>Store(t));
                item.IsEnabled=!busy;
                fly.Items.Add(item);
            }
            fly.Items.Add(new MenuFlyoutSeparator());
            if(FindAlbum(t)!=null) Under(Lang.T("Zum Album"),t.Album,"\uE93C",()=>OpenAlbum(t));
            Under(Lang.T("Zum Künstler"),t.Artist,"\uE77B",()=>OpenArtist(t,anchor));
        }
        if(ShowInPlaylist(t) is {} shown) fly.Items.Add(shown);
        if(!station) ExtendSongMenu(t,fly.Items);
        if(fromNet && t.Stream==null && BlockEntry(Names(t).FirstOrDefault()) is { } unwanted) fly.Items.Add(MenuItem(unwanted.Label,unwanted.Run,"\uE8F8"));
        ShowMenu(fly,anchor,at);
    }

    // Die Angaben zum laufenden Titel stehen im großen Player.
    private void ShowFacts()
    {
        (playerTab,bigPanel)=(3,true);
        if(page=="Player"){ArrangeBig();DisplayPlayer();} else Go("Player",remember:true);
    }

    // Menüzeile mit dem Namen klein darunter. Das kann der Standardeintrag nicht, deshalb bekommt sein Textfeld
    // beim Erscheinen eine zweite Zeile.
    private static MenuFlyoutItem Named(string label,string name,string glyph,Action action)
    {
        var item=Entry(label,glyph,action);
        TwoLines(item,label,name);
        return item;
    }

    private static void TwoLines(MenuFlyoutItem item,string label,string name)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item,label+" · "+name);
        item.Loaded+=(_,_)=>
        {
            if(Field(item) is not { } text)return;
            text.MaxWidth=280;
            text.TextTrimming=TextTrimming.CharacterEllipsis;
            text.Inlines.Clear();
            text.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run{Text=label});
            text.Inlines.Add(new Microsoft.UI.Xaml.Documents.LineBreak());
            text.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run{Text=name,FontSize=12,Foreground=(Brush)Application.Current.Resources["Muted"]});
        };

        static TextBlock? Field(DependencyObject root)
        {
            for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=VisualTreeHelper.GetChild(root,i);
                if(child is TextBlock {Name:"TextBlock"} found)return found;
                if(Field(child) is { } deeper)return deeper;
            }
            return null;
        }
    }

    // „Auf den Server laden“ im Menü, mit dem Stand: unterwegs oder schon dort.
    private MenuFlyoutItem ServerItem(CatalogEntry entry,bool icon)
    {
        var (there,busy)=(Arrived(entry),Sending(entry));
        var item=Entry(there?Lang.T("Auf deinem Server"):busy?Lang.T("Wird auf den Server geladen …"):Icons.ServerText,
            icon?there?Icons.OnServer:Icons.ToServer:null,()=>Run(()=>Download([entry],entry.Name)));
        item.IsEnabled=!there && !busy;
        return item;
    }

    private async void Store(Track t)
    {
        if(offline is not { } cache || server is not { } api || !saving.Add(t.Id))return;
        try
        {
            if(cache.Find(t)!=null)
            {
                if(!await ConfirmOnce("copy",Lang.T("Lokale Kopie entfernen?"),t.Title+Lang.T(" bleibt auf dem Server verfügbar."),Lang.T("Entfernen"),danger:false) || api!=server)return;
                // Selbst entfernt: Keine gemerkte Playlist holt den Titel wieder.
                cache.Change(m=>m.Removed.Add(t.Id));
                cache.Remove(t);
                if(page=="Offline")Filter();
                Message(Notice,Lang.T("Lokale Kopie entfernt · ")+t.Title);
            }
            else
            {
                cache.Change(m=>m.Removed.Remove(t.Id));
                var ct=storing.Token;
                ShowLoads();
                await FreeNetwork(ct);
                if(api!=server)return;
                Message(Notice,Lang.T("Wird auf diesem PC gespeichert · ")+t.Title);
                await cache.Save(api,t,ct);
                // Ohne Netz soll der gespeicherte Titel genauso laut sein.
                _ = Measure(t);
                if(api==server) Message(Notice,Lang.T("Auf diesem PC gespeichert · ")+t.Title);
            }
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(api==server)HandleError(ex);}
        finally {saving.Remove(t.Id); ShowLoads(); ShowSideGroups();}
    }

    private async void ToggleLike(Track t)
    {
        if(editing || !t.InLibrary)return;
        var api=server;
        var liked=!likes.Contains(t.Id);
        try
        {
            editing=true;
            if(api!=null)await api.Like(t.Id,liked,lifetime.Token);
            if(server!=api)return;
            if(liked)likes.Insert(0,t.Id); else likes.Remove(t.Id);
            ShowLoads();
            ShowLikes();
            Message(Notice,liked?Lang.T("Zu Favoriten hinzugefügt · ")+t.Title:Lang.T("Aus Favoriten entfernt · ")+t.Title);
        }
        catch(Exception ex){if(api==server)HandleError(ex);}
        finally {editing=false;}
    }
    // Was die Favoriten zeigt und gerade offen ist, gleich nachziehen.
    private void ShowLikes()
    {
        if(page=="Likes")Filter();
        else if(page=="Home")DrawHome();
    }
    private void LikeCurrent(object sender,RoutedEventArgs e)
    {
        if(Shown is { } t) ToggleHeart(t);
    }
    private void LoadCurrent(object sender,RoutedEventArgs e)
    {
        if(Shown?.Stream is { } entry && !Arrived(entry) && !Sending(entry)) Run(()=>Download([entry],entry.Name),CurrentServer);
    }

    private void SearchKey(object sender,KeyRoutedEventArgs e)
    {
        if(e.Key!=VirtualKey.Enter) return;
        if(page=="Search") NoteSearch();
        if(!CatalogAllowed) return;
        e.Handled=true;
        SearchNow();
    }
    private async void DownloadEpisode(Track t,bool play)
    {
        if(t.Podcast is not { } ep || server is not { } api || shows.FirstOrDefault(s=>s.Name==t.Artist)?.Podcast is not { } show)return;
        if(!await Confirm(Lang.T("Folge auf dem Server speichern?"),t.Title,Lang.T("Laden")) || server!=api)return;
        var ct=view.Token;
        try
        {
            Message(Notice,Lang.T("Folge wird geladen …"));
            var downloaded=await api.FetchEpisode(ep.Id,ct);
            if(ct.IsCancellationRequested || server!=api)return;
            // Die Antwort kennt das Bild aus dem Feed nicht.
            var updated=Music.EpisodeTrack(show,downloaded with { ArtworkUrl=ep.ArtworkUrl });
            Message(Notice);
            if(play && downloaded.Filename!=null) { queue.Set([updated],updated); PlayChosen(updated); }
        }
        catch(Exception ex){if(!ct.IsCancellationRequested)HandleError(ex);}
    }
}
