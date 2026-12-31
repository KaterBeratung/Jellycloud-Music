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

        var mine = Area("Mein Downtify-Konto");
        Link(mine, "\uE77B", "Konto und Anzeige", "Name, Passwort, Vorlieben, Speicherplatz", AccountView);
        Link(mine, "\uE8EA", "Geräte und Apps", "Gekoppelte Geräte, Kopplungscode, Subsonic-Zugang", DevicesView);
        Link(mine, "\uE93E", "ListenBrainz", "Gehörtes übertragen und Empfehlungen beziehen", ListenBrainzView);
        if (CanBlock) Link(mine, "\uE8F8", "Nicht mehr vorgeschlagen", "Künstler, die in Vorschlägen aus dem Netz fehlen", BlockedView);

        // Ohne Passwort-Anmeldung steht die Rolle noch nicht fest, dann fragt die Seite selbst.
        if (api.SignedIn && !api.Admin) return;
        var download = Area("Downtify-Server");
        foreach (var (group, glyph, subtitle) in new[]
        {
            ("Allgemein", "\uE713", "Nur Mediathek, Suchergebnisse"),
            ("Audioquellen", "\uE8D6", "YouTube Music, SoundCloud, slskd, Deemix"),
            ("Downloads und Dateien", Icons.ToServer, "Format, Qualität, Ordner, Dateinamen, Beobachtung"),
            ("Musikvideos", "\uE714", "Videos zu den Songs"),
            ("Drosselung", "\uE916", "Gleichzeitige Downloads und Pausen"),
            ("Tags und Songtexte", "\uE8EC", "Cover, Songtexte, ISRC, AcoustID"),
            ("Navidrome", "\uE968", "Verbindung, Playlists, Bewertungen"),
            ("Bibliothek und Apps", "\uE8F1", "Benutzerbibliotheken, Subsonic, Aurral")
        })
            Link(download, glyph, group, subtitle, () => SettingsGroupView(group));

        var more = Area("Verwalten");
        Link(more, "\uE716", "Benutzer", "Konten, Rollen und Speichergrenzen", UsersView);
        Link(more, "\uE81C", "Aktivität", "Wer hört gerade was, und was passiert ist", ActivityView);
        Link(more, "\uEA8F", "Benachrichtigungen", "Discord, ntfy, Gotify und Webhooks", NotificationsView);
        Link(more, "\uE753", "YouTube und yt-dlp", "Downloader aktualisieren und Cookies hinterlegen", YoutubeView);
        Link(more, "\uEC05", "Radio", "Sender des Servers", RadioView);
        Link(more, "\uE8A7", "Sicherungen", "Sichern und wiederherstellen", BackupsView);
        Link(more, "\uE90F", "Wartung und Doktor", "Prüfen, reparieren, Duplikate und defekte Dateien", MaintenanceView);
        Link(more, "\uE8D2", "Werkzeuge", "Cover, Lautheit, Qualität verbessern, Ordner übernehmen", ToolsView);
        Link(more, "\uE7F4", "System und Info", "Name, Port, Version, Diagnose", SystemView);
    }

    // Den AcoustID-Schlüssel verwaltet der Server getrennt und gibt ihn nie wieder heraus.
    private async Task AcoustidKey(PageKit kit)
    {
        var status = await Optional(kit.Api.Get("api/acoustid", kit.Ct), kit.Ct);
        if (status.ValueKind != System.Text.Json.JsonValueKind.Object) return;
        var set = status.Bool("key_set");
        kit.Heading("AcoustID-Schlüssel");
        var card = kit.Card();
        kit.Row(card, set ? "Gespeichert " + status.Str("key_hint") : "Kein Schlüssel gespeichert",
            "Kostenlos unter acoustid.org/new-application. Nötig, um Songs am Klang zu erkennen.", null, null,
            kit.Button(set ? "Ändern" : "Eintragen", async () =>
            {
                var input = await Ask("AcoustID-API-Schlüssel", "Speichern", new Input("Schlüssel", Secret: true));
                if (input == null || input[0].Trim().Length == 0) return;
                await kit.Api.Put("api/acoustid/key", new { key = input[0].Trim() }, kit.Ct);
                await kit.Reload();
            }),
            set ? kit.Button("Testen", async () =>
            {
                var result = await kit.Api.Post("api/acoustid/test", null, kit.Ct);
                await Info("AcoustID", result.Bool("ok") ? "Der Schlüssel funktioniert." : "Der Test ist fehlgeschlagen: " + result.Str("detail"));
            }) : null,
            set ? kit.Icon("\uE74D", "Schlüssel entfernen", async () =>
            {
                await kit.Api.Put("api/acoustid/key", new { key = "" }, kit.Ct);
                await kit.Reload();
            }) : null);
    }
}
