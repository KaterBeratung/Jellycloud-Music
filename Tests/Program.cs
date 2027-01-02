using JellycloudMusic.Core;
using CultureInfo = System.Globalization.CultureInfo;
using System.IO.Pipes;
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
var pictures = (await api.Playlists(default)).ToDictionary(p => p.Name, p => p.Cover);
Check(pictures["Erzeugt"] == null && pictures["Eigen"] == "Eigen.jpg" && pictures["Alt"] == "Alt.jpg" && pictures["Link"] == "Link.jpg",
    "Vom Server zusammengesetzte Bilder zählen nicht als eigene");
var queue = new PlayQueue();
queue.Set(tracks, tracks[0]);
Check(queue.Move(1,false) == tracks[1] && queue.Move(1,false) == null, "Automatisches Ende der Liste");
Check(queue.Move(1,true) == tracks[0] && queue.Move(-1,true) == tracks[1], "Manueller Titelwechsel");
Check(PlayQueue.Filter(tracks,"  NACHT ").Single().Id == "t2", "Suche nach Album");
queue.Set(tracks, tracks[0]);
Check(queue.Peek(1,false) == tracks[1] && queue.Current == tracks[0], "Der nächste Titel lässt sich ansehen, ohne zu wechseln");
queue.Move(1,false);
Check(queue.Peek(1,false) == null && queue.Peek(1,true) == tracks[0] && new PlayQueue().Peek(1,true) == null, "Am Ende folgt nur beim Wiederholen wieder der erste");

// Sprache: Wahl, Mehrzahl, Zahlen und Vollständigkeit.
{
    var (german, american, french) = (CultureInfo.GetCultureInfo("de-AT"), CultureInfo.GetCultureInfo("en-GB"), CultureInfo.GetCultureInfo("fr-FR"));
    Check(!Lang.InEnglish("auto", german) && Lang.InEnglish("auto", american) && Lang.InEnglish("auto", french) && Lang.InEnglish(null, french)
        && !Lang.InEnglish("de", american) && Lang.InEnglish("en", german), "Sprache: automatisch ist Deutsch nur bei deutschem Windows, die Wahl geht vor");
    var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
    Lang.Use("auto", french);
    Check(Lang.Culture.Name == "en-US" && Lang.T("Abbrechen") == "Cancel" && Lang.F("{0} Titel", 1) == "1 song" && Lang.F("{0} Titel", 1234) == "1234 songs"
        && Fade.Label(0) == "Off" && Fade.Label(2.5) == "2.5 s" && Lang.T("Ein Text, den es nicht gibt") == "Ein Text, den es nicht gibt",
        "Sprache: Englisch mit Einzahl, Mehrzahl und Zahlen");
    Check(Lang.F("{0} Titel  ·  {1} {1?Album:Alben}", 1, 2) == "1 song  ·  2 albums" && Lang.F("{0} Titel  ·  {1} {1?Album:Alben}", 3, 1) == "3 songs  ·  1 album",
        "Sprache: bei zwei Zahlen wählt jede ihre Form");
    Check(new Mix("Mix der Woche", [], []) { Kind = MixKind.Weekly } is { Title: "Weekly Mix", Id: "Mix der Woche" }
        && new Mix("Dein Mixtape 2", [], []) is { Title: "Your Mixtape 2" } && ChartLists.For("DE")[0].Name == "Top 100 Germany"
        && MixCovers.OfPlaylist("Top 100 Deutschland", null) is { Label: "Germany" } && MixCovers.OfPlaylist("Top 100 Germany", null) is { Label: "Germany" },
        "Sprache: gespeicherte Namen bleiben, gezeigt wird die Übersetzung");
    Lang.Use("de", american);
    Check(Lang.Culture.Name == "de-DE" && Lang.T("Abbrechen") == "Abbrechen" && MixCovers.OfPlaylist("Top 100 Germany", null) is { Label: "Germany" or "Deutschland" },
        "Sprache: Deutsch auf englischem Windows");
    Check(Lang.F("{0} Titel  ·  {1} {1?Album:Alben}", 3, 1) == "3 Titel  ·  1 Album" && Lang.F("  ·  {0} {0?Album:Alben}", 2) == "  ·  2 Alben"
        && Lang.F("{0} Titel {0?wird:werden} auf den Server geladen", 1) == "1 Titel wird auf den Server geladen"
        && Lang.F("{0:N0} {0?Fan:Fans}", 1L) == "1 Fan" && Lang.F("{0:N0} {0?Fan:Fans}", 1234L) == "1.234 Fans",
        "Sprache: auch Deutsch zählt in der Einzahl richtig");
    (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
    CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = null;

    var missing = Languages.Missing();
    Check(missing.Length == 0, "Sprache: jeder Text hat eine englische Fassung" + (missing.Length == 0 ? "" : "; es fehlen: " + string.Join(" | ", missing)));
    var loose = Languages.Unwrapped();
    Check(loose.Length == 0, "Sprache: kein deutscher Text geht an der Übersetzung vorbei" + (loose.Length == 0 ? "" : ": " + string.Join(" | ", loose)));
    var places = Languages.WrongPlaceholders();
    Check(places.Length == 0, "Sprache: die Platzhalter stimmen überein" + (places.Length == 0 ? "" : ": " + string.Join(" | ", places)));
    var alone = Languages.WithoutSingular();
    Check(alone.Length == 0, "Sprache: jede Anzahl hat eine Einzahl" + (alone.Length == 0 ? "" : "; es fehlt bei: " + string.Join(" | ", alone)));
    var edges = Languages.WrongSpacing();
    Check(edges.Length == 0, "Sprache: Leerzeichen am Rand stimmen überein" + (edges.Length == 0 ? "" : ": " + string.Join(" | ", edges)));
}

// Titel überblenden.
Check(Fade.Clean(2.3) == 2.5 && Fade.Clean(0.2) == 0 && Fade.Clean(-1) == 0 && Fade.Clean(12) == 5 && Fade.Clean(double.NaN) == 0,
    "Die Blende hat halbe Sekunden zwischen aus und fünf");
Check(Fade.Label(0) == "Aus" && Fade.Label(2.5) == "2,5 s" && Fade.Label(3) == "3 s", "Anzeige der Blende");
Check(Fade.Fits(5,10) && !Fade.Fits(5,9.9) && !Fade.Fits(0,200) && !Fade.Fits(2,0), "Zu kurze Titel werden nicht überblendet");
Check(Fade.Gains(0) is (1, 0) && Math.Abs(Fade.Gains(1).Old) < 1e-9 && Fade.Gains(1).New == 1 && Fade.Gains(7).New == 1 && Fade.Gains(-1).Old == 1,
    "Am Anfang der Blende klingt nur der alte Titel, am Ende nur der neue");
Check(Enumerable.Range(0, 11).Select(i => Fade.Gains(i / 10d)).All(g => Math.Abs(g.Old * g.Old + g.New * g.New - 1) < 1e-9)
    && Math.Abs(Fade.Gains(0.5).Old - Fade.Gains(0.5).New) < 1e-9, "Die Leistung beider Titel bleibt über die Blende gleich");

var order = Enumerable.Range(0, 30).Select(i => new Track("s" + i, "T" + i, "X", "Y", 1)).ToArray();
var shuffled = new PlayQueue();
shuffled.Set(order, order[4]);
shuffled.SetShuffle(true);
Check(shuffled.Shuffle && shuffled.Current == order[4] && !shuffled.Items.SequenceEqual(order) && shuffled.Items.Count == 30, "Zufall mischt und behält den laufenden Titel");
shuffled.SetShuffle(false);
Check(shuffled.Items.SequenceEqual(order) && shuffled.Current == order[4], "Zufall aus stellt die Reihenfolge wieder her");

// Smarte Wiedergabe
Track[] Extras(string prefix, int count) => Enumerable.Range(0, count).Select(i => new Track(prefix + i, prefix + "-Titel " + i, "Andere", "Y", 1)).ToArray();
int[] Marks(PlayQueue q) => q.Items.Select((t, i) => (t, i)).Where(x => x.t.Suggested).Select(x => x.i).ToArray();
var clever = new PlayQueue();
clever.Set(order, order[4]);
clever.SetSmart(true);
Check(clever.Smart && clever.Shuffle && clever.Current == order[4] && clever.Wanted == 9, "Smart mischt und braucht je drei folgende Titel einen Vorschlag");
clever.Suggest(Extras("v", 12));
Check(Marks(clever).SequenceEqual([4, 8, 12, 16, 20, 24, 28, 32, 36]) && clever.Items.Count == 39 && clever.Current == order[4] && clever.Wanted == 0, "Nach je drei folgenden Titeln ein Vorschlag, solange keiner ansteht");
var longList = new PlayQueue();
longList.Set(Extras("m", 50), keepOrder: true);
longList.Pick(0);
longList.SetSmart(true);
Check(longList.Wanted == 10, "Höchstens zehn Vorschläge auf einmal");
var shortList = new PlayQueue();
shortList.Set(order.Take(3), order[0]);
shortList.SetSmart(true);
Check(shortList.Wanted == 1, "Auch bei kurzem Rest ein Vorschlag");
shortList.Suggest(Extras("v", 5));
Check(Marks(shortList).SequenceEqual([3]) && shortList.Items.Count == 4, "Bei kurzem Rest steht er dahinter");
shortList.Pick(3);
Check(shortList.Wanted == 0, "Folgt nichts mehr, kommt keiner");
shortList.Set(order.Take(2), order[0]);
shortList.Suggest([]);
Check(shortList.Items.Count == 2 && Marks(shortList).Length == 0, "Ohne Treffer bleibt die Liste");
var offers = clever.Fresh([[new Track("a", " t3 ", "x", "", 1), Extras("p", 2)[0], Extras("p", 2)[1]], [Extras("p", 1)[0], Extras("q", 1)[0], Extras("r", 1)[0]]],
    new HashSet<string> { PlayQueue.SongKey(Extras("r", 1)[0]) });
Check(offers.Select(t => t.Id).SequenceEqual(["p0", "q0", "p1"]), "Vorschläge reihum aus den Quellen, ohne Doppelte und ohne Entfernte");
var count = clever.Items.Count;
Check(clever.Remove(8) && clever.Items.Count == count - 1, "Vorschlag lässt sich entfernen");
clever.Pick(4);
var played = clever.Current!;
clever.SetSmart(false);
Check(!clever.Smart && clever.Shuffle && clever.Current == played && played.Suggested && Marks(clever).SequenceEqual([4]) && clever.Items.Count == 31, "Ausschalten nimmt Vorschläge heraus, der laufende spielt zu Ende");
var prior = clever.Items[3];
clever.SetShuffle(false);
Check(clever.Current == played && clever.Index == Array.IndexOf(order, prior) + 1 && clever.Items.Where(t => !t.Suggested).SequenceEqual(order), "Zufall aus: Der laufende Vorschlag bleibt hinter seinem Vorgänger");
var stopped = new PlayQueue();
stopped.Set(order, order[4]);
stopped.SetSmart(true);
stopped.Suggest(Extras("v", 9));
stopped.SetShuffle(false);
Check(!stopped.Smart && !stopped.Shuffle && stopped.Items.SequenceEqual(order) && stopped.Current == order[4], "Zufall aus beendet auch die smarte Wiedergabe");
stopped.SetSmart(true);
stopped.Suggest(Extras("v", 9));
stopped.Insert(stopped.Items.First(t => t.Suggested), true);
Check(!stopped.Items[stopped.Index + 1].Suggested, "Selbst eingereiht ist kein Vorschlag mehr");
stopped.Set(stopped.Items.ToArray(), keepOrder: true);
Check(Marks(stopped).Length == 0, "Eine neu gesetzte Liste kennt keine Vorschläge");

// Smarte Wiedergabe: möglichst nichts, was schon dran war
Track Song(string title, string artist) => new(artist + "/" + title, title, artist, "", 1);
var sameSong = PlayQueue.SongKey(Song("Lied", "Band"));
Check(PlayQueue.SongKey(Song("LIED (feat. Gast)", "Band, Gast")) == sameSong && PlayQueue.SongKey(Song("Lied - Remastered 2011", "Band feat. Gast")) == sameSong
    && PlayQueue.SongKey(Song("Lied (Live)", "Band")) != sameSong && PlayQueue.SongKey(Song("Lied", "Andere")) != sameSong, "Fassungen und Gäste zählen als derselbe Song, Live nicht");
var past = new PlayedSongs("srv", "u", []).With(Song("Eins", "Band"), Song("Zwei", "Band")).With(Song("Drei", "Band")).With(Song("Eins", "Band"));
Check(past.Songs.SequenceEqual(new[] { "Zwei", "Drei", "Eins" }.Select(t => PlayQueue.SongKey(Song(t, "Band")))), "Merkliste: Älteste zuerst, ein neuer Start rückt ans Ende");
Check(ReferenceEquals(past, past.With(new Track("radio:live", "Sender", "Jemand", "Radio", 0))) && ReferenceEquals(past, past.With()), "Radio kommt nicht auf die Merkliste");
var brim = new PlayedSongs("srv", "u", []);
brim = brim.With(Enumerable.Range(0, PlayedSongs.Limit + 5).Select(i => Song("T" + i, "Band")).ToArray());
Check(brim.Songs.Length == PlayedSongs.Limit && brim.Songs[0] == PlayQueue.SongKey(Song("T5", "Band")), "Merkliste behält die letzten 2000");
var pool = new[] { Song("Eins", "Band"), Song("Neu A", "Band"), Song("Zwei", "Band"), Song("Neu B", "Band"), Song("Drei", "Band") };
Check(past.Order(pool).Select(t => t.Title).SequenceEqual(["Neu A", "Neu B", "Zwei", "Drei", "Eins"]), "Vorschläge: erst nie Gehörtes, dann das am längsten nicht Gehörte");
var kin = new PlayQueue();
kin.Set([Song("Lied", "Band"), Song("B", "X"), Song("C", "X"), Song("D", "X")], keepOrder: true);
kin.Pick(0);
kin.SetSmart(true);
var offered = kin.Fresh([[Song("Lied (feat. Gast)", "Band, Gast"), Song("Anderes", "Band"), Song("Weiteres", "Band")]], new HashSet<string>());
Check(offered.Select(t => t.Title).SequenceEqual(["Anderes", "Weiteres"]), "Eine andere Fassung eines Titels der Warteschlange wird nicht vorgeschlagen");
Check(kin.Suggest(offered).Select(t => t.Title).SequenceEqual(["Anderes"]), "Gemerkt wird nur, was wirklich eingestreut wurde");
var playedFile = Path.Combine(Path.GetTempPath(), "jc-played-" + Guid.NewGuid().ToString("N") + ".json");
try
{
    PlayedStore.Save(playedFile, past);
    Check(PlayedStore.Load(playedFile, "srv", "u").Songs.SequenceEqual(past.Songs) && PlayedStore.Load(playedFile, "srv", "anderer").Songs.Length == 0,
        "Merkliste übersteht den Neustart, aber nur für dasselbe Konto");
    File.WriteAllText(playedFile, "kaputt");
    Check(PlayedStore.Load(playedFile, "srv", "u").Songs.Length == 0, "Unlesbare Merkliste: leer weitermachen");
    PlayedStore.Clear(playedFile);
    Check(!File.Exists(playedFile), "Abmelden entfernt die Merkliste");
}
finally { File.Delete(playedFile); }

// Endlos weiterspielen: ähnliche Titel hinter der eigenen Liste
CheckAutoplay();
void CheckAutoplay()
{
    Track[] Named(string prefix, int n) => Enumerable.Range(0, n).Select(i => new Track(prefix + i, prefix + " " + i, prefix, "", 1)).ToArray();
    string Ids(IEnumerable<Track> list) => string.Join(" ", list.Select(t => t.Id));
    var endless = new PlayQueue();
    endless.Set(Named("o", 3), keepOrder: true);
    endless.Pick(0);
    endless.AppendAutoplay(Named("a", 3));
    Check(Ids(endless.UpcomingOwn) == "o1 o2" && Ids(endless.UpcomingAuto) == "a0 a1 a2" && endless.UpcomingAuto.All(t => t.Auto),
        "Ähnliche Titel stehen markiert hinter den eigenen");
    endless.Insert(Named("z", 1)[0], false);
    endless.Insert(Named("n", 1)[0], true);
    Check(Ids(endless.Items) == "o0 n0 o1 o2 z0 a0 a1 a2", "„Zuletzt spielen“ kommt vor den ähnlichen Titeln, „Als Nächstes“ direkt nach dem laufenden");
    Check(endless.Remove(1) && endless.Remove(3) && Ids(endless.Items) == "o0 o1 o2 a0 a1 a2", "Entfernen lässt die Teile, wie sie sind");

    endless.SetShuffle(true);
    var tailKept = Ids(endless.UpcomingAuto) == "a0 a1 a2" && endless.UpcomingOwn.Length == 2;
    endless.SetShuffle(false);
    Check(tailKept && Ids(endless.Items) == "o0 o1 o2 a0 a1 a2", "Mischen und Zurück lassen die ähnlichen Titel hinten");
    endless.Pick(4);
    endless.SetShuffle(true);
    var afterMix = Ids(endless.Items.Take(1)) == "a1" && Ids(endless.UpcomingAuto) == "a2" && endless.UpcomingOwn.Length == 3;
    endless.SetShuffle(false);
    Check(afterMix && Ids(endless.Items) == "o0 o1 o2 a1 a2" && endless.Current!.Id == "a1", "Läuft ein ähnlicher Titel, fallen die gespielten beim Mischen weg und er bleibt");

    var blend = new PlayQueue();
    blend.Set(Named("o", 5), keepOrder: true);
    blend.Pick(0);
    blend.AppendAutoplay(Named("a", 3));
    blend.SetSmart(true);
    var ownWanted = blend.Wanted;
    blend.Suggest(Named("v", 5));
    Check(ownWanted == 1 && blend.UpcomingOwn.Count(t => t.Suggested) == 1 && blend.UpcomingAuto.Length == 3 && !blend.UpcomingAuto.Any(t => t.Suggested),
        "Smarte Vorschläge stehen nur im eigenen Teil");

    var drop = new PlayQueue();
    drop.Set(Named("o", 2), keepOrder: true);
    drop.Pick(0);
    drop.AppendAutoplay(Named("a", 3));
    drop.Pick(2);
    var gone = drop.DropAutoplay();
    Check(Ids(gone) == "a1 a2" && Ids(drop.Items) == "o0 o1 a0" && drop.Current!.Id == "a0", "Beim Wiederholen verschwinden sie, der laufende bleibt, die noch offenen kommen zurück");
    drop.Set(drop.Items.ToArray(), keepOrder: true);
    Check(!drop.Items.Any(t => t.Auto), "Eine neu gesetzte Liste hat keine ähnlichen Titel");

    var sorted = new PlayQueue();
    sorted.Set(Named("o", 4), keepOrder: true);
    sorted.Pick(0);
    sorted.AppendAutoplay(Named("a", 3));
    Check(sorted.Reorder(3, 1) && Ids(sorted.Items) == "o0 o3 o1 o2 a0 a1 a2", "Ziehen sortiert die eigenen Titel");
    Check(sorted.Reorder(1, 6) && Ids(sorted.Items) == "o0 o1 o2 o3 a0 a1 a2", "Ein eigener Titel rutscht nicht unter die ähnlichen");
    Check(sorted.Reorder(6, 0) && Ids(sorted.Items) == "o0 o1 o2 o3 a2 a0 a1" && !sorted.Reorder(0, 2), "Ein ähnlicher Titel rückt nicht über die eigenen, der laufende bleibt");

    var seeded = sorted.Seeds(_ => true);
    Check(seeded.Length == 4 && seeded[0].Id == "o0" && seeded.Skip(1).All(t => t.Id.StartsWith('o') && t.Id != "o0"), "Ausgangspunkte: der laufende und bis zu drei eigene");

    var short1 = new PlayQueue();
    short1.Set(Named("o", 1), keepOrder: true);
    short1.Pick(0);
    var heardOnce = new PlayedSongs("s", "u", []).With(Named("x", 2)[0]);
    var mixed = short1.Autoplay([Named("x", 12), Named("y", 12)], new HashSet<string> { PlayQueue.SongKey(Named("y", 1)[0]) }, heardOnce, Named("lib", 30));
    Check(mixed.Length == PlayQueue.AutoplayBatch && mixed[0].Id == "x1" && mixed[1].Id == "y1" && !mixed.Any(t => t.Id is "x0" or "y0" || t.Id.StartsWith("lib")),
        "Nachfüllen: reihum, 15 Stück, Gehörtes hinten, Entferntes gar nicht");
    var fallback = short1.Autoplay([[]], new HashSet<string>(), heardOnce, Named("lib", 30));
    Check(fallback.Length == 15 && fallback.All(t => t.Id.StartsWith("lib")), "Findet sich nichts Ähnliches und kommt sonst nichts, hilft die Mediathek");
    short1.Insert(Named("o", 2)[1], false);
    Check(short1.Autoplay([[]], new HashSet<string>(), heardOnce, Named("lib", 30)).Length == 0, "Folgt noch etwas, kommt nichts Zufälliges");

    var streamed = new Track("stream-1", "Netz", "A", "", 1) { Stream = new CatalogEntry(JsonDocument.Parse("{}").RootElement) };
    var trail = new PlayHistory("srv", "u");
    var library = Named("h", 150);
    foreach (var t in library) trail.Add(t);
    Check(!trail.Add(library[^1]) && trail.Tracks(new Dictionary<string, Track>()).Length == PlayHistory.Limit, "Verlauf: höchstens 100, nie derselbe zweimal hintereinander");
    trail.Add(streamed);
    trail.Add(new Track(@"C:\x.mp3", "Datei", "", "", 1, LocalPath: @"C:\x.mp3"));
    var historyFile = Path.Combine(Path.GetTempPath(), "jc-history-" + Guid.NewGuid().ToString("N") + ".json");
    try
    {
        HistoryStore.Save(historyFile, trail);
        var back = HistoryStore.Load(historyFile, "srv", "u");
        var known = library.ToDictionary(t => t.Id);
        Check(back.Tracks(known).Length == 98 && back.Tracks(known)[^1].Id == "h149" && !back.Tracks(known).Any(t => t.Id == "stream-1"),
            "Über den Neustart bleiben nur Titel der Mediathek");
        Check(HistoryStore.Load(historyFile, "srv", "anderer").Tracks(known).Length == 0, "Der Verlauf gehört zum Konto");
        back.Clear("h149");
        Check(back.Tracks(known).Select(t => t.Id).SequenceEqual(["h149"]), "„Entfernen“ leert den Verlauf, der laufende Titel bleibt stehen");
        back.Clear(null);
        Check(back.Tracks(known).Length == 0, "Ohne laufenden Titel ist der Verlauf ganz leer");
        HistoryStore.Clear(historyFile);
        Check(!File.Exists(historyFile), "Abmelden entfernt den Verlauf");
    }
    finally { File.Delete(historyFile); }
}

Check(api.SignedIn && api.Admin, "Mit Passwort zusätzlich Web-Sitzung für die Verwaltung");
await api.Post("api/users", new { username = "neu" }, default);
Check(handler.Cookie == "downtify_session=web-1" && handler.Bearer == null && handler.Body.Contains("\"username\":\"neu\""), "Verwaltung nur mit Sitzung, ohne Geräteschlüssel");
Check(handler.Radio == null, "Radio-Kopf nur beim Radio");
await api.Post("api/v1/radio/wake", null, default);
Check(handler.Radio == "1", "Radio-Änderung mit eigenem Kopf");
var refused = await api.Get("api/forbidden", default).ContinueWith(t => t.Exception?.InnerException as ApiException);
Check(refused is { Status: HttpStatusCode.Forbidden, Message: "Das darf nur ein Administrator." }, "Fehlende Rechte verständlich melden");

var (trashInfo, trashed) = await api.Trash(default);
Check(trashed.Length == 250 && trashed[^1].Str("id") == "x249" && trashInfo.Int("total") == 250 && handler.Cookie != null, "Papierkorb mit allen Einträgen über mehrere Seiten");
await api.RestoreTrash(trashed.Select(i => i.Str("id")).ToArray(), default);
Check(handler.Restored.SequenceEqual([200, 50]), "Alle wiederherstellen in Paketen zu 200");
var players = await api.Players("me", default);
Check(players is [{ Id: "dev2:other", Name: "Max iPhone", Track: { Id: "t2", Title: "B" }, Paused: true, Position: 12.5, Volume: 0.4, Queue: [{ Id: "t1" }, { Id: "t2" }], Index: 1 }]
    && handler.Cookie == null && handler.Bearer == "Bearer test-key", "Andere Geräte mit dem Geräteschlüssel lesen, ohne die eigene Wiedergabe");

var signedIn = JsonDocument.Parse(handler.Device).RootElement;
Check(signedIn.Str("device_name") == Device.DefaultName(Environment.MachineName) && signedIn.Str("device_name").StartsWith("Windows · ") && signedIn.Str("platform") == "windows", "Anmeldung nennt den Rechner");
JsonElement Command() => JsonDocument.Parse(handler.Body).RootElement;
await api.Command("dev2:other", "seek", default, position: 30.4);
Check(Command() is var seeked && seeked.Str("action") == "seek" && seeked.Num("position") == 30 && !seeked.Has("level") && handler.Cookie == null && handler.Path.EndsWith("/api/playback/command"), "Spulen auf einem anderen Gerät, ohne Passwort");
await api.Command("dev2:other", "volume", default, level: 1.7);
Check(Command().Num("level") == 1 && !Command().Has("position"), "Lautstärke zwischen 0 und 1");
await api.Load("dev2:other", [new("t1", "A"), new("", "Unbekannt"), new("t2", "B")], 2, 42.6, default);
Check(Command() is var loaded && loaded.Str("action") == "load" && loaded.Num("position") == 43 && loaded.Obj("queue").Int("index") == 1
    && loaded.Obj("queue").Items("items").Select(i => i.Str("track_id")).SequenceEqual(["t1", "t2"]), "Eigenen Titel samt Warteschlange dort abspielen");
await api.Transfer("dev2:other", default);
Check(handler.Path.EndsWith("/api/playback/transfer") && Command().Str("id") == "dev2:other" && Command().Str("device_name") == api.DeviceName, "Übernahme melden");
handler.Gone = true;
var lost = await api.Command("dev9:x", "pause", default).ContinueWith(t => t.Exception?.InnerException as ApiException);
Check(lost is { Status: HttpStatusCode.NotFound }, "Verschwundenes Gerät erkennen");
handler.Gone = false;

Check(await api.OwnSession("me", default) == ":x" && handler.Query == "?player=me" && handler.Cookie == null, "Kennung der eigenen Sitzung beim Server lesen");
await api.HandOver(":x", "dev2:idle", default);
await api.EndSync(default);
Check(handler.Synced is [("POST", "/music/api/playback/sync", var group), ("POST", "/music/api/playback/sync/output", var output), ("DELETE", "/music/api/playback/sync", "")]
    && JsonDocument.Parse(group).RootElement is var grouped && grouped.Str("leader") == ":x" && grouped.GetProperty("members")[0].GetString() == "dev2:idle"
    && JsonDocument.Parse(output).RootElement.GetProperty("ids")[0].GetString() == "dev2:idle" && handler.Cookie == null && handler.Bearer == "Bearer test-key",
    "Wiedergabe an ein untätiges Gerät übergeben und die Gruppe wieder auflösen");

Check(await api.SyncDeviceName(null, default) == api.DeviceName && handler.Cookie == "downtify_session=web-1" && handler.Path.EndsWith("/api/auth/devices/dev1")
    && Command().Str("name") == api.DeviceName, "Alten Namen „Jellycloud Music“ mit Web-Sitzung ersetzen");
handler.OwnName = "Wohnzimmer";
Check(await api.SyncDeviceName(null, default) == "Wohnzimmer" && handler.Path.EndsWith("/api/auth/status"), "Anderswo vergebenen Namen behalten");
Check(await api.SyncDeviceName("Schreibtisch", default) == "Schreibtisch" && Command().Str("name") == "Schreibtisch", "Selbst gewählten Namen übertragen");
Check((await api.DevicePlatforms(default)).GetValueOrDefault("dev2") == "ios", "Plattformen mit Web-Sitzung");
using (var paired = new Downtify(host, new Mock()) { DeviceName = "Windows · Test" })
{
    await paired.ConnectAsync("", "", "1234-5678", null, default);
    Check(await paired.SyncDeviceName("Schreibtisch", default) == "Jellycloud Music" && (await paired.DevicePlatforms(default)).Count == 0, "Ohne Passwort bleibt der alte Name bis zur nächsten Anmeldung");
}

Check(Device.CleanName("  Büro \t PC  ") == "Büro PC" && Device.CleanName(new string('a', 50)).Length == 40 && Device.CleanName(new string('a', 39) + "🎵").Length == 39
    && Device.DefaultName("KI-WIN") == "Windows · KI-WIN", "Gerätenamen höchstens 40 Zeichen");
Check(Device.KindOf("d1:a", "Windows · KI-WIN") == DeviceKind.Computer && Device.KindOf("d1:a", "Büro", "windows") == DeviceKind.Computer
    && Device.KindOf("d2:a", "Max iPhone", "ios") == DeviceKind.Phone && Device.KindOf("d3:a", "iPad von Max", "ios") == DeviceKind.Tablet
    && Device.KindOf(":tab", "Firefox on Windows") == DeviceKind.Browser && Device.KindOf("d4:a", "Jellycloud Music") == DeviceKind.Other, "Art des Geräts erkennen");
Check(Device.ShownName("iPhone · Jellycloud") == "iPhone" && Device.ShownName("Windows · KI-WIN") == "KI-WIN" && Device.ShownName("Max iPhone") == "Max iPhone"
    && Device.ShownName("Jellycloud Music") == "Jellycloud Music" && Device.ShownName("Firefox on Windows") == "Firefox on Windows"
    && Device.ShownName("Windows · ") == "Windows · " && Device.ShownName(" · Jellycloud") == " · Jellycloud", "Gerätenamen ohne Zusätze anzeigen");
var long_ = Enumerable.Range(0, 900).ToArray();
var (window, at) = Device.QueueWindow(long_, 700);
Check(window.Length == 500 && window[at] == 700 && Device.QueueWindow(long_, 3) is ({ Length: 500 }, 3) && Device.QueueWindow(long_, 899) is (var tail, var end) && tail[end] == 899, "Lange Warteschlange rund um den laufenden Titel kürzen");

// Gestreamte Titel wandern mit allem, was zum Abspielen nötig ist, zwischen den Geräten.
var mixSong = new Track("stream-abcdefghijk", "Lied", "Wer, Gast", "Platte", 200.4) { CoverUrl = "https://bild.invalid/c.jpg" };
var item = RemoteSong.Of(mixSong).Item();
Check(item["track_id"] is "stream-abcdefghijk" && item["title"] is "Lied" && item["artist"] is "Wer, Gast" && item["album"] is "Platte" && item["duration"] is 200.0
    && item["cover"] is "https://bild.invalid/c.jpg" && !RemoteSong.Of(mixSong with { CoverUrl = "file:///c:/x.jpg" }).Item().ContainsKey("cover"), "Gestreamten Titel samt Cover-Adresse melden");
var got = RemoteSong.From(JsonDocument.Parse("""{"track_id":"stream-abcdefghijk","title":"Lied","artist":"Wer, Gast","album":"Platte","duration":200,"cover":"https://bild.invalid/c.jpg"}""").RootElement);
Check(got.Entry()?.ToTrack() is { Id: "stream-abcdefghijk", Title: "Lied", Artist: "Wer, Gast", Album: "Platte", Duration: 200, CoverUrl: "https://bild.invalid/c.jpg", InLibrary: false } video
    && Downtify.VideoIdOf(video.Stream!) == "abcdefghijk", "Gestreamten Titel mit Videokennung empfangen");
var named = new RemoteSong("stream-Lied|Wer, Gast", "Lied", "Wer, Gast").Entry();
Check(named != null && Downtify.VideoIdOf(named) == null && named.ToTrack().Id == "stream-Lied|Wer, Gast"
    && new RemoteSong("t1", "A").Entry() == null && new RemoteSong("stream-x", "").Entry() == null
    && RemoteSong.From(JsonDocument.Parse("""{"cover":"http://unsicher.invalid/c.jpg"}""").RootElement).Cover == null, "Ohne Videokennung über den Katalog suchen, fremde Kennungen nicht");
Check(new RemoteSong("radio:x", "Welle", "Sender", Cover: "https://bild.invalid/c.jpg").Display() is { Title: "Welle", Artist: "Sender", CoverUrl: "https://bild.invalid/c.jpg" }
    && new RemoteSong("x", "").Display() is { Title: "Unbekannter Titel", CoverUrl: null }, "Auch Titel, die sich hier nicht abspielen lassen, haben Titel und Cover für den großen Player");

RemoteSong[] reported = [new("t1", "A"), new("weg", "B"), new("stream-abcdefghijk", "C")];
string? Known(RemoteSong s) => s.Id == "weg" ? null : s.Id;
Check(Device.Received(reported, 2, Known) is (["t1", "stream-abcdefghijk"], "stream-abcdefghijk", true)
    && Device.Received(reported, 1, Known) is (_, "stream-abcdefghijk", false)
    && Device.Received([reported[1]], 0, Known) is ([], null, false), "Unbekanntes überspringen, Stelle nur beim gemeinten Titel");

PlayerSession Playing(string id, bool paused, string track = "t1", double at = 10) =>
    new(id, id, new(track, "A", Duration: 100), at, paused, 0.5, [new("t0", "0"), new(track, "A")], 1);
Check(Device.Mirrored([Playing("a", true), Playing("b", false)], null, false)?.Id == "b" && Device.Mirrored([Playing("a", true)], null, false) == null
    && Device.Mirrored([Playing("a", true)], "a", false)?.Id == "a" && Device.Mirrored([Playing("a", true), Playing("b", false)], "a", false)?.Id == "b"
    && Device.Mirrored([Playing("a", true), Playing("b", false)], "a", true)?.Id == "a", "Gespiegeltes Gerät wählen");
Check(Device.QueueOf(Playing("a", false)) is ([{ Id: "t0" }, { Id: "t1", Duration: 100 }], 1)
    && Device.QueueOf(Playing("a", false) with { Index = 0 }) is (_, 1)
    && Device.QueueOf(Playing("a", false) with { Track = new("stream-neu", "Neu") }) is ([{ Id: "stream-neu" }], 0), "Veraltete Warteschlange nicht übernehmen");

Check(Track.Clock(0) == "0:00" && Track.Clock(3599) == "59:59" && Track.Clock(3600) == "1:00:00"
    && Track.Clock(440_600) == "122:23:20" && Track.Clock(-5) == "0:00", "Zeitangaben, auch über einen Tag hinaus");
var tick = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
var clock = new RemoteClock(Playing("a", false), tick);
Check(clock.Position(tick.AddSeconds(5)) == 15 && clock.Position(tick.AddSeconds(500)) == 100, "Position läuft zwischen zwei Meldungen weiter");
Check(clock.Toggle(tick.AddSeconds(5)) == "pause" && clock.Position(tick.AddSeconds(8)) == 15, "Angehalten bleibt die Stelle stehen");
clock.Update(Playing("a", false), tick.AddSeconds(6));
var held = clock.Paused;
clock.Update(Playing("a", false, "t2", 3), tick.AddSeconds(7));
Check(held && clock.Session.Track.Id == "t2" && clock.Position(tick.AddSeconds(7)) == 3, "Alte Meldung kurz nach der Bedienung nicht zurückspringen, neuer Titel sofort");
clock.Expect(Playing("a", false, "t9", 42), tick.AddSeconds(20));
clock.Update(Playing("a", true, "t2", 3), tick.AddSeconds(23));
Check(clock.Expecting(tick.AddSeconds(23)) && clock.Session.Track.Id == "t9" && !clock.Paused && clock.Position(tick.AddSeconds(23)) == 45, "Nach dem Wechsel zählt das Gesendete, bis das Gerät es meldet");
clock.Update(Playing("a", false, "t9", 44), tick.AddSeconds(25));
var arrived = !clock.Expecting(tick.AddSeconds(25));
clock.Update(Playing("a", false, "t3", 0), tick.AddSeconds(26));
Check(arrived && clock.Session.Track.Id == "t3", "Danach gilt wieder die Meldung des Geräts");

// Ein Gerät, das die neue Lautstärke erst viel später meldet, zieht den Regler nicht zurück.
PlayerSession Loud(double level) => Playing("a", false) with { Volume = level };
var knob = new RemoteClock(Loud(.6), tick);
var sliderAt = new List<double?>();
void Hear(double level, int second) { knob.Update(Loud(level), tick.AddSeconds(second)); sliderAt.Add(knob.Volume); }
foreach (var step in new[] { .65, .75 }) knob.SetVolume(step, tick);
knob.VolumeSent(.75);
knob.SetVolume(.9, tick.AddSeconds(1));
knob.VolumeSent(.9);
Hear(.6, 3);
Hear(.6, 8);
Hear(.75, 9);
Hear(.9, 11);
Hear(.6, 12);
Check(sliderAt.All(v => v == .9), "Verspätet gemeldete Lautstärke: alter Stand und Zwischenschritt ziehen den Regler nicht zurück");
Hear(.3, 13);
Check(knob.Volume == .3, "Am Gerät selbst verstellt gilt sofort");
knob.SetVolume(.8, tick.AddSeconds(30));
knob.VolumeSent(.8);
Hear(.81, 31);
var rounded = knob.Volume == .81;
knob.SetVolume(.5, tick.AddSeconds(60));
knob.VolumeSent(.5);
Hear(.81, 74);
var still = knob.Volume == .5;
Hear(.81, 76);
Check(rounded && still && knob.Volume == .81, "Gerundet gemeldet wird übernommen, nie ausgeführt nach 15 Sekunden auch");

// Nur ein aktives Gerät bekommt, was man hier wählt: eines, das spielt oder beim Zeigen schon gespielt hat.
var asleep = new RemoteClock(Playing("a", true), tick);
var passive = !asleep.Active;
asleep.Update(Playing("a", true, "t2"), tick.AddSeconds(5));
passive &= !asleep.Active;
asleep.Update(Playing("a", false, "t2"), tick.AddSeconds(10));
asleep.Update(Playing("a", true, "t2"), tick.AddSeconds(20));
Check(passive && asleep.Active && asleep.Paused, "Schon pausiert gezeigt bleibt inaktiv, während des Spiegelns pausiert bleibt aktiv");
var woken = new RemoteClock(Playing("a", true), tick);
var chosen = new RemoteClock(Playing("a", true), tick);
chosen.Expect(Playing("a", false, "t9"), tick, TimeSpan.FromSeconds(15));
Check(woken.Toggle(tick) == "play" && woken.Active && chosen.Active && chosen.Expecting(tick.AddSeconds(14)), "Von hier gestartet oder dorthin gewechselt ist aktiv");
Check(Device.Mirrored([Playing("a", true)], null, false, idle: true)?.Id == "a" && Device.Mirrored([Playing("a", true), Playing("b", false)], null, false, idle: true)?.Id == "b"
    && Device.Mirrored([], null, false, idle: true) == null, "Ohne eigenen Titel auch ein pausiertes Gerät zeigen");
// ---------- Equalizer ----------
var choices = Equalizer.Choices(null);
Check(Equalizer.Bands.Length == 10 && choices.Length == 22 && !choices.Contains("custom") && Equalizer.Choices(new double[10])[1] == "custom"
    && Equalizer.Choices(new double[10]).All(id => Equalizer.Gains(id, null).Length == 10 && Equalizer.Gains(id, null).All(g => g == Equalizer.Snap(g)))
    && Equalizer.Gains("rnb", null) is [3, 7, 5.5, 1.5, -2, -1.5, 2, 2.5, 3, 3.5], "Equalizer: 22 Voreinstellungen, „Eigene“ erst mit eigenen Werten");
Check(Equalizer.Snap(3.24) == 3 && Equalizer.Snap(3.25) == 3.5 && Equalizer.Snap(-20) == -12 && Equalizer.Snap(double.NaN) == 0
    && Equalizer.Clean([1, 2]) == null && Equalizer.Clean(null) == null, "Equalizer: Werte in halben Schritten zwischen -12 und 12");
var sound = new Settings { EqualizerPreset = "rock" };
Check(!sound.DragEqualizer(0, 5) && sound.EqualizerPreset == "rock" && sound.DragEqualizer(9, -1) && sound.EqualizerPreset == "custom"
    && sound.EqualizerOwn is [5, 4, 3, 1.5, -0.5, -1, 0.5, 2.5, 3.5, -1] && Equalizer.Gains("rock", null)[9] == 4.5, "Equalizer: Ziehen macht aus der Kurve „Eigene“");
sound.EqualizerPreset = "jazz";
Check(sound.EqualizerGains()[0] == 4 && sound.EqualizerOwn![0] == 5, "Equalizer: die eigenen Werte bleiben beim Wechsel der Voreinstellung");
var soundFile = Path.Combine(Path.GetTempPath(), "jellycloud-eq-" + Guid.NewGuid().ToString("N") + ".json");
try
{
    sound.EqualizerPreset = "custom";
    var reloaded = sound.Save(soundFile) ? Settings.Load(soundFile) : new();
    Check(reloaded.EqualizerPreset == "custom" && reloaded.EqualizerGains().SequenceEqual(sound.EqualizerGains()), "Equalizer: Wahl und eigene Werte überstehen den Neustart");
    new Settings { EqualizerPreset = "custom" }.Save(soundFile);
    var nothingOwn = Settings.Load(soundFile).EqualizerPreset;
    new Settings { EqualizerPreset = "gibtsnicht", EqualizerOwn = [99, 0.2, 0, 0, 0, 0, 0, 0, 0, -99] }.Save(soundFile);
    var odd = Settings.Load(soundFile);
    Check(nothingOwn == "off" && odd.EqualizerPreset == "off" && odd.EqualizerOwn is [12, 0, 0, 0, 0, 0, 0, 0, 0, -12], "Equalizer: Unbrauchbares in der Datei zählt nicht");
}
finally { File.Delete(soundFile); }

// Der Filter selbst, mit Testtönen durch den Audioeffekt gemessen.
static float[] Tone(double hertz, double amplitude, int rate, double seconds) =>
    Enumerable.Range(0, (int)(rate * seconds)).Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * hertz * i / rate))).ToArray();
