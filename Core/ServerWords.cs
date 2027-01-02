using System.Globalization;
using System.Text.RegularExpressions;

namespace JellycloudMusic.Core;

// Zustände und Arbeitsschritte, die der Server als englische Kennwörter oder kurze Sätze meldet.
public static class ServerWords
{
    public static string Cookies(string state) => state switch
    {
        "valid" => Lang.T("Angemeldet"), "signed_out" => Lang.T("Abgemeldet. Bitte eine neue cookies.txt wählen."),
        "no_account" => Lang.T("Kein Konto in der Datei"), "error" => Lang.T("Prüfung fehlgeschlagen"), _ => Lang.T("Noch nicht geprüft")
    };

    // Was yt-dlp gerade tut.
    public static string Downloader(string phase) => phase switch
    {
        "checking" => Lang.T("Sucht eine neue Version"), "downloading" => Lang.T("Wird geladen"), "deno" => Lang.T("Deno wird eingerichtet"),
        "testing" => Lang.T("Wird getestet"), "repairing" => Lang.T("Wird repariert"), _ => Lang.T("beschäftigt")
    };

    // Womit ein Gerät angemeldet ist.
    public static string Platform(string id) => id switch
    {
        "windows" => "Windows", "ios" => "iOS", "android" => "Android", "macos" => "macOS", "web" => "Web", "aurral" => "Aurral",
        "spotify-companion" => Lang.T("Spotify-Begleiter"), _ => id
    };

    // Im Papierkorb selbst braucht „liegt im Papierkorb“ kein eigenes Wort.
    public static string Trash(string state) => state switch
    {
        "pending" => Lang.T("Wird verschoben"), "restore_pending" => Lang.T("Wird wiederhergestellt"), "restored" => Lang.T("Wiederhergestellt"),
        "purged" => Lang.T("Endgültig gelöscht"), "error" => Lang.T("Fehlgeschlagen"), _ => ""
    };

    // Warum eine Datei als defekt gilt.
    public static string Broken(string reason) => reason switch
    {
        "empty" => Lang.T("Leer"), "unreadable" => Lang.T("Nicht lesbar"), "damaged" => Lang.T("Beschädigt"), _ => ""
    };

