using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Übersicht der Verwaltung mit Konto, Geräten, Benutzern, Aktivität und den anderen Playern.
public sealed partial class MainWindow
{
    private View ManageView() => new("Manage", async kit =>
    {
        var me = await Optional(kit.Api.Get("api/me", kit.Ct), kit.Ct);
        var server = await Optional(kit.Api.Get("api/server/info", kit.Ct), kit.Ct);
        kit.Title("Verwaltung", $"{kit.Api.Current!.User}  ·  {server.Str("name", "Downtify")}  ·  Downtify {server.Str("version")}");

        StackPanel Section(string title)
        {
            kit.Heading(title);
            return kit.Card();
        }
        void Link(StackPanel card, string glyph, string title, string subtitle, Func<View> page) =>
            kit.Row(card, title, subtitle, new FontIcon { Glyph = glyph, FontSize = 18, Width = 34 }, () => { Open(page()); return Task.CompletedTask; },
                new FontIcon { Glyph = "\uE76C", FontSize = 12 });

        var mine = Section("Mein Konto");
        Link(mine, "\uE77B", "Konto und Anzeige", "Name, Passwort, Vorlieben, Speicherplatz", AccountView);
        Link(mine, "\uE8EA", "Geräte und Apps", "Gekoppelte Geräte, neuer Kopplungscode, Subsonic-Zugang", DevicesView);
        Link(mine, "\uEC15", "Auf anderen Geräten", "Sehen, was anderswo läuft, steuern und hier weiterhören", SessionsView);
        Link(mine, "\uE93E", "ListenBrainz", "Gehörtes übertragen und Empfehlungen beziehen", ListenBrainzView);

        if (!kit.Api.SignedIn)
        {
            kit.Heading("Anmeldung");
            Unlocked(kit);
            return;
        }
        if (!kit.Api.Admin) return;
        var library = Section("Bibliothek");
        Link(library, "\uE74D", "Papierkorb", "Gelöschtes wiederherstellen", TrashView);
        Link(library, "\uE90F", "Wartung und Doktor", "Prüfen, reparieren, Duplikate und defekte Dateien", MaintenanceView);
        Link(library, "\uE8D2", "Werkzeuge", "Cover, Lautheit, Qualität verbessern, Ordner übernehmen", ToolsView);
        Link(library, "\uE8A7", "Sicherungen", "Sichern und wiederherstellen", BackupsView);
        var system = Section("Server");
        Link(system, "\uE713", "Server-Einstellungen", "Downloads, Quellen, Dateien, Tags, Navidrome", SettingsGroupsView);
        Link(system, "\uE716", "Benutzer", "Konten, Rollen und Speichergrenzen", UsersView);
        Link(system, "\uE81C", "Aktivität", "Wer hört gerade was, und was passiert ist", ActivityView);
        Link(system, "\uE753", "YouTube und yt-dlp", "Downloader aktualisieren und Cookies hinterlegen", YoutubeView);
        Link(system, "\uEA8F", "Benachrichtigungen", "Discord, ntfy, Gotify und Webhooks", NotificationsView);
        Link(system, "\uEC05", "Radio", "Sender des Servers", RadioView);
        Link(system, "\uE7F4", "System", "Name, Port, Version, Diagnose", SystemView);
    });