static float[] Filtered(double[] gains, float[] input, int rate)
{
    var effect = Dsp.Create((uint)rate, 1);
    Dsp.Set(effect, gains, 1);
    var output = (float[])input.Clone();
    Dsp.Process(effect, output, (uint)output.Length);
    Dsp.Destroy(effect);
    return output;
}
// Pegel gegenüber dem Eingang in dB, aus der zweiten Hälfte, wenn die Filter eingeschwungen sind.
static double Gained(double[] gains, double hertz, int rate = 48000)
{
    var input = Tone(hertz, 0.05, rate, 1.5);
    static double Level(float[] samples) => Math.Sqrt(samples.Skip(samples.Length / 2).Sum(s => (double)s * s));
    return 20 * Math.Log10(Level(Filtered(gains, input, rate)) / Level(input));
}
static double[] Only(int band, double decibels) => Enumerable.Range(0, 10).Select(i => i == band ? decibels : 0).ToArray();
foreach (var rate in new[] { 48000, 44100 })
{
    var off = Enumerable.Range(0, 10).Select(i => (Up: Gained(Only(i, 6), Equalizer.Bands[i], rate) - 6, Down: Gained(Only(i, -12), Equalizer.Bands[i], rate) + 12))
        .SelectMany(m => new[] { Math.Abs(m.Up), Math.Abs(m.Down) }).Max();
    Check(off < 0.05, $"Equalizer: +6 und -12 dB am Regler sind es auch auf der Frequenz ({rate} Hz, größte Abweichung {off:0.000} dB)");
}
// Güte 1,41: eine Oktave daneben bleiben von +12 dB nur wenige, weit weg praktisch nichts.
double near_ = Gained(Only(5, 12), 2000), far = Gained(Only(5, 12), 62.5), beside = Gained(Only(5, 12), 500);
Check(near_ is > 2 and < 6 && beside is > 2 and < 6 && Math.Abs(far) < 0.1, $"Equalizer: Breite der Bänder ({beside:0.00} / {near_:0.00} / {far:0.00} dB)");
var noise = new Random(7);
var random = Enumerable.Range(0, 48000).Select(_ => (float)(noise.NextDouble() * 2 - 1)).ToArray();
Check(Filtered(new double[10], random, 48000).SequenceEqual(random), "Equalizer: alles 0 lässt den Ton bitgenau, auch bei voller Aussteuerung");
var loud = Filtered(Only(5, 12), Tone(1000, 0.9, 48000, 1), 48000);
Check(loud.Max(Math.Abs) <= 0.9801f && loud.Skip(24000).Max(Math.Abs) > 0.97f, "Equalizer: der Begrenzer hält die Spitzen bei 0,98");
{
    // Nach einer lauten Stelle kommt die Lautstärke gleichmäßig zurück, um 1,0 je halbe Sekunde.
    var effect = Dsp.Create(48000, 1);
    Dsp.Set(effect, Only(0, 0.5), 1);
    float[] burst = [2f], quiet = new float[48000 * 3];
    Array.Fill(quiet, 0.5f);
    Dsp.Process(effect, burst, 1);
    Dsp.Set(effect, new double[10], 1);
    Dsp.Process(effect, quiet, (uint)quiet.Length);
    Dsp.Destroy(effect);
    // Eine Spitze von 2,0 (durch das Band kaum verändert) drückt auf knapp 0,49; nach 0,1 s sind 0,2 davon zurück.
    double atOnce = quiet[0] / 0.5, tenth = quiet[4800] / 0.5, quarter = quiet[12000] / 0.5, halfSecond = quiet[24000] / 0.5;
    Check(atOnce is > 0.45 and < 0.5 && Math.Abs(tenth - atOnce - 0.2) < 0.001 && Math.Abs(quarter - atOnce - 0.5) < 0.001 && halfSecond == 1,
        $"Equalizer: der Begrenzer geht sofort leiser und steigt gleichmäßig zurück ({atOnce:0.000} / {tenth:0.000} / {quarter:0.000} / {halfSecond:0.000})");
}
{
    // Beim Ziehen folgen die Bänder höchstens mit 60 dB je Sekunde.
    var effect = Dsp.Create(48000, 2);
    Dsp.Set(effect, Only(3, 12), 0);
    var block = new float[4800 * 2];
    Dsp.Process(effect, block, 4800);
    var tenth = Dsp.Band(effect, 3);
    Dsp.Process(effect, block, 4800);
    var fifth = Dsp.Band(effect, 3);
    Dsp.Process(effect, block, 4800);
    Check(Math.Abs(tenth - 6) < 0.05 && Math.Abs(fifth - 12) < 0.05 && Dsp.Band(effect, 3) == 12, $"Equalizer: Änderungen gleiten mit 60 dB je Sekunde ({tenth:0.00} dB nach 0,1 s)");
    Dsp.Destroy(effect);
}
// Bei niedriger Abtastrate fallen Bänder nahe ihrer Hälfte weg.
var narrow = Tone(7000, 0.05, 22050, 0.5);
Check(Filtered(Only(9, 12), narrow, 22050).SequenceEqual(narrow), "Equalizer: Bänder über 0,45 mal der Abtastrate bleiben aus");
// Vor und Zurück auf einem anderen Gerät: Der erwartete Titel steht sofort da.
PlayerSession On(string track, double at = 10, bool paused = false, string name = "iPhone", int index = -1, params string[] queue)
{
    RemoteSong[] songs = (queue.Length > 0 ? queue : ["a", "b", "c", "d"]).Select(id => new RemoteSong(id, id.ToUpperInvariant(), Duration: 100)).ToArray();
    return new("geraet", name, new(track, track.ToUpperInvariant(), Duration: 100), at, paused, null, songs, index < 0 ? Array.FindIndex(songs, s => s.Id == track) : index);
}
// Wie die Meldung „playback_state“: ohne Warteschlange.
PlayerSession Pushed(string track, double at = 0, bool paused = false) => On(track, at, paused) with { Queue = [], Index = -1 };
{
    var jump = new RemoteClock(On("b"), tick);
    jump.Skip(1, tick);
    Check(jump.Session is { Track.Id: "c", Index: 2 } && jump.Position(tick.AddSeconds(1)) == 0 && !jump.Paused, "Weiter zeigt sofort den nächsten Titel");
    jump.Update(Pushed("b", 11), tick.AddSeconds(2));
    var stale = jump.Session.Track.Id == "c" && jump.Position(tick.AddSeconds(2)) == 0;
    jump.Update(Pushed("c", 0, paused: true), tick.AddSeconds(3));
    var loads = jump.Paused && jump.Position(tick.AddSeconds(5)) == 0 && jump.Changing(tick.AddSeconds(5));
    jump.Update(Pushed("c", 1), tick.AddSeconds(5));
    Check(stale && loads && !jump.Paused && jump.Position(tick.AddSeconds(6)) == 2, "Der übersprungene Titel zählt nicht, der neue samt „lädt noch“ sofort");

    var twice = new RemoteClock(On("a"), tick);
    twice.Skip(1, tick);
    twice.Skip(1, tick.AddSeconds(1));
    twice.Update(Pushed("b"), tick.AddSeconds(3));
    var counted = twice.Session.Track.Id == "c";
    twice.Update(Pushed("a", 12), tick.AddSeconds(8));
    var waited = twice.Session.Track.Id == "c";
    twice.Update(Pushed("a", 20), tick.AddSeconds(10));
    Check(counted && waited && twice.Session.Track.Id == "a", "Mehrfaches Drücken zählt weiter, nach acht Sekunden gilt wieder das Gerät");

    var other = new RemoteClock(On("b"), tick);
    other.Skip(1, tick);
    other.Update(Pushed("d", 5), tick.AddSeconds(2));
    Check(other.Session.Track.Id == "d" && other.Position(tick.AddSeconds(2)) == 5, "Meldet das Gerät etwas anderes, gilt das sofort");

    var back = new RemoteClock(On("c", 2), tick);
    back.Skip(-1, tick);
    Check(back.Session.Track.Id == "b" && back.Position(tick) == 0, "Zurück in den ersten drei Sekunden: der vorige Titel");
    back = new RemoteClock(On("c", 40), tick);
    back.Skip(-1, tick);
    var restarted = back.Session.Track.Id == "c" && back.Position(tick.AddSeconds(1)) == 1;
    back.Update(Pushed("c", 46), tick.AddSeconds(6));
    var staysThere = back.Position(tick.AddSeconds(6)) == 6;
    back.Update(Pushed("c", 2), tick.AddSeconds(7));
    Check(restarted && staysThere && back.Position(tick.AddSeconds(7)) == 2, "Zurück später: sofort auf 0:00, die alte Stelle zieht nicht zurück");
    back = new RemoteClock(On("c", 40), tick);
    back.Skip(-1, tick);
    back.Skip(-1, tick.AddSeconds(1));
    var secondPress = back.Session.Track.Id == "b";
    // Noch nicht bestätigt steht das Gerät am Anfang, auch wenn die Uhr schon weiter ist.
    back.Skip(-1, tick.AddSeconds(6));
    Check(secondPress && back.Session.Track.Id == "a", "Nochmal Zurück: der vorige Titel, auch bevor das Gerät antwortet");
    var pc = new RemoteClock(On("c", 40, name: "Windows · KI-WIN"), tick);
    pc.Skip(-1, tick);
    Check(pc.Session.Track.Id == "c" && pc.Position(tick) == 0, "Auch die Windows-App beginnt mitten im Titel erst von vorn");
    // Wischen: erst an den Anfang, dann zurück.
    pc = new RemoteClock(On("c", 40), tick);
    pc.Seek(0, tick);
    pc.Skip(-1, tick);
    Check(pc.Session.Track.Id == "b" && pc.Position(tick) == 0, "Wischen zurück: der vorige Titel, auch mitten im laufenden");

    var edge = new RemoteClock(On("d", 40), tick);
    edge.Skip(1, tick);
    var lone = new RemoteClock(Pushed("x", 40), tick);
    lone.Skip(1, tick);
    Check(edge.Session.Track.Id == "d" && edge.Position(tick) == 40 && lone.Session.Track.Id == "x" && lone.Position(tick) == 40,
        "Ohne bekannten nächsten Titel bleibt alles stehen");
    var same = new RemoteClock(On("b", index: 3, queue: ["b", "c", "x", "b", "y"]), tick);
    same.Skip(1, tick);
    Check(same.Session is { Track.Id: "y", Index: 4 } && Device.Nearest(On("b", queue: ["b", "c", "b"]).Queue, "b", 2) == 2
        && Device.Nearest([], "b", 0) == -1, "Doppelte Titel: der nächste zur gemeldeten Stelle");
    var paused = new RemoteClock(On("b", paused: true), tick);
    paused.Skip(1, tick);
    Check(paused.Paused && paused.Position(tick.AddSeconds(5)) == 0, "Angehalten bleibt angehalten");
    var onSpot = new RemoteClock(On("b"), tick);
    onSpot.Update(Pushed("c", 0, paused: true), tick.AddSeconds(10));
    Check(onSpot.Changing(tick.AddSeconds(12)) && !onSpot.Changing(tick.AddSeconds(19)), "Auch beim Wechsel am Gerät selbst zählt „lädt noch“ nicht als angehalten");

    var seen = Device.Apply([On("a"), On("b") with { Id = "zwei" }], Pushed("c", 3));
    Check(seen is [{ Track.Id: "c", Position: 3, Queue.Length: 4, Index: 0 }, { Id: "zwei" }]
        && Device.Apply([], Pushed("c")) is [{ Queue.Length: 0 }], "Gemeldeter Stand übernommen, Warteschlange behalten");
    var state = ServerEvent.Parse(System.Text.Encoding.UTF8.GetBytes(
        """{"type":"playback_state","session":{"id":"dev2:phone","player":"phone","client":"iPhone","track":{"track_id":"t3","title":"Stadtlichter","artist":"Orion","duration":24},"paused":true,"position":7.5,"volume":0.4}}"""))!;
    Check(state is { Player: "dev2:phone", Stopped: false, Session: { Id: "dev2:phone", Name: "iPhone", Track.Title: "Stadtlichter", Paused: true, Position: 7.5, Volume: 0.4, Queue.Length: 0 } }
        && ServerEvent.Parse("""{"type":"playback_state","id":"dev2:phone","stopped":true}"""u8.ToArray()) is { Player: "dev2:phone", Stopped: true, Session: null },
        "Meldung eines Geräts gelesen");
}
Check(new RemoteSong("stream-Lied|Wer", "Lied").SameSong(new("t7", "lied")) && new RemoteSong("t1", "A").SameSong(new("t1", "B"))
    && !new RemoteSong("t1", "A").SameSong(new("t2", "B")), "Gleicher Titel auch unter anderer Kennung");

using (var relay = new MediaRelay((_, _) => Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent([4, 5, 6]) { Headers = { ContentType = new("audio/mpeg") } } })))
using (var listener = new HttpClient())
{
    Check(relay.Address.Host == "127.0.0.1" && (await listener.GetByteArrayAsync(relay.Address)).SequenceEqual(new byte[] { 4, 5, 6 }), "Radio-Weiterleitung liefert den Strom");
    Check((await listener.GetAsync(new Uri(relay.Address, "/falsch"))).StatusCode == HttpStatusCode.NotFound, "Radio-Weiterleitung nur mit der zufälligen Adresse");
}

string? wanted = null;
using (var relay = new MediaRelay((range, _) =>
{
    wanted = range;
    var part = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent([5, 6]) };
    part.Content.Headers.ContentType = new("video/mp4");
    part.Content.Headers.ContentRange = new(1, 2, 3);
    return Task.FromResult(part);
}))
using (var listener = new HttpClient())
{
    var ask = new HttpRequestMessage(HttpMethod.Get, relay.Address);
    ask.Headers.Range = new(1, 2);
    using var answer = await listener.SendAsync(ask);
    Check(wanted == "bytes=1-2" && answer.StatusCode == HttpStatusCode.PartialContent && answer.Content.Headers.ContentRange?.Length == 3
        && (await answer.Content.ReadAsByteArrayAsync()).SequenceEqual(new byte[] { 5, 6 }), "Weiterleitung reicht Ausschnitte zum Spulen durch");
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

// Die Domain leitet weiter, Downtify liegt woanders: nur beim Anmelden suchen, ohne Token und Passwort.
const string subInfo = "https://music.example.test/api/server/info";
var toSub = new Forwarding(url => url.Host == "example.test" ? (302, "https://music.example.test" + url.AbsolutePath) : url.AbsoluteUri == subInfo ? (200, "downtify") : (404, ""));
Check(await Downtify.LocateAsync("https://example.test", default, toSub) == "https://music.example.test/", "Weiterleitung auf eine Subdomain wird gefunden");
Check(toSub.Asked.All(r => r.Method == "GET" && !r.Signed), "Die Suche schickt weder Token noch Passwort");
var toPath = new Forwarding(url => url.Host == "example.test" ? (302, "https://music.example.test/radio/start?von=1#oben")
    : url.AbsoluteUri is "https://music.example.test/radio/start/api/server/info" ? (200, "downtify") : (404, ""));
Check(await Downtify.LocateAsync("https://example.test", default, toPath) == "https://music.example.test/radio/start/", "Weiterleitung auf einen Pfad: ohne Abfrage und Sprungmarke");
var toRoot = new Forwarding(url => url.Host == "example.test" ? url.AbsolutePath == "/" ? (301, "https://music.example.test/login") : (404, "")
    : url.AbsoluteUri == subInfo ? (200, "downtify") : (200, "<html>"));
Check(await Downtify.LocateAsync("https://example.test", default, toRoot) == "https://music.example.test/", "Nur die Startseite leitet weiter: Die Wurzel des Ziels zählt auch");
var loginPage = new Forwarding(url => url.Host == "auth.example.test" ? (200, "<html>") : (302, "https://auth.example.test/login?rd=x"));
var turnedAway = "";
try { await Downtify.LocateAsync("https://example.test", default, loginPage); }
catch (InvalidDataException ex) { turnedAway = ex.Message; }
Check(turnedAway.Contains("auth.example.test") && turnedAway.Contains("zusätzliche Anmeldung"), "Anmeldeseite davor: Meldung mit dem Ziel");
var toHttp = new Forwarding(url => url.Scheme == "https" ? (302, "http://music.example.test" + url.AbsolutePath) : (200, "downtify"));
await Reject<InvalidDataException>(() => Downtify.LocateAsync("https://example.test", default, toHttp), "Von https nie auf http");
Check(toHttp.Asked.All(r => r.Url.StartsWith("https://", StringComparison.Ordinal)), "Ohne eine Anfrage über http");
var direct = new Forwarding(_ => (200, "downtify"));
Check(await Downtify.LocateAsync("https://music.example.test/", default, direct) == "https://music.example.test/" && direct.Asked.Count == 1, "Richtige Adresse: eine Anfrage, keine Suche");
var nowhere = new Forwarding(_ => (404, ""));
Check(await Downtify.LocateAsync("https://example.test/x", default, nowhere) == "https://example.test/x/" && nowhere.Asked.All(r => r.Url.StartsWith("https://example.test/", StringComparison.Ordinal)), "Ohne Weiterleitung bleibt die Adresse, die Anmeldung meldet den Fehler");
var unreachable = new Forwarding(_ => throw new HttpRequestException("aus"));
await Reject<HttpRequestException>(() => Downtify.LocateAsync("https://example.test", default, unreachable), "Netzfehler: keine Suche");
Check(unreachable.Asked.Count == 1, "Nach dem Netzfehler keine weitere Anfrage");
var loginMoves = new Forwarding(url => url.AbsolutePath.EndsWith("/api/server/info", StringComparison.Ordinal) ? (200, "downtify") : (302, "https://auth.example.test/login"));
using var signingIn = new Downtify("https://music.example.test", loginMoves);
turnedAway = "";
try { await signingIn.ConnectAsync("a", "b", null, null, default); }
catch (InvalidDataException ex) { turnedAway = ex.Message; }
Check(turnedAway.Contains("auth.example.test") && signingIn.Current == null, "Erst die Anmeldung leitet weiter: dieselbe Meldung");

var sorted=Music.Albums([tracks[0] with {TrackNumber=2},tracks[0] with {Id="t3", TrackNumber=1},tracks[0] with {Artist="B"}]);
Check(sorted.Length==2 && sorted[0].Tracks[0].Id=="t3","Albumgruppierung und Titelnummer");
Track[] favored=[tracks[0] with {Id="f1",Album="Eins"},tracks[0] with {Id="f2",Album="Zwei"},tracks[0] with {Id="f3",Album="Eins"},tracks[0] with {Id="f4",Album=""}];
Check(Music.LikedAlbums(Music.Albums(favored),["f4","weg","f2","f3","f1"],favored.ToDictionary(t=>t.Id)).Select(a=>a.Name).SequenceEqual(["Zwei","Eins"]),
    "Alben der Favoriten in deren Reihenfolge, jedes einmal");
var shared=Music.Artists([tracks[0] with {Id="s1",Artist="A"},tracks[0] with {Id="s2",Artist="B"},tracks[0] with {Id="s3",Artist="A, B"}]);
Check(shared.Single(a=>a.Name=="A").Tracks.Length==2 && shared.Single(a=>a.Name=="B").Tracks.Length==2 && shared.Single(a=>a.Name=="A, B").Tracks.Length==1,
    "Gemeinsame Titel stehen bei jedem Künstler");
Track[] billed=[tracks[0] with {Id="o1",Artist="A",AlbumArtist=""},tracks[0] with {Id="o2",Artist="A feat. C",AlbumArtist="A"},
    tracks[0] with {Id="o3",Artist="A",AlbumArtist="Various Artists"},tracks[0] with {Id="o4",Artist="A, B",AlbumArtist=""},
    tracks[0] with {Id="o5",Artist="B",AlbumArtist="B"},tracks[0] with {Id="o6",Artist="a",AlbumArtist="  "}];
Check(Music.Own(billed,"A").Select(t=>t.Id).SequenceEqual(["o1","o2","o6"]) && Music.Own(billed,"C").Length==0,
    "Künstler löschen trifft nur die eigenen Titel, keine Gastauftritte und keine Sampler");
string[] spelled=["Umbrella","Umbrellas","UMBRELLA"];
Check(Music.Namesakes(spelled,"UMBRELLA",x=>x) is ["UMBRELLA","Umbrella"] && Music.Namesakes(spelled,"umbrella",x=>x) is ["Umbrella","UMBRELLA"]
    && Music.Namesakes(spelled,"Regen",x=>x).Length==0,"Gleichnamige Künstler: die exakte Schreibweise zuerst");
var repeated=Music.Resolve(["t1","t2","t1"],tracks.ToDictionary(t=>t.Id));
queue.Set(repeated,repeated[2]);
Check(queue.Index==2,"Zweites Vorkommen startet an der richtigen Position");
queue.Insert(tracks[1],true);queue.Mix();
Check(queue.Current==tracks[0] && queue.Items.Count==4,"Mischen erhält laufenden Titel und Duplikate");
// Markierung in den Listen: Eine Zeile aus dem Netz läuft auch, wenn dafür die Fassung vom Server spielt.
var runRow = new CatalogEntry(JsonDocument.Parse("""{"name":"Welle","artists":["Netzband"],"song_id":"abcdefghijk"}""").RootElement).ToTrack();
var runOther = new Track("lib-9", "Anderes", "Netzband", "", 1);
var runFile = new Track("lib-1", "Welle", "Netzband", "", 1);
var runQueue = new PlayQueue(); runQueue.Set([runRow], runRow);
Check(PlayQueue.Runs(runQueue.Current, runRow, null) && !PlayQueue.Runs(runQueue.Current, runOther, null) && !PlayQueue.Runs(null, runRow, runFile), "Laufender Titel: die Zeile aus dem Netz selbst");
runQueue.Replace(runQueue.Current!, runFile);
Check(runQueue.Current!.Id == "lib-1" && PlayQueue.Runs(runQueue.Current, runRow, runFile) && !PlayQueue.Runs(runQueue.Current, runRow, null), "Laufender Titel: auch wenn die Datei vom Server spielt");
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
    Check(Settings.Load(prefs) is {Theme:"Midnight",Volume:70,LiveActivity:true,ShowOnDiscord:false},"Voreinstellungen ohne Datei");
    var mine=new Settings{Theme="AMOLED",Volume=300,Repeat=2,Last=new("k",["a"],"a")};
    mine.Sorting["Tracks"]=new(SortKey.Album,true);
    Check(mine.Save(prefs) && Settings.Load(prefs) is {Theme:"AMOLED",Volume:100,Repeat:2} back && back.Sorting["Tracks"]==new SortChoice(SortKey.Album,true)
        && back.Last!.CurrentId=="a" && back.PlayerId==mine.PlayerId,"Einstellungen speichern und laden");
    File.WriteAllText(prefs,"{kaputt");
    Check(Settings.Load(prefs).Theme=="Midnight","Beschädigte Einstellungen abfangen");
    var healed=Settings.Load(prefs);
    Check(healed.Save(prefs) && Settings.Load(prefs).PlayerId==healed.PlayerId,"Beschädigte Datei wird neu geschrieben");

    // Zwei Fenster mit demselben Stand: Das ältere schließt zuletzt.
    var oldWindow=Settings.Load(prefs); var newWindow=Settings.Load(prefs);
    newWindow.ShowOnDiscord=true; newWindow.DeviceName="Büro";
    oldWindow.Volume=12;
    Check(newWindow.Save(prefs) && oldWindow.Save(prefs) && Settings.Load(prefs) is {ShowOnDiscord:true,DeviceName:"Büro",Volume:12},
        "Ein älteres Fenster setzt nichts zurück");
    oldWindow.Theme="AMOLED"; newWindow.ShowOnDiscord=false;
    Check(newWindow.Save(prefs) && oldWindow.Save(prefs) && Settings.Load(prefs) is {ShowOnDiscord:false,Theme:"AMOLED"},"Ausschalten bleibt aus");

    var faded=Settings.Load(prefs);
    var unfaded=faded.Crossfade;
    faded.Crossfade=2.5;
    Check(unfaded==0 && faded.Save(prefs) && Settings.Load(prefs).Crossfade==2.5,"Überblenden ist anfangs aus und wird gemerkt");
    faded.Crossfade=40; faded.Save(prefs);
    Check(Settings.Load(prefs).Crossfade==5,"Eine zu lange Blende wird begrenzt");

    var quiet=Settings.Load(prefs);
    var unaskedBefore=quiet.Unasked.Count;
    quiet.Unasked.Add("trash"); quiet.Save(prefs);
    var silenced=Settings.Load(prefs);
    var silencedKept=silenced.Unasked.SequenceEqual(["trash"]);
    silenced.Unasked.Clear(); silenced.Save(prefs);
    Check(unaskedBefore==0 && silencedKept && Settings.Load(prefs).Unasked.Count==0,"Abgestellte Rückfragen werden gemerkt und lassen sich wieder einschalten");

    // Was diese Version nicht kennt, etwa aus einer neueren, bleibt in der Datei.
    var older=Settings.Load(prefs);
    string Plain() => System.Text.Encoding.UTF8.GetString(SealedFile.Read(prefs));
    var onDisk=System.Text.Json.Nodes.JsonNode.Parse(Plain())!.AsObject();
    onDisk["FromLater"]="bleibt"; File.WriteAllText(prefs,onDisk.ToJsonString());
    older.Volume=40;
    Check(older.Save(prefs) && Plain().Contains("\"FromLater\":\"bleibt\"") && Settings.Load(prefs).Volume==40,"Unbekannte Einstellungen bleiben");

    // Beim Start kurz gesperrt: Die Voreinstellungen dürfen die gespeicherten Werte nicht ersetzen.
    var on=Settings.Load(prefs); on.ShowOnDiscord=true; on.Save(prefs);
    Settings blocked;
    using(File.Open(prefs,FileMode.Open,FileAccess.Read,FileShare.None))
    {
        blocked=Settings.Load(prefs);
        Check(!blocked.ShowOnDiscord && !blocked.Save(prefs),"Gesperrte Datei wird nicht angefasst");
    }
    Check(blocked.Save(prefs) && Settings.Load(prefs) is {ShowOnDiscord:true,Theme:"AMOLED",DeviceName:"Büro"},"Voreinstellungen überschreiben Gespeichertes nicht");
}
finally { File.Delete(prefs); }

ServerEvent? Read(string json)=>ServerEvent.Parse(System.Text.Encoding.UTF8.GetBytes(json));
var command=Read("""{"type":"playback_command","player":"dev1:me","action":"load","position":12.5,"queue":{"items":[{"track_id":"t1"},{"track_id":"t2"}],"index":1}}""")!;
Check(command.IsFor("me") && !command.IsFor("you") && command.Position==12.5 && command.Index==1 && command.Queue is [{Id:"t1"},{Id:"t2"}],"Fernsteuerungsbefehl lesen");
var told=Read("""{"type":"playback_state","session":{"id":"dev2:phone","paused":false}}""")!;
Check(told.IsFor("phone") && !told.IsFor("me") && Read("""{"type":"playback_state","id":"dev1:me","stopped":true}""")!.IsFor("me"),"Stand eines anderen Players von der eigenen Meldung unterscheiden");
var there=Read("""{"type":"presence","devices":[{"id":"dev2:phone","player":"phone","auto_sync":false,"label":"Max iPhone","volume":0.5},{"player":"ohne"}]}""")!;
Check(there.Devices is [{Id:"dev2:phone",Player:"phone",Name:"Max iPhone"}] && Read("""{"type":"presence"}""")!.Devices is [],"Verbundene Geräte lesen");
var asOutput=Read("""{"type":"playback_sync","group":{"leader":{"id":"dev1:me","player":"me"},"members":[]},"handover":{"from":"dev2:phone","reason":"output"}}""")!;
Check(asOutput.IsFor("me") && asOutput is {Action:"output",From:"dev2:phone"} && Read("""{"type":"playback_sync","group":null}""") is {Player:null,From:null},"Als Ausgabe gewählt worden");
var pace=new ActivityPace(); var t0=new DateTime(2026,1,1,12,0,0,DateTimeKind.Utc);
bool Due(string state,double at,double after)=>pace.Due(new(state,mixed[0],at,1),t0.AddSeconds(after));
Check(Due("playing",0,0) && !Due("playing",1,1) && Due("playing",30,30),"Laufende Wiedergabe alle 30 Sekunden melden");
Check(Due("playing",100,31) && !Due("playing",101,32),"Sprung in der Zeitleiste sofort melden");
Check(Due("paused",101,32) && !Due("paused",101,40) && Due("paused",101,62),"Pausierte Wiedergabe bleibt sichtbar");
Check(!Due("paused",101,1900),"Nach 30 Minuten Pause verstummen");
Check(Due("stopped",0,1901) && !Due("stopped",0,1990) && pace.Idle,"Gestoppt nur einmal melden");
Check(Due("playing",0,2000) && !Due("playing",4,2004) && ((Func<bool>)(() => { pace.Missed(); return !Due("playing",4,2004) && Due("playing",5,2005) && pace.WithQueue && !Due("playing",11,2011); }))(),
    "Verpasste Meldung nach fünf Sekunden samt Warteschlange nachholen");
