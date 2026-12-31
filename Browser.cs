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
    private Shelf[] albums=[], artists=[], lists=[], shows=[];
    private Playlist[] playlists=[];
    private Dictionary<string,Track> index = new();
    private List<string> likes = [];
    private readonly Stack<(string Page, Shelf? Shelf, string Query, double Offset, View? View)> trail = new();
    private readonly List<Track> recent = [];
    private bool switching, offlineMode;
    private Offline? offline;
    private CancellationTokenSource view = new();
    private SortChoice detailSort = new();
    private string headerKey = "";

    private void InitBrowser()
    {
        Stage.SizeChanged += (_,_) => SizeArt();
        InitLyrics();
        Search.Capsule();
        InitMotion();
        SettingsPane.SizeChanged += (_,e) => SettingsColumn.Width=Math.Clamp(e.NewSize.Width-56,200,780);
        foreach(var pane in new[]{HomePane,ViewPane,SettingsPane,ExtraPane,SideScroll}) SmoothScroll.Attach(pane);
        // Listen bringen ihren ScrollViewer erst mit, wenn sie sichtbar sind.
        InitQueueView();
        foreach(var list in new ListViewBase[]{Songs,Tiles,QueueList,LyricsList})
        {
            void Soften(){if(Descendant<ScrollViewer>(list) is {} inner)SmoothScroll.Attach(inner);}
            list.Loaded+=(_,_)=>Soften();
            list.SizeChanged+=(_,_)=>Soften();
        }
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(MouseBack), true);
        Closed += (_,_) => view.Cancel();
    }

    private void Adapt(double width)
    {
        bool compact = width < 920;
        var bodyWidth=width-(compact?76:244);
        // Bei niedrigen Fenstern rücken die Einträge zusammen, damit Statistik und Verwaltung sichtbar bleiben.
        bool low = compact || Root.ActualHeight < 920;
        MoreLabel.Visibility=V(!compact);
        MoreNav.Margin=new Thickness(0,low ? 4 : 12,0,0);
        MoreNav.HorizontalContentAlignment=compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        foreach (var b in Tabs.Children.OfType<Button>().Where(b => b.Tag is string))
        {
            var stack = (StackPanel)b.Content;
            stack.Children[1].Visibility = V(!compact);
            b.Height=compact||low?30:39;
            b.Padding = new Thickness(compact ? 13 : 14,0,compact ? 13 : 14,0);
        }
        NavShell.Width=compact ? 68 : 236;
        Tabs.Margin=new Thickness(0,0,compact ? 6 : 8,0);
        // Ganz niedrig auch ohne Luft dazwischen, sonst rutscht „Mehr“ unter den Rand.
        Tabs.Spacing=low && Root.ActualHeight<780 ? 0 : 2;
        SideRule.Margin=low ? new Thickness(12,4,12,4) : new Thickness(12,14,12,10);
        LibraryLabel.Margin=new Thickness(14,low ? 8 : 19,0,low ? 3 : 6);
        LibraryLabel.Visibility=PlaylistLinks.Visibility=AccountName.Visibility=V(!compact);
        SideRule.Visibility=V(!compact && PlaylistLinks.Children.Count>0);
        // Schmal stehen Zurück, Einstellungen und Menü untereinander.
        Grid.SetColumn(SettingsButton,compact ? 0 : 1);
        Grid.SetColumn(Menu,compact ? 0 : 2); Grid.SetRow(Menu,compact ? 1 : 0);
        SettingsButton.HorizontalAlignment=Menu.HorizontalAlignment=compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        AdaptPlayer(width);
        // Schmal rücken die Reiter des großen Players zusammen, damit keiner in eine zweite Zeile rutscht. Er hat
        // keine Seitenleiste; breit steht die Liste neben dem Cover, rechts davon noch der Knopf zum Verkleinern.
        var tight=(width<860 ? width-96 : (width-70)*11/20-48)<420;
        foreach(var tab in PlayerTabs.Children.OfType<Button>())
        {
            tab.Padding=new Thickness(tight ? 7 : 12,0,tight ? 7 : 12,0);
            tab.FontSize=tight ? 13 : 14;
        }
        ShowSimilar.Content=tight ? Lang.T("Ähnlich") : Lang.T("Ähnliche Songs");
        PlayerTabs.Spacing=tight ? 4 : 8; PlayerTabs.InvalidateMeasure();
        SortLabel.Visibility=V(bodyWidth>760);
        // Ganz schmal gibt das Filterfeld nach, damit daneben noch Mischen, Sortieren, Auswählen und „…“ Platz haben.
        Find.Width=bodyWidth<460 ? Math.Clamp(bodyWidth-330,68,112) : bodyWidth<620 ? 150 : bodyWidth<900 ? 190 : 260;
        Find.Padding=new Thickness(bodyWidth<460 ? 12 : 16,10,bodyWidth<460 ? 12 : 16,8);
        ArrangeHeader(bodyWidth);
        ShowVideo();
        SizeArt();
    }

    // Bei Titellisten stehen Filter und Sortierung neben den Play-Knöpfen, bei Kacheln neben der Überschrift; ist es
    // dafür zu schmal, auch dort darunter. Stehen sie unten, hat die Überschrift die ganze Breite.
    private void ArrangeHeader(double bodyWidth)
    {
        var below=!IsTilePage || bodyWidth<620;
        Grid.SetColumnSpan(HeadText,below ? 5 : 1);
        foreach(var part in new FrameworkElement[]{Find,Order,SelectStart,NewList,DetailMenu})
        {
            Grid.SetRow(part,below ? 1 : 0);
            part.Margin=new Thickness(0,below ? 14 : 0,0,0);
        }
    }

    // Ganz schmal fällt in der Leiste die Wolke weg; das Herz bleibt.
    private bool roomyBar = true;

    // Breit: Titel, Steuerung mit Fortschritt, Lautstärke nebeneinander. Schmal: Fortschritt über die ganze Breite.
    private void AdaptPlayer(double width)
    {
        bool narrow = width < 760;
        PlayerBar.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        PlayerBar.ColumnDefinitions[1].Width = narrow ? GridLength.Auto : new GridLength(1.5, GridUnitType.Star);
        PlayerBar.ColumnDefinitions[2].Width = narrow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        Grid.SetRowSpan(NowBlock, narrow ? 1 : 2);
        Grid.SetRowSpan(ExtraBlock, narrow ? 1 : 2);
        Grid.SetColumn(ProgressBlock, narrow ? 0 : 1);
        Grid.SetColumnSpan(ProgressBlock, narrow ? 3 : 1);
        Transport.Spacing = width < 900 ? 2 : 10;
        SoundPanel.Width = width < 1100 ? 130 : 174;
        SoundPanel.Visibility = V(width >= 830);
        QueueButton.Visibility = V(width >= 650);
        CurrentMore.Visibility = V(width >= 900);
        Shuffle.Visibility = Repeat.Visibility = V(width >= 600);
        if (roomyBar != width >= 600) { roomyBar = width >= 600; UpdateHeart(); }
        ShowDeviceLabel();
        ArrangeBig();
        // Breit steht die Meldung mittig über dem Play-Knopf, ohne in die Seitenleiste zu ragen.
        Grid.SetColumn(Alert, narrow ? 1 : 0);
        Grid.SetColumnSpan(Alert, narrow ? 1 : 2);
        PlaceNotice();
    }

    private void ResetBrowser()
    {
        view.Cancel();
        EndSelection();
        offlineMode=false;
        trail.Clear(); ForgetRecent(); ForgetSearches(); PlaylistLinks.Children.Clear();
        ResetMixes();
        ForgetBlocked();
        artistPhotos.Clear();
        page="Home"; detail=null; headerKey="";
        albums=artists=shows=lists=[];
        playlists=[]; likes.Clear(); index.Clear();
        ResetHome();
        Songs.Header=null;
        Unpin();
        Tiles.ItemsSource=LyricsList.ItemsSource=null;
        ClearQueueView();
        ViewPane.Content=ExtraPane.Content=null;
        current=null; playerTab=0; playSource=null; similar.Clear(); radios.Clear();
        foreach(var img in new[]{LargeImage,Backdrop}) UnloadCover(img,new RoutedEventArgs());
        Search.Text="";
        ResetSearch();
        BigTitle.Content=BigArtist.Content="";
        resume.Clear(); ResetReports();
    }

    private void Reindex()
    {
        index = library.DistinctBy(t=>t.Id).ToDictionary(t=>t.Id);
        RenewCovers(all: false);
        albums = Music.Albums(library);
        artists = Music.Artists(library);
        ShowRecent();
        lists = playlists.Where(p=>!p.Liked).OrderByDescending(p=>p.Favorite).ThenByDescending(p=>p.Mine)
            .Select(p=>new Shelf(p.Title, (p.Mine ? "" : (p.Owner ?? Lang.T("Geteilt"))+" · ")+Lang.F("{0} Titel", p.TrackIds.Length),
                Music.Resolve(p.TrackIds,index),p)).ToArray();
        DrawSidebar();
        // Die geöffnete Ansicht auf den neuen Stand bringen.
        if (detail?.List is { } p) detail=lists.FirstOrDefault(l=>l.List!.Name==p.Name);
        else if (detail?.Mix is { } mix) detail=FindMix(mix) ?? detail;
        else if (detail is {Podcast:null} open)
            detail=(open.Portrait ? FindArtist(open.Name) : albums.FirstOrDefault(a=>a.Name==open.Name && a.Subtitle==open.Subtitle)) ?? open;
        headerKey="";
        if (page=="Detail" && detail==null) page="Lists";
        DispatcherQueue.TryEnqueue(KeepUp);
    }

    private ScrollViewer? CurrentScroller() =>
        page=="Home" ? HomePane : page=="Settings" ? SettingsPane : page=="View" ? ViewPane :
        Tiles.Visibility==Visibility.Visible ? Descendant<ScrollViewer>(Tiles) :
        Songs.Visibility==Visibility.Visible ? Descendant<ScrollViewer>(Songs) : null;

    private void ScrollTo(double offset) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
    {
        if (CurrentScroller() is not { } scroller) return;
        scroller.UpdateLayout();
        scroller.ChangeView(null,offset,null,true);
    });

    private void Go(string next, Shelf? item=null, bool remember=false, string query="", View? view=null, double? back=null)
    {
        // Aus der Suche heraus etwas geöffnet: Den Begriff merken.
        if (remember && page=="Search" && next is not ("Search" or "Settings" or "Player")) NoteSearch();
        if (remember && (page!=next || detail!=item || current!=view)) trail.Push((page,detail,Search.Text,CurrentScroller()?.VerticalOffset ?? 0,current));
        else if (next=="Home") trail.Clear();
        this.view.Cancel(); this.view.Dispose(); this.view=new CancellationTokenSource();
        EndSelection();
        // Beim Öffnen steht in der Wiedergabeliste der laufende Titel oben.
        if (next=="Player" && page!="Player") queueScroll=true;
        switching=true;
        page=next; detail=item; current=view; detailSort=new(); headerKey="";
        // Video läuft nur, solange man im großen Player gewählt hat.
        if (next != "Player") { videoMode=false; bigPanel=false; SetFullScreen(false); }
        // Ein geöffneter Mix kann Titel aus dem Netz enthalten.
        if (next == "Detail" && item?.Mix != null) WishAhead(item.Tracks.Take(Prefetch.PerList).Select(t => t.Stream).OfType<CatalogEntry>());
        Search.Text=query;
        switching=false;
        Message(Notice);
        Unpin();
        Render();
        if (next == "Search") Run(() => RefreshSaved(lifetime.Token));
        returnTo=back;
        if (page=="View") _ = BuildView(false);
        else
        {
            ViewPane.Content=null;
            ScrollTo(back ?? 0);
        }
        if(back!=null) return;
        // Die neue Seite gleitet herein, der große Player kommt von unten. Seiten aus dem Baukasten
        // blenden ihren Inhalt selbst ein; beides zugleich würde flackern.
        foreach(var pane in new FrameworkElement[]{HomePane,Browse,SettingsPane,Expanded})
            if(pane.Visibility==Visibility.Visible) Motion.Enter(pane, pane==Expanded ? 56 : 16, pane==Expanded ? 340 : 260);
    }

    // Neu zeichnen nach Änderungen vom Server, ohne den Nutzer aus seiner Stelle zu werfen.
    private void RefreshView()
    {
        if (page is "Player" or "View") return;
        var offset=CurrentScroller()?.VerticalOffset ?? 0;
        Render();
        ScrollTo(offset);
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement {Tag: string tag}) return;
        trail.Clear();
        View? section = tag switch
        {
            "Discover"=>DiscoverView(), "Downloads"=>DownloadsView(), "Watches"=>WatchesView(),
            "Stats"=>StatsView(), "Manage"=>ManageView(), "Videos"=>VideosView(), _=>null
        };
        if (section != null) Go("View",view:section);
        else Go(tag);
    }

    private void Back(object sender, RoutedEventArgs e)
    {
        // Ein Künstler kommt mit dem jetzigen Stand zurück, etwa nachdem eines seiner Alben gelöscht wurde.
        if (trail.TryPop(out var previous)) Go(previous.Page,previous.Shelf is {Portrait:true} artist ? FindArtist(artist.Name) ?? artist : previous.Shelf,
            false,previous.Query,previous.View,previous.Offset);
        else Go("Home");
    }

    private static bool Held(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void Shortcut(object sender, KeyRoutedEventArgs e)
    {
        if (Library.Visibility!=Visibility.Visible || dialogOpen) return;
        var focused=FocusManager.GetFocusedElement(Root.XamlRoot);
        var typing=focused is TextBox or PasswordBox or ComboBox or ComboBoxItem;
        var control=Held(VirtualKey.Control);
        if (e.Key==VirtualKey.Escape && FullVideo.Visibility==Visibility.Visible) SetFullScreen(false);
        else if (e.Key==VirtualKey.Escape && selecting) EndSelection();
        else if (e.Key==VirtualKey.Delete && selecting && !typing) DeleteSelection();
        else if (e.Key==VirtualKey.A && control && selecting && !typing) SelectAllRows(true);
        // Die Leertaste hakt beim Auswählen die Zeile ab, statt die Wiedergabe anzuhalten.
        else if (e.Key==VirtualKey.Space && selecting && focused is Microsoft.UI.Xaml.Controls.Primitives.SelectorItem) return;
        else if (e.Key==VirtualKey.Escape && headFilter is {Text.Length:>0} && ReferenceEquals(focused,headFilter)) headFilter.Text="";
        else if (e.Key==VirtualKey.Escape && page!="Home") Back(sender,e);
        else if (e.Key==VirtualKey.Left && Held(VirtualKey.Menu)) Back(sender,e);
        else if (e.Key==VirtualKey.F && control && page=="Detail" && detail!=null && IsAlbumOrList(detail) && headFilter!=null)
        { headFilter.StartBringIntoView(); headFilter.Focus(FocusState.Programmatic); headFilter.SelectAll(); }
        else if (e.Key==VirtualKey.F && control) OpenSearch(sender,e);
        else if ((int)e.Key==188 && control) OpenSettings(sender,e); // Strg+Komma
        else if (e.Key==VirtualKey.Right && control && !typing) BarSkip(1);
        else if (e.Key==VirtualKey.Left && control && !typing) BarSkip(-1);
        else if (e.Key==VirtualKey.Space && !typing && focused is not (Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
            or ToggleSwitch or MenuFlyoutItem)) BarToggle(sender,e);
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
        // Die Akzentfarbe selbst, keine Kopie: Ein Farbwechsel wirkt sofort.
        b.Background=selected ? (Brush)Application.Current.Resources["Accent"] : Ink(0,0,0,0);
        b.Foreground=selected ? Ink(21,17,39) : Ink(238,237,245);
    }

    private const int RecentlyAdded = 30;
    private bool IsTilePage => page is "Albums" or "ArtistAlbums" or "Added" or "Artists" or "Lists" or "Podcasts";
    // „ArtistAlbums“ und „ArtistTracks“ sind „Alben“ und „Titel“ der Mediathek, nur mit dem Künstler in detail.

    private void Render()
    {
        BackBar.Visibility=V(trail.Count>0 && page is not ("Home" or "Player"));
        Dock(page=="Player");
        Adapt(Root.ActualWidth);
        AccountName.Text=SourceName.Text;
        foreach (var b in Tabs.Children.OfType<Button>().Where(b => b.Tag is string))
            Selected(b,(string)b.Tag==page || page=="View" && current?.Nav==(string)b.Tag);
        ShowSideGroups();
        var inSettings=page=="Settings" || page=="View" && current?.Nav=="Settings";
        SettingsButton.Background=inSettings ? (Brush)Application.Current.Resources["Accent"] : Ink(0,0,0,0);
        if(inSettings) SettingsButton.Foreground=Ink(21,17,39);
        else SettingsButton.ClearValue(Control.ForegroundProperty);
        HighlightSidebar();
        ShowModes();

        HomePane.Visibility=V(page=="Home");
        SettingsPane.Visibility=V(page=="Settings");
        ViewPane.Visibility=V(page=="View");
        Browse.Visibility=V(page is not ("Home" or "Player" or "Settings" or "View"));
        Expanded.Visibility=V(page=="Player");
        var tile=IsTilePage;
        Tiles.Visibility=V(tile);
        Songs.Visibility=V(!tile);
        BrowseHeader.Visibility=V(page!="Detail");
        SearchBar.Visibility=V(page=="Search");
        Search.PlaceholderText=server is { LibraryOnly:false } ? Lang.T("Titel, Künstler, Album oder Link") : Lang.T("Titel, Künstler oder Album");
        // Bei „Zuletzt hinzugefügt“ ist die Reihenfolge der Sinn der Seite.
        Order.Visibility=V(page!="Added");
        NewList.Visibility=V(page=="Lists" && (server?.CanEdit ?? true));
        // Playlists vom Server übernehmen kann nur Downtify.
        // In den Titellisten liegt darin „Mehrere bearbeiten“.
        DetailMenu.Visibility=V(page=="Podcasts" && server!=null || page=="Lists" && server is {IsSubsonic:false}
            || page is "Tracks" or "ArtistTracks" or "Likes" && OwnServer);
        PlayRow.Visibility=V(!tile);
        if(selecting && !CanSelect) EndSelection();
        SelectStart.Visibility=V(page is "Albums" or "ArtistAlbums" or "Tracks" or "ArtistTracks" or "Likes" && OwnServer);
        Label(SelectStart,SelectsAlbums ? Lang.T("Alben auswählen") : Lang.T("Titel auswählen"));
        Find.Visibility=V(page is not ("Search" or "Detail"));
        if(Find.Visibility==Visibility.Visible && Find.Text!=Search.Text) Find.Text=Search.Text;
        Headline.Text=page switch {
            "Recent"=>Lang.T("Zuletzt gehört"),"Albums"=>Lang.T("Alben"),"Artists"=>Lang.T("Künstler"),"Lists"=>"Playlists","Likes"=>Lang.T("Favoriten"),
            "Search"=>Lang.T("Suche"),"Offline"=>Lang.T("Offline verfügbar"),"Podcasts"=>"Podcasts","Added"=>Lang.T("Zuletzt hinzugefügt"),
            "Detail" or "ArtistAlbums" or "ArtistTracks"=>detail?.Name ?? "",_=>Lang.T("Alle Titel")};
        Summary.Text=Empty.Text="";
        ShowSortLabel();
        MarkSource();
        if(page=="Player") { DisplayPlayer(); return; }
        if(page=="Home")
        {
            DrawHome();
            visible=library;
            return;
        }
        if(page=="Settings") { ShowCover(Backdrop,library.FirstOrDefault()); Backdrop.Opacity=.16; ShowSettings(); Pin(Lang.T("Einstellungen"),SettingsTitle); return; }
        if(page=="View") { ShowCover(Backdrop,library.FirstOrDefault()); Backdrop.Opacity=.16; return; }
        ShowCover(Backdrop,detail?.Art ?? library.FirstOrDefault());
        // Ohne eigenes Bild liegt die Kachel einer Playlist auf ruhigem, dunklem Grund.
        var plain=page=="Detail" && detail?.List is {} shown && !OwnPicture(detail) && MixCovers.OfPlaylist(shown.Name,shown.Cover)==null;
        Backdrop.Opacity=plain?0:page=="Detail"?.36:.16;
        if(tile) ShowTiles();
        else Filter();
    }

    private void ShowTiles()
    {
        var source=page switch {
            "Albums"=>albums.OrderBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).ToArray(),
            "ArtistAlbums"=>detail is {} artist ? AlbumsOf(artist).OrderBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).ToArray() : [],
            // albums steht schon mit dem Neuesten vorn.
            "Added"=>albums.Take(RecentlyAdded).ToArray(),
            "Artists"=>artists,"Lists"=>lists,_=>shows};
        var word=Search.Text.Trim();
        bool Has(string text)=>text.Contains(word,StringComparison.CurrentCultureIgnoreCase);
        if(word.Length>0) source=source.Where(s=>Has(s.Name) || page is "Albums" or "ArtistAlbums" or "Added" && Has(s.Subtitle)).ToArray();
        var shelves=Sorting.Shelves(source,CurrentSort);
        repainting=true;
        Tiles.ItemsSource=shelves;
        repainting=false;
        Tiles.Footer=page=="Lists" && word.Length==0 ? ListsFooter() : null;
        if(page=="Lists") RefreshMixes();
        Summary.Text=shelves.Length==1 ? Lang.T("1 Eintrag") : shelves.Length+Lang.T(" Einträge");
        Empty.Text=shelves.Length>0 || Tiles.Footer!=null?"":word.Length>0?Lang.F("Keine Treffer für „{0}“.",word):page switch {
            "Lists"=>NewList.Visibility==Visibility.Visible?Lang.T("Über + eine Playlist erstellen."):Lang.T("Keine Playlists vorhanden."),
            "Podcasts"=>Lang.T("Keine abonnierten Podcasts. Über „…“ oben rechts abonnieren."),"Albums" or "ArtistAlbums" or "Added"=>Lang.T("Keine Albumangaben vorhanden."),_=>Lang.T("Keine Einträge.")};
        visible=library;
        RestoreSelection();
    }

    // ---------- Sortieren ----------

    private SortChoice CurrentSort => page=="Detail" ? detail?.List is {} list ? settings.PlaylistSort(list.Name) : detailSort
        : settings.Sorting.GetValueOrDefault(page) ?? new();

    // Die Titel der offenen Sammlung in der gewählten Reihenfolge; so werden sie auch abgespielt.
    private Track[] Sorted(IEnumerable<Track> source, SortChoice choice) =>
        page=="Detail" && detail?.List!=null ? Sorting.Playlist(source,choice) : Sorting.Tracks(source,choice);

    // Auch wer eine Playlist von außen abspielt, hört sie in ihrer gewählten Reihenfolge.
    private Track[] Arranged(Shelf item) =>
        item.List is {} list ? Sorting.Playlist(item.Tracks,settings.PlaylistSort(list.Name)) : item.Tracks;

    private (SortKey Key,string Label)[] SortOptions() => page switch
    {
        "Albums" or "ArtistAlbums"=>[(SortKey.Default,"Name"),(SortKey.Artist,Lang.T("Künstler")),(SortKey.Added,Lang.T("Zuletzt hinzugefügt")),(SortKey.Count,Lang.T("Anzahl Titel"))],
        "Artists"=>[(SortKey.Default,"Name"),(SortKey.Count,Lang.T("Anzahl Titel"))],
        "Lists"=>[(SortKey.Default,Lang.T("Standard")),(SortKey.Title,"Name"),(SortKey.Count,Lang.T("Anzahl Titel"))],
        "Podcasts"=>[(SortKey.Default,Lang.T("Standard")),(SortKey.Title,"Name")],
        "Detail" when detail is {List:null,Podcast:null,Portrait:false,Mix:null}=>[(SortKey.Default,Lang.T("Albumreihenfolge")),(SortKey.Title,Lang.T("Titel")),(SortKey.Duration,Lang.T("Dauer"))],
        "Detail" when detail?.List!=null=>[(SortKey.Default,Lang.T("Reihenfolge der Playlist")),(SortKey.Title,"Name"),(SortKey.Artist,Lang.T("Künstler")),
            (SortKey.Album,"Album"),(SortKey.Released,Lang.T("Erscheinungsdatum")),(SortKey.Added,Lang.T("Zuletzt hinzugefügt"))],
        // Ohne eigene Reihenfolge ordnet die Mediathek nach Künstler, Album und Titelnummer.
        "Recent" or "Likes" or "Detail"=>[(SortKey.Default,page=="Recent"?Lang.T("Zuletzt gehört"):page=="Likes"?Lang.T("Favoriten-Reihenfolge"):detail?.Mix!=null?Lang.T("Mix-Reihenfolge"):Lang.T("Standard")),
            (SortKey.Title,Lang.T("Titel")),(SortKey.Artist,Lang.T("Künstler")),(SortKey.Album,"Album"),(SortKey.Added,Lang.T("Zuletzt hinzugefügt")),(SortKey.Released,Lang.T("Erscheinungsdatum")),(SortKey.Duration,Lang.T("Dauer"))],
        _=>[(SortKey.Default,Lang.T("Künstler")),(SortKey.Title,Lang.T("Titel")),(SortKey.Album,"Album"),(SortKey.Added,Lang.T("Zuletzt hinzugefügt")),
            (SortKey.Released,Lang.T("Erscheinungsdatum")),(SortKey.Duration,Lang.T("Dauer"))]
    };

    private TextBlock? headSortLabel;

    private string SortText()
    {
        var choice=CurrentSort;
        var label=SortOptions().FirstOrDefault(o=>o.Key==choice.Key).Label ?? SortOptions()[0].Label;
        return label+(choice.Reverse?" ↓":"");
    }

    private void ShowSortLabel()
    {
        SortLabel.Text=SortText();
        if(headSortLabel!=null) headSortLabel.Text=SortLabel.Text;
    }

    private void SortOpening(object? sender,object e) => FillSort(((MenuFlyout)sender!).Items);

    private void FillSort(IList<MenuFlyoutItemBase> items)
    {
        items.Clear();
        var chosen=CurrentSort;
        // Bei Playlists wie bei Apple Music: Ein zweiter Klick auf die gewählte Zeile dreht die Reihenfolge um.
        if(page=="Detail" && detail?.List!=null)
        {
            items.Add(new MenuFlyoutItem{Text=Lang.T("Sortieren nach"),IsEnabled=false});
            foreach(var (key,label) in SortOptions())
            {
                var here=key==chosen.Key;
                var row=new ToggleMenuFlyoutItem{Text=label,IsChecked=here};
                if(here) TwoLines(row,label,Lang.T("Reihenfolge umkehren"));
                row.Click+=(_,_)=>ChooseSort(new(key,here && !chosen.Reverse));
                items.Add(row);
            }
            return;
        }
        foreach(var (key,label) in SortOptions())
        {
            var option=new RadioMenuFlyoutItem{Text=label,GroupName="sort",IsChecked=key==chosen.Key};
            option.Click+=(_,_)=>ChooseSort(CurrentSort with {Key=key});
            items.Add(option);
        }
        items.Add(new MenuFlyoutSeparator());
        var reverse=new ToggleMenuFlyoutItem{Text=Lang.T("Reihenfolge umkehren"),IsChecked=chosen.Reverse};
        reverse.Click+=(_,_)=>ChooseSort(CurrentSort with {Reverse=reverse.IsChecked});
        items.Add(reverse);
    }

    private void ChooseSort(SortChoice choice)
    {
        if(page=="Detail" && detail?.List is {} list) { settings.SortPlaylist(list.Name,choice); SaveSettings(); }
        else if(page=="Detail") detailSort=choice;
        else { settings.Sorting[page]=choice; SaveSettings(); }
        if(IsTilePage) Render(); else { ShowSortLabel(); Filter(); }
    }

    // ---------- Titellisten ----------

    private void FindChanged(object sender,TextChangedEventArgs e)
    {
        if(switching || Find.Visibility!=Visibility.Visible || Search.Text==Find.Text) return;
        Search.Text=Find.Text;
        if(IsTilePage) ShowTiles(); else Filter();
    }

    private void QueryChanged(object sender,TextChangedEventArgs e)
    {
        if(!switching && page=="Search") {Message(Notice); Filter();}
        // Ein angetippter Verlaufseintrag: Erst jetzt stehen die Treffer da und der Knopf ist weg.
        if(leaveSearch) { leaveSearch=false; DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,LeaveSearchBox); }
    }

    private void Filter()
    {
        var pool=page switch {
            "Recent"=>recent.ToArray(),
            "Detail" or "ArtistTracks"=>detail?.Tracks ?? [],
            "Likes"=>Music.Resolve(likes,index),
            "Offline"=>offline?.Kept(library) ?? [],
            _=>library
        };
        var order=CurrentSort;
        if(order.Key==SortKey.Default && page is not ("Recent" or "Likes" or "Detail")) order=order with {Key=SortKey.Artist};
        visible=Sorted(PlayQueue.Filter(pool,Search.Text),order);
        Songs.Visibility=Visibility.Visible;
        var query=Search.Text.Trim();
        if(query!=searchShown) { searchShown=query; searchAll=false; }
        BuildHeader();
        // Beim Austauschen der Liste meldet sie alles als abgewählt; das zählt nicht.
        repainting=true;
        Songs.ItemsSource=SearchRows(query);
        repainting=false;
        SelectRunning();
        ArrangeSearch();
        // Ohne eigene Treffer spricht bei der Suche der Katalog; ohne Katalog steht es mitten auf der Seite.
        var searching=page=="Search" && query.Length>0;
        var none=searching && visible.Length==0;
        if(page=="Search") PlayRow.Visibility=Order.Visibility=V(!none);
        var nothing=none && !CatalogAllowed && LibraryShelves(query) is { People.Length:0, Records.Length:0 };
        Empty.Text=visible.Length!=0 || page=="Detail" || searching && !nothing ? "" : query.Length>0 ? Lang.F("Keine Treffer für „{0}“.",query) : page switch {
            "Recent"=>Lang.T("Noch nichts gehört."),
            "Likes"=>Lang.T("Über das Herz neben einem Titel zu Favoriten hinzufügen."),
            "Offline"=>Lang.T("Über „Auf diesem PC speichern“ in den Titeloptionen."),
            _=>Lang.T("Keine Titel vorhanden.")};
        // Auf Album und Playlist steht es unter dem Suchfeld, mitten auf der Seite läge es im Kopf.
        if(page=="Detail" && headNone!=null)
        {
            headNone.Text=Lang.F("Keine Treffer für „{0}“.",Search.Text.Trim());
            headNone.Visibility=V(visible.Length==0 && Search.Text.Trim().Length>0);
        }
        Summary.Text=none ? "" : Lang.F("{0} Titel", visible.Length);
        PlayAll.IsEnabled=ShuffleAll.IsEnabled=visible.Length>0;
    }

    // Über der Titelliste: der große Kopf der Detailseite, Suchtreffer und die Spaltenüberschriften.
    private void BuildHeader()
    {
        var query=Search.Text.Trim();
        var key=page=="Search" ? "Search "+query : page=="Detail" && detail!=null ? "Detail "+SourceKey(detail) : page;
        if(key==headerKey && Songs.Header!=null) { MarkColumns(); return; }
        headerKey=key;
        var panel=new StackPanel{Spacing=18,Margin=new Thickness(0,0,0,4)};
        // Bei leerem Feld steht zuerst, was zuletzt gesucht wurde.
        if(page=="Search" && query.Length==0 && SearchHistory() is { } history) panel.Children.Add(Inset(history));
        // „Gemerkt“ steht in der Suche ganz oben.
        if(page=="Search" && CatalogAllowed) panel.Children.Add(Inset(Live(part=>SavedRail(part,query))));
        if(page=="Search" && query.Length>0)
        {
            var (people,records)=LibraryShelves(query);
            if(people.Length+records.Length+visible.Length>0) panel.Children.Add(Inset(SearchTitle(Lang.T("In deiner Mediathek"))));
            if(people.Length>0) panel.Children.Add(Inset(Section(Lang.T("Künstler"),people.Take(ArtistsShown))));
            if(records.Length>0) panel.Children.Add(Inset(Section(Lang.T("Alben"),records.Take(AlbumsShown))));
            if(people.Length+records.Length>0 && visible.Length>0)
                panel.Children.Add(new TextBlock{Text=Lang.T("Titel"),FontSize=21,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new Thickness(12,4,0,0)});
        }
        else if(page=="Detail" && detail is { } open)
        {
            panel.Children.Add(DetailHead(open));
            if(open.Portrait)
            {
                var records=AlbumsOf(open);
                if(records.Length>0) panel.Children.Add(Inset(Section(Lang.T("Alben"),records,all:true,more:()=>Go("ArtistAlbums",detail,true))));
                var titles=new StackPanel();
                titles.Children.Add(SectionHeading(Lang.T("Titel"),more:()=>Go("ArtistTracks",detail,true)));
                panel.Children.Add(Inset(titles));
            }
        }
        if(page!="Search" || query.Length==0 || visible.Length>0) panel.Children.Add(ColumnHead());
        Songs.Header=panel;
    }

    private static FrameworkElement Inset(FrameworkElement row) { row.Margin=new Thickness(12,0,12,0); return row; }

    private Shelf[] AlbumsOf(Shelf artist)
    {
        // Über die Kennung: Titel als Ganzes zu vergleichen dauert bei großen Mediatheken spürbar.
        var own=artist.Tracks.Select(t=>t.Id).ToHashSet();
        return albums.Where(a=>a.Tracks.Any(t=>own.Contains(t.Id))).ToArray();
    }

    private void OpenShelf(object sender,ItemClickEventArgs e)=>Enter((Shelf)e.ClickedItem);
    private async void Enter(Shelf item)
    {
        if(item.Podcast is { } show && server is { } api)
        {
            var ct=view.Token;
            try
            {
                Message(Notice,Lang.T("Folgen werden geladen …"));
                var episodes=await api.Episodes(show.Id,ct);
                if(ct.IsCancellationRequested)return;
                item=item with {Tracks=episodes.Select(e=>Music.EpisodeTrack(show,e)).ToArray()};
            }
            catch(Exception ex){if(!ct.IsCancellationRequested) HandleError(ex);return;}
        }
        Go("Detail",item,true);
    }
    private static readonly BitmapImage?[] sleeves=new BitmapImage?[8];
    // Dieselbe Instanz je Motiv: Ein neues Bild wäre erst einen Augenblick lang leer.
    private static BitmapImage Fallback(string? id)
    {
        uint h=0;
        foreach(var c in id??"")h=unchecked(h*31+c);
        return sleeves[h%8]??=new BitmapImage(new Uri("ms-appx:///Assets/Sleeve"+(h%8)+".jpg"));
    }
    private void CoverShelf(Image image,Shelf s)
    {
        if(s.List is {Cover.Length:>0} list && server!=null) { ShowListCover(image,s.Name,list.Cover!); return; }
        // Künstler mit gespeichertem Foto zeigen es; sonst bleibt es beim Cover.
        if(s.Portrait && ShowArtistPhoto(image,s.Name,()=>ShowCover(image,s.Art))) return;
        ShowCover(image,s.Art);
        if(s.Art==null)image.Source=Fallback(s.Name);
    }
    private void LoadTile(FrameworkElement element,DataContextChangedEventArgs e)
    {
        if(e.NewValue is not Shelf s)return;
        if(element.FindName("TileCover") is Border parent)parent.CornerRadius=new CornerRadius(s.Portrait?83:16);
        // Die Kacheln werden wiederverwendet: Das gezeichnete Cover muss beim nächsten Inhalt wieder weg.
        var drawn=DrawnCover(s,166);
        if(element.FindName("TileDrawn") is Border over)over.Child=drawn;
        if(drawn==null)CoverShelf((Image)element,s);
        else Drop((Image)element);
        if(element.FindName("TilePlayButton") is Button play)play.Visibility=V(s.Tracks.Length>0);
    }
    private void DismissNotice(object sender,RoutedEventArgs e)=>Message(Notice);
}
