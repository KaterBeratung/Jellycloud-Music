#if DEBUG
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private async void ShowFixture(object sender,RoutedEventArgs e)
    {
        Root.Loaded-=ShowFixture;
        if(server!=null || busy || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JellycloudMusic","session.dat")))return;
        if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_SERVER") is { Length: >0 } address){await CaptureServer(address);return;}
        try
        {
            server=new Core.Downtify("http://127.0.0.1:45819");
            var account=await server.ConnectAsync("test","local",null,null,default);
            offline=new Core.Offline(account,Path.Combine(Environment.CurrentDirectory,"obj","fixture"));
            ShowLibrary(await server.LibraryAsync(false,default));
            await SyncExtras();
            await Capture("home");
            Go("Albums"); await Capture("albums");
            Go("Tracks"); await Capture("tracks");
            Enter(FindArtist("Studio Nord")!); await Capture("artist");
            Enter(albums.First()); await Capture("album");
            Go("Search"); Search.Text="lo"; await Capture("search");
            Go("Lists"); await Capture("playlists");
            Go("Detail",lists.First()); await Capture("detail");
            Go("Tracks"); PlayFrom(visible[0]); await Task.Delay(3500);
            Message(Notice); QueueView(this,e); await Capture("now");
            LyricsView(this,e); await Capture("text");
            Go("Settings"); await Capture("settings");
            SettingsPane.ChangeView(null,900,null,true); await Capture("settings2");
            ThemeBox.SelectedItem="Midnight Blue"; AccentBox.SelectedItem="Grün"; Go("Settings"); await Capture("blue");
            Go("Home"); await Capture("bluehome");
            ThemeBox.SelectedItem="Midnight"; AccentBox.SelectedItem="Lavendel";
            var scale=Root.XamlRoot.RasterizationScale;
            AppWindow.Resize(new((int)(510*scale),(int)(680*scale)));
            await Capture("compact");
            Go("Tracks"); await Capture("smalltracks");
            Go("Detail",albums.First()); await Capture("smallalbum");
            Go("Settings"); await Capture("smallsettings");
            Go("Home");
            File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
        }
        catch(Exception ex){File.WriteAllText("obj/fixture-error.log",ex.ToString());}
    }
    // Fotografiert alle Seiten gegen einen echten lokalen Downtify-Server.
    private async Task CaptureServer(string address)
    {
        try
        {
            server=new Core.Downtify(address);
            var account=await server.ConnectAsync("admin","downtify",null,null,default);
            offline=new Core.Offline(account,Path.Combine(Environment.CurrentDirectory,"obj","fixture"));
            ShowLibrary(await server.LibraryAsync(false,default));
            await SyncExtras();
            var width=int.TryParse(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_WIDTH"),out var w)?w:0;
            if(width>0){var s=Root.XamlRoot.RasterizationScale;AppWindow.Resize(new((int)(width*s),(int)(760*s)));}
            async Task Shot(string name)
            {
                await Task.Delay(700);
                await Capture(name);
                File.AppendAllText("obj/pages.log",name+" · "+Notice.Text+Environment.NewLine);
            }
            async Task Page(string name,View view){Open(view);await Shot(name);}
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_MOTION")=="1")
            {
                await CaptureMotion(Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            // Nur anmelden und stehen lassen, etwa für Klicktests von außen.
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_IDLE")=="1"){Go("Lists");File.WriteAllText("obj/fixture-done.txt","bereit");return;}
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_ONLINE") is { Length: >0 } query)
            {
                await CaptureOnline(query,Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_NEW")=="1")
            {
                await CaptureNew(Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            await Shot("home");
            Go("Tracks"); await Shot("tracks");
            Go("Albums"); await Shot("albums");
            Enter(albums.First()); await Shot("album");
            if(!lists.Any())
            {
                await server.Post("api/v1/playlists",new{name="Testliste"},default);
                await server.Post("api/v1/playlists/tracks",new{name="Testliste",add=visible.Select(t=>t.Id).ToArray()},default);
                await SyncExtras();
            }
            if(lists.FirstOrDefault() is { } list){Go("Detail",list); await Shot("playlist");}
            Go("Lists"); await Shot("playlists");
            Go("Tracks"); PlayFrom(visible[0]); await Task.Delay(1500);
            SetShuffle(true); await Shot("playing");
            QueueView(this,new RoutedEventArgs()); await Shot("now");
            SimilarView(this,new RoutedEventArgs()); await Task.Delay(2500); await Shot("similar");
            CreditsView(this,new RoutedEventArgs()); await Shot("credits");
            await Page("discover",DiscoverView()); await Task.Delay(2000); await Shot("discover2");
            await Page("downloads",DownloadsView());
            await Page("watches",WatchesView());
            await Page("podcasts",PodcastsView());
            await Page("stats",StatsView());
            await Page("manage",ManageView());
            await Page("account",AccountView());
            await Page("devices",DevicesView());
            await Page("sessions",SessionsView());
            await Page("listenbrainz",ListenBrainzView());
            await Page("users",UsersView());
            await Page("activity",ActivityView());
            await Page("system",SystemView());
            await Page("trash",TrashView());
            await Page("maintenance",MaintenanceView());
            await Page("tools",ToolsView());
            await Page("lowbitrate",LowBitrateView());
            await Page("visibility",VisibilityView());
            await Page("backups",BackupsView());
            await Page("settingsgroups",SettingsGroupsView());
            var number=0;
            foreach(var group in SettingGroups) await Page("group"+number++,SettingsGroupView(group));
            await Page("youtube",YoutubeView());
            await Page("notifications",NotificationsView());
            await Page("radio",RadioView());
            File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
        }
        catch(Exception ex){File.WriteAllText("obj/fixture-error.log",ex.ToString());}
    }
    // Suchen, Künstlerseite, Direktdownload und Wiedergabe vom Server, mit frei lizenzierter Musik.
    private async Task CaptureOnline(string query,Func<string,Task> shot)
    {
        var api=server!;
        Open(OnlineSearchView(query)); await Task.Delay(9000); await shot("search");
        Open(ArtistView(null,query)); await Task.Delay(9000); await shot("artist");
        Press(n=>n=="Mehr anzeigen"); await Task.Delay(1500); ViewPane.ChangeView(null,380,null,true); await Task.Delay(1500); await shot("artistmore");
        Press(n=>n=="Alben"); await Task.Delay(2000); ViewPane.ChangeView(null,900,null,true); await Task.Delay(2500); await shot("artistdisco");
        Bottom(ViewPane); await Task.Delay(3000); await shot("artistbottom");
        ViewPane.ChangeView(null,0,null,true); await Task.Delay(1000);
        Press(n=>n=="Alle Titel"); await Task.Delay(9000); await shot("artistsongs");
        Press(n=>n=="Weitere Titel anzeigen"); await Task.Delay(2000); Bottom(ViewPane); await Task.Delay(2000); await shot("artistsongsmore");
        Back(this,new RoutedEventArgs()); await Task.Delay(9000);
        Press(n=>n=="Alle anzeigen"); await Task.Delay(5000); await shot("releases");
        if(FindArtist(query) is { } mine){Enter(mine); await Task.Delay(6000); await shot("libraryartist");}
        if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_ARTIST")=="1")return;
        var found=await api.SearchCatalog(query,default);
        var song=found.First(e=>e.Duration is >30 and <400);
        File.AppendAllText("obj/pages.log","Song: "+song.Name+" / "+song.By+Environment.NewLine);
        await Download([song],song.Name); await shot("queued");
        for(var i=0;i<60 && Known(song)==null;i++){await Task.Delay(2000);if(i%3==0)await RefreshLibrary();}
        File.AppendAllText("obj/pages.log","In der Mediathek: "+(Known(song)!=null)+Environment.NewLine);
        Open(DownloadsView()); await shot("downloaded");
        var other=found.Where(e=>e.Duration is >30 and <400 && e.Name!=song.Name).Take(1).ToArray();
        PlayEntries(other,0,"Test",null);
        for(var i=0;i<30;i++)
        {
            await Task.Delay(1000);
            if(i%2==0)File.AppendAllText("obj/pages.log",$"Stream {i}s lädt={loading!=null} Quelle={media!=null} Puffer={audioBuffer?.Size} Länge={player.PlaybackSession.NaturalDuration.TotalSeconds:0} Hinweis={Notice.Text}"+Environment.NewLine);
            if(loading==null && i>4)break;
        }
        await shot("stream");
        await api.Post("api/v1/playlists/tracks",new{name="Testliste",add=library.Select(t=>t.Id).ToArray()},default);
        await SyncExtras(); Go("Detail",lists.First()); await shot("mosaic");
        Go("Home"); await shot("home2");
    }
    private async Task CaptureMotion(Func<string,Task> shot)
    {
        var failures=0;
        void Try(string what,Action act)
        {
            try{act();}
            catch(Exception ex){if(failures++<20)File.AppendAllText("obj/pages.log",what+": "+ex.Message.Split('\n').Last().Trim()+Environment.NewLine);}
        }
        int Touch(DependencyObject at)
        {
            var count=0;
            if(at is UIElement element && at is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
            {
                count++;
                var name=element.GetType().Name+" "+(element as FrameworkElement)?.Name;
                Try("Größe "+name,()=>Motion.Scale(element,1));
                Try("Sprung "+name,()=>Motion.Pop(element));
                Try("Blende "+name,()=>{var before=element.Opacity;Motion.Reveal(element,true);element.Opacity=before;});
            }
            if(at is FrameworkElement part && part.Name is "TileCover")Try("Kachel",()=>Motion.Scale(part,1.04f));
            for(var i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(at);i++)count+=Touch(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(at,i));
            return count;
        }
        async Task Step(string name)
        {
            await Task.Delay(2500);
            var touched=Touch(Root);
            Try("Play-Zeichen",()=>{PlayBadge.Lift(Root,true);PlayBadge.Lift(Root,false);});
            await shot(name);
            File.AppendAllText("obj/pages.log",$"{name}: {touched} Elemente bewegt, {failures} Fehler"+Environment.NewLine);
        }
        await Step("home");
        Go("Albums"); await Step("albums");
        Go("Tracks"); await Step("tracks");
        Go("Lists"); await Step("lists");
        if(lists.FirstOrDefault() is { } list){Go("Detail",list); await Step("playlist");}
        Enter(albums.First()); await Step("album");
        if(FindArtist("Kevin MacLeod") is { } mine){Enter(mine); await Step("libraryartist");}
        Open(ArtistView(null,"Kevin MacLeod")); await Task.Delay(8000); await Step("artist");
        await Page(DiscoverView()); await Step("discover");
        Go("Settings"); await Step("settings");
        Go("Tracks"); PlayFrom(visible[0]); await Task.Delay(1500); QueueView(this,new RoutedEventArgs()); await Step("player");
        ShowExpandHint(this,new RoutedEventArgs()); HideExpandHint(this,new RoutedEventArgs()); await Step("hint");
        async Task Page(View view){Open(view);await Task.Delay(6000);}
        var window=WinRT.Interop.WindowNative.GetWindowHandle(this);
        File.AppendAllText("obj/pages.log",$"Taskleiste: angelegt={taskbar?.Added}"+Environment.NewLine);
        Go("Tracks"); PlayFrom(visible[0]); await Task.Delay(1500);
        async Task Click(TaskbarButton button)
        {
            var before=$"Stelle={queue.Index} Favorit={CurrentHeart.IsActive}";
            SendMessage(window,0x0111,(nuint)(0x1800<<16|(int)button),0);
            await Task.Delay(2000);
            File.AppendAllText("obj/pages.log",$"{button}: {before} → Stelle={queue.Index} Favorit={CurrentHeart.IsActive} angelegt={taskbar?.Added}"+Environment.NewLine);
        }
        await Click(TaskbarButton.Next);
        await Click(TaskbarButton.Previous);
        await Click(TaskbarButton.Like);
        await Click(TaskbarButton.Like);
        var names=new[]{"like","liked","previous","play","pause","next"};
        const int Edge=56, Gap=16;
        var sheet=new byte[(Edge+Gap)*names.Length*(Edge+Gap)*4];
        var line=(Edge+Gap)*names.Length*4;
        for(var i=0;i<sheet.Length;i+=4){sheet[i]=sheet[i+1]=sheet[i+2]=40;sheet[i+3]=255;}
        for(var n=0;n<names.Length;n++)
        {
            var icon=Taskbar.Draw(names[n],Edge,255);
            for(var y=0;y<Edge;y++)for(var x=0;x<Edge;x++)
            {
                var at=(y+Gap/2)*line+(n*(Edge+Gap)+Gap/2+x)*4;
                var alpha=icon[(y*Edge+x)*4+3];
                for(var c=0;c<3;c++)sheet[at+c]=(byte)(40+(215*alpha)/255);
            }
        }
        using var output=File.Create("obj/taskbar.png");
        using var ras=output.AsRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,ras);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)(line/4),(uint)(Edge+Gap),96,96,sheet);
        await encoder.FlushAsync();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessage(IntPtr window,uint message,nuint wParam,nint lParam);
    // Drückt den ersten Knopf der Seite, dessen Name passt.
    private void Press(Func<string,bool> wanted)
    {
        bool Look(DependencyObject at)
        {
            if(at is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase b)
            {
                var name=Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b);
                if(wanted(name.Length>0?name:b.Content as string??""))
                {
                    var peer=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(b);
                    ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
                    return true;
                }
            }
            for(var i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(at);i++)
                if(Look(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(at,i)))return true;
            return false;
        }
        if(!Look(ViewPane))File.AppendAllText("obj/pages.log","Knopf nicht gefunden"+Environment.NewLine);
    }
    // Mixe, Playlist-Kopf, Menü und Dialog, Einstellungen und mitlaufender Liedtext.
    private async Task CaptureNew(Func<string,Task> shot)
    {
        var api=server!;
        if(!lists.Any(x=>x.List!.Mine && x.Tracks.Length>=3))
        {
            if(!lists.Any(x=>x.List!.Title=="Testliste"))await api.Post("api/v1/playlists",new{name="Testliste"},default);
            await api.Post("api/v1/playlists/tracks",new{name="Testliste",add=library.Select(t=>t.Id).ToArray()},default);
            await SyncExtras();
        }
        var list=lists.First(x=>x.List!.Mine && x.Tracks.Length>=3);
        Go("Home"); await Task.Delay(12000); await shot("home");
        Bottom(HomePane); await shot("homebottom");
        Go("Detail",list); await shot("playlist");
        ShelfMenu(list,ViewPane); await Popup("menu");
        _=AddSongs(list.List!); await Popup("addsongs");
        Open(MixView(list.List!.Title,list.Tracks)); await Task.Delay(12000); await shot("mix");
        Go("Settings"); await Task.Delay(2000); await shot("settings");
        SettingsPane.ChangeView(null,SettingsPane.ScrollableHeight/2,null,true); await shot("settingsmiddle");
        Bottom(SettingsPane); await shot("settingsbottom");
        await shot("lyricsbefore");
        player.MediaFailed+=(_,e)=>File.AppendAllText("obj/pages.log",$"Medienfehler: {e.Error} {e.ErrorMessage} {e.ExtendedErrorCode?.HResult:X8}"+Environment.NewLine);
        Go("Tracks"); await shot("tracks"); PlayFrom(visible[0]); await Task.Delay(2500);
        QueueView(this,new RoutedEventArgs()); LyricsView(this,new RoutedEventArgs()); await Task.Delay(2500);
        if(media!=null)player.PlaybackSession.Position=TimeSpan.FromSeconds(6.5);
        // Ohne Audiogerät läuft nichts: Dann die Markierung direkt an diese Stelle setzen.
        else Highlight(6.5);
        await Task.Delay(1200);
        File.AppendAllText("obj/pages.log",$"Wiedergabe: lädt={loading!=null} Quelle={media!=null} Zustand={player.PlaybackSession.PlaybackState} Position={player.PlaybackSession.Position.TotalSeconds:0.0} Länge={player.PlaybackSession.NaturalDuration.TotalSeconds:0} Zeile={lyricLine}"+Environment.NewLine);
        await shot("lyrics");
        Follow(false); await Task.Delay(2500); await shot("lyricsfree");
        SyncLyrics(this,new RoutedEventArgs()); LyricsLater(this,new RoutedEventArgs()); await Task.Delay(1200); await shot("lyricsshifted");
        LyricsReset(this,new RoutedEventArgs());
        ShowExpandHint(this,new RoutedEventArgs()); await shot("hint"); HideExpandHint(this,new RoutedEventArgs());
        QueueView(ExpandButton,new RoutedEventArgs()); await shot("collapsed");
        // Am Ende der Warteschlange muss es zufällig weitergehen.
        Go("Tracks"); PlayFrom(visible[^1]); await Task.Delay(1500);
        var before=queue.Items.Count; var last=queue.Index; Skip(1); await Task.Delay(1500);
        File.AppendAllText("obj/pages.log",$"Ende der Liste: Titel {before}→{queue.Items.Count}, Stelle {last}→{queue.Index}, läuft {queue.Current?.Title}"+Environment.NewLine);
    }
    private static void Bottom(Microsoft.UI.Xaml.Controls.ScrollViewer pane)=>pane.ChangeView(null,pane.ScrollableHeight,null,true);
    // Menüs und Dialoge liegen außerhalb der Wurzel und werden deshalb einzeln fotografiert.
    private async Task Popup(string name)
    {
        await Task.Delay(900);
        var open=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot);
        File.AppendAllText("obj/pages.log",name+": "+string.Join(", ",open.Select(p=>p.Child?.GetType().Name))+Environment.NewLine);
        if(open.FirstOrDefault(p=>p.Child is FrameworkElement { ActualWidth: >0 })?.Child is FrameworkElement child)await Capture(name,child);
        foreach(var popup in open)
            if(popup.Child is Microsoft.UI.Xaml.Controls.ContentDialog dialog)dialog.Hide();
            else popup.IsOpen=false;
        await Task.Delay(700);
    }
    private async Task Capture(string name,FrameworkElement? element=null)
    {
        await Task.Delay(900);
        var target=new RenderTargetBitmap();
        element??=Root;
        await target.RenderAsync(element,(int)element.ActualWidth,(int)element.ActualHeight);
        var buffer=await target.GetPixelsAsync();
        var data=new byte[buffer.Length];
        using(var reader=Windows.Storage.Streams.DataReader.FromBuffer(buffer))reader.ReadBytes(data);
        using var output=File.Create("obj/"+name+".png");
        using var ras=output.AsRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,ras);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)target.PixelWidth,(uint)target.PixelHeight,96,96,data);
        await encoder.FlushAsync();
    }
}
#endif