Check(((Func<bool>)(() => { pace.Again(); return Due("playing",12,2012) && !pace.WithQueue && !Due("playing",13,2013); }))(), "Auf Wunsch gleich noch einmal melden");
var beats=new ActivityPace();
bool Report(double after,double volume=1,params Track[] list)=>beats.Due(new("paused",mixed[0],5,volume){Queue=list,Index=0},t0.AddSeconds(after));
Check(Report(0,1,mixed[0]) && beats.WithQueue && Report(31,1,mixed[0]) && !beats.WithQueue,"Warteschlange nicht mit jedem Herzschlag");
Check(Report(32,1,mixed[0],mixed[1]) && beats.WithQueue,"Geänderte Warteschlange sofort melden");
Check(Report(33,.4,mixed[0],mixed[1]) && !beats.WithQueue && !Report(34,.4,mixed[0],mixed[1]),"Geänderte Lautstärke sofort melden");
Check(Read("""{"status":"done","progress":100}""") is {Type:"download",Action:"done"} && Read("""{"type":"library_changed"}""")!.Type=="library_changed" && Read("kein json")==null && Read("[1]")==null,"Servermeldungen lesen");
var quality=new Track("q","A","B","C",1,Codec:"flac"){Bitrate=1011000};
Check(quality.Quality=="FLAC · 1011 kbit/s" && !new Track("s","A","B","C",1,Codec:"Stream"){Stream=new(default(JsonElement))}.HasQuality && (quality with {Bitrate=null}).Quality=="FLAC","Format und Bitrate anzeigen");
Track.ShowFormat=false; var onlyRate=quality.Quality; Track.ShowFormat=true; Track.ShowBitrate=false; var onlyFormat=quality.Quality; Track.ShowBitrate=true;
Check(onlyRate=="1011 kbit/s" && onlyFormat=="FLAC","Format und Bitrate einzeln abschaltbar");
Check((quality with {ReleaseDate="2025-03-14"}).Released=="14.03.2025" && (quality with {ReleaseDate="2025"}).Year=="2025" && (quality with {ReleaseDate=""}).Released=="" && quality.Released=="","Erscheinungsdatum lesen");
using(var deezer=System.Text.Json.JsonDocument.Parse("""{"data":[{"title":"Mix","nb_tracks":3,"link":"https://www.deezer.com/playlist/7","picture_big":"b","user":{"name":"Wer"}},{"title":"Leer","nb_tracks":0,"link":"https://www.deezer.com/playlist/8"},{"title":"Fremd","nb_tracks":2,"link":"https://example.org/9"}]}"""))
{
    var lists=DeezerSearch.Parse(deezer.RootElement);
    Check(lists is [{Name:"Mix",Owner:"Wer",Tracks:3,Cover:"b"}] && DeezerSearch.Parse(default).Length==0,"Playlist-Suche bei Deezer lesen");
}

CatalogEntry Entry(string json)=>new(JsonDocument.Parse(json).RootElement.Clone());
JsonElement[] Listed(string json)=>JsonDocument.Parse(json).RootElement.Clone().EnumerateArray().ToArray();
string Titles(JsonElement[] jobs)=>string.Join(",",jobs.Select(j=>j.Obj("song").Str("name")));
var shelved=DownloadList.Of(Listed("""
    [{"status":"done","song":{"name":"alt"}},{"status":"queued","position":3,"song":{"name":"dritter"}},{"status":"downloading","position":1,"song":{"name":"erster"}},
     {"status":"error","song":{"name":"Kaputt","artists":["Eins","Zwei"]}},{"status":"queued","position":2,"song":{"name":"zweiter"}},{"status":"done","song":{"name":"neu"}}]
    """),Listed("""
    [{"name":"kaputt ","artists":"eins, zwei"},{"name":"Kaputt","artists":"Drei"},{"name":"Fehlt","artists":"Eins"},{"name":"Erster"},{"name":"zweiter"},{"name":"alt"}]
    """));
Check(Titles(shelved.Loading)=="erster" && Titles(shelved.Waiting)=="zweiter,dritter" && Titles(shelved.Done)=="neu,alt" && Titles(shelved.Failed)=="Kaputt" && shelved.Running==3,
    "Downloads unterteilen: als Nächstes nach Platz, Neuestes oben");
Check(shelved.Missing.Select(row => row.Str("name")).SequenceEqual(["Kaputt","Fehlt","alt"]) && shelved.Missing.Select(DownloadList.ArtistsOf).SequenceEqual(["Drei","Eins",""]) && shelved.Problems(2)==6 && DownloadList.ArtistsOf(Listed("""[{"artists":["A","B"]}]""")[0])=="A, B",
    "Nicht geladen ohne die Titel, die fehlgeschlagen, laufend oder wartend dastehen");
var finished=DownloadList.Of(Listed("""[{"status":"done","song":{"name":"a"}}]"""),[]);
var broken=DownloadList.Of(Listed("""[{"status":"error","song":{"name":"a"}}]"""),[]);
Check(shelved.Start(5)==DownloadTab.Running && finished.Start(2)==DownloadTab.Done && broken.Start(1)==DownloadTab.Problems && DownloadList.Of([],[]).Start(0)==DownloadTab.Done
    && DownloadList.Of([],[]).Start(1)==DownloadTab.Problems,"Beim Öffnen der passende Reiter");
Check(ShareLinks.Page("https://open.spotify.com/intl-de/track/4uLU6hMCjMI75M1A2tKUQC?si=x")=="https://song.link/s/4uLU6hMCjMI75M1A2tKUQC"
    && ShareLinks.Page("https://www.deezer.com/track/3135553")=="https://song.link/d/3135553"
    && ShareLinks.Of(Entry("""{"url":"https://music.youtube.com/watch?v=abcdefghijk&list=x"}"""))=="https://song.link/y/abcdefghijk","Titeladressen als Teilen-Link");
Check(ShareLinks.Page("http://www.deezer.com/track/1")==null && ShareLinks.Page("https://open.spotify.com/search/Lied")==null
    && ShareLinks.Page("https://example.org/track/1")==null && ShareLinks.Of(Entry("""{"url":"downtify-search:x"}"""))==null,"Fremde Adressen nicht teilen");
using(var found=JsonDocument.Parse("""{"data":[{"title":"Lied (Live)","artist":{"name":"Wer"},"duration":200,"link":"https://www.deezer.com/track/1"},{"title":"Lied","artist":{"name":"Andere"},"duration":200,"link":"https://www.deezer.com/track/2"},{"title":"Lied","artist":{"name":"Wer"},"duration":260,"link":"https://www.deezer.com/track/3"},{"title":"Lied (Remastered 2011)","artist":{"name":"Wer"},"duration":203,"link":"https://www.deezer.com/track/4"}]}"""))
    Check(ShareLinks.Match(found.RootElement,"Lied",["Wer, Gast"],200)=="https://song.link/d/4" && ShareLinks.Match(found.RootElement,"Lied",["Niemand"],200)==null
        && ShareLinks.Match(found.RootElement,"Anders",["Wer"],0)==null,"Passenden Titel bei Deezer finden");
var song=Entry("""{"name":"Lied","artists":["Wer"],"song_id":"abcdefghijk","duration":200,"album_name":"Platte","cover_url":"https://bild.invalid/c.jpg"}""");
Check(Downtify.VideoIdOf(song)=="abcdefghijk" && Downtify.VideoIdOf(Entry("""{"name":"x","song_id":"4uLU6hMCjMI75M1A2tKUQC"}"""))==null,"Videokennung erkennen");
Check(song.ToTrack() is {InLibrary:false,Album:"Platte",Duration:200,CoverUrl:"https://bild.invalid/c.jpg"} && Entry("""{"name":"x","cover_url":"file:///c:/x"}""").Cover==null,"Katalogtitel als Wiedergabetitel");
// Welcher Treffer der Suche derselbe Titel ist; "|" trennt Künstler.
CatalogEntry Hit(string name,string artists,double duration,string id="aaaaaaaaaaa")=>new(JsonSerializer.SerializeToElement(new{name,artists=artists.Split('|'),duration,song_id=id}));
var sought=Entry("""{"name":"Vermissen","artists":["Juju"],"duration":161,"url":"https://open.spotify.com/track/x"}""");
Check(SongMatch.Find(sought,[Hit("Live Bitch","Juju",162),Hit("Vermissen","PLUMA.V",161),Hit("Vermissen (Nachtigaller Remix)","Juju",164),
    Hit("Vermissen (feat. Henning May)","Juju|Henning May",162,"bbbbbbbbbbb")]) is {} right && Downtify.VideoIdOf(right)=="bbbbbbbbbbb"
    && SongMatch.Find(sought,[Hit("Live Bitch","Juju",162),Hit("Vermissen","PLUMA.V",161)])==null,"Falsches Lied mit passender Länge abweisen");
Check(SongMatch.Find(sought,[Hit("Vermissen","Juju",191)])!=null && SongMatch.Find(sought,[Hit("Vermissen","Juju",192)])==null
    && SongMatch.Find(sought,[Hit("Vermissen (Video)","Juju",171)])!=null && SongMatch.Find(sought,[Hit("Vermissen - Video","Juju",172)])==null
    && SongMatch.Find(sought,[Hit("Vermissen","Juju",161,"deezer-1")])==null,"Genauer Titel bis 30, ähnlicher bis 10 Sekunden, nur mit Videokennung");
Check(SongMatch.Find(sought,[Hit("Vermissen (Video)","Juju",161,"aaaaaaaaaaa"),Hit("Vermissen","Juju",180,"bbbbbbbbbbb"),Hit("Vermissen","Juju",165,"ccccccccccc"),Hit("Vermissen","Juju",157,"ddddddddddd")]) is {} best
    && Downtify.VideoIdOf(best)=="ccccccccccc","Genauer Titel vor ähnlichem, dann nähere Länge, dann Reihenfolge");
Check(SongMatch.Find(Hit("Iris","The Goo Goo Dolls",200,"x"),[Hit("Iris","Goo Goo Dolls",201)])!=null
    && SongMatch.Find(Hit("Lied (Acoustic)","Wer",200,"x"),[Hit("Lied","Wer",200)])==null
    && SongMatch.Find(Hit("(Intro)","Wer",200,"x"),[Hit("(Outro)","Wer",200)])==null,"Führendes „The“ zählt nicht, andere Fassungen schon");
Check(sought.ToTrack().Id=="stream-https://open.spotify.com/track/x"
    && Entry("""{"name":"Vermissen","artists":["Juju"],"song_id":"deezer-7"}""").ToTrack().Id=="stream-deezer-7"
    && new RemoteSong(sought.ToTrack().Id,"Vermissen","Juju").Entry()!.ToTrack().Id==sought.ToTrack().Id
    && new RemoteSong("stream-deezer-7","Vermissen","Juju").Entry()!.ToTrack().Id=="stream-deezer-7","Jede Veröffentlichung hat ihre eigene Kennung");
var owned=new SongIndex([
    new Track("1","Lied (Remastered 2011)","Wer, Gast","Best of",200) {Bitrate=128000},
    new Track("2","Lied","Wer","Platte",200) {Bitrate=96000},
    new Track("3","Lied - Live","Wer","Konzert",200),
    new Track("4","Café","Other & Friends","X",100)
]);
Check(owned.Find("Lied",["Wer"],"Platte")?.Id=="2" && owned.Find("Lied (feat. Jemand)",["Wer"],"Single")?.Id=="1","Gleicher Titel von anderem Album erkannt");
Check(owned.Find("Cafe",["other"])?.Id=="4" && owned.Find("Lied",["Niemand"])==null && owned.Find("Lied (Acoustic)",["Wer"])==null && owned.Find("Lied",[""])==null,"Fremde Fassungen nicht verwechseln");
using(var clips=JsonDocument.Parse("""{"videos":[{"file":"a.mp3","url":"/api/music-video/file?file=a.mp3","poster":"/api/music-video/poster?file=a.mp3","duration":12,"song":{"title":"Lied","artist":"Wer"}},{"file":"b.mp3","url":"https://fremd.invalid/x","song":{}}]}"""))
    Check(MusicVideo.Saved(clips.RootElement) is [{Title:"Lied",Artist:"Wer",Path:"api/music-video/file?file=a.mp3",Poster:"api/music-video/poster?file=a.mp3",File:"a.mp3"}],"Gespeicherte Musikvideos lesen");
using(var hits=JsonDocument.Parse("""[{"video_id":"abcdefghijk","title":"Lied (Video)","song_title":"Lied","artists":["Kanal"],"song_artists":["Wer"],"duration_seconds":90,"thumbnail_url":"https://i.invalid/a.jpg","library":{"file":"a.mp3","saved":true}},{"video_id":"../x","title":"y"}]"""))
    Check(VideoHit.Parse(hits.RootElement) is [{SongTitle:"Lied",Artist:"Wer",Saved:true,File:"a.mp3",PreviewPath:"api/music-video/preview?video_id=abcdefghijk&duration=90"}],"Treffer der Videosuche lesen");
using(var answer=JsonDocument.Parse("""{"file":{"stored":"B/Lied.m4a","path":"/downloads/B/Lied.m4a","exists":true,"size":4718592},"tags":{"title":"","artists":["Benny Bellson","Gast"],"album":"","album_artist":"","track_number":0,"year":"2026","duration":192.06,"isrc":"","codec":"aac","bitrate":319554,"sample_rate":48000},"ids":{"spotify":"abc","content_key":"0123"},"provider":"youtube-music","watches":1}"""))
{
    var facts=SongFacts.Of(answer.RootElement,new Track("t","Lied","Wer","Platte",100),["alles mögliche",""]);
    Check(facts.Length==3 && facts[0].SequenceEqual([("Künstler","Benny Bellson, Gast"),("Jahr","2026"),("Länge","3:12")])
        && facts[1].SequenceEqual([("Format","AAC"),("Bitrate","320 kbit/s"),("Abtastrate","48 kHz"),("Größe",JsonRead.Size(4718592))])
        && facts[2].SequenceEqual([("Quelle","YouTube Music"),("Datei","/downloads/B/Lied.m4a"),("Beobachtung","alles mögliche")]),
        "Details einer Serverdatei: Leeres und Kennungen fehlen, Werte lesbar");
    var own=SongFacts.Of(default,new Track("t","Lied","Wer","Platte",100){File="B/Lied.m4a",TrackNumber=3,ReleaseDate="2024-05-01"},[]);
    Check(own.Length==2 && own[0].Select(f=>f.Value).SequenceEqual(["Lied","Wer","Platte","3","2024","1:40"]) && own[1].SequenceEqual([("Datei","B/Lied.m4a")]),
        "Details ohne Admin: was die Mediathek weiß");
}
var net=new Mock();
using(var live=new Downtify(host,net))
{
    await live.ConnectAsync("","",null,session,default);
    await live.ReportPlayback("me",new("playing",mixed[0],12,0.5),default);
    Check(net.Path.EndsWith("/api/activity/playback") && net.Body.Contains("\"track_id\":\"a\"") && net.Body.Contains("\"device_name\":") && net.Body.Contains("\"state\":\"playing\""),"Live-Aktivität melden");
    await live.ReportPlayback("me",new("paused",mixed[0],12,0.5){Queue=[mixed[0]],Index=0},default);
    Check(net.Body.Contains("\"queue\":{\"items\":[{\"track_id\":\"a\"") && net.Body.Contains("\"index\":0"),"Warteschlange für „Hier weiterhören“ melden");
    await live.ReportPlayback("me",new("paused",mixed[0],12,0.5){Queue=[mixed[0]],Index=0},default,withQueue:false);
    Check(!net.Body.Contains("\"queue\""),"Herzschlag ohne Warteschlange");
    await live.ReportPlayback("me",new("stopped",mixed[0],0,0),default);
    Check(net.Body.Contains("\"track\":{}") && !net.Body.Contains("\"queue\""),"Gestoppt ohne Titel melden");
    var onAir=new Track("stream-abcdefghijk","Lied","Wer","Platte",200){CoverUrl="https://bild.invalid/c.jpg"};
    await live.ReportPlayback("me",new("playing",onAir,1,1){Queue=[mixed[0],onAir],Index=1},default);
    var report=JsonDocument.Parse(net.Body).RootElement;
    Check(report.Obj("track").Str("cover")=="https://bild.invalid/c.jpg" && report.Obj("queue").Int("index")==1
        && report.Obj("queue").Items("items").Select(i=>i.Str("track_id")).SequenceEqual(["a","stream-abcdefghijk"]),"Warteschlange mit gestreamten Titeln melden");
    await live.ReportPlayback("me",new("playing",mixed[0],1,1),default);
    Check(JsonDocument.Parse(net.Body).RootElement.Obj("queue") is var emptied && emptied.Int("index")==-1 && emptied.Items("items").Count()==0,"Nicht übertragbare Wiedergabe löscht die alte Warteschlange");
    await live.ListenStreamed(Entry("""{"name":"Lied","artists":["Wer","Gast"],"album_name":"Platte","duration":200.4}""").ToTrack(),Guid.Empty,new DateTime(2027,1,2,10,0,0,DateTimeKind.Utc),default);
    Check(net.Path.EndsWith("/api/discover/listens") && JsonDocument.Parse(net.Body).RootElement is var listen && listen.Str("artist")=="Wer" && listen.Str("title")=="Lied"
        && listen.Str("album")=="Platte" && listen.Int("duration")==200 && listen.Str("play_id").Length>0 && listen.Str("played_at").StartsWith("2027-01-02T10:00:00")
        && !listen.TryGetProperty("track_id",out _),"Gestreamten Titel für die Statistik melden");
    var audio=await live.StreamedAudioAsync("abcdefghijk",200.4,default);
    Check(audio.Type=="audio/mp4" && net.Query=="?video_id=abcdefghijk&duration=200","Titel ohne Download streamen");
    await Reject<InvalidDataException>(() => live.StreamedAudioAsync("../etc",0,default), "Ungültige Videokennung abweisen");
    Check(await live.ResolveVideo(Entry("""{"name":"Lied","duration":200}"""),default)=="abcdefghijk","Videokennung nachschlagen");
    await live.PrepareStream("abcdefghijk",200.4,default);
    Check(net.Query=="?video_id=abcdefghijk&duration=200" && net.Range=="bytes=0-0","Vorausholen fragt nur das erste Byte an");
    await Reject<InvalidDataException>(() => live.PrepareStream("../etc",0,default), "Vorausholen mit ungültiger Videokennung abweisen");
}

// Vorausholen: ein Abruf nach dem anderen, neueste Wünsche zuerst.
{
    var fetched = new List<string>();
    var open = new List<(TaskCompletionSource Done, CancellationToken Token)>();
    var local = new HashSet<string> { "lokal" };
    var ahead = new Prefetch((entry, ct) =>
    {
        fetched.Add(entry.Name);
        var done = new TaskCompletionSource();
        open.Add((done, ct));
        ct.Register(() => done.TrySetCanceled());
        return done.Task;
    }, entry => local.Contains(entry.Name));
    CatalogEntry[] Wish(params string[] names) => names.Select(n => Entry("{\"name\":\"" + n + "\"}")).ToArray();
    void Finish() => open[^1].Done.TrySetResult();
    void Drain() { while (!open[^1].Done.Task.IsCompleted) Finish(); }

    ahead.Want(Wish("a", "lokal", "b", "c"));
    Check(fetched.SequenceEqual(["a"]), "Immer nur ein Abruf zugleich");
    ahead.Want(Wish("d", "e", "b"));
    Finish(); Drain();
    Check(fetched.SequenceEqual(["a", "d", "e", "b", "c"]), "Neueste Wünsche zuerst, Gespeichertes wird übersprungen");
    ahead.Want(Wish("a", "b"));
    Check(fetched.Count == 5, "Schon Versuchtes wird nicht noch einmal geholt");

    fetched.Clear();
    var hold = ahead.Hold();
    var second = ahead.Hold();
    ahead.Want(Wish(Enumerable.Range(0, 45).Select(i => "n" + i).ToArray()));
    hold.Dispose(); hold.Dispose();
    Check(fetched.Count == 0, "Während der Player wartet, beginnt nichts");
    second.Dispose();
    Drain();
    Check(Prefetch.Open == 8 && fetched.SequenceEqual(Enumerable.Range(0, 8).Select(i => "n" + i)), "Höchstens 8 Wünsche offen");
    Check((Prefetch.PerList, Prefetch.PerSearch, Prefetch.Upcoming) == (3, 3, 2), "Je Liste und Suche drei Titel, aus der Wiedergabe zwei");

    // Zwei Listen nacheinander geöffnet, dann die erste noch einmal: Ihre offenen Titel rücken nach vorn.
    fetched.Clear();
    var switching = ahead.Hold();
    ahead.Want(Wish("erste1", "erste2"));
    ahead.Want(Wish("zweite1", "zweite2"));
    ahead.Want(Wish("erste1", "erste2"));
    switching.Dispose();
    Drain();
    Check(fetched.SequenceEqual(["erste1", "erste2", "zweite1", "zweite2"]), "Erneut geöffnete Liste kommt zuerst");

    fetched.Clear();
    ahead.Tried(Wish("selbst")[0]);
    ahead.Want(Wish("selbst", "scheitert", "weiter"));
    open[^1].Done.TrySetException(new HttpRequestException("aus"));
    Check(fetched.SequenceEqual(["scheitert", "weiter"]), "Ein Fehlschlag hält die Reihe nicht auf");
    var current = open[^1].Token;
    ahead.Want(Wish("wartet"));
    ahead.Reset();
    Check(current.IsCancellationRequested && fetched.Count == 2, "Abmelden bricht ab und vergisst die Wünsche");
    ahead.Want(Wish("a"));
    Check(fetched[^1] == "a", "Danach zählt nichts mehr als versucht");
    Drain();
}

// Zweimal 503 nacheinander: Warteschlange leeren und eine Viertelstunde nichts vorab holen.
{
    var wanted503 = new List<string>();
    var time503 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
    var replies503 = new Queue<Exception?>();
    var ahead = new Prefetch((entry, ct) =>
    {
        wanted503.Add(entry.Name);
        return replies503.Count > 0 && replies503.Dequeue() is { } error ? Task.FromException(error) : Task.CompletedTask;
    }, _ => false, () => time503);
    CatalogEntry[] Wish(params string[] names) => names.Select(n => Entry("{\"name\":\"" + n + "\"}")).ToArray();
    Exception Busy() => new HttpRequestException("voll", null, HttpStatusCode.ServiceUnavailable);

    foreach (var answer in new[] { Busy(), null, Busy(), new HttpRequestException("aus"), Busy(), null }) replies503.Enqueue(answer);
    ahead.Want(Wish("1", "2", "3", "4", "5", "6"));
    Check(wanted503.Count == 6, "Ein einzelnes 503 hält das Vorausholen nicht an");

    wanted503.Clear();
    replies503.Enqueue(Busy());
    replies503.Enqueue(new ApiException(HttpStatusCode.ServiceUnavailable, "voll"));
    ahead.Want(Wish("7", "8", "9"));
    Check(wanted503.SequenceEqual(["7", "8"]), "Zweimal 503 nacheinander leert die Warteschlange");
    time503 += Prefetch.Pause - TimeSpan.FromSeconds(1);
    ahead.Want(Wish("10"));
    Check(wanted503.Count == 2, "Eine Viertelstunde lang wird nichts vorab geholt");
    time503 += TimeSpan.FromSeconds(1);
    ahead.Want(Wish("11"));
    Check(wanted503.SequenceEqual(["7", "8", "11"]), "Danach geht es weiter, ohne das Verworfene nachzuholen");

    replies503.Enqueue(Busy());
    replies503.Enqueue(Busy());
    ahead.Want(Wish("12", "13"));
    ahead.Reset();
    ahead.Want(Wish("14"));
    Check(wanted503[^1] == "14", "Abmelden beendet die Pause");
}

// Start mit gemerktem Stand: öffnen ohne Server, prüfen vor der ersten Anfrage mit Anmeldung.
var features = new ServerFeatures(true, true, true, false, false);
var saved = session with { Web = null, Role = null };
var watch = new Mock();
using (var early = new Downtify(host, watch))
{
    early.Resume(saved, features);
    Check(watch.Path == "" && !early.Verified && early.HasPodcasts && early.Current == saved, "Gespeicherte Anmeldung ohne Server öffnen");
    Check((await early.LibraryAsync(false, default)).Length == 2 && early.Verified && !early.HasPodcasts && early.CanSign, "Erste Anfrage prüft den Server und übernimmt seine Funktionen");
    Check(watch.Asked is [("/music/api/server/info", null), ("/music/api/v1/library", "Bearer test-key")], "Geräteschlüssel erst nach der Prüfung");
}
var stranger = new Mock();
using (var moved = new Downtify(host, stranger))
{
    moved.Resume(saved with { ServerId = "other" }, features);
    await Reject<InvalidDataException>(() => moved.LibraryAsync(false, default), "Anderer Server unter der Adresse abgewiesen");
    await Reject<InvalidDataException>(() => moved.SignInWeb("test", "password", default), "Auch kein Passwort an den anderen Server");
    await Reject<InvalidDataException>(() => moved.Events("me", _ => { }, () => true, default), "Auch kein WebSocket zum anderen Server");
    await Reject<InvalidDataException>(() => moved.VerifyAsync(default, now: true), "Abweisung bleibt bestehen");
    Check(moved.ServerChanged && stranger.Asked.All(a => a is ("/music/api/server/info", null)), "Nichts Vertrauliches hinausgegangen");
}
var flaky = new Mock { Down = true };
using (var later = new Downtify(host, flaky))
{
    later.Resume(saved, features);
    await Reject<HttpRequestException>(() => later.LibraryAsync(false, default), "Server aus: Anfrage scheitert");
    flaky.Down = false;
    await Reject<HttpRequestException>(() => later.LibraryAsync(false, default), "Kurz danach kein neuer Versuch je Anfrage");
    Check(flaky.Asked.Count == 1 && !later.Verified && !later.ServerChanged, "Server aus ist keine Abweisung");
    await later.VerifyAsync(default, now: true);
    Check(later.Verified && (await later.LibraryAsync(false, default)).Length == 2, "Späterer Versuch gelingt");
}
using (var portal = new Downtify(host, new Mock { Portal = true }))
{
    portal.Resume(saved, features);
    var thrown = await portal.VerifyAsync(default).ContinueWith(t => t.Exception?.InnerException as HttpRequestException);
    Check(thrown is { StatusCode: null } && !portal.ServerChanged, "401 ohne Anmeldung meldet nicht ab");
}
using (var silent = new Downtify(host, new Mock { Silent = true }) { VerifyLimit = TimeSpan.FromMilliseconds(100) })
{
    silent.Resume(saved, features);
    await Reject<HttpRequestException>(() => silent.LibraryAsync(false, default), "Stummer Server nach Zeitgrenze");
}
using (var gone = new Downtify(host, new Mock { Revoked = true }))
{
    gone.Resume(saved, features);
    var thrown = await gone.LibraryAsync(false, default).ContinueWith(t => t.Exception?.InnerException as HttpRequestException);
    Check(thrown is { StatusCode: HttpStatusCode.Unauthorized }, "Widerrufene Anmeldung nach der Prüfung erkannt");
}

var kept = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
try
{
    var state = new Snapshot(saved.Address, saved.ServerId, saved.User, features,
        [tracks[0] with { Added = 3, TrackNumber = 2 }, quality with { ReleaseDate = "2025", File = "a.flac" }],
        [new("Liste", ["t1", "t2", "t1"], true, true, true, null, false) { DisplayName = "Meine", Visibility = "shared", Favorite = true }],
        ["t2"], [new(1, "Show", "Wer", 2)], [new("Video", "Wer", 9, "api/music-video/file?file=a", File: "a.flac")]);
    LibraryCache.Save(kept, state);
    var again = LibraryCache.Load(kept, saved)!;
    Check(again.Tracks.SequenceEqual(state.Tracks) && again.Playlists[0].TrackIds.SequenceEqual(state.Playlists[0].TrackIds)
        && again.Playlists[0] with { TrackIds = [] } == state.Playlists[0] with { TrackIds = [] } && again.Likes is ["t2"]
        && again.Shows.SequenceEqual(state.Shows) && again.Videos.SequenceEqual(state.Videos) && again.Features == features, "Stand speichern und unverändert laden");
    var text = System.Text.Encoding.UTF8.GetString(SealedFile.Read(kept));
    Check(SealedFile.IsSealed(File.ReadAllBytes(kept)) && !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(kept)).Contains(saved.ServerId + "\""), "Zwischenspeicher der Mediathek ist verschlüsselt");
    Check(!text.Contains(saved.Token) && !text.Contains("Token") && !text.Contains("password", StringComparison.OrdinalIgnoreCase), "Kein Geräteschlüssel im Zwischenspeicher");
    Check(LibraryCache.Load(kept, saved with { User = "other" }) == null && LibraryCache.Load(kept, saved with { ServerId = "other" }) == null
        && LibraryCache.Load(kept, saved with { Address = "https://anderswo.invalid/" }) == null, "Stand gilt nur für seinen Server und sein Konto");
    File.WriteAllText(kept, """{"Tracks":null}""");
    var empty1 = LibraryCache.Load(kept, saved);
    File.WriteAllText(kept, "{kaputt");
    Check(empty1 == null && LibraryCache.Load(kept, saved) == null, "Beschädigten Stand verwerfen");
    LibraryCache.Clear(kept);
    Check(!File.Exists(kept) && LibraryCache.Load(kept, saved) == null, "Stand entfernen");
}
finally { File.Delete(kept); }

// Datendateien: an das Windows-Konto gebunden verschlüsselt, Klartext früherer Versionen wird übernommen.
{
    var home = Directory.CreateTempSubdirectory("jc-sealed-").FullName;
    try
    {
        string At(string name) => Path.Combine(home, name);
        byte[] Bytes(string text) => System.Text.Encoding.UTF8.GetBytes(text);
        string Text(string file) => System.Text.Encoding.UTF8.GetString(SealedFile.Read(file));
        bool Hidden(string file) => SealedFile.IsSealed(File.ReadAllBytes(file)) && !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("geheim");

        SealedFile.Write(At("a.json"), Bytes("""{"x":"geheim"}"""));
        Check(Hidden(At("a.json")) && Text(At("a.json")) == """{"x":"geheim"}""" && !File.Exists(At("a.json.tmp")), "Verschlüsselt schreiben und wieder lesen");

        // Stand einer früheren Version: alle Dateien im Klartext, dazu Reste.
        var old = new Settings { Volume = 33, DeviceName = "geheim", Last = new("s\nu", ["t1", "t2"], "t2", "geheim") };
        File.WriteAllBytes(At("settings.json"), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(old));
        File.WriteAllText(At("history.json"), """{"ServerId":"s","User":"geheim","Ids":["t1"]}""");
        File.WriteAllText(At("wishes.json"), "{geheim kaputt");
        File.WriteAllText(At("library.json.tmp"), """{"User":"geheim"}""");
        var offline = Path.Combine(home, "Offline", "konto");
        Directory.CreateDirectory(offline);
        var account = new Session("https://demo.invalid/", "s", "u", "t");
        var copies = new Offline(account, home);
        Directory.CreateDirectory(copies.Folder);
        var track = new Track("t1", "geheim", "Wer", "Platte", 5, Codec: "mp3");
        var music = System.Security.Cryptography.SHA256.HashData(Bytes(track.Id));
        var prefix = Path.Combine(copies.Folder, Convert.ToHexString(music));
        File.WriteAllBytes(prefix + ".mp3", [1, 2, 3]);
        File.WriteAllBytes(prefix + ".json", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(track));
        File.WriteAllText(prefix + ".abc.part", """{"Title":"geheim"}""");
        File.WriteAllBytes(prefix + ".def.part", [0xFF, 0xFB, 1]);
        Check(copies.Read().Single().Title == "geheim" && Settings.Load(At("settings.json")).Volume == 33, "Klartext früherer Versionen weiter lesen");

        string[] files = [At("settings.json"), At("history.json"), At("wishes.json"), At("library.json"), At("fehlt.json")];
        SealedFile.Upgrade(files, Path.Combine(home, Offline.AppFolder, "Offline"));
        var upgraded = Settings.Load(At("settings.json"));
        Check(Hidden(At("settings.json")) && upgraded is { Volume: 33, DeviceName: "geheim" } && upgraded.PlayerId == old.PlayerId
            && upgraded.Last is { CurrentId: "t2", TrackIds: ["t1", "t2"] }, "Umstellung behält Einstellungen, Gerätekennung und Warteschlange");
        Check(Hidden(At("history.json")) && Hidden(At("wishes.json")) && Text(At("wishes.json")) == "{geheim kaputt" && !File.Exists(At("fehlt.json")), "Umstellung verschlüsselt alles auf einmal");
        Check(!File.Exists(At("library.json.tmp")) && !File.Exists(prefix + ".abc.part") && File.Exists(prefix + ".def.part"), "Zwischendateien mit Klartext gelöscht, angefangene Musik bleibt");
        Check(Hidden(prefix + ".json") && copies.Read().Single() is { Title: "geheim" } copy && File.ReadAllBytes(copy.LocalPath!).SequenceEqual(new byte[] { 1, 2, 3 }), "Offline-Titel bleiben nach der Umstellung");
        var before = File.ReadAllBytes(At("settings.json"));
        SealedFile.Upgrade(files, Path.Combine(home, Offline.AppFolder, "Offline"));
        Check(File.ReadAllBytes(At("settings.json")).SequenceEqual(before), "Ein zweiter Start ändert nichts");

        // Wie aus einem anderen Konto: nicht zu entschlüsseln.
        var foreign = File.ReadAllBytes(At("history.json"));
        foreign[^1] ^= 0xFF;
        foreach (var name in new[] { "history.json", "settings.json", "library.json", "played.json", "mixes.json", "wishes.json", "loudness.json" })
            File.WriteAllBytes(At(name), foreign);
        File.WriteAllBytes(prefix + ".json", foreign);
        await Reject<System.Text.Json.JsonException>(() => Task.Run(() => SealedFile.Read(At("history.json"))), "Nicht entschlüsselbar gilt als kaputte Datei");
        var fresh = Settings.Load(At("settings.json"));
        Check(HistoryStore.Load(At("history.json"), "s", "geheim").Kept.Length == 0 && LibraryCache.Load(At("library.json"), account) == null
            && copies.Read().Length == 0 && fresh.Volume == 70, "Kaputte Dateien bringen nichts zum Absturz");
        PlayedStore.Load(At("played.json"), "s", "u"); MixStore.Load(At("mixes.json"), "s", "u", false);
        WishStore.Load(At("wishes.json"), "s", "u", DateTime.UtcNow); LoudnessStore.Load(At("loudness.json"), "s", "u");
        Check(fresh.Save(At("settings.json")) && Settings.Load(At("settings.json")).PlayerId == fresh.PlayerId, "Danach wird neu geschrieben");
    }
    finally { Directory.Delete(home, true); }
}

// Die Seite „Lizenzen“ muss zu den Paketen passen; sonst hilft Tools/Licenses.ps1.
var project = new DirectoryInfo(AppContext.BaseDirectory);
while (project != null && !File.Exists(Path.Combine(project.FullName, "JellycloudMusic.csproj"))) project = project.Parent;
var licenses = Path.Combine(project!.FullName, "Assets", "Licenses");
using (var listed = JsonDocument.Parse(File.ReadAllText(Path.Combine(licenses, "components.json"))))
{
    var parts = listed.RootElement.EnumerateArray().ToArray();
    var packages = System.Xml.Linq.XDocument.Load(Path.Combine(project.FullName, "JellycloudMusic.csproj")).Descendants("PackageReference")
        .Where(p => (string?)p.Attribute("Include") != "Microsoft.Windows.SDK.BuildTools").ToArray();
    Check(packages.All(p => parts.Any(x => x.Str("package") == (string?)p.Attribute("Include") && x.Str("version") == (string?)p.Attribute("Version"))),
        "Lizenzliste nennt die eingebundenen Pakete mit Version");
    Check(parts.SelectMany(x => x.Items("texts")).All(t => File.Exists(Path.Combine(licenses, t.Str("file")))), "Jeder genannte Lizenztext liegt bei");
}

