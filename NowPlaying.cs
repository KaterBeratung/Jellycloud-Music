using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;

namespace JellycloudMusic;

public sealed partial class MainWindow
{
    // 0 Warteschlange, 1 Liedtext, 2 Ähnliche Songs, 3 Credits
    private int playerTab;
    private int repeatMode, lyricRequest;
    private Line[] lines=[];
    private Guid playId;
    private DateTime started, tick;
    private double heard, lastProgress;
    private bool reported, wasPlaying;

    private void ResetReports()
    {
        lyricRequest++;
        lines=[];
        reported=false;
        playerTab=0;
    }

    private void AddQueue(Track t,bool next)
    {
        queue.Insert(t,next);
        sought=default;
        if(queue.Current==null && mirror is not { Active: true })StartTrack(queue.Pick(0));
        else { Message(Notice,(next?"Als Nächstes · ":"Zur Warteschlange hinzugefügt · ")+t.Title); UpdatePlayer(); }
    }
    private void AddQueue(Track[] tracks,bool next)
    {
        if(tracks.Length==0)return;
        foreach(var t in next ? tracks.Reverse() : tracks) queue.Insert(t,next);
        sought=default;
        if(queue.Current==null && mirror is not { Active: true })StartTrack(queue.Pick(0));
        else
        {
            UpdatePlayer();
            Message(Notice,(next?"Als Nächstes · ":"Zur Warteschlange hinzugefügt · ")+(tracks.Length==1?tracks[0].Title:tracks.Length+" Titel"));
        }
        if(page=="Player")DisplayPlayer();
    }
    // Sofort spielen, ohne die Warteschlange zu ersetzen.
    private void PlayNow(Track track)
    {
        queue.Insert(track,true);
        if(queue.Current==null)PlayChosen(queue.Pick(0));
        else if(queue.Current.Id!=track.Id && queue.Move(1,true) is { } next)PlayChosen(next);
    }
    private void QueueContext(UIElement sender,Microsoft.UI.Xaml.Input.ContextRequestedEventArgs e)
    {
        if(e.OriginalSource is not FrameworkElement source)return;
        var container=source as ListViewItem ?? Ancestor<ListViewItem>(source);
        if(container==null || QueueList.ItemFromContainer(container) is not Track t)return;
        e.Handled=true;
        var i=queue.Items.ToList().FindIndex(x=>ReferenceEquals(x,t));
        var menu=new MenuFlyout();
        void Item(string label,Action action,bool enabled=true)
        {
            var option=new MenuFlyoutItem{Text=label,IsEnabled=enabled};
            option.Click+=(_,_)=>action();
            menu.Items.Add(option);
        }
        Item("Aus der Warteschlange entfernen",()=>
        {
            if(!queue.Remove(i))return;
            if(t.Suggested)rejected.Add(PlayQueue.SongKey(t));
            DisplayPlayer();
        },i!=queue.Index);
        if(t.Stream is {} entry && server is {LibraryOnly:false}) Item("Auf den Server laden",()=>Run(()=>Download([entry],entry.Name)));
        if(t.Podcast==null && t.Artist.Length>0) Item("Link zum Teilen kopieren",()=>Run(()=>ShareTrack(t)));
        if(FindAlbum(t)!=null)Item("Zum Album",()=>OpenAlbum(t));
        Item("Zum Künstler",()=>OpenArtist(t));
        if(ShowInPlaylist(t) is {} shown)menu.Items.Add(shown);
        menu.ShowAt(container);
    }
    private void PickQueue(object sender,ItemClickEventArgs e)
    {
        var i=queue.Items.ToList().FindIndex(t=>ReferenceEquals(t,e.ClickedItem));
        if(i>=0)PlayChosen(queue.Pick(i));
    }

    // Beim Überfahren des kleinen Covers: Pfeile zum Vergrößern, in der großen Ansicht zum Verkleinern.
    private void ShowExpandHint(object sender,RoutedEventArgs e)
    {
        // Gespiegelt öffnet das Cover die Geräteliste.
        if(mirror!=null)return;
        ExpandGlyph.Glyph=page=="Player" ? "\uE73F" : "\uE740";
        ExpandHint.Opacity=1;
        Motion.Scale(ExpandGlyph,1,220);
        var label=page=="Player" ? "Player verkleinern" : "Großer Player";
        Label(ExpandButton,label);
    }
    private void HideExpandHint(object sender,RoutedEventArgs e) { ExpandHint.Opacity=0; Motion.Scale(ExpandGlyph,.6f); }