    private View AccountView() => new("Manage", async kit =>
    {
        kit.Title("Konto und Anzeige");
        var me = await kit.Api.Get("api/me", kit.Ct);
        var user = me.Obj("user");
        var storage = await Optional(kit.Api.Get("api/me/storage", kit.Ct), kit.Ct);
        var card = kit.Card();
        kit.Fact(card, "Benutzer", user.Str("username", kit.Api.Current!.User));
        kit.Fact(card, "Rolle", user.Str("role") == "admin" ? "Administrator" : "Benutzer");
        kit.Fact(card, "Letzte Anmeldung", user.When("last_login_at"));
        if (storage.ValueKind == JsonValueKind.Object)
        {
            var limit = storage.Num("limit");
            kit.Fact(card, "Speicher belegt", JsonRead.Size(storage.Num("used")) + (limit > 0 ? " von " + JsonRead.Size(limit) : " (unbegrenzt)"));
            if (limit > 0) kit.Bar(card, storage.Num("used") / limit * 100);
        }
        if (!Unlocked(kit)) return;

        kit.Actions(
            kit.Button("Name ändern", async () =>
            {
                var name = await Prompt("Benutzername ändern", "Neuer Name", kit.Api.Current!.User);
                if (name == null) return;
                await kit.Api.Patch("api/me", new { username = name }, kit.Ct);
                await Info("Name geändert", "Bitte melde dich beim nächsten Start mit dem neuen Namen an.");
                await kit.Reload();
            }, "\uE70F"),
            kit.Button("Passwort ändern", async () =>
            {
                var input = await Ask("Passwort ändern", "Ändern", new Input("Aktuelles Passwort", Secret: true),
                    new Input("Neues Passwort (mindestens 8 Zeichen)", Secret: true), new Input("Neues Passwort wiederholen", Secret: true));
                if (input == null) return;
                if (input[1] != input[2]) { Message(Notice, "Die neuen Passwörter stimmen nicht überein."); return; }
                await kit.Api.Put("api/me/password", new Dictionary<string, object> { ["current_password"] = input[0], ["new_password"] = input[1] }, kit.Ct);
                Message(Notice, "Passwort geändert");
            }, "\uE72E"),
            kit.Button("Überall abmelden", async () =>
            {
                if (!await ConfirmDelete("Überall abmelden?", "Alle Browser und gekoppelten Geräte werden abgemeldet, auch diese App.", "Abmelden")) return;
                await kit.Api.Post("api/me/sign-out-everywhere", null, kit.Ct);
                Logout(this, new RoutedEventArgs());
            }, "\uF3B1"));

        kit.Heading("Anzeige in Downtify");
        var preferences = await kit.Api.Get("api/me/preferences", kit.Ct);
        var box = kit.Card();
        foreach (var (key, label, help) in new[]
        {
            ("show_lyrics", "Songtexte im Player anzeigen", ""), ("play_videos", "Musikvideos abspielen", "In der Weboberfläche"),
            ("normalize_volume", "Lautstärke angleichen", "In der Weboberfläche"), ("search_albums", "Alben in Suchergebnissen anzeigen", ""),
            ("show_public_playlists", "Öffentliche Playlists anzeigen", "")
        })
            kit.Toggle(box, label, help, preferences.Bool(key, true),
                value => kit.Api.Put("api/me/preferences", new Dictionary<string, object> { [key] = value }, kit.Ct));
    });

    private View DevicesView() => new("Manage", async kit =>
    {
        kit.Title("Geräte und Apps");
        if (!Unlocked(kit)) return;
        kit.Actions(
            kit.Button("Gerät koppeln", async () =>
            {
                var pairing = await kit.Api.Post("api/auth/pairing", null, kit.Ct);
                await Info("Kopplungscode", pairing.Str("code") + "\n\nGib diesen Code in der anderen App ein. Er gilt 5 Minuten.");
                await kit.Reload();
            }, "\uE710", true),
            kit.Button("Subsonic-Zugang erstellen", async () =>
            {
                var name = await Prompt("Subsonic-Zugang", "Name der App", "Meine App", "Erstellen");
                if (name == null) return;
                var result = await kit.Api.Post("api/auth/subsonic", new { name }, kit.Ct);
                await Info("Zugangsdaten", $"Server: {kit.Api.Current!.Address}\nBenutzer: {result.Str("username")}\nPasswort: {result.Str("password")}\n\nDas Passwort wird nur jetzt angezeigt.");
                await kit.Reload();
            }, "\uE8D7"));
        var subsonic = await Optional(kit.Api.Get("api/auth/subsonic", kit.Ct), kit.Ct);
        if (subsonic.ValueKind == JsonValueKind.Object && !subsonic.Bool("enabled", true))
            kit.Note("Die Subsonic-API ist in den Server-Einstellungen ausgeschaltet.");
        var devices = (await kit.Api.Get("api/auth/devices", kit.Ct)).Items();
        kit.Heading("Angemeldete Geräte");
        if (devices.Length == 0) { kit.Note("Keine Geräte gekoppelt."); return; }
        var card = kit.Card();
        foreach (var device in devices)
        {
            var id = device.Str("id");
            var name = device.Str("name", "Gerät");
            kit.Row(card, name, string.Join("  ·  ", new[] { device.Str("platform"), device.Str("username"), "zuletzt " + device.When("last_seen_at") }.Where(x => x.Length > 0)),
                new FontIcon { Glyph = "\uE8EA", FontSize = 18, Width = 34 }, null,
                kit.Menu(("Umbenennen", async () =>
                {
                    var next = await Prompt("Gerät umbenennen", "Name", name);
                    if (next == null) return;
                    await kit.Api.Patch("api/auth/devices/" + Downtify.Q(id), new { name = next }, kit.Ct);
                    await kit.Reload();
                }), ("Abmelden", async () =>
                {
                    if (!await ConfirmDelete("Gerät abmelden?", name, "Abmelden")) return;
                    await kit.Api.Delete("api/auth/devices/" + Downtify.Q(id), kit.Ct);
                    await kit.Reload();
                })));
        }
    });