// Versionshinweise im Update-Dialog: gesetzt statt mit Markdown-Zeichen.
{
    // Je Block eine Zeile: Art, dann die Stücke; *fett*, /kursiv/, `Code`, Link als <Text|Adresse>.
    static string Shown(string markdown) => string.Join("\n", ReleaseNotes.Parse(markdown).Select(b =>
        (b.Kind == ReleaseNotes.Kind.Heading ? $"H{b.Level} " : b.Kind == ReleaseNotes.Kind.Item ? $"{new string('>', b.Level)}{b.Mark} " : "")
        + string.Concat(b.Spans.Select(s =>
        {
            var text = s.Code ? $"`{s.Text}`" : s.Text;
            if (s.Link != null) text = $"<{text}|{s.Link.OriginalString}>";
            if (s.Italic) text = $"/{text}/";
            return s.Bold ? $"*{text}*" : text;
        }))));
    Check(Shown("**Deutsch**\r\n\r\n- Behoben: eins\r\n- Besser: zwei\r\n\r\n**Schließt sich die App?** Lade `Jellycloud-Music-Setup.exe` herunter.\r\n")
        == "*Deutsch*\n• Behoben: eins\n• Besser: zwei\n*Schließt sich die App?* Lade `Jellycloud-Music-Setup.exe` herunter.",
        "Hinweise: fett, Liste und Code ohne Zeichen");
    Check(Shown("## Neu ##\nText\n\n1. erstens\n2) zweitens\n   geht weiter\n  * darunter\n\n---\n<!-- weg -->\n> Zitat")
        == "H2 Neu\nText\n1. erstens\n2. zweitens geht weiter\n>• darunter\nZitat", "Hinweise: Überschriften, Nummern, Einrückung");
    Check(Shown("[Seite](https://example.org/a_(b)) und https://example.org/x_y_z. <https://example.org> ![Bild](https://example.org/i.png) [lokal](file:///c:/x)")
        == "<Seite|https://example.org/a_(b)> und <https://example.org/x_y_z|https://example.org/x_y_z>. <https://example.org|https://example.org> Bild lokal",
        "Hinweise: Links nur ins Web");
    Check(Shown("*schräg*, __dick__, **dick mit `Code` und *schräg***, mein_datei_name, 2 * 3 * 4, **offen, \\*Stern\\*, `a**b`")
        == "/schräg/, *dick*, *dick mit **`Code`** und **/schräg/*, mein_datei_name, 2 * 3 * 4, **offen, *Stern*, `a**b`",
        "Hinweise: Zeichen ohne Gegenstück bleiben Text");
    Check(Shown("eins\nzwei\n\n```\n**roh**\n  zwei\n```") == "eins\nzwei\n`**roh**\n  zwei`", "Hinweise: Umbrüche und Codeblock");
    var root = new DirectoryInfo(AppContext.BaseDirectory);
    while (root != null && !File.Exists(Path.Combine(root.FullName, "RELEASE_NOTES.md"))) root = root.Parent;
    var notes = ReleaseNotes.Parse(File.ReadAllText(Path.Combine(root!.FullName, "RELEASE_NOTES.md")));
    Check(notes.Count(b => b.Kind == ReleaseNotes.Kind.Item) >= 2 && notes.SelectMany(b => b.Spans).All(s => !s.Text.Contains("**") && !s.Text.Contains('`')),
        "Hinweise: die aktuellen Versionshinweise ohne Markdown-Zeichen");
}

// Discord-Status, gegen eine Attrappe mit eigenem Pipe-Namen: Ein laufendes Discord bleibt unberührt.
var noon = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
var known = new Track("t1", "Lied", "Wer", "Platte", 200, true) { File = "Musik/lied.mp3" };
var spotify = "https://i.scdn.co/image/ab67616d0000b273";
Check(new[] { spotify, "https://i.ytimg.com/vi/abc/hqdefault.jpg", "https://lh3.googleusercontent.com/x=w544", "https://cdn-images.dzcdn.net/c.jpg" }
    .All(u => DiscordPresence.PublicCover(u) == u), "Discord: öffentliche Cover");
Check(new[] { null, "", "https://demo.invalid/music/api/v1/tracks/t1/cover", "http://i.scdn.co/a", "https://i.scdn.co:8443/a", "https://me:key@i.scdn.co/a",
    "https://boese-scdn.co/a", "https://i.scdn.co.example.org/a", "https://4.3.2.1.bc.googleusercontent.com/a", "https://feeds.example.org/c.jpg?token=x",
    "https://i.scdn.co/" + new string('a', 260) }.All(u => DiscordPresence.PublicCover(u) == null), "Discord: keine Server-, privaten oder überlangen Bildadressen");
var shownStatus = DiscordPresence.Status(known, 30, 200, false, noon);
Check(shownStatus is { Title: "Lied", Artist: "Wer", Album: "Platte", Image: DiscordPresence.Logo }
    && shownStatus.Start == noon.ToUnixTimeMilliseconds() - 30_000 && shownStatus.End == shownStatus.Start + 200_000, "Discord: Mediathek-Titel mit Logo und Fortschritt");
Check(DiscordPresence.Status(known with { CoverUrl = spotify }, 0, 0, false, noon) is { End: null } online && online.Image == spotify
    && DiscordPresence.Status(known, 5, 200, true, noon).End == null, "Discord: Cover vom Bildserver, ohne Dauer und beim Radio kein Ende");
var longTitle = DiscordPresence.Status(known with { Title = new string('x', 126) + "\U0001F3B5yz", Artist = "A", Album = "  " }, 0, 1, false, noon);
Check(longTitle.Title.Length == 127 && longTitle.Title.EndsWith('…') && !longTitle.Title.Any(char.IsSurrogate)
    && longTitle.Artist == "A\u200B" && longTitle.Album == "", "Discord: zwei bis 128 Zeichen, keine halben Zeichen");

var pipeName = "jc-test-" + Guid.NewGuid().ToString("N") + "-";
NamedPipeServerStream Fake() => new(pipeName + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
async Task<(int Op, string Json)> Receive(Stream from)
{
    using var limit = new CancellationTokenSource(5000);
    var head = new byte[8];
    await from.ReadExactlyAsync(head, limit.Token);
    var data = new byte[System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4))];
    await from.ReadExactlyAsync(data, limit.Token);
    return (System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(head), System.Text.Encoding.UTF8.GetString(data));
}
async Task Answer(Stream to, int op, string json)
{
    var data = System.Text.Encoding.UTF8.GetBytes(json);
    var frame = new byte[8 + data.Length];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame, op);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), data.Length);
    data.CopyTo(frame, 8);
    await to.WriteAsync(frame);
}
async Task<(int Op, string Json)> Greet(NamedPipeServerStream server)
{
    using var limit = new CancellationTokenSource(5000);
    await server.WaitForConnectionAsync(limit.Token);
    var hello = await Receive(server);
    await Answer(server, 1, """{"cmd":"DISPATCH","evt":"READY","data":{}}""");
    return hello;
}
JsonElement Activity((int Op, string Json) frame)
{
    var args = JsonDocument.Parse(frame.Json).RootElement.GetProperty("args");
    return args.TryGetProperty("activity", out var value) ? value : default;
}
TimeSpan quick = TimeSpan.FromMilliseconds(30), pause = TimeSpan.FromMilliseconds(100);
var fake = Fake();
var presence = new DiscordPresence("123", pipeName, quick, pause, pause);
presence.Show(shownStatus);
var greeting = await Greet(fake);
Check(greeting is (0, """{"v":1,"client_id":"123"}"""), "Discord: Handschlag");
var first = await Receive(fake);
var sent = Activity(first);
Check(first.Op == 1 && JsonDocument.Parse(first.Json).RootElement.Str("cmd") == "SET_ACTIVITY" && sent.Int("type") == 2 && sent.Int("status_display_type") == 1
    && sent.Str("details") == "Lied" && sent.Str("state") == "Wer" && sent.Obj("assets").Str("large_image") == DiscordPresence.Logo && sent.Obj("assets").Str("large_text") == "Platte"
    && sent.Obj("timestamps").Num("end") - sent.Obj("timestamps").Num("start") == 200_000, "Discord: „Hört zu“ mit Titel, Interpret, Album und Laufzeit");
var withoutLogo = first.Json.Replace(DiscordPresence.Logo, "");
Check(!withoutLogo.Contains("http") && !first.Json.Contains("demo.invalid") && !first.Json.Contains("lied.mp3") && !first.Json.Contains("test-key"),
    "Discord: keine Adressen außer dem App-Symbol, keine Pfade oder Schlüssel");
await Answer(fake, 3, """{"n":1}""");
Check(await Receive(fake) is (4, """{"n":1}"""), "Discord: Ping beantwortet");
presence.Show(shownStatus with { Start = shownStatus.Start + 900, End = shownStatus.End + 900 });
presence.Show(null);
var cleared = await Receive(fake);
Check(cleared.Op == 1 && Activity(cleared).ValueKind == JsonValueKind.Undefined, "Discord: kleine Zeitschwankung still, Pause entfernt den Status");
var withCover = shownStatus with { Image = spotify };
presence.Show(withCover);
Check(Activity(await Receive(fake)).Obj("assets").Str("large_image") == spotify, "Discord: weiter nach der Pause");
await Answer(fake, 1, """{"cmd":"SET_ACTIVITY","evt":"ERROR","data":{"code":4000}}""");
var plainly = Activity(await Receive(fake));
Check(plainly.Obj("assets").Str("large_image") == DiscordPresence.Logo && !plainly.TryGetProperty("status_display_type", out _), "Discord: nach Ablehnung schlicht mit Logo");
// Discord wird beendet und neu gestartet.
fake.Dispose();
fake = Fake();
await Greet(fake);
Check(Activity(await Receive(fake)).Str("details") == "Lied", "Discord: nach Neustart wieder verbunden");
// Wie Discord liest die Attrappe schon, während die App beendet wird.
var reading = Receive(fake);
presence.Dispose();
var last = await reading;
using (var limit = new CancellationTokenSource(5000))
    Check(Activity(last).ValueKind == JsonValueKind.Undefined && await fake.ReadAsync(new byte[1], limit.Token) == 0, "Discord: beim Beenden entfernen und trennen");
fake.Dispose();

using (var alone = new DiscordPresence("123", pipeName, quick, pause, pause))
{
    var watchStart = System.Diagnostics.Stopwatch.StartNew();
    alone.Show(shownStatus);
    await Task.Delay(300);
    alone.Show(null);
    alone.Dispose();
    Check(watchStart.ElapsedMilliseconds < 900, "Discord nicht gestartet: nichts passiert, nichts hängt");
}

// Cover von Deezer für Titel ohne öffentliche Adresse, gegen eine Attrappe.
var releases = """{"data":[{"title":"Lied","artist":{"name":"Andere"},"duration":200,"album":{"title":"Platte","cover_big":"https://cdn-images.dzcdn.net/fremd.jpg"}},{"title":"Lied (Live)","artist":{"name":"Wer"},"duration":200,"album":{"title":"Platte","cover_big":"https://cdn-images.dzcdn.net/live.jpg"}},{"title":"Lied","artist":{"name":"Wer"},"duration":200,"album":{"title":"Sampler","cover_big":"https://cdn-images.dzcdn.net/sampler.jpg"}},{"title":"Lied","artist":{"name":"Wer"},"duration":260,"album":{"title":"Platte","cover_big":"https://cdn-images.dzcdn.net/platte.jpg"}}]}""";
var platte = "https://cdn-images.dzcdn.net/platte.jpg";
using (var list = JsonDocument.Parse(releases))
    Check(ShareLinks.Cover(list.RootElement, "Lied", ["Wer, Gast"], "Platte", 200) == platte
        && ShareLinks.Cover(list.RootElement, "Lied", ["Wer"], "Anderes", 200) == "https://cdn-images.dzcdn.net/sampler.jpg"
        && ShareLinks.Cover(list.RootElement, "Lied", ["Niemand"], "Platte", 200) == null
        && ShareLinks.Cover(list.RootElement, "Anders", ["Wer"], "Platte", 200) == null, "Discord: Cover nur vom selben Titel und Interpreten, am liebsten vom selben Album");
async Task<string?> Later(DiscordCovers covers, Track track)
{
    for (var i = 0; i < 20; i++)
    {
        if (covers.Of(track) is { } found) return found;
        await Task.Delay(10);
    }
    return null;
}
var deezerMock = new DeezerMock(releases);
var lookup = new DiscordCovers(deezerMock, TimeSpan.FromSeconds(1));
var mine2 = known with { Artist = "Wer, Gast" };
Check(await Later(lookup, mine2) == platte && await Later(lookup, mine2 with { Id = "t9" }) == platte
    && deezerMock.Asked is ["https://api.deezer.com/search?limit=25&q=Wer%20lied"], "Discord: Deezer bekommt Künstler und Titel, einmal je Titel");
Check(DiscordPresence.Status(mine2, 0, 200, false, noon, platte).Image == platte
    && DiscordPresence.Status(mine2 with { CoverUrl = spotify }, 0, 200, false, noon, platte).Image == spotify
    && DiscordPresence.Status(mine2, 0, 200, false, noon, "https://demo.invalid/c.jpg").Image == DiscordPresence.Logo, "Discord: eigenes Cover vor Deezer, sonst App-Symbol");
deezerMock.Asked.Clear();
Check(new[] { known with { CoverUrl = spotify }, known with { Id = "radio:live" }, known with { Podcast = new Episode(1, "Folge", null, null, null, false) },
        known with { Video = new MusicVideo("Lied", "Wer", 9, "v") }, known with { Artist = "" } }.All(t => lookup.Of(t) == null)
    && deezerMock.Asked.Count == 0, "Discord: nicht für Radio, Podcasts, Videos, Titel ohne Künstler oder mit eigenem Cover");
var unknown = known with { Title = "Nirgends" };
await Later(lookup, unknown);
await Task.Delay(1100);
Check(lookup.Of(unknown) == null && deezerMock.Asked.Count == 1, "Discord: auch „kein Treffer“ gemerkt");
deezerMock.Asked.Clear();
var offlineSong = known with { Album = "Sampler" };
deezerMock.Answer = null;
var miss = await Later(lookup, offlineSong);
var tries = deezerMock.Asked.Count;
deezerMock.Answer = """{"error":{"code":700}}""";
await Task.Delay(1100);
miss ??= await Later(lookup, offlineSong);
deezerMock.Answer = releases;
await Task.Delay(1100);
Check(miss == null && tries == 1 && await Later(lookup, offlineSong) == "https://cdn-images.dzcdn.net/sampler.jpg" && deezerMock.Asked.Count == 3,
    "Discord: nach Netzfehler oder Fehlermeldung später erneut");

// „Für dich gemixt“: Gewichtung, Gruppen, Mixe, Release Radar und Genre-Mix.
CatalogEntry Net(string title, string artist) =>
    new(JsonSerializer.SerializeToElement(new Dictionary<string, object> { ["name"] = title, ["artists"] = new[] { artist }, ["song_id"] = title }));
Track Own(string artist, int number, string? genre = null) => new($"{artist}-{number}", $"{artist} {number}", artist, "Platte", 200) { Genre = genre };
var shelfOfMine = new[] { "Alpha", "Beta", "Gamma", "Delta" }.SelectMany((a, i) => Enumerable.Range(0, 12 - i * 3).Select(n => Own(a, n, i == 1 || i == 2 ? "Rock" : null)))
    .Append(Own("Various Artists", 1)).Append(Own("Unknown Artist", 1)).ToArray();
Check(Mixes.Lead("Alpha, Gast; Noch wer") == "Alpha" && Mixes.Lead("unbekannt") == "" && Mixes.Lead("Various Artists") == "" && Mixes.Lead(" ") == "", "Mixe: erster Künstler zählt, Sammelangaben nicht");
var favourites = Mixes.TopArtists(shelfOfMine, ["Delta-0"], [new Track("stream-x", "Neu", "Epsilon", "", 0)],
    [new Playlist("Meine", ["Gamma-0", "Gamma-1"], true, true, true, null, false), new Playlist("Fremde", ["Alpha-0"], true, false, false, "x", false)]);
Check(favourites.Select(a => (a.Name, Math.Round(a.Weight, 1))).SequenceEqual(new (string, double)[]
    { ("Delta", 3.9), ("Gamma", 3.8), ("Alpha", 3), ("Beta", 2.7), ("Epsilon", 2) }), "Mixe: Favorit 3, gehört 2, eigene Playlist 1, Mediathek bis 10 × 0,3");
Check(Mixes.TopArtists(shelfOfMine, [], [], [], 2).Length == 2 && Mixes.Week(new DateTime(2026, 12, 28)) == "2026-W53"
    && Mixes.Week(new DateTime(2027, 1, 3)) == "2026-W53" && Mixes.Week(new DateTime(2027, 1, 4)) == "2027-W01"
    && Mixes.Seed("2026-12-28|Alpha") == Mixes.Seed("2026-12-28|Alpha") && Mixes.Seed("a") == 0x640c292c, "Mixe: höchstens so viele Künstler wie verlangt, Woche beginnt am Montag");
var (alpha, beta, gamma) = (favourites.Single(a => a.Name == "Alpha"), favourites.Single(a => a.Name == "Beta"), favourites.Single(a => a.Name == "Gamma"));
CatalogEntry[] nearAlpha = [Net("a", "Beta"), Net("b", "Eins"), Net("c", "Zwei"), Net("d", "Drei"), Net("e", "Vier"), Net("f", "Alpha")];
CatalogEntry[] nearBeta = [Net("g", "Alpha"), Net("h", "Eins"), Net("i", "Zwei"), Net("j", "Drei"), Net("k", "Vier")];
Check(Mixes.Affinity(alpha, nearAlpha, beta, nearBeta) == 3 + 2 + 2 && Mixes.Affinity(beta, null, gamma, null) == 1
    && Mixes.Affinity(alpha, null, gamma, null) == 0, "Mixe: Nähe aus gemeinsamen Künstlern (höchstens 3), Richtungen und Genre");
var row4 = new[] { alpha, beta, gamma, favourites[0] };
var groups = Mixes.Groups(row4, [nearAlpha, nearBeta, null, null]);
Check(groups.Length == 3 && groups[0].SequenceEqual([0, 1]) && groups[1].SequenceEqual([2]) && groups[2].SequenceEqual([3]), "Mixe: stärkster Künstler führt, nur passende kommen dazu");
var similarRows = Enumerable.Range(0, 2).Select(a => (CatalogEntry[]?)Enumerable.Range(0, 20).Select(n => Net($"Neu {a}-{n}", a == 0 ? "Beta" : "Alpha")).ToArray()).ToArray();
var two = new[] { alpha, beta };
bool Have(CatalogEntry e) => e.Name.EndsWith("-0");
var weekMix = Mixes.Weekly(two, similarRows, Have)!;
var names = weekMix.Songs.Select(s => new CatalogEntry(s.Row!.Value).Name).ToArray();
Check(names.Length == 30 && names[0] == "Neu 0-1" && names[1] == "Neu 1-1" && names.Distinct().Count() == 30
    && !names.Any(n => n.EndsWith("-0")) && Mixes.Weekly(two, [similarRows[0]![..9], null], Have) == null, "Mix der Woche: nur Neues, reihum, höchstens 30, erst ab 10");
var tapes = Mixes.Tapes(two, similarRows, weekMix, Have, "2026-12-28");
var tape = tapes.Single();
Check(tape.Name == "Dein Mixtape 1" && tape.Artists.SequenceEqual(["Alpha", "Beta"]) && tape.Songs.Count(s => s.Id != null) == 21
    && tape.Songs.Count(s => s.Row != null) == 8 && tape.Songs.Take(16).Select((s, i) => (i % 2 == 0) == (s.Id != null)).All(x => x)
    && !tape.Songs.Where(s => s.Row != null).Select(s => new CatalogEntry(s.Row!.Value).Name).Intersect(names).Any(),
    "Mixtape: eigene und neue abwechselnd, ohne die Titel vom Mix der Woche");
string Order(Mix[] mix) => string.Join(",", mix.SelectMany(m => m.Songs).Select(s => s.Id ?? new CatalogEntry(s.Row!.Value).Name));
Check(Order(Mixes.Tapes(two, similarRows, weekMix, Have, "2026-12-28")) == Order(tapes) && Order(Mixes.Tapes(two, similarRows, weekMix, Have, "2026-12-29")) != Order(tapes),
    "Mixtape: über den Tag gleich, am nächsten Tag anders");
var alone4 = Mixes.Tapes([favourites[0], alpha], [null, null], null, Have, "2026-12-28");
Check(alone4 is [{ Name: "Dein Mixtape 1", Artists: ["Alpha"] }] && alone4[0].Songs.Length == 12, "Mixtape: unter zehn Titeln entfällt es, die Zählung schließt auf");
var many = Enumerable.Range(0, 18).Select(i => new Favourite("K" + i, 1, [Own("K" + i, 0)])).ToArray();
int running = 0, most = 0, asked = 0;
var counting = new object();
var answers = await Mixes.Similar(many, "2026-12-28", async (artist, title) =>
{
    // Die Antworten kommen aus mehreren Threads; ohne Sperre verzählt sich der Test gelegentlich.
    lock (counting) { most = Math.Max(most, ++running); asked++; }
    await Task.Delay(10);
    lock (counting) running--;
    return artist == "K3" ? null : [Net(title, artist)];
});
Check(asked == 18 && most == 6 && answers.Length == 18 && answers[3] == null && answers[4]![0].Name == "K4 0", "Mixe: je Künstler eine Anfrage, höchstens sechs zugleich");
var mixFile = Path.Combine(AppContext.BaseDirectory, "mixes.json");
MixStore.Save(mixFile, new MixBook("s", "u", false) { Day = "2026-12-28", Tapes = tapes, Weekly = weekMix, Heard = [new("1", "T", "A")] });
var kept2 = MixStore.Load(mixFile, "s", "u", false);
Check(kept2.Day == "2026-12-28" && Order(kept2.Tapes) == Order(tapes) && kept2.Weekly!.Songs.Length == 30 && kept2.Heard.Length == 1
    && MixStore.Load(mixFile, "s", "anderer", false).Tapes.Length == 0 && MixStore.Load(mixFile, "s", "u", true).Day == "", "Mixe: gemerkt je Server und Konto");
File.WriteAllText(mixFile, """{"ServerId":"s","User":"u","LibraryOnly":false,"Tapes":[{"Name":"x","Artists":[],"Songs":[{}]}],"Heard":[]}""");
Check(MixStore.Load(mixFile, "s", "u", false).Tapes.Length == 0, "Mixe: beschädigte Datei wird verworfen");
MixStore.Clear(mixFile);

var wishFile = Path.Combine(AppContext.BaseDirectory, "wishes.json");
var wishNow = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
CatalogEntry Row(string json) => new(JsonSerializer.Deserialize<JsonElement>(json));
var withId = Row("""{"song_id":"abc","name":"Lied","artists":["Wer"],"album_name":"Platte"}""");
var withoutId = Row("""{"name":"Anderes","artists":["Wer"],"album_name":"Platte"}""");
var marks = new WishBook("s", "u", []).With(withId, wishNow).With(withoutId, wishNow).With(withId, wishNow);
Check(WishBook.KeyOf(withId) == "abc" && WishBook.KeyOf(withoutId).StartsWith("Anderes\n") && marks.Wishes.Length == 2
    && marks.Has("abc", wishNow), "Herz: derselbe Titel wird nur einmal vorgemerkt");
Check(!marks.Without("abc", wishNow).Has("abc", wishNow) && marks.Without("abc", wishNow).Has(WishBook.KeyOf(withoutId), wishNow), "Herz: Vormerkung zurücknehmen");
Check(marks.Has("abc", wishNow.AddDays(7).AddSeconds(-1)) && !marks.Has("abc", wishNow.AddDays(7)) && marks.Open(wishNow.AddDays(7)).Length == 0, "Herz: Vormerkungen verfallen nach sieben Tagen");
WishStore.Save(wishFile, marks);
var wishAgain = WishStore.Load(wishFile, "s", "u", wishNow.AddDays(1));
Check(wishAgain.Has("abc", wishNow) && wishAgain.Open(wishNow).Length == 2 && wishAgain.Open(wishNow)[0].Name.Length > 0
    && wishAgain.Open(wishNow).Any(e => e.Name == "Lied" && e.Album == "Platte"), "Herz: Vormerkungen überstehen den Neustart");
Check(WishStore.Load(wishFile, "s", "anderer", wishNow).Wishes.Length == 0 && WishStore.Load(wishFile, "anderer", "u", wishNow).Wishes.Length == 0
    && WishStore.Load(wishFile, "s", "u", wishNow.AddDays(8)).Wishes.Length == 0, "Herz: nur für dieses Konto, abgelaufene fallen beim Laden weg");
File.WriteAllText(wishFile, """{"ServerId":"s","User":"u","Wishes":[{}]}""");
Check(WishStore.Load(wishFile, "s", "u", wishNow).Wishes.Length == 0, "Herz: beschädigte Datei wird verworfen");
WishStore.Save(wishFile, marks);
WishStore.Load(wishFile, "s", "u", wishNow.AddDays(8));
Check(!File.Exists(wishFile), "Herz: abgelaufene Vormerkungen verschwinden auch aus der Datei");
WishStore.Save(wishFile, marks);
WishStore.Save(wishFile, marks with { Wishes = [] });
Check(!File.Exists(wishFile), "Herz: ohne Vormerkungen keine Datei");
WishStore.Save(wishFile, marks);
WishStore.Clear(wishFile);
Check(!File.Exists(wishFile), "Herz: Abmelden entfernt die Vormerkungen");

var radarToday = new DateTime(2026, 12, 28);
var routes = new Routes(url => url switch
{
    _ when url.Contains("search/artist") => """{"data":[{"id":5,"name":"Wer","nb_fan":10},{"id":7,"name":"wer","nb_fan":900},{"id":9,"name":"Wer Anders","nb_fan":9999}]}""",
    _ when url.Contains("artist/7/albums") => """{"data":[{"id":1,"title":"Alt","release_date":"2026-10-28"},{"id":2,"title":"Morgen","release_date":"2026-12-29"},{"id":3,"title":"Grenze","release_date":"2026-10-29","cover_big":"https://cdn-images.dzcdn.net/g.jpg"},{"id":4,"title":"Heute","release_date":"2026-12-28"},{"id":5,"title":"Mitte","release_date":"2026-12-01"},{"id":6,"title":"Vorher","release_date":"2026-11-01"}]}""",
    _ when url.Contains("album/4/") => """{"data":[{"id":3100000001,"title":"Eins","duration":100,"artist":{"name":"Wer"}},{"id":12,"title":"Zwei","duration":101,"artist":{"name":"Wer"}},{"id":13,"title":"Drei","duration":102,"artist":{"name":"Wer"}}]}""",
    _ when url.Contains("album/5/") => """{"data":[{"id":14,"title":"Eins","duration":100,"artist":{"name":"Wer"}},{"id":15,"title":"Vier","duration":100,"artist":{"name":"Wer"}}]}""",
    _ when url.Contains("album/6/") => """{"data":[{"id":16,"title":"Fünf","duration":100,"artist":{"name":"Wer"}}]}""",
    _ => """{"data":[{"id":17,"title":"Sechs","duration":100,"artist":{"name":"Wer"}}]}"""
});
using (var web = new HttpClient(routes))
{
    var fresh = await ReleaseRadar.Releases(["Wer"], radarToday, default, web, 0);
    var newest = fresh[0];
    Check(fresh.Select(r => r.Name).SequenceEqual(["Eins", "Zwei", "Vier", "Fünf"]) && routes.Asked.Count == 5
        && routes.Asked[0] == "https://api.deezer.com/search/artist?limit=5&q=Wer" && routes.Asked[1] == "https://api.deezer.com/artist/7/albums?limit=100"
        && !routes.Asked.Any(u => u.Contains("album/1/") || u.Contains("album/2/") || u.Contains("album/3/")),
        "Release Radar: exakter Name, nur 60 Tage, die 3 neuesten Veröffentlichungen, je 2 Titel");
    Check(newest.Data.Str("song_id") == "deezer-3100000001" && newest.Data.Str("url") == "https://www.deezer.com/track/3100000001"
        && newest.Data.Str("source") == "deezer" && newest.Data.Str("release_date") == "2026-12-28" && newest.Album == "Heute" && newest.Duration == 100 && newest.By == "Wer",
        "Release Radar: Zeilen wie von Downtify");
    Check(Mixes.Radar(fresh, r => r.Name == "Eins")!.Songs.Length == 3 && Mixes.Radar(fresh, _ => true) == null, "Release Radar: Vorhandenes bleibt weg");
    routes.Answer = _ => """{"error":{"code":4}}""";
    await Reject<HttpRequestException>(() => ReleaseRadar.Releases(["Wer"], radarToday, default, web, 0), "Release Radar: bleibt Deezer gesperrt, wird später neu gefragt");
    routes.Answer = _ => null;
    await Reject<HttpRequestException>(() => ReleaseRadar.Releases(["Wer"], radarToday, default, web, 0), "Release Radar: ohne Netz eine Fehlermeldung");
}
DeezerPlaylist Found(string name, string owner, int count) => new(name, owner, count, "", "https://www.deezer.com/playlist/1");
Check(Mixes.Pick([Found("a", "x", 19), Found("b", "x", 20), Found("c", "x", 501), Found("d", "Tom - Deezer Pop Editor", 500), Found("e", "y", 80), Found("f", "z", 90)], "Pop")
    .Select(p => p.Name).SequenceEqual(["d", "b", "e"]), "Genre-Mix: 20 bis 500 Titel, Deezer zuerst, die besten drei");
DeezerPlaylist[] seasonal = [Found("Pop CHRISTMAS", "Deezer", 50), Found("Xmas Pop", "x", 50), Found("Weihnachtshits", "x", 50), Found("Joyeux NOËL", "x", 50),
    Found("Noe\u0308l Pop", "x", 50), Found("Feliz Navidad", "x", 50), Found("Pop 1", "x", 50), Found("Pop 2", "x", 50), Found("Noel Gallagher", "x", 50)];
Check(Mixes.Pick(seasonal, "Pop").Select(p => p.Name).SequenceEqual(["Pop 1", "Pop 2", "Noel Gallagher"]), "Genre-Mix: ohne Weihnachtslisten");
Check(Mixes.Pick(seasonal, "Weihnachten").Select(p => p.Name).SequenceEqual(["Pop CHRISTMAS", "Xmas Pop", "Weihnachtshits"])
    && Mixes.Pick(seasonal, "Christmas Pop")[0].Name == "Pop CHRISTMAS", "Genre-Mix: ein Weihnachtsgenre behält sie");
var lanes = Enumerable.Range(0, 3).Select(i => Enumerable.Range(0, 30).Select(n => Net("T" + n, "Gleich")).Concat(Enumerable.Range(0, 30).Select(n => Net($"{i}-{n}", "K"))).ToArray()).ToArray();
var blend = Mixes.Blend(lanes, 1);
Check(blend.Length == 50 && blend.Select(Mixes.Key).Distinct().Count() == 50 && Mixes.Blend(lanes, 1).Select(r => r.Name).SequenceEqual(blend.Select(r => r.Name))
    && !Mixes.Blend(lanes, 2).Select(r => r.Name).SequenceEqual(blend.Select(r => r.Name)), "Genre-Mix: gemischt, reihum, ohne Doppelte, bis 50");
var genreFile = Path.Combine(AppContext.BaseDirectory, "genres.json");
new Settings { Genres = ["Hardstyle"] }.Save(genreFile);
Check(Settings.Load(genreFile).Genres is ["Hardstyle"], "Eigene Genres bleiben gespeichert");
// Zwei Fenster mit demselben Ausgangsstand: Jedes trägt nur seine eigene Änderung ein.
var windowA = Settings.Load(genreFile); var windowB = Settings.Load(genreFile);
windowA.Genres.Add("Trap"); windowA.LyricOffsets["a"] = 1; windowA.Sorting["Tracks"] = new(SortKey.Album, true);
windowB.Genres.Add("Jazz"); windowB.LyricOffsets["b"] = 2; windowB.Sorting["Albums"] = new(SortKey.Title);
Check(windowA.Save(genreFile) && windowB.Save(genreFile) && Settings.Load(genreFile) is { Genres: ["Hardstyle", "Trap", "Jazz"] } both
    && both.LyricOffsets.Count == 2 && both.Sorting.Count == 2, "Zweites Fenster überschreibt Genres, Liedtext und Sortierung des ersten nicht");
Check(windowB.Genres is ["Hardstyle", "Trap", "Jazz"], "Danach kennt das Fenster auch die Genres des anderen");
windowA.Genres.Remove("Hardstyle"); windowA.LyricOffsets.Remove("a");
windowB.Genres.Add("Punk"); windowB.LyricOffsets["b"] = 3;
Check(windowA.Save(genreFile) && windowB.Save(genreFile) && Settings.Load(genreFile) is { Genres: ["Trap", "Jazz", "Punk"] } after
    && after.LyricOffsets.Count == 1 && after.LyricOffsets["b"] == 3, "Entferntes holt ein anderes Fenster nicht zurück");
windowB.Genres.RemoveAll(g => g == "Trap");
Check(windowB.Save(genreFile) && windowA.Save(genreFile) && Settings.Load(genreFile).Genres is ["Jazz", "Punk"], "Entfernen im zweiten Fenster bleibt auch");
File.Delete(genreFile);

// Selbst gezeichnete Cover für Top-Listen und Genre-Mixe, Zuordnung wie in der Apple-App.
Check(MixCovers.Genre("Hip-Hop") is { Label: "Hip-Hop", Chart: null, Motif: MixMotif.Records, Top: 0xC98A12 }
    && MixCovers.Genre("hip hop").Motif == MixMotif.Records && MixCovers.Genre("R&B").Motif == MixMotif.Waves && MixCovers.Genre("Drum and Bass").Motif == MixMotif.Breakbeat,
    "Mix-Cover: Schreibweise des Genres spielt keine Rolle");
Check(MixCovers.Genre("Deutschrap").Motif == MixMotif.Stripes && MixCovers.Genre("Rap").Top == 0x5A4632 && MixCovers.Genre("Ami Rap").Top == 0x5A4632
    && MixCovers.Genre("Indie Pop").Motif == MixMotif.Bubbles && MixCovers.Genre("Melodic Techno").Motif == MixMotif.Tunnel, "Mix-Cover: selbst hinzugefügte Genres mit bekanntem Teil");
// q+u+e+r+b+e+e+t = 113+117+101+114+98+101+101+116 = 861, Rest 1.
Check(MixCovers.Genre("Querbeet") is { Motif: MixMotif.Bars, Top: 0x2F74DB, Bottom: 0x0B2147, Ink: 0xFFFFFF } && MixCovers.Genre("querbeet!").Top == 0x2F74DB
    && MixCovers.Genre("Rbx").Motif == MixMotif.Bars, "Mix-Cover: unbekannte Genres behalten ihre Farbe");
// Top-Listen nach der Windows-Region, dieselben Regeln wie in der Apple-App.
string[] ChartNames(string region) => ChartLists.For(region).Select(l => l.Service + ": " + l.Name).ToArray();
Check(ChartNames("DE").SequenceEqual(["Deezer: Top 100 Deutschland", "Deezer: Top 100 Global", "Spotify: Top 50 Deutschland",
        "YouTube Music: Top 100 Deutschland", "Spotify: Top 50 Global", "YouTube Music: Top 100 Global"])
    && ChartLists.For("DE").Select(l => l.Url).SequenceEqual(["https://www.deezer.com/playlist/1111143121", "https://www.deezer.com/playlist/3155776842",
        "https://open.spotify.com/playlist/37i9dQZEVXbJiZcmkrIHGU", "https://music.youtube.com/playlist?list=PL4fGSI1pDJn6KpOXlp0MH8qA9tngXaUJ-",
        "https://open.spotify.com/playlist/37i9dQZEVXbMDoHDwVN2tF", "https://music.youtube.com/playlist?list=PL4fGSI1pDJn6puJdseH2Rt9sMvt9E2M4i"]),
    "Top-Listen: Deutschland wie bisher, in dieser Reihenfolge");
