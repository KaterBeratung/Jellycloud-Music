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
Check(session.User == "test" && handler.Device.Contains("device_name"), "Anmeldung und JSON-Format");
var tracks = await api.LibraryAsync(true, default);
Check(tracks.Length == 2 && tracks[0].HasCover && tracks[0].LocalPath == null && tracks[0].Time == "3:07", "Bibliothek und Metadaten");
Check((await api.StreamAsync(tracks[0], default)).AbsoluteUri == host + "/api/v1/tracks/t1/stream?sig=ok", "Signierte Wiedergabe mit Basispfad");
var queue = new PlayQueue();
queue.Set(tracks, tracks[0]);
Check(queue.Move(1,false) == tracks[1] && queue.Move(1,false) == null, "Automatisches Ende der Liste");
Check(queue.Move(1,true) == tracks[0] && queue.Move(-1,true) == tracks[1], "Manueller Titelwechsel");
Check(PlayQueue.Filter(tracks,"  NACHT ").Single().Id == "t2", "Suche nach Album");

var order = Enumerable.Range(0, 30).Select(i => new Track("s" + i, "T" + i, "X", "Y", 1)).ToArray();
var shuffled = new PlayQueue();
shuffled.Set(order, order[4]);
shuffled.SetShuffle(true);
Check(shuffled.Shuffle && shuffled.Current == order[4] && !shuffled.Items.SequenceEqual(order) && shuffled.Items.Count == 30, "Zufall mischt und behält den laufenden Titel");
shuffled.SetShuffle(false);
Check(shuffled.Items.SequenceEqual(order) && shuffled.Current == order[4], "Zufall aus stellt die Reihenfolge wieder her");

Check(api.SignedIn && api.Admin, "Mit Passwort zusätzlich Web-Sitzung für die Verwaltung");
await api.Post("api/users", new { username = "neu" }, default);
Check(handler.Cookie == "downtify_session=web-1" && handler.Bearer == null && handler.Body.Contains("\"username\":\"neu\""), "Verwaltung nur mit Sitzung, ohne Geräteschlüssel");
Check(handler.Radio == null, "Radio-Kopf nur beim Radio");
await api.Post("api/v1/radio/wake", null, default);
Check(handler.Radio == "1", "Radio-Änderung mit eigenem Kopf");
var refused = await api.Get("api/forbidden", default).ContinueWith(t => t.Exception?.InnerException as ApiException);
Check(refused is { Status: HttpStatusCode.Forbidden, Message: "Das darf nur ein Administrator." }, "Fehlende Rechte verständlich melden");

using (var relay = new RadioRelay(_ => Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent([4, 5, 6]) { Headers = { ContentType = new("audio/mpeg") } } })))
using (var listener = new HttpClient())
{
    Check(relay.Address.Host == "127.0.0.1" && (await listener.GetByteArrayAsync(relay.Address)).SequenceEqual(new byte[] { 4, 5, 6 }), "Radio-Weiterleitung liefert den Strom");
    Check((await listener.GetAsync(new Uri(relay.Address, "/falsch"))).StatusCode == HttpStatusCode.NotFound, "Radio-Weiterleitung nur mit der zufälligen Adresse");
}

var alive = new Mock();
using (var restarted = new Downtify(host, alive))
{
    await restarted.ConnectAsync("", "", null, session with { Web = "web-1", Role = "admin" }, default);
    await restarted.KeepWebAlive(default);
    Check(restarted.Admin && alive.Path.EndsWith("/api/me") && alive.Cookie == "downtify_session=web-1", "Start hält die Web-Sitzung am Leben");
}
using (var stale = new Downtify(host, new Mock()))
{
    await stale.ConnectAsync("", "", null, session with { Web = "web-alt", Role = "admin" }, default);
    await stale.KeepWebAlive(default);
    Check(!stale.SignedIn && stale.Current!.Token == "test-key" && (await stale.LibraryAsync(false, default)).Length == 2, "Abgelaufene Web-Sitzung vergessen, App bleibt angemeldet");
}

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
var shared=Music.Artists([tracks[0] with {Id="s1",Artist="A"},tracks[0] with {Id="s2",Artist="B"},tracks[0] with {Id="s3",Artist="A, B"}]);
Check(shared.Single(a=>a.Name=="A").Tracks.Length==2 && shared.Single(a=>a.Name=="B").Tracks.Length==2 && shared.Single(a=>a.Name=="A, B").Tracks.Length==1,
    "Gemeinsame Titel stehen bei jedem Künstler");
