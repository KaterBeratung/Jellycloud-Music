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
            CatalogSearch(this,e); await Capture("catalog");
            var row=((Core.RemoteRow[])RemoteRows.ItemsSource)[1];
            var streamed=row.Entry!.ToTrack(); queue.Set([streamed],streamed); StartTrack(streamed);
            await Task.Delay(1500); await Capture("streaming");
            Go("Lists"); await Capture("playlists");
            Go("Detail",lists.First()); await Capture("detail");
            Go("Tracks"); PlayFrom(visible[0]); await Task.Delay(1300);
            QueueView(this,e); await Capture("now");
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