Check(ChartNames("at").SequenceEqual(["Deezer: Top 100 Österreich", "Deezer: Top 100 Global", "Spotify: Top 50 Österreich",
        "YouTube Music: Top 100 Österreich", "Spotify: Top 50 Global", "YouTube Music: Top 100 Global"])
    && ChartLists.For("AT")[0].Url == "https://www.deezer.com/playlist/1313615765", "Top-Listen: Österreich, auch klein geschrieben");
Check(ChartNames("GR").SequenceEqual(["Deezer: Top 100 Global", "Spotify: Top 50 Griechenland", "Spotify: Top 50 Global", "YouTube Music: Top 100 Global"]),
    "Top-Listen: Was es für ein Land nicht gibt, fehlt");
Check(new[] { "XX", "", "001", "IV" }.All(region => ChartNames(region).SequenceEqual(["Deezer: Top 100 Global", "Spotify: Top 50 Global",
    "YouTube Music: Top 100 Global"])), "Top-Listen: unbekannte Region nur mit den weltweiten");
var countries = ChartLists.Countries.Values.ToArray();
var addresses = countries.SelectMany(c => ChartLists.For(c.Code).Where(l => l.Country != null)).Select(l => l.Url).ToArray();
Check(countries.Length == 84 && countries.All(c => c.Code.Length == 2 && c.Name.Length > 2 && c.Flag.Length is 2 or 3
        && ChartLists.For(c.Code).Any(l => l.Country == c))
    && countries.Select(c => c.Name).Distinct().Count() == 84 && addresses.Distinct().Count() == addresses.Length
    && addresses.All(url => OnlineLinks.Normalize(url) == url), "Top-Listen: 84 Länder, jede Adresse nur einmal");
Check(OnlineLinks.RowsFor("GR")[0].Lists.Select(l => l.Name).SequenceEqual(["Top 50 Griechenland", "Top 50 Global", "Top 100 Global"])
    && OnlineLinks.RowsFor("")[0].Lists.All(l => l.Country == null)
    && OnlineLinks.RowsFor("CH")[1].Lists.Any(l => l.Name == "Hot Hits Deutschland"), "Feste Auswahl: Top-Listen nach Land, der Rest überall gleich");
var austria = ChartLists.For("AT")[0];
Check(MixCovers.Chart(austria) is { Label: "Österreich", Chart: { Service: "Deezer", Count: 100, Local: true }, Motif: MixMotif.Flag, Flag: [0xED2939, 0xFFFFFF, 0xED2939] }
    && MixCovers.Chart(ChartLists.For("AT")[1]) is { Label: "Global", Motif: MixMotif.Globe, Flag: [] }, "Mix-Cover: Top 100");
Check(MixCovers.OfPlaylist("Top 100 Österreich", null) is { Label: "Österreich", Motif: MixMotif.Flag }
    && MixCovers.OfPlaylist("Top 100 Deutschland", "cover.jpg")?.Label == "Deutschland"
    && MixCovers.OfPlaylist("Top 100 Griechenland", null) == null && MixCovers.OfPlaylist("Top 100 Lieblinge", null) == null,
    "Mix-Cover: geladene Charts eines Landes mit seinen Bändern");
Check(new[] { ("Deezer", true), ("Spotify", true), ("YouTube Music", true), ("Deezer", false), ("Spotify", false), ("YouTube Music", false) }
        .Select(x => ChartLook.Of(x.Item1, x.Item2, 50)).Select(l => (l.Light, l.Strong, l.Dark)).SequenceEqual([(0xC8102E, 0x6E0A18, 0x140609),
        (0xFF4D7D, 0xC2185B, 0x3B0A3F), (0xFF9A2E, 0xE23B2E, 0x4A0711), (0x22C1F1, 0x2457D6, 0x0B0F3D), (0x8B6CFF, 0x4B37C9, 0x140B42), (0x23D3A8, 0x0E7C93, 0x06203A)]),
    "Top-Listen: je Dienst und Land eigene Farben");
{
    var look = ChartLook.Of("Spotify", true, 50);
    var picture = look.Gradient(64);
    // Farbe an einer Stelle, mit etwas Spiel: Der Punkt liegt einen halben Bildpunkt neben der Ecke.
    bool Near(int x, int y, int color) => Math.Abs(picture[(y * 64 + x) * 4 + 2] - (color >> 16)) < 8
        && Math.Abs(picture[(y * 64 + x) * 4 + 1] - (color >> 8 & 255)) < 8 && Math.Abs(picture[(y * 64 + x) * 4] - (color & 255)) < 8;
    Check(Enumerable.Range(0, 64 * 64).All(i => picture[i * 4 + 3] == 255) && Near(63, 0, look.Light) && Near(0, 63, look.Dark)
        && Near(0, 0, look.Strong) && Near(63, 63, look.Strong), "Top-Listen: Verlauf ohne Lücken, hell oben rechts, dunkel unten links");
}
Check(MixCovers.OfPlaylist("Top 100 Global", "cover.jpg")?.Motif == MixMotif.Globe && MixCovers.OfPlaylist("Pop-Mix · 28.12.", "") is { Label: "Pop", Motif: MixMotif.Bubbles }
    && MixCovers.OfPlaylist("Hip-Hop-Mix · 01.03", null)?.Label == "Hip-Hop" && MixCovers.OfPlaylist("Pop-Mix · 28.12.", "cover.jpg") == null
    && MixCovers.OfPlaylist("Pop-Mix", "") == null && MixCovers.OfPlaylist("Meine Top 100", "") == null, "Mix-Cover: geladene Playlists, eigene Bilder bleiben");

// Offline-Playlists aktuell halten, „Zuletzt gehört“, Suchverlauf und Daten sparen.
{
    var folder = Path.Combine(Path.GetTempPath(), "jc-merken-" + Guid.NewGuid().ToString("N"));
    try
    {
        var account = new Session("https://music.example.test/", "srv", "anna", "token");
        var copies = new Offline(account, folder);
        var a = new Track("a", "Eins", "Band", "Album", 100, false) { Codec = "MP3", File = "Band/Eins.mp3" };
        var b = a with { Id = "b", Title = "Zwei" };
        var c = a with { Id = "c", Title = "Drei" };
        var fromWeb = a with { Id = "netz", Video = new MusicVideo("Eins", "Band", 100, "v") };
        (string, IEnumerable<Track>)[] lists = [("Fahrt", [a, b, fromWeb]), ("Abend", [b, c])];
        Check(copies.Missing(lists, new HashSet<string>()).Length == 0 && copies.Marked().Lists.Count == 0, "Offline: ohne Haken wird nichts nachgeladen");
        copies.Change(m => m.Lists.Add("Fahrt"));
        Check(copies.Missing(lists, new HashSet<string>()).Select(t => t.Id).SequenceEqual(["a", "b"]),
            "Offline: es fehlt, was in der gemerkten Playlist steht und in der Mediathek liegt");
        copies.Change(m => m.Lists.Add("Abend"));
        copies.Change(m => m.Removed.Add("a"));
        Check(copies.Missing(lists, new HashSet<string> { "c" }).Select(t => t.Id).SequenceEqual(["b"]),
            "Offline: selbst Entferntes und Fehlgeschlagenes bleibt weg, Doppeltes zählt einmal");
        var again = new Offline(account, folder).Marked();
        Check(again.Lists.SetEquals(["Fahrt", "Abend"]) && again.Removed.SetEquals(["a"]) && copies.Size() == 0 && !copies.Any
            && new Offline(account with { User = "ben" }, folder).Marked().Lists.Count == 0, "Offline: Haken bleiben je Konto und zählen nicht als Speicher");
        var markFile = Directory.GetFiles(copies.Folder).Single();
        Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(markFile)).Contains("Fahrt"), "Offline: Merkliste liegt versiegelt");
        copies.Change(m => { m.Lists.Clear(); m.Removed.Clear(); });
        Check(!File.Exists(markFile), "Offline: leere Merkliste verschwindet");

        var file = Memory.File(folder, "Recent", "srv", "anna");
        Check(file != Memory.File(folder, "Recent", "srv", "ben") && file != Memory.File(folder, "Recent", "anders", "anna")
            && file != Memory.File(folder, "Searches", "srv", "anna") && !Path.GetFileName(file).Contains("anna"), "Gemerktes je Server und Benutzer");
        var recent = new List<RecentSong>();
        Listened.Add(recent, a);
        Listened.Add(recent, b);
        Listened.Add(recent, a);
        Check(recent.Select(x => x.Id).SequenceEqual(["a", "b"]), "Zuletzt gehört: nochmal Gehörtes rückt nach vorn");
        Memory.Save(file, recent);
        Check(Memory.Load<RecentSong>(file).SequenceEqual(recent), "Zuletzt gehört übersteht einen Neustart");
        var found = Listened.Find(recent, [a, b, c], out var renamed);
        Check(found.Select(t => t.Id).SequenceEqual(["a", "b"]) && !renamed, "Zuletzt gehört: bekannte Kennungen");
        // Der Server hat neue Kennungen vergeben, und „a“ meint jetzt ein anderes Lied.
        Track[] rescanned = [a with { Id = "a2" }, b with { Id = "b2" }, c with { Id = "a", Title = "Fremd", Artist = "Sonstwer" }];
        found = Listened.Find(recent, rescanned, out renamed);
        Check(found.Select(t => t.Id).SequenceEqual(["a2", "b2"]) && renamed && recent.Select(x => x.Id).SequenceEqual(["a2", "b2"]),
            "Zuletzt gehört: nach neuen Kennungen über Titel, Künstler und Album wiedergefunden");
        found = Listened.Find(recent, [a with { Id = "a2", Title = "Eins (2024)" }], out renamed);
        Check(found.Single().Title == "Eins (2024)" && renamed && recent[0].Title == "Eins (2024)" && recent.Count == 2,
            "Zuletzt gehört: umbenannter Titel bleibt, Fehlendes wird nur nicht gezeigt");
        var passing = new Dictionary<string, Track> { ["netz"] = fromWeb };
        Listened.Add(recent, fromWeb);
        Check(Listened.Find(recent, [], out _, passing).Single().Id == "netz", "Zuletzt gehört: Titel aus dem Netz in derselben Sitzung");
        var fern = new CatalogEntry(JsonDocument.Parse("""{"song_id":"abcdefghijk","name":"Fern","artists":["Wer","Gast"],"duration":200,"cover_url":"https://bild.invalid/c.jpg"}""").RootElement).ToTrack();
        var fernList = new List<RecentSong>();
        Listened.Add(fernList, fern);
        Memory.Save(file, fernList);
        var fernFound = Listened.Find(Memory.Load<RecentSong>(file), [a], out _);
        Check(fernFound is [{ Id: "stream-abcdefghijk", Artist: "Wer, Gast", Duration: 200, CoverUrl: "https://bild.invalid/c.jpg", Stream: not null }]
            && Downtify.VideoIdOf(fernFound[0].Stream!) == "abcdefghijk", "Zuletzt gehört: gestreamte Titel bleiben abspielbar");
        var fernOwn = a with { Id = "z", Title = "Fern", Artist = "Wer, Gast" };
        Check(Listened.Find(fernList, [fernOwn], out _) is [{ Id: "z", Stream: null }], "Zuletzt gehört: Gestreamtes aus der Mediathek nehmen, sobald es dort liegt");
        static JsonElement Played(string at, string client, string track, string title) => JsonDocument.Parse(
            "{\"at\":\"" + at + "\",\"client\":\"" + client + "\",\"detail\":{\"track\":{\"track_id\":\"" + track + "\",\"title\":\"" + title + "\",\"artist\":\"Wer\",\"duration\":200}}}").RootElement;
        var streams = SharedRecent.Streamed([
            Played("2027-01-02T10:05:00+00:00", "PC", "stream-neu", "Neu"),
            Played("2027-01-02T10:04:40+00:00", "PC", "stream-weg", "Übersprungen"),
            Played("2027-01-02T10:04:30+00:00", "iPhone", "stream-da", "Nebenher"),
            Played("2027-01-02T10:03:00+00:00", "PC", "t1", "Eigener"),
            Played("2027-01-02T10:02:50+00:00", "PC", "stream-kurz", "Kurz"),
            Played("2027-01-02T10:02:00+00:00", "PC", "stream-alt", "Alt"),
            Played("2027-01-02T10:01:00+00:00", "PC", "stream-alt2", "Alt")]);
        Check(streams.Select(s => s.Id).SequenceEqual(["stream-neu", "stream-da", "stream-alt"])
            && streams[0] is { At.Hour: 10, At.Minute: 5, Duration: 200 } && streams[0].At!.Value.Kind == DateTimeKind.Utc,
            "Wiedergabeprotokoll: nur Gestreamtes, nicht Übersprungenes, jedes Lied einmal");
        for (var i = 0; i < Listened.Limit + 5; i++) Listened.Add(recent, a with { Id = "n" + i, Title = "Nr. " + i });
        Check(recent.Count == Listened.Limit, "Zuletzt gehört ist begrenzt");
        Memory.Save(file, new List<RecentSong>());
        Check(!File.Exists(file) && Memory.Load<RecentSong>(file).Count == 0, "Leeres Gedächtnis löscht die Datei");
        // „Zuletzt gehört“ auf allen Geräten gleich.
        var lunchtime = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var timed = new List<RecentSong>();
        Listened.Add(timed, a, lunchtime);
        timed[0] = timed[0] with { CountedAt = lunchtime };
        Listened.Add(timed, b, lunchtime.AddMinutes(1));
        Listened.Add(timed, a, lunchtime.AddMinutes(2));
        Check(timed[0] is { Id: "a" } && timed[0].At == lunchtime.AddMinutes(2) && timed[0].CountedAt == lunchtime && timed[1].CountedAt == null,
            "Gleichstand: erneutes Anspielen behält das gezählte Mal");
        Listened.Find(timed, [a with { Id = "a3" }, b], out _);
        Check(timed[0] is { Id: "a3" } && timed[0].At == lunchtime.AddMinutes(2) && timed[0].CountedAt == lunchtime,
            "Gleichstand: neue Kennungen behalten die Zeitpunkte");
        RecentSong Heard(string id, string title, double minute) => new(id, title, "Band", "Album", lunchtime.AddMinutes(minute));
        RecentSong[] listed = [Heard("s1", "Eins", 5), Heard("s2", "Zwei", 3)];
        RecentSong[] here = [Heard("s3", "Drei", 9), Heard("s4", "Vier", 8), Heard("s2", "ZWEI", 7) with { CountedAt = lunchtime.AddMinutes(4) },
            Heard("s5", "Fünf", 6) with { CountedAt = lunchtime.AddMinutes(1) }];
        var merged = SharedRecent.Merge(listed, here, s => s.Id == "s3", null);
        Check(merged.Select(s => s.Id).SequenceEqual(["s3", "s1", "s2", "s5"]) && merged[2].At == lunchtime.AddMinutes(4),
            "Gleichstand: Übersprungenes fehlt, Gezähltes mit seinem Zeitpunkt, der laufende Titel vorn, Doppelte einmal");
        Check(SharedRecent.Merge(listed, here, _ => true, null).Select(s => s.Id).SequenceEqual(["s3", "s4", "s2", "s5", "s1"]),
            "Gleichstand: ohne Melden zählt alles Eigene");
        Check(SharedRecent.Merge(listed, here, s => s.Id == "s3", lunchtime.AddMinutes(4)).Select(s => s.Id).SequenceEqual(["s3", "s1"]),
            "Gleichstand: nach dem Leeren nur Neueres");
        Check(SharedRecent.Merge([], [new RecentSong("alt", "Alt", "Band", "")], _ => true, null).Length == 1
            && SharedRecent.Merge([], [new RecentSong("alt", "Alt", "Band", "")], _ => true, lunchtime).Length == 0,
            "Gleichstand: Einträge ohne Zeitpunkt gelten als alt");
        Check(SharedRecent.Newest(Enumerable.Range(0, 80).Select(i => Heard("n" + i, "Nr. " + i, i))) is { Length: 60 } cut && cut[0].Id == "n79",
            "Gleichstand: höchstens 60, neueste zuerst");

        var syncFile = Memory.File(folder, "RecentSync", "srv", "anna");
        var stored = new RecentSync { Access = new("anna", "salz", "pruefwert", "geraet"), Devices = ["geraet"], Songs = listed, Cleared = lunchtime };
        RecentSync.Save(syncFile, stored);
        var reread = RecentSync.Load(syncFile);
        Check(reread.Access == stored.Access && reread.Devices.SequenceEqual(stored.Devices) && reread.Songs!.SequenceEqual(listed)
            && reread.Cleared == lunchtime && reread.Cleared.Value.Kind == DateTimeKind.Utc && !reread.Refused,
            "Gleichstand: Zugang und Liste überstehen einen Neustart");
        Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(syncFile)).Contains("pruefwert"), "Gleichstand: der Prüfwert liegt versiegelt");
        Check(RecentSync.Load(syncFile + ".fehlt") is { Access: null, Songs: null, Devices.Length: 0 }, "Gleichstand: ohne Datei leer");

        var searches = new List<string>();
        Check(!Searches.Add(searches, "  ") && !Searches.Add(searches, null) && Searches.Add(searches, " Muse ") && !Searches.Add(searches, "Muse"),
            "Suchverlauf: Leeres und Gleiches ändert nichts");
        for (var i = 1; i <= 9; i++) Searches.Add(searches, "Begriff " + i);
        Searches.Add(searches, "begriff 3");
        Check(searches.Count == 8 && searches[0] == "begriff 3" && searches.Count(x => x.EndsWith('3')) == 1 && !searches.Contains("Muse"),
            "Suchverlauf: die letzten acht, ohne Doppelte");

        Check(Thrift.Large(a with { Codec = "FLAC" }) && Thrift.Large(a with { Codec = null, File = "x/y.AIFF" }) && Thrift.Large(a with { Bitrate = 320_000 })
            && !Thrift.Large(a with { Bitrate = 256_000 }) && !Thrift.Large(a with { Bitrate = 281_000 }) && !Thrift.Large(a),
            "Daten sparen: nur verlustfrei oder über 281 kbit/s");
    }
    finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}

// „Zuletzt gehört“ vom Server holen, eigenen Zugang anlegen und abmelden.
{
    const string word = "neu&geheim";
    var queried = new List<string>();
    var plays = 2;
    var silent = false;
    string Stamp(int minutes) => silent ? "" : new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddMinutes(minutes).ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'");
    string Ok(string content) => "{\"subsonic-response\":{\"status\":\"ok\"," + content + "}}";
    // 20 Alben mit je fünf Titeln, das erste zuletzt gehört.
    var shelf = new Routes(url =>
    {
        var uri = new Uri(url);
        if (!uri.AbsolutePath.StartsWith("/rest/")) return null;
        var method = uri.AbsolutePath[6..];
        lock (queried) queried.Add(method);
        if (method == "getAlbumList2")
            return Ok("\"albumList2\":{\"album\":[" + string.Join(",", Enumerable.Range(0, 20).Select(n =>
                "{\"id\":\"al" + n + "\",\"playCount\":" + (n == 0 ? plays : 1) + ",\"played\":\"" + Stamp(1000 - n * 10) + "\"}")) + "]}");
        var id = System.Text.RegularExpressions.Regex.Match(uri.Query, "[?&]id=al([0-9]+)").Groups[1].Value;
        var album = int.Parse(id);
        return Ok("\"album\":{\"song\":[" + string.Join(",", Enumerable.Range(0, 5).Select(k =>
            "{\"id\":\"t" + album + "-" + k + "\",\"title\":\"Titel " + album + "/" + k + "\",\"artist\":\"Band\",\"album\":\"A" + album + "\",\"played\":\"" + Stamp(1000 - album * 10 - k) + "\"}")) + "]}");
    });
    var cache = new Dictionary<string, (string Stamp, RecentSong[] Songs)>();
    using var source = new Subsonic(new Uri("https://regal.invalid/"), "anna", "t", "s", shelf, _ => Task.CompletedTask) { SignedIn = true };
    var heard = await source.Recent(cache, default);
    Check(heard is { Length: 60 } && heard[0].Id == "t0-0" && heard[59].Id == "t11-4" && heard[0].At is { Kind: DateTimeKind.Utc, Hour: 4, Day: 2 }
        && queried.Count(m => m == "getAlbum") == 12, "Gleichstand: holt nur so viele Alben, wie für 60 Titel nötig sind");
    queried.Clear();
    Check((await source.Recent(cache, default))!.SequenceEqual(heard!) && queried.SequenceEqual(["getAlbumList2"]), "Gleichstand: Unverändertes wird nicht neu geholt");
    queried.Clear(); plays = 3;
    await source.Recent(cache, default);
    Check(queried.SequenceEqual(["getAlbumList2", "getAlbum"]), "Gleichstand: nur das neu gehörte Album wird geholt");
    silent = true;
    Check(await source.Recent(new Dictionary<string, (string, RecentSong[])>(), default) == null, "Gleichstand: ohne Zeitpunkte nicht abgleichbar");

    var on = true;
    var calls = new List<string>();
    var house = new Recording();
    var account = new Session("https://demo.invalid/", "s", "anna", "key", "web-1", "user");
    var made = new Routes(url =>
    {
        var path = new Uri(url).AbsolutePath;
        if (path.EndsWith("/api/server/info")) return """{"product":"Downtify","api_version":1,"server_id":"s"}""";
        return null;
    });
    using var client = new Downtify("https://demo.invalid/", house);
    house.Body = """{"product":"Downtify","api_version":1,"server_id":"s","enabled":false}""";
    await client.ConnectAsync("", "", null, account, default);
    house.Asked.Clear();
    Check(await client.CreateRecentAccess("PC · Zuletzt gehört", default) == null && house.Asked is [var only] && only.StartsWith("GET /api/auth/subsonic"),
        "Gleichstand: ohne Subsonic am Server entsteht kein Zugang");
    house.Body = """{"enabled":true,"username":"anna","password":"neu&geheim","device":{"id":"d 1"}}""";
    house.Asked.Clear();
    var access = await client.CreateRecentAccess("PC · Zuletzt gehört", default);
    Check(access is { User: "anna", Device: "d 1" } && access.Salt.Length == 32
        && access.Token == Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(word + access.Salt)))
        && house.Asked.Count == 2 && house.Asked[1].StartsWith("POST /api/auth/subsonic {\"name\":") && !string.Join(" ", house.Asked).Contains(word),
        "Gleichstand: gemerkt wird nur der Prüfwert, nicht das Passwort");
    house.Asked.Clear();
    var gone = await client.Release(["d 1", "weg", "fest"]);
    Check(gone.Length == 3 && house.Asked[0].StartsWith("DELETE /api/auth/devices/d%201"), "Gleichstand: Zugänge abmelden");
    house.Status = path => path.EndsWith("/weg") ? HttpStatusCode.NotFound : path.EndsWith("/fest") ? HttpStatusCode.InternalServerError : HttpStatusCode.OK;
    Check((await client.Release(["d1", "weg", "fest"])).SequenceEqual(["d1", "weg"]), "Gleichstand: was der Server behält, bleibt zum Abmelden vorgemerkt");
    house.Status = null;
    client.ForgetWeb();
    house.Asked.Clear();
    Check((await client.Release(["d1"])).Length == 0 && house.Asked.Count == 0, "Gleichstand: ohne Web-Sitzung wird nichts geschickt");
}
// Gesperrte Künstler, Künstlerfoto, Versatz und die kleine Fassung.
{
    Check(Downtify.ArtistKey("  AC/DC. ") == "acdc" && Downtify.ArtistKey("Die   Ärzte") == "die ärzte" && Downtify.ArtistKey("GROẞ") == "gross",
        "Gesperrte Künstler: Namen wie beim Server verglichen");
    var server = new Recording();
    using var client = new Downtify("https://demo.invalid/", server);
    server.Body = """[{"name":"AC/DC","blocked_at":"2026-01-01"},{"name":""},null]""";
    Check((await client.Blocked(default)).Single() is { Name: "AC/DC", Key: "acdc" }, "Gesperrte Künstler lesen");
    server.Body = "{}";
    await client.Block("Ärger & Co", default);
    await client.Unblock("Ärger & Co", default);
    Check(server.Asked is [_, "POST /api/discover/blocked {\"name\":\"\\u00C4rger \\u0026 Co\"}", "DELETE /api/discover/blocked?name=%C3%84rger%20%26%20Co "],
        "Künstler sperren und freigeben");
    server.Asked.Clear();
    server.Body = """{"Band":{"photo_url":"/downloads/.art/x.jpg","photo_version":7},"Ohne":{"photo_url":null,"photo_version":0}}""";
    var photos = await client.ArtistPhotos(Enumerable.Range(0, 301).Select(i => "K" + i).ToArray(), default);
    Check(server.Asked.Count == 2 && photos.Single() is { Key: "Band", Value: { Url: "/downloads/.art/x.jpg", Version: 7 } },
        "Künstlerfotos gebündelt, nur gespeicherte");
    server.Asked.Clear();
    server.Body = """[{"source":"deezer","name":"Band","image_url":"https://example.test/a.jpg"},{"source":"x","name":"y","image_url":"http://example.test/b.jpg"}]""";
    var choice = (await client.ArtistPhotoChoices("Band", default)).Single();
    server.Body = "{}";
    await client.SetArtistPhoto("Band", choice, default);
    await client.UploadArtistPhoto("Band", [1, 2, 3], "image/png", default);
    await client.ResetArtistPhoto("Band", default);
    await client.ShiftLyrics("Band/Eins.mp3", -1500, default);
    Check(server.Asked[1].StartsWith("POST /api/artists/art/from_url ") && server.Asked[1].Contains("\"kind\":\"photo\"") && server.Asked[1].Contains("\"source\":\"deezer\"")
        && server.Asked[2].StartsWith("POST /api/artists/art/upload?name=Band&kind=photo ") && server.Asked[3].StartsWith("DELETE /api/artists/art?name=Band&kind=photo ")
        && server.Asked[4] == "POST /api/library/lyrics/offset {\"file\":\"Band/Eins.mp3\",\"offset_ms\":-1500}",
        "Künstlerfoto setzen, hochladen, zurücksetzen und Versatz speichern");

    server.Asked.Clear();
    var flac = new Track("t1", "Eins", "Band", "Album", 100, false) { Codec = "FLAC" };
    server.Body = """{"urls":["/api/v1/tracks/t1/stream?format=aac&bitrate=256&sig=1"]}""";
    var small = await client.CompactAsync(flac, default);
    Check(small?.PathAndQuery.Contains("format=aac&bitrate=256") == true && server.Asked[0].StartsWith("POST /api/v1/sign ")
        && server.Asked[0].Contains("\"format\":\"aac\"") && server.Asked[1].StartsWith("GET /api/v1/tracks/t1/stream?format=aac"),
        "Daten sparen: signierte AAC-Fassung");
    server.Status = url => url.Contains("/stream") ? HttpStatusCode.NotImplemented : HttpStatusCode.OK;
    Check(await client.CompactAsync(flac, default) == null, "Daten sparen: ohne Umwandlung bleibt das Original");
    server.Status = null;
    server.Asked.Clear();
    server.Body = "abc";
    await client.AudioAsync(flac, default, compact: true);
    Check(server.Asked.Single().StartsWith("GET /api/v1/tracks/t1/stream?format=aac&bitrate=256 "), "Daten sparen auch ohne signierte Adressen");
}

