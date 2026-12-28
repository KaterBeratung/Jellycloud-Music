#if DEBUG
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private async void ShowFixture(object sender,RoutedEventArgs e)
    {
        Root.Loaded-=ShowFixture;
        if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_LOGIN")=="1"){await CaptureLogin();return;}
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
    // Fotografiert die Anmeldeseite in ihren Zuständen; JELLYCLOUD_DATA zeigt dabei auf einen leeren Ordner.
    private async Task CaptureLogin()
    {
        try
        {
            var width=int.TryParse(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_WIDTH"),out var w)?w:0;
            var height=int.TryParse(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_HEIGHT"),out var h)?h:0;
            if(width>0){var s=Root.XamlRoot.RasterizationScale;AppWindow.Resize(new((int)(width*s),(int)(height*s)));}
            var tag=width>0?"-"+width:"";
            await Task.Delay(1500); await Capture("login"+tag);
            // Größe mehrfach ändern wie beim Ziehen: Bild je Endgröße und die Lage der Spalte dazu.
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_RESIZE")=="1")
            {
                var scale=Root.XamlRoot.RasterizationScale;
                foreach(var (sw,sh) in new[]{(1180,760),(1240,800),(1600,900),(1900,1000),(900,650),(560,820),(1180,760)})
                {
                    AppWindow.Resize(new((int)(sw*scale),(int)(sh*scale))); await Task.Delay(900);
                    var top=SignIn.TransformToVisual(Root).TransformPoint(new(0,0));
                    File.AppendAllText("obj/resize.log",FormattableString.Invariant($"{sw}x{sh} root={Root.ActualWidth:0}x{Root.ActualHeight:0} links={top.X:0} rechts={Root.ActualWidth-top.X-SignIn.ActualWidth:0} oben={top.Y:0} unten={Root.ActualHeight-top.Y-SignIn.ActualHeight:0}\n"));
                    await Capture($"resize-{sw}x{sh}");
                }
            }
            Connect_Click(this,new RoutedEventArgs()); await Task.Delay(200); await Capture("login-missing"+tag);
            Address.Text="http://musik.beispiel.de"; User.Text="alex"; Password.Password="geheim"; await Capture("login-filled"+tag);
            ToggleMode(this,new RoutedEventArgs()); await Task.Delay(300); await Capture("login-code"+tag);
            // Eingefügt mit Kleinbuchstaben und Strich; die ähnlichen Zeichen werden ersetzt.
            Code.Text="k7q-oi"; await Task.Delay(300); await Capture("login-code-half"+tag);
            File.WriteAllText("obj/code.log",Code.Text);
            Code.Text="k7qm-3xpa9"; await Task.Delay(300); File.AppendAllText("obj/code.log"," "+Code.Text);
            Code.Invalid=true; await Capture("login-code-wrong"+tag);
            ToggleMode(this,new RoutedEventArgs()); Address.Text="";
            ShowStart(); await Capture("login-start"+tag);
            ShowForm(); await Capture("login-back"+tag);
            File.WriteAllText("obj/login-done.txt",DateTime.Now.ToString("o"));
        }
        catch(Exception ex){File.WriteAllText("obj/login-error.log",ex.ToString());}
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
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_POLISH")=="1")
            {
                await CapturePolish(Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_SYNC")=="1")
            {
                await CaptureSync(Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_TOOLS")=="1")
            {
                await CaptureTools(Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_SHARE")=="1")
            {
                await CaptureShare(Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_VIDEO")=="1")
            {
                await CaptureVideo(Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_HOVER")=="all")
            {
                await CaptureHoverAll(Shot);
                File.WriteAllText("obj/fixture-done.txt",DateTime.Now.ToString("o"));
                return;
            }
            if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_HOVER")=="1")
            {
                await CaptureHover(Shot);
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
        if(Environment.GetEnvironmentVariable("JELLYCLOUD_UI_DEEZER")=="1"){await CaptureDeezer(shot);return;}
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
    private async Task CaptureDeezer(Func<string,Task> shot)
    {
        void Log(string text)=>File.AppendAllText("obj/pages.log",text+Environment.NewLine);
        var found=await FindPlaylists("lofi",default);
        Log($"Deezer: {found.Length} Playlists, erste: {found.FirstOrDefault()?.Tracks} Titel");
        Open(OnlineSearchView("lofi")); await Task.Delay(9000);
        Bottom(ViewPane); await Task.Delay(2500); Bottom(ViewPane); await shot("deezersearch");
        var searchOffset=ViewPane.VerticalOffset;
        Open(LinkView(found[0].Url)); await Task.Delay(9000); await shot("deezerlist");
        Back(this,new RoutedEventArgs()); await Task.Delay(9000);
        Log($"Zurück zur Suche: Stelle {searchOffset:0} → {ViewPane.VerticalOffset:0}");
        Go("Settings",remember:true); await Task.Delay(1500);
        SettingsPane.ChangeView(null,600,null,true); await Task.Delay(800);
        var settingsOffset=SettingsPane.VerticalOffset; var picture=Backdrop.Source;
        Open(SettingsGroupView("Allgemein")); await Task.Delay(120);
        Log($"Unterseite nach 120 ms: Inhalt={(ViewPane.Content as Microsoft.UI.Xaml.Controls.StackPanel)?.Children.Count} Ring={PageRing.Visibility}");
        await Task.Delay(1500);
        Back(this,new RoutedEventArgs()); await Task.Delay(100);
        Log($"Zurück zu den Einstellungen: Stelle {settingsOffset:0} → {SettingsPane.VerticalOffset:0}, Hintergrund unverändert={ReferenceEquals(picture,Backdrop.Source)}");
        await shot("settingsback");
        Go("Tracks"); await shot("rows");
    }
    // Zeigt die Flächen, die sonst nur unter dem Mauszeiger erscheinen, jeweils am zweiten Stück einer Reihe.
    private async Task CaptureHover(Func<string,Task> shot)
    {
        var plate=Ink(255,255,255,22);
        void Show(DependencyObject at,int place)
        {
            if(at is Microsoft.UI.Xaml.Controls.StackPanel { Width: 180 } card && place==1)card.Background=plate;
            else if(at is Microsoft.UI.Xaml.Controls.Grid { CornerRadius.TopLeft: 16 or 18 } row && place<=1)row.Background=plate;
            else if(at is Microsoft.UI.Xaml.Controls.Primitives.SelectorItem item && place==1)VisualStateManager.GoToState(item,"PointerOver",false);
            else if(at is Microsoft.UI.Xaml.Controls.Button button && (ReferenceEquals(button.Parent,PlaylistLinks)&&place==0 || button.Tag is string && button.FontSize==21))VisualStateManager.GoToState(button,"PointerOver",false);
            var seen=0;
            for(var i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(at);i++)
            {
                var child=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(at,i);
                Show(child,child is FrameworkElement { Visibility: Visibility.Visible }?seen++:-1);
            }
        }
        async Task Hovered(string name,int wait=2500){await Task.Delay(wait);Show(Root,0);await shot(name);}
        await Hovered("hover-home",9000);
        HomePane.ChangeView(null,520,null,true); await Hovered("hover-home2",1500);
        Go("Albums"); await Hovered("hover-albums");
        Go("Lists"); await Hovered("hover-lists");
        Go("Tracks"); await Hovered("hover-tracks");
        if(columnHead?.Children.OfType<Microsoft.UI.Xaml.Controls.DropDownButton>().FirstOrDefault() is { Flyout: Microsoft.UI.Xaml.Controls.MenuFlyout view } opener)
        {
            view.ShowAt(opener); await Popup("viewmenu");
            settings.ShowFormat=false; settings.ShowReleased=false; settings.ShowDownload=false; ApplyView(); await shot("view-reduced");
            settings.ShowFormat=settings.ShowReleased=settings.ShowDownload=true; ApplyView();
        }
        if(lists.FirstOrDefault() is { } mine && visible.FirstOrDefault() is { } first)
        {
            await offline!.Save(server!,first,default); Go("Tracks"); await shot("view-saved"); offline.Remove(first);
        }
        if(lists.FirstOrDefault() is { } list){Go("Detail",list); await Hovered("hover-playlist");}
        Open(ArtistView(null,"Kevin MacLeod")); await Hovered("hover-artist",9000);
        ViewPane.ChangeView(null,330,null,true); await Hovered("artist-owned",1500);
        ViewPane.ChangeView(null,900,null,true); await Hovered("hover-artist2",4000);
        Open(DiscoverView()); await Hovered("hover-discover",9000);
        Open(DownloadsView()); await Hovered("hover-downloads");
        Open(OnlineSearchView("lofi")); await Task.Delay(9000); ViewPane.ChangeView(null,ViewPane.ScrollableHeight*.45,null,true); await Hovered("hover-search",1500);
        Go("Tracks"); PlayFrom(visible[0]); await Task.Delay(1500);
        QueueView(this,new RoutedEventArgs()); SimilarView(this,new RoutedEventArgs()); await Hovered("hover-similar",3500);
    }
    // Alle Knöpfe zugleich im Zustand „Zeiger darüber“: So fallen zu enge oder abgeschnittene Flächen auf.
    private async Task CaptureHoverAll(Func<string,Task> shot)
    {
        void Show(DependencyObject at)
        {
            if(at is FrameworkElement { Visibility: Visibility.Collapsed })return;
            if(at is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or Microsoft.UI.Xaml.Controls.ComboBox)
                VisualStateManager.GoToState((Microsoft.UI.Xaml.Controls.Control)at,"PointerOver",false);
            for(var i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(at);i++)
                Show(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(at,i));
        }
        async Task All(string name,int wait=2500){await Task.Delay(wait);Show(Root);await shot(name);}
        Go("Home"); await All("all-home",9000);
        Go("Tracks"); await All("all-tracks");
        if(lists.FirstOrDefault(l=>l.Tracks.Length>0) is { } list){Go("Detail",list,true); await All("all-playlist");}
        if(FindArtist("Kevin MacLeod") is { } artist){Go("Detail",artist,true); await All("all-artist",6000);}
        Open(ArtistView(null,"Kevin MacLeod")); await All("all-artistonline",9000);
        ViewPane.ChangeView(null,ViewPane.ScrollableHeight,null,true); await All("all-artistabout",4000);
        Go("Settings"); await All("all-settings");
        Open(DownloadsView()); await All("all-downloads");
        Go("Tracks"); PlayFrom(visible[0]); await Task.Delay(1500);
        QueueView(this,new RoutedEventArgs()); await All("all-player",3000);
        var scale=Root.XamlRoot.RasterizationScale;
        AppWindow.Resize(new((int)(560*scale),(int)(760*scale)));
        Go("Tracks"); await All("all-narrow");
        if(lists.FirstOrDefault(l=>l.Tracks.Length>0) is { } small){Go("Detail",small,true); await All("all-narrowplaylist");}
    }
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
    // Kopfzeile beim Scrollen, Spaltenköpfe, „Playlist bearbeiten“, Seitenleiste und Abstände.
    // Braucht auf dem Testserver drei importierte Playlists: von Spotify, beobachtet und ohne Quelle.
    // Filtern und Sortieren: auf jeder Liste sichtbar und wirksam.
    private async Task CaptureTools(Func<string,Task> shot)
    {
        void Log(string line)=>File.AppendAllText("obj/pages.log",line+Environment.NewLine);
        async Task Type(Microsoft.UI.Xaml.Controls.TextBox box,string word){box.Text=word;await Task.Delay(400);}
        Go("Tracks"); await shot("tracks"); var all=visible.Length;
        await Type(Find,"pan"); await shot("tracksfilter"); Log($"Titel: {all} → {visible.Length} mit „pan“");
        await Type(Find,"zzz"); await shot("tracksnone"); Log($"Ohne Treffer: {Empty.Text}");
        Go("Albums"); await shot("albums"); all=((Core.Shelf[])Tiles.ItemsSource).Length;
        await Type(Find,"med"); await shot("albumsfilter"); Log($"Alben: {all} → {((Core.Shelf[])Tiles.ItemsSource).Length} mit „med“, Feld leer beim Öffnen={all>0}");
        Go("Lists"); await shot("lists"); Log($"Nach Seitenwechsel Filterfeld leer={Find.Text.Length==0}");
        Go("Likes"); await shot("likes");
        Go("Detail",lists.OrderByDescending(x=>x.Tracks.Length).First(),true); await shot("playlist");
        ChooseSort(new(Core.SortKey.Title)); await Task.Delay(300); await shot("playlistsorted");
        Log($"Playlist sortiert: {headSortLabel?.Text}, erster Titel {visible.FirstOrDefault()?.Title}");
        Go("Detail",albums.OrderByDescending(x=>x.Tracks.Length).First(),true); await shot("album");
        if(FindArtist("Kevin MacLeod") is {} artist){Go("Detail",artist,true); await Task.Delay(5000); await shot("artist");}
    }

    // Teilen: Titellink, Originallink und Textliste. Die Zwischenablage bleibt dabei unberührt.
    private async Task CaptureShare(Func<string,Task> shot)
    {
        var api=server!;
        void Log(string line)=>File.AppendAllText("obj/pages.log",line+Environment.NewLine);
        if(!api.SignedIn) await api.SignInWeb("admin","downtify",default);
        await PlaylistsChanged();
        // Nur eine leere Zwischenablage wird für die echte Probe benutzt und danach wieder geleert.
        if(Windows.ApplicationModel.DataTransfer.Clipboard.GetContent().AvailableFormats.Count==0)
        {
            Copy("Jellycloud-Probe","Probe");
            Log($"Echte Zwischenablage: {await Windows.ApplicationModel.DataTransfer.Clipboard.GetContent().GetTextAsync()} · {Notice.Text}");
            Windows.ApplicationModel.DataTransfer.Clipboard.Clear();
        }
        var copied=""; toClipboard=text=>copied=text;
        foreach(var track in library.OrderBy(t=>t.Artist=="Kevin MacLeod"?0:1).Take(2))
        {
            await ShareTrack(track); Log($"Titel „{track.Title}“: {copied} · {Notice.Text}");
        }
        foreach(var item in lists)
        {
            var list=item.List!;
            Log($"Playlist {list.Title}: {string.Join(" | ",ShareEntries(item).OfType<Microsoft.UI.Xaml.Controls.MenuFlyoutItem>().Select(e=>e.Text))}");
            if(Linked(list)){copied=""; await ShareSource(list); Log($"  Originallink: {copied} · {Notice.Text}");}
        }
        var mixed=lists.OrderByDescending(x=>x.Tracks.Any(t=>t.Artist=="Kevin MacLeod")).ThenByDescending(x=>x.Tracks.Length).First();
        await ShareText(mixed); Log(copied); Log(Notice.Text);
        Go("Detail",mixed,true); await shot("sharehead");
        ShareMenu(mixed,Songs); await Popup("sharemenu");
        ShowSongMenu(mixed.Tracks[0],Songs); await Popup("sharesong");
    }

    private async Task CaptureSync(Func<string,Task> shot)
    {
        var api=server!;
        void Log(string line)=>File.AppendAllText("obj/pages.log",line+Environment.NewLine);
        if(!api.SignedIn) await api.SignInWeb("admin","downtify",default);
        await PlaylistsChanged();
        Microsoft.UI.Xaml.Controls.ContentDialog? Dialog()=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot)
            .Select(p=>p.Child).OfType<Microsoft.UI.Xaml.Controls.ContentDialog>().FirstOrDefault();
        static Microsoft.UI.Xaml.Controls.Button? Primary(DependencyObject at)
        {
            if(at is Microsoft.UI.Xaml.Controls.Button { Name:"PrimaryButton" } hit)return hit;
            for(var i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(at);i++)
                if(Primary(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(at,i)) is {} found)return found;
            return null;
        }
        async Task Check(string title,string name,bool accept)
        {
            var list=lists.FirstOrDefault(x=>x.List!.Title==title);
            if(list is null){Log($"{title}: fehlt");return;}
            Go("Detail",list,true); await Task.Delay(1200); await shot(name+"head");
            Message(Notice);
            var running=CheckSource(list.List!);
            for(var i=0;i<600 && Dialog() is null && !running.IsCompleted;i++)await Task.Delay(100);
            await Task.Delay(900);
            if(Dialog() is {} open)
            {
                await Capture(name,open);
                if(accept){var ok=Primary(open)!;((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(ok)).Invoke();}
                else open.Hide();
            }
            await running; await shot(name+"done");
            Log($"{title}: {Notice.Text}");
        }
        await Check("Peaceful Piano","spotify",true);
        await Check("Peaceful Piano","spotifyagain",false);
        await Check("Royalty Free Instrumental","watch",false);
        await Check("Ohne Quelle","nosource",false);
    }

    private async Task CapturePolish(Func<string,Task> shot)
    {
        var api=server!;
        void Log(string line)=>File.AppendAllText("obj/pages.log",line+Environment.NewLine);
        if(!api.SignedIn) await api.SignInWeb("admin","downtify",default);
        const string First="Prüfliste", Renamed="Prüfliste neu";
        async Task Clean()
        {
            foreach(var old in (await api.Playlists(default)).Where(p=>p.Name is First or Renamed))
                await api.Delete("api/v1/playlists?name="+Core.Downtify.Q(old.Name),default);
        }
        await Clean();
        await api.Post("api/v1/playlists",new{name=First},default);
        await api.Post("api/v1/playlists/tracks",new{name=First,add=library.Take(14).Select(t=>t.Id).ToArray()},default);
        await PlaylistsChanged();
        Shelf Find(string title)=>lists.First(x=>x.List!.Title==title);
        void Pinned_(string where)=>Log($"{where}: Kopfzeile={Pinned.Visibility} „{PinnedName.Text}“ Zeile={Microsoft.UI.Xaml.Controls.Grid.GetRow(Pinned)}");
        Go("Detail",Find(First),true); await shot("playlist");
        var header=columnHead!.Children.OfType<Microsoft.UI.Xaml.Controls.Button>().First(b=>b.Tag is (Core.SortKey.Title,string));
        VisualStateManager.GoToState(header,"PointerOver",false); await shot("columnhover");
        VisualStateManager.GoToState(header,"Normal",false);
        Descendant<Microsoft.UI.Xaml.Controls.ScrollViewer>(Songs)!.ChangeView(null,600,null,true);
        await shot("pinned"); Pinned_("Playlist gescrollt");

        var editing=EditList(Find(First).List!); await Task.Delay(1800);
        var dialog=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot)
            .Select(p=>p.Child).OfType<Microsoft.UI.Xaml.Controls.ContentDialog>().First();
        static T? Named<T>(DependencyObject at,Func<T,bool> wanted) where T:DependencyObject
        {
            if(at is T hit && wanted(hit))return hit;
            for(var i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(at);i++)
                if(Named(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(at,i),wanted) is {} found)return found;
            return null;
        }
        await Capture("editor",dialog);
        var before=editRows!.Count;
        editRows.RemoveAt(0); editRows.Move(0,2);
        var expected=editRows.Select(r=>r.Id).ToArray();
        Named<Microsoft.UI.Xaml.Controls.TextBox>(dialog,_=>true)!.Text=Renamed;
        var ok=Named<Microsoft.UI.Xaml.Controls.Button>(dialog,b=>b.Name=="PrimaryButton")!;
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer
            .CreatePeerForElement(ok).GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
        await editing; await Task.Delay(1500);
        var saved=(await api.Playlists(default)).FirstOrDefault(p=>p.Name==Renamed);
        Log($"Bearbeiten: {before}→{saved?.TrackIds.Length} Titel, Reihenfolge stimmt={saved?.TrackIds.SequenceEqual(expected)}, offen={page} {detail?.Name} · {Notice.Text}");

        await api.Upload(System.Net.Http.HttpMethod.Put,"api/library/playlists/cover?name="+Core.Downtify.Q(Renamed),
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Assets","Jellycloud.png")),"image/png",default);
        covers.Clear(); await PlaylistsChanged(); await Task.Delay(1500);
        Log($"Eigenes Bild: {Find(Renamed).List!.Cover}");
        await shot("cover");

        var target=Find(Renamed).List!.TrackIds[^1];
        Go("Tracks"); var song=library.First(t=>t.Id==target);
        Log($"In Playlist anzeigen angeboten: {ShowInPlaylist(song) is not null}");
        Reveal(Find(Renamed),target); await Task.Delay(100); await shot("reveal"); Log($"Gezeigt: {page} {detail?.Name}");
        if(FindArtist("Kevin MacLeod") is {} artist){Go("Detail",artist,true); await Task.Delay(6000); await shot("artist");}
        Open(ArtistView(null,"Kevin MacLeod")); await Task.Delay(9000); await shot("artistonline");
        ViewPane.ChangeView(null,ViewPane.ScrollableHeight,null,true); await Task.Delay(4000); await shot("artistabout"); Pinned_("Künstler gescrollt");

        Go("Settings"); await Task.Delay(1500); SettingsPane.ChangeView(null,520,null,true);
        await shot("settingsscrolled"); Pinned_("Einstellungen gescrollt");
        trail.Clear(); Open(StatsView()); await Task.Delay(3000); ViewPane.ChangeView(null,400,null,true);
        await shot("viewscrolled"); Pinned_("Statistik gescrollt");
        Go("Home"); await Task.Delay(1500); await shot("sidebar"); ToggleMoreNav(this,new RoutedEventArgs()); await shot("sidebarmore");
        ToggleMoreNav(this,new RoutedEventArgs());
        Go("Tracks"); PlayFrom(visible[0]); await Task.Delay(1500); QueueView(this,new RoutedEventArgs()); LyricsView(this,new RoutedEventArgs());
        await shot("tabs");
        var scale=Root.XamlRoot.RasterizationScale;
        AppWindow.Resize(new((int)(560*scale),(int)(760*scale))); await Task.Delay(1500); await shot("tabsnarrow");
        Go("Detail",Find(Renamed),true); await Task.Delay(1000); await shot("playlistnarrow");
        Descendant<Microsoft.UI.Xaml.Controls.ScrollViewer>(Songs)!.ChangeView(null,600,null,true); await shot("pinnednarrow");
        await Clean();
    }
    // Musikvideos: suchen, Vorschau, zum Titel speichern, abspielen, spulen, Vollbild und zurück zum Ton.
    private async Task CaptureVideo(Func<string,Task> shot)
    {
        var api=server!;
        void Log(string line)=>File.AppendAllText("obj/pages.log",line+Environment.NewLine);
        player.MediaFailed+=(_,e)=>Log($"Medienfehler: {e.Error} {e.ErrorMessage} {e.ExtendedErrorCode?.HResult:X8}");
        async Task Playing(string what)
        {
            for(var i=0;i<40;i++)
            {
                await Task.Delay(1000);
                var s=player.PlaybackSession;
                if(media!=null && s.NaturalDuration.TotalSeconds>0 && (s.Position.TotalSeconds>1 || i>8) || loading==null && media==null && i>4 || i>6 && s.PlaybackState!=Windows.Media.Playback.MediaPlaybackState.Playing)break;
            }
            var session=player.PlaybackSession;
            var first=session.Position.TotalSeconds; var watch=System.Diagnostics.Stopwatch.StartNew(); await Task.Delay(2000);
            Log($"{what}: in {watch.Elapsed.TotalSeconds:0.0} s um {session.Position.TotalSeconds-first:0.0} s weiter");
            Log($"{what}: Video={clip!=null} Bild={session.NaturalVideoWidth}x{session.NaturalVideoHeight} Länge={session.NaturalDuration.TotalSeconds:0} Stelle={session.Position.TotalSeconds:0.0} Zustand={session.PlaybackState} Hinweis={Notice.Text}");
        }
        var track=library.First(t=>t.Artist.Contains("Kevin MacLeod"));
        Go("Tracks"); await shot("tracks");
        Open(VideosView()); await Task.Delay(3000); await shot("videos");
        var query=track.Artist+" "+track.Title;
        Open(VideoSearchView(query)); await Task.Delay(12000); await shot("videosearch");
        var hits=Core.VideoHit.Parse(await api.Get($"api/music-video/search?query={Core.Downtify.Q(query)}&limit=18",default));
        Log($"Treffer: {hits.Length}, zur Mediathek gehörig: {hits.Count(h=>h.File!=null)}");
        foreach(var h in hits.Take(6))Log("  "+h.Title+" / "+h.Artist+" / "+h.Duration+" / "+h.File);
        var hit=hits.FirstOrDefault(h=>h.File!=null && h.Duration is >20 and <600) ?? hits.First(h=>h.Duration is >20 and <400);
        var fresh=hits.LastOrDefault(h=>h.Duration is >20 and <400)??hit;
        foreach(var round in new[]{"erstes Mal","noch einmal"})
        {
            var took=System.Diagnostics.Stopwatch.StartNew(); await api.Prepare(fresh.PreviewPath,default);
            Log($"Vorschau bereit ({round}) nach {took.Elapsed.TotalSeconds:0.0} s");
        }
        // Die Warteanzeige selbst, ohne Tongerät sonst nicht zu sehen.
        QueueView(this,new RoutedEventArgs()); preparing=System.Diagnostics.Stopwatch.StartNew(); ShowVideo(); await shot("videowait"); preparing=null; ShowVideo();
        Watch(hit); await Playing("Vorschau"); await shot("videopreview");
        try{await SaveVideo(hit);}catch(Exception ex){Log("Speichern: "+ex.Message);}
        await Task.Delay(2000); await LoadVideos(api,default);
        Log($"Gespeichert: {videos.Length} · {Notice.Text}");
        Open(VideosView()); await Task.Delay(6000); await shot("videossaved");
        var own=library.FirstOrDefault(t=>VideoOf(t)!=null);
        if(own==null){Log("Kein Titel mit Video");return;}
        Go("Tracks"); PlayFrom(own); await Playing("Ton"); QueueView(this,new RoutedEventArgs()); await Task.Delay(1500); await shot("playeraudio");
        SwitchVideo(true); await Playing("Umgeschaltet"); await shot("playervideo");
        Log($"Anzeige: Video {VideoBox.ActualWidth:0}x{VideoBox.ActualHeight:0}, Cover sichtbar={BigFrame.Visibility}, Knopf={VideoButton.Visibility} „{VideoLabel.Text}“");
        if(media!=null){player.PlaybackSession.Position=TimeSpan.FromSeconds(40); await Task.Delay(4000);
            Log($"Gespult auf 40 s: Stelle={player.PlaybackSession.Position.TotalSeconds:0.0} Zustand={player.PlaybackSession.PlaybackState}");}
        SetFullScreen(true); await Task.Delay(2500); Log($"Vollbild: {AppWindow.Presenter.Kind} {Root.ActualWidth:0}x{Root.ActualHeight:0}"); await shot("full");
        SetFullScreen(false); await Task.Delay(1500); Log($"Zurück: {AppWindow.Presenter.Kind} {Root.ActualWidth:0}x{Root.ActualHeight:0}"); await shot("fullback");
        var scale=Root.XamlRoot.RasterizationScale;
        AppWindow.Resize(new((int)(560*scale),(int)(760*scale))); await Task.Delay(1500); await shot("playervideonarrow");
        AppWindow.Resize(new((int)(1280*scale),(int)(760*scale))); await Task.Delay(1000);
        SwitchVideo(false); await Playing("Zurück zum Ton"); await shot("playeraudioagain");
        ShowSongMenu(own,ViewPane); await Popup("songmenu");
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
