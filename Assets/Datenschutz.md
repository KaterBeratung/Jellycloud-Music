Gilt für die App „Jellycloud Music“ auf Windows  
Stand: 31. Dezember 2026

Es gibt keine Analyse, keine Werbung und kein Tracking. Die App verbindet sich mit dem Server, den du selbst einträgst: Downtify oder ein Subsonic-Server wie Navidrome. Der Entwickler betreibt für die App keinen Server und speichert keine Daten über dich. Daneben sucht die App bei GitHub nach Updates, holt Bilder und manche Suchtreffer bei anderen Anbietern und fragt für einzelne Mixe Deezer. Nur wenn du es einschaltest, zeigt sie in Discord, was du hörst. Was das im Einzelnen heißt, steht unten.

## Verantwortlicher

Alexander Schulze  
Am Tyrol 3  
58675 Hemer  
E-Mail: info@jellycloud.de

## Auf deinem Gerät

Die App speichert in deinem Windows-Benutzerkonto, vor allem im Ordner %LOCALAPPDATA%\JellycloudMusic. Nichts davon geht an den Entwickler.

Die Datendateien, deren Namen auf .json enden, verschlüsselt die App mit dem Windows-Datenschutz (DPAPI) und bindet sie an dein Windows-Benutzerkonto. Unter einem anderen Konto lassen sie sich nicht lesen. Programme, die unter deinem eigenen Konto laufen, könnten sie aber ebenfalls entschlüsseln. Dateien früherer Versionen, die noch im Klartext liegen, verschlüsselt die App beim ersten Start. Musikdateien bleiben unverschlüsselt.