// „Auf dem iPhone mitzeigen“: Kopplung, Verschlüsselung und wann gemeldet wird.
{
    var keys = PushKeys.Of("ABCDEFGHJKLMNPQR");
    Check(keys.Channel == "242a9e87ef873b33921ef267ce42555a"
        && keys.Auth == "2d0a25ab80644d9ca84048a9ffb3b4cc4f38cf17c63c878ec58fcb617ee86c35"
        && Convert.ToHexStringLower(keys.Key) == "cf10f1713ee042e72eaad5b184247abd0548f74b840cc3457d8a5a53dc9295b0", "Push: Testvektor aus dem Code");
    Check(PhonePush.IsCode("ABCDEFGHJKLMNPQR") && PhonePush.IsCode("23456789STUVWXYZ") && !PhonePush.IsCode("ABCDEFGHJKLMNPQ")
        && !PhonePush.IsCode("ABCDEFGHJKLMNPQRS") && !PhonePush.IsCode("ABCDEFGHJKLMNPQ0") && !PhonePush.IsCode("ABCDEFGHIKLMNPQR")
        && !PhonePush.IsCode("abcdefghjklmnpqr") && !PhonePush.IsCode(null), "Push: nur 16 Zeichen aus dem Alphabet sind ein Code");
    var pushOrder = ServerEvent.Parse("""{"type":"playback_command","player":"d:x.jcp","action":"load","queue":{"items":[{"track_id":"jellycloud-pair","title":"ABCDEFGHJKLMNPQR"}],"index":0}}"""u8.ToArray())!;
    Check(PhonePush.IsPairing(pushOrder.Queue!) && pushOrder.Queue![0].Title == "ABCDEFGHJKLMNPQR" && pushOrder.IsFor(new Settings { PlayerId = "x" }.Player)
        && !PhonePush.IsPairing([new("t1", "Lied")]) && !PhonePush.IsPairing([]), "Push: die Kopplung wird als solche erkannt");
    Check(new Settings { PlayerId = "x" }.Player == "x.jcp" && !System.Text.Json.JsonSerializer.Serialize(new Settings()).Contains("\"Player\""),
        "Push: Player-Kennung mit Endung, gespeichert bleibt die Grundkennung");

    System.Text.Json.JsonElement Open(byte[] body)
    {
        var sealedBytes = Convert.FromBase64String(System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("sealed").GetString()!);
        var plain = new byte[sealedBytes.Length - 28];
        using var aes = new System.Security.Cryptography.AesGcm(keys.Key, 16);
        aes.Decrypt(sealedBytes.AsSpan(0, 12), sealedBytes.AsSpan(12, plain.Length), sealedBytes.AsSpan(12 + plain.Length), plain);
        return System.Text.Json.JsonDocument.Parse(plain).RootElement;
    }
    var playing = new PushState("playing", "t1", "Wellen „live“", "Studio Nord", 7.04, 24);
    var body = PhonePush.Body(keys, "x.jcp", playing, "d:x.jcp", "Windows · KI-WIN · Jellycloud");
    var json = System.Text.Json.JsonDocument.Parse(body).RootElement;
    var secret = Open(body);
    Check(json.GetProperty("source").GetString() == "x.jcp" && json.GetProperty("state").GetString() == "playing"
        && json.GetProperty("position").GetDouble() == 7 && json.GetProperty("duration").GetDouble() == 24
        && secret.GetProperty("s").GetString() == "d:x.jcp" && secret.GetProperty("d").GetString() == "Windows · KI-WIN"
        && secret.GetProperty("t").GetString() == "Wellen „live“" && secret.GetProperty("a").GetString() == "Studio Nord"
        && !System.Text.Encoding.UTF8.GetString(body).Contains("Wellen"), "Push: Meldung mit versiegeltem Titel, Künstler und Gerät");
    Check(!PhonePush.Body(keys, "x.jcp", playing, "", "PC").SequenceEqual(PhonePush.Body(keys, "x.jcp", playing, "", "PC")), "Push: jede Meldung mit neuer Nonce");
    Check(System.Text.Encoding.UTF8.GetString(PhonePush.Body(keys, "x.jcp", PushState.Stopped, "s", "PC")) == """{"source":"x.jcp","state":"stopped"}""",
        "Push: „gestoppt“ nur mit Quelle und Zustand");
    var pushFar = System.Text.Json.JsonDocument.Parse(PhonePush.Body(keys, "x", playing with { Position = -3, Duration = 1e9 }, "", "PC")).RootElement;
    Check(pushFar.GetProperty("position").GetDouble() == 0 && pushFar.GetProperty("duration").GetDouble() == 86400, "Push: Zeiten zwischen 0 und 86400");
    var longest = new[] { string.Concat(Enumerable.Repeat("🎵", 300)), new string('漢', 300), new string('\u0001', 300), "x" + string.Concat(Enumerable.Repeat("🎵", 300)) };
    Check(longest.All(text => PhonePush.Body(keys, new string('p', 99), playing with { Title = text, Artist = text }, new string('s', 120), text) is var big
            && big.Length <= 4096 && Open(big).GetProperty("t").GetString()!.Length is >= 100 and <= 200)
        && Open(PhonePush.Body(keys, "x", playing with { Title = new string('漢', 300) }, "", "PC")).GetProperty("t").GetString()!.Length == 200, "Push: auch lange Namen bleiben unter 4096 Byte");

    var start = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    var pushPace = new PushPace();
    bool pushDue(PushState now, double at) => pushPace.Due(now, start.AddSeconds(at));
    var pushSong = new PushState("playing", "a", "A", "B", 0, 200);
    Check(!pushDue(PushState.Stopped, 0) && pushPace.Idle && pushDue(pushSong, 1) && !pushPace.Idle, "Push: ohne Wiedergabe nichts, der Start gleich");
    Check(!pushDue(pushSong with { Position = 2 }, 3) && !pushDue(pushSong with { Position = 99 }, 100) && pushDue(pushSong with { Position = 300 }, 301),
        "Push: beim Spielen ein Lebenszeichen alle 300 Sekunden");
    Check(!pushDue(pushSong with { Position = 309 }, 303) && pushDue(pushSong with { Position = 310 }, 303), "Push: kurz danach erst ab 8 Sekunden Sprung");
    Check(!pushDue(pushSong with { Position = 322.5 }, 313) && pushDue(pushSong with { Position = 323.5 }, 313) && pushDue(pushSong with { Position = 10 }, 320),
        "Push: sonst ab 3 Sekunden Sprung, auch zurück");
    var paused = pushSong with { State = "paused", Position = 12 };
    Check(pushDue(paused, 322) && !pushDue(paused, 1000) && pushDue(paused with { Position = 16 }, 1001), "Push: pausiert ohne Lebenszeichen, ein Sprung zählt");
    Check(pushDue(pushSong with { Track = "b", Position = 0 }, 1002) && !pushDue(pushSong with { Track = "b", Position = 1 }, 1003), "Push: Titelwechsel gleich");
    var loadingSong = pushSong with { Track = "c", Position = 30, Loading = true };
    Check(pushDue(loadingSong, 1010) && !pushDue(loadingSong, 1016) && !pushDue(loadingSong, 1040) && pushDue(loadingSong with { Loading = false, Position = 31 }, 1050)
        && !pushDue(loadingSong with { Loading = false, Position = 33 }, 1052), "Push: Laden zählt als Spielen, danach stimmt die Stelle wieder");
    Check(pushDue(loadingSong with { Loading = false, Position = 36, Duration = 250 }, 1055), "Push: eine erst jetzt bekannte Länge geht nach");
    Check(pushDue(PushState.Stopped, 1060) && !pushDue(PushState.Stopped, 2000) && pushPace.Idle, "Push: „gestoppt“ einmal");

    // Kennung, Cover und Lautstärke für die System-Steuerung des iPhones.
    var art = "https://i.ytimg.com/vi/abc/hq.jpg";
    var streamed = playing with { Id = "stream-dQw4w9WgXcQ", Cover = art, Volume = 0.456 };
    var box = Open(PhonePush.Body(keys, "x", streamed, "s", "PC"));
    Check(box.GetProperty("i").GetString() == "stream-dQw4w9WgXcQ" && box.GetProperty("c").GetString() == art && box.GetProperty("v").GetDouble() == 0.46,
        "Push: Kennung, Cover und Lautstärke stehen im versiegelten Teil");
    var own = Open(PhonePush.Body(keys, "x", streamed with { Id = "t1" }, "s", "PC"));
    var bare = Open(PhonePush.Body(keys, "x", playing, "s", "PC"));
    Check(own.GetProperty("i").GetString() == "t1" && !own.TryGetProperty("c", out _) && !bare.TryGetProperty("i", out _) && !bare.TryGetProperty("v", out _) && !bare.TryGetProperty("c", out _),
        "Push: ein Cover nur bei gestreamten Titeln, Fehlendes bleibt weg");
    Check(!Open(PhonePush.Body(keys, "x", streamed with { Cover = "https://a.invalid/" + new string('a', 1000) }, "s", "PC")).TryGetProperty("c", out _)
        && !Open(PhonePush.Body(keys, "x", streamed with { Cover = "http://a.invalid/x.jpg" }, "s", "PC")).TryGetProperty("c", out _)
        && !Open(PhonePush.Body(keys, "x", streamed with { Id = "stream-" + new string('a', 400) }, "s", "PC")).TryGetProperty("i", out _),
        "Push: zu lange Adressen und Kennungen bleiben weg");
    var wide = streamed with { Title = new string('漢', 300), Artist = new string('漢', 300), Cover = "https://a.invalid/" + new string('a', 960) };
    var heavy = string.Concat(Enumerable.Repeat("🎵", 300));
    Check(new[] { wide, wide with { Title = heavy, Artist = heavy } }.All(state => PhonePush.Body(keys, new string('p', 99), state, new string('s', 200), new string('漢', 64)) is var big
        && big.Length <= 4096 && Open(big).GetProperty("t").GetString()!.Length >= 20), "Push: auch mit langem Cover unter 4096 Byte");
    var volumePace = new PushPace();
    var turnedUp = new PushState("playing", "a", "A", "B", 10, 200, Volume: 0.5);
    Check(volumePace.Due(turnedUp, start) && !volumePace.Due(turnedUp with { Position = 11, Volume = 0.52 }, start.AddSeconds(1))
        && volumePace.Due(turnedUp with { Position = 12, Volume = 0.55 }, start.AddSeconds(2)) && volumePace.Due(turnedUp with { Position = 13, Volume = 0 }, start.AddSeconds(3))
        && !volumePace.Due(turnedUp with { Position = 14, Volume = 0 }, start.AddSeconds(4)), "Push: eine um 5 % andere Lautstärke meldet sich");

    // „Zuletzt gehört“, während ein anderes Gerät spielt.
    var elsewhere = new HeardElsewhere();
    var farSong = new RemoteSong("t1", "A", "B", Duration: 200);
    Check(elsewhere.Changed("ios", farSong, false, 0) && !elsewhere.Changed("ios", farSong, false, 5) && !elsewhere.Changed("ios", farSong, false, 99),
        "Anderes Gerät: neuer Titel zählt, die Stelle allein nicht");
    Check(elsewhere.Changed("ios", farSong, true, 99) && !elsewhere.Changed("ios", farSong, true, 99) && elsewhere.Changed("ios", farSong, false, 99),
        "Anderes Gerät: Wechsel zwischen Spielen und Pause zählt");
    Check(elsewhere.Changed("ios", farSong, false, 100) && !elsewhere.Changed("ios", farSong, false, 101) && !elsewhere.Changed("ios", farSong, false, 199),
        "Anderes Gerät: die halbe Länge zählt einmal");
    Check(!elsewhere.Changed("ios", farSong, false, 1) && elsewhere.Changed("ios", farSong, false, 120), "Anderes Gerät: von vorn zählt die Schwelle wieder");
    var longOne = new RemoteSong("t2", "C", Duration: 3600);
    Check(elsewhere.Changed("ios", longOne, false, 0) && !elsewhere.Changed("ios", longOne, false, 239) && elsewhere.Changed("ios", longOne, false, 240),
        "Anderes Gerät: bei langen Titeln reichen vier Minuten");
    Check(elsewhere.Changed("tv", farSong, false, 10) && elsewhere.Stopped("tv") && !elsewhere.Stopped("tv") && !elsewhere.Stopped("unbekannt"),
        "Anderes Gerät: Aufhören zählt, wenn es gespielt hat");

    // Englische Zustände vom Server.
    Check(ServerWords.Cookies("valid") == "Angemeldet" && ServerWords.Cookies("signed_out").StartsWith("Abgemeldet.") && ServerWords.Cookies("no_account") == "Kein Konto in der Datei"
        && ServerWords.Cookies("error") == "Prüfung fehlgeschlagen" && ServerWords.Cookies("unknown") == "Noch nicht geprüft" && ServerWords.Cookies("") == "Noch nicht geprüft",
        "Server: Cookie-Zustände auf Deutsch");
    Check(ServerWords.Step("broken_read") == "Titel werden geprüft" && ServerWords.Step("Reading the library") == "Bibliothek wird gelesen"
        && ServerWords.Step("Searching Soulseek for 1,204 files") == "Sucht 1204 Dateien bei Soulseek"
        && ServerWords.Step("Checking files of unknown source (3/10)") == "Dateien unbekannter Herkunft werden geprüft: 3 von 10"
        && ServerWords.Step("Something new") == "" && ServerWords.Step("") == "", "Server: Arbeitsschritte auf Deutsch, Unbekanntes bleibt weg");
    Check(ServerWords.Check("connection", "reachable", "ok", "") == "✓ Verbindung: Erreichbar" && ServerWords.Check("auth", "bad_key", "fail", "") == "• Anmeldung: Der API-Schlüssel wurde abgelehnt"
        && ServerWords.Check("folder", "ok", "ok", "/music") == "✓ Ordner: Lesbar: /music" && ServerWords.Check("neu", "neu", "warn", "x") == "• Prüfung: Fehlgeschlagen",
        "Server: Verbindungstest auf Deutsch");
    Check(ServerWords.Trash("trashed") == "" && ServerWords.Trash("restore_pending") == "Wird wiederhergestellt" && ServerWords.Broken("damaged") == "Beschädigt",
        "Server: Papierkorb und defekte Dateien auf Deutsch");
    pushPace.Missed();
    Check(pushDue(PushState.Stopped, 2001) && !pushDue(PushState.Stopped, 2002), "Push: nach einem Netzfehler noch einmal");
    pushPace.Due(pushSong, start.AddSeconds(3000));
    pushPace.Missed();
    Check(!pushDue(pushSong with { Position = 3 }, 3003) && pushDue(pushSong with { Position = 5 }, 3005), "Push: erneuter Versuch nach fünf Sekunden");
    pushPace.Reset();
    pushPace.Again();
    Check(pushDue(PushState.Stopped, 4000), "Push: nach neuer Kopplung sofort, auch ohne Wiedergabe");

    var wire = new PushServer();
    using var relay = new PushRelay(wire);
    Check(await relay.Report(keys, body, default) == PushAnswer.Sent
        && wire.Asked.Single() == "POST https://jellycloud-music-push.jellycloud-player.workers.dev/v1/c/" + keys.Channel + "/state Bearer " + keys.Auth + " application/json " + body.Length,
        "Push: Adresse und Schlüssel der Meldung");
    var pushAnswers = new List<PushAnswer>();
    foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.Unauthorized, HttpStatusCode.InternalServerError, HttpStatusCode.TooManyRequests, HttpStatusCode.BadRequest })
    { wire.Status = status; pushAnswers.Add(await relay.Report(keys, body, default)); }
    wire.Broken = true;
    pushAnswers.Add(await relay.Report(keys, body, default));
    Check(pushAnswers.SequenceEqual([PushAnswer.Unpaired, PushAnswer.Unpaired, PushAnswer.Failed, PushAnswer.Failed, PushAnswer.Sent, PushAnswer.Failed]),
        "Push: 404 und 401 heißen entkoppelt, Netz- und Serverfehler später noch einmal");
    (wire.Broken, wire.Status, wire.Delay) = (false, HttpStatusCode.OK, 30);
    await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => relay.Report(keys, body, default)));
    Check(wire.Most == 1, "Push: Meldungen nacheinander, nie gleichzeitig");
    using var gone = new CancellationTokenSource();
    gone.Cancel();
    Check(await relay.Report(keys, body, gone.Token) == PushAnswer.Failed && await relay.Report(keys, body, default) == PushAnswer.Sent,
        "Push: eine verfallene Meldung hält die nächste nicht auf");

    var file = Path.Combine(Path.GetTempPath(), "jc-phone-" + Guid.NewGuid().ToString("N") + ".json");
    PhoneLink.Save(file, "server\nich", "ABCDEFGHJKLMNPQR");
    Check(SealedFile.IsSealed(File.ReadAllBytes(file)) && !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("ABCDEFGH")
        && PhoneLink.Load(file, "server\nich") == "ABCDEFGHJKLMNPQR", "Push: Code versiegelt je Konto gemerkt");
    Check(PhoneLink.Load(file, "server\nandere") == null && !File.Exists(file) && PhoneLink.Load(file, "server\nich") == null,
        "Push: ein anderes Konto vergisst den Code");
    PhoneLink.Save(file, "a", "ABCDEFGHJKLMNPQR");
    PhoneLink.Forget(file);
    Check(!File.Exists(file), "Push: Code vergessen");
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
    var made=await client.Create(name,ct);
    await client.Add(made,[id],ct);
    Check((await client.Playlists(ct)).Single(p=>p.Name==name).TrackIds.Single()==id,"Playlist erstellen und Titel hinzufügen");
    await client.Remove(made,[(id,0)],ct);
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
    Check(cache.Kept([list[0], list[0] with { Id = "fehlt" }]) .Select(t => t.Id).SequenceEqual([list[0].Id]), "Offline-Stand vieler Titel auf einmal");
    Check(new Offline(client.Current! with {User="other"},Path.Combine(AppContext.BaseDirectory,"fixture")).Read().Length==0,"Lokale Kopien nach Konto getrennt");
    var copy = cache.Read().Single();
    Check(copy.HasCover && cache.Cover(copy) is { } picture && PictureCache.IsPicture(File.ReadAllBytes(picture)), "Die Offline-Kopie bringt ihr Cover mit");
    var changed = list[0] with { Size = (list[0].Size ?? 0) + 1 };
    Check(cache.StaleCovers([list[0]], false).Length == 0 && cache.StaleCovers([changed], false).Length == 1 && cache.StaleCovers([list[0]], true).Length == 1,
        "Ein Offline-Cover kommt neu, wenn sich die Dateigröße ändert, oder beim Aktualisieren");
    File.Delete(cache.Cover(copy)!);
    Check(!cache.Read().Single().HasCover && cache.StaleCovers([list[0]], false).Length == 1, "Ältere Kopien ohne Cover holen es nach");
    await cache.SaveCover(client, list[0], ct);
    await cache.SaveCover(client, changed, ct);
    Check(Directory.GetFiles(cache.Folder, "*.cover").Length == 1 && cache.StaleCovers([changed], false).Length == 0 && cache.Read().Single().HasCover,
        "Das neue Offline-Cover ersetzt das alte");
    await cache.SaveCover(client, changed with { HasCover = false }, ct);
    Check(cache.Cover(copy) == null, "Ohne Cover auf dem Server geht auch das der Kopie");
    await cache.SaveCover(client, list[0], ct);
    cache.Remove(list[0]);
    Check(cache.Read().Length==0 && Directory.GetFiles(cache.Folder, "*.cover").Length == 0,"Lokale Kopie entfernt");
    var uri = await client.StreamAsync(list[0],default);
    using var stream = Windows.Media.Core.MediaSource.CreateFromUri(uri);
    await stream.OpenAsync();
    Check(stream.Duration?.TotalSeconds == 24, "Windows öffnet den signierten Teststream");
    var heard = new List<ServerEvent>();
    using var listening = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var events = client.Events("test-player", value => { heard.Add(value); listening.Cancel(); }, () => true, listening.Token);
    await Task.Delay(500, ct);
    using (var ask = new HttpClient())
        Check((await ask.GetStringAsync("http://127.0.0.1:45819/test/heard", ct)).Contains("""{\"type\":\"presence\",\"auto_sync\":false}"""), "Anwesenheit über den WebSocket gemeldet");
    using (var push = new HttpClient())
        await push.PostAsync("http://127.0.0.1:45819/test/push", new StringContent("""{"type":"library_changed"}"""), ct);
    try { await events; } catch (OperationCanceledException) { }
    Check(heard.Single().Type == "library_changed", "Echtzeitmeldung über WebSocket");
    var found = (await client.SearchCatalog("Lokal & Test", ct)).Single();
    var streamed = await client.StreamedAudioAsync(await client.ResolveVideo(found, ct), found.Duration, ct);
    Check(streamed.Bytes.Length > 44 && streamed.Type == "audio/wav", "Streaming ohne Download vom Testserver");
    await client.ReportPlayback("test-player", new("playing", list[0], 3, 1), ct);
    Check(true, "Aktivität an Testserver gemeldet");
    var others = await client.Players("test-player", ct);
    Check(others is [{ Name: "iPhone · Testhandy", Volume: 0.6 }, { Name: "Firefox on Windows", Volume: null }], "Geräte vom Testserver");
    await client.Load(others[0].Id, [new("t1", "Abendrot"), new("t2", "Wellen")], 1, 9, ct);
    Check(await client.SyncDeviceName(null, ct) == "Windows · Testgerät", "Eigener Name vom Testserver");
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

// Zwischenspeicher für gehörte Songs
var cacheRoot = Path.Combine(Path.GetTempPath(), "jc-cache-" + Guid.NewGuid().ToString("N"));
try
{
    var shelf = new AudioCache(cacheRoot) { Limit = 1000 };
    byte[] Sound(int length, int seed = 1) => Enumerable.Range(0, length).Select(i => (byte)(i * 7 + seed)).ToArray();
    int Parts() => Directory.Exists(cacheRoot) ? Directory.GetFiles(cacheRoot, "*.part", SearchOption.AllDirectories).Length : 0;
    await shelf.Store("konto", "eins", "1", "audio/mpeg", Sound(400));
    var stored = shelf.Find("konto", "eins", "1");
    Check(stored != null && Path.GetExtension(stored) == ".mp3" && File.ReadAllBytes(stored).SequenceEqual(Sound(400)) && !stored.Contains("eins") && !stored.Contains("konto"),
        "Zwischenspeicher: ganze Datei, Name verrät nichts");
    Check(shelf.Find("anderes", "eins", "1") == null && shelf.Size() == 400, "Zwischenspeicher: je Konto getrennt");
    Check(shelf.Find("konto", "eins", "2") == null && shelf.Size() == 0, "Andere Fassung auf dem Server: die alte Datei fliegt raus");
    await shelf.Store("konto", "eins", "1", "audio/mp4", Sound(400));
    await shelf.Store("konto", "zwei", "1", "audio/flac", Sound(400));
    File.SetLastWriteTimeUtc(shelf.Find("konto", "eins", "1")!, DateTime.UtcNow.AddHours(-2));
    File.SetLastWriteTimeUtc(shelf.Find("konto", "zwei", "1")!, DateTime.UtcNow.AddHours(-1));
    Directory.GetFiles(cacheRoot, "*.m4a", SearchOption.AllDirectories).ToList().ForEach(f => File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-3)));
    shelf.Find("konto", "eins", "1");
    await shelf.Store("konto", "drei", "1", "audio/mpeg", Sound(400));
    Check(shelf.Find("konto", "zwei", "1") == null && shelf.Find("konto", "eins", "1") != null && shelf.Find("konto", "drei", "1") != null && shelf.Size() == 800,
        "Grenze erreicht: zuerst geht, was am längsten nicht gehört wurde");
    await shelf.Store("konto", "groß", "1", "audio/mpeg", Sound(1001));
    await shelf.Store("konto", "seite", "1", "text/html", Sound(10));
    await shelf.Store("konto", "daten", "1", "application/json", Sound(10));
    await shelf.Store("konto", "unklar", "1", "application/octet-stream", Sound(10));
    Check(shelf.Size() == 800 && Parts() == 0, "Zu groß oder keine Audiodatei wird nicht behalten");
    shelf.Limit = 500; shelf.Trim();
    Check(shelf.Size() == 400, "Kleinere Grenze räumt sofort auf");
    shelf.Limit = 0; shelf.Trim();
    Check(shelf.Size() == 0 && shelf.Begin("konto", "x", "1") == null && shelf.Find("konto", "eins", "1") == null, "„Aus“ leert und nimmt nichts an");

    shelf.Limit = 10000;
    using (var writer = shelf.Begin("konto", "lücke", "1", ".mp3")!)
    {
        writer.Expect(400, "application/octet-stream");
        writer.Write(300, Sound(400)[300..]);
        writer.Write(0, Sound(400)[..100]);
        writer.Write(50, Sound(400)[50..200]);
        Check(!writer.Complete && shelf.Find("konto", "lücke", "1") == null, "Unvollständig zählt nicht");
        writer.Write(200, Sound(400)[200..300]);
        Check(writer.Complete && File.ReadAllBytes(shelf.Find("konto", "lücke", "1")!).SequenceEqual(Sound(400)), "Teile in beliebiger Reihenfolge ergeben die Datei");
    }
    using (var writer = shelf.Begin("konto", "abbruch", "1", ".mp3")!) { writer.Expect(400, "audio/mpeg"); writer.Write(0, Sound(100)); }
    Check(shelf.Find("konto", "abbruch", "1") == null && Parts() == 0, "Abgebrochen: keine Reste");
    using (var writer = shelf.Begin("konto", "abgemeldet", "1", ".mp3")!)
    {
        writer.Expect(400, "audio/mpeg"); writer.Write(0, Sound(100));
        shelf.Clear();
        writer.Write(100, Sound(400)[100..]);
        Check(!writer.Complete && shelf.Size() == 0 && Parts() == 0, "Geleert während des Ladens: nichts taucht wieder auf");
    }

    var tune = Sound(1000, 3);
    var ranges = new List<string>();
    HttpResponseMessage Part(string? range)
    {
        var bounds = range?["bytes=".Length..].Split('-');
        var from = bounds == null ? 0 : int.Parse(bounds[0]);
        var to = bounds is [_, { Length: > 0 } end] ? int.Parse(end) : tune.Length - 1;
        var response = new HttpResponseMessage(range == null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
        { Content = new ByteArrayContent(tune[from..(to + 1)]) { Headers = { ContentType = new("audio/mpeg") } } };
        if (range != null) response.Content.Headers.ContentRange = new(from, to, tune.Length);
        lock (ranges) ranges.Add(range ?? "alles");
        return response;
    }
    using var browser = new HttpClient();
    async Task<(HttpStatusCode Status, byte[] Body)> Ask(MediaRelay relay, string? range)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, relay.Address);
        if (range != null) request.Headers.TryAddWithoutValidation("Range", range);
        using var response = await browser.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsByteArrayAsync());
    }
    var holding = shelf.Begin("konto", "gespult", "1", ".mp3")!;
    using (var relay = new MediaRelay((range, _) => Task.FromResult(Part(range)), holding))
    {
        var jumped = await Ask(relay, "bytes=600-");
        var start = await Ask(relay, "bytes=0-199");
        Check(jumped.Status == HttpStatusCode.PartialContent && jumped.Body.SequenceEqual(tune[600..]) && start.Body.SequenceEqual(tune[..200]) && !holding.Complete,
            "Weiterleitung: Spulen geht an den Server durch");
        ranges.Clear();
        await holding.Finish((range, _) => Task.FromResult(Part(range)), default);
        Check(ranges.SequenceEqual(["bytes=200-599"]) && holding.Complete && File.ReadAllBytes(shelf.Find("konto", "gespult", "1")!).SequenceEqual(tune),
            "Zu Ende gehört: nur die Lücke wird nachgeholt");
    }
    var whole = shelf.Begin("konto", "ganz", "1", ".mp3")!;
    using (var relay = new MediaRelay((range, _) => Task.FromResult(Part(range)), whole))
        Check((await Ask(relay, null)).Body.SequenceEqual(tune) && whole.Complete, "Einmal ganz durchgereicht, schon gespeichert");
    var refusedCopy = shelf.Begin("konto", "fehlt", "1", ".mp3")!;
    using (var relay = new MediaRelay((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("weg") }), refusedCopy))
        Check((await Ask(relay, null)).Status == HttpStatusCode.NotFound && shelf.Find("konto", "fehlt", "1") == null, "Fehlerantwort des Servers kommt an und wird nicht gespeichert");
    var torn = shelf.Begin("konto", "riss", "1", ".mp3")!;
    var broke = false;
    using (var relay = new MediaRelay((_, _) =>
    {
        var response = new HttpResponseMessage { Content = new StreamContent(new Torn(tune, 300)) };
        response.Content.Headers.ContentType = new("audio/mpeg");
        response.Content.Headers.ContentLength = tune.Length;
        return Task.FromResult(response);
    }, torn))
    {
        try { await Ask(relay, null); }
        catch (Exception ex) when (ex is HttpRequestException or IOException) { broke = true; }
    }
    Check(broke && shelf.Find("konto", "riss", "1") == null && Parts() == 0, "Netzabbruch: der Player merkt es, nichts Halbes bleibt");
    var bad = shelf.Find("konto", "ganz", "1")!;
    using (new FileStream(bad, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        shelf.Remove(bad);
        Check(File.Exists(bad) && shelf.Find("konto", "ganz", "1") == null, "Unbrauchbare Datei wird nicht wieder angeboten, auch wenn sie noch offen ist");
    }
    await shelf.Store("konto", "ganz", "1", "audio/mpeg", Sound(10));
    Check(shelf.Find("konto", "ganz", "1") != null, "Neu geladen gilt sie wieder");
    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(bad)!, "alt.part"), [1]);
    shelf.Sweep();
    Check(Parts() == 0 && shelf.Size() > 0, "Beim Start gehen angefangene Dateien");
    shelf.Clear();
    Check(shelf.Size() == 0, "Abmelden leert den Zwischenspeicher");
    Check(new Settings().CacheMegabytes == 1024, "Voreinstellung Zwischenspeicher: 1 GB");
}
finally { if (Directory.Exists(cacheRoot)) Directory.Delete(cacheRoot, true); }

// Lautstärke angleichen
{
    static bool Near(double a, double b) => Math.Abs(a - b) < 0.001;
    Check(Near(new Loudness(-20, -10).Gain, 6) && Near(new Loudness(-8, -0.2).Gain, -6) && Near(new Loudness(-30, -2).Gain, 1)
        && Near(new Loudness(-60, -40).Gain, 12) && Near(new Loudness(-14, 1.5).Gain, -2.5), "Verstärkung: Ziel -14 LUFS, Spitzen bis -1, höchstens +12 dB");
    static Loudness? Parsed(string json) => Loudness.From(System.Text.Json.JsonDocument.Parse(json).RootElement);
    var ready = """{"state":"ready","algorithm_version":1,"integrated_lufs":-10.5,"true_peak_dbtp":0.3}""";
    Check(Parsed(ready) == new Loudness(-10.5, 0.3)
        && Parsed(ready.Replace("ready", "silent")) == null && Parsed(ready.Replace("\"algorithm_version\":1", "\"algorithm_version\":2")) == null
        && Parsed(ready.Replace("-10.5", "25")) == null && Parsed(ready.Replace("-10.5", "-130")) == null && Parsed(ready.Replace("0.3", "30")) == null
        && Parsed(ready.Replace("-10.5", "null")) == null && Parsed("""{"state":"unanalysed","gain_db":0}""") == null,
        "Messung nur, wenn fertig, Verfahren 1 und plausibel");
    var heard = new LoudnessBook("s", "u", new());
    Check(heard.Average == 0 && heard.GainFor("x") == 0, "Ohne gemerkte Werte: unverändert");
    heard.Note("laut", new Loudness(-8, -1)); heard.Note("leise", new Loudness(-18, -12));
    Check(Near(heard.GainFor("laut"), -6) && Near(heard.GainFor("leise"), 4) && Near(heard.Average, -1) && Near(heard.GainFor("neu"), -1) && Near(heard.GainFor(null), -1),
        "Ohne eigene Messung: Schnitt der gemerkten Werte");
    heard.Note("laut", null);
    Check(heard.Average == 0 && heard.GainFor("neu") == 0, "Ein Schnitt über 0 dB hebt Unbekanntes nicht an");
    var levelFile = Path.Combine(Path.GetTempPath(), "jellycloud-loudness-" + Guid.NewGuid().ToString("N") + ".json");
    try
    {
        LoudnessStore.Save(levelFile, heard);
        Check(LoudnessStore.Load(levelFile, "s", "u").Tracks["leise"] == new Loudness(-18, -12)
            && LoudnessStore.Load(levelFile, "s", "anderer").Tracks.Count == 0, "Messungen überstehen den Neustart, je Konto");
        File.WriteAllText(levelFile, """{"ServerId":"s","User":"u","Tracks":{"a":{"Lufs":500,"Peak":0}}}""");
        Check(LoudnessStore.Load(levelFile, "s", "u").Tracks.Count == 0, "Unsinnige Messungen werden verworfen");
        LoudnessStore.Clear(levelFile);
        Check(!File.Exists(levelFile), "Abmelden entfernt die Messungen");
    }
    finally { File.Delete(levelFile); }
    var midday = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    Check(LoudnessBook.Due(null, midday) && !LoudnessBook.Due(midday.AddHours(-23), midday) && LoudnessBook.Due(midday.AddHours(-24), midday)
        && LoudnessBook.Due(midday.AddDays(3), midday), "Messung höchstens einmal am Tag anstoßen");
    var levelSong = new Track("a/b", "A", "B", "C", 1);
    var levelRoutes = new Routes(address => address.EndsWith("/api/v1/tracks/a%2Fb/loudness") ? ready : null);
    using (var measuringApi = new Downtify(host, levelRoutes))
        Check(await measuringApi.TrackLoudness(levelSong, default) == (new Loudness(-10.5, 0.3), false), "Messung je Titel abfragen");
    levelRoutes.Answer = _ => """{"state":"unanalysed","gain_db":0}""";
    using (var measuringApi = new Downtify(host, levelRoutes))
        Check(await measuringApi.TrackLoudness(levelSong, default) == (null, true), "Noch nicht gemessen");
    using (var older = new Downtify(host, new Answers(HttpStatusCode.NotFound, _ => "{}")))
        Check(await older.TrackLoudness(levelSong, default) == (null, false), "Älterer Server: keine Messung, kein Fehler");
    foreach (var (state, starts) in new[] { ("""{"active":false,"paused":false}""", true), ("""{"active":true,"paused":false}""", false),
        ("""{"active":false,"paused":true}""", false) })
    {
        var scan = new Answers(HttpStatusCode.OK, path => path.EndsWith("/status") ? state : "{}");
        using var admin = new Downtify(host, scan);
        await admin.StartLoudnessScan(default);
        Check(scan.Asked.SequenceEqual(starts ? ["GET /api/library/loudness/status", "POST /api/library/loudness/start"] : ["GET /api/library/loudness/status"]),
            "Messung nur anstoßen, wenn nichts läuft und nichts angehalten ist: " + state);
    }
    Check(!new Settings().NormalizeVolume, "Lautstärke angleichen ist voreingestellt aus");
}

// Playlists von Spotify und YouTube Music: feste Auswahl und „Merken“
{
    Check(OnlineLinks.Normalize("https://open.spotify.com/intl-de/playlist/37i9dQZF1DXcBWIGoYBM5M?si=abc") == "https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M"
        && OnlineLinks.Normalize(" http://open.spotify.com/album/4aawyAB9vmqN3uQ7FjRGTy/ ") == "https://open.spotify.com/album/4aawyAB9vmqN3uQ7FjRGTy"
        && OnlineLinks.Normalize("https://deezer.com/de/playlist/123?utm=1") == "https://www.deezer.com/playlist/123"
        && OnlineLinks.Normalize("https://www.deezer.com/album/5") == "https://www.deezer.com/album/5", "Spotify und Deezer: eine Schreibweise ohne Sprachteil");
    Check(OnlineLinks.Normalize("https://www.youtube.com/watch?v=abc&list=PL4fGSI1pDJn6KpOXlp0MH8qA9tngXaUJ-&index=2") == "https://music.youtube.com/playlist?list=PL4fGSI1pDJn6KpOXlp0MH8qA9tngXaUJ-"
        && OnlineLinks.Normalize("https://youtu.be/abc?list=RDCLAK5uy_x") == "https://music.youtube.com/playlist?list=RDCLAK5uy_x"
        && OnlineLinks.Normalize("https://youtube.com/browse/MPREb_ab-1?si=2") == "https://music.youtube.com/browse/MPREb_ab-1", "YouTube: Liste und Seite bei YouTube Music");
    Check(new[] { "https://open.spotify.com/artist/1", "https://open.spotify.com/track/1", "https://www.deezer.com/de/artist/1", "https://link.deezer.com/s/abc",
            "https://soundcloud.com/a/sets/b", "https://music.youtube.com/watch?v=abc", "https://example.com/open.spotify.com/playlist/1",
            "https://open.spotify.com.example.com/playlist/1", "https://music.youtube.com/playlist?list=a%2Fb", "ftp://open.spotify.com/playlist/1", "Spotify" }
        .All(link => OnlineLinks.Normalize(link) == null), "Alles andere lässt sich nicht merken");
    ChartLists.Region = "DE";
    var picked = OnlineLinks.AllPicked.ToArray();
    Check(OnlineLinks.Rows.Select(r => $"{r.Title}:{r.Lists.Length}").SequenceEqual(["Top-Listen:4", "Hits:4", "Nach Genre:7"])
        && picked.Select(l => l.Url).Distinct().Count() == 15 && picked.All(l => OnlineLinks.Normalize(l.Url) == l.Url)
        && picked.Count(l => l.Service == "Spotify") == 10 && picked.Count(l => l.Service == "YouTube Music") == 5
        && OnlineLinks.Service("https://www.deezer.com/playlist/1") == "Deezer", "Feste Auswahl: drei Reihen mit 15 Listen");
    Check(OnlineLinks.Rows[0].Lists.Select(l => (l.Number, l.Symbol)).SequenceEqual(
            [(50, PickedSymbol.None), (100, PickedSymbol.None), (50, PickedSymbol.None), (100, PickedSymbol.None)])
        && picked.Skip(4).All(l => l.Number == 0 && l.Symbol != PickedSymbol.None) && picked.Skip(4).Select(l => l.Symbol).Distinct().Count() == 11
        && picked.All(l => l.Headline.Split('\n').Length <= 2), "Ihre Cover: Zahl oder eigenes Zeichen, höchstens zwei Zeilen");
    string[] Hits(string query) => picked.Where(l => OnlineLinks.Matches(query, l.Name, l.Headline.Replace('\n', ' '), l.Service)).Select(l => l.Name).ToArray();
    Check(Hits("today's TOP").SequenceEqual(["Today’s Top Hits"]) && Hits("rock youtube music").SequenceEqual(["Classic Rock Hits"])
        && Hits("2000er").SequenceEqual(["All Out 2000s"]) && Hits("deutschland top").SequenceEqual(["Top 50 Deutschland", "Top 100 Deutschland"])
        && Hits("spotify").Length == 10 && Hits("rock deezer").Length == 0 && Hits("  ").Length == 15,
        "Suche: jedes Wort in Name, Überschrift oder Dienst");

    var server = new SavedServer();
    using var links = new Downtify(host, server);
    var folder = Path.Combine(Path.GetTempPath(), "jc-saved-" + Guid.NewGuid().ToString("N"));
    var file = Path.Combine(folder, "saved-links.json");
    var keptOne = new SavedLink("https://open.spotify.com/playlist/eins", "Eins", "https://bild.invalid/1.jpg");
    var keptTwo = new SavedLink("https://music.youtube.com/playlist?list=zwei", "Zwei", "");
    try
    {
        var shelf = new SavedShelf(links, new SavedDevice(file, "s", "u"));
        server.Links.Add(keptOne);
        await shelf.Refresh(default);
        Check(shelf.Links.SequenceEqual([keptOne]) && shelf.Has("https://open.spotify.com/intl-de/playlist/eins?si=1") && !File.Exists(file), "Gemerktes kommt vom Server");
        await shelf.Add(keptTwo, default);
        Check(server.Links.SequenceEqual([keptOne, keptTwo]) && shelf.Links.SequenceEqual([keptOne, keptTwo]) && server.Body is var body
            && body.Contains("\"url\":\"https://music.youtube.com/playlist?list=zwei\"") && body.Contains("\"name\":\"Zwei\"") && body.Contains("\"cover\":\"\"")
            && !File.Exists(file), "Merken legt Adresse, Name und Cover auf dem Server ab");
        await shelf.Remove(keptTwo.Url, default);
        Check(server.Asked[^1] == "DELETE /music/api/library/saved-links?url=https%3A%2F%2Fmusic.youtube.com%2Fplaylist%3Flist%3Dzwei"
            && shelf.Links.SequenceEqual([keptOne]) && server.Links.SequenceEqual([keptOne]), "Entfernen mit kodierter Adresse");

        server.Down = true;
        await shelf.Refresh(default);
        Check(shelf.Links.SequenceEqual([keptOne]), "Ohne Netz bleibt stehen, was da ist");
        await Reject<HttpRequestException>(() => shelf.Add(keptTwo, default), "Ohne Netz lässt sich nichts auf dem Server merken");
        await Reject<HttpRequestException>(() => shelf.Remove(keptOne.Url, default), "Ohne Netz lässt sich nichts vom Server entfernen");
        Check(shelf.Links.SequenceEqual([keptOne]) && !File.Exists(file), "Ein Fehlschlag ändert nichts");
        server.Down = false;
        server.Raw = "<!doctype html>";
        await shelf.Refresh(default);
        Check(shelf.Links.SequenceEqual([keptOne]), "Eine unbrauchbare Antwort ändert nichts");
        server.Raw = null;

        foreach (var (status, who) in new[] { (HttpStatusCode.Forbidden, "Gekoppelte App"), (HttpStatusCode.NotFound, "Älterer Server") })
        {
            server.Links.Clear();
            server.Status = status;
            var here = new SavedShelf(links, new SavedDevice(file, "s", "u"));
            await here.Refresh(default);
            await here.Add(keptOne, default);
            await here.Add(keptTwo, default);
            Check(here.Links.SequenceEqual([keptOne, keptTwo]) && SealedFile.IsSealed(File.ReadAllBytes(file)) && server.Links.Count == 0, who + ": verschlüsselt auf dem Gerät");
            var again = new SavedShelf(links, new SavedDevice(file, "s", "u"));
            await again.Refresh(default);
            Check(again.Links.SequenceEqual([keptOne, keptTwo]) && new SavedDevice(file, "s", "anderer").Read().Length == 0
                && new SavedDevice(file, "anderer", "u").Read().Length == 0, who + ": nach dem Neustart da, nur im selben Konto");
            await again.Remove(keptOne.Url, default);
            server.Down = true;
            await again.Remove(keptTwo.Url, default);
            server.Down = false;
            Check(again.Links.Length == 0 && !File.Exists(file), who + ": Entfernen, auch ohne Netz");
        }

        server.Status = HttpStatusCode.Forbidden;
        var waiting = new SavedShelf(links, new SavedDevice(file, "s", "u"));
        await waiting.Add(keptOne, default);
        await waiting.Add(keptTwo, default);
        server.Status = HttpStatusCode.OK;
        server.Raw = "{}";
        await waiting.Refresh(default);
        Check(waiting.Links.SequenceEqual([keptOne, keptTwo]) && File.Exists(file) && server.Links.Count == 0, "Antwortet der Server ohne Liste, bleiben die Links auf dem Gerät");
        server.Raw = null;
        server.Links.Add(keptTwo with { Name = "Vom Browser" });
        server.Asked.Clear();
        await waiting.Refresh(default);
        Check(waiting.Links.SequenceEqual([keptTwo with { Name = "Vom Browser" }, keptOne]) && server.Links.Count == 2 && !File.Exists(file)
            && server.Asked.Count(a => a.StartsWith("PUT")) == 1, "Nimmt der Server sie an, ziehen sie um, ohne Doppelte, und gehen vom Gerät");

        server.Status = HttpStatusCode.Forbidden;
        var forgetful = new SavedShelf(links, new SavedDevice(null, "s", "u"));
        await forgetful.Add(keptOne, default);
        await forgetful.Refresh(default);
        Check(forgetful.Links.SequenceEqual([keptOne]) && !File.Exists(file), "Ohne „Angemeldet bleiben“ nur bis zum Beenden");
        await waiting.Add(keptOne, default);
        SavedDevice.Clear(file);
        Check(!File.Exists(file), "Abmelden entfernt die gemerkten Links vom Gerät");
        server.Status = HttpStatusCode.Unauthorized;
        await Reject<HttpRequestException>(() => new SavedShelf(links, new SavedDevice(file, "s", "u")).Refresh(default), "Eine abgelehnte Anmeldung führt zum Anmelden");
    }
    finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}