var repeated=Music.Resolve(["t1","t2","t1"],tracks.ToDictionary(t=>t.Id));
queue.Set(repeated,repeated[2]);
Check(queue.Index==2,"Zweites Vorkommen startet an der richtigen Position");
queue.Insert(tracks[1],true);queue.Mix();
Check(queue.Current==tracks[0] && queue.Items.Count==4,"Mischen erhält laufenden Titel und Duplikate");
Check(Line.Parse(new(null,"[00:02.30][01:01.2]Test\n[00:05]Zwei")) is
    [{Seconds:2.3},{Seconds:5},{Seconds:61.2}],"LRC mit mehreren Zeitmarken");
Check(Line.Parse(new("Text",null)).Single().Seconds<0,"Einfacher Liedtext");

Track[] mixed=[new("a","Zebra","Berta","Zwei",30,Added:1),new("b","Ärger","Anton","Eins",90,Added:3),new("c","Anfang","Cäsar","Drei",60,Added:2)];
string Ids(IEnumerable<Track> t)=>string.Concat(t.Select(x=>x.Id));
Check(Ids(Sorting.Tracks(mixed,new()))=="abc" && Ids(Sorting.Tracks(mixed,new(SortKey.Default,true)))=="cba","Standardreihenfolge und Umkehren");
Check(Ids(Sorting.Tracks(mixed,new(SortKey.Title)))=="cba" && Ids(Sorting.Tracks(mixed,new(SortKey.Artist)))=="bac","Sortieren nach Titel und Künstler mit Umlauten");
Check(Ids(Sorting.Tracks(mixed,new(SortKey.Duration)))=="acb" && Ids(Sorting.Tracks(mixed,new(SortKey.Added)))=="bca","Sortieren nach Dauer und Neuzugang");
Shelf[] boxes=[new("Klein","",[mixed[0]]),new("Groß","",[mixed[1],mixed[2]])];
Check(Sorting.Shelves(boxes,new(SortKey.Count))[0].Name=="Groß" && Sorting.Shelves(boxes,new(SortKey.Title))[0].Name=="Groß","Alben sortieren");
var line=new PlayQueue();line.Set(mixed,mixed[1]);
Check(!line.Remove(1) && line.Remove(0) && line.Index==0 && line.Current==mixed[1] && line.Items.Count==2,"Aus der Warteschlange entfernen");

var prefs=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
try
{
    Check(Settings.Load(prefs) is {Theme:"Midnight",Volume:70,LiveActivity:true},"Voreinstellungen ohne Datei");
    var mine=new Settings{Theme="AMOLED",Volume=300,Repeat=2,Last=new("k",["a"],"a")};
    mine.Sorting["Tracks"]=new(SortKey.Album,true);
    Check(mine.Save(prefs) && Settings.Load(prefs) is {Theme:"AMOLED",Volume:100,Repeat:2} back && back.Sorting["Tracks"]==new SortChoice(SortKey.Album,true)
        && back.Last!.CurrentId=="a" && back.PlayerId==mine.PlayerId,"Einstellungen speichern und laden");
    File.WriteAllText(prefs,"{kaputt");
    Check(Settings.Load(prefs).Theme=="Midnight","Beschädigte Einstellungen abfangen");
}
finally { File.Delete(prefs); }

ServerEvent? Read(string json)=>ServerEvent.Parse(System.Text.Encoding.UTF8.GetBytes(json));
var command=Read("""{"type":"playback_command","player":"dev1:me","action":"load","position":12.5,"queue":{"items":[{"track_id":"t1"},{"track_id":"t2"}],"index":1}}""")!;
Check(command.IsFor("me") && !command.IsFor("you") && command.Position==12.5 && command.Index==1 && command.Queue is ["t1","t2"],"Fernsteuerungsbefehl lesen");
var pace=new ActivityPace(); var t0=new DateTime(2026,1,1,12,0,0,DateTimeKind.Utc);
bool Due(string state,double at,double after)=>pace.Due(new(state,mixed[0],at,1),t0.AddSeconds(after));
Check(Due("playing",0,0) && !Due("playing",1,1) && Due("playing",30,30),"Laufende Wiedergabe alle 30 Sekunden melden");
Check(Due("playing",100,31) && !Due("playing",101,32),"Sprung in der Zeitleiste sofort melden");
Check(Due("paused",101,32) && !Due("paused",101,40) && Due("paused",101,62),"Pausierte Wiedergabe bleibt sichtbar");
Check(!Due("paused",101,1900),"Nach 30 Minuten Pause verstummen");
Check(Due("stopped",0,1901) && !Due("stopped",0,1990) && pace.Idle,"Gestoppt nur einmal melden");
Check(Read("""{"status":"done","progress":100}""") is {Type:"download",Action:"done"} && Read("""{"type":"library_changed"}""")!.Type=="library_changed" && Read("kein json")==null && Read("[1]")==null,"Servermeldungen lesen");