    private View SessionsView() => new("Manage", async kit =>
    {
        kit.Title("Auf anderen Geräten", "Was gerade anderswo mit deinem Konto läuft");
        var sessions = (await kit.Api.Get("api/playback/sessions?player=" + Downtify.Q(settings.PlayerId), kit.Ct)).Items();
        if (sessions.Length == 0) kit.Note("Gerade läuft nirgendwo sonst etwas.");
        var card = sessions.Length > 0 ? kit.Card() : null;
        foreach (var session in sessions)
        {
            var id = session.Str("id");
            var track = session.Obj("track");
            var paused = session.Bool("paused");
            async Task Send(string action)
            {
                await kit.Api.Post("api/playback/command", new { id, action }, kit.Ct);
                await Task.Delay(700, kit.Ct);
                await kit.Reload();
            }
            var local = index.GetValueOrDefault(track.Str("track_id"));
            kit.LinkedRow(card!, track.Str("title", "Unbekannter Titel"),
                Under(Names(track.Str("artist")), $"{session.Str("client", session.Str("player"))}  ·  {(paused ? "pausiert" : "läuft")} bei {Track.Clock(session.Num("position"))}", library: true),
                kit.Cover(local, track.Str("title"), 48), null,
                kit.Icon("\uE892", "Zurück", () => Send("previous")),
                kit.Icon(paused ? "\uF5B0" : "\uF8AE", paused ? "Fortsetzen" : "Anhalten", () => Send(paused ? "play" : "pause")),
                kit.Icon("\uE893", "Weiter", () => Send("next")),
                kit.Button("Hier weiterhören", async () => await TakeOver(kit.Api, session)));
        }
        kit.Every(8);
    });

    private async Task TakeOver(Downtify api, JsonElement session)
    {
        var current = session.Obj("track");
        var ids = session.Obj("queue").Items("items").Select(i => i.Str("track_id")).Where(i => i.Length > 0).ToArray();
        var tracks = Music.Resolve(ids.Length > 0 ? ids : [current.Str("track_id")], index);
        if (tracks.Length == 0) { Message(Notice, "Die Titel liegen nicht in dieser Mediathek."); return; }
        var first = tracks.FirstOrDefault(t => t.Id == current.Str("track_id")) ?? tracks[0];
        queue.Set(tracks, first, keepOrder: true);
        playSource = null;
        seekAfterOpen = session.Num("position");
        StartTrack(queue.Current!);
        await api.Post("api/playback/transfer", new Dictionary<string, object> { ["id"] = session.Str("id"), ["device_name"] = "Jellycloud Music" }, lifetime.Token);
    }

