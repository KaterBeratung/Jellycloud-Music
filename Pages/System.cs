using System.Text.Json;
using System.Text.Json.Nodes;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace JellycloudMusic;

// Downloader und Cookies, Benachrichtigungen und das Radio des Servers.
public sealed partial class MainWindow
{
    private View YoutubeView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("YouTube und yt-dlp"));
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/ytdlp", kit.Ct);
        var busy = data.Bool("busy");
        async Task Post(string path, object? body = null)
        {
            await kit.Api.Post(path, body, kit.Ct);
            await kit.Reload();
        }
        var card = kit.Card();
        kit.Fact(card, Lang.T("Aktive Version"), data.Str("running", data.Str("active")));
        kit.Fact(card, Lang.T("Neueste Version"), data.Str("latest"));
        kit.Fact(card, Lang.T("Letzter Fehler"), data.Str("error", data.Str("boot_error")));
        if (busy) kit.Fact(card, Lang.T("Gerade"), ServerWords.Downloader(data.Str("phase")));
        kit.Toggle(card, Lang.T("Automatisch aktuell halten"), Lang.T("Neue yt-dlp-Versionen selbst holen"), data.Bool("enabled"),
            value => kit.Api.Put("api/ytdlp", new { enabled = value }, kit.Ct));
        kit.Toggle(card, Lang.T("Danach selbst neu starten"), "", data.Bool("auto_restart"),
            value => kit.Api.Put("api/ytdlp", new Dictionary<string, object> { ["auto_restart"] = value }, kit.Ct));
        kit.Actions(
            kit.Button(Lang.T("Nach neuer Version suchen"), () => Post("api/ytdlp/check"), "\uE72C", true, !busy),
            kit.Button(Lang.T("Reparieren"), () => Post("api/ytdlp/repair"), "\uE90F", enabled: !busy),
            kit.Button(Lang.T("Vorige Version"), () => Post("api/ytdlp/use", new { version = "previous" }), enabled: !busy && data.Str("previous").Length > 0),
            kit.Button(Lang.T("Server neu starten"), async () =>
            {
                if (await Confirm(Lang.T("Downtify neu starten?"), Lang.T("Laufende Downloads werden unterbrochen."), Lang.T("Neu starten"))) await Post("api/ytdlp/restart");
            }, "\uE777", enabled: data.Bool("can_restart")));

        kit.Heading(Lang.T("YouTube-Cookies"));
        var cookies = await kit.Api.Get("api/cookies", kit.Ct);
        var box = kit.Card();
        var configured = cookies.Bool("configured");
        kit.Row(box, configured ? Lang.T("Hinterlegt") : Lang.T("Nicht hinterlegt"),
            configured ? string.Join("  ·  ", new[] { cookies.When("updated_at"), ServerWords.Cookies(cookies.Obj("health").Str("state")) }.Where(x => x.Length > 0))
                : Lang.T("Nötig, wenn YouTube Downloads mit „Bist du ein Bot?“ ablehnt."), null, null,
            kit.Button(Lang.T("cookies.txt wählen"), async () =>
            {
                var picker = new FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeFilter.Add(".txt");
                if (await picker.PickSingleFileAsync() is not { } file) return;
                if (new FileInfo(file.Path).Length > 1_000_000) { Message(Notice, Lang.T("Die Datei ist zu groß.")); return; }
                await kit.Api.Upload(System.Net.Http.HttpMethod.Post, "api/cookies", await File.ReadAllBytesAsync(file.Path, kit.Ct), "text/plain", kit.Ct);
                await kit.Reload();
            }, enabled: !cookies.Bool("locked")),
            configured ? kit.Button(Lang.T("Prüfen"), () => Post("api/cookies/check")) : null,
            configured ? kit.Button(Lang.T("Entfernen"), async () =>
            {
                if (!await ConfirmDelete(Lang.T("Cookies entfernen?"), Lang.T("YouTube wird dann wieder ohne Anmeldung genutzt."), Lang.T("Entfernen"))) return;
                await kit.Api.Delete("api/cookies", kit.Ct);
                await kit.Reload();
            }) : null);
        if (busy) kit.Every(3);
    });

    private static readonly (string Channel, string Label, (string Key, string Label, bool Secret)[] Fields)[] Channels =
    [
        ("discord", "Discord", [("webhook_url", Lang.T("Webhook-URL"), true), ("bot_token", Lang.T("Bot-Token"), true), ("channel_id", Lang.T("Kanal-ID"), false), ("allowed_users", Lang.T("Erlaubte Benutzer"), false)]),
        ("ntfy", "ntfy", [("server", "Server", false), ("topic", Lang.T("Thema"), false), ("token", "Token", true)]),
        ("gotify", "Gotify", [("server", "Server", false), ("token", "Token", true)]),
        ("webhook", "Webhook", [("url", "URL", true)])
    ];

    private static string Phase(string id) => id switch
    {
        "start" => Lang.T("Beginn"), "progress" => Lang.T("Fortschritt"), "finish" => Lang.T("Fertig"), "fail" => Lang.T("Fehler"),
        "doctor" => Lang.T("Doktor"), "upgrade" => Lang.T("Aufwerten"), "ratings" => Lang.T("Bewertungen"), "wanted" => Lang.T("Fehlende laden"), "backup" => Lang.T("Sicherung"),
        "loudness" => Lang.T("Lautheit"), "low_bitrate" => Lang.T("Niedrige Bitrate"), "youtube_upgrade" => Lang.T("YouTube ersetzen"), "covers" => Lang.T("Cover"),
        "download_failed" => Lang.T("Download fehlgeschlagen"), "download_done" => Lang.T("Download fertig"), "new_releases" => Lang.T("Neue Veröffentlichungen"),
        "watch_done" => Lang.T("Beobachtung fertig"), "watch_failing" => Lang.T("Beobachtung scheitert"), "disk_space" => Lang.T("Speicher knapp"),
        "slskd_outage" => Lang.T("slskd ausgefallen"), "youtube_cookies" => Lang.T("YouTube-Cookies"), "memory" => Lang.T("Arbeitsspeicher"),
        "maintenance" => Lang.T("Wartung"), "spotify_companion" => Lang.T("Spotify-Begleiter"), "ytdlp" => "yt-dlp", "spotify" => "Spotify", _ => id
    };

    private View NotificationsView() => new("Manage", async kit =>
    {
        kit.Title(Lang.T("Benachrichtigungen"));
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/notifications", kit.Ct);
        var model = JsonNode.Parse(data.Obj("settings").GetRawText())!.AsObject();

        // Die *_set-Angaben sind nur Auskunft und dürfen nicht zurückgeschickt werden.
        async Task Save(string[]? clear = null)
        {
            var copy = model.DeepClone().AsObject();
            if (copy["channels"] is JsonObject all)
                foreach (var channel in all.Select(c => c.Value).OfType<JsonObject>())
                    foreach (var key in channel.Select(p => p.Key).Where(k => k.EndsWith("_set")).ToArray()) channel.Remove(key);
            var body = new JsonObject { ["settings"] = copy, ["clear"] = new JsonArray((clear ?? []).Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()) };
            var result = await kit.Api.Put("api/notifications", body, kit.Ct);
            model = JsonNode.Parse(result.Obj("settings").GetRawText())!.AsObject();
            Message(Notice, Lang.T("Gespeichert"));
        }
        JsonObject Channel(string name)
        {
            if (model["channels"] is not JsonObject) model["channels"] = new JsonObject();
            var channels = model["channels"]!.AsObject();
            if (channels[name] is not JsonObject) channels[name] = new JsonObject();
            return channels[name]!.AsObject();
        }
        static bool On(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;

        var card = kit.Card();
        kit.Toggle(card, Lang.T("Benachrichtigungen senden"), "", On(model["enabled"]), value => { model["enabled"] = value; return Save(); });
        kit.Choice(card, Lang.T("Fortschritt melden"), "", [("30", Lang.T("alle 30 Sekunden")), ("60", Lang.T("jede Minute")), ("300", Lang.T("alle 5 Minuten")), ("900", Lang.T("alle 15 Minuten"))],
            model["progress_seconds"]?.ToString() ?? "300", value => { model["progress_seconds"] = int.Parse(value); return Save(); });
        foreach (var (name, label, fields) in Channels)
        {
            kit.Heading(label, kit.Button(Lang.T("Test senden"), async () =>
            {
                var result = await kit.Api.Post("api/notifications/test/" + name, new JsonObject { ["channel"] = new JsonObject() }, kit.Ct);
                Message(Notice, result.Bool("ok", true) ? Lang.T("Testnachricht gesendet") : Lang.T("Senden fehlgeschlagen"));
            }));
            var channel = Channel(name);
            var box = kit.Card();
            kit.Toggle(box, Lang.T("Diesen Kanal nutzen"), data.Obj("errors").Str(name), On(channel["enabled"]), value => { channel = Channel(name); channel["enabled"] = value; return Save(); });
            if (name == "discord")
            {
                kit.Choice(box, Lang.T("Art"), "", [("webhook", "Webhook"), ("bot", "Bot")], channel["mode"]?.ToString() ?? "webhook",
                    value => { channel = Channel(name); channel["mode"] = value; return Save(); });
                kit.Toggle(box, Lang.T("Befehle annehmen"), Lang.T("Nur im Bot-Modus"), On(channel["commands"]), value => { channel = Channel(name); channel["commands"] = value; return Save(); });
            }
            foreach (var (key, title, secret) in fields)
            {
                var stored = On(channel[key + "_set"]);
                kit.Field(box, title, stored ? Lang.T("Hinterlegt. Leer lassen, um es zu behalten.") : "", secret ? "" : channel[key]?.ToString() ?? "",
                    value =>
                    {
                        if (secret && value.Length == 0) return Task.CompletedTask;
                        channel = Channel(name);
                        channel[key] = value;
                        return Save();
                    }, secret);
                if (stored) kit.Row(box, Lang.F("{0} entfernen", title), "", null, null, kit.Button(Lang.T("Entfernen"), async () => { await Save([name + "." + key]); await kit.Reload(); }));
            }
            foreach (var (list, title) in new[] { ("tasks", Lang.T("Aufgaben")), ("phases", Lang.T("Zeitpunkte")), ("events", Lang.T("Ereignisse")) })
                kit.Row(box, title, string.Join(", ", (channel[list] as JsonArray)?.Select(x => Phase(x?.ToString() ?? "")) ?? []), null, null, kit.Button(Lang.T("Wählen"), async () =>
                {
                    channel = Channel(name);
                    var current = (channel[list] as JsonArray)?.Select(x => x?.ToString()).ToHashSet() ?? [];
                    var panel = new StackPanel();
                    var boxes = data.Strings(list).Select(id => new CheckBox { Content = Phase(id), Tag = id, IsChecked = current.Contains(id) }).ToArray();
                    foreach (var item in boxes) panel.Children.Add(item);
                    if (!await ShowDialog(label + " · " + title, Scrolling(panel, 420), Lang.T("Speichern"))) return;
                    channel[list] = new JsonArray(boxes.Where(b => b.IsChecked == true).Select(b => (JsonNode?)JsonValue.Create((string)b.Tag)).ToArray());
                    await Save();
                    await kit.Reload();
                }));
        }
    });

    // Das Radio verlangt bei Änderungen zusätzlich einen eigenen Kopf, den hier nur Lesezugriffe nicht brauchen.
    private View RadioView() => new("Manage", async kit =>
    {
        kit.Title("Radio");
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/v1/radio/settings", kit.Ct);
        if (data.Str("endpoint").Length == 0)
        {
            kit.Note(Lang.T("Auf diesem Server ist kein Radio eingerichtet (DOWNTIFY_SUBWAVE_URL)."));
            return;
        }
        var card = kit.Card();
        kit.Toggle(card, Lang.T("Radio aktivieren"), data.Str("endpoint"), data.Bool("enabled"),
            value => kit.Api.Post("api/v1/radio/settings", new { enabled = value }, kit.Ct));
        kit.Choice(card, Lang.T("Übergangsstil"), "", [("short", Lang.T("Kurz")), ("steady", Lang.T("Ruhig")), ("long", Lang.T("Lang"))], data.Str("transition"),
            value => kit.Api.Post("api/v1/radio/settings", new { transition = value }, kit.Ct));
        var now = await Optional(kit.Api.Get("api/v1/radio", kit.Ct), kit.Ct);
        if (now.Bool("online")) kit.Fact(card, Lang.T("Läuft gerade"), now.Str("title") + " – " + now.Str("artist"));
        kit.Actions(
            kit.Button(Lang.T("Verbindung prüfen"), async () =>
            {
                var result = await kit.Api.Post("api/v1/radio/settings/check", null, kit.Ct);
                Message(Notice, result.Str("state") == "connected" ? Lang.T("Das Radio ist verbunden") : Lang.T("Das Radio antwortet nicht"));
            }),
            kit.Button(Lang.T("Aufwecken"), () => kit.Api.Post("api/v1/radio/wake", null, kit.Ct)),
            kit.Button(Lang.T("Hier hören"), () => { PlayRadio(kit.Api, now.Str("title", "Radio"), now.Str("artist")); return Task.CompletedTask; },
                "\uF5B0", true, now.Bool("online")));
    });
}
