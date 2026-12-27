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
        kit.Title("YouTube und yt-dlp");
        if (!Unlocked(kit, admin: true)) return;
        var data = await kit.Api.Get("api/ytdlp", kit.Ct);
        var busy = data.Bool("busy");
        async Task Post(string path, object? body = null)
        {
            await kit.Api.Post(path, body, kit.Ct);
            await kit.Reload();
        }
        var card = kit.Card();
        kit.Fact(card, "Aktive Version", data.Str("running", data.Str("active")));
        kit.Fact(card, "Neueste Version", data.Str("latest"));
        kit.Fact(card, "Letzter Fehler", data.Str("error", data.Str("boot_error")));
        if (busy) kit.Fact(card, "Gerade", data.Str("phase", "beschäftigt"));
        kit.Toggle(card, "Automatisch aktuell halten", "Neue yt-dlp-Versionen selbst holen", data.Bool("enabled"),
            value => kit.Api.Put("api/ytdlp", new { enabled = value }, kit.Ct));
        kit.Toggle(card, "Danach selbst neu starten", "", data.Bool("auto_restart"),
            value => kit.Api.Put("api/ytdlp", new Dictionary<string, object> { ["auto_restart"] = value }, kit.Ct));
        kit.Actions(
            kit.Button("Nach neuer Version suchen", () => Post("api/ytdlp/check"), "\uE72C", true, !busy),
            kit.Button("Reparieren", () => Post("api/ytdlp/repair"), "\uE90F", enabled: !busy),
            kit.Button("Vorige Version", () => Post("api/ytdlp/use", new { version = "previous" }), enabled: !busy && data.Str("previous").Length > 0),
            kit.Button("Server neu starten", async () =>
            {
                if (await Confirm("Downtify neu starten?", "Laufende Downloads werden unterbrochen.", "Neu starten")) await Post("api/ytdlp/restart");
            }, "\uE777", enabled: data.Bool("can_restart")));

        kit.Heading("YouTube-Cookies");
        var cookies = await kit.Api.Get("api/cookies", kit.Ct);
        var box = kit.Card();
        var configured = cookies.Bool("configured");
        kit.Row(box, configured ? "Hinterlegt" : "Nicht hinterlegt",
            configured ? string.Join("  ·  ", new[] { cookies.When("updated_at"), cookies.Obj("health").Str("state"), cookies.Obj("health").Str("message") }.Where(x => x.Length > 0))
                : "Nötig, wenn YouTube Downloads mit „Bist du ein Bot?“ ablehnt.", null, null,
            kit.Button("cookies.txt wählen", async () =>
            {
                var picker = new FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeFilter.Add(".txt");
                if (await picker.PickSingleFileAsync() is not { } file) return;
                if (new FileInfo(file.Path).Length > 1_000_000) { Message(Notice, "Die Datei ist zu groß."); return; }
                await kit.Api.Upload(System.Net.Http.HttpMethod.Post, "api/cookies", await File.ReadAllBytesAsync(file.Path, kit.Ct), "text/plain", kit.Ct);
                await kit.Reload();
            }, enabled: !cookies.Bool("locked")),
            configured ? kit.Button("Prüfen", () => Post("api/cookies/check")) : null,
            configured ? kit.Button("Entfernen", async () =>
            {
                if (!await ConfirmDelete("Cookies entfernen?", "YouTube wird dann wieder ohne Anmeldung genutzt.", "Entfernen")) return;
                await kit.Api.Delete("api/cookies", kit.Ct);
                await kit.Reload();
            }) : null);
        if (busy) kit.Every(3);
    });

    private static readonly (string Channel, string Label, (string Key, string Label, bool Secret)[] Fields)[] Channels =
    [
        ("discord", "Discord", [("webhook_url", "Webhook-URL", true), ("bot_token", "Bot-Token", true), ("channel_id", "Kanal-ID", false), ("allowed_users", "Erlaubte Benutzer", false)]),
        ("ntfy", "ntfy", [("server", "Server", false), ("topic", "Thema", false), ("token", "Token", true)]),
        ("gotify", "Gotify", [("server", "Server", false), ("token", "Token", true)]),
        ("webhook", "Webhook", [("url", "URL", true)])
    ];

    private static string Phase(string id) => id switch
    {
        "start" => "Beginn", "progress" => "Fortschritt", "finish" => "Fertig", "fail" => "Fehler",
        "doctor" => "Doktor", "upgrade" => "Aufwerten", "ratings" => "Bewertungen", "wanted" => "Fehlende laden", "backup" => "Sicherung",
        "loudness" => "Lautheit", "low_bitrate" => "Niedrige Bitrate", "youtube_upgrade" => "YouTube ersetzen", "covers" => "Cover",
        "download_failed" => "Download fehlgeschlagen", "download_done" => "Download fertig", "new_releases" => "Neue Veröffentlichungen",
        "watch_done" => "Beobachtung fertig", "watch_failing" => "Beobachtung scheitert", "disk_space" => "Speicher knapp",
        "slskd_outage" => "slskd ausgefallen", "youtube_cookies" => "YouTube-Cookies", "memory" => "Arbeitsspeicher",
        "maintenance" => "Wartung", _ => id
    };

    private View NotificationsView() => new("Manage", async kit =>
    {
        kit.Title("Benachrichtigungen");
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
            Message(Notice, "Gespeichert");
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
        kit.Toggle(card, "Benachrichtigungen senden", "", On(model["enabled"]), value => { model["enabled"] = value; return Save(); });
        kit.Choice(card, "Fortschritt melden", "", [("30", "alle 30 Sekunden"), ("60", "jede Minute"), ("300", "alle 5 Minuten"), ("900", "alle 15 Minuten")],
            model["progress_seconds"]?.ToString() ?? "300", value => { model["progress_seconds"] = int.Parse(value); return Save(); });
        foreach (var (name, label, fields) in Channels)
        {
            kit.Heading(label, kit.Button("Test senden", async () =>
            {
                var result = await kit.Api.Post("api/notifications/test/" + name, new JsonObject { ["channel"] = new JsonObject() }, kit.Ct);
                Message(Notice, result.Bool("ok", true) ? "Testnachricht gesendet" : "Senden fehlgeschlagen");
            }));
            var channel = Channel(name);
            var box = kit.Card();
            kit.Toggle(box, "Diesen Kanal nutzen", data.Obj("errors").Str(name), On(channel["enabled"]), value => { channel = Channel(name); channel["enabled"] = value; return Save(); });
            if (name == "discord")
            {
                kit.Choice(box, "Art", "", [("webhook", "Webhook"), ("bot", "Bot")], channel["mode"]?.ToString() ?? "webhook",
                    value => { channel = Channel(name); channel["mode"] = value; return Save(); });
                kit.Toggle(box, "Befehle annehmen", "Nur im Bot-Modus", On(channel["commands"]), value => { channel = Channel(name); channel["commands"] = value; return Save(); });
            }
            foreach (var (key, title, secret) in fields)
            {
                var stored = On(channel[key + "_set"]);
                kit.Field(box, title, stored ? "Hinterlegt. Leer lassen, um es zu behalten." : "", secret ? "" : channel[key]?.ToString() ?? "",
                    value =>
                    {
                        if (secret && value.Length == 0) return Task.CompletedTask;
                        channel = Channel(name);
                        channel[key] = value;
                        return Save();
                    }, secret);
                if (stored) kit.Row(box, title + " entfernen", "", null, null, kit.Button("Entfernen", async () => { await Save([name + "." + key]); await kit.Reload(); }));
            }
            foreach (var (list, title) in new[] { ("tasks", "Aufgaben"), ("phases", "Zeitpunkte"), ("events", "Ereignisse") })
                kit.Row(box, title, string.Join(", ", (channel[list] as JsonArray)?.Select(x => Phase(x?.ToString() ?? "")) ?? []), null, null, kit.Button("Wählen", async () =>
                {
                    channel = Channel(name);
                    var current = (channel[list] as JsonArray)?.Select(x => x?.ToString()).ToHashSet() ?? [];
                    var panel = new StackPanel();
                    var boxes = data.Strings(list).Select(id => new CheckBox { Content = Phase(id), Tag = id, IsChecked = current.Contains(id) }).ToArray();
                    foreach (var item in boxes) panel.Children.Add(item);
                    if (!await ShowDialog(label + " · " + title, new ScrollViewer { Content = panel, MaxHeight = 420 }, "Speichern")) return;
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
            kit.Note("Auf diesem Server ist kein Radio eingerichtet (DOWNTIFY_SUBWAVE_URL).");
            return;
        }
        var card = kit.Card();
        kit.Toggle(card, "Radio aktivieren", data.Str("endpoint"), data.Bool("enabled"),
            value => kit.Api.Post("api/v1/radio/settings", new { enabled = value }, kit.Ct));
        kit.Choice(card, "Übergangsstil", "", [("short", "Kurz"), ("steady", "Ruhig"), ("long", "Lang")], data.Str("transition"),
            value => kit.Api.Post("api/v1/radio/settings", new { transition = value }, kit.Ct));
        var now = await Optional(kit.Api.Get("api/v1/radio", kit.Ct), kit.Ct);
        if (now.Bool("online")) kit.Fact(card, "Läuft gerade", now.Str("title") + " – " + now.Str("artist"));
        kit.Actions(
            kit.Button("Verbindung prüfen", async () =>
            {
                var result = await kit.Api.Post("api/v1/radio/settings/check", null, kit.Ct);
                Message(Notice, "Radio: " + result.Str("state"));
            }),
            kit.Button("Aufwecken", () => kit.Api.Post("api/v1/radio/wake", null, kit.Ct)),
            kit.Button("Hier hören", () => { PlayRadio(kit.Api, now.Str("title", "Radio"), now.Str("artist")); return Task.CompletedTask; },
                "\uE768", true, now.Bool("online")));
    });
}
