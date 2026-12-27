# Jellycloud Music für Windows

Nativer Musikplayer für Windows mit C#, WinUI 3, .NET 10 und Windows MediaPlayer. Er spielt die Mediathek eines [Downtify](https://github.com/henriquesebastiao/downtify)-Servers oder lokale Dateien ab. Das Wolkenlogo stammt aus dem Jellycloud Player. Die Schallplatte auf der Anmeldeseite entsteht mit `Tools/Artwork.ps1`, die abstrakten Ersatzcover mit `Tools/Sleeves.ps1`.

## Installation

1. `KaterBeratung.JellycloudMusic-win-Setup.exe` aus dem [neuesten Release](https://github.com/KaterBeratung/Jellycloud-Music/releases/latest) herunterladen und starten.
2. Der Installer ist nicht signiert. Meldet Windows SmartScreen eine unbekannte App, führen „Weitere Informationen“ und „Trotzdem ausführen“ weiter.

Die Installation gilt für den aktuellen Benutzer und braucht keine Administratorrechte. Deinstalliert wird über die Windows-Einstellungen unter „Installierte Apps“. Anmeldung und Offline-Musik bleiben dabei unter `%LOCALAPPDATA%\JellycloudMusic` liegen. Das Programm ist für x64 gebaut und bringt .NET sowie das Windows App SDK mit.

## Updates

Die installierte App sucht nach dem Start und danach alle sechs Stunden in den Releases dieses Repos nach einer neuen Version. Gibt es eine, erscheint oben rechts „Update“. Geladen und installiert wird erst nach Bestätigung, danach startet die App neu. „Nach Updates suchen“ steht auf der Anmeldeseite und unten links im Menü „…“.

## Start

- **Downtify** – Serveradresse einschließlich Protokoll und ggf. Unterpfad eintragen. HTTPS verwenden. Benutzername und Passwort eingeben oder den Code in Downtify unter Einstellungen › Apps erzeugen und „Code verwenden“ wählen. [API-Dokumentation](https://downtify.henriquesebastiao.com/mobile-client-contract/)
- **Lokal** – „Lokale Musik öffnen“ wählen. Weitere Dateien lassen sich unten links über „…“ und „Dateien hinzufügen“ ergänzen. Die Auswahl gilt für die aktuelle Sitzung. Die App verändert keine Musikdateien.
- **Wiedergabe** – Titel anklicken oder die gefilterte Liste mit „Alle abspielen“ starten. Einmal gestartete Listen bleiben beim Suchen erhalten. Die Sortiertaste wechselt zwischen ursprünglicher Reihenfolge, Titel, Interpret und Album.
- **Konto** – Bei „Angemeldet bleiben“ liegt die Sitzung mit Windows-Datenschutz (DPAPI für den aktuellen Nutzer) unter `%LOCALAPPDATA%\JellycloudMusic\session.dat`. Das Passwort wird nicht gespeichert. Abmelden entfernt den lokalen Zugang. Ein Gerät lässt sich serverseitig in Downtify widerrufen.

## Musik hören und organisieren

Die Seitenleiste enthält die Mediathek und die Serverfunktionen. Bei schmalen Fenstern zeigen die Symbole beim Darüberfahren ihren Namen. Unten links liegen Zurück und das Menü für Aktualisieren und Abmelden. Esc führt ebenfalls zurück.

- **Start und Alben** – Das große Cover zeigt einen Eintrag aus der eigenen Mediathek. Der Pfeil wechselt das Album, die Infotaste öffnet die Titelliste. Die Überschriften der Coverreihen öffnen die vollständige Sammlung.
- **Favoriten und Playlists** – Das Herz markiert den aktuellen Titel. Über „…“ in einer Zeile lassen sich Titel vormerken und Playlists zuordnen. Über „+“ unter Playlists lässt sich eine Liste erstellen. Schreibfunktionen richten sich nach den Rechten und Fähigkeiten der Downtify-Instanz. Mehrfache Vorkommen bleiben in der Liste erhalten. Im lokalen Modus gelten Favoriten und Playlists für die aktuelle Sitzung.
- **Player** – Unten links auf die Titelangabe klicken, um Warteschlange und Liedtext zu öffnen. Synchronisierte Zeilen folgen der Position und lassen sich zum Springen anklicken. Die Mischtaste mischt die Warteschlange einmalig. Die Wiederholung wechselt zwischen Liste, einzelnem Titel und aus.
- **Zuletzt gehört** – Die letzten 60 abgespielten Musiktitel dieser Sitzung. Bei laufender Serververbindung meldet die App Hörvorgänge nach der Hälfte der Spieldauer oder nach vier Minuten. Die Statistik der Weboberfläche ist für Geräte-Apps gesperrt.
- **Katalog und Serveraufträge** – Die Suche filtert zunächst lokal. Erst „Katalog durchsuchen“ oder Enter sendet die Suche an Downtify, sofern der Server dies zulässt. Ein Auftrag braucht eine weitere Bestätigung. Nur Inhalte speichern, für die die nötige Erlaubnis vorliegt. Die Auftragsseite fragt den Stand alle vier Sekunden ab. Nach Abschluss im Menü unten links die Mediathek aktualisieren.
- **Podcasts** – Abonnierte Sendungen und Episoden anzeigen. Eine fehlende Folge nach Bestätigung auf den Server laden. Die App meldet die Hörposition während der Wiedergabe und bei Pause. Der Server stellt den gespeicherten Stand beim nächsten Öffnen der Folgenliste bereit.
- **Offline** – „…“ beim Musiktitel und dann „Offline verfügbar machen“ wählen. Vorhandene Kopien werden bei der Wiedergabe bevorzugt. Für einen Neustart ohne Netzwerk „Angemeldet bleiben“ aktivieren. Dann ist auf der Anmeldeseite „Gespeicherte Musik offline öffnen“ erreichbar. Die Dateien unter `%LOCALAPPDATA%\\JellycloudMusic\\Offline` sind kontoabhängig abgelegt und unverschlüsselt. Abmelden entfernt den lokalen Zugang, die Kopien bleiben bis zum Entfernen über das Titelmenü erhalten.

## Ansichten mit Testdaten

[Startseite](Screenshots/home.png) · [Künstler](Screenshots/artists.png) · [Alben](Screenshots/albums.png) · [Playlist](Screenshots/detail.png) · [Player](Screenshots/now.png) · [Liedtext](Screenshots/text.png) · [Schmales Fenster](Screenshots/compact.png)

## Entwicklungsumgebung

Windows x64, .NET 10 SDK und eine Windows-Entwicklungsumgebung für WinUI 3. Die Projektmappe heißt `JellycloudMusic.sln`. Das Buildskript erkennt auch die lokale SDK-Installation unter `%LOCALAPPDATA%\JellycloudMusic-Tools\dotnet`. Für die erste Wiederherstellung wird Zugriff auf NuGet benötigt.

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

Die App nutzt die Windows-Codecs. Signierte URLs werden für die Wiedergabe bevorzugt. Ohne diese Serverfunktion puffert die App Titel mit bekannter Größe bis 96 MiB im Arbeitsspeicher. Bibliotheksänderungen werden über das Aktualisieren-Menü übernommen. Keine automatische Wiedergabe zwischen Geräten, keine Offline-Synchronisation von Aktionen, keine lückenlosen Übergänge. Auf diesem Entwicklungsrechner wurden ein Testserver und stille WAV-Daten verwendet. Ein aktives Audiogerät und ein echter Downtify-Server standen beim Test nicht zur Verfügung.

[Downtify-API](https://downtify.henriquesebastiao.com/api-reference/)
