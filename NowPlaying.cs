using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;

namespace JellycloudMusic;

public sealed partial class MainWindow
{
    private bool lyricsOpen;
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
        lyricsOpen=false;
    }

    private void AddQueue(Track t,bool next)
    {
        queue.Insert(t,next);
        if(queue.Current==null)StartTrack(queue.Pick(0));
        else Message(Notice,(next?"Als Nächstes · ":"Zur Warteschlange hinzugefügt · ")+t.Title);
    }
    private void AddQueue(Track[] tracks,bool next)
    {
        if(tracks.Length==0)return;
        foreach(var t in next ? tracks.Reverse() : tracks) queue.Insert(t,next);
        if(queue.Current==null)StartTrack(queue.Pick(0));
        else
        {
            UpdatePlayer();
            Message(Notice,(next?"Als Nächstes · ":"Zur Warteschlange hinzugefügt · ")+(tracks.Length==1?tracks[0].Title:tracks.Length+" Titel"));
        }
        if(page=="Player")DisplayPlayer();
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
        Item("Aus der Warteschlange entfernen",()=>{if(queue.Remove(i))DisplayPlayer();},i!=queue.Index);
        if(FindAlbum(t)!=null)Item("Zum Album",()=>OpenAlbum(t));
        Item("Zum Künstler",()=>OpenArtist(t));
        menu.ShowAt(container);
    }
    private void PickQueue(object sender,ItemClickEventArgs e)
    {
        var i=queue.Items.ToList().FindIndex(t=>ReferenceEquals(t,e.ClickedItem));
        if(i>=0)StartTrack(queue.Pick(i));
    }

    private void QueueView(object sender,RoutedEventArgs e)
    {
        if(queue.Current==null)return;
        lyricsOpen=false;
        if(page=="Player")DisplayPlayer(); else Go("Player",remember:true);
    }
    private void LyricsView(object sender,RoutedEventArgs e)
    {
        lyricsOpen=true;
        DisplayPlayer();
    }
    private void DisplayPlayer()
    {
        if(queue.Current is not { } t)return;
        BigTitle.Content=t.Title;
        BigArtist.Content=t.Artist;
        ShowCover(LargeImage,t);ShowCover(Backdrop,t);Backdrop.Opacity=.32;
        var canRead=server is {HasLyrics:true} && t.InLibrary;
        ShowLyrics.Visibility=V(canRead);
        lyricsOpen &= canRead;
        Selected(ShowLyrics,lyricsOpen);
        Selected(UpNext,!lyricsOpen);
        QueueList.Visibility=V(!lyricsOpen);
        LyricsList.Visibility=V(lyricsOpen);
        TextStatus.Text="";
        QueueList.ItemsSource=queue.Items;
        QueueList.SelectedIndex=queue.Index;
        QueueList.ScrollIntoView(t);
        if(lyricsOpen)LoadText(t);
    }

    private async void LoadText(Track t)
    {
        if(server is not { } api)return;
        var request=++lyricRequest;
        var ct=view.Token;
        LyricsList.ItemsSource=null;
        TextStatus.Text="Liedtext wird geladen …";
        try
        {
            var value=await api.Text(t,ct);
            if(request!=lyricRequest || ct.IsCancellationRequested || !lyricsOpen)return;
            lines=Line.Parse(value);
            LyricsList.ItemsSource=lines;
            TextStatus.Text=lines.Length==0?"Für diesen Titel ist kein Liedtext verfügbar.":"";
        }
        catch(Exception ex)
        {
            if(request==lyricRequest && !ct.IsCancellationRequested && lyricsOpen)
            { TextStatus.Text="Liedtext konnte nicht geladen werden."; HandleError(ex); }
        }
    }

    private void JumpLine(object sender,ItemClickEventArgs e)
    {
        if(e.ClickedItem is Line {Seconds:>=0} l && media!=null && player.PlaybackSession.CanSeek)
            player.PlaybackSession.Position=TimeSpan.FromSeconds(l.Seconds);
    }
    private void Highlight(double position)
    {
        if(page!="Player" || !lyricsOpen || lines.Length==0 || lines[0].Seconds<0 || LyricsList.ItemsSource==null)return;
        var i=Array.FindLastIndex(lines,l=>l.Seconds<=position);
        if(LyricsList.SelectedIndex==i)return;
        LyricsList.SelectedIndex=i;
        if(i>=0)LyricsList.ScrollIntoView(lines[i]);
    }
    private void ShuffleClick(object sender,RoutedEventArgs e)
    {
        if(queue.Current==null)
        {
            var items=visible.Where(t=>t.Podcast==null || t.Podcast.Filename!=null).ToArray();
            if(items.Length==0)return;
            queue.Set(items);queue.Mix();StartTrack(queue.Pick(0));
        }
        else {queue.Mix();if(page=="Player")DisplayPlayer();}
        Message(Notice,"Warteschlange gemischt");
    }
    private void RepeatClick(object sender,RoutedEventArgs e)
    {
        repeatMode=(repeatMode+1)%3;
        ShowRepeat();
        settings.Repeat=repeatMode;
        SaveSettings();
        Message(Notice,repeatMode switch {1=>"Warteschlange wiederholen",2=>"Titel wiederholen",_=>"Wiederholung aus"});
    }

    private void ShowRepeat()
    {
        Repeat.Background=repeatMode==0?Ink(0,0,0,0):Ink(86,72,133);
        ((FontIcon)Repeat.Content).Glyph=repeatMode==2?"\uE8ED":"\uE8EE";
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
        catch(Exception ex){if(!closed && api==server)HandleError(ex);}
    }
    private readonly Dictionary<int,double> resume=new();
    private async void ReportProgress(Track t,double seconds,bool done)
    {
        if(t.Podcast is not { } episode || server is not { } api)return;
        lastProgress=seconds;
        resume[episode.Id]=done?0:seconds;
        try {await api.SavePosition(episode.Id,seconds,done,lifetime.Token);}
        catch(Exception ex){if(!closed && api==server)HandleError(ex);}
    }
}
