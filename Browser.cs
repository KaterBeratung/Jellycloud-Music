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
    private readonly Stack<(string Page, Shelf? Shelf, string Query)> trail = new();
    private int featureIndex;
    private readonly List<Track> recent = [];
    private bool switching, offlineMode;
    private Offline? offline;
    private CancellationTokenSource view = new();

    private void InitBrowser()
    {
        Stage.SizeChanged += (_,_) => SizeArt();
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
        GoBack.Visibility=Visibility.Visible;
        Grid.SetColumn(Menu,compact ? 0 : 2);
        Grid.SetRow(Menu,compact ? 1 : 0);
        SoundPanel.Width = width < 830 ? 40 : Math.Min(174,width/5-20);
        Volume.Visibility = V(width >= 830);
        QueueButton.Visibility = V(width >= 650);
        Shuffle.Visibility = Repeat.Visibility = V(width >= 600);
        DetailCover.Visibility=V(page=="Detail" && bodyWidth>630 && Root.ActualHeight>=570);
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
        page="Home"; detail=null; featureIndex=0;
        albums=artists=shows=lists=features=[];
        playlists=[]; likes.Clear(); index.Clear();
        Shelves.Children.Clear();
        Tiles.ItemsSource=QueueList.ItemsSource=RemoteRows.ItemsSource=LyricsList.ItemsSource=null;
        foreach(var img in new[]{LargeImage,Backdrop,FeatureImage,DetailImage}) UnloadCover(img,new RoutedEventArgs());
        Search.Text="";
        BigTitle.Text=BigArtist.Text=FeatureTitle.Text=Credit.Text="";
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
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,item.Name);
            PlaylistLinks.Children.Add(button);
        }
        features = albums.Length > 0 ? albums.Take(8).ToArray() : library.Take(8)
            .Select(t=>new Shelf(t.Title,t.Artist,[t])).ToArray();
        if (detail?.List is { } p) detail=lists.FirstOrDefault(l=>l.Name==p.Name);
        if (page=="Detail" && detail==null) page="Lists";
    }

    private void Go(string next, Shelf? item=null, bool remember=false, string query="")
    {
        if (remember && (page!=next || detail!=item)) trail.Push((page,detail,Search.Text));
        else if (next=="Home") trail.Clear();
        view.Cancel(); view.Dispose(); view=new CancellationTokenSource();
        switching=true;
        page=next; detail=item; sort=0;
        Search.Text=query;
        switching=false;
        Message(Notice);
        Render();
        if (page=="Jobs") WatchJobs(view.Token);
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
        if (trail.TryPop(out var previous)) Go(previous.Page,previous.Shelf,false,previous.Query);
        else Go("Home");
    }
    private void Shortcut(object sender, KeyRoutedEventArgs e)
    {
        if (Library.Visibility==Visibility.Visible && e.Key==VirtualKey.Escape && page!="Home")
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

    private void Render()
    {
        GoBack.IsEnabled=page!="Home";
        Adapt(Root.ActualWidth);
        AccountName.Text=SourceName.Text;
        foreach (var b in Tabs.Children.OfType<Button>()) Selected(b,(string)b.Tag==page);

        HomePane.Visibility=V(page=="Home");
        Browse.Visibility=V(page is not ("Home" or "Player"));
        Expanded.Visibility=V(page=="Player");
        var tile=page is "Albums" or "Artists" or "Lists" or "Podcasts";
        RemoteRows.Visibility=V(page=="Jobs");
        Tiles.Visibility=V(tile);
        Songs.Visibility=V(!tile && page!="Jobs");
        SearchBar.Visibility=V(page=="Search");
        CatalogButton.Visibility=V(server is { LibraryOnly:false });
        NewList.Visibility=V(page=="Lists" && (server?.CanEdit ?? true));
        Order.Visibility=V(!tile && page!="Jobs");
        PlayAll.Visibility=Order.Visibility;
        Headline.Text=page switch {
            "Recent"=>"Zuletzt gehört","Albums"=>"Alben","Artists"=>"Künstler","Lists"=>"Playlists","Likes"=>"Favoriten",
            "Search"=>"Suche","Offline"=>"Offline verfügbar","Podcasts"=>"Podcasts","Jobs"=>"Serveraufträge",
            "Detail"=>detail?.Name ?? "",_=>"Alle Titel"};
        Summary.Text=Empty.Text="";
        DetailType.Visibility=V(page=="Detail");
        DetailType.Text=detail switch {
            {List:not null}=>"PLAYLIST", {Podcast:not null}=>"PODCAST", {Portrait:true}=>"KÜNSTLER", _=>"ALBUM"};
        if(page=="Detail" && detail!=null)
        {
            DetailCover.CornerRadius=new CornerRadius(detail.Portrait?63:12);
            CoverShelf(DetailImage,detail);
        }
        else ShowCover(DetailImage,null);
        if(page=="Player") { DisplayPlayer(); return; }
        if(page=="Home")
        {
            DrawHome();
            visible=library;
            return;
        }
        ShowCover(Backdrop,detail?.Art ?? library.FirstOrDefault());
        Backdrop.Opacity=page=="Detail"?.36:.16;
        if(page=="Jobs") {RemoteRows.ItemsSource=null; Summary.Text="Wird geladen …"; return;}
        if(tile)
        {
            var shelves=page switch {
                "Albums"=>albums.OrderBy(a=>a.Name).ToArray(),"Artists"=>artists,"Lists"=>lists,_=>shows};
            Tiles.ItemsSource=shelves;
            Summary.Text=shelves.Length==1 ? "1 Eintrag" : shelves.Length+" Einträge";
            Empty.Text=shelves.Length>0?"":page switch {
                "Lists"=>NewList.Visibility==Visibility.Visible?"Über + eine Playlist erstellen.":"Keine Playlists vorhanden.",
                "Podcasts"=>"Keine abonnierten Podcasts.","Albums"=>"Keine Albumangaben vorhanden.",_=>"Keine Einträge."};
            visible=library;
        }
        else Filter();
    }

    private void QueryChanged(object sender,TextChangedEventArgs e)
    {
        if(!switching && page=="Search") {catalogVersion++; Message(Notice); Filter();}
    }
    private void Sort(object sender,RoutedEventArgs e) {sort=(sort+1)%4; Filter();}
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
        var result=PlayQueue.Filter(pool,Search.Text);
        visible=sort switch {1=>result.OrderBy(t=>t.Title).ToArray(),2=>result.OrderBy(t=>t.Artist).ToArray(),
            3=>result.OrderBy(t=>t.Album).ToArray(),_=>result};
        Songs.Visibility=Visibility.Visible;
        RemoteRows.Visibility=Visibility.Collapsed;
        PlayAll.Visibility=Order.Visibility=Visibility.Visible;
        Songs.ItemsSource=visible;
        Songs.SelectedItem=queue.Current;
        Empty.Text=visible.Length!=0 ? "" : page switch {
            "Recent"=>"Noch keine Wiedergabe in dieser Sitzung.",
            "Likes"=>"Über die Titeloptionen zu Favoriten hinzufügen.",
            "Offline"=>"Über die Titeloptionen offline speichern.",
            "Search"=>"Keine Treffer in deiner Mediathek.",_=>"Keine Titel vorhanden."};
        var order=new[]{"","  ·  Titel A–Z","  ·  Künstler A–Z","  ·  Album A–Z"};
        Summary.Text=(detail is {List:null,Podcast:null} && !detail.Portrait ? detail.Subtitle+"  ·  ":"")+visible.Length+" Titel"+(page=="Detail" && visible.Length>0?"  ·  "+Math.Ceiling(visible.Sum(t=>t.Duration)/60)+" Min.":"")+order[sort];
        PlayAll.IsEnabled=visible.Length>0;
    }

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
        if(items.Length==0)return;
        var section=new StackPanel{Spacing=10};
        var heading=new Button{Content=title+"  ›",FontSize=21,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,
            Background=Ink(0,0,0,0),BorderThickness=new Thickness(0),Padding=new Thickness(3),Tag=destination};
        heading.Click+=Navigate;
        section.Children.Add(heading);
        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=14};
        var scroll=new ScrollViewer{HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
            VerticalScrollMode=ScrollMode.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=row};
        foreach(var item in items.Take(12))
        {
            var picture=new Image{Stretch=Stretch.UniformToFill};
            picture.Unloaded+=UnloadCover;
            picture.Loaded+=(_,_)=>CoverShelf(picture,item);
            var card=new StackPanel{Spacing=4,Width=156};
            card.Children.Add(new Border{CornerRadius=new CornerRadius(item.Portrait?78:13),Width=156,Height=156,
                Margin=new Thickness(0,0,0,5),Child=picture});
            card.Children.Add(new TextBlock{Text=item.Name,FontSize=15,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming=TextTrimming.CharacterEllipsis});
            card.Children.Add(new TextBlock{Text=item.Subtitle,Foreground=Ink(186,185,197),FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis});
            var tile=new Button{Background=Ink(0,0,0,0),BorderThickness=new Thickness(0),Padding=new Thickness(4),
                CornerRadius=new CornerRadius(14),Content=card};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tile,item.ToString());
            tile.Click+=(_,_)=>Enter(item);
            row.Children.Add(tile);
        }
        section.Children.Add(scroll);
        Shelves.Children.Add(section);
    }
    private void ShowFeature()
    {
        if(features.Length==0){ShowCover(Backdrop,null);return;}
        featureIndex%=features.Length;
        var f=features[featureIndex];
        Kicker.Text=albums.Length>0?"AUS DEINEN ALBEN":"AUS DEINER MEDIATHEK";
        FeatureTitle.Text=f.Name;
        Credit.Text=f.Subtitle+(albums.Length>0?"  ·  "+f.Tracks.Length+" Titel":"");
        CoverShelf(FeatureImage,f); CoverShelf(Backdrop,f);
        HeroNext.Visibility=V(features.Length>1);
    }
    private void FeaturePlay(object sender,RoutedEventArgs e)
    {
        var items=features[featureIndex].Tracks;
        queue.Set(items,items[0]);StartTrack(items[0]);
    }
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
    }
    private void DismissNotice(object sender,RoutedEventArgs e)=>Message(Notice);
}
