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
            // Nur anmelden und stehen lassen, etwa für Klicktests von außen.
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_IDLE")=="1"){Go("Lists");File.WriteAllText("obj/fixture-done.txt","bereit");return;}
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_ONLINE") is { Length: >0 } query)
            {
                await CaptureOnline(query,Shot);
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
    private async Task Capture(string name)
    {
        await Task.Delay(900);
        var target=new RenderTargetBitmap();
        await target.RenderAsync(Root,(int)Root.ActualWidth,(int)Root.ActualHeight);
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
