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
            Go("Artists"); await Capture("artists");
            Go("Lists"); await Capture("playlists");
            Go("Detail",lists.First()); await Capture("detail");
            Go("Tracks");
            PlayFrom(visible[0]);
            await Task.Delay(1300);
            QueueView(this,e);
            await Capture("now");
            LyricsView(this,e);
            await Capture("text");
            Go("Home");
            var scale=Root.XamlRoot.RasterizationScale;
            AppWindow.Resize(new((int)(510*scale),(int)(680*scale)));
            await Capture("compact");
            Go("Tracks");await Capture("smalltracks");
            Go("Search"); await Capture("smallsearch");
            Go("Home");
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