    // Schritt eines laufenden Auftrags: beim Doktor ein Kennwort, sonst ein englischer Satz. Unbekanntes bleibt weg.
    public static string Step(string step)
    {
        switch (step)
        {
            case "starting" or "Starting": return Lang.T("Startet");
            case "library" or "albums_list" or "Reading the library": return Lang.T("Bibliothek wird gelesen");
            case "playlists" or "Reading playlists": return Lang.T("Playlists werden gelesen");
            case "duplicates" or "Looking for duplicate songs": return Lang.T("Doppelte Titel werden gesucht");
            case "monitor" or "Checking monitored playlists": return Lang.T("Beobachtete Playlists werden geprüft");
            case "navidrome" or "Asking Navidrome": return Lang.T("Navidrome wird gefragt");
            case "navidrome_scan" or "Waiting for Navidrome to rescan": return Lang.T("Wartet auf Navidrome");
            case "pausing" or "Waiting for running downloads to finish" or "Waiting for downloads to finish": return Lang.T("Wartet auf laufende Downloads");
            case "Waiting: the download queue is paused": return Lang.T("Wartet, die Downloads sind angehalten");
            case "listing" or "Listing slskd’s folder": return Lang.T("Der slskd-Ordner wird gelesen");
            case "verifying" or "Comparing audio with the library": return Lang.T("Audio wird mit der Bibliothek verglichen");
            case "deleting" or "leftovers_clean" or "Removing" or "Removing leftovers": return Lang.T("Wird entfernt");
            case "dedupe_check" or "Checking the copies": return Lang.T("Kopien werden geprüft");
            case "dedupe_relink" or "Moving playlists, likes and watches": return Lang.T("Playlists und Likes werden umgehängt");
            case "dedupe_remove" or "Removing the other copies": return Lang.T("Andere Kopien werden entfernt");
            case "dedupe_group" or "Merging duplicate songs": return Lang.T("Doppelte Titel werden zusammengeführt");
            case "merging" or "Merging playlists": return Lang.T("Playlists werden zusammengeführt");
            case "convert" or "Converting files": return Lang.T("Dateien werden umgewandelt");
            case "convert_publish" or "dedupe_publish" or "Updating the library": return Lang.T("Bibliothek wird aktualisiert");
            case "broken_list" or "Listing the library’s files": return Lang.T("Dateien werden aufgelistet");
            case "broken_read" or "Checking each song": return Lang.T("Titel werden geprüft");
            case "broken_decode" or "Decoding each song": return Lang.T("Titel werden vollständig durchgehört");
            case "albums_check" or "Looking albums up": return Lang.T("Alben werden nachgeschlagen");
            case "redownload" or "Downloading songs again": return Lang.T("Titel werden neu geladen");
            case "Measuring loudness": return Lang.T("Lautheit wird gemessen");
            case "paused" or "Paused": return Lang.T("Angehalten");
            case "Album folders": return Lang.T("Albumordner");
            case "Watched playlists": return Lang.T("Beobachtete Playlists");
        }
        if (Regex.Match(step, @"^Searching Soulseek for ([\d,]+) files$") is { Success: true } search)
        {
            var files = int.Parse(search.Groups[1].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
            return Lang.F("Sucht {0} {0?Datei:Dateien} bei Soulseek", files);
        }
        if (Regex.Match(step, @"^Checking files of unknown source \(([\d,]+)/([\d,]+)\)$") is { Success: true } check)
            return Lang.F("Dateien unbekannter Herkunft werden geprüft: {0} von {1}", check.Groups[1].Value, check.Groups[2].Value);
        return "";
    }

    // Eine Zeile aus „… testen“ für slskd, Deemix, Proxy oder Navidrome.
    public static string Check(string id, string code, string status, string detail)
    {
        var name = id switch
        {
            "connection" => Lang.T("Verbindung"), "auth" => Lang.T("Anmeldung"), "config" => Lang.T("Einrichtung"), "folder" => Lang.T("Ordner"),
            "soulseek" => "Soulseek", "scan" => Lang.T("Bibliotheksprüfung"), "paths" => Lang.T("Dateipfade"), "tor" => "Tor",
            "quality" => Lang.T("Qualität"), "download" => "Download", _ => Lang.T("Prüfung")
        };
        var fine = status is "ok" or "pass";
        var text = (id, code) switch
        {
            ("connection", "reachable") => Lang.T("Erreichbar"),
            (_, "unreachable") => Lang.T("Nicht erreichbar. Prüfe die Adresse und ob der Server läuft."),
            (_, "timeout") => Lang.T("Keine rechtzeitige Antwort"),
            (_, "bad_url") => Lang.T("Ungültige Adresse. Sie muss mit http:// oder https:// beginnen."),
            (_, "tls") => Lang.T("Dem HTTPS-Zertifikat wird nicht vertraut"),
            (_, "not_slskd") => Lang.T("Es antwortet etwas anderes als slskd"),
            (_, "not_navidrome") => Lang.T("Es antwortet etwas anderes als Navidrome"),
            (_, "not_deemix") => Lang.T("Es antwortet kein passendes Deemix"),
            (_, "http_error") => Lang.F("Der Server hat mit einem Fehler geantwortet ({0})", detail),
            (_, "invalid_response") => Lang.T("Unerwartete Antwort"),
            (_, "not_configured") or ("config", "missing") => Lang.T("Noch nicht eingerichtet"),
            (_, "bypassed") => Lang.T("Der Proxy wird für diese Adresse übergangen"),
            (_, "bad_key") => Lang.T("Der API-Schlüssel wurde abgelehnt"),
            (_, "bad_credentials") => Lang.T("Benutzername oder Passwort wurde abgelehnt"),
            (_, "bad_admin") => Lang.T("Der Admin-Zugang wurde abgelehnt"),
            ("tor", "tor_exit") => Lang.T("Der Verkehr läuft über Tor"),
            ("tor", "not_tor") => Lang.T("Der Verkehr läuft nicht über Tor"),
            ("soulseek", "offline") => Lang.T("Nicht bei Soulseek angemeldet"),
            ("soulseek", _) when fine => Lang.T("Bei Soulseek angemeldet"),
            ("folder", "missing") => Lang.F("Nicht lesbar: {0}", detail),
            ("folder", _) when fine => Lang.F("Lesbar: {0}", detail),
            ("scan", "not_admin" or "not_admin_separate") => Lang.T("Darf keine Bibliotheksprüfung starten, das dürfen nur Admins"),
            ("paths", "generated") => Lang.F("Navidrome verbirgt die Dateipfade. Schalte dort unter „Players“ bei „{0}“ die Option „Report Real Path“ ein.", detail),
            ("quality", "unavailable") => Lang.T("Das Deezer-Konto bietet diese Qualität nicht"),
            _ => fine ? Lang.T("In Ordnung") : Lang.T("Fehlgeschlagen")
        };
        return (fine ? "✓ " : "• ") + name + ": " + text;
    }
}
