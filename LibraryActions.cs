using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private int catalogVersion;
    private readonly HashSet<string> saving = new();
    private bool syncing, editing;
    private string? heartId;

    private async Task SyncExtras()
    {
        if (server is not { } api || syncing) return;
        syncing=true;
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
                Read("Favoriten",async()=>{var data=await api.Favorites(ct);if(server==api)likes=data.ToList();}),
                Read("Playlists",async()=>{var data=await api.Playlists(ct);if(server==api)playlists=data;}),
                Read("Podcasts",async()=>{
                    if(!api.HasPodcasts)return;
                    var data=await api.Podcasts(ct);
                    if(server==api)shows=data.Select(s=>new Shelf(s.Name,s.EpisodeCount==1 ? "1 Folge" : s.EpisodeCount+" Folgen",[],Podcast:s)).ToArray();
                }));
            if(server!=api || closed)return;
            Reindex(); RefreshView(); UpdateHeart();
            if(errors.Count>0)Message(Notice,"Nicht geladen · "+string.Join(", ",errors));
        }
        finally {syncing=false;}
    }

    private void UseOffline(object sender,RoutedEventArgs e)
    {
        connecting?.Cancel();
        try
        {
            var items=offline?.Read() ?? [];
            if(items.Length==0){Message(LoginError,"Keine gespeicherten Titel vorhanden.");return;}
            offlineMode=true; ShowLibrary(items);
        }
        catch {Message(LoginError,"Die lokalen Kopien konnten nicht gelesen werden.");}
    }

    private async Task<bool> Confirm(string title,string text,string action)
    {
        var dialog=new ContentDialog{Title=title,Content=text,PrimaryButtonText=action,
            CloseButtonText="Abbrechen",XamlRoot=Root.XamlRoot,RequestedTheme=ElementTheme.Dark};
        return await dialog.ShowAsync()==ContentDialogResult.Primary;
    }

    private async void NewPlaylist(object sender,RoutedEventArgs e)
    {
        var input=new TextBox{Header="Name",MaxLength=120,PlaceholderText="Meine Playlist"};
        var d=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=ElementTheme.Dark,
            Title=server==null?"Playlist für diese Sitzung":"Playlist erstellen",Content=input,
            PrimaryButtonText="Erstellen",CloseButtonText="Abbrechen",DefaultButton=ContentDialogButton.Primary};
        var api=server;
        if(await d.ShowAsync()!=ContentDialogResult.Primary || api!=server)return;
        var name=input.Text.Trim();
        if(name.Length==0 || playlists.Any(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)))
        {Message(Notice,"Bitte wähle einen neuen, eindeutigen Namen.");return;}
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
                else if(remove)await api.Remove(name,track.Id,occurrence,lifetime.Token);
                else await api.Add(name,track.Id,lifetime.Token);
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
            Message(Notice, track==null ? "Playlist erstellt · "+name : "Playlist aktualisiert · "+name);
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
    private void ShowSongMenu(Track t,FrameworkElement anchor)
    {
        var fly=new MenuFlyout();
        void Item(string label,Action action)
        {
            var option=new MenuFlyoutItem{Text=label};
            option.Click+=(_,_)=>action();
            fly.Items.Add(option);
        }
        if(t.Podcast is {Filename:null})
            Item("Folge auf Server laden",()=>DownloadEpisode(t,false));
        else
        {
            Item("Als Nächstes spielen",()=>AddQueue(t,true));
            Item("In die Warteschlange",()=>AddQueue(t,false));
        }
        if(t.Stream is {} entry && server!=null)
        {
            Item("Auf dem Server speichern",()=>SaveToServer(entry));
            Item("Zum Künstler",()=>OpenArtist(t));
        }
        if(t.InLibrary)
        {
            Item(likes.Contains(t.Id)?"Aus Favoriten entfernen":"Zu Favoriten hinzufügen",()=>ToggleLike(t));
            var choices=playlists.Where(p=>p.Writable).ToArray();
            if(choices.Length>0)
            {
                var sub=new MenuFlyoutSubItem{Text="Zu Playlist hinzufügen"};
                foreach(var list in choices)
                {
                    var option=new MenuFlyoutItem{Text=list.Name,IsEnabled=!list.TrackIds.Contains(t.Id)};
                    option.Click+=async(_,_)=>await ChangeList(list.Name,t,false);
                    sub.Items.Add(option);
                }
                fly.Items.Add(sub);
            }
            if(detail?.List is {Writable:true} current)
                Item("Aus dieser Playlist entfernen",async()=>await ChangeList(current.Name,t,true));
            if(server!=null && offline!=null)
                Item(offline.Find(t)==null?"Offline verfügbar machen":"Lokale Kopie entfernen",()=>Store(t));
            fly.Items.Add(new MenuFlyoutSeparator());
            if(FindAlbum(t)!=null) Item("Zum Album",()=>OpenAlbum(t));
            Item("Zum Künstler",()=>OpenArtist(t));
        }
        fly.ShowAt(anchor);
    }

    private async void Store(Track t)
    {
        if(offline is not { } cache || server is not { } api || !saving.Add(t.Id))return;
        try
        {
            if(cache.Find(t)!=null)
            {
                if(!await Confirm("Lokale Kopie entfernen?",t.Title+" bleibt auf dem Server verfügbar.","Entfernen") || api!=server)return;
                cache.Remove(t);
                if(page=="Offline")Filter();
                Message(Notice,"Lokale Kopie entfernt · "+t.Title);
            }
            else
            {
                Message(Notice,"Wird offline gespeichert · "+t.Title);
                await cache.Save(api,t,lifetime.Token);
                if(api==server) Message(Notice,"Offline verfügbar · "+t.Title);
            }
        }
        catch(Exception ex){if(api==server)HandleError(ex);}
        finally {saving.Remove(t.Id);}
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
            UpdateHeart();
            if(page=="Likes")Filter();
            Message(Notice,liked?"Zu Favoriten hinzugefügt · "+t.Title:"Aus Favoriten entfernt · "+t.Title);
        }
        catch(Exception ex){if(api==server)HandleError(ex);}
        finally {editing=false;}
    }
    private void LikeCurrent(object sender,RoutedEventArgs e)
    {
        if(queue.Current is { } t)ToggleLike(t);
    }
    private void UpdateHeart()
    {
        heartId=queue.Current?.Id;
        CurrentHeart.IsEnabled=queue.Current is {InLibrary:true};
        var selected=queue.Current is { } t && likes.Contains(t.Id);
        ((FontIcon)CurrentHeart.Content).Glyph=selected?"\uEB52":"\uEB51";
        CurrentHeart.Foreground=selected?Ink(255,123,164):Ink(235,235,240);
    }

    private void SearchKey(object sender,KeyRoutedEventArgs e)
    {
        if(e.Key==VirtualKey.Enter && server is {LibraryOnly:false})
        {e.Handled=true; CatalogSearch(sender,e);}
    }
    private async void CatalogSearch(object sender,RoutedEventArgs e)
    {
        if(server is not {LibraryOnly:false} api)return;
        if(RemoteRows.Visibility==Visibility.Visible){Filter();return;}
        var q=Search.Text.Trim();
        if(q.Length==0){Search.Focus(FocusState.Programmatic);return;}
        var ct=view.Token;
        int version=++catalogVersion;
        Message(Notice,"Katalog wird durchsucht …");
        try
        {
            var data=await api.SearchCatalog(q,ct);
            if(ct.IsCancellationRequested || version!=catalogVersion || server!=api)return;
            Message(Notice);
            Summary.Text=data.Length+" Katalogtreffer";
            CatalogButton.Content="Mediathek";
            Order.Visibility=PlayAll.Visibility=ShuffleAll.Visibility=Songs.Visibility=Visibility.Collapsed;
            RemoteRows.Visibility=Visibility.Visible;
            RemoteRows.IsItemClickEnabled=true;
            Empty.Text="";
            RemoteRows.ItemsSource=data.Select(r=>
            {
                var known=Known(r);
                return new RemoteRow(r.Name,r.By,known!=null?"In der Mediathek":r.Duration>0?Track.Clock(r.Duration):"",r,known==null,r.Cover);
            }).ToArray();
            Empty.Text=data.Length==0?"Keine Katalogtreffer.":"";
        }
        catch(Exception ex){if(!ct.IsCancellationRequested && version==catalogVersion) HandleError(ex);}
    }
    private Track? Known(CatalogEntry entry) => library.FirstOrDefault(t =>
        t.Title.Equals(entry.Name,StringComparison.OrdinalIgnoreCase)
        && (entry.By.Contains(t.Artist,StringComparison.OrdinalIgnoreCase) || t.Artist.Contains(entry.By,StringComparison.OrdinalIgnoreCase)));

    // Ein Klick spielt sofort: aus der Mediathek oder gestreamt, ohne etwas zu speichern.
    private void RemoteClick(object sender,ItemClickEventArgs e)
    {
        if(e.ClickedItem is not RemoteRow {Entry: {} clicked} || server is null) return;
        var rows=(RemoteRows.ItemsSource as RemoteRow[]) ?? [];
        var tracks=rows.Where(r=>r.Entry!=null).Select(r=>(r.Entry!,Track:Known(r.Entry!) ?? r.Entry!.ToTrack())).ToArray();
        var first=tracks.FirstOrDefault(x=>ReferenceEquals(x.Item1,clicked)).Track;
        if(first==null)return;
        queue.Set(tracks.Select(x=>x.Track),first);
        StartTrack(first);
    }

    private void SaveRemote(object sender,RoutedEventArgs e)
    {
        if(sender is Button {DataContext:RemoteRow {Entry: {} entry}}) SaveToServer(entry);
    }

    private async void SaveToServer(CatalogEntry entry)
    {
        if(server is not { } api) return;
        if(!await Confirm("Auf dem Server speichern?",entry.Name+" · "+entry.By+"\n\nNur für Inhalte, die du herunterladen darfst.","Auftrag starten") || api!=server)return;
        try
        {
            var count=await api.Enqueue(entry,lifetime.Token);
            if(api!=server)return;
            Message(Notice,count>0 ? "Wird auf dem Server geladen und erscheint dann in der Mediathek · "+entry.Name
                : "Dieser Titel ist bereits in deiner Mediathek.");
        }
        catch(Exception ex){if(api==server)HandleError(ex);}
    }
    private async void WatchJobs(CancellationToken ct)
    {
        if(server is not { } api)return;
        RemoteRows.IsItemClickEnabled=false;
        try
        {
            while(!ct.IsCancellationRequested)
            {
                var rows=await api.Jobs(ct);
                if(ct.IsCancellationRequested)return;
                RemoteRows.ItemsSource=rows.Select(j=>new RemoteRow(j.Name,"Downtify",j.State)).ToArray();
                Summary.Text=rows.Count(r=>r.Status is "queued" or "downloading")+" aktiv  ·  "+rows.Length+" insgesamt";
                Empty.Text=rows.Length==0?"Keine Serveraufträge.":"";
                await Task.Delay(TimeSpan.FromSeconds(4),ct);
            }
        }
        catch(Exception ex){if(!ct.IsCancellationRequested) HandleError(ex);}
    }

    private async void DownloadEpisode(Track t,bool play)
    {
        if(t.Podcast is not { } ep || server is not { } api || detail?.Podcast is not { } show)return;
        if(!await Confirm("Folge auf dem Server speichern?",t.Title,"Laden") || server!=api)return;
        var ct=view.Token;
        try
        {
            Message(Notice,"Folge wird geladen …");
            var downloaded=await api.FetchEpisode(ep.Id,ct);
            if(ct.IsCancellationRequested || server!=api)return;
            var updated=Music.EpisodeTrack(show,downloaded);
            detail=detail with {Tracks=detail.Tracks.Select(x=>x.Id==t.Id?updated:x).ToArray()};
            Filter(); Message(Notice);
            if(play && downloaded.Filename!=null)PlayFrom(updated);
        }
        catch(Exception ex){if(!ct.IsCancellationRequested)HandleError(ex);}
    }
}
