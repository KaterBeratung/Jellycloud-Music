using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace JellycloudMusic;

// Aktionen für einen Titel: Angaben ändern, als Datei speichern, Liedtext verschieben, ersetzen und löschen.
public sealed partial class MainWindow
{
    private void ExtendSongMenu(Track track, IList<MenuFlyoutItemBase> items)
    {
        if (server is { LibraryOnly: false } && track.Podcast == null && track.Artist.Length > 0)
        {
            var more = new MenuFlyoutSubItem { Text = "Ähnliches", Icon = new FontIcon { Glyph = "\uE93E" } };
            more.Items.Add(MenuItem("Titel-Radio", () => TrackRadio(track)));
            more.Items.Add(MenuItem("Künstler-Radio", () => ArtistRadio(track.Artist.Split(',', ';')[0].Trim(), track)));
            more.Items.Add(MenuItem("Ähnliche Titel", () => { Open(SimilarPage(track.Artist.Split(',', ';')[0].Trim(), track.Title)); return Task.CompletedTask; }));
            items.Add(more);
            items.Add(MenuItem("Kaufen", () => BuyLinks(track.Artist, track.Title, track.Album), "\uE7BF"));
        }
        if (server == null || !track.InLibrary || track.LocalPath != null) return;
        var file = new MenuFlyoutSubItem { Text = "Datei", Icon = new FontIcon { Glyph = "\uE8A5" } };
        file.Items.Add(MenuItem("Angaben bearbeiten", () => EditTags(track)));
        file.Items.Add(MenuItem("Speichern unter", () => SaveAs(track)));
        if (track.File != null)
        {
            file.Items.Add(MenuItem("Details", () => SongDetails(track)));
            file.Items.Add(MenuItem("Liedtext verschieben", () => ShiftLyrics(track)));
            if (server.Admin)
            {
                if (track.Album.Length > 0)
                {
                    file.Items.Add(MenuItem("Album als Sampler führen", () => MarkCompilation(track, true)));
                    file.Items.Add(MenuItem("Sampler-Markierung entfernen", () => MarkCompilation(track, false)));
                }
                file.Items.Add(MenuItem("Audio ersetzen", () => ReplaceAudio(track)));
                file.Items.Add(MenuItem("Eigene Audiodatei hochladen", () => UploadReplacement(track)));
            }
            file.Items.Add(new MenuFlyoutSeparator());
            file.Items.Add(DangerItem("Vom Server löschen", () => DeleteFromServer(track)));
        }
        items.Add(file);
    }

    // Ein Sampler bleibt in der Mediathek ein Album, auch wenn jeder Titel einen anderen Künstler hat.
    private async Task MarkCompilation(Track track, bool compilation)
    {
        if (server is not { } api) return;
        var files = library.Where(t => t.Key == track.Key && t.File != null).Select(t => t.File!).ToArray();
        if (files.Length == 0) return;
        await api.Post("api/library/compilation", new { files, compilation }, lifetime.Token);
        Message(Notice, (compilation ? "Als Sampler markiert · " : "Markierung entfernt · ") + track.Album);
        await RefreshLibrary();
    }

    private async Task EditTags(Track track)
    {
        if (server is not { } api) return;
        var input = await Ask("Angaben bearbeiten", "Speichern",
            new Input("Titel", track.Title), new Input("Künstler", track.Artist), new Input("Album", track.Album),
            new Input("Albumkünstler", track.AlbumArtist ?? ""), new Input("Titelnummer", track.TrackNumber is > 0 ? track.TrackNumber.ToString()! : ""),
            new Input("Erschienen (Jahr oder Datum)", track.ReleaseDate ?? ""), new Input("Genre", track.Genre ?? ""));
        if (input == null) return;
        var changes = new Dictionary<string, object>();
        void Change(string name, string value, string before) { if (value != before) changes[name] = value; }
        Change("title", input[0], track.Title);
        Change("artist", input[1], track.Artist);
        Change("album", input[2], track.Album);
        Change("album_artist", input[3], track.AlbumArtist ?? "");
        Change("release_date", input[5], track.ReleaseDate ?? "");
        Change("genre", input[6], track.Genre ?? "");
        if (int.TryParse(input[4], out var number) && number != track.TrackNumber) changes["track_number"] = number;
        if (changes.Count == 0) return;
        await api.Patch("api/v1/tracks/" + Downtify.Q(track.Id) + "/metadata", new Dictionary<string, object> { ["changes"] = changes }, lifetime.Token);
        Message(Notice, "Gespeichert · " + input[0]);
        await RefreshLibrary();
    }