CatalogEntry Entry(string json)=>new(JsonDocument.Parse(json).RootElement.Clone());
var song=Entry("""{"name":"Lied","artists":["Wer"],"song_id":"abcdefghijk","duration":200,"album_name":"Platte","cover_url":"https://bild.invalid/c.jpg"}""");
Check(Downtify.VideoIdOf(song)=="abcdefghijk" && Downtify.VideoIdOf(Entry("""{"name":"x","song_id":"4uLU6hMCjMI75M1A2tKUQC"}"""))==null,"Videokennung erkennen");
Check(song.ToTrack() is {InLibrary:false,Album:"Platte",Duration:200,CoverUrl:"https://bild.invalid/c.jpg"} && Entry("""{"name":"x","cover_url":"file:///c:/x"}""").Cover==null,"Katalogtitel als Wiedergabetitel");
var net=new Mock();
using(var live=new Downtify(host,net))
{
    await live.ConnectAsync("","",null,session,default);
    await live.ReportPlayback("me",new("playing",mixed[0],12,0.5),default);
    Check(net.Path.EndsWith("/api/activity/playback") && net.Body.Contains("\"track_id\":\"a\"") && net.Body.Contains("\"device_name\":") && net.Body.Contains("\"state\":\"playing\""),"Live-Aktivität melden");
    await live.ReportPlayback("me",new("stopped",mixed[0],0,0),default);
    Check(net.Body.Contains("\"track\":{}"),"Gestoppt ohne Titel melden");
    var audio=await live.StreamedAudioAsync("abcdefghijk",200.4,default);
    Check(audio.Type=="audio/mp4" && net.Query=="?video_id=abcdefghijk&duration=200","Titel ohne Download streamen");
    await Reject<InvalidDataException>(() => live.StreamedAudioAsync("../etc",0,default), "Ungültige Videokennung abweisen");
    Check(await live.ResolveVideo(Entry("""{"name":"Lied","duration":200}"""),default)=="abcdefghijk","Videokennung nachschlagen");
}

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
    var heard = new List<ServerEvent>();
    using var listening = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var events = client.Events("test-player", value => { heard.Add(value); listening.Cancel(); }, listening.Token);
    await Task.Delay(500, ct);
    using (var push = new HttpClient())
        await push.PostAsync("http://127.0.0.1:45819/test/push", new StringContent("""{"type":"library_changed"}"""), ct);
    try { await events; } catch (OperationCanceledException) { }
    Check(heard.Single().Type == "library_changed", "Echtzeitmeldung über WebSocket");
    var found = (await client.SearchCatalog("Lokal & Test", ct)).Single();
    var streamed = await client.StreamedAudioAsync(await client.ResolveVideo(found, ct), found.Duration, ct);
    Check(streamed.Bytes.Length > 44 && streamed.Type == "audio/wav", "Streaming ohne Download vom Testserver");
    await client.ReportPlayback("test-player", new("playing", list[0], 3, 1), ct);
    Check(true, "Aktivität an Testserver gemeldet");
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
    public string Body = "", Path = "", Query = "", Device = "";
    public string? Cookie, Bearer, Radio;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var path = req.RequestUri!.AbsolutePath;
        Path = path;
        Query = req.RequestUri.Query;
        Body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
        if (path.EndsWith("/auth/token")) Device = Body;
        Cookie = req.Headers.TryGetValues("Cookie", out var cookies) ? cookies.Single() : null;
        Bearer = req.Headers.Authorization?.ToString();
        Radio = req.Headers.TryGetValues("X-Downtify-Radio", out var radio) ? radio.Single() : null;
        if (path == "/music/api/auth/login")
        {
            var signedIn = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"user":{"username":"test","role":"admin"}}""") };
            signedIn.Headers.Add("Set-Cookie", "downtify_session=web-1; HttpOnly; Path=/");
            return signedIn;
        }
        if (Cookie == "downtify_session=web-1")
            return path == "/music/api/forbidden"
                ? new(HttpStatusCode.Forbidden) { Content = new StringContent("""{"detail":"This needs an admin"}""") }
                : new(HttpStatusCode.OK) { Content = new StringContent("{}") };
        bool secure = !path.EndsWith("/server/info") && !path.Contains("/auth/");
        if (path == "/music/api/stream/file")
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("audio/mp4") } } };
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
            "/music/api/activity/playback" => new { ok = true },
            "/music/api/songs/search" => new object[] { new { name = "Lied", song_id = "abcdefghijk", duration = 205 } },
            _ => throw new Exception(path)
        };
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(data)) };
    }
}