CrashProtocol();
StartNet();
OneInstance();
await LooseAnswers();
await TasteMixChecks();
await CoverStore();

// ---------- Cover auf der Platte ----------
static async Task CoverStore()
{
    var folder = Path.Combine(Path.GetTempPath(), "jc-cover-" + Guid.NewGuid().ToString("N"));
    var time = new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    var asked = 0;
    // Ein JPEG-Anfang mit einem Merkmal dahinter, in gewünschter Länge.
    static byte[] Jpeg(byte mark, int length = 100) { var b = new byte[length]; b[0] = 0xFF; b[1] = 0xD8; b[2] = 0xFF; b[3] = mark; return b; }
    Func<CancellationToken, Task<byte[]>> Answer(byte[] bytes) => _ => { asked++; return Task.FromResult(bytes); };
    int Stored() => Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0;
    try
    {
        var store = new PictureCache(folder, now: () => time);
        var first = await store.Get("Geheimer Titel", Answer(Jpeg(1)), default);
        var again = await store.Get("Geheimer Titel", Answer(Jpeg(2)), default);
        Check(asked == 1 && first.Bytes[3] == 1 && again.Bytes[3] == 1 && again.Renewed == null && Stored() == 1,
            "Cover: was auf der Platte liegt, braucht den Server nicht");
        Check(!Directory.GetFiles(folder)[0].Contains("Geheim"), "Cover: die Dateinamen verraten nichts");
        var page = "<html>Fehler</html>"u8.ToArray();
        await store.Get("Seite", Answer(page), default);
        await store.Get("leer", Answer([]), default);
        Check(Stored() == 1 && PictureCache.IsPicture([0x89, 0x50, 0x4E, 0x47, 13, 10]) && PictureCache.IsPicture("GIF89a"u8)
            && PictureCache.IsPicture("RIFF0000WEBPVP8 "u8) && !PictureCache.IsPicture("RIFF0000WAVEfmt "u8) && !PictureCache.IsPicture(page),
            "Cover: gespeichert wird nur ein echtes Bild");

        time = time.AddDays(1).AddMinutes(1);
        var stale = await store.Get("Geheimer Titel", Answer(Jpeg(2)), default);
        var renewed = await stale.Renewed!;
        var after = await store.Get("Geheimer Titel", Answer(Jpeg(3)), default);
        Check(stale.Bytes[3] == 1 && renewed?[3] == 2 && after.Bytes[3] == 2 && after.Renewed == null,
            "Cover: nach einem Tag sofort zeigen und dahinter ersetzen");
        time = time.AddDays(2);
        var same = await (await store.Get("Geheimer Titel", Answer(Jpeg(2)), default)).Renewed!;
        var settled = await store.Get("Geheimer Titel", Answer(Jpeg(4)), default);
        Check(same == null && settled.Renewed == null, "Cover: ein unverändertes gilt wieder einen Tag");
        time = time.AddDays(2);
        var lost = await (await store.Get("Geheimer Titel", _ => throw new HttpRequestException("weg"), default)).Renewed!;
        var junk = await (await store.Get("Geheimer Titel", Answer(page), default)).Renewed!;
        Check(lost == null && junk == null && (await store.Get("Geheimer Titel", Answer(Jpeg(2)), default)).Bytes[3] == 2,
            "Cover: kommt beim Nachholen nichts Brauchbares, bleibt das bisherige");

        await store.Get("aktuell", Answer(Jpeg(2)), default);
        time = time.AddMinutes(1);
        store.Expire();
        time = time.AddMinutes(1);
        var coming = new TaskCompletionSource<byte[]>();
        var one = await store.Get("aktuell", _ => coming.Task, default);
        var two = await store.Get("aktuell", Answer(Jpeg(7)), default);
        coming.SetResult(Jpeg(6));
        Check(one.Bytes[3] == 2 && two.Bytes[3] == 2 && (await one.Renewed!)?[3] == 6 && (await two.Renewed!)?[3] == 6,
            "Cover: nach dem Aktualisieren wird Liegendes nachgeholt, an jeder Stelle dasselbe");
        var fresh = await store.Get("aktuell", Answer(Jpeg(8)), default);
        Check(fresh.Bytes[3] == 6 && fresh.Renewed == null, "Cover: Nachgeholtes gilt wieder");

        store.Clear();
        Check(Stored() == 0, "Cover: Abmelden leert alles");
        var late = new TaskCompletionSource<byte[]>();
        var waiting = store.Get("unterwegs", _ => late.Task, default);
        store.Clear();
        late.SetResult(Jpeg(5));
        Check((await waiting).Bytes[3] == 5 && Stored() == 0, "Cover: eine Antwort von vor dem Leeren wird nicht mehr abgelegt");

        var small = new PictureCache(folder, limit: 1000, now: () => time);
        for (byte i = 1; i <= 10; i++) { time = time.AddMinutes(1); await small.Get("bild" + i, Answer(Jpeg(i)), default); }
        Check(Stored() == 10, "Cover: bis zur Grenze bleibt alles");
        time = time.AddMinutes(1);
        await small.Get("bild11", Answer(Jpeg(11)), default);
        asked = 0;
        await small.Get("bild11", Answer(Jpeg(11)), default);
        await small.Get("bild10", Answer(Jpeg(10)), default);
        var newest = asked;
        await small.Get("bild1", Answer(Jpeg(1)), default);
        Check(Directory.GetFiles(folder).Sum(f => new FileInfo(f).Length) <= 1000 && newest == 0 && asked == 1,
            "Cover: über der Grenze gehen die ältesten zuerst");
        File.WriteAllBytes(Path.Combine(folder, "halb.bild.1.part"), Jpeg(1));
        small.Sweep();
        Check(!File.Exists(Path.Combine(folder, "halb.bild.1.part")) && Stored() > 0 && PictureCache.DefaultLimit == 250 * 1024 * 1024,
            "Cover: halb Geschriebenes geht beim Start, die Grenze sind 250 MB");
    }
    finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}

// ---------- Sicherheitsnetz ----------
static void StartNet()
{
    var folder = Path.Combine(Path.GetTempPath(), "jc-start-" + Guid.NewGuid().ToString("N"));
    string At(params string[] parts) => Path.Combine([folder, .. parts]);
    try
    {
        var first = StartGuard.Begin(folder, _ => false);
        first.Stable();
        Check(first.Failures == 0 && StartGuard.Begin(folder, _ => false).Failures == 0, "Sicherheitsnetz: gelungene Starts zählen nicht");
        Check(StartGuard.Begin(folder, _ => true).Failures == 0, "Sicherheitsnetz: ein zweites Fenster ist kein Absturz");
        Check(StartGuard.Begin(folder, _ => false).Failures == 1 && StartGuard.Begin(folder, _ => false).Failures == 2,
            "Sicherheitsnetz: Abstürze in Folge werden gezählt");
        foreach (var name in new[] { "library.json", "mixes.json", "settings.json", "session.dat" }) File.WriteAllText(At(name), name);
        Check(StartGuard.SetAside(folder) == 2 && !File.Exists(At("library.json")) && File.ReadAllText(At("beiseite", "library.json")) == "library.json"
            && File.Exists(At("beiseite", "mixes.json")) && File.Exists(At("settings.json")) && File.Exists(At("beiseite", "settings.json"))
            && File.Exists(At("session.dat")), "Sicherheitsnetz: Stand beiseite, Anmeldung und Einstellungen bleiben");
        StartGuard.Forget(folder);
        Check(!Directory.Exists(At("beiseite")), "Sicherheitsnetz: Abmelden entfernt auch das Beiseitegelegte");
        File.WriteAllText(At("start.marke"), "kaputt");
        Check(StartGuard.Begin(folder, _ => false).Failures == 0, "Sicherheitsnetz: eine kaputte Marke stört nicht");
    }
    finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}

// ---------- Nur eine App ----------
static void OneInstance()
{
    var folder = Path.Combine(Path.GetTempPath(), "jc-eins-" + Guid.NewGuid().ToString("N"));
    using var called = new AutoResetEvent(false);
    var first = SingleInstance.Claim(folder);
    using (var second = SingleInstance.Claim(folder.ToUpperInvariant() + Path.DirectorySeparatorChar))
    {
        Check(first.First && !second.First, "Zweitstart: derselbe Datenordner, auch anders geschrieben, hat schon eine App");
        second.Call();
    }
    using (var other = SingleInstance.Claim(folder + "-anders"))
        Check(other.First, "Zweitstart: ein anderer Datenordner startet für sich");
    first.Listen(() => called.Set());
    Check(called.WaitOne(5000), "Zweitstart: ein Ruf vor dem Fenster geht nicht verloren");
    using (var third = SingleInstance.Claim(folder)) third.Call();
    Check(called.WaitOne(5000), "Zweitstart: auch jeder weitere Ruf kommt an");
    first.Dispose();
    using var next = SingleInstance.Claim(folder);
    Check(next.First, "Zweitstart: nach dem Beenden ist der nächste Start wieder der erste");
}

// ---------- Lückenhafte Antworten ----------
static async Task LooseAnswers()
{
    using var api = new Downtify("https://demo.invalid/", new Loose());
    var lists = await api.Playlists(default);
    var shows = await api.Podcasts(default);
    Check(lists is [{ Name: "", Title: "Ohne Namen", TrackIds.Length: 0, Visibility: "private" }, { Title: "Da", TrackIds: ["t1"] }]
        && shows is [{ Name: "Podcast ohne Namen", Author: "" }] && (await api.Favorites(default)).Length == 0
        && (await api.Episodes(1, default)) is [{ Title: "Ohne Titel" }], "Fehlende Namen und Listen vom Server bringen nichts zum Absturz");
    var broken = "Lied \uFFFE\uFFFF\uFDD0 eins";
    Check(SongIndex.Fold(broken) == "lied eins" && SongIndex.Fold("\uD800Halb") == "halb" && MixCovers.Genre("Pop\uFFFF").Label.Length > 0,
        "Kaputte Zeichen in Tags lassen Suche und Cover nicht scheitern");
}

// ---------- Absturzprotokoll ----------
static void CrashProtocol()
{
    var folder = Path.Combine(Path.GetTempPath(), "jc-protokoll-" + Guid.NewGuid().ToString("N"));
    var file = Path.Combine(folder, "protokoll.log");
    try
    {
        CrashLog.Open(file);
        CrashLog.Hide("https://musik.example.org:8443/basis/", "heimkonto");
        var dirty = CrashLog.Clean("GET https://andere.example.org/a?sig=abc ging nicht, ebenso 192.168.10.20:8000 und nas.fritz.box:8123; " +
            "Konto heimkonto an musik.example.org; Authorization: Bearer q1w2e3 token=r4t5z6 Schlüssel 9f8e7d6c5b4a39281706f5e4d3c2b1a0");
        Check(!new[] { "andere.example", "sig=abc", "192.168", "fritz", "heimkonto", "musik.example", "q1w2e3", "r4t5z6", "9f8e7d6c" }.Any(dirty.Contains),
            "Protokoll: Adressen, Konto und Schlüssel werden ersetzt");
        Check(CrashLog.Clean("Version=10.0.0.0 ms-appx:///MainWindow.xaml Windows 10.0.26100.0 DispatcherQueueSynchronizationContext") ==
            "Version=10.0.0.0 ms-appx:///MainWindow.xaml Windows 10.0.26100.0 DispatcherQueueSynchronizationContext",
            "Protokoll: Versionen, XAML-Pfade und Typnamen bleiben lesbar");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Check(!CrashLog.Clean("Datei " + Path.Combine(profile, "Musik", "a.mp3")).Contains(profile), "Protokoll: kein Benutzerordner");
        try
        {
            try { throw new IOException("innen an https://musik.example.org/x"); }
            catch (IOException inner) { throw new InvalidOperationException("außen", inner); }
        }
        catch (Exception ex) { CrashLog.Error("Probe", ex, "Zusatz heimkonto"); }
        var text = File.ReadAllText(file);
        Check(text.Contains("FEHLER · Probe") && text.Contains("Zusatz <privat>") && text.Contains("System.InvalidOperationException (0x80131509): außen")
            && text.Contains("System.IO.IOException") && text.Contains("CrashProtocol") && !text.Contains("musik.example") && !text.Contains("heimkonto"),
            "Protokoll: Fehlerart, Nummer, Ursache und Aufrufweg stehen drin");
        for (var i = 0; i < 2000; i++) CrashLog.Note($"Zeile {i} " + new string('x', 80));
        var full = File.ReadAllText(file);
        Check(new FileInfo(file).Length < 70 * 1024 && full.Contains("Zeile 1999 ") && !full.Contains("Zeile 0 ") && full.StartsWith("20"),
            "Protokoll: bleibt klein und behält das Neueste");
        CrashLog.Open(Path.Combine(file, "geht-nicht.log"));
        CrashLog.Note("x");
        Check(true, "Protokoll: nicht schreibbar beendet nichts");
    }
    finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}

// ---------- Meistgehört, eigene Genre-Mixe, Radios, Speichern als Playlist ----------
static async Task TasteMixChecks()
{
    Track Own(string artist, int number, string? genre = null) => new($"{artist}-{number}", $"{artist} {number}", artist, "Platte", 200) { Genre = genre };
    CatalogEntry Net(string title, string artist) =>
        new(JsonSerializer.SerializeToElement(new Dictionary<string, object> { ["name"] = title, ["artists"] = new[] { artist }, ["song_id"] = title }));
    JsonElement[] Rows(params (string Title, string Artist, int Plays)[] rows) =>
        rows.Select(r => JsonSerializer.SerializeToElement(new Dictionary<string, object> { ["title"] = r.Title, ["artist"] = r.Artist, ["plays"] = r.Plays })).ToArray();

    var library = new[] { "Alpha", "Beta", "Gamma", "Delta", "Echo", "Fox", "Golf" }
        .SelectMany((a, i) => Enumerable.Range(0, 12).Select(n => Own(a, n, new[] { "Pop", "pop ; Dance", "Rock", "Rock/Metal", "Hip-Hop", "Unknown", null }[i])))
        .ToArray();

    var listened = Mixes.MostPlayed(library, [Rows(("Beta 1", "Beta", 3), ("Fremd", "Niemand", 9), ("ALPHA 2", "Alpha, Gast", 2)), Rows(("Alpha 2", "Alpha", 4))]);
    Check(listened.Select(x => (x.Track.Id, x.Plays)).SequenceEqual(new[] { ("Alpha-2", 6), ("Beta-1", 3) }),
        "Meistgehört: Zeiträume zusammengezählt, nur Titel der Mediathek");
    var many = library.Take(60).Select((t, i) => (t, 100 - i)).ToArray();
    Check(Mixes.Top(listened) == null && Mixes.Top(many[..4]) == null && Mixes.Top(many)!.Songs.Length == 50
        && Mixes.Top(many[..5]) is { Name: "Meistgehört", Kind: MixKind.Top, Artists: ["Alpha"] }, "Meistgehört: ab 5 Titeln, bis 50");

    Check(Mixes.MainGenre("Hardstyle; Hard Dance") == "Hardstyle" && Mixes.GenreKey("Hip-Hop/Rap") == Mixes.GenreKey("hip hop") && Mixes.MainGenre(null) == "",
        "Genre: das erste je Titel zählt, die Schreibweise nicht");
    var genres = Mixes.GenreMixes(library, listened, ["Gamma-3"], [], "2026-12-30");
    Check(genres.Select(g => g.Id).Order().SequenceEqual(["genre-hiphop", "genre-pop", "genre-rock"])
        && genres.Single(g => g.Id == "genre-pop").Songs.Length == 24 && genres.Single(g => g.Id == "genre-rock").Songs.Any(s => s.Id == "Gamma-3")
        && genres.Select(g => g.Artists[0]).Distinct().Count() == 3 && genres.All(g => g.Name.EndsWith("-Mix") && g.Kind == MixKind.Genre),
        "Genre-Mixe: aus der Mediathek, ohne unbekannte Genres, jedes Cover mit anderem Künstler");
    string Order(Mix[] mixes) => string.Join(",", mixes.SelectMany(m => m.Songs).Select(s => s.Id));
    var large = Enumerable.Range(0, 10).SelectMany(g => Enumerable.Range(0, 50).Select(n => Own("K" + g, n, "Genre " + g))).ToArray();
    var eight = Mixes.GenreMixes(large, [], ["K3-7"], [], "2026-12-30");
    Check(eight.Length == 8 && eight.All(m => m.Songs.Length == 40) && eight[0].Id == "genre-genre3" && eight[0].Songs.Any(s => s.Id == "K3-7")
        && Order(Mixes.GenreMixes(large, [], ["K3-7"], [], "2026-12-30")) == Order(eight)
        && Order(Mixes.GenreMixes(large, [], ["K3-7"], [], "2026-12-31")) != Order(eight)
        && Mixes.GenreMixes(large[..3], [], [], [], "x").Length == 0, "Genre-Mixe: höchstens 8 zu je 40, gehörte Genres zuerst, je Tag gleich");
    Check(Mixes.OfGenre(library, "rock", new Random(1)).Length == 24 && Mixes.OfGenre(library, "Rock / Pop", new Random(1), 10).Length == 10
        && Mixes.OfGenre(library, "  ", new Random(1)).Length == 0, "Genre als Playlist: alle passenden Titel, bis 100");

    var artists = Mixes.TopArtists(library, ["Gamma-3", "Delta-0"], [], []);
    var seeds = Mixes.RadioSeeds(library, listened, ["Gamma-3", "Delta-0"], ["Echo-1", "Echo-2"], artists, "2026-12-30");
    var songSeeds = seeds.Where(s => s.Kind == MixKind.SongRadio).ToArray();
    var artistSeeds = seeds.Where(s => s.Kind == MixKind.ArtistRadio).ToArray();
    Check(songSeeds.Length == 5 && artistSeeds.Length == 2 && seeds[0].Id == "radio-song-0" && seeds[1].Id == "radio-artist-1" && seeds[2].Id == "radio-song-2"
        && songSeeds.Select(s => s.Artist).Distinct().Count() == 5 && !artistSeeds.Select(s => s.Name).Intersect(songSeeds.Select(s => s.Artist)).Any()
        && artistSeeds.All(s => s.Own.Length == 8 && s.Title == s.Own[0].Title),
        "Radios: je 5 Titel und Künstler abwechselnd, kein Künstler doppelt");
    var seed = new RadioSeed("radio-artist-1", MixKind.ArtistRadio, "Alpha", "Alpha", "Alpha 0", [Own("Alpha", 0), Own("Alpha", 1), Own("Alpha", 2)]);
    var similar = Enumerable.Range(0, 9).Select(n => Net("Neu " + n, "N" + n)).Prepend(Net("Alpha 0", "Alpha")).Append(Net("Neu 1", "N1")).ToArray();
    var radio = Mixes.Radio(seed, similar, e => e.Name == "Neu 4" ? "Beta-4" : null)!;
    var played = radio.Songs.Select(s => s.Id ?? new CatalogEntry(s.Row!.Value).Name).ToArray();
    Check(played.SequenceEqual(["Alpha-0", "Neu 0", "Neu 1", "Neu 2", "Alpha-1", "Neu 3", "Beta-4", "Neu 5", "Alpha-2", "Neu 6", "Neu 7", "Neu 8"])
        && radio is { Name: "Alpha", Kind: MixKind.ArtistRadio, Id: "radio-artist-1" } && radio.Artists.SequenceEqual(["Alpha", "N0", "N1", "N2", "N3", "N4"])
        && Mixes.Radio(seed, similar[..8], _ => null) == null, "Radio: Ausgangstitel vorn, eigene eingestreut, ab 8 ähnlichen");
    Check(radio.Subtitle == "Mit Alpha, N0, N1 und mehr" && radio.Rhythm == "Jeden Tag neu" && radio.Tint == 0xAFB0FF
        && new Mix("Dein Mixtape 1", ["A", "B", "C", "D"], []) is { Subtitle: "A, B, C", Tint: 0xFF4632 }
        && Mixes.Top(many)!.Tint == 0xFFD24C && new Mix("Mix der Woche", [], []) { Kind = MixKind.Weekly }.Rhythm == "Neu jeden Montag",
        "Mixe: Unterzeile, Rhythmus und Farbe wie in der Apple-App");

    var file = Path.Combine(AppContext.BaseDirectory, "taste.json");
    MixStore.Save(file, new MixBook("s", "u", false)
    {
        ExtrasDay = "2026-12-30", Top = Mixes.Top(many), Genres = genres, Radios = [radio],
        Weekly = new Mix("Mix der Woche", [], [new("1")])
    });
    var book = MixStore.Load(file, "s", "u", false);
    Check(book.ExtrasDay == "2026-12-30" && book.Top!.Kind == MixKind.Top && Order(book.Genres) == Order(genres)
        && book.Radios is [{ Id: "radio-artist-1" }] && book.Weekly!.Kind == MixKind.Weekly, "Mixe: Meistgehört, Genres und Radios bleiben gemerkt");
    MixStore.Clear(file);

    var server = new Answers(HttpStatusCode.OK, path => path.EndsWith("/playlists") ? """{"name":"Meistgehört · 30.12"}""" : "{}");
    using var api = new Downtify("https://demo.invalid/", server);
    Playlist[] existing = [new("Andere", [], true, true, true, null, false)];
    var made = await api.SaveAsPlaylist("Meistgehört · 30.12.", ["a"], existing, default);
    var again = await api.SaveAsPlaylist("andere", ["b"], existing, default);
    Check(made == "Meistgehört · 30.12" && again == "Andere" && server.Asked.SequenceEqual(
        ["POST /api/v1/playlists", "POST /api/v1/playlists/tracks", "POST /api/v1/playlists/tracks"]),
        "Als Playlist speichern: erst anlegen, dann füllen; vorhandene nur ergänzen");
}

// Subsonic-Server wie Navidrome: Erkennung, Anmeldung ohne Passwort auf der Leitung, Mediathek und Playlists.
{
    const string secret = "geh+eim & lang";
    var (token, salt) = Subsonic.Credentials(secret);
    Check(token == Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(secret + salt)))
        && salt.Length == 32 && Subsonic.Credentials(secret).Salt != salt, "Subsonic: Prüfwert aus Passwort und neuer Zufallszahl");

    var sonic = new SonicServer();
    Check(await Downtify.LocateAsync("https://sonic.invalid/", default, sonic) == "https://sonic.invalid/"
        && sonic.Asked.All(a => !a.Query.ContainsKey("u") && !a.Query.ContainsKey("t")), "Subsonic wird erkannt, ohne Zugangsdaten zu senden");

    var moved = new Forwarding(url => url.Host == "old.invalid" ? (302, "https://new.invalid/app/")
        : url.AbsolutePath == "/rest/ping.view" ? (200, """{"subsonic-response":{"status":"failed"}}""") : (404, ""));
    Check(await Downtify.LocateAsync("https://old.invalid/", default, moved) == "https://new.invalid/", "Subsonic wird auch hinter Weiterleitungen gefunden");
    var downgraded = new Forwarding(url => url.Scheme == "https" ? (302, "http://plain.invalid/") : (200, """{"subsonic-response":{}}"""));
    await Reject<InvalidDataException>(() => Downtify.LocateAsync("https://secure.invalid/", default, downgraded), "Subsonic: nie von https auf http");

    using var sub = new Downtify("https://sonic.invalid/", sonic);
    var wrongPassword = "";
    try { await sub.ConnectAsync("Anna", "falsch", null, null, default); }
    catch (ApiException ex) when (ex.Status == HttpStatusCode.Unauthorized) { wrongPassword = ex.Message; }
    Check(wrongPassword == "Benutzername oder Passwort ist falsch.", "Subsonic: falsches Passwort");
    using (var sonicByCode = new Downtify("https://sonic.invalid/", sonic))
    {
        var sonicRefused = "";
        try { await sonicByCode.ConnectAsync("", "", "1234-5678", null, default); }
        catch (InvalidDataException ex) { sonicRefused = ex.Message; }
        Check(sonicRefused == "Kopplungscodes gibt es nur bei Downtify.", "Subsonic kennt keine Kopplungscodes");
    }

    sonic.Asked.Clear();
    using var mine = new Downtify("https://sonic.invalid/", sonic);
    var login = await mine.ConnectAsync("Anna", SonicServer.Password, null, null, default);
    Check(mine.IsSubsonic && login.Salt is { Length: 32 } && login.Token.Length == 32 && login.ServerId == "subsonic|https://sonic.invalid/"
        && mine.LibraryOnly && mine.CanEdit && mine.HasLyrics && mine.CanSign && !mine.HasPodcasts && !mine.SignedIn, "Subsonic: Anmeldung und Fähigkeiten");

    sonic.Asked.Clear();
    Check(await mine.RecentlyPlayed(null, new Dictionary<string, (string, RecentSong[])>(), default) == null
        && sonic.Asked.Select(a => a.Method).SequenceEqual(["getAlbumList2", "getAlbum"]) && (await mine.Release(["x"])).Length == 0,
        "Subsonic: gehörte Titel mit der eigenen Anmeldung, ohne weiteren Zugang");
    sonic.Asked.Clear();

    var songs = await mine.LibraryAsync(false, default);
    var opener = songs[0];
    Check(songs.Length == 503 && sonic.Asked.Count(a => a.Method == "search3") == 2 && opener is
        { Title: "Lied 0", Artist: "A, B", CoverId: "al-0", HasCover: true, Disc: 2, TrackNumber: 1, Codec: "opus", NeedsConversion: true, Bitrate: 128000, ReleaseDate: "1999" }
        && opener.Added == 1704103200 && songs[1] is { NeedsConversion: false, Disc: 1, Artist: "Solo" }, "Subsonic: Mediathek in Seiten, mit Cover, CD und Format");
    var disc = Music.Albums(songs.Take(3).ToArray())[0].Tracks;
    Check(disc.Select(t => t.Id).SequenceEqual(["s1", "s2", "s0"]), "Alben mit mehreren CDs in der richtigen Reihenfolge");

    var play = await mine.StreamAsync(opener, default);
    var raw = await mine.StreamAsync(songs[1], default);
    Check(play.Query.Contains("format=mp3") && play.Query.Contains("maxBitRate=192") && raw.Query.Contains("format=raw")
        && raw.AbsolutePath == "/rest/stream", "Subsonic: umwandeln nur, was nötig ist");
    Check(Offline.Ext(opener) == ".mp3" && Offline.Ext(songs[1]) == ".flac", "Offline: umgewandelte Titel heißen wie ihr Format");
    var thin = await mine.CompactAsync(songs[1], default);
    Check(thin!.AbsolutePath == "/rest/stream" && thin.Query.Contains("format=mp3") && thin.Query.Contains("maxBitRate=256"),
        "Subsonic: Daten sparen als MP3 mit 256 kbit/s");
    await mine.CoverAsync(opener, default, 300);
    Check(sonic.Asked[^1] is { Method: "getCoverArt" } art && art.Query["id"] == "al-0", "Subsonic: Cover über die Cover-Kennung");

    var lists = await mine.Playlists(default);
    Check(lists.Select(p => p.Name).SequenceEqual(["Mix", "Mix (2)", "Fremd"]) && lists[1] is { Title: "Mix", RemoteId: "p2", Manual: true, Mine: true }
        && lists[2] is { Mine: false, Manual: false, Writable: false } && lists[0].TrackIds.SequenceEqual(["s1", "s2", "s1"]),
        "Subsonic: Playlists, gleiche Namen unterschieden");
    await mine.Remove(lists[0], [("s1", 1)], default);
    Check(sonic.Asked[^1] is { Method: "updatePlaylist" } gone && gone.Values("songIndexToRemove").SequenceEqual(["2"]), "Subsonic: das gemeinte Vorkommen entfernen");
    var created = await mine.Create("A+B & C", default);
    Check(created.RemoteId == "neu" && sonic.Asked[^1].Query["name"] == "A+B & C", "Subsonic: Sonderzeichen im Namen");
    await mine.Order(lists[1], ["s2", "s1"], default);
    Check(sonic.Asked[^1] is { Method: "createPlaylist" } reordered && reordered.Query["playlistId"] == "p2" && reordered.Values("songId").SequenceEqual(["s2", "s1"]), "Subsonic: umsortieren");
    await mine.Order(lists[0], [], default);
    Check(sonic.Asked[^1].Values("songIndexToRemove").SequenceEqual(["0", "1", "2"]), "Subsonic: leeren");
    await mine.Add(created, Enumerable.Range(0, 500).Select(i => "s" + i).ToArray(), default);
    Check(sonic.Asked[^1] is { Verb: "POST" } big && big.Values("songIdToAdd").Length == 500, "Lange Listen gehen im Rumpf mit");

    var text = await mine.Text(opener, default);
    Check(Line.Parse(text).Select(l => (l.Seconds, l.Words)).SequenceEqual([(1.0, "eins"), (62.5, "zwei")]), "Subsonic: Liedtext mit Zeitmarken und Versatz");
    var (measured, missing) = await mine.TrackLoudness(opener, default);
    Check(measured is { Lufs: -11, Peak: 0 } && !missing, "Subsonic: Lautstärke aus ReplayGain");
    await mine.Listen("s1", Guid.NewGuid(), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), default);
    Check(sonic.Asked[^1] is { Method: "scrobble" } heard && heard.Query["time"] == "1767225600000" && heard.Query["submission"] == "true", "Subsonic: gehörte Titel melden");
    Check((await mine.Favorites(default)).SequenceEqual(["s2", "s1"]), "Subsonic: Favoriten, neueste zuerst");

    var before = sonic.Asked.Count;
    var blocked = new List<string>();
    foreach (Func<Task> call in new Func<Task>[] { () => mine.Get("api/me", default), () => mine.SignInWeb("Anna", SonicServer.Password, default),
        () => mine.Podcasts(default), () => mine.Jobs(default) })
        try { await call(); blocked.Add("durch"); }
        catch (ApiException ex) { blocked.Add(ex.Message); }
    Check(blocked.All(m => m == "Das geht nur mit Downtify.") && sonic.Asked.Count == before, "Was nur Downtify kann, sendet nichts");
    Check(sonic.Sent.All(s => !s.Contains("richtig") && !s.Contains("?p=") && !s.Contains("&p=")), "Das Passwort geht nie hinaus");

    sonic.Asked.Clear();
    using var later = new Downtify("https://sonic.invalid/", sonic);
    later.Resume(login, later.Features);
    await later.LibraryAsync(false, default);
    Check(sonic.Asked[0] is { Method: "ping.view" } open && !open.Query.ContainsKey("t") && later.LibraryOnly && later.Verified,
        "Gemerkte Anmeldung: erst ohne Zugangsdaten prüfen");
    sonic.Changed = true;
    HttpStatusCode? status = null;
    try { await later.Playlists(default); }
    catch (HttpRequestException ex) { status = ex.StatusCode; }
    Check(status == HttpStatusCode.Unauthorized, "Geändertes Passwort meldet ab");
    sonic.Changed = false;
    sonic.ByAlbum = true;
    Check((await mine.LibraryAsync(false, default)).Select(t => t.Id).SequenceEqual(["s0", "s1"]), "Ältere Server: Mediathek Album für Album");
}

// Playlist sortieren: eigene Reihenfolge, Name, Künstler, Album, Erscheinungsdatum; je Playlist gemerkt.
{
    Track SortRow(string id, string title, string artist, string album, string? date, int disc = 1, int number = 1) =>
        new(id, title, artist, album, 1, TrackNumber: number) { ReleaseDate = date, Disc = disc };
    Track[] list = [SortRow("1", "Ceta", "Zed", "B", null), SortRow("2", "alpha", "Mia", "A", "2001", 2, 1), SortRow("3", "Beta", "Mia", "A", "2020", 1, 2)];
    string SortedIds(SortKey key, bool reverse = false) => string.Concat(Sorting.Playlist(list, new(key, reverse)).Select(t => t.Id));
    Check(SortedIds(SortKey.Default) == "123" && SortedIds(SortKey.Title) == "231" && SortedIds(SortKey.Artist) == "231" && SortedIds(SortKey.Album) == "321"
        && SortedIds(SortKey.Released) == "321" && SortedIds(SortKey.Default, true) == "321" && SortedIds(SortKey.Title, true) == "132", "Playlist sortieren wie Apple Music");
    var file = Path.Combine(Path.GetTempPath(), "jc-sort-" + Guid.NewGuid() + ".json");
    var sortKept = Settings.Load(file);
    sortKept.SortPlaylist("Alt", new(SortKey.Released, true));
    sortKept.Save(file);
    var again = Settings.Load(file);
    again.RenamePlaylistSort("Alt", "Neu");
    again.Save(file);
    var sortAfter = Settings.Load(file);
    Check(sortAfter.PlaylistSort("Neu") == new SortChoice(SortKey.Released, true) && sortAfter.PlaylistSort("Alt") == new SortChoice(),
        "Sortierung bleibt über den Neustart und zieht beim Umbenennen mit");
    sortAfter.SortPlaylist("Neu", new());
    Check(sortAfter.Sorting.Count == 0, "Die eigene Reihenfolge braucht keinen Eintrag");
    sortAfter.SortPlaylist("Lang", new(SortKey.Duration, true));
    Check(sortAfter.PlaylistSort("Lang") == new SortChoice(), "Eine gespeicherte Dauer-Wahl fällt auf die Playlist-Reihenfolge zurück");
    File.Delete(file);
}

// Mehrere bearbeiten: was im leeren Feld steht, was geändert wird, und in Paketen zu 20.
{
    Track[] tagPair = [new("t1", "Eins", "A", "Alt", 1) { Genre = "Pop" }, new("t2", "Zwei", "B", "Alt", 1) { Genre = "Pop" }];
    Check(Downtify.CurrentTag(tagPair, t => t.Album) == "Alt" && Downtify.CurrentTag(tagPair, t => t.Artist) == "Verschieden"
        && Downtify.CurrentTag(tagPair, t => t.Genre) == "Pop" && Downtify.CurrentTag(tagPair, t => t.AlbumArtist) == ""
        && Downtify.CurrentTag([], t => t.Album) == "", "Mehrere bearbeiten: der jetzige Wert oder „Verschieden“");
    Check(Downtify.TagChanges("", " Neu ", "   ", "1999", "") is { Count: 2 } tagOnly && tagOnly["album"] == "Neu" && tagOnly["release_date"] == "1999"
        && Downtify.TagChanges("A", "B", "C", "D", "E").Keys.SequenceEqual(["artist", "album", "album_artist", "release_date", "genre"]),
        "Leere Felder bleiben, wie sie sind");

    var tagServer = new TagServer();
    using var tagger = new Downtify("https://demo.invalid/", tagServer);
    var tagSeen = new List<int>();
    var tagWanted = Downtify.TagChanges("", "Neu", "", "", "");
    var tagIds = Enumerable.Range(0, 45).Select(i => "t" + i).ToArray();
    var tagDone = await tagger.EditTracks(tagIds, tagWanted, tagSeen.Add, default);
    Check(tagServer.Sent.SequenceEqual([20, 20, 5]) && tagSeen.SequenceEqual([20, 40, 45]) && tagDone is { Written: 45, Errors.Length: 0 }
        && tagServer.Body.Contains("\"changes\":{\"album\":\"Neu\"}"), "Mehrere bearbeiten in Paketen zu 20, mit Fortschritt");
    tagServer.Sent.Clear();
    var tagPartly = await tagger.EditTracks(["t1", "gesperrt", "weg"], tagWanted, null, default);
    Check(tagPartly.Written == 1 && tagPartly.Errors.SequenceEqual(["Die Datei ist schreibgeschützt.", "Server: Track not found"]),
        "Einzelne Titel, die nicht gehen, werden gemeldet");
    tagServer.Sent.Clear();
    tagServer.DownAfter = 1;
    var tagHalf = await tagger.EditTracks(tagIds, tagWanted, null, default);
    Check(tagHalf is { Written: 20, Errors: ["Der Server ist nicht erreichbar."] } && tagServer.Sent.Count == 1,
        "Bricht die Verbindung ab, ist Schluss und das Geschriebene zählt");
}

