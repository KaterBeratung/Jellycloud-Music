using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Unter „Einstellungen“ liegt auch alles, was die Weboberfläche von Downtify einstellen kann.
public sealed partial class MainWindow
{
    private void FillServerAreas()
    {
        ServerAreas.Children.Clear();
        if (server is not { IsSubsonic: false } api) return;
        var kit = new PageKit(this, ServerAreas, api, lifetime.Token);
        StackPanel Area(string title)
        {
            ServerAreas.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0) });
            return kit.Card();
        }
        void Link(StackPanel card, string glyph, string title, string subtitle, Func<View> page) =>
            NavRow(kit, card, glyph, title, subtitle, page);

        var mine = Area(Lang.T("Mein Downtify-Konto"));
        Link(mine, "\uE77B", Lang.T("Konto und Anzeige"), Lang.T("Name, Passwort, Vorlieben, Speicherplatz"), AccountView);
        Link(mine, "\uE8EA", Lang.T("Geräte und Apps"), Lang.T("Gekoppelte Geräte, Kopplungscode, Subsonic-Zugang"), DevicesView);
        Link(mine, "\uE93E", "ListenBrainz", Lang.T("Gehörtes übertragen und Empfehlungen beziehen"), ListenBrainzView);
        if (CanBlock) Link(mine, "\uE8F8", Lang.T("Nicht mehr vorgeschlagen"), Lang.T("Künstler, die in Vorschlägen aus dem Netz fehlen"), BlockedView);

        // Ohne Passwort-Anmeldung steht die Rolle noch nicht fest, dann fragt die Seite selbst.
        if (api.SignedIn && !api.Admin) return;
        var download = Area(Lang.T("Downtify-Server"));
        foreach (var (group, glyph, subtitle) in new[]
        {
            ("Allgemein", "\uE713", Lang.T("Nur Mediathek, Suchergebnisse")),
            ("Audioquellen", "\uE8D6", "YouTube Music, SoundCloud, slskd, Deemix"),
            ("Downloads und Dateien", Icons.ToServer, Lang.T("Format, Qualität, Ordner, Dateinamen, Beobachtung")),
            ("Musikvideos", "\uE714", Lang.T("Videos zu den Songs")),
            ("Drosselung", "\uE916", Lang.T("Gleichzeitige Downloads und Pausen")),
            ("Tags und Songtexte", "\uE8EC", Lang.T("Cover, Songtexte, ISRC, AcoustID")),
            ("Navidrome", "\uE968", Lang.T("Verbindung, Playlists, Bewertungen")),
            ("Bibliothek und Apps", "\uE8F1", Lang.T("Benutzerbibliotheken, Subsonic, Aurral"))
        })
            Link(download, glyph, Lang.T(group), subtitle, () => SettingsGroupView(group));

        var more = Area(Lang.T("Verwalten"));
        Link(more, "\uE716", Lang.T("Benutzer"), Lang.T("Konten, Rollen und Speichergrenzen"), UsersView);
        Link(more, "\uE81C", Lang.T("Aktivität"), Lang.T("Wer hört gerade was, und was passiert ist"), ActivityView);
        Link(more, "\uEA8F", Lang.T("Benachrichtigungen"), Lang.T("Discord, ntfy, Gotify und Webhooks"), NotificationsView);
        Link(more, "\uE753", Lang.T("YouTube und yt-dlp"), Lang.T("Downloader aktualisieren und Cookies hinterlegen"), YoutubeView);
        Link(more, "\uEC05", "Radio", Lang.T("Sender des Servers"), RadioView);
        Link(more, "\uE8A7", Lang.T("Sicherungen"), Lang.T("Sichern und wiederherstellen"), BackupsView);
        Link(more, "\uE90F", Lang.T("Wartung und Doktor"), Lang.T("Prüfen, reparieren, Duplikate und defekte Dateien"), MaintenanceView);
        Link(more, "\uE8D2", Lang.T("Werkzeuge"), Lang.T("Cover, Lautheit, Qualität verbessern, Ordner übernehmen"), ToolsView);
        Link(more, "\uE7F4", Lang.T("System und Info"), Lang.T("Name, Port, Version, Diagnose"), SystemView);
    }

    // Den AcoustID-Schlüssel verwaltet der Server getrennt und gibt ihn nie wieder heraus.
    private async Task AcoustidKey(PageKit kit)
    {
        var status = await Optional(kit.Api.Get("api/acoustid", kit.Ct), kit.Ct);
        if (status.ValueKind != System.Text.Json.JsonValueKind.Object) return;
        var set = status.Bool("key_set");
        kit.Heading(Lang.T("AcoustID-Schlüssel"));
        var card = kit.Card();
        kit.Row(card, set ? Lang.T("Gespeichert ") + status.Str("key_hint") : Lang.T("Kein Schlüssel gespeichert"),
            Lang.T("Kostenlos unter acoustid.org/new-application. Nötig, um Songs am Klang zu erkennen."), null, null,
            kit.Button(set ? Lang.T("Ändern") : Lang.T("Eintragen"), async () =>
            {
                var input = await Ask(Lang.T("AcoustID-API-Schlüssel"), Lang.T("Speichern"), new Input(Lang.T("Schlüssel"), Secret: true));
                if (input == null || input[0].Trim().Length == 0) return;
                await kit.Api.Put("api/acoustid/key", new { key = input[0].Trim() }, kit.Ct);
                await kit.Reload();
            }),
            set ? kit.Button(Lang.T("Testen"), async () =>
            {
                var result = await kit.Api.Post("api/acoustid/test", null, kit.Ct);
                await Info("AcoustID", result.Bool("ok") ? Lang.T("Der Schlüssel funktioniert.") : result.Str("reason") == "invalid_key" ? Lang.T("Der Schlüssel wurde abgelehnt.") : Lang.T("Der Test ist fehlgeschlagen."));
            }) : null,
            set ? kit.Icon("\uE74D", Lang.T("Schlüssel entfernen"), async () =>
            {
                await kit.Api.Put("api/acoustid/key", new { key = "" }, kit.Ct);
                await kit.Reload();
            }) : null);
    }
}
