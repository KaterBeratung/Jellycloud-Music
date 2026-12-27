using JellycloudMusic.Core;
using System.Net;
using System.Text.Json;

static void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK  " + description);
}
static async Task Reject<T>(Func<Task> run, string label) where T : Exception
{
    try { await run(); }
    catch (T) { Check(true, label); return; }
    throw new Exception(label);
}
const string host = "https://demo.invalid/music";
var handler = new Mock();
using var api = new Downtify(host, handler);
var session = await api.ConnectAsync("test", "password", null, null, default);
Check(session.User == "test" && handler.Body.Contains("device_name"), "Anmeldung und JSON-Format");
var tracks = await api.LibraryAsync(true, default);
Check(tracks.Length == 2 && tracks[0].HasCover && tracks[0].LocalPath == null && tracks[0].Time == "3:07", "Bibliothek und Metadaten");
Check((await api.StreamAsync(tracks[0], default)).AbsoluteUri == host + "/api/v1/tracks/t1/stream?sig=ok", "Signierte Wiedergabe mit Basispfad");
var queue = new PlayQueue();
queue.Set(tracks, tracks[0]);
Check(queue.Move(1,false) == tracks[1] && queue.Move(1,false) == null, "Automatisches Ende der Liste");
Check(queue.Move(1,true) == tracks[0] && queue.Move(-1,true) == tracks[1], "Manueller Titelwechsel");
Check(PlayQueue.Filter(tracks,"  NACHT ").Single().Id == "t2", "Suche nach Album");
using var byCode = new Downtify(host, new Mock());
Check((await byCode.ConnectAsync("", "", "1234-5678", null, default)).Token == "test-key", "Kopplungscode");
using var restore = new Downtify(host, new Mock());
await Reject<InvalidDataException>(() => restore.ConnectAsync("", "", null, session with { ServerId = "other" }, default), "Fremde Serverkennung abweisen");
using var revoked = new Downtify(host, new Mock { Revoked = true });
await revoked.ConnectAsync("", "", null, session, default);
await Reject<HttpRequestException>(() => revoked.LibraryAsync(false,default), "Abgelaufene Anmeldung");
using var wrong = new Downtify(host, new Mock { Version = 2 });
await Reject<InvalidDataException>(() => wrong.ConnectAsync("a","b",null,null,default), "Unbekannte API abweisen");
using var empty = new Downtify(host, new Mock { Empty = true });
await empty.ConnectAsync("", "", null, session, default);
Check((await empty.LibraryAsync(false, default)).Length == 0, "Leere Bibliothek");

var sorted=Music.Albums([tracks[0] with {TrackNumber=2},tracks[0] with {Id="t3", TrackNumber=1},tracks[0] with {Artist="B"}]);
Check(sorted.Length==2 && sorted[0].Tracks[0].Id=="t3","Albumgruppierung und Titelnummer");
var repeated=Music.Resolve(["t1","t2","t1"],tracks.ToDictionary(t=>t.Id));
queue.Set(repeated,repeated[2]);
Check(queue.Index==2,"Zweites Vorkommen startet an der richtigen Position");
queue.Insert(tracks[1],true);queue.Mix();
Check(queue.Current==tracks[0] && queue.Items.Count==4,"Mischen erhält laufenden Titel und Duplikate");
Check(Line.Parse(new(null,"[00:02.30][01:01.2]Test\n[00:05]Zwei")) is
    [{Seconds:2.3},{Seconds:5},{Seconds:61.2}],"LRC mit mehreren Zeitmarken");
Check(Line.Parse(new("Text",null)).Single().Seconds<0,"Einfacher Liedtext");