    private async Task RefreshLibrary()
    {
        if (server is not { } api) return;
        var tracks = await api.LibraryAsync(false, lifetime.Token);
        if (api != server) return;
        covers.Clear();
        library = tracks;
        Reindex();
        RefreshView();
        RememberState();
        _ = ResolveWishes();
    }

    private async Task SaveAs(Track track)
    {
        if (server is not { } api) return;
        var extension = "." + (string.IsNullOrEmpty(track.Codec) ? "mp3" : track.Codec.ToLowerInvariant());
        if (track.File != null && Path.GetExtension(track.File) is { Length: > 1 } real) extension = real.ToLowerInvariant();
        var name = string.Join("_", (track.Artist + " - " + track.Title).Split(Path.GetInvalidFileNameChars()));
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.MusicLibrary, SuggestedFileName = name };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeChoices.Add("Audiodatei", [extension]);
        if (await picker.PickSaveFileAsync() is not { } target) return;
        Message(Notice, "Wird gespeichert · " + track.Title);
        await using (var stream = File.Create(target.Path))
            await api.CopyAudio(track, stream, lifetime.Token);
        Message(Notice, "Gespeichert · " + target.Name);
    }

    private async Task SaveArchive(Shelf item)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var files = item.Tracks.Select(t => t.File).OfType<string>().Distinct().Take(2000).ToArray();
        if (files.Length == 0) return;
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.Downloads, SuggestedFileName = string.Join("_", item.Name.Split(Path.GetInvalidFileNameChars())) };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeChoices.Add("ZIP-Archiv", [".zip"]);
        if (await picker.PickSaveFileAsync() is not { } target) return;
        Message(Notice, "Archiv wird erstellt · " + item.Name);
        var ticket = await api.Post("api/library/archive", new { files }, lifetime.Token);
        await using (var stream = File.Create(target.Path))
            await api.SaveTo("api/library/archive/" + Downtify.Q(ticket.Str("token")), stream, lifetime.Token);
        Message(Notice, "Gespeichert · " + target.Name);
    }

    private async Task SongDetails(Track track)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var lines = new List<string>();
        if (api.Admin)
        {
            var data = await api.Get("api/library/song-details?file=" + Downtify.Q(track.File!), lifetime.Token);
            lines.Add("Pfad: " + data.Str("path", track.File!));
            if (data.Num("size") > 0) lines.Add("Größe: " + JsonRead.Size(data.Num("size")));
            if (data.When("modified") is { Length: > 0 } modified) lines.Add("Geändert: " + modified);
            if (data.Str("provider") is { Length: > 0 } provider) lines.Add("Quelle: " + provider);
            foreach (var group in new[] { "tags", "ids" })
                if (data.Obj(group) is { ValueKind: System.Text.Json.JsonValueKind.Object } values)
                    lines.AddRange(values.EnumerateObject().Where(p => p.Value.ToString().Length is > 0 and < 200)
                        .Select(p => p.Name + ": " + p.Value));
        }
        else lines.Add("Datei: " + track.File);
        var from = await Optional(api.Get("api/monitor/provenance?file=" + Downtify.Q(track.File!), lifetime.Token), lifetime.Token);
        foreach (var watch in from.Items("watches")) lines.Add("Aus Beobachtung: " + watch.Str("name"));
        await Info(track.Title, string.Join("\n", lines));
    }

    private async Task ShiftLyrics(Track track)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var value = await Prompt("Liedtext verschieben", "Sekunden (positiv: Text erscheint später)", "0.5", "Verschieben");
        if (value == null || !double.TryParse(value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds)) return;
        var offset = (int)Math.Round(seconds * 1000);
        if (offset == 0) return;
        await api.Post("api/library/lyrics/offset", new Dictionary<string, object> { ["file"] = track.File!, ["offset_ms"] = offset }, lifetime.Token);
        Message(Notice, "Liedtext verschoben");
        if (page == "Player" && playerTab == 1) DisplayPlayer();
    }

    private async Task ReplaceAudio(Track track)
    {
        if (server is not { } api || !await EnsureWeb(admin: true)) return;
        Message(Notice, "Alternativen werden gesucht …");
        var data = await api.Get("api/library/replace/candidates?file=" + Downtify.Q(track.File!), lifetime.Token);
        Message(Notice);
        var found = data.Items("candidates").Select(c => (Id: c.Str("video_id", c.Str("song_id", c.Str("url"))),
            Label: c.Str("name", c.Str("title")) + " – " + string.Join(", ", c.Strings("artists")) + "  (" + Track.Clock(c.Num("duration")) + ")")).Where(c => c.Id.Length > 0).ToArray();
        if (found.Length == 0) { await Info("Audio ersetzen", "Es wurde keine andere Quelle gefunden."); return; }
        var input = await Ask("Audio ersetzen · " + track.Title, "Ersetzen", new Input("Neue Quelle", found[0].Id, Options: found));
        if (input == null) return;
        var result = await api.Post("api/library/replace", new Dictionary<string, object> { ["file"] = track.File!, ["video_id"] = input[0] }, lifetime.Token);
        Message(Notice, result.Bool("waiting") ? "Wartet in der Wartungsschlange" : "Audio ersetzt · " + track.Title);
    }

    private async Task UploadReplacement(Track track)
    {
        if (server is not { } api || !await EnsureWeb(admin: true)) return;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        foreach (var ext in new[] { ".mp3", ".flac", ".m4a", ".ogg", ".opus", ".wav" }) picker.FileTypeFilter.Add(ext);
        if (await picker.PickSingleFileAsync() is not { } source) return;
        if (!await Confirm("Audiodatei ersetzen?", track.Title + " bekommt den Ton aus „" + source.Name + "“.", "Ersetzen")) return;
        var bytes = await File.ReadAllBytesAsync(source.Path, lifetime.Token);
        Message(Notice, "Wird hochgeladen …");
        await api.Upload(System.Net.Http.HttpMethod.Post,
            "api/library/replace/upload?file=" + Downtify.Q(track.File!) + "&name=" + Downtify.Q(source.Name), bytes, "application/octet-stream", lifetime.Token);
        Message(Notice, "Audio ersetzt · " + track.Title);
    }

    // Mit eingerichtetem Papierkorb lässt sich das Löschen rückgängig machen, sonst nicht.
    private async Task DeleteFromServer(Track track)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var trash = api.Admin ? await Optional(api.Get("api/v1/library/trash/capabilities", lifetime.Token), lifetime.Token) : default;
        if (trash.Bool("enabled") && trash.Bool("can_manage"))
        {
            var request = await api.Post("api/v1/library/trash/preview", new Dictionary<string, object> { ["track_ids"] = new[] { track.Id } }, lifetime.Token);
            var state = default(System.Text.Json.JsonElement);
            for (var i = 0; i < 40; i++)
            {
                state = await api.Get("api/v1/library/trash/preview/" + Downtify.Q(request.Str("request_id")), lifetime.Token);
                if (state.Str("state") != "preparing") break;
                await Task.Delay(500, lifetime.Token);
            }
            var confirmation = state.Obj("preview").Str("confirmation");
            if (confirmation.Length == 0) { Message(Notice, "Der Papierkorb ist gerade beschäftigt."); return; }
            if (!await ConfirmDelete("In den Papierkorb?", track + "\n\nUnter Verwaltung › Papierkorb lässt sich das rückgängig machen.", "Verschieben")) return;
            await api.Post("api/v1/library/trash/confirm", new { confirmation }, lifetime.Token);
            Message(Notice, "In den Papierkorb verschoben · " + track.Title);
        }
        else
        {
            if (!await ConfirmDelete("Endgültig vom Server löschen?", track + "\n\nDie Datei wird unwiderruflich gelöscht.")) return;
            var result = await api.Delete("delete?file=" + Downtify.Q(track.File!), lifetime.Token);
            if (!result.Bool("deleted") && !result.Bool("released"))
            { Message(Notice, "Nicht gelöscht: " + result.Str("error", "keine Berechtigung")); return; }
            Message(Notice, "Gelöscht · " + track.Title);
        }
        await Task.Delay(800, lifetime.Token);
        await RefreshLibrary();
    }
}
