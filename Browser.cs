using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using Windows.UI;

namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private static Visibility V(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
    private static SolidColorBrush Ink(byte r, byte g, byte b, byte a=255) => new(Color.FromArgb(a,r,g,b));
    private string page = "Home";
    private Shelf? detail;
    private Shelf[] albums=[], artists=[], lists=[], shows=[], features=[];
    private Playlist[] playlists=[];
    private Dictionary<string,Track> index = new();
    private List<string> likes = [];
    private readonly Stack<(string Page, Shelf? Shelf, string Query, double Offset)> trail = new();
    private int featureIndex;
    private readonly List<Track> recent = [];
    private bool switching, offlineMode;
    private Offline? offline;
    private CancellationTokenSource view = new();
    private SortChoice detailSort = new();
    private string headerKey = "";

    private void InitBrowser()
    {
        Stage.SizeChanged += (_,_) => SizeArt();
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(MouseBack), true);
        Closed += (_,_) => view.Cancel();
    }

    private void Adapt(double width)
    {
        bool compact = width < 920;
        var bodyWidth=width-(compact?68:218);
        foreach (var b in Tabs.Children.OfType<Button>())
        {
            var stack = (StackPanel)b.Content;
            stack.Children[1].Visibility = V(!compact);
            b.Height=compact?34:39;
            b.Padding = new Thickness(compact ? 13 : 14,0,compact ? 13 : 14,0);
        }
        NavShell.Width=compact ? 68 : 218;
        Tabs.Spacing=compact ? 1 : 2;
        SideRule.Margin=compact ? new Thickness(12,4,12,4) : new Thickness(12,14,12,10);
        LibraryLabel.Visibility=PlaylistLinks.Visibility=AccountName.Visibility=V(!compact);
        // Schmal stehen Zurück, Einstellungen und Menü untereinander.
        Grid.SetColumn(SettingsButton,compact ? 0 : 2); Grid.SetRow(SettingsButton,compact ? 1 : 0);
        Grid.SetColumn(Menu,compact ? 0 : 3); Grid.SetRow(Menu,compact ? 2 : 0);
        SoundPanel.Width = width < 830 ? 40 : Math.Min(174,width/5-20);
        Volume.Visibility = V(width >= 830);
        QueueButton.Visibility = V(width >= 650);
        Shuffle.Visibility = Repeat.Visibility = V(width >= 600);
        DetailCover.Visibility=V(page=="Detail" && bodyWidth>700 && Root.ActualHeight>=570);
        SortLabel.Visibility=V(bodyWidth>760);
        PlayAllLabel.Visibility=V(bodyWidth>560);
        Headline.FontSize=page=="Detail" && bodyWidth>760 ? 34 : 28;
        HeroArt.Width = HeroArt.Height = Math.Clamp(bodyWidth*.26,110,230);
        HeroArt.Visibility = V(bodyWidth >= 545);
        LargeArt.Visibility = V(bodyWidth >= 720);
        Grid.SetColumn(DetailPanel,bodyWidth >= 720 ? 1 : 0);
        Grid.SetColumnSpan(DetailPanel,bodyWidth >= 720 ? 1 : 2);
        FeatureTitle.FontSize = bodyWidth<680 ? 32 : 46;
        SizeArt();
    }

    private void SizeArt()
    {
        BigFrame.Width = BigFrame.Height = Math.Clamp(Math.Min(Stage.ActualWidth/2-70,Stage.ActualHeight-115),60,480);
    }

    private void ResetBrowser()
    {
        view.Cancel();
        offlineMode=false;
        trail.Clear(); recent.Clear(); PlaylistLinks.Children.Clear();
        page="Home"; detail=null; featureIndex=0; headerKey="";
        albums=artists=shows=lists=features=[];
        playlists=[]; likes.Clear(); index.Clear();
        Shelves.Children.Clear();
        Songs.Header=null;
        Tiles.ItemsSource=QueueList.ItemsSource=RemoteRows.ItemsSource=LyricsList.ItemsSource=null;
        foreach(var img in new[]{LargeImage,Backdrop,FeatureImage,DetailImage}) UnloadCover(img,new RoutedEventArgs());
        Search.Text="";
        FeatureTitle.Text="";
        BigTitle.Content=BigArtist.Content=Credit.Content="";
        resume.Clear(); ResetReports();
    }

    private void Reindex()
    {
        index = library.DistinctBy(t=>t.Id).ToDictionary(t=>t.Id);
        albums = Music.Albums(library);
        artists = Music.Artists(library);
        lists = playlists.Where(p=>!p.Liked).OrderByDescending(p=>p.Mine)
            .Select(p=>new Shelf(p.Name, (p.Mine ? "" : (p.Owner ?? "Geteilt")+" · ")+p.TrackIds.Length+" Titel",
                Music.Resolve(p.TrackIds,index),p)).ToArray();
        PlaylistLinks.Children.Clear();
        foreach(var item in lists.Where(l=>l.List!.Mine).Take(20))
        {
            var art=new Image {Stretch=Stretch.UniformToFill};
            art.Loaded+=(_,_)=>CoverShelf(art,item);
            art.Unloaded+=UnloadCover;
            var grid=new Grid {ColumnSpacing=11};
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(29)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.Children.Add(new Border{Child=art,Width=29,Height=29,CornerRadius=new CornerRadius(5)});
            var title = new TextBlock{Text=item.Name,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            Grid.SetColumn(title,1);grid.Children.Add(title);
            var button=new Button{Content=grid,Background=Ink(0,0,0,0),BorderThickness=new Thickness(0),
                Padding=new Thickness(10,5,10,5),CornerRadius=new CornerRadius(10),HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Stretch};
            button.Click+=(_,_)=>Enter(item);
            button.ContextRequested+=(_,e)=>{e.Handled=true;ShelfMenu(item,button);};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,item.Name);
            PlaylistLinks.Children.Add(button);
        }
        features = albums.Length > 0 ? albums.Take(8).ToArray() : library.Take(8)
            .Select(t=>new Shelf(t.Title,t.Artist,[t])).ToArray();
        // Die geöffnete Ansicht auf den neuen Stand bringen.
        if (detail?.List is { } p) detail=lists.FirstOrDefault(l=>l.Name==p.Name);
        else if (detail is {Podcast:null} open)
            detail=(open.Portrait ? FindArtist(open.Name) : albums.FirstOrDefault(a=>a.Name==open.Name && a.Subtitle==open.Subtitle)) ?? open;
        headerKey="";
        if (page=="Detail" && detail==null) page="Lists";
    }

    private ScrollViewer? CurrentScroller() =>
        page=="Home" ? HomePane : page=="Settings" ? SettingsPane :
        Tiles.Visibility==Visibility.Visible ? Descendant<ScrollViewer>(Tiles) :
        Songs.Visibility==Visibility.Visible ? Descendant<ScrollViewer>(Songs) : null;

    private void ScrollTo(double offset) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
    {
        if (CurrentScroller() is not { } scroller) return;
        scroller.UpdateLayout();
        scroller.ChangeView(null,offset,null,true);
    });

    private void Go(string next, Shelf? item=null, bool remember=false, string query="")
    {
        if (remember && (page!=next || detail!=item)) trail.Push((page,detail,Search.Text,CurrentScroller()?.VerticalOffset ?? 0));
        else if (next=="Home") trail.Clear();
        view.Cancel(); view.Dispose(); view=new CancellationTokenSource();
        switching=true;
        page=next; detail=item; detailSort=new(); headerKey="";
        Search.Text=query;
        switching=false;
        Message(Notice);
        Render();
        if (page=="Jobs") WatchJobs(view.Token);
        ScrollTo(0);
        if(new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(Stage);
            var fade=visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0,.68f);
            fade.InsertKeyFrame(1,1);
            fade.Duration=TimeSpan.FromMilliseconds(180);
            visual.StartAnimation("Opacity",fade);
        }
    }

    // Neu zeichnen nach Änderungen vom Server, ohne den Nutzer aus seiner Stelle zu werfen.
    private void RefreshView()
    {
        if (page is "Player" or "Jobs" || page=="Search" && RemoteRows.Visibility==Visibility.Visible) return;
        var offset=CurrentScroller()?.VerticalOffset ?? 0;
        Render();
        ScrollTo(offset);
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement {Tag: string tag})
        {
            trail.Clear();
            Go(tag);
        }
    }

    private void Back(object sender, RoutedEventArgs e)
    {
        if (trail.TryPop(out var previous)) { Go(previous.Page,previous.Shelf,false,previous.Query); ScrollTo(previous.Offset); }
        else Go("Home");
    }

    private static bool Held(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void Shortcut(object sender, KeyRoutedEventArgs e)
    {
        if (Library.Visibility!=Visibility.Visible) return;
        var focused=FocusManager.GetFocusedElement(Root.XamlRoot);
        var typing=focused is TextBox or PasswordBox or ComboBox or ComboBoxItem;
        var control=Held(VirtualKey.Control);
        if (e.Key==VirtualKey.Escape && page!="Home") Back(sender,e);
        else if (e.Key==VirtualKey.Left && Held(VirtualKey.Menu)) Back(sender,e);
        else if (e.Key==VirtualKey.F && control) OpenSearch(sender,e);
        else if ((int)e.Key==188 && control) OpenSettings(sender,e); // Strg+Komma
        else if (e.Key==VirtualKey.Right && control && !typing) Skip(1);
        else if (e.Key==VirtualKey.Left && control && !typing) Skip(-1);
        else if (e.Key==VirtualKey.Space && !typing && focused is not (Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
            or ToggleSwitch or MenuFlyoutItem)) Toggle(sender,e);
        else return;
        e.Handled=true;
    }

    private void MouseBack(object sender,PointerRoutedEventArgs e)
    {
        if (Library.Visibility==Visibility.Visible && e.GetCurrentPoint(Root).Properties.IsXButton1Pressed && trail.Count>0)
        { Back(sender,e); e.Handled=true; }
    }

    private void OpenSearch(object sender,RoutedEventArgs e)
    {
        Go("Search",remember:true);
        Search.Focus(FocusState.Programmatic);
    }

    private static void Selected(Button b, bool selected)
    {
        b.Background=selected ? Ink(247,247,250) : Ink(0,0,0,0);
        b.Foreground=selected ? Ink(24,22,32) : Ink(238,237,245);
    }

    private bool IsTilePage => page is "Albums" or "Artists" or "Lists" or "Podcasts";

    private void Render()
    {
        GoBack.IsEnabled=page!="Home";
        Adapt(Root.ActualWidth);
        AccountName.Text=SourceName.Text;
        foreach (var b in Tabs.Children.OfType<Button>()) Selected(b,(string)b.Tag==page);
        SettingsButton.Background=page=="Settings" ? Ink(255,255,255,30) : Ink(0,0,0,0);

        HomePane.Visibility=V(page=="Home");
        SettingsPane.Visibility=V(page=="Settings");
        Browse.Visibility=V(page is not ("Home" or "Player" or "Settings"));
        Expanded.Visibility=V(page=="Player");
        var tile=IsTilePage;
        RemoteRows.Visibility=V(page=="Jobs");
        Tiles.Visibility=V(tile);
        Songs.Visibility=V(!tile && page!="Jobs");
        SearchBar.Visibility=V(page=="Search");
        CatalogButton.Visibility=V(server is { LibraryOnly:false });
        NewList.Visibility=V(page=="Lists" && (server?.CanEdit ?? true));
        Order.Visibility=V(page!="Jobs");
        PlayAll.Visibility=ShuffleAll.Visibility=V(!tile && page!="Jobs");
        Headline.Text=page switch {
            "Recent"=>"Zuletzt gehört","Albums"=>"Alben","Artists"=>"Künstler","Lists"=>"Playlists","Likes"=>"Favoriten",
            "Search"=>"Suche","Offline"=>"Offline verfügbar","Podcasts"=>"Podcasts","Jobs"=>"Serveraufträge",
            "Detail"=>detail?.Name ?? "",_=>"Alle Titel"};
        Summary.Text=Empty.Text="";
        DetailType.Visibility=V(page=="Detail");
        DetailType.Text=detail switch {
            {List:not null}=>"PLAYLIST", {Podcast:not null}=>"PODCAST", {Portrait:true}=>"KÜNSTLER", _=>"ALBUM"};
        var isAlbum=page=="Detail" && detail is {List:null,Podcast:null,Portrait:false};
        DetailArtist.Visibility=V(isAlbum);
        DetailArtist.Content=isAlbum ? detail!.Art?.Credit ?? "" : "";
        if(page=="Detail" && detail!=null)
        {
            DetailCover.CornerRadius=new CornerRadius(detail.Portrait?63:12);
            CoverShelf(DetailImage,detail);
        }
        else ShowCover(DetailImage,null);
        ShowSortLabel();
        if(page=="Player") { DisplayPlayer(); return; }
        if(page=="Home")
        {
            DrawHome();
            visible=library;
            return;
        }
        if(page=="Settings") { ShowCover(Backdrop,null); ShowSettings(); return; }
        ShowCover(Backdrop,detail?.Art ?? library.FirstOrDefault());
        Backdrop.Opacity=page=="Detail"?.36:.16;
        if(page=="Jobs") {RemoteRows.ItemsSource=null; Summary.Text="Wird geladen …"; return;}
        if(tile)
        {
            var source=page switch {
                "Albums"=>albums.OrderBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).ToArray(),
                "Artists"=>artists,"Lists"=>lists,_=>shows};
            var shelves=Sorting.Shelves(source,CurrentSort);
            Tiles.ItemsSource=shelves;
            Summary.Text=shelves.Length==1 ? "1 Eintrag" : shelves.Length+" Einträge";
            Empty.Text=shelves.Length>0?"":page switch {
                "Lists"=>NewList.Visibility==Visibility.Visible?"Über + eine Playlist erstellen.":"Keine Playlists vorhanden.",
                "Podcasts"=>"Keine abonnierten Podcasts.","Albums"=>"Keine Albumangaben vorhanden.",_=>"Keine Einträge."};
            visible=library;
        }
        else Filter();
    }

    // ---------- Sortieren ----------

    private SortChoice CurrentSort => page=="Detail" ? detailSort : settings.Sorting.GetValueOrDefault(page) ?? new();

    private (SortKey Key,string Label)[] SortOptions() => page switch
    {
        "Albums"=>[(SortKey.Default,"Name"),(SortKey.Artist,"Künstler"),(SortKey.Added,"Zuletzt hinzugefügt"),(SortKey.Count,"Anzahl Titel")],
        "Artists"=>[(SortKey.Default,"Name"),(SortKey.Count,"Anzahl Titel")],
        "Lists"=>[(SortKey.Default,"Standard"),(SortKey.Title,"Name"),(SortKey.Count,"Anzahl Titel")],
        "Podcasts"=>[(SortKey.Default,"Standard"),(SortKey.Title,"Name")],
        "Detail" when detail is {List:null,Podcast:null,Portrait:false}=>[(SortKey.Default,"Albumreihenfolge"),(SortKey.Title,"Titel"),(SortKey.Duration,"Dauer")],
        _=>[(SortKey.Default,page=="Recent"?"Zuletzt gehört":"Standard"),(SortKey.Title,"Titel"),(SortKey.Artist,"Künstler"),
            (SortKey.Album,"Album"),(SortKey.Duration,"Dauer"),(SortKey.Added,"Zuletzt hinzugefügt")]
    };

    private void ShowSortLabel()
    {
        var choice=CurrentSort;
        var label=SortOptions().FirstOrDefault(o=>o.Key==choice.Key).Label ?? SortOptions()[0].Label;
        SortLabel.Text=label+(choice.Reverse?" ↑":"");
    }

    private void SortOpening(object? sender,object e)
    {
        var menu=(MenuFlyout)sender!;
        menu.Items.Clear();
        var current=CurrentSort;
        foreach(var (key,label) in SortOptions())
        {
            var option=new RadioMenuFlyoutItem{Text=label,GroupName="sort",IsChecked=key==current.Key};
            option.Click+=(_,_)=>ChooseSort(CurrentSort with {Key=key});
            menu.Items.Add(option);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var reverse=new ToggleMenuFlyoutItem{Text="Reihenfolge umkehren",IsChecked=current.Reverse};
        reverse.Click+=(_,_)=>ChooseSort(CurrentSort with {Reverse=reverse.IsChecked});
        menu.Items.Add(reverse);
    }

    private void ChooseSort(SortChoice choice)
    {
        if(page=="Detail") detailSort=choice;
        else { settings.Sorting[page]=choice; SaveSettings(); }
        if(IsTilePage) Render(); else { ShowSortLabel(); Filter(); }
    }

    // ---------- Titellisten ----------

    private void QueryChanged(object sender,TextChangedEventArgs e)
    {
        if(!switching && page=="Search") {catalogVersion++; Message(Notice); Filter();}
    }

    private void Filter()
    {
        CatalogButton.Content="Katalog durchsuchen";
        var pool=page switch {
            "Recent"=>recent.ToArray(),
            "Detail"=>detail?.Tracks ?? [],
            "Likes"=>Music.Resolve(likes,index),
            "Offline"=>library.Where(t=>offline?.Find(t)!=null).ToArray(),
            _=>library
        };
        visible=Sorting.Tracks(PlayQueue.Filter(pool,Search.Text),CurrentSort);
        Songs.Visibility=Visibility.Visible;
        RemoteRows.Visibility=Visibility.Collapsed;
        Order.Visibility=PlayAll.Visibility=ShuffleAll.Visibility=Visibility.Visible;
        BuildHeader();
        Songs.ItemsSource=visible;
        Songs.SelectedItem=queue.Current;
        Empty.Text=visible.Length!=0 || Songs.Header!=null ? "" : page switch {
            "Recent"=>"Noch keine Wiedergabe in dieser Sitzung.",
            "Likes"=>"Über die Titeloptionen zu Favoriten hinzufügen.",
            "Offline"=>"Über die Titeloptionen offline speichern.",
            "Search"=>server is {LibraryOnly:false}?"Nicht in deiner Mediathek. Mit Enter im Katalog suchen.":"Keine Treffer in deiner Mediathek.",
            _=>"Keine Titel vorhanden."};
        Summary.Text=(detail is {List:null,Podcast:null,Portrait:false} && page=="Detail" ? "·  " : "")+visible.Length+" Titel"
            +(page=="Detail" && visible.Length>0?"  ·  "+Math.Ceiling(visible.Sum(t=>t.Duration)/60)+" Min.":"");
        PlayAll.IsEnabled=ShuffleAll.IsEnabled=visible.Length>0;
    }

    // Über der Titelliste: Alben auf der Künstlerseite, Treffer in der Suche.
    private void BuildHeader()
    {
        var query=Search.Text.Trim();
        var key=page=="Search" ? "Search "+query : page=="Detail" && detail is {Portrait:true} ? "Artist "+detail.Name : "";
        if(key==headerKey && (key.Length==0 || Songs.Header!=null)) { if(key.Length==0) Songs.Header=null; return; }
        headerKey=key;
        var panel=new StackPanel{Spacing=18,Margin=new Thickness(6,0,6,12)};
        if(page=="Search" && query.Length>0)
        {
            var people=artists.Where(a=>a.Name.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            var records=albums.Where(a=>a.Name.Contains(query,StringComparison.OrdinalIgnoreCase)
                || a.Subtitle.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(people.Length>0) panel.Children.Add(Section("Künstler",people));
            if(records.Length>0) panel.Children.Add(Section("Alben",records));
        }
        else if(page=="Detail" && detail is {Portrait:true} artist)
        {
            var records=albums.Where(a=>a.Tracks.Any(t=>t.Artist.Equals(artist.Name,StringComparison.OrdinalIgnoreCase)
                || t.Credit.Equals(artist.Name,StringComparison.OrdinalIgnoreCase))).ToArray();
            if(records.Length>0) panel.Children.Add(Section("Alben",records));
        }
        if(panel.Children.Count>0)
            panel.Children.Add(new TextBlock{Text="Titel",FontSize=21,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new Thickness(3,4,0,0)});
        Songs.Header=panel.Children.Count>0 ? panel : null;
    }

    // ---------- Startseite ----------

    private void DrawHome()
    {
        Hero.Visibility=V(features.Length>0);
        Backdrop.Opacity=.50;
        ShowFeature();
        Shelves.Children.Clear();
        if(library.Length==0)
            Shelves.Children.Add(new TextBlock{Text="Deine Mediathek ist leer.",FontSize=22,Margin=new Thickness(0,24,0,0)});
        if(albums.Length>0) Row("Zuletzt hinzugefügt",albums,"Albums");
        else Row("Deine Titel",features,"Tracks");
        Row("Zuletzt gehört",recent.Select(t=>new Shelf(t.Title,t.Artist,[t])).ToArray(),"Recent");
        Row("Deine Playlists",lists.Where(x=>x.List!.Mine).ToArray(),"Lists");
        Row("Geteilt",lists.Where(x=>!x.List!.Mine).ToArray(),"Lists");
        Row("Künstler",artists,"Artists");
        Row("Podcasts",shows,"Podcasts");
    }
    private void Row(string title, Shelf[] items,string destination)
    {
        if(items.Length>0) Shelves.Children.Add(Section(title,items,destination));
    }
    private void ShowFeature()
    {
        if(features.Length==0){ShowCover(Backdrop,null);return;}
        featureIndex%=features.Length;
        var f=features[featureIndex];
        Kicker.Text=albums.Length>0?"AUS DEINEN ALBEN":"AUS DEINER MEDIATHEK";
        FeatureTitle.Text=f.Name;
        Credit.Content=f.Subtitle;
        CreditCount.Text=albums.Length>0?"·  "+f.Tracks.Length+" Titel":"";
        CoverShelf(FeatureImage,f); CoverShelf(Backdrop,f);
        HeroNext.Visibility=V(features.Length>1);
    }
    private void FeaturePlay(object sender,RoutedEventArgs e) => PlayShelf(features[featureIndex],false);
    private void FeatureNext(object sender,RoutedEventArgs e) {featureIndex++;ShowFeature();}
    private void FeatureOpen(object sender,RoutedEventArgs e)=>Enter(features[featureIndex]);
    private void OpenShelf(object sender,ItemClickEventArgs e)=>Enter((Shelf)e.ClickedItem);
    private async void Enter(Shelf item)
    {
        if(item.Podcast is { } show && server is { } api)
        {
            var ct=view.Token;
            try
            {
                Message(Notice,"Folgen werden geladen …");
                var episodes=await api.Episodes(show.Id,ct);
                if(ct.IsCancellationRequested)return;
                item=item with {Tracks=episodes.Select(e=>Music.EpisodeTrack(show,e)).ToArray()};
            }
            catch(Exception ex){if(!ct.IsCancellationRequested) HandleError(ex);return;}
        }
        Go("Detail",item,true);
    }
    private static BitmapImage Fallback(string id)
    {
        uint h=0;
        foreach(var c in id)h=unchecked(h*31+c);
        return new BitmapImage(new Uri("ms-appx:///Assets/Sleeve"+(h%8)+".jpg"));
    }
    private void CoverShelf(Image image,Shelf s)
    {
        ShowCover(image,s.Art);
        if(s.Art==null)image.Source=Fallback(s.Name);
    }
    private void LoadTile(FrameworkElement element,DataContextChangedEventArgs e)
    {
        if(e.NewValue is not Shelf s)return;
        if(element.Parent is Border parent)parent.CornerRadius=new CornerRadius(s.Portrait?84:12);
        CoverShelf((Image)element,s);
        if(element.FindName("TilePlayButton") is Button play)play.Visibility=V(s.Tracks.Length>0);
    }
    private void RowCover(FrameworkElement element,DataContextChangedEventArgs e)
    {
        if(e.NewValue is RemoteRow row)((Image)element).Source=row.Cover is {} address
            ? new BitmapImage(new Uri(address)){DecodePixelWidth=100} : Fallback(row.Label);
    }
    private void DismissNotice(object sender,RoutedEventArgs e)=>Message(Notice);
}