    private View ListenBrainzView() => new("Manage", async kit =>
    {
        kit.Title("ListenBrainz", "Gehörtes übertragen und Empfehlungen als Playlists beziehen");
        if (!Unlocked(kit)) return;
        var data = await kit.Api.Get("api/me/listenbrainz", kit.Ct);
        var card = kit.Card();
        var set = data.Bool("token_set");
        kit.Row(card, set ? "Verbunden" + (data.Str("user_name") is { Length: > 0 } user ? " als " + user : "") : "Nicht verbunden",
            set ? $"Token {data.Str("token_hint")}  ·  {data.Int("sent")} übertragen, {data.Int("pending")} warten" : "Hinterlege dein User-Token von listenbrainz.org.",
            null, null, kit.Button(set ? "Token ändern" : "Verbinden", async () =>
            {
                var input = await Ask("ListenBrainz", "Speichern", new Input("User-Token", Secret: true),
                    new Input("Server (leer: " + data.Str("default_server", "listenbrainz.org") + ")", data.Str("server")));
                if (input == null || input[0].Length == 0) return;
                var body = new Dictionary<string, object> { ["token"] = input[0] };
                if (input[1].Length > 0) body["server"] = input[1];
                await kit.Api.Put("api/me/listenbrainz/token", body, kit.Ct);
                await kit.Reload();
            }, primary: !set));
        if (data.Str("last_error") is { Length: > 0 } error) kit.Note("Letzter Fehler: " + error, true);
        if (!set) return;
        kit.Toggle(card, "Gehörtes übertragen", "", data.Bool("enabled"),
            value => kit.Api.Patch("api/me/listenbrainz", new { enabled = value }, kit.Ct));
        kit.Toggle(card, "Navidrome überträgt selbst", "Dann meldet Downtify nichts doppelt", data.Bool("navidrome_sends"),
            value => kit.Api.Patch("api/me/listenbrainz", new Dictionary<string, object> { ["navidrome_sends"] = value }, kit.Ct));
        kit.Actions(kit.Button("Trennen", async () =>
        {
            await kit.Api.Put("api/me/listenbrainz/token", new { token = "" }, kit.Ct);
            await kit.Reload();
        }));
        var discovery = await Optional(kit.Api.Get("api/me/listenbrainz/discovery", kit.Ct), kit.Ct);
        var lists = discovery.Items("playlists");
        if (lists.Length == 0) return;
        kit.Heading("Empfehlungs-Playlists");
        var box = kit.Card();
        foreach (var list in lists)
        {
            var watch = list.Obj("watch");
            var url = list.Str("url");
            var name = list.Str("name");
            kit.Row(box, name, watch.ValueKind == JsonValueKind.Object ? "Wird beobachtet" : "Noch nicht geladen", null,
                () => { Open(LinkView(url)); return Task.CompletedTask; },
                watch.ValueKind == JsonValueKind.Object ? null : kit.Button("Beobachten", async () => { await AddWatch(url, "playlist", name); await kit.Reload(); }),
                watch.ValueKind != JsonValueKind.Object ? null : kit.Menu(
                    ("Alles behalten", () => kit.Api.Patch("api/me/listenbrainz/discovery/" + watch.Int("id"), new { mode = "keep" }, kit.Ct)),
                    ("Nur Favoriten behalten", () => kit.Api.Patch("api/me/listenbrainz/discovery/" + watch.Int("id"), new { mode = "unless_kept" }, kit.Ct)),
                    ("Gehörtes behalten", () => kit.Api.Patch("api/me/listenbrainz/discovery/" + watch.Int("id"), new { mode = "unless_played" }, kit.Ct))));
        }
    });

    private static string Quota(double? bytes) => bytes is null ? "unbegrenzt" : JsonRead.Size(bytes.Value);

    // Eingabe in GB; leer heißt unbegrenzt.
    private async Task<(bool Ok, long? Bytes)> AskQuota(string title)
    {
        var input = await Ask(title, "Speichern", new Input("Grenze in GB (leer = unbegrenzt)"));
        if (input == null) return (false, null);
        if (input[0].Length == 0) return (true, null);
        return double.TryParse(input[0].Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gb) && gb >= 0
            ? (true, (long)(gb * (1L << 30))) : (false, null);
    }