    // Ein Klick auf eine freie Stelle der Leiste wirkt wie ein Klick auf das Cover. Knöpfe, Links und Regler zählen nicht.
    private void BarTapped(object sender,Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        for(var at=e.OriginalSource as DependencyObject;at!=null && !ReferenceEquals(at,sender);at=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at))
            if(at is Microsoft.UI.Xaml.Controls.Control)return;
        QueueView(ExpandButton,e);
    }

    private void QueueView(object sender,RoutedEventArgs e)
    {
        if(mirror!=null && !(page=="Player" && ReferenceEquals(sender,ExpandButton))){ShowDevices(ExpandButton,e);return;}
        if(queue.Current==null)return;
        // Der Knopf in der Leiste schließt die große Ansicht wieder, das Cover auch.
        if(page=="Player" && ReferenceEquals(sender,ExpandButton)){Back(sender,e);HideExpandHint(sender,e);return;}
        if(page=="Player" && ReferenceEquals(sender,QueueButton) && playerTab==0){Back(sender,e);return;}
        if(ReferenceEquals(sender,QueueButton) || ReferenceEquals(sender,UpNext)) playerTab=0;
        if(page=="Player")DisplayPlayer(); else Go("Player",remember:true);
    }
    private void LyricsView(object sender,RoutedEventArgs e) { playerTab=1; DisplayPlayer(); }
    private void SimilarView(object sender,RoutedEventArgs e) { playerTab=2; DisplayPlayer(); }
    private void CreditsView(object sender,RoutedEventArgs e) { playerTab=3; DisplayPlayer(); }
    private int shownTab;
    private string shownTrack="";

    private void DisplayPlayer()
    {
        if(queue.Current is not { } t)return;
        BigTitle.Content=t.Title;
        BigArtist.Content=t.Artist;
        ShowSuggested();
        ShowCover(LargeImage,t);ShowCover(Backdrop,t);Backdrop.Opacity=.42;
        ShowVideo();
        var canRead=server is {HasLyrics:true} && t.InLibrary;
        var canMatch=server!=null && t.Podcast==null;
        ShowLyrics.Visibility=V(canRead);
        ShowSimilar.Visibility=V(canMatch);
        if(playerTab==1 && !canRead || playerTab==2 && !canMatch) playerTab=0;
        Selected(UpNext,playerTab==0);
        Selected(ShowLyrics,playerTab==1);
        Selected(ShowSimilar,playerTab==2);
        Selected(ShowCredits,playerTab==3);
        QueueList.Visibility=V(playerTab==0);
        LyricsList.Visibility=V(playerTab==1);
        ExtraPane.Visibility=V(playerTab>=2);
        ExtraPane.Margin=default;
        TextStatus.Text="";
        LyricsTools.Visibility=Visibility.Collapsed;
        QueueList.ItemsSource=null;
        QueueList.ItemsSource=queue.Items;
        QueueList.SelectedIndex=queue.Index;
        QueueList.ScrollIntoView(t);
        if(shownTab!=playerTab)
        {
            shownTab=playerTab;
            foreach(var pane in new FrameworkElement[]{QueueList,LyricsList,ExtraPane})
                if(pane.Visibility==Visibility.Visible) Motion.Enter(pane,14);
        }
        if(shownTrack!=t.Id)
        {
            shownTrack=t.Id;
            Motion.Enter(LargeArt,18,380);
        }
        if(playerTab==1)LoadText(t);
        else if(playerTab==2)ShowSimilarPane(t);
        else if(playerTab==3)ShowCreditsPane(t);
        else ExtraPane.Content=null;
    }

    // Aus, Zufall, smart, aus.
    private void ShuffleClick(object sender,RoutedEventArgs e)
    {
        if(!queue.Shuffle) { SetShuffle(true); Message(Notice,"Zufallswiedergabe an"); }
        else if(!queue.Smart && SmartFits(queue.Current)) { Message(Notice,"Smarte Wiedergabe: Passende Titel kommen dazu"); SetSmart(true); }
        else { SetShuffle(false); Message(Notice,"Zufallswiedergabe aus"); }
        if(page=="Player")DisplayPlayer();
    }
    private void RepeatClick(object sender,RoutedEventArgs e)
    {
        repeatMode=(repeatMode+1)%3;
        ShowModes();
        settings.Repeat=repeatMode;
        SaveSettings();
        Message(Notice,repeatMode switch {1=>"Warteschlange wiederholen",2=>"Titel wiederholen",_=>"Wiederholung aus"});
    }

    private void BeginReport()
    {
        playId=Guid.NewGuid();started=tick=DateTime.UtcNow;
        heard=lastProgress=0;
        reported=wasPlaying=false;
    }

    private void Observe(double position,double duration)
    {
        Highlight(position);
        var now=DateTime.UtcNow;
        var delta=Math.Clamp((now-tick).TotalSeconds,0,1.5);
        tick=now;
        if(media==null || queue.Current is not { } t)return;
        var playing=player.PlaybackSession.PlaybackState==MediaPlaybackState.Playing;
        if (playing && !wasPlaying && t.Podcast==null)
        {
            recent.RemoveAll(x=>x.Id==t.Id);
            recent.Insert(0,t);
            if(recent.Count>60)recent.RemoveAt(60);
            RememberHeard(t);
        }
        if(playing && wasPlaying)heard+=delta;
        if(t.Podcast!=null)
        {
            if(position>0 && ((wasPlaying && !playing) || Math.Abs(position-lastProgress)>=10))
                ReportProgress(t,position,false);
        }
        else if(t.InLibrary && settings.ReportListens && duration>0 && !reported && heard>=Math.Min(240,duration/2))
        {
            reported=true;
            ReportListen(t,playId,started);
        }
        wasPlaying=playing;
    }

    private async void ReportListen(Track t,Guid id,DateTime at)
    {
        if(server is not { } api)return;
        try {await api.Listen(t.Id,id,at,lifetime.Token);}
        // Ohne Server, etwa bei einer lokalen Kopie, fehlt nur die Meldung; das steht schon oben.
        catch(Exception ex){if(!closed && api==server && !behind)HandleError(ex);}
    }
    private readonly Dictionary<int,double> resume=new();
    private async void ReportProgress(Track t,double seconds,bool done)
    {
        if(t.Podcast is not { } episode || server is not { } api)return;
        lastProgress=seconds;
        resume[episode.Id]=done?0:seconds;
        try {await api.SavePosition(episode.Id,seconds,done,lifetime.Token);}
        catch(Exception ex){if(!closed && api==server && !behind)HandleError(ex);}
    }
}
