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
        kit.Title(Lang.T("Verwaltung"), $"{kit.Api.Current!.User}  ·  {server.Str("name", "Downtify")}  ·  Downtify {server.Str("version")}");

        StackPanel Section(string title)
        {
            kit.Heading(title);
            return kit.Card();
        }
        void Link(StackPanel card, string glyph, string title, string subtitle, Func<View> page) =>
            kit.Row(card, title, subtitle, new FontIcon { Glyph = glyph, FontSize = 18, Width = 34 }, () => { Open(page()); return Task.CompletedTask; },
                new FontIcon { Glyph = "\uE76C", FontSize = 12 });

        var mine = Section(Lang.T("Mein Konto"));
        Link(mine, "\uE77B", Lang.T("Konto und Anzeige"), Lang.T("Name, Passwort, Vorlieben, Speicherplatz"), AccountView);
        Link(mine, "\uE8EA", Lang.T("Geräte und Apps"), Lang.T("Gekoppelte Geräte, neuer Kopplungscode, Subsonic-Zugang"), DevicesView);
        Link(mine, "\uE93E", "ListenBrainz", Lang.T("Gehörtes übertragen und Empfehlungen beziehen"), ListenBrainzView);

        if (!kit.Api.SignedIn)
        {
            kit.Heading(Lang.T("Anmeldung"));
            Unlocked(kit);
            return;
        }
        if (!kit.Api.Admin) return;
        var library = Section(Lang.T("Bibliothek"));
        Link(library, "\uE74D", Lang.T("Papierkorb"), Lang.T("Gelöschtes wiederherstellen"), TrashView);
        Link(library, "\uE90F", Lang.T("Wartung und Doktor"), Lang.T("Prüfen, reparieren, Duplikate und defekte Dateien"), MaintenanceView);
        Link(library, "\uE8D2", Lang.T("Werkzeuge"), Lang.T("Cover, Lautheit, Qualität verbessern, Ordner übernehmen"), ToolsView);
        Link(library, "\uE8A7", Lang.T("Sicherungen"), Lang.T("Sichern und wiederherstellen"), BackupsView);
        var system = Section("Server");
        Link(system, "\uE713", Lang.T("Server-Einstellungen"), Lang.T("Downloads, Quellen, Dateien, Tags, Navidrome"), SettingsGroupsView);
        Link(system, "\uE716", Lang.T("Benutzer"), Lang.T("Konten, Rollen und Speichergrenzen"), UsersView);
        Link(system, "\uE81C", Lang.T("Aktivität"), Lang.T("Wer hört gerade was, und was passiert ist"), ActivityView);
        Link(system, "\uE753", Lang.T("YouTube und yt-dlp"), Lang.T("Downloader aktualisieren und Cookies hinterlegen"), YoutubeView);
        Link(system, "\uEA8F", Lang.T("Benachrichtigungen"), Lang.T("Discord, ntfy, Gotify und Webhooks"), NotificationsView);
        Link(system, "\uEC05", "Radio", Lang.T("Sender des Servers"), RadioView);
        Link(system, "\uE7F4", "System", Lang.T("Name, Port, Version, Diagnose"), SystemView);
    });

    private View AccountView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Konto und Anzeige"));
        var me = await kit.Api.Get("api/me", kit.Ct);
        var user = me.Obj("user");
        var storage = await Optional(kit.Api.Get("api/me/storage", kit.Ct), kit.Ct);
        var card = kit.Card();
        kit.Fact(card, Lang.T("Benutzer"), user.Str("username", kit.Api.Current!.User));
        kit.Fact(card, Lang.T("Rolle"), user.Str("role") == "admin" ? "Administrator" : Lang.T("Benutzer"));
        kit.Fact(card, Lang.T("Letzte Anmeldung"), user.When("last_login_at"));
        if (storage.ValueKind == JsonValueKind.Object)
        {
            var limit = storage.Num("limit");
            kit.Fact(card, Lang.T("Speicher belegt"), JsonRead.Size(storage.Num("used")) + (limit > 0 ? Lang.T(" von ") + JsonRead.Size(limit) : Lang.T(" (unbegrenzt)")));
            if (limit > 0) kit.Bar(card, storage.Num("used") / limit * 100);
        }
        if (!Unlocked(kit)) return;

        kit.Actions(
            kit.Button(Lang.T("Name ändern"), async () =>
            {
                var name = await Prompt(Lang.T("Benutzername ändern"), Lang.T("Neuer Name"), kit.Api.Current!.User);
                if (name == null) return;
                await kit.Api.Patch("api/me", new { username = name }, kit.Ct);
                await Info(Lang.T("Name geändert"), Lang.T("Bitte melde dich beim nächsten Start mit dem neuen Namen an."));
                await kit.Reload();
            }, "\uE70F"),
            kit.Button(Lang.T("Passwort ändern"), async () =>
            {
                var input = await Ask(Lang.T("Passwort ändern"), Lang.T("Ändern"), new Input(Lang.T("Aktuelles Passwort"), Secret: true),
                    new Input(Lang.T("Neues Passwort (mindestens 8 Zeichen)"), Secret: true), new Input(Lang.T("Neues Passwort wiederholen"), Secret: true));
                if (input == null) return;
                if (input[1] != input[2]) { Message(Notice, Lang.T("Die neuen Passwörter stimmen nicht überein.")); return; }
                await kit.Api.Put("api/me/password", new Dictionary<string, object> { ["current_password"] = input[0], ["new_password"] = input[1] }, kit.Ct);
                Message(Notice, Lang.T("Passwort geändert"));
            }, "\uE72E"),
            kit.Button(Lang.T("Überall abmelden"), async () =>
            {
                if (!await ConfirmDelete(Lang.T("Überall abmelden?"), Lang.T("Alle Browser und gekoppelten Geräte werden abgemeldet, auch diese App."), Lang.T("Abmelden"))) return;
                await kit.Api.Post("api/me/sign-out-everywhere", null, kit.Ct);
                Logout(this, new RoutedEventArgs());
            }, "\uF3B1"));

        kit.Heading(Lang.T("Anzeige in Downtify"));
        var preferences = await kit.Api.Get("api/me/preferences", kit.Ct);
        var box = kit.Card();
        foreach (var (key, label, help) in new[]
        {
            ("show_lyrics", Lang.T("Songtexte im Player anzeigen"), ""), ("play_videos", Lang.T("Musikvideos abspielen"), Lang.T("In der Weboberfläche")),
            ("normalize_volume", Lang.T("Lautstärke angleichen"), Lang.T("In der Weboberfläche")), ("search_albums", Lang.T("Alben in Suchergebnissen anzeigen"), ""),
            ("show_public_playlists", Lang.T("Öffentliche Playlists anzeigen"), "")
        })
            kit.Toggle(box, label, help, preferences.Bool(key, true),
                value => kit.Api.Put("api/me/preferences", new Dictionary<string, object> { [key] = value }, kit.Ct));
    });

    private View DevicesView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Geräte und Apps"));
        if (!Unlocked(kit)) return;
        kit.Actions(
            kit.Button(Lang.T("Gerät koppeln"), async () =>
            {
                var pairing = await kit.Api.Post("api/auth/pairing", null, kit.Ct);
                await Info(Lang.T("Kopplungscode"), pairing.Str("code") + Lang.T("\n\nGib diesen Code in der anderen App ein. Er gilt 5 Minuten."));
                await kit.Reload();
            }, "\uE710", true),
            kit.Button(Lang.T("Subsonic-Zugang erstellen"), async () =>
            {
                var name = await Prompt(Lang.T("Subsonic-Zugang"), Lang.T("Name der App"), Lang.T("Meine App"), Lang.T("Erstellen"));
                if (name == null) return;
                var result = await kit.Api.Post("api/auth/subsonic", new { name }, kit.Ct);
                await Info(Lang.T("Zugangsdaten"), Lang.F("Server: {0}\nBenutzer: {1}\nPasswort: {2}\n\nDas Passwort wird nur jetzt angezeigt.", kit.Api.Current!.Address, result.Str("username"), result.Str("password")));
                await kit.Reload();
            }, "\uE8D7"));
        var subsonic = await Optional(kit.Api.Get("api/auth/subsonic", kit.Ct), kit.Ct);
        if (subsonic.ValueKind == JsonValueKind.Object && !subsonic.Bool("enabled", true))
            kit.Note(Lang.T("Die Subsonic-API ist in den Server-Einstellungen ausgeschaltet."));
        var devices = (await kit.Api.Get("api/auth/devices", kit.Ct)).Items();
        kit.Heading(Lang.T("Angemeldete Geräte"));
        if (devices.Length == 0) { kit.Note(Lang.T("Keine Geräte gekoppelt.")); return; }
        var card = kit.Card();
        foreach (var device in devices)
        {
            var id = device.Str("id");
            var name = device.Str("name", Lang.T("Gerät"));
            kit.Row(card, name, string.Join("  ·  ", new[] { ServerWords.Platform(device.Str("platform")), device.Str("username"), Lang.T("zuletzt ") + device.When("last_seen_at") }.Where(x => x.Length > 0)),
                new FontIcon { Glyph = "\uE8EA", FontSize = 18, Width = 34 }, null,
                kit.Menu((Lang.T("Umbenennen"), async () =>
                {
                    var next = await Prompt(Lang.T("Gerät umbenennen"), "Name", name);
                    if (next == null) return;
                    await kit.Api.Patch("api/auth/devices/" + Downtify.Q(id), new { name = next }, kit.Ct);
                    await kit.Reload();
                }), (Lang.T("Abmelden"), async () =>
                {
                    if (!await ConfirmDelete(Lang.T("Gerät abmelden?"), name, Lang.T("Abmelden"))) return;
                    await kit.Api.Delete("api/auth/devices/" + Downtify.Q(id), kit.Ct);
                    await kit.Reload();
                })));
        }
    });

    private View ListenBrainzView() => new("Manage", async kit =>
    {
        kit.Title("ListenBrainz", Lang.T("Gehörtes übertragen und Empfehlungen als Playlists beziehen"));
        if (!Unlocked(kit)) return;
        var data = await kit.Api.Get("api/me/listenbrainz", kit.Ct);
        var card = kit.Card();
        var set = data.Bool("token_set");
        kit.Row(card, set ? Lang.T("Verbunden") + (data.Str("user_name") is { Length: > 0 } user ? Lang.T(" als ") + user : "") : Lang.T("Nicht verbunden"),
            set ? Lang.F("Token {0}  ·  {1} übertragen, {2} {2?wartet:warten}", data.Str("token_hint"), data.Int("sent"), data.Int("pending")) : Lang.T("Hinterlege dein User-Token von listenbrainz.org."),
            null, null, kit.Button(set ? Lang.T("Token ändern") : Lang.T("Verbinden"), async () =>
            {
                var input = await Ask("ListenBrainz", Lang.T("Speichern"), new Input(Lang.T("User-Token"), Secret: true),
                    new Input(Lang.T("Server (leer: ") + data.Str("default_server", "listenbrainz.org") + ")", data.Str("server")));
                if (input == null || input[0].Length == 0) return;
                var body = new Dictionary<string, object> { ["token"] = input[0] };
                if (input[1].Length > 0) body["server"] = input[1];
                await kit.Api.Put("api/me/listenbrainz/token", body, kit.Ct);
                await kit.Reload();
            }, primary: !set));
        if (data.Str("last_error") is { Length: > 0 } error) kit.Note(Lang.T("Letzter Fehler: ") + error, true);
        if (!set) return;
        kit.Toggle(card, Lang.T("Gehörtes übertragen"), "", data.Bool("enabled"),
            value => kit.Api.Patch("api/me/listenbrainz", new { enabled = value }, kit.Ct));
        kit.Toggle(card, Lang.T("Navidrome überträgt selbst"), Lang.T("Dann meldet Downtify nichts doppelt"), data.Bool("navidrome_sends"),
            value => kit.Api.Patch("api/me/listenbrainz", new Dictionary<string, object> { ["navidrome_sends"] = value }, kit.Ct));
        kit.Actions(kit.Button(Lang.T("Trennen"), async () =>
        {
            await kit.Api.Put("api/me/listenbrainz/token", new { token = "" }, kit.Ct);
            await kit.Reload();
        }));
        var discovery = await Optional(kit.Api.Get("api/me/listenbrainz/discovery", kit.Ct), kit.Ct);
        var lists = discovery.Items("playlists");
        if (lists.Length == 0) return;
        kit.Heading(Lang.T("Empfehlungs-Playlists"));
        var box = kit.Card();
        foreach (var list in lists)
        {
            var watch = list.Obj("watch");
            var url = list.Str("url");
            var name = list.Str("name");
            kit.Row(box, name, watch.ValueKind == JsonValueKind.Object ? Lang.T("Wird beobachtet") : Lang.T("Noch nicht geladen"), null,
                () => { Open(LinkView(url)); return Task.CompletedTask; },
                watch.ValueKind == JsonValueKind.Object ? null : kit.Button(Lang.T("Beobachten"), async () => { await AddWatch(url, "playlist", name); await kit.Reload(); }),
                watch.ValueKind != JsonValueKind.Object ? null : kit.Menu(
                    (Lang.T("Alles behalten"), () => kit.Api.Patch("api/me/listenbrainz/discovery/" + watch.Int("id"), new { mode = "keep" }, kit.Ct)),
                    (Lang.T("Nur Favoriten behalten"), () => kit.Api.Patch("api/me/listenbrainz/discovery/" + watch.Int("id"), new { mode = "unless_kept" }, kit.Ct)),
                    (Lang.T("Gehörtes behalten"), () => kit.Api.Patch("api/me/listenbrainz/discovery/" + watch.Int("id"), new { mode = "unless_played" }, kit.Ct))));
        }
    });

    private static string Quota(double? bytes) => bytes is null ? Lang.T("unbegrenzt") : JsonRead.Size(bytes.Value);

    // Eingabe in GB; leer heißt unbegrenzt.
    private async Task<(bool Ok, long? Bytes)> AskQuota(string title)
    {
        var input = await Ask(title, Lang.T("Speichern"), new Input(Lang.T("Grenze in GB (leer = unbegrenzt)")));
        if (input == null) return (false, null);
        if (input[0].Length == 0) return (true, null);
        return double.TryParse(input[0].Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gb) && gb >= 0
            ? (true, (long)(gb * (1L << 30))) : (false, null);
    }

    private View UsersView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Benutzer"));
        if (!Unlocked(kit, admin: true)) return;
        var users = (await kit.Api.Get("api/users", kit.Ct)).Items();
        var stats = (await Optional(kit.Api.Get("api/users/stats", kit.Ct), kit.Ct)).Items("users");
        var storage = await Optional(kit.Api.Get("api/users/storage", kit.Ct), kit.Ct);
        kit.Actions(
            kit.Button(Lang.T("Benutzer anlegen"), async () =>
            {
                var input = await Ask(Lang.T("Benutzer anlegen"), Lang.T("Anlegen"), new Input("Name"), new Input(Lang.T("Passwort (mindestens 8 Zeichen)"), Secret: true),
                    new Input(Lang.T("Rolle"), "user", Options: [("user", Lang.T("Benutzer")), ("admin", "Administrator")]));
                if (input == null || input[0].Length == 0) return;
                await kit.Api.Post("api/users", new { username = input[0], password = input[1], role = input[2] }, kit.Ct);
                await kit.Reload();
            }, "\uE8FA", true),
            kit.Button(Lang.T("Standardgrenze"), async () =>
            {
                var (ok, bytes) = await AskQuota(Lang.T("Speichergrenze für neue Benutzer"));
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
            var info = admin ? "Administrator" : Lang.T("Benutzer");
            if (figures.ValueKind == JsonValueKind.Object)
                info += Lang.F("  ·  {0} Titel  ·  {1}  ·  {2} {2?Playlist:Playlists}", figures.Int("tracks"), JsonRead.Size(figures.Num("bytes")), figures.Int("playlists"));
            if (space.ValueKind == JsonValueKind.Object && space.Num("limit") > 0) info += Lang.T("  ·  Grenze ") + JsonRead.Size(space.Num("limit"));
            async Task Change(object body)
            {
                await kit.Api.Patch("api/users/" + id, body, kit.Ct);
                await kit.Reload();
            }
            var more = new List<(string, Func<Task>)>
            {
                (Lang.T("Umbenennen"), async () =>
                {
                    var next = await Prompt(Lang.T("Benutzer umbenennen"), "Name", name);
                    if (next != null) await Change(new { username = next });
                }),
                (Lang.T("Neues Passwort"), async () =>
                {
                    var input = await Ask(Lang.T("Passwort für ") + name, Lang.T("Speichern"), new Input(Lang.T("Neues Passwort"), Secret: true));
                    if (input is [{ Length: > 0 } password]) await Change(new { password });
                }),
                (admin ? Lang.T("Zum Benutzer machen") : Lang.T("Zum Administrator machen"), () => Change(new { role = admin ? "user" : "admin" })),
                (Lang.T("Speichergrenze"), async () =>
                {
                    var (ok, bytes) = await AskQuota(Lang.T("Speichergrenze für ") + name);
                    if (!ok) return;
                    await kit.Api.Put($"api/users/{id}/storage", new Dictionary<string, object?> { ["quota_bytes"] = bytes }, kit.Ct);
                    await kit.Reload();
                }),
                (Lang.T("Standardgrenze verwenden"), async () => { await kit.Api.Post($"api/users/{id}/storage/reset", null, kit.Ct); await kit.Reload(); }),
                (Lang.T("Löschen"), async () =>
                {
                    if (!await ConfirmDelete(Lang.T("Benutzer löschen?"), name)) return;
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
        ("", Lang.T("Alles")), ("login", Lang.T("Anmeldungen")), ("login_failed", Lang.T("Fehlgeschlagene Anmeldungen")), ("logout", Lang.T("Abmeldungen")),
        ("playback", Lang.T("Abgespielte Titel")), ("download", "Downloads"), ("like", "Likes"), ("unlike", Lang.T("Likes entfernt")), ("delete", Lang.T("Gelöschte Dateien")),
        ("audio_replaced", Lang.T("Audio ersetzt")), ("album_compilation", Lang.T("Markierte Sampler")), ("lyrics_offset", Lang.T("Liedtext-Timing")),
        ("library_hidden", Lang.T("Ausgeblendet")), ("library_shown", Lang.T("Eingeblendet")), ("device_paired", Lang.T("Apps gekoppelt")), ("device_unpaired", Lang.T("Apps entkoppelt")),
        ("user_created", Lang.T("Benutzer hinzugefügt")), ("user_updated", Lang.T("Benutzer geändert")), ("user_deleted", Lang.T("Benutzer gelöscht")),
        ("password_changed", Lang.T("Passwörter geändert")), ("settings_changed", Lang.T("Einstellungen geändert"))
    ];

    private static string Did(string kind, string what) => kind switch
    {
        "login" => Lang.T("hat sich angemeldet"), "login_failed" => Lang.T("konnte sich nicht anmelden (falsches Passwort)"), "logout" => Lang.T("hat sich abgemeldet"),
        "playback" => Lang.F("hat {0} abgespielt", what), "download" => Lang.F("hat {0} heruntergeladen", what), "like" => Lang.F("gefällt {0}", what),
        "unlike" => Lang.F("hat den Like für {0} entfernt", what), "delete" => Lang.F("hat {0} gelöscht", what), "audio_replaced" => Lang.F("hat das Audio von {0} ersetzt", what),
        "album_compilation" => Lang.F("hat die Sampler-Markierung von {0} geändert", what), "lyrics_offset" => Lang.F("hat das Liedtext-Timing von {0} angepasst", what),
        "library_hidden" => Lang.F("hat {0} ausgeblendet", what), "library_shown" => Lang.F("hat {0} eingeblendet", what), "device_paired" => Lang.F("hat {0} gekoppelt", what),
        "device_unpaired" => Lang.F("hat die Kopplung von {0} aufgehoben", what), "user_created" => Lang.F("hat den Benutzer {0} angelegt", what),
        "user_updated" => Lang.F("hat den Benutzer {0} geändert", what), "user_deleted" => Lang.F("hat den Benutzer {0} gelöscht", what),
        "password_changed" => Lang.F("hat das Passwort von {0} geändert", what), "backup_restored" => Lang.T("hat eine Sicherung eingespielt"), "settings_changed" => Lang.F("hat Einstellungen geändert: {0}", what),
        _ => (kind + " " + what).Trim()
    };

    private View ActivityView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Aktivität"));
        if (!Unlocked(kit, admin: true)) return;
        var now = (await kit.Api.Get("api/activity/now", kit.Ct)).Items();
        if (now.Length > 0)
        {
            kit.Heading(Lang.T("Gerade"));
            var card = kit.Card();
            foreach (var entry in now)
            {
                var track = entry.Obj("track");
                kit.LinkedRow(card, track.Str("title"), Under(Names(track.Str("artist")), $"{entry.Str("username")}  ·  {entry.Str("client")}" + (entry.Bool("paused") ? Lang.T("  ·  pausiert") : ""), library: true),
                    kit.Cover(index.GetValueOrDefault(track.Str("track_id")), track.Str("title"), 44), null,
                    MoreButton((anchor, at) => NamedSongMenu(track.Str("title"), track.Str("artist"), index.GetValueOrDefault(track.Str("track_id")), anchor, at)));
            }
        }
        var entries = (await kit.Api.Get("api/activity?limit=150" + (activityKind.Length > 0 ? "&kind=" + activityKind : ""), kit.Ct)).Items("entries");
        kit.Heading(Lang.T("Verlauf"));
        kit.Choice(kit.Card(), Lang.T("Anzeigen"), "", ActivityKinds, activityKind, async value => { activityKind = value; await kit.Reload(); });
        if (entries.Length == 0) kit.Note(Lang.T("Noch keine Einträge."));
        else
        {
            var log = kit.Card();
            foreach (var entry in entries)
                kit.Row(log, (entry.Str("username", Lang.T("Jemand")) + " " + Did(entry.Str("kind"), entry.Str("summary"))).Trim(),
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
        kit.Field(card, Lang.T("Servername"), Lang.T("So erscheint der Server in Apps"), info.Str("name"), name => kit.Api.Patch("api/server", new { name }, kit.Ct));
        if (port.ValueKind == JsonValueKind.Object)
            kit.Row(card, "Port", port.Str("locked_by") is { Length: > 0 } locked ? Lang.T("Festgelegt durch ") + locked : Lang.T("Gilt nach einem Neustart"),
                null, null, kit.Value(port.Str("port")), kit.Button(Lang.T("Ändern"), async () =>
                {
                    var value = await Prompt(Lang.T("Port ändern"), Lang.T("Neuer Port"), port.Str("port"));
                    if (value == null || !int.TryParse(value, out var number)) return;
                    if (!await Confirm(Lang.T("Port ändern?"), Lang.F("Danach ist der Server unter Port {0} erreichbar. Du musst dich hier mit der neuen Adresse neu anmelden.", number), Lang.T("Ändern"))) return;
                    await kit.Api.Put("api/server/port", new { port = number, restart = port.Bool("can_restart") }, kit.Ct);
                    await kit.Reload();
                }, enabled: port.Str("locked_by").Length == 0));
        kit.Fact(card, "Version", info.Str("version"));
        if (update.Bool("update_available")) kit.Fact(card, Lang.T("Neue Version verfügbar"), update.Str("latest_version"));
        kit.Actions(
            kit.Button(Lang.T("Diagnose speichern"), async () =>
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "downtify-diagnose" };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeChoices.Add(Lang.T("Textdatei"), [".txt"]);
                if (await picker.PickSaveFileAsync() is not { } file) return;
                await using (var stream = File.Create(file.Path))
                    await kit.Api.SaveTo("api/diagnostics/export", stream, kit.Ct);
                Message(Notice, Lang.T("Gespeichert · ") + file.Name);
            }, "\uE9D9"),
            kit.Button(Lang.T("Alle Sitzungen beenden"), async () =>
            {
                if (!await ConfirmDelete(Lang.T("Alle Sitzungen beenden?"), Lang.T("Jeder Benutzer und jedes Gerät muss sich neu anmelden, auch diese App."), Lang.T("Beenden"))) return;
                await kit.Api.Post("api/auth/revoke-all", null, kit.Ct);
                Logout(this, new RoutedEventArgs());
            }, "\uE72E"));
    });
}