    private View UsersView() => new("Manage", async kit =>
    {
        kit.Title("Benutzer");
        if (!Unlocked(kit, admin: true)) return;
        var users = (await kit.Api.Get("api/users", kit.Ct)).Items();
        var stats = (await Optional(kit.Api.Get("api/users/stats", kit.Ct), kit.Ct)).Items("users");
        var storage = await Optional(kit.Api.Get("api/users/storage", kit.Ct), kit.Ct);
        kit.Actions(
            kit.Button("Benutzer anlegen", async () =>
            {
                var input = await Ask("Benutzer anlegen", "Anlegen", new Input("Name"), new Input("Passwort (mindestens 8 Zeichen)", Secret: true),
                    new Input("Rolle", "user", Options: [("user", "Benutzer"), ("admin", "Administrator")]));
                if (input == null || input[0].Length == 0) return;
                await kit.Api.Post("api/users", new { username = input[0], password = input[1], role = input[2] }, kit.Ct);
                await kit.Reload();
            }, "\uE8FA", true),
            kit.Button("Standardgrenze", async () =>
            {
                var (ok, bytes) = await AskQuota("Speichergrenze für neue Benutzer");
                if (!ok) return;
                await kit.Api.Put("api/users/storage/default", new Dictionary<string, object?> { ["quota_bytes"] = bytes }, kit.Ct);
                await kit.Reload();
            }, "\uEDA2"));
        var card = kit.Card();
        foreach (var user in users)
        {
            var id = user.Int("id");
            var name = user.Str("username");
            var admin = user.Str("role") == "admin";
            var figures = stats.FirstOrDefault(s => s.Int("id") == id);
            var space = storage.Items("users").FirstOrDefault(s => s.Int("id") == id);
            var info = admin ? "Administrator" : "Benutzer";
            if (figures.ValueKind == JsonValueKind.Object)
                info += $"  ·  {figures.Int("tracks")} Titel  ·  {JsonRead.Size(figures.Num("bytes"))}  ·  {figures.Int("playlists")} Playlists";
            if (space.ValueKind == JsonValueKind.Object && space.Num("limit") > 0) info += "  ·  Grenze " + JsonRead.Size(space.Num("limit"));
            async Task Change(object body)
            {
                await kit.Api.Patch("api/users/" + id, body, kit.Ct);
                await kit.Reload();
            }
            var more = new List<(string, Func<Task>)>
            {
                ("Umbenennen", async () =>
                {
                    var next = await Prompt("Benutzer umbenennen", "Name", name);
                    if (next != null) await Change(new { username = next });
                }),
                ("Neues Passwort", async () =>
                {
                    var input = await Ask("Passwort für " + name, "Speichern", new Input("Neues Passwort", Secret: true));
                    if (input is [{ Length: > 0 } password]) await Change(new { password });
                }),
                (admin ? "Zum Benutzer machen" : "Zum Administrator machen", () => Change(new { role = admin ? "user" : "admin" })),
                ("Speichergrenze", async () =>
                {
                    var (ok, bytes) = await AskQuota("Speichergrenze für " + name);
                    if (!ok) return;
                    await kit.Api.Put($"api/users/{id}/storage", new Dictionary<string, object?> { ["quota_bytes"] = bytes }, kit.Ct);
                    await kit.Reload();
                }),
                ("Standardgrenze verwenden", async () => { await kit.Api.Post($"api/users/{id}/storage/reset", null, kit.Ct); await kit.Reload(); }),
                ("Löschen", async () =>
                {
                    if (!await ConfirmDelete("Benutzer löschen?", name)) return;
                    await kit.Api.Delete("api/users/" + id, kit.Ct);
                    await kit.Reload();
                })
            };
            kit.Row(card, name, info, new FontIcon { Glyph = "\uE77B", FontSize = 18, Width = 34 }, null, kit.Menu(more.ToArray()));
        }
    });

    private string activityKind = "";

    private static readonly (string Value, string Label)[] ActivityKinds =
    [
        ("", "Alles"), ("login", "Anmeldungen"), ("login_failed", "Fehlgeschlagene Anmeldungen"), ("logout", "Abmeldungen"),
        ("playback", "Abgespielte Titel"), ("download", "Downloads"), ("like", "Likes"), ("unlike", "Likes entfernt"), ("delete", "Gelöschte Dateien"),
        ("audio_replaced", "Audio ersetzt"), ("album_compilation", "Markierte Sampler"), ("lyrics_offset", "Liedtext-Timing"),
        ("library_hidden", "Ausgeblendet"), ("library_shown", "Eingeblendet"), ("device_paired", "Apps gekoppelt"), ("device_unpaired", "Apps entkoppelt"),
        ("user_created", "Benutzer hinzugefügt"), ("user_updated", "Benutzer geändert"), ("user_deleted", "Benutzer gelöscht"),
        ("password_changed", "Passwörter geändert"), ("settings_changed", "Einstellungen geändert")
    ];

    private static string Did(string kind, string what) => kind switch
    {
        "login" => "hat sich angemeldet", "login_failed" => "konnte sich nicht anmelden (falsches Passwort)", "logout" => "hat sich abgemeldet",
        "playback" => $"hat {what} abgespielt", "download" => $"hat {what} heruntergeladen", "like" => $"gefällt {what}",
        "unlike" => $"hat den Like für {what} entfernt", "delete" => $"hat {what} gelöscht", "audio_replaced" => $"hat das Audio von {what} ersetzt",
        "album_compilation" => $"hat die Sampler-Markierung von {what} geändert", "lyrics_offset" => $"hat das Liedtext-Timing von {what} angepasst",
        "library_hidden" => $"hat {what} ausgeblendet", "library_shown" => $"hat {what} eingeblendet", "device_paired" => $"hat {what} gekoppelt",
        "device_unpaired" => $"hat die Kopplung von {what} aufgehoben", "user_created" => $"hat den Benutzer {what} angelegt",
        "user_updated" => $"hat den Benutzer {what} geändert", "user_deleted" => $"hat den Benutzer {what} gelöscht",
        "password_changed" => $"hat das Passwort von {what} geändert", "settings_changed" => $"hat Einstellungen geändert: {what}",
        _ => (kind + " " + what).Trim()
    };

