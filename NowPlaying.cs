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
        else { Message(Notice,(next?Lang.T("Als Nächstes · "):Lang.T("Zur Warteschlange hinzugefügt · "))+t.Title); UpdatePlayer(); RefreshQueue(); }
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
            Message(Notice,(next?Lang.T("Als Nächstes · "):Lang.T("Zur Warteschlange hinzugefügt · "))+(tracks.Length==1?tracks[0].Title:tracks.Length+Lang.T(" Titel")));
        }
        RefreshQueue();
    }
    // Sofort spielen, ohne die Warteschlange zu ersetzen.
    private void PlayNow(Track track)
    {
        queue.Insert(track,true);
        if(queue.Current==null)PlayChosen(queue.Pick(0));
        else if(queue.Current.Id!=track.Id && queue.Move(1,true) is { } next)PlayChosen(next);
    }
    // Beim Überfahren des kleinen Covers: Pfeile zum Vergrößern.
    private void ShowExpandHint(object sender,RoutedEventArgs e)
    {
        ExpandHint.Opacity=1;
        Motion.Scale(ExpandGlyph,1,220);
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
        // Auch wenn die Musik auf einem anderen Gerät läuft: Hier öffnet sich der große Player. Die Geräte
        // wählt man nur über ihren Knopf.
        if(queue.Current==null && mirror==null)return;
        // Mit der Warteschlange der Leiste geht er gleich bei der Liste auf. Im großen Player selbst gibt es den Knopf
        // nur schmal, dort wechselt er zwischen Cover und Liste.
        if(ReferenceEquals(sender,QueueButton)) bigPanel=page!="Player" || !(bigPanel && playerTab==0);
        if(ReferenceEquals(sender,QueueButton) || ReferenceEquals(sender,UpNext)) playerTab=0;
        if(page!="Player") { Go("Player",remember:true); return; }
        ArrangeBig();
        DisplayPlayer();
    }
    private void LyricsView(object sender,RoutedEventArgs e) { playerTab=1; DisplayPlayer(); }
    private void SimilarView(object sender,RoutedEventArgs e) { playerTab=2; DisplayPlayer(); }
    private void CreditsView(object sender,RoutedEventArgs e) { playerTab=3; DisplayPlayer(); }
    private int shownTab;
    private string shownTrack="";

    private void DisplayPlayer()
    {
        // Läuft die Musik auf einem anderen Gerät, zeigt derselbe Player deren Titel.
        var there=mirror;
        if((there==null ? queue.Current : mirrorTrack ?? there.Session.Track.Display()) is not { } t)return;
        // Was diese App nicht kennt, hat weder Liedtext noch Ähnliche; Künstler und Album gehen über den Namen.
        var known=there==null || mirrorTrack!=null;
        BigTitle.Content=t.Title;
        BigArtist.Content=t.Artist;
        BigTitle.IsHitTestVisible=BigTitle.IsTabStop=known || Unmatched is {Album.Length:>0};
        BigArtist.IsHitTestVisible=BigArtist.IsTabStop=known || Unmatched!=null;
        ShowSuggested();
        BigQuality.Visibility=V(there==null && BigQualityText.Text.Length>0);
        if(there!=null) BigSpark.Visibility=Visibility.Collapsed;
        ShowCover(LargeImage,t);
        ShowCover(Backdrop,t);Backdrop.Opacity=.42;
        ShowVideo();
        var canRead=known && server is {HasLyrics:true} && t.InLibrary;
        var canMatch=known && server!=null && t.Podcast==null;
        ShowLyrics.Visibility=V(canRead);
        ShowSimilar.Visibility=V(canMatch);
        ShowCredits.Visibility=V(known);
        if(playerTab==1 && !canRead || playerTab==2 && !canMatch || playerTab==3 && !known) playerTab=0;
        Selected(UpNext,playerTab==0);
        Selected(ShowLyrics,playerTab==1);
        Selected(ShowSimilar,playerTab==2);
        Selected(ShowCredits,playerTab==3);
        QueueArea.Visibility=V(playerTab==0);
        LyricsList.Visibility=V(playerTab==1);
        ExtraPane.Visibility=V(playerTab>=2);
        ExtraPane.Margin=default;
        TextStatus.Text="";
        LyricsTools.Visibility=Visibility.Collapsed;
        if(shownTab!=playerTab) queueScroll=true;
        if(playerTab==0) RenderQueue();
        if(shownTab!=playerTab)
        {
            shownTab=playerTab;
            foreach(var pane in new FrameworkElement[]{QueueArea,LyricsList,ExtraPane})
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
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, PlaceNotice);
    }

    // Aus, Zufall, smart, aus.
    private void ShuffleClick(object sender,RoutedEventArgs e)
    {
        if(!queue.Shuffle) { SetShuffle(true); Message(Notice,Lang.T("Zufallswiedergabe an")); }
        else if(!queue.Smart && SmartFits(queue.Current)) { Message(Notice,Lang.T("Smarte Wiedergabe: Passende Titel kommen dazu")); SetSmart(true); }
        else { SetShuffle(false); Message(Notice,Lang.T("Zufallswiedergabe aus")); }
        if(page=="Player")DisplayPlayer();
    }
    private void RepeatClick(object sender,RoutedEventArgs e)
    {
        repeatMode=(repeatMode+1)%3;
        ShowModes();
        settings.Repeat=repeatMode;
        SaveSettings();
        RepeatChanged();
        Message(Notice,repeatMode switch {1=>Lang.T("Warteschlange wiederholen"),2=>Lang.T("Titel wiederholen"),_=>Lang.T("Wiederholung aus")});
    }

    private void BeginReport()
    {
        playId=Guid.NewGuid();started=tick=DateTime.UtcNow;
        heard=lastProgress=0;
        reported=wasPlaying=false;
    }

    private void Observe(double position,double duration)
    {
        // Auf einem anderen Gerät zählt dessen Stelle (FollowThere).
        if(mirror==null)Highlight(position);
        var now=DateTime.UtcNow;
        var delta=Math.Clamp((now-tick).TotalSeconds,0,1.5);
        tick=now;
        if(media==null || queue.Current is not { } t)return;
        var playing=player.PlaybackSession.PlaybackState==MediaPlaybackState.Playing;
        // Gemeldet und gemerkt wird, wann der Titel wirklich anlief, nicht wann er geladen wurde.
        if (playing && !wasPlaying && heard==0) started=now;
        // In den Verlauf kommt nur, was wirklich läuft, nicht beim angehaltenen Durchklicken.
        if (playing && !wasPlaying && t.Id!="radio:live") { skipped=0; NoteHistory(t); }
        if (playing && !wasPlaying && t.Podcast==null)
        {
            RememberRecent(t);
            RememberHeard(t);
            NoteStarted(t);
        }
        if(playing && wasPlaying)heard+=delta;
        if(t.Podcast!=null)
        {
            if(position>0 && ((wasPlaying && !playing) || Math.Abs(position-lastProgress)>=10))
                ReportProgress(t,position,false);
        }
        else if((t.InLibrary || t.Stream!=null && server is { IsSubsonic:false }) && settings.ReportListens && duration>0 && !reported && heard>=Math.Min(240,duration/2))
        {
            reported=true;
            CountRecent(t);
            ReportListen(t.Stream is null || t.Duration>0 ? t : t with { Duration=duration },playId,started);
        }
        wasPlaying=playing;
    }

    private async void ReportListen(Track t,Guid id,DateTime at)
    {
        if(server is not { } api)return;
        // Ein gestreamter Titel, der inzwischen in der Mediathek liegt, zählt wie dieser.
        try {await (t.Stream is not { } entry ? api.Listen(t.Id,id,at,lifetime.Token)
            : Known(entry) is { } own ? api.Listen(own.Id,id,at,lifetime.Token) : api.ListenStreamed(t,id,at,lifetime.Token));}
        // Ohne Server, etwa bei einer lokalen Kopie, fehlt nur die Meldung; das steht schon oben.
        catch(Exception ex){if(!closed && api==server && !behind)HandleError(ex);return;}
        // Kurz darauf kennt ihn auch die Liste des Servers.
        await Task.Delay(TimeSpan.FromSeconds(5));
        if(!closed && api==server)SyncRecent(true);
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