if (args.Contains("--fixture"))
{
    using var client = new Downtify("http://127.0.0.1:45819");
    await client.ConnectAsync("test","local",null,null,default);
    var list = await client.LibraryAsync(false,default);
    Check(list.Length == 8, "HTTP-Bibliothek");
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var ct=timeout.Token;
    Check(client.CanEdit && client.HasPodcasts && client.HasLyrics,"Serverfunktionen");
    var id=list[0].Id;
    var state=(await client.Favorites(ct)).Contains(id);
    await client.Like(id,!state,ct);
    Check((await client.Favorites(ct)).Contains(id)!=state,"Favoriten lesen und schreiben");
    await client.Like(id,state,ct);
    string name="Test "+Guid.NewGuid();
    await client.Create(name,ct);
    await client.Add(name,id,ct);
    Check((await client.Playlists(ct)).Single(p=>p.Name==name).TrackIds.Single()==id,"Playlist erstellen und Titel hinzufügen");
    await client.Remove(name,id,0,ct);
    Check((await client.Playlists(ct)).Single(p=>p.Name==name).TrackIds.Length==0,"Titel entfernen");
    Check(Line.Parse(await client.Text(list[0],ct)).Last().Seconds==15.1,"Zeitmarken vom Server");
    await client.Listen(id,Guid.NewGuid(),DateTime.UtcNow,ct);
    var result=(await client.SearchCatalog("Lokal & Test",ct)).Single();
    Check(result.Name=="Lokal & Test" && await client.Enqueue(result,ct)==1 && (await client.Jobs(ct)).Last().Status=="done","Katalog, Auftrag und Status");
    var show=(await client.Podcasts(ct)).Single();
    var episode=(await client.Episodes(show.Id,ct)).Single();
    await client.SavePosition(episode.Id,12,false,ct);
    Check((await client.Episodes(show.Id,ct)).Single().PositionSeconds==12,"Folgen laden und Position sichern");
    using var podcast=Windows.Media.Core.MediaSource.CreateFromUri(await client.StreamAsync(Music.EpisodeTrack(show,episode),ct));
    await podcast.OpenAsync();
    Check(podcast.Duration?.TotalSeconds==24,"Podcast als signierter Stream");
    var cache=new Offline(client.Current!,Path.Combine(AppContext.BaseDirectory,"fixture"));
    await cache.Save(client,list[0],ct);
    Check(cache.Read().Single().LocalPath==cache.Find(list[0]),"Offline-Kopie komplett geschrieben");
    Check(new Offline(client.Current! with {User="other"},Path.Combine(AppContext.BaseDirectory,"fixture")).Read().Length==0,"Lokale Kopien nach Konto getrennt");
    cache.Remove(list[0]);
    Check(cache.Read().Length==0,"Lokale Kopie entfernt");
    var uri = await client.StreamAsync(list[0],default);
    using var stream = Windows.Media.Core.MediaSource.CreateFromUri(uri);
    await stream.OpenAsync();
    Check(stream.Duration?.TotalSeconds == 24, "Windows öffnet den signierten Teststream");
    var fileName = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav");
    try
    {
        using var http = new HttpClient();
        await File.WriteAllBytesAsync(fileName, await http.GetByteArrayAsync(uri));
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(fileName);
        using var source = Windows.Media.Core.MediaSource.CreateFromStorageFile(file);
        await source.OpenAsync();
        Check(source.Duration?.TotalSeconds == 24, "Windows öffnet die lokale WAV-Datei");
    }
    finally { File.Delete(fileName); }
}

sealed class Mock : HttpMessageHandler
{
    public bool Revoked, Empty;
    public int Version = 1;
    public string Body = "";
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var path = req.RequestUri!.AbsolutePath;
        Body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
        bool secure = path.StartsWith("/music/api/v1/");
        if (secure && (Revoked || req.Headers.Authorization?.ToString() != "Bearer test-key"))
            return new(HttpStatusCode.Unauthorized);
        if (!secure && req.Headers.Authorization != null) throw new Exception("Token before server verification");
        object data = path switch
        {
            "/music/api/server/info" => new { product = "Downtify", api_version = Version, server_id = "abc",
                capabilities = new { signed_urls = true, password_sign_in = true } },
            "/music/api/auth/token" or "/music/api/auth/pair" => new { token = "test-key", user = new {username = "test"} },
            "/music/api/v1/library" when Empty => new { tracks = Array.Empty<string>() },
            "/music/api/v1/library" => new { tracks = new object[] {
                new { id="t1", title="A", artist="X", album="Tag", duration=187.1, has_cover=true, local_path="fake" },
                new { id="t2", title="B", artist="Y", album="Nacht", duration=11 } } },
            "/music/api/v1/sign" => new { urls = new[] {"/api/v1/tracks/t1/stream?sig=ok"} },
            _ => throw new Exception(path)
        };
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(data)) };
    }
}