    private View ActivityView() => new("Manage", async kit =>
    {
        kit.Title("Aktivität");
        if (!Unlocked(kit, admin: true)) return;
        var now = (await kit.Api.Get("api/activity/now", kit.Ct)).Items();
        if (now.Length > 0)
        {
            kit.Heading("Gerade");
            var card = kit.Card();
            foreach (var entry in now)
            {
                var track = entry.Obj("track");
                kit.LinkedRow(card, track.Str("title"), Under(Names(track.Str("artist")), $"{entry.Str("username")}  ·  {entry.Str("client")}" + (entry.Bool("paused") ? "  ·  pausiert" : ""), library: true),
                    kit.Cover(index.GetValueOrDefault(track.Str("track_id")), track.Str("title"), 44));
            }
        }
        var entries = (await kit.Api.Get("api/activity?limit=150" + (activityKind.Length > 0 ? "&kind=" + activityKind : ""), kit.Ct)).Items("entries");
        kit.Heading("Verlauf");
        kit.Choice(kit.Card(), "Anzeigen", "", ActivityKinds, activityKind, async value => { activityKind = value; await kit.Reload(); });
        if (entries.Length == 0) kit.Note("Noch keine Einträge.");
        else
        {
            var log = kit.Card();
            foreach (var entry in entries)
                kit.Row(log, (entry.Str("username", "Jemand") + " " + Did(entry.Str("kind"), entry.Str("summary"))).Trim(),
                    string.Join("  ·  ", new[] { entry.When("at"), entry.Str("client"), entry.Str("ip") }.Where(x => x.Length > 0)));
        }
        kit.Every(20);
    });

    private View SystemView() => new("Manage", async kit =>
    {
        kit.Title("System");
        if (!Unlocked(kit, admin: true)) return;
        var info = await kit.Api.Get("api/server/info", kit.Ct);
        var port = await Optional(kit.Api.Get("api/server/port", kit.Ct), kit.Ct);
        var update = await Optional(kit.Api.Get("api/check_update", kit.Ct), kit.Ct);
        var card = kit.Card();
        kit.Field(card, "Servername", "So erscheint der Server in Apps", info.Str("name"), name => kit.Api.Patch("api/server", new { name }, kit.Ct));
        if (port.ValueKind == JsonValueKind.Object)
            kit.Row(card, "Port", port.Str("locked_by") is { Length: > 0 } locked ? "Festgelegt durch " + locked : "Gilt nach einem Neustart",
                null, null, kit.Value(port.Str("port")), kit.Button("Ändern", async () =>
                {
                    var value = await Prompt("Port ändern", "Neuer Port", port.Str("port"));
                    if (value == null || !int.TryParse(value, out var number)) return;
                    if (!await Confirm("Port ändern?", $"Danach ist der Server unter Port {number} erreichbar. Du musst dich hier mit der neuen Adresse neu anmelden.", "Ändern")) return;
                    await kit.Api.Put("api/server/port", new { port = number, restart = port.Bool("can_restart") }, kit.Ct);
                    await kit.Reload();
                }, enabled: port.Str("locked_by").Length == 0));
        kit.Fact(card, "Version", info.Str("version"));
        if (update.Bool("update_available")) kit.Fact(card, "Neue Version verfügbar", update.Str("latest_version"));
        kit.Actions(
            kit.Button("Diagnose speichern", async () =>
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "downtify-diagnose" };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeChoices.Add("Textdatei", [".txt"]);
                if (await picker.PickSaveFileAsync() is not { } file) return;
                await using (var stream = File.Create(file.Path))
                    await kit.Api.SaveTo("api/diagnostics/export", stream, kit.Ct);
                Message(Notice, "Gespeichert · " + file.Name);
            }, "\uE9D9"),
            kit.Button("Alle Sitzungen beenden", async () =>
            {
                if (!await ConfirmDelete("Alle Sitzungen beenden?", "Jeder Benutzer und jedes Gerät muss sich neu anmelden, auch diese App.", "Beenden")) return;
                await kit.Api.Post("api/auth/revoke-all", null, kit.Ct);
                Logout(this, new RoutedEventArgs());
            }, "\uE72E"));
    });
}