- Anmeldung, nur mit „Angemeldet bleiben“: Serveradresse, Kennung des Servers, Benutzername, der Zugangsschlüssel dieses Geräts und, nach einer Anmeldung mit Passwort, die Web-Sitzung für die Verwaltung samt deiner Rolle. Die Datei session.dat ist mit dem Windows-Datenschutz (DPAPI) für dein Benutzerkonto verschlüsselt. Dein Passwort wird nicht gespeichert. Bei einem Subsonic-Server liegt darin statt des Zugangsschlüssels ein Prüfwert aus deinem Passwort und einer Zufallszahl, samt dieser Zufallszahl. Die App schickt beides mit jeder Anfrage an diesen Server; das Passwort selbst sendet und speichert sie nicht.
- Mediathek für den schnellen Start, nur mit „Angemeldet bleiben“: Die Datei library.json enthält Titel, Playlists, Favoriten, Podcasts, Musikvideos, die Funktionen des Servers, Serveradresse und Benutzername. Sie ist verschlüsselt und enthält keinen Zugangsschlüssel.
- Mixe, nur mit „Angemeldet bleiben“: Die Datei mixes.json enthält die zuletzt zusammengestellten Titel von „Für dich gemixt“ samt „Meistgehört“, deinen Radios und deinen Genre-Mixen, die letzten 60 gehörten Titel, die Kennung deines Servers und deinen Benutzernamen. Sie ist verschlüsselt und enthält keinen Zugangsschlüssel.
- Vorgemerkte Favoriten, nur mit „Angemeldet bleiben“: Klickst du bei einem Titel, der noch nicht auf dem Server liegt, auf das Herz, merkt die App ihn in der Datei wishes.json vor: die Angaben zum Titel, den Zeitpunkt, die Kennung deines Servers und deinen Benutzernamen. Sie ist verschlüsselt und enthält keinen Zugangsschlüssel. Die Vormerkung entfällt, sobald der Titel als Favorit gesetzt ist, und verfällt nach sieben Tagen.
- Merkliste gespielter und vorgeschlagener Songs, nur mit „Angemeldet bleiben“: Die Datei played.json enthält Titel und ersten Interpreten der letzten 2000 Songs, die du abgespielt oder als Vorschlag der smarten Wiedergabe oder von „Endlos weiterspielen“ bekommen hast, in vereinfachter Schreibweise, dazu die Kennung deines Servers und deinen Benutzernamen. Damit schlägt die App möglichst Neues vor. Sie ist verschlüsselt und enthält keinen Zugangsschlüssel.
- Verlauf der Wiedergabeliste, nur mit „Angemeldet bleiben“: Die Datei history.json enthält die Kennungen von bis zu 100 zuletzt gehörten Titeln deiner Mediathek, dazu die Kennung deines Servers und deinen Benutzernamen. Sie ist verschlüsselt und enthält keinen Zugangsschlüssel. „Entfernen“ beim Verlauf leert sie bis auf den laufenden Titel.
- Gemerkte Playlists und Alben: Playlists und Alben, die du mit „Merken“ speicherst (Adresse, Name und Cover-Adresse), legt die App in deinem Konto auf deinem Server ab. Geht das nicht, etwa bei Anmeldung mit Kopplungscode, bleiben sie auf dem Gerät und werden beim Abmelden gelöscht. Dafür dient die verschlüsselte Datei saved-links.json mit der Kennung deines Servers und deinem Benutzernamen; ohne „Angemeldet bleiben“ behält die App sie nur bis zum Beenden. Nimmt der Server sie später an, legt die App sie dort ab und entfernt sie vom Gerät.
- Einstellungen: Die verschlüsselte Datei settings.json enthält Aussehen, Lautstärke, Fenstergröße und -position, Sortierung, Verschiebungen von Liedtexten, selbst hinzugefügte Genres, eine zufällige Kennung dieser Installation, den selbst vergebenen Namen dieses Geräts und, bei „Letzte Wiedergabe merken“, die letzte Warteschlange samt dem Namen der Playlist oder des Albums, aus dem sie stammt, mit der Kennung deines Servers und deinem Benutzernamen. Das gilt auch ohne „Angemeldet bleiben“.
- Offline-Titel: Die Musikdateien liegen unverschlüsselt im Unterordner Offline, ihre Angaben verschlüsselt daneben, getrennt nach Server und Konto.
- Zwischenspeicher für gehörte Songs, voreingestellt 1 GB: Gehörte Titel deiner Mediathek und aus dem Netz legt die App als Dateien im Unterordner Cache ab, getrennt nach Server und Konto, damit sie beim nächsten Mal sofort starten. Die Dateien sind unverschlüsselt, ihre Namen verraten nichts über den Inhalt. Ist die Grenze erreicht, geht zuerst, was am längsten nicht gehört wurde. Unter „Einstellungen“, „Zwischenspeicher“ änderst du die Grenze, leerst ihn oder schaltest ihn mit „Aus“ ab. Beim Abmelden wird er geleert, ohne „Angemeldet bleiben“ auch beim Beenden der App und, falls sie nicht regulär beendet wurde, beim nächsten Start.
- Cover und Künstlerfotos: Cover und Künstlerfotos werden auf dem Gerät zwischengespeichert (höchstens 250 MB) und beim Abmelden gelöscht. Sie liegen unverschlüsselt im Unterordner Covers, ihre Dateinamen verraten nichts über den Inhalt. Die App zeigt sie von dort sofort und holt ein Bild, das älter als einen Tag ist, dahinter neu. Ist die Grenze erreicht, gehen die ältesten zuerst. Der Speicher wird auch nach dem Ändern eines Playlist-Covers geleert, ohne „Angemeldet bleiben“ außerdem beim Beenden der App und, falls sie nicht regulär beendet wurde, beim nächsten Start.
- Messwerte zur Lautstärke, nur mit „Angemeldet bleiben“: Die Datei loudness.json enthält für Titel, die du mit „Lautstärke angleichen“ abgespielt, als nächsten in der Warteschlange gehabt oder auf diesem PC gespeichert hast, die Kennung des Titels auf dem Server und zwei Messwerte, dazu die Kennung deines Servers und deinen Benutzernamen. Sie ist verschlüsselt und enthält keinen Zugangsschlüssel.
- Protokoll: Der Baustein für Installation und Updates (Velopack) schreibt unter %LOCALAPPDATA%\velopack ein Protokoll über Programmstart, Installation und Updates. Es enthält Versionsnummern, Uhrzeiten und Dateipfade und damit auch deinen Windows-Benutzernamen. Die App verschickt es nicht.
- Absturzprotokoll: Die Datei protokoll.log hält fest, wie weit ein Start kam und woran die App gescheitert ist: Uhrzeit, Versionen von App und Windows, Bildschirmgröße und Skalierung, Fehlermeldungen mit Programmstellen. Serveradressen, Benutzernamen und Schlüssel ersetzt die App dabei, soweit sie sie erkennt. Die Datei ist unverschlüsselt, bleibt klein und wird nicht verschickt.
- Sicherheitsnetz: Die Datei start.marke hält fest, ob der letzte Start gelang. Ist er abgestürzt, verschiebt die App den aus deinem Server abgeleiteten Stand (etwa library.json und mixes.json) in den Unterordner beiseite und legt eine Kopie der Einstellungen dazu. Beim Abmelden wird dieser Unterordner gelöscht.
- Dateien, die du selbst speicherst (etwa Downloads, ZIP-Archive oder Sicherungen), liegen dort, wo du sie ablegst. Beim Teilen kopiert die App Text in die Zwischenablage.

