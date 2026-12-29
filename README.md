# Jellycloud Music für Windows

Nativer Musikplayer für Windows mit C#, WinUI 3, .NET 10 und Windows MediaPlayer. Er spielt die Mediathek eines [Downtify](https://github.com/henriquesebastiao/downtify)-Servers oder lokale Dateien ab. Das Logo ist eine Musiknote im Stil des Jellycloud Player. Die Anmeldeseite sieht aus wie die des Players; ihre leuchtende Note entsteht mit `Tools/Artwork.ps1`, die abstrakten Ersatzcover mit `Tools/Sleeves.ps1`.

## Installation

1. [`Jellycloud-Music-Setup.exe`](https://github.com/KaterBeratung/Jellycloud-Music/releases/latest/download/Jellycloud-Music-Setup.exe) herunterladen und starten. Alle Versionen stehen unter [Releases](https://github.com/KaterBeratung/Jellycloud-Music/releases).
2. Der Installer ist nicht signiert. Meldet Windows SmartScreen eine unbekannte App, führen „Weitere Informationen“ und „Trotzdem ausführen“ weiter.

Die Installation gilt für den aktuellen Benutzer und braucht keine Administratorrechte. Deinstalliert wird über die Windows-Einstellungen unter „Installierte Apps“. Anmeldung und Offline-Musik bleiben dabei unter `%LOCALAPPDATA%\JellycloudMusic` liegen. Das Programm ist für x64 gebaut und bringt .NET sowie das Windows App SDK mit.

Schließt sich die App von selbst, steht in `%LOCALAPPDATA%\JellycloudMusic\protokoll.log`, wie weit der Start kam und mit welchem Fehler er endete. Die Datei bleibt auf dem PC; Serveradresse, Konto und Schlüssel werden darin ersetzt.

## Updates

Die installierte App sucht nach dem Start und danach alle sechs Stunden in den Releases dieses Repos nach einer neuen Version. Gibt es eine, erscheint oben rechts „Update“. Geladen und installiert wird erst nach Bestätigung, danach startet die App neu. „Nach Updates suchen“ steht auf der Anmeldeseite, in den Einstellungen und unten links im Menü „…“. Die automatische Suche lässt sich in den Einstellungen abschalten.

## Start

- **Downtify** – Serveradresse einschließlich Protokoll und ggf. Unterpfad eintragen. HTTPS verwenden. Benutzername und Passwort eingeben oder den Code in Downtify unter Einstellungen › Apps erzeugen und „Mit Code anmelden“ wählen. [API-Dokumentation](https://downtify.henriquesebastiao.com/mobile-client-contract/)
- **Lokal** – „Lokale Musik öffnen“ wählen. Weitere Dateien lassen sich unten links über „…“ und „Dateien hinzufügen“ ergänzen. Die Auswahl gilt für die aktuelle Sitzung. Die App verändert keine Musikdateien.
- **Wiedergabe** – Titel anklicken oder die gefilterte Liste mit „Alle abspielen“ starten. Einmal gestartete Listen bleiben beim Suchen erhalten. Das Sortiermenü bietet je nach Ansicht Titel, Künstler, Album, Dauer, Neuzugang oder Titelanzahl, auch umgekehrt. Die Wahl wird je Ansicht gemerkt.
- **Konto** – Bei „Angemeldet bleiben“ liegt die Sitzung mit Windows-Datenschutz (DPAPI für den aktuellen Nutzer) unter `%LOCALAPPDATA%\JellycloudMusic\session.dat`. Das Passwort wird nicht gespeichert. Auch die übrigen Datendateien (`*.json`: Einstellungen, gemerkter Stand, Listen, Angaben der Offline-Titel) sind mit DPAPI an das Windows-Konto gebunden verschlüsselt; die Musikdateien nicht. Klartext früherer Versionen wird beim ersten Start umgeschrieben, ältere Versionen können die verschlüsselten Dateien nicht lesen. Beim nächsten Start öffnet die App gleich die Mediathek mit dem Stand vom letzten Mal und holt den neuen dahinter, ohne die Seite zu wechseln. Dafür liegen Titel, Playlists, Favoriten, Podcasts, Musikvideos und die Funktionen des Servers in `library.json` neben der Sitzung, ohne Zugangsschlüssel. Antwortet der Server nicht, bleibt der letzte Stand stehen; die App versucht es wieder, auch beim Zurückwechseln ins Fenster und über „Aktualisieren“. Cover kommen erst mit dem Server, bis dahin stehen Ersatzbilder da. Nur wenn der Server die Anmeldung ablehnt oder unter der Adresse ein anderer antwortet, erscheint wieder das Anmeldeformular. Gibt es noch keinen gemerkten Stand, wartet die App auf den Server und bietet bei Bedarf einen neuen Versuch, die Offline-Musik und „Anmeldung ändern“ an. Abmelden entfernt den lokalen Zugang und den gemerkten Stand. Ein Gerät lässt sich serverseitig in Downtify widerrufen.

## Musik hören und organisieren

Die Seitenleiste enthält oben Start, Suche, Entdecken und Downloads, darunter die Mediathek und die eigenen Playlists. Beobachten, Statistik und Verwaltung liegen unter „Mehr“. Ist eine Seite nach unten gescrollt, bleibt ihr Name oben stehen. Bei schmalen Fenstern zeigen die Symbole beim Darüberfahren ihren Namen. Unten links liegen die Einstellungen und das Menü für Aktualisieren und Abmelden, der Zurück-Knopf steht oben links auf jeder Unterseite. Künstler- und Albumnamen sind anklickbar, ein Rechtsklick öffnet das Menü zu Titel, Album oder Playlist. Coverreihen werden mit den Pfeilen an den Seiten durchgeblättert.

- **Start und Alben** – Das große Cover zeigt einen Eintrag aus der eigenen Mediathek. Der Pfeil wechselt das Album, die Infotaste öffnet die Titelliste. Die Überschriften der Coverreihen öffnen die vollständige Sammlung. Darunter folgen „Mixe aus deinen Playlists“ mit ähnlichen Titeln; die brauchen den Server und Internet.
- **Für dich gemixt** – Ganz oben auf der Startseite und unter „Playlists“ nach den eigenen Listen. Alles spielt sofort, geladen wird von selbst nichts. „Dein Mixtape 1–6“ gruppiert verwandte Künstler aus Favoriten, zuletzt Gehörtem, eigenen Playlists und Mediathek und mischt eigene mit neuen Titeln; jeden Tag neu. „Mix der Woche“ bringt jeden Montag bis zu 30 neue Titel, „Release Radar“ die Veröffentlichungen der letzten 60 Tage deiner meistgehörten Künstler (dafür fragt die App Deezer mit den Künstlernamen). „Neue Songs als Playlist laden“ holt nur, was noch nicht auf dem Server liegt.
- **Top 100 und Genre-Mixe** – „Top 100 Deutschland“ und „Top 100 Global“ von Deezer, nummeriert und auf Wunsch als Playlist zu laden. Die Genre-Mixe (Pop, Hip-Hop, Techno, Hardtekk und weitere) mischen jeden Tag bis zu 50 Titel aus passenden Playlists bei Deezer. Über „+“ kommt ein eigenes Genre dazu, ein Rechtsklick entfernt es. Erlaubt der Server nur die eigene Mediathek, gibt es nur Mixtapes aus eigenen Titeln.
- **Favoriten und Playlists** – Das Herz setzt einen Titel zu den Favoriten. Liegt er noch nicht auf dem Server, lädt das Herz ihn dorthin und merkt ihn vor; sobald er in der Mediathek steht, ist er Favorit. Die Vormerkung gilt sieben Tage, ein zweiter Klick nimmt sie zurück. Über „…“ in einer Zeile lassen sich Titel vormerken und Playlists zuordnen. Über „+“ unter Playlists lässt sich eine Liste erstellen. Im Kopf einer Playlist speichert der Pfeil neben „Abspielen“ die ganze Liste auf diesen PC (ein Haken, wenn alles da ist), ebenso beim Album; rechts stehen „Hinzufügen“, „Bearbeiten“, „Teilen“ und „Mehr“. Das Feld „Suchen“ (Strg+F) findet Titel, Künstler und Album; ein Treffer spielt die ganze Playlist ab dort. Playlists ohne eigenes Bild zeigen die ersten vier Cover verschiedener Alben. „Bearbeiten“ ändert Name und Bild, sortiert die Titel durch Ziehen und entfernt einzelne; bei importierten Listen nur den Namen. Unter „Mehr“ liegen ZIP-Download, Löschen und Kopieren. „In Playlist anzeigen“ im Titelmenü springt zu der Liste, in der ein Titel steht. Titel und Playlists lassen sich teilen: Bei Titeln kopiert die App einen Link von song.link, bei dem der Empfänger seinen Dienst wählt; dafür fragt sie Deezer nach Künstler und Titel. Playlists gibt es als Originallink (importierte), als Textliste mit Links oder als Freigabe für Benutzer des Servers. Filtern und Sortieren stehen direkt über jeder Liste, auch bei Alben, Künstlern und Playlists. Importierte Playlists haben zusätzlich „Neue Titel“: Bei Spotify vergleicht die App mit der Quelle, zeigt die fehlenden Titel und lädt sie nach Rückfrage; beobachtete Playlists prüft der Server sofort; ist keine Quelle gespeichert, fragt die App nach dem Link. Importierte Playlists löscht Downtify samt Audiodateien, wenn kein Papierkorb eingerichtet ist; die App fragt vorher nach. Schreibfunktionen richten sich nach den Rechten und Fähigkeiten der Downtify-Instanz. Mehrfache Vorkommen bleiben in der Liste erhalten. Im lokalen Modus gelten Favoriten und Playlists für die aktuelle Sitzung.
- **Player** – Auf das Cover oder eine freie Stelle der Leiste klicken, um Warteschlange, Liedtext, ähnliche Songs mit Titel- und Künstlerradio und die Angaben zum Titel zu öffnen. Titel und Künstler daneben führen zum Album und zum Künstler. Ein Rechtsklick auf Cover, Titel oder Künstler öffnet das Menü des laufenden Titels (dasselbe wie „…“), mit den Namen von Album und Künstler darunter. Die Warteschlange ist eine einzige Liste: oben der „Verlauf“ (was wirklich lief, höchstens 100, mit „Entfernen“; ein Klick reiht den Titel als Nächstes ein und springt hin), dann der laufende Titel, darunter Zufall, Wiederholen, „Endlos weiterspielen“ (∞) und ähnliche Titel, dann die eigenen Titel und dahinter die angehängten ähnlichen. Beim Öffnen und bei jedem neuen Titel steht der laufende oben, Hochscrollen zeigt den Verlauf. Sortiert wird durch Ziehen, entfernt mit Entf oder Rechtsklick. „Endlos weiterspielen“ hält hinter der eigenen Liste ähnliche Titel bereit (nachgefüllt, sobald weniger als 6 anstehen, 15 auf einmal); bei Wiederholen ruhen sie, und bei Radio, Podcasts und eigenen Dateien gibt es sie nicht. Zwei Finger seitwärts auf dem Touchpad über diesem Bereich springen weiter oder zurück. Wer angehalten weiterspringt, auch mit den Medientasten, bleibt angehalten. Beim Liedtext ist nur die gesungene Zeile hell; ein Klick auf eine Zeile springt dorthin. Wer selbst blättert, holt sie mit „Synchronisieren“ zurück, und mit − und + lässt sich der Text je Titel verschieben. Die Mischtaste geht durch „aus“, „Zufall“ und „smarte Wiedergabe“; beim Ausschalten kehrt die ursprüngliche Reihenfolge zurück. Smart heißt gemischt, und nach je drei folgenden Titeln kommt ein passender Vorschlag (höchstens zehn auf einmal), von denselben „Ähnlichen Titeln“ wie im Player. Möglichst kommt nichts, was schon dran war: Die App merkt sich die letzten 2000 gespielten und vorgeschlagenen Songs (andere Fassungen und „feat.“ zählen als derselbe); Bekanntes füllt nur auf, das am längsten nicht Gehörte zuerst. Vorschläge tragen ein Funkeln, lassen sich in der Warteschlange entfernen und werden nicht mit ihr gemerkt. Bei Radio, Podcasts, Videos und eigenen Dateien gibt es nur Zufall. Die Wiederholung wechselt zwischen Liste, einzelnem Titel und aus. Aktive Tasten sind farbig und haben einen Punkt. Die Lautstärke lässt sich auch mit dem Mausrad oder Touchpad über dem Regler verstellen, hier und auf dem anderen Gerät. Play-Knöpfe tragen die gewählte Akzentfarbe. Fährt man in der Taskleiste über das Fenster, liegen unter der Vorschau Tasten für Favorit, Zurück, Play/Pause und Weiter.
- **Zuletzt gehört und Statistik** – Die letzten 60 Titel dieser Sitzung stehen auf der Startseite, unter „Mehr“ liegt die Statistik des Servers mit Jahresrückblick. Bei laufender Verbindung meldet die App Hörvorgänge nach der Hälfte der Spieldauer oder nach vier Minuten.
- **Künstlerseiten** – Oben das runde Bild neben dem Namen, darunter Abspielen, Zufall und Beobachten. „Beliebt“ zeigt fünf Titel und auf Wunsch zehn, „Alle Titel“ bis zu 300 Treffer. Die Diskografie lässt sich nach Beliebt, Alben, Singles und EPs oder Samplern filtern, darunter folgen ähnliche Künstler und die Biografie. Künstler aus der Mediathek sehen genauso aus und zeigen ihre Titel und Alben.
- **Suche** – Eine Ansicht für beides: oben die Treffer der Mediathek (bis zu drei Künstler, vier Alben und fünf Titel, der Rest auf Knopfdruck), darunter die Treffer außerhalb. Die Mediathek filtert beim Tippen, der Katalog sucht nach einer kurzen Pause ab zwei Zeichen oder bei Enter. Spotify-, YouTube-, Deezer- und SoundCloud-Links einfügen und mit Enter öffnen. Erlaubt der Server nur die eigene Mediathek, gibt es keinen Katalog.
- **Entdecken** – Charts und Empfehlungen aus der eigenen Mediathek. Ein Klick spielt sofort: Liegt der Titel nicht in der Mediathek, holt der Server den Ton, ohne ihn zu speichern. Das kann einige Sekunden dauern; die wahrscheinlich nächsten Titel holt der Server deshalb schon vorab, immer einen nach dem anderen: die ersten Treffer einer Suche oder geöffneten Liste und die beiden nächsten der Wiedergabe. Die Wolke mit dem Pfeil nach oben lädt Titel, Alben, Playlists oder alle Veröffentlichungen eines Künstlers auf den Server. Nur Inhalte speichern, für die die nötige Erlaubnis vorliegt. Von oben nach unten stehen „Gemerkt“, die aktuellen Charts, die „Für dich“-Reihen, dann eine feste Auswahl an Playlists von Spotify und YouTube Music („Top-Listen“, „Hits“, „Nach Genre“) und die beliebten Playlists, Alben und Künstler. Die Suche findet die Auswahl auch, und ein Rechtsklick spielt oder lädt sie. „Merken“ auf der Seite einer Playlist oder eines Albums von Spotify, YouTube Music oder Deezer legt sie in die Reihe „Gemerkt“ ganz oben in „Entdecken“ und der Suche, ein Rechtsklick entfernt sie. Gespeichert wird im Konto auf dem Server; nimmt er das nicht an (Anmeldung mit Code, älterer Server), auf diesem PC.
- **Downloads und Beobachten** – Die Warteschlange des Servers mit Fortschritt und erneutem Versuch. Beobachtete Künstler und Playlists lädt Downtify von selbst nach.
- **Podcasts** – Suchen, abonnieren, Folgen laden und die Hörposition behalten.
- **Musikvideos** – Die gespeicherten Videos des Servers, eine Suche mit Vorschau und „Auf den Server laden“. Hat ein Titel ein Video, schaltet der große Player mit „Video ansehen“ um und zurück, mit Vollbild per Knopf oder Doppelklick. Dafür braucht Downtify ffmpeg. Eine Vorschau lädt der Server erst herunter, das kann dauern.
- **Schon auf dem Server?** – Gleicher Titel vom gleichen Künstler gilt als vorhanden, auch von einem anderen Album. Live-, Remix- und Akustikfassungen bleiben eigene Titel. Beim Abspielen wird die Datei auf dem Server bevorzugt.

- **Zwischenspeicher** – Was einmal ganz geladen war (Mediathek und gestreamte Titel, kein Radio, keine Videos und Podcasts), startet beim nächsten Mal von diesem PC, ohne den Server zu fragen. Die Grenze steht unter „Einstellungen“, „Zwischenspeicher“: Aus, 500 MB, 1 GB (voreingestellt), 2, 5 oder 10 GB; darüber geht zuerst, was am längsten nicht gehört wurde. Mediathek-Titel werden beim Abspielen mitgeschrieben; wurde gespult, holt die App am Ende des Titels nur das Fehlende. Meldet die Mediathek für einen Titel eine andere Größe oder Bitrate, lädt er neu. Abmelden leert den Zwischenspeicher, ohne „Angemeldet bleiben“ auch das Beenden. Er liegt unter `%LOCALAPPDATA%\JellycloudMusic\Cache`.
- **Lautstärke angleichen** – Schalter unter „Einstellungen“, „Wiedergabe“, voreingestellt aus. Downtify misst die Titel; die App holt je Titel die Werte und bringt ihn auf -14 LUFS, angehoben höchstens um 12 dB und nur so weit, dass Spitzen bei -1 dBTP bleiben. Titel ohne Messung, auch aus dem Netz, werden wie der Schnitt der bekannten behandelt, aber nie angehoben. Radio, Podcasts und Videos bleiben unverändert. Fehlt eine Messung und ist ein Administrator mit Passwort angemeldet, stößt die App höchstens einmal am Tag die Messung der Mediathek an.
- **Offline** – Der Pfeil nach unten an der Titelzeile oder „Auf diesem PC speichern“ unter „…“. Vorhandene Kopien werden bei der Wiedergabe bevorzugt. Für einen Neustart ohne Netzwerk „Angemeldet bleiben“ aktivieren. Dann ist auf der Anmeldeseite „Gespeicherte Musik offline öffnen“ erreichbar. Die Dateien unter `%LOCALAPPDATA%\\JellycloudMusic\\Offline` sind kontoabhängig abgelegt und unverschlüsselt. Abmelden entfernt den lokalen Zugang, die Kopien bleiben bis zum Entfernen über das Titelmenü erhalten.

## Downtify-Verbindung

Solange die App verbunden ist, meldet sie an Downtify, was läuft oder pausiert ist. Downtify zeigt das in der Live-Aktivität und kann Wiedergabe, Pause, Titelwechsel, Position und Lautstärke steuern. Änderungen an Mediathek, Playlists und Favoriten erscheinen von selbst. Beides lässt sich in den Einstellungen abschalten, ebenso das Melden gehörter Titel.

## Geräte

Spielt hier nichts und läuft mit deinem Konto anderswo Musik, zeigt die Player-Leiste diesen Titel mit einem Streifen „Wiedergabe über …“. Wiedergabe, Pause, Titelwechsel, Spulen und, wenn das Gerät eine meldet, die Lautstärke wirken dann auf das andere Gerät. Startest du hier einen Titel, ein Album, eine Playlist oder einen Mix, spielt er ebenfalls dort, solange das Gerät spielt oder von hier aus angehalten wurde; Radio, Podcasts und Musikvideos spielen hier und halten es an. War es schon pausiert („Pausiert auf …“), spielt das Gewählte hier. Meldet sich ein pausiertes Gerät nicht innerhalb von etwa 15 Sekunden, spielt der Titel ebenfalls hier. „Geräte“ in der Player-Leiste (oder ein Klick auf den Streifen) zeigt, wo die Musik gerade ist, und darunter die anderen Geräte: Ein Klick, und sie läuft dort an derselben Stelle weiter, mit „Dieser PC“ holst du sie her. Das geht mit Titeln der Mediathek und mit gestreamten (Mixe, Top 100, Suche), ohne Verwaltung und ohne Passwort; an den Browser-Player nur mit Titeln der Mediathek. Diese App lässt sich genauso fernsteuern, auch pausiert (bis 30 Minuten nach dem Anhalten), solange „Live-Aktivität und Fernsteuerung“ eingeschaltet ist.

Die App meldet sich als „Windows · Rechnername“ an; unten in der Liste lässt sich der Name ändern (bis 40 Zeichen). Sofort auf den Server übertragen wird er nur nach einer Anmeldung mit Passwort, sonst gilt er ab der nächsten Anmeldung.

## Verwaltung

„Verwaltung“ bündelt, was in Downtify sonst im Browser liegt: Konto und Anzeige, gekoppelte Geräte und Subsonic-Zugänge und ListenBrainz. Administratoren erhalten zusätzlich Papierkorb, Wartung und Doktor, Werkzeuge für Cover, Qualität und Sichtbarkeit, Sicherungen, die Server-Einstellungen, Benutzer mit Speichergrenzen, Aktivität, yt-dlp und Cookies, Benachrichtigungen und Radio. Wie im Browser braucht das eine Anmeldung mit Passwort; eine per Code gekoppelte App fragt beim ersten Zugriff danach. Das Passwort wird nicht gespeichert. Die Anmeldung frischt die App bei jedem Start auf; sie läuft erst ab, wenn die App 30 Tage nicht gestartet wurde.

## Einstellungen und Tastenkürzel

Die Einstellungen bieten vier Farbwelten aus dem Jellycloud Player, sechs Akzentfarben, „Endlos weiterspielen“ (voreingestellt an: nach der eigenen Liste laufen ähnliche Titel weiter), einen Einschlaf-Timer, „Lautstärke angleichen“, die Grenze des Zwischenspeichers, die Verwaltung des Offline-Speichers und darunter die Downtify-Einstellungen aus der Weboberfläche. Gespeichert werden sie unter `%LOCALAPPDATA%\JellycloudMusic\settings.json`, ebenso Fenstergröße, Lautstärke und die letzte Warteschlange.

| Taste | Wirkung |
| --- | --- |
| Leertaste | Wiedergabe oder Pause |
| Strg + Pfeil rechts / links | nächster / voriger Titel |
| Strg + F | Suche; auf Album und Playlist das Feld „Suchen“ |
| Strg + Komma | Einstellungen |
| Esc, Alt + Pfeil links, Zurück-Taste der Maus | zurück |

## Discord-Status

„Auf Discord anzeigen“ in den Einstellungen (voreingestellt aus) zeigt im Discord-Profil „Hört zu“ mit Titel, Interpret, Album und Laufzeit, direkt über die Pipe des Discord-Programms und ohne zusätzliche Pakete (`Core/DiscordPresence.cs`). Die Application ID steht dort als `ApplicationId`; ist sie leer, erscheint der Schalter nicht. Als Cover geht nur eine Adresse auf einem der dort genannten öffentlichen Bildserver mit. Bringt ein Titel keine mit, sucht `Core/DiscordCovers.cs` das Cover bei Deezer (nicht für Radio, Podcasts und Videos). Sonst erscheint das App-Symbol aus dem Developer Portal; seine Adresse steht in `Logo`.

## Info, Datenschutz und Lizenzen

Ganz unten in den Einstellungen führt „Info“ zu Version, Datenschutz und Lizenzen. Der Text zum Datenschutz steht in `Assets/Datenschutz.md`; die Seite unter `https://jellycloud.de/datenschutz/music/` soll dasselbe sagen. Wer ändert, was die App speichert oder wohin sie sich verbindet, passt ihn mit an. Nach einem Wechsel von Paketen oder SDK einmal bauen und `Tools/Licenses.ps1` ausführen: Das holt die Lizenztexte aus den Paketen nach `Assets/Licenses`.

## Ansichten mit Testdaten

[Startseite](Screenshots/home.png) · [Künstler](Screenshots/artists.png) · [Alben](Screenshots/albums.png) · [Playlist](Screenshots/detail.png) · [Player](Screenshots/now.png) · [Liedtext](Screenshots/text.png) · [Einstellungen](Screenshots/settings.png) · [Schmales Fenster](Screenshots/compact.png)

## Entwicklungsumgebung

Windows x64, .NET 10 SDK und eine Windows-Entwicklungsumgebung für WinUI 3. Die Projektmappe heißt `JellycloudMusic.sln`. Das Buildskript erkennt auch die lokale SDK-Installation unter `%LOCALAPPDATA%\JellycloudMusic-Tools\dotnet`. Für die erste Wiederherstellung wird Zugriff auf NuGet benötigt. Dazu die C++-Buildtools von Visual Studio (Workload „Desktopentwicklung mit C++“): Der Audioeffekt für „Lautstärke angleichen“ unter `Native` ist nativ und wird bei jedem Build mit übersetzt.

In T3 stehen Start, Build und Test bereit. In PowerShell im Projektordner funktionieren die folgenden Befehle.

```powershell
.\build.ps1 Build
.\build.ps1 Start
.\build.ps1 Test
.\build.ps1 Publish
.\build.ps1 Pack
.\build.ps1 Release
```

`Pack` erzeugt Installer und Update-Pakete unter `out\release`. `Release` führt zusätzlich die Tests aus und veröffentlicht alles als GitHub-Release. Dafür vorher `<Version>` in `JellycloudMusic.csproj` erhöhen, `RELEASE_NOTES.md` anpassen und den Stand nach `main` pushen. Den Zugang liest das Skript aus der GitHub CLI oder aus `VPK_TOKEN`.

Zum Testen eines Updates ohne Release ein Paket mit `-p:UpdateTest=true` veröffentlichen und packen. Nur solche Testpakete lesen den Ordner aus `JELLYCLOUD_UPDATE_DIR` statt GitHub.

Der optionale Integrationstest benötigt Node.js und ein zweites Terminal. Im ersten Terminal `node Tests\fixture.cjs` starten. Die Test-API lauscht nur auf 127.0.0.1 an Port 45819 und liefert stille WAV-Daten. Ausschließlich ausgedachte Zugangsdaten verwenden. Im zweiten Terminal mit .NET 10 SDK ausführen.

```powershell
dotnet run --project Tests\Checks.csproj -c Release -- --fixture
```

Danach den Testserver mit Strg+C beenden. Die Tests prüfen unter anderem die Erkennung der Dauer einer lokalen Datei und eines signierten Streams durch Windows. Die hörbare Ausgabe erfordert ein aktives Audiogerät.

## Prüfstand und Grenzen

Die lokale Test-API deckt auch die erweiterten Funktionen ab. Für den visuellen Debug-Test bei laufender Test-API und ohne gespeichertes Konto die Umgebungsvariable `JELLYCLOUD_UI_FIXTURE=1` für den Start des Debug-Builds setzen. Beim Start im Projektordner entstehen die mit WinUI gerenderten Ansichten unter `obj`. Der Release-Build enthält diesen Modus nicht.

Die App nutzt die Windows-Codecs. Signierte URLs werden für die Wiedergabe bevorzugt. Ohne diese Serverfunktion puffert die App Titel mit bekannter Größe bis 96 MiB im Arbeitsspeicher. Gestreamte Titel werden vor dem Start vollständig in den Arbeitsspeicher geladen. Für das Radio und, solange der Zwischenspeicher mitschreibt, für Titel der Mediathek reicht die App den Strom über eine Adresse nur auf diesem Rechner an den Windows-Player weiter. Keine Offline-Synchronisation von Aktionen, keine lückenlosen Übergänge.

Geprüft gegen einen lokal gestarteten Downtify 3.16.1 mit Testdateien, inklusive Suche, Stream, Download, Umbenennen, Löschen sowie Suche und Speichern von Musikvideos. Nicht prüfbar waren die hörbare Ausgabe und die Videowiedergabe mit Umschalten und Vollbild (kein Audiogerät, getrennte Sitzung) und alles, was Dienste voraussetzt, die dort fehlten: Navidrome, slskd, Deemix, ListenBrainz, Benachrichtigungen, Radio und Papierkorb.

[Downtify-API](https://downtify.henriquesebastiao.com/api-reference/)