// Bild einer beobachteten Playlist: vom Server selbst, als Verweis auf den Dienst oder gar keins.
{
    var coverServer = new WatchCoverServer();
    using var looker = new Downtify("https://demo.invalid/", coverServer);
    var coverSaved = await looker.WatchCover(1, default);
    var coverAway = await looker.WatchCover(2, default);
    var coverNone = await looker.WatchCover(3, default);
    var coverPlain = await looker.WatchCover(4, default);
    Check(coverSaved.Bytes.SequenceEqual(new byte[] { 1, 2, 3 }) && coverSaved.Elsewhere == null, "Beobachtung: gespeichertes Cover kommt vom Server");
    Check(coverAway is { Bytes.Length: 0, Elsewhere: "https://bilder.invalid/top.jpg" }, "Beobachtung: Verweis auf den Dienst wird gemeldet, nicht verfolgt");
    Check(coverNone is { Bytes.Length: 0, Elsewhere: null } && coverPlain is { Bytes.Length: 0, Elsewhere: null }, "Beobachtung: ohne Bild oder ohne HTTPS bleibt es leer");
}

// Spulen: Der Balken springt nicht zurück.
{
    var t = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    var hold = new SeekHold();
    Check(hold.Shown(12, t) == 12, "Spulen: ohne Sprung gilt, was der Player meldet");
    hold.Start(153.9, t);
    var during = hold.Shown(33.4, t.AddMilliseconds(400));
    hold.Done(33.4);
    var earlier = hold.Shown(33.4, t.AddMilliseconds(500));
    hold.Done(154.1);
    Check(during == 153.9 && earlier == 153.9 && hold.Shown(154.3, t.AddSeconds(1)) == 154.3, "Spulen: bis der Player dort ist, gilt die gewählte Stelle");
    hold.Start(90, t);
    Check(hold.Shown(10, t.AddSeconds(2)) == 90 && hold.Shown(10, t.AddSeconds(3)) == 10, "Spulen: kommt keine Antwort, gilt nach drei Sekunden wieder der Player");

    PlayerSession Reported(double at, string track = "t1") => new("dev2:x", "PC", new RemoteSong(track, "Lied") { Duration = 300 }, at, false, null, []);
    RemoteClock At100()
    {
        var fresh = new RemoteClock(Reported(100), t);
        fresh.Seek(160, t.AddSeconds(1));
        return fresh;
    }
    var stale = At100();
    stale.Update(Reported(103), t.AddSeconds(3));
    stale.Update(Reported(104.6), t.AddSeconds(4.6));
    Check(Math.Abs(stale.Position(t.AddSeconds(4.6)) - 163.6) < .01, "Fernsteuerung: die alte Stelle vom Server holt den Balken nicht zurück");
    var heard = At100();
    heard.Update(Reported(161), t.AddSeconds(2.5));
    Check(heard.Position(t.AddSeconds(2.5)) == 161, "Fernsteuerung: meldet das Gerät die neue Stelle, gilt sie sofort");
    heard.Update(Reported(30), t.AddSeconds(4));
    Check(heard.Position(t.AddSeconds(4)) == 30, "Fernsteuerung: danach gilt wieder jede Meldung");
    var deaf = At100();
    deaf.Update(Reported(106), t.AddSeconds(6));
    Check(deaf.Position(t.AddSeconds(6)) == 106, "Fernsteuerung: führt das Gerät den Sprung nicht aus, gilt nach fünf Sekunden sein Stand");
    var small = At100();
    small.Seek(157, t.AddSeconds(8));
    small.Update(Reported(167), t.AddSeconds(10));
    Check(small.Position(t.AddSeconds(10)) == 159, "Fernsteuerung: auch ein kleiner Sprung bleibt stehen");
    var twice = At100();
    twice.Seek(200, t.AddSeconds(2));
    twice.Update(Reported(161), t.AddSeconds(3));
    var middle = twice.Position(t.AddSeconds(3));
    twice.Update(Reported(10, "t2"), t.AddSeconds(3.5));
    Check(middle == 201 && twice.Position(t.AddSeconds(3.5)) == 10, "Fernsteuerung: ein Zwischenstand zählt nicht, ein neuer Titel sofort");
    var pacing = new ActivityPace();
    var timed = new Track("t1", "Lied", "Wer", "Platte", 300);
    bool Told(double at, double second) => pacing.Due(new("playing", timed, at, 1), t.AddSeconds(second));
    Check(Told(10, 0) && !Told(12.5, 1) && Told(17, 3) && !Told(18, 4) && Told(16.5, 5),
        "Fernsteuerung: das gesteuerte Gerät meldet Sprünge ab zwei Sekunden sofort");
}

// Mausrad: gleitet zum Ziel und geht mit, wenn die Liste ihre Stelle selbst verschiebt.
{
    var wheelGlide = new Glide(0) { Target = 276 };
    var (wheelAt, wheelDone, wheelFrames, wheelForward) = (0.0, false, 0, true);
    while (!wheelDone && wheelFrames++ < 200) { var wheelNext = wheelGlide.Step(wheelAt, 1000, 16, out wheelDone); wheelForward &= wheelNext >= wheelAt; wheelAt = wheelNext; }
    Check(wheelDone && wheelAt == 276 && wheelForward, "Mausrad: die Fahrt kommt an, ohne zurückzulaufen");
    var tallGlide = new Glide(4000) { Target = 3724 };
    var tallBefore = tallGlide.Step(4000, 90000, 16, out _);
    var tallAfter = tallGlide.Step(tallBefore + 5000, 90000, 16, out _);
    Check(tallAfter < tallBefore + 5000 && tallAfter > tallBefore + 4900 && Math.Abs(tallGlide.Target - 8724) < .001,
        "Mausrad: verschiebt die Liste ihre Stelle, fährt es von dort weiter");
    var quickGlide = new Glide(0) { Target = 276 };
    var quickFirst = quickGlide.Step(0, 1000, 8, out _);
    Check(quickGlide.Step(0, 1000, 8, out _) > quickFirst && quickGlide.Target == 276,
        "Mausrad: eine noch nicht angekommene Stelle zählt nicht als Verschiebung");
    Check(new Glide(900) { Target = 1500 }.Step(900, 1000, 50, out _) <= 1000, "Mausrad: nie über das Ende hinaus");
}

// Lautstärkeregler: die Feder, mit der er gleitet, gegen die gemessenen Werte von iOS.
{
    double After(double milliseconds, int frames)
    {
        var spring = new Spring();
        spring.Aim(1);
        for (var i = 0; i < frames; i++) spring.Step(milliseconds / 1000 / frames);
        return spring.Value;
    }
    bool Near(double value, double wanted) => Math.Abs(value - wanted) <= .03;
    Check(Near(After(50, 3), .30) && Near(After(100, 6), .63) && Near(After(150, 9), .83) && Near(After(200, 12), .93)
        && Math.Abs(After(100, 1) - After(100, 24)) < 1e-9,
        "Regler: Feder nach 50, 100, 150 und 200 ms wie gemessen, bei jeder Bildrate gleich");
    var moving = new Spring();
    moving.Aim(.5);
    var highest = 0.0;
    var steps = 0;
    while (!moving.Resting && steps++ < 100) { moving.Step(1.0 / 60); highest = Math.Max(highest, moving.Value); }
    Check(moving.Value == .5 && highest <= .5 && steps is > 12 and < 36, "Regler: kommt ohne Überschwingen an und ruht dann");
    moving.Jump(0);
    moving.Aim(.4);
    for (var i = 0; i < 4; i++) moving.Step(1.0 / 60);
    var before = moving.Value;
    moving.Aim(.8);
    var carried = moving.Value == before;
    moving.Step(1.0 / 60);
    var onward = moving.Value - before;
    var rest = new Spring();
    rest.Jump(before);
    rest.Aim(.8);
    rest.Step(1.0 / 60);
    Check(carried && onward > rest.Value - before, "Regler: die nächste Stufe geht vom Stand mit Schwung weiter");
}

// Podcast-Bilder: die Sendung vom Server, die Folgen aus dem Feed.
{
    const string feed = "https://cast.example.test/shows/feed.xml";
    Check(PodcastArt.Address("https://b.example.test/a.jpg?x=1", feed) == "https://b.example.test/a.jpg?x=1"
        && PodcastArt.Address(" http://b.example.test/a.jpg ", null) == "http://b.example.test/a.jpg"
        && PodcastArt.Address("//b.example.test/a.jpg", null) == "https://b.example.test/a.jpg"
        && PodcastArt.Address("/img/a.jpg", feed) == "https://cast.example.test/img/a.jpg"
        && PodcastArt.Address("a.jpg", feed) == "https://cast.example.test/shows/a.jpg"
        && PodcastArt.Address("a.jpg", null) == null && PodcastArt.Address("file:///c:/a.jpg", feed) == null
        && PodcastArt.Address("", feed) == null && PodcastArt.Address(null, feed) == null,
        "Podcast-Bild: http, ohne Schema und neben dem Feed, aber nichts außerhalb des Netzes");
    const string xml = """
        <?xml version="1.0"?>
        <rss xmlns:itunes="http://www.itunes.com/DTDs/PodCast-1.0.dtd"><channel><itunes:image href="https://b.example.test/sendung.jpg"/>
        <item><guid> eins </guid><enclosure url="https://t.example.test/1.mp3" type="audio/mpeg"/><itunes:image href="eins.jpg"/></item><item><guid>zwei</guid><enclosure url="https://t.example.test/2.mp3"/><itunes:image href="https://b.example.test/zwei.jpg"/></item>
        <item><guid>drei</guid><enclosure url="https://t.example.test/3.mp3"/></item>
        <item><guid>kaputt &</guid></item></channel></rss>
        """;
    var images = PodcastArt.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml)), feed);
    Episode Ep(int id, string guid, string? file = null) => new(id, "Folge " + id, null, 60, 0, false, guid, file);
    var dressed = PodcastArt.Dress([Ep(1, "eins"), Ep(2, "anders", "https://t.example.test/2.mp3"), Ep(3, "drei"), Ep(4, "vier")], images);
    Check(dressed[0].ArtworkUrl == "https://cast.example.test/shows/eins.jpg" && dressed[1].ArtworkUrl == "https://b.example.test/zwei.jpg"
        && dressed[2].ArtworkUrl == null && dressed[3].ArtworkUrl == null,
        "Podcast-Feed: je Folge ihr Bild über GUID oder Tondatei, auch wenn der Feed weiter unten beschädigt ist");
    var cast = new Show(7, "Sendung", "Haus", 4, "https://b.example.test/sendung.jpg", feed);
    Check(Music.EpisodeTrack(cast, dressed[0]).CoverUrl == dressed[0].ArtworkUrl && Music.EpisodeTrack(cast, dressed[2]).CoverUrl == cast.ArtworkUrl
        && Music.EpisodeTrack(cast with { ArtworkUrl = "" }, dressed[2]).CoverUrl == null
        && new Shelf("Sendung", "", [Music.EpisodeTrack(cast, dressed[0])], Podcast: cast).Art?.CoverUrl == cast.ArtworkUrl
        && new Shelf("Sendung", "", [], Podcast: cast with { ArtworkUrl = null }).Art == null,
        "Podcast-Cover: die Folge ihr eigenes, sonst das der Sendung; die Sendung immer ihres");
    var stored = JsonSerializer.Deserialize<Episode>("""{"id":1,"title":"a","guid":"eins","enclosure_url":"https://t.example.test/1.mp3","published_at":""}""",
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
    Check(stored is { Guid: "eins", EnclosureUrl: "https://t.example.test/1.mp3", ArtworkUrl: null }, "Folge vom Server mit GUID und Tondatei lesen");
}

// Löschen: nur Dateien der eigenen Mediathek, in Paketen zu 200, mit Papierkorb oder endgültig.
{
    Track Doomed(int i, string? name = null) => new("r" + i, "Titel " + i, "A", "B", 1) { File = (name ?? "f" + i) + ".mp3" };
    Track[] lot = [.. Enumerable.Range(0, 450).Select(i => Doomed(i))];
    Check(Downtify.Deletable([lot[0], lot[0], Doomed(1) with { File = null }, Doomed(2) with { LocalPath = "C:/x.mp3" }, Doomed(3) with { Stream = new CatalogEntry(default) }])
        .Select(t => t.Id).SequenceEqual(["r0"]), "Löschen nur, was als Datei auf dem Server liegt, jedes einmal");

    var bin = new RemovalServer();
    using var remover = new Downtify("https://demo.invalid/", bin);
    var all = await remover.DeleteTracks(lot, default);
    Check(bin.Sent.SequenceEqual([200, 200, 50]) && all.Gone.Length == 450 && all is { Released: 0, Failed.Length: 0 }, "Endgültig löschen in Paketen zu 200");
    Track[] odd = [Doomed(1), Doomed(2, "geteilt"), Doomed(3, "fremd"), Doomed(4, "weg")];
    var some = await remover.DeleteTracks(odd, default);
    Check(some.Gone.Select(t => t.Id).SequenceEqual(["r1", "r2"]) && some.Released == 1
        && some.Failed.Select(f => f.Track.Id + " " + f.Reason).SequenceEqual(
            ["r3 Das darf nur ein Administrator oder wer den Titel geladen hat.", "r4 Die Datei ist nicht mehr da."]),
        "Gelöscht, nur aus der eigenen Mediathek entfernt und Fehlschläge je Datei");

    bin.Sent.Clear();
    var moved = await remover.TrashTracks(lot, default);
    Check(bin.Sent.SequenceEqual([200, 200, 50]) && bin.Confirmed.SequenceEqual(["c1", "c2", "c3"]) && moved.Gone.Length == 450,
        "Papierkorb: je Paket Vorschau und Bestätigung, auf die Vorschau wird gewartet");
    bin.Confirmed.Clear();
    lot[210] = lot[210] with { Id = "läuft" };
    moved = await remover.TrashTracks(lot, default);
    Check(moved.Gone.Length == 250 && moved.Failed.Length == 200 && moved.Failed[0].Reason.Contains("wird gerade abgespielt") && bin.Confirmed.Count == 2,
        "Läuft ein Titel, bleibt nur sein Paket liegen");
    lot[210] = Doomed(210);
    bin.DownAfter = 1;
    var half = await remover.DeleteTracks(lot, default);
    Check(half.Gone.Length == 200 && half.Failed.Length == 250 && half.Failed[^1].Reason == "Der Server ist nicht erreichbar.",
        "Bricht die Verbindung ab, zählt, was schon gelöscht ist");
    bin.DownAfter = 0;
    await Reject<HttpRequestException>(() => remover.DeleteTracks(lot, default), "Ohne Verbindung gleich ein Fehler");
    bin.DownAfter = null;
    Check(await remover.TrashAccess(default) == (true, false), "Papierkorb eingerichtet, aber nicht für dieses Konto");
    bin.Old = true;
    Check(await remover.TrashAccess(default) == (false, false), "Älterer Server ohne Papierkorb");
}

// Löschen auf dem Server, mit und ohne Papierkorb.
sealed class SonicServer : HttpMessageHandler
{
    public const string Password = "richtig&gut";
    public sealed record Call(string Verb, string Method, ILookup<string, string> All)
    {
        public Dictionary<string, string> Query { get; } = All.ToDictionary(g => g.Key, g => g.First());
        public string[] Values(string name) => All[name].ToArray();
    }
    public readonly List<Call> Asked = new();
    public readonly List<string> Sent = new();
    public bool Changed, ByAlbum;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
        var query = request.Method == HttpMethod.Post && body.Length > 0 ? body : request.RequestUri.Query.TrimStart('?');
        Sent.Add(request.RequestUri + " " + body + " " + request.Headers);
        var values = query.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
            .ToLookup(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
        if (!path.StartsWith("/rest/")) return new(HttpStatusCode.NotFound);
        var method = path[6..];
        var call = new Call(request.Method.Method, method, values);
        Asked.Add(call);
        HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
        { Content = new StringContent("{\"subsonic-response\":{\"status\":\"ok\"" + (content.Length > 0 ? "," + content : "") + "}}") };
        HttpResponseMessage Failed(int code) => new(HttpStatusCode.OK)
        { Content = new StringContent("{\"subsonic-response\":{\"status\":\"failed\",\"error\":{\"code\":" + code + ",\"message\":\"nein\"}}}") };
        if (!call.Query.TryGetValue("t", out var token)) return Failed(10);
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(Password + call.Query["s"])));
        if (token != expected || Changed) return Failed(40);
        static string Song(int i) => i == 0
            ? """{"id":"s0","title":" Lied 0 ","artists":[{"name":"A"},{"name":"B"}],"album":"Doppel","albumId":"d","coverArt":"al-0","discNumber":2,"track":1,"suffix":"OPUS","bitRate":128,"year":1999,"created":"2024-01-01T10:00:00.123456789Z","duration":100}"""
            : "{\"id\":\"s" + i + "\",\"title\":\"Lied " + i + "\",\"artist\":\"Solo\",\"album\":\"Doppel\",\"albumId\":\"d\",\"discNumber\":1,\"track\":" + i + ",\"suffix\":\"flac\",\"duration\":100}";
        switch (method)
        {
            case "search3":
                if (ByAlbum) return Json("\"searchResult3\":{}");
                var offset = int.Parse(call.Query["songOffset"]);
                return Json("\"searchResult3\":{\"song\":[" + string.Join(",", Enumerable.Range(offset, Math.Max(0, Math.Min(500, 503 - offset))).Select(Song)) + "]}");
            case "getAlbumList2": return Json("\"albumList2\":{\"album\":[{\"id\":\"d\"}]}");
            case "getAlbum": return Json("\"album\":{\"song\":[" + Song(0) + "," + Song(1) + "]}");
            case "getPlaylists": return Json("""
                "playlists":{"playlist":[{"id":"p1","name":"Mix","owner":"anna"},{"id":"p2","name":"Mix","owner":"Anna"},{"id":"p3","name":"Fremd","owner":"bo","readonly":true}]}
                """);
            case "getPlaylist": return Json("""
                "playlist":{"entry":[{"id":"s1"},{"id":"s2"},{"id":"s1"}]}
                """);
            case "createPlaylist": return Json("\"playlist\":{\"id\":\"neu\"}");
            case "getStarred2": return Json("""
                "starred2":{"song":[{"id":"s1","starred":"2025-01-01T00:00:00Z"},{"id":"s2","starred":"2026-01-01T00:00:00Z"}]}
                """);
            case "getLyricsBySongId": return Json("""
                "lyricsList":{"structuredLyrics":[{"synced":false,"line":[{"value":"nur so"}]},{"synced":true,"offset":500,"line":[{"start":1500,"value":"eins"},{"start":63000,"value":"zwei"}]}]}
                """);
            case "getSong": return Json("\"song\":{\"replayGain\":{\"trackGain\":-7,\"trackPeak\":1}}");
            case "getCoverArt": return new(HttpStatusCode.OK) { Content = new ByteArrayContent([0xFF, 0xD8, 1]) };
            default: return Json("");
        }
    }
}

sealed class WatchCoverServer : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var id = req.RequestUri!.AbsolutePath switch
        {
            "/api/monitor/playlists/1/cover" => 1, "/api/monitor/playlists/2/cover" => 2, "/api/monitor/playlists/3/cover" => 3,
            "/api/monitor/playlists/4/cover" => 4, var other => throw new InvalidOperationException(other)
        };
        var answer = new HttpResponseMessage(id == 1 ? HttpStatusCode.OK : id == 3 ? HttpStatusCode.NotFound : HttpStatusCode.Found) { RequestMessage = req };
        if (id == 1) answer.Content = new ByteArrayContent([1, 2, 3]);
        if (id is 2 or 4) answer.Headers.Location = new Uri((id == 2 ? "https" : "http") + "://bilder.invalid/top.jpg");
        return Task.FromResult(answer);
    }
}

sealed class TagServer : HttpMessageHandler
{
    public List<int> Sent = [];
    public string Body = "";
    public int? DownAfter;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (req.Method != HttpMethod.Patch || req.RequestUri!.AbsolutePath != "/api/v1/tracks/metadata/batch") throw new InvalidOperationException(req.RequestUri!.AbsolutePath);
        if (DownAfter is { } left) { if (left == 0) throw new HttpRequestException("weg"); DownAfter = left - 1; }
        Body = await req.Content!.ReadAsStringAsync(ct);
        var ids = JsonDocument.Parse(Body).RootElement.GetProperty("track_ids").EnumerateArray().Select(f => f.GetString()!).ToArray();
        Sent.Add(ids.Length);
        var results = ids.Select(id => (object)(id == "gesperrt" ? new { id, ok = false, error = "Audio file is read-only" }
            : id == "weg" ? new { id, ok = false, error = "Track not found" } : new { id, ok = true, error = "" }));
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { results }), System.Text.Encoding.UTF8, "application/json"), RequestMessage = req
        };
    }
}

sealed class RemovalServer : HttpMessageHandler
{
    public List<int> Sent = [];
    public List<string> Confirmed = [];
    public int? DownAfter;
    public bool Old;
    private int previews, waiting;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var path = req.RequestUri!.AbsolutePath;
        var body = req.Content == null ? default : JsonDocument.Parse(await req.Content.ReadAsStringAsync(ct)).RootElement.Clone();
        HttpResponseMessage Reply(object data, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(data), System.Text.Encoding.UTF8, "application/json"), RequestMessage = req };
        if (path.EndsWith("/capabilities")) return Old ? Reply(new { detail = "Not Found" }, HttpStatusCode.NotFound) : Reply(new { enabled = true, can_manage = false });
        if (req.Method == HttpMethod.Delete && path == "/delete/batch")
        {
            if (DownAfter is { } left) { if (left == 0) throw new HttpRequestException("weg"); DownAfter = left - 1; }
            var files = body.GetProperty("files").EnumerateArray().Select(f => f.GetString()!).ToArray();
            Sent.Add(files.Length);
            return Reply(new
            {
                results = files.ToDictionary(f => f, f => (object)(f.StartsWith("geteilt") ? new { released = true }
                    : f.StartsWith("fremd") ? new { deleted = false, error = "Only an admin or whoever downloaded it can delete this song" }
                    : f.StartsWith("weg") ? new { deleted = false, error = "File not found" } : new { deleted = true }))
            });
        }
        if (path == "/api/v1/library/trash/preview")
        {
            var ids = body.GetProperty("track_ids").EnumerateArray().Select(f => f.GetString()).ToArray();
            Sent.Add(ids.Length);
            if (ids.Contains("läuft")) return Reply(new { detail = new { code = "track_is_playing" } }, HttpStatusCode.Conflict);
            waiting = 1;
            return Reply(new { request_id = "p" + ++previews, state = "preparing" }, HttpStatusCode.Accepted);
        }
        if (path.StartsWith("/api/v1/library/trash/preview/"))
            return waiting-- > 0 ? Reply(new { state = "preparing" }) : Reply(new { state = "ready", preview = new { confirmation = "c" + path.Split('p')[^1] } });
        if (path == "/api/v1/library/trash/confirm") { Confirmed.Add(body.GetProperty("confirmation").GetString()!); return Reply(new { state = "pending" }, HttpStatusCode.Accepted); }
        return Reply(new { detail = "Not Found" }, HttpStatusCode.NotFound);
    }
}

// Ein Server, der Felder weglässt oder leer lässt.
sealed class Loose : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var path = req.RequestUri!.AbsolutePath;
        var json = path.EndsWith("/playlists") ? """[{"name":null,"track_ids":null,"visibility":null},null,{"name":"Da","track_ids":["t1",null]}]"""
            : path.EndsWith("/episodes") ? """{"episodes":[{"id":1,"title":null},null]}"""
            : path.EndsWith("/shows") ? """[{"id":1,"name":null,"author":null,"episode_count":2},null]"""
            : """{"track_ids":null}""";
        return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
    }
}

// „Gemerkt“ auf dem Server, wahlweise ablehnend oder nicht erreichbar.
sealed class SavedServer : HttpMessageHandler
{
    public List<SavedLink> Links = [];
    public List<string> Asked = [];
    public HttpStatusCode Status = HttpStatusCode.OK;
    public string Body = "";
    public string? Raw;
    public bool Down;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Asked.Add(req.Method + " " + req.RequestUri!.PathAndQuery);
        if (Down) throw new HttpRequestException("Kein Netz");
        if (Status != HttpStatusCode.OK) return new(Status) { Content = new StringContent("{\"detail\":\"nein\"}") };
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        if (req.Method == HttpMethod.Put)
        {
            Body = await req.Content!.ReadAsStringAsync(ct);
            var link = JsonSerializer.Deserialize<SavedLink>(Body, web)!;
            Links.RemoveAll(l => l.Url == link.Url);
            Links.Add(link);
        }
        if (req.Method == HttpMethod.Delete)
        {
            var url = Uri.UnescapeDataString(req.RequestUri.Query["?url=".Length..]);
            Links.RemoveAll(l => l.Url == url);
        }
        return new(HttpStatusCode.OK) { Content = new StringContent(Raw ?? JsonSerializer.Serialize(new { links = Links }, web)) };
    }
}

sealed class Answers(HttpStatusCode code, Func<string, string> body) : HttpMessageHandler
{
    public List<string> Asked = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Asked.Add(req.Method + " " + req.RequestUri!.AbsolutePath[req.RequestUri.AbsolutePath.IndexOf("/api/", StringComparison.Ordinal)..]);
        return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body(req.RequestUri.AbsolutePath)) });
    }
}
// Merkt sich jede Anfrage samt Inhalt und antwortet, was der Test vorgibt.
sealed class Recording : HttpMessageHandler
{
    public List<string> Asked = [];
    public string Body = "{}";
    public Func<string, HttpStatusCode>? Status;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var sent = req.Content == null ? "" : req.Content.Headers.ContentType?.MediaType == "application/json" ? await req.Content.ReadAsStringAsync(ct) : "…";
        Asked.Add(req.Method + " " + req.RequestUri!.PathAndQuery + " " + sent);
        return new(Status?.Invoke(req.RequestUri.AbsolutePath) ?? HttpStatusCode.OK)
        { Content = new StringContent(Body, System.Text.Encoding.UTF8, "application/json"), RequestMessage = req };
    }
}
// Server mit Weiterleitungen: je Adresse Status und Ziel; „downtify“ antwortet als Downtify.
sealed class Forwarding(Func<Uri, (int Status, string Data)> route) : HttpMessageHandler
{
    public List<(string Method, string Url, bool Signed)> Asked = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Asked.Add((req.Method.Method, req.RequestUri!.AbsoluteUri, req.Headers.Authorization != null || req.Headers.Contains("Cookie")));
        var (status, data) = route(req.RequestUri);
        var response = new HttpResponseMessage((HttpStatusCode)status);
        if (status is >= 300 and < 400) response.Headers.Location = new Uri(data, UriKind.RelativeOrAbsolute);
        else response.Content = new StringContent(data == "downtify"
            ? """{"product":"Downtify","api_version":1,"server_id":"test","capabilities":{"password_sign_in":true}}""" : data);
        return Task.FromResult(response);
    }
}
sealed class DeezerMock(string answer) : HttpMessageHandler
{
    // null stellt einen Netzfehler nach.
    public string? Answer = answer;
    public List<string> Asked = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Asked.Add(req.RequestUri!.AbsoluteUri);
        return Answer == null ? Task.FromException<HttpResponseMessage>(new HttpRequestException("Kein Netz"))
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer) });
    }
}

// Antwortet je nach Adresse; null stellt einen Netzfehler nach.
sealed class Routes(Func<string, string?> answer) : HttpMessageHandler
{
    public Func<string, string?> Answer = answer;
    public List<string> Asked = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Asked.Add(req.RequestUri!.AbsoluteUri);
        return Answer(req.RequestUri.AbsoluteUri) is { } body
            ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })
            : Task.FromException<HttpResponseMessage>(new HttpRequestException("Kein Netz"));
    }
}

sealed class Mock : HttpMessageHandler
{
    public bool Revoked, Empty, Down, Portal, Silent, Gone;
    public string OwnName = "Jellycloud Music";
    public List<(string Path, string? Bearer)> Asked = [];
    public List<(string Method, string Path, string Body)> Synced = [];
    public int Version = 1;
    public string Body = "", Path = "", Query = "", Device = "";
    public string? Range;
    public string? Cookie, Bearer, Radio;
    public List<int> Restored = [];
    private static HttpResponseMessage Reply(object data) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(data)) };
    private static object Listed(string name, bool manual = true) =>
        new { name, track_ids = new[] { "t1" }, manual, mine = true, can_edit_tracks = manual, liked = false, cover = name + ".jpg" };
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
        Asked.Add((path, Bearer));
        if (Down) throw new HttpRequestException("aus");
        if (Portal) return new(HttpStatusCode.Unauthorized);
        if (Silent) await Task.Delay(Timeout.Infinite, ct);
        if (path == "/music/api/auth/login")
        {
            var signedIn = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"user":{"username":"test","role":"admin"}}""") };
            signedIn.Headers.Add("Set-Cookie", "downtify_session=web-1; HttpOnly; Path=/");
            return signedIn;
        }
        // Grenzen wie beim echten Server: 100 Einträge je Seite, 200 Kennungen je Wiederherstellung.
        if (path == "/music/api/v1/library/trash")
        {
            int Asked(string name) => int.Parse(System.Text.RegularExpressions.Regex.Match(Query, name + @"=(\d+)").Groups[1].Value);
            var (offset, limit) = (Asked("offset"), Asked("limit"));
            if (limit > 100) return new(HttpStatusCode.UnprocessableEntity);
            return Reply(new { total = 250, size = 2500, items = Enumerable.Range(0, 250).Skip(offset).Take(limit).Select(i => new { id = "x" + i }) });
        }
        if (path == "/music/api/v1/library/trash/restore")
        {
            var count = JsonDocument.Parse(Body).RootElement.GetProperty("ids").GetArrayLength();
            if (count > 200) return new(HttpStatusCode.UnprocessableEntity);
            Restored.Add(count);
            return Reply(new { state = "restore_pending" });
        }
        // Mit Web-Sitzung kennt der Server das Gerät nicht, "current" bleibt beim eigenen Spieler falsch.
        if (path == "/music/api/playback/sessions")
            return Reply(new object[] { new { id = "dev1:me", current = false },
                new { id = "dev2:other", client = "Max iPhone", current = false, paused = true, position = 12.5, volume = 0.4,
                    track = new { track_id = "t2", title = "B", artist = "Y", duration = 11 },
                    queue = new { items = new[] { new { track_id = "t1" }, new { track_id = "t2" } }, index = 1 } },
                new { id = ":x", current = true } });
        if (path.StartsWith("/music/api/playback/sync", StringComparison.Ordinal))
        {
            Synced.Add((req.Method.Method, path, Body));
            return Reply(new { ok = true });
        }
        if (path is "/music/api/playback/command" or "/music/api/playback/transfer")
            return Gone ? new(HttpStatusCode.NotFound) { Content = new StringContent("""{"detail":"No such player"}""") } : Reply(new { ok = true });
        if (path == "/music/api/auth/status")
            return Reply(new { signed_in = true, via = "device", device = new { id = "dev1", name = OwnName } });
        if (path == "/music/api/auth/devices" && Cookie != null)
            return Reply(new[] { new { id = "dev2", platform = "ios" } });
        if (Cookie == "downtify_session=web-1")
            return path == "/music/api/forbidden"
                ? new(HttpStatusCode.Forbidden) { Content = new StringContent("""{"detail":"This needs an admin"}""") }
                : new(HttpStatusCode.OK) { Content = new StringContent("{}") };
        bool secure = !path.EndsWith("/server/info") && !path.Contains("/auth/");
        if (path == "/music/api/stream/file") Range = req.Headers.Range?.ToString();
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
            "/music/api/discover/listens" => new { ok = true },
            "/music/api/songs/search" => new object[] { new { name = "Lied", song_id = "abcdefghijk", duration = 205 } },
            "/music/api/v1/playlists" => new object[] { Listed("Erzeugt"), Listed("Eigen"), Listed("Alt"), Listed("Link", manual: false) },
            "/music/playlists" => new object[] {
                new { name = "Erzeugt", manual = true, explicit_cover = false }, new { name = "Eigen", manual = true, explicit_cover = true },
                new { name = "Alt", manual = true }, new { name = "Link", manual = false, explicit_cover = false } },
            _ => throw new Exception(path)
        };
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(data)) };
    }
}

// Ein Strom, der mittendrin abreißt.
sealed class Torn(byte[] bytes, int after) : MemoryStream(bytes, false)
{
    // MemoryStream leitet die Span-Varianten einer Unterklasse auf Read(byte[]) um; deshalb nur diese überschreiben.
    public override int Read(byte[] buffer, int offset, int count) => Position >= after ? throw new IOException("abgerissen") : base.Read(buffer, offset, (int)Math.Min(count, after - Position));
}
static class Dsp
{
    private const string Library = "JellycloudLoudness.dll";
    [System.Runtime.InteropServices.DllImport(Library, EntryPoint = "JcEqualizerCreate", CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
    public static extern IntPtr Create(uint rate, uint channels);
    [System.Runtime.InteropServices.DllImport(Library, EntryPoint = "JcEqualizerSet", CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
    public static extern void Set(IntPtr equalizer, double[] bands, int atOnce);
    [System.Runtime.InteropServices.DllImport(Library, EntryPoint = "JcEqualizerProcess", CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
    public static extern void Process(IntPtr equalizer, [System.Runtime.InteropServices.In, System.Runtime.InteropServices.Out] float[] samples, uint frames);
    [System.Runtime.InteropServices.DllImport(Library, EntryPoint = "JcEqualizerBand", CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
    public static extern double Band(IntPtr equalizer, int band);
    [System.Runtime.InteropServices.DllImport(Library, EntryPoint = "JcEqualizerDestroy", CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
    public static extern void Destroy(IntPtr equalizer);
}

// Der Push-Dienst, wie ihn die App sieht.
sealed class PushServer : HttpMessageHandler
{
    public readonly List<string> Asked = [];
    public HttpStatusCode Status = HttpStatusCode.OK;
    public bool Broken;
    public int Delay, Most;
    private int running;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Most = Math.Max(Most, Interlocked.Increment(ref running));
        try
        {
            var length = (await request.Content!.ReadAsByteArrayAsync(ct)).Length;
            Asked.Add($"{request.Method} {request.RequestUri} {request.Headers.Authorization} {request.Content.Headers.ContentType} {length}");
            if (Delay > 0) await Task.Delay(Delay, ct);
            return Broken ? throw new HttpRequestException("weg") : new(Status);
        }
        finally { Interlocked.Decrement(ref running); }
    }
}