Während der Wiedergabe zeigt Windows Titel, Künstler und Cover in seiner Mediensteuerung. Bilder aus dem Netz kann Windows zwischenspeichern.

Meldest du dich ab, entfernt die App die gespeicherte Anmeldung, die gespeicherte Mediathek, die Mixe, vorgemerkte Favoriten, die Merkliste gespielter und vorgeschlagener Songs, den Verlauf der Wiedergabeliste, die gemerkte Warteschlange, die Messwerte zur Lautstärke, die auf dem Gerät gemerkten Playlists und Alben, den Zwischenspeicher, die Cover und Künstlerfotos und den Unterordner beiseite. Einstellungen, Offline-Titel, Protokolle und selbst gespeicherte Dateien bleiben. Offline-Titel entfernst du vor dem Abmelden unter „Einstellungen“ im Abschnitt „Offline-Speicher“. Das Gerät bleibt in Downtify eingetragen, bis du es dort widerrufst. Auch beim Deinstallieren bleiben die Ordner %LOCALAPPDATA%\JellycloudMusic und %LOCALAPPDATA%\velopack liegen. Willst du alles entfernen, lösche sie selbst.

## Dein Server

Anmeldung, Mediathek, Wiedergabe, Downloads, Verwaltung und was du selbst hochlädst (etwa Bilder, Audiodateien, Sicherungen oder eine cookies.txt) laufen über deinen Server, ebenso Suchbegriffe und eingefügte Links. In der Suche gehen die Begriffe schon beim Tippen an ihn: nach einer kurzen Pause, ab zwei Zeichen, für die Treffer außerhalb deiner Mediathek. Damit Titel aus dem Netz schneller starten, lässt die App den Server die wahrscheinlich nächsten schon vorab holen: bis zu drei Titel einer Suche oder einer geöffneten Online-Liste und die nächsten zwei der Wiedergabe. Bei der Anmeldung gehen Benutzername und Passwort oder der Kopplungscode an ihn. Die App nennt ihm den Namen dieses Geräts, die Plattform (Windows) und die zufällige Kennung dieser Installation. Voreingestellt ist der Name „Windows · “ mit dem Namen deines Computers; unter „Geräte“ in der Player-Leiste kannst du ihn ändern. Heißt das Gerät auf dem Server noch „Jellycloud Music“, benennt die App es um, sobald du mit Passwort angemeldet bist. Für Empfehlungen und Mixe schickt sie ihm Angaben aus deiner Mediathek, etwa Künstler, Alben, Favoriten und Namen von Playlists. Für „Für dich gemixt“ fragt sie ihn außerdem im Hintergrund nach ähnlichen Titeln zu je einem Titel deiner meistgehörten Künstler, für „Radios für dich“ einmal am Tag zu bis zu zehn Titeln, die für deinen Geschmack stehen. Für die Cover der Mixe und Radios nennt sie ihm Künstlernamen und bekommt deren Fotos, die er bei Deezer holt. Nach einer Anmeldung mit Passwort liest sie für „Meistgehört“ außerdem einmal am Tag deine Hörstatistik von ihm. Ist die smarte Wiedergabe eingeschaltet, fragt sie ihn nach ähnlichen Titeln zu bis zu vier Titeln der laufenden Liste. Mit „Endlos weiterspielen“, voreingestellt an, fragt sie ihn nach ähnlichen Titeln zum laufenden Titel und zu bis zu drei weiteren Titeln der Liste. Mit „Lautstärke angleichen“ und beim Speichern eines Titels auf diesem PC fragt sie ihn nach den Messwerten des Titels. Bist du als Administrator mit Passwort angemeldet und fehlt eine Messung, stößt sie höchstens einmal am Tag die Messung der Mediathek an. Die „Top 100“ und die Titel eines Genre-Mixes lädt er für die App von Deezer. Außerdem speichert sie dort deine Favoriten und Playlists und bei Podcasts die Hörposition. Was dort gespeichert wird und wie lange, bestimmt der Betreiber des Servers. Er kann Daten auch an weitere Dienste geben, etwa an ListenBrainz, wenn das eingerichtet ist.

- Live-Aktivität und Fernsteuerung, voreingestellt an: Während du hörst oder pausierst, meldet die App Titel, Künstler, Album, Dauer, Position, Lautstärke, die Warteschlange (Titel deiner Mediathek und gestreamte Titel, bei diesen auch die Adresse des Covers) und den Namen dieses Geräts. Deine anderen Geräte mit demselben Konto sehen das unter „Geräte“ und können die Wiedergabe steuern oder übernehmen, ebenso dein Server. Auch wenn nichts läuft, meldet die geöffnete App, dass dieses Gerät erreichbar ist, damit du es auf deinen anderen Geräten auswählen kannst. Wer den Server verwaltet, kann sehen, was läuft. Abschalten kannst du das unter „Einstellungen“, „Downtify“, „Live-Aktivität und Fernsteuerung“. Steuerst du selbst ein anderes Gerät oder gibst du ihm die Wiedergabe, gehen die Befehle und, beim Wechsel oder wenn du hier etwas für dieses Gerät startest, die Warteschlange trotzdem über deinen Server.
- Gehörte Titel, voreingestellt an: Hast du einen Titel der Mediathek zur Hälfte oder vier Minuten lang gehört, meldet die App den Titel und den Zeitpunkt für Verlauf und Statistik. Abschalten kannst du das an derselben Stelle unter „Gehörte Titel melden“.

Solange du angemeldet bist, hält die App außerdem eine Verbindung zum Server offen, über die er Änderungen an der Mediathek meldet, auch bei abgeschalteter Live-Aktivität.

Mit einem Subsonic-Server meldet die App nur, was Subsonic vorsieht: Anfragen an Mediathek, Wiedergabe und Playlists, Favoriten und gehörte Titel. Online-Inhalte, Vorab-Laden, Radios und Fernsteuerung gibt es dort nicht, und die App hält keine Verbindung zum Server offen. Was oben über Downtify steht, gilt für ihn nicht.

Beginnt die Adresse deines Servers mit http://, werden die Daten unverschlüsselt übertragen, auch Passwort und Zugangsschlüssel.

## Updates über GitHub

Die installierte oder portable App sucht kurz nach dem Start und danach alle sechs Stunden in den Veröffentlichungen auf GitHub nach einer neuen Version, auch ohne Anmeldung. Dazu verbindet sie sich mit api.github.com, github.com und den Download-Servern unter githubusercontent.com (GitHub, Inc., USA). Geladen und installiert wird ein Update erst, wenn du zustimmst. Ist der letzte Start abgestürzt, fragt die installierte App schon vor dem Öffnen nach, ob es ein Update gibt, wenn die automatische Suche an ist. GitHub sieht dabei deine IP-Adresse, den Zeitpunkt, welches Projekt abgefragt wird und dass Velopack mit seiner Versionsnummer anfragt. Angaben zu dir, deinem Server oder deiner Mediathek gehen nicht mit.

Die automatische Suche ist voreingestellt an. Du schaltest sie unter „Einstellungen“, „App und Konto“, „Automatisch nach Updates suchen“ ab. Die Suche von Hand („Nach Updates suchen“) fragt nur, wenn du sie anklickst.

## Discord-Status

Der Schalter „Auf Discord anzeigen“ unter „Einstellungen“, „Wiedergabe“ ist voreingestellt aus. Schaltest du ihn ein und läuft Discord auf deinem Computer, gibt die App während der Wiedergabe an das Discord-Programm weiter: Titel, Interpret, Album, Beginn und Ende des laufenden Titels, ein Bild, die Kennung der App bei Discord und die Prozessnummer der App. Bei Podcasts sind das Angaben zur Folge und zur Sendung. Bei Dateien ohne Angaben kann der Titel der Dateiname sein. Discord, ein Anbieter aus den USA, zeigt diese Angaben in deinem Profil auch anderen, je nach deinen Einstellungen in Discord.

Als Bild geht die öffentliche Adresse des Covers bei Spotify, YouTube, Deezer oder Apple mit, sonst die Adresse des App-Symbols bei Discord. Von dort wird das Bild für Discord abgerufen. Adressen deines Servers, Zugangsschlüssel und private Links gehen nicht an Discord.

Hat ein Titel keine öffentliche Cover-Adresse, fragt die App Deezer (api.deezer.com) danach; dorthin gehen Künstler und Titel, ohne Konto und ohne Angaben zu deinem Server. Das geschieht nur bei eingeschaltetem Schalter und nicht für Radio, Podcasts und Videos.

Pause, Stopp, Abmelden und Beenden entfernen den Status. Rechtsgrundlage ist deine Einwilligung (Art. 6 Abs. 1 Buchst. a DSGVO). Du widerrufst sie, indem du den Schalter ausschaltest. Was Discord speichert, richtet sich nach der Datenschutzerklärung von Discord: https://discord.com/privacy.

## Andere Anbieter

- Bilder: Für Suche, Entdecken, Mixe, „Endlos weiterspielen“, Künstlerseiten, „Beobachten“, Podcasts und Musikvideos nennt dein Server (beim Release Radar Deezer) Adressen von Bildern, die bei Musik-, Video- und Podcast-Anbietern liegen, etwa bei Spotify, YouTube oder Deezer. Die App lädt sie direkt dort. Der Anbieter sieht dabei deine IP-Adresse. Dasselbe gilt für Cover-Adressen, die deine anderen Geräte zu gestreamten Titeln melden.
- Deezer: Die App fragt Deezer (api.deezer.com) auch selbst: wenn du in der Suche etwas eingibst (schon beim Tippen, nach einer kurzen Pause, ab zwei Zeichen), wenn du einen Titel teilst oder eine Playlist als Textliste mit Links kopierst, für ein fehlendes Cover im Discord-Status, wenn du einen Genre-Mix öffnest oder abspielst und einmal pro Woche von selbst für den Release Radar. Dorthin gehen nur der Suchbegriff, das Genre, Künstler und Titel oder, für den Release Radar, die Namen von bis zu 18 deiner meistgehörten Künstler, ohne Konto und ohne Angaben zu deinem Server. Erlaubt dein Server nur die eigene Mediathek, bleibt die Suche auf diesem Gerät, und es gibt weder Release Radar noch Genre-Mixe.
- song.link: Geteilte Links führen zu song.link. Die App selbst ruft diesen Dienst nicht auf.
- Links: Klickst du auf einen Link, etwa zu einem Kaufangebot oder zu dieser Erklärung im Netz, öffnet ihn dein Browser. Dann gilt die Erklärung der jeweiligen Seite.

Die genannten Anbieter können Daten auch außerhalb der Europäischen Union verarbeiten. Es gelten ihre Datenschutzerklärungen.

## Windows und Bausteine von Microsoft

Die App nutzt Bausteine von Microsoft (.NET und Windows App SDK). Diese und Windows selbst können je nach deinen Diagnose-Einstellungen Daten an Microsoft senden, etwa Fehlerberichte nach einem Absturz. Die App selbst sammelt dafür nichts. Die Einstellungen findest du in Windows unter „Datenschutz und Sicherheit“, „Diagnose und Feedback“.

## Zwecke und Rechtsgrundlagen

Schreibst du eine E-Mail, werden deine Angaben verarbeitet, um dir zu antworten (Art. 6 Abs. 1 Buchst. b oder f DSGVO), und gelöscht, wenn die Anfrage erledigt ist und keine Aufbewahrungspflicht besteht.

Die Suche nach Updates sorgt dafür, dass Fehler und Sicherheitslücken behoben werden können (Art. 6 Abs. 1 Buchst. f DSGVO).

Was die App mit deinem Server austauscht, verarbeitet nicht der Entwickler, sondern der Betreiber dieses Servers.

## Deine Rechte

Du hast nach der DSGVO das Recht auf Auskunft, Berichtigung, Löschung, Einschränkung der Verarbeitung, Datenübertragbarkeit und Widerspruch, das Recht, eine Einwilligung zu widerrufen, sowie das Recht, dich bei einer Datenschutz-Aufsichtsbehörde zu beschweren. Fragen beantwortet info@jellycloud.de.
