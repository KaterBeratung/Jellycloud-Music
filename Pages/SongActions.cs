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
            var more = new MenuFlyoutSubItem { Text = Lang.T("Ähnliches"), Icon = new FontIcon { Glyph = "\uE93E" } };
            more.Items.Add(MenuItem(Lang.T("Titel-Radio"), () => TrackRadio(track)));
            more.Items.Add(MenuItem(Lang.T("Künstler-Radio"), () => ArtistRadio(track.Artist.Split(',', ';')[0].Trim(), track)));
            more.Items.Add(MenuItem(Lang.T("Ähnliche Titel"), () => { Open(SimilarPage(track.Artist.Split(',', ';')[0].Trim(), track.Title)); return Task.CompletedTask; }));
            items.Add(more);
            items.Add(MenuItem(Lang.T("Kaufen"), () => BuyLinks(track.Artist, track.Title, track.Album), "\uE7BF"));
        }
        if (server == null || !track.InLibrary || track.LocalPath != null) return;
        var file = new MenuFlyoutSubItem { Text = Lang.T("Datei"), Icon = new FontIcon { Glyph = "\uE8A5" } };
        if (!server.IsSubsonic) file.Items.Add(MenuItem(Lang.T("Angaben bearbeiten"), () => EditTags(track)));
        file.Items.Add(MenuItem(Lang.T("Speichern unter"), () => SaveAs(track)));
        if (track.File != null)
        {
            file.Items.Add(MenuItem("Details", () => SongDetails(track)));
            file.Items.Add(MenuItem(Lang.T("Liedtext verschieben"), () => ShiftLyrics(track)));
            if (server.Admin)
            {
                if (track.Album.Length > 0)
                {
                    file.Items.Add(MenuItem(Lang.T("Album als Sampler führen"), () => MarkCompilation(track, true)));
                    file.Items.Add(MenuItem(Lang.T("Sampler-Markierung entfernen"), () => MarkCompilation(track, false)));
                }
                file.Items.Add(MenuItem(Lang.T("Audio ersetzen"), () => ReplaceAudio(track)));
                file.Items.Add(MenuItem(Lang.T("Eigene Audiodatei hochladen"), () => UploadReplacement(track)));
            }
            file.Items.Add(new MenuFlyoutSeparator());
            file.Items.Add(DangerItem(Lang.T("Vom Server löschen"), () => DeleteFromServer([track])));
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
        Message(Notice, (compilation ? Lang.T("Als Sampler markiert · ") : Lang.T("Markierung entfernt · ")) + track.Album);
        await RefreshLibrary();
    }

    private async Task EditTags(Track track)
    {
        if (server is not { } api) return;
        var input = await Ask(Lang.T("Angaben bearbeiten"), Lang.T("Speichern"),
            new Input(Lang.TitleField, track.Title), new Input(Lang.T("Künstler"), track.Artist), new Input("Album", track.Album),
            new Input(Lang.T("Albumkünstler"), track.AlbumArtist ?? ""), new Input(Lang.T("Titelnummer"), track.TrackNumber is > 0 ? track.TrackNumber.ToString()! : ""),
            new Input(Lang.T("Erschienen (Jahr oder Datum)"), track.ReleaseDate ?? ""), new Input("Genre", track.Genre ?? ""));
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
        Message(Notice, Lang.T("Gespeichert · ") + input[0]);
        await RefreshLibrary();
    }

    private async Task RefreshLibrary()
    {
        if (server is not { } api) return;
        var tracks = await api.LibraryAsync(false, lifetime.Token);
        if (api != server) return;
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
        picker.FileTypeChoices.Add(Lang.T("Audiodatei"), [extension]);
        if (await picker.PickSaveFileAsync() is not { } target) return;
        Message(Notice, Lang.T("Wird gespeichert · ") + track.Title);
        await using (var stream = File.Create(target.Path))
            await api.CopyAudio(track, stream, lifetime.Token, original: true);
        Message(Notice, Lang.T("Gespeichert · ") + target.Name);
    }

    private async Task SaveArchive(Shelf item)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var files = item.Tracks.Select(t => t.File).OfType<string>().Distinct().Take(2000).ToArray();
        if (files.Length == 0) return;
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.Downloads, SuggestedFileName = string.Join("_", item.Name.Split(Path.GetInvalidFileNameChars())) };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeChoices.Add(Lang.T("ZIP-Archiv"), [".zip"]);
        if (await picker.PickSaveFileAsync() is not { } target) return;
        Message(Notice, Lang.T("Archiv wird erstellt · ") + item.Name);
        var ticket = await api.Post("api/library/archive", new { files }, lifetime.Token);
        await using (var stream = File.Create(target.Path))
            await api.SaveTo("api/library/archive/" + Downtify.Q(ticket.Str("token")), stream, lifetime.Token);
        Message(Notice, Lang.T("Gespeichert · ") + target.Name);
    }

    private async Task SongDetails(Track track)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var data = api.Admin ? await api.Get("api/library/song-details?file=" + Downtify.Q(track.File!), lifetime.Token) : default;
        var from = await Optional(api.Get("api/monitor/provenance?file=" + Downtify.Q(track.File!), lifetime.Token), lifetime.Token);
        await Facts(track.Title, SongFacts.Of(data, track, from.Items("watches").Select(w => w.Str("name"))));
    }

    // Zwei Spalten wie „Angaben zum Titel“: Bezeichnung grau, Wert daneben zum Markieren; zwischen den Gruppen eine Linie.
    private Task Facts(string title, (string Label, string Value)[][] groups)
    {
        var grid = new Grid { ColumnSpacing = 16, Width = FormWidth };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        void Put(FrameworkElement element, int column, int span = 1)
        {
            Grid.SetRow(element, grid.RowDefinitions.Count - 1);
            Grid.SetColumn(element, column);
            Grid.SetColumnSpan(element, span);
            grid.Children.Add(element);
        }
        foreach (var group in groups)
        {
            if (grid.RowDefinitions.Count > 0)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Put(new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8), Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(24, 255, 255, 255)) }, 0, 2);
            }
            foreach (var (label, value) in group)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Put(new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 4), Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Muted"] }, 0);
                Put(new TextBlock { Text = value, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, 1);
            }
        }
        return ShowDialog(title, Scrolling(grid, 440), null, Lang.T("Schließen"));
    }
    private async Task ShiftLyrics(Track track)
    {
        if (server is not { } api || !await EnsureWeb()) return;
        var value = await Prompt(Lang.T("Liedtext verschieben"), Lang.T("Sekunden (positiv: Text erscheint später)"), "0.5", Lang.T("Verschieben"));
        if (value == null || !double.TryParse(value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds)) return;
        var offset = (int)Math.Round(seconds * 1000);
        if (offset == 0) return;
        await api.Post("api/library/lyrics/offset", new Dictionary<string, object> { ["file"] = track.File!, ["offset_ms"] = offset }, lifetime.Token);
        Message(Notice, Lang.T("Liedtext verschoben"));
        if (page == "Player" && playerTab == 1) DisplayPlayer();
    }

    private async Task ReplaceAudio(Track track)
    {
        if (server is not { } api || !await EnsureWeb(admin: true)) return;
        Message(Notice, Lang.T("Alternativen werden gesucht …"));
        var data = await api.Get("api/library/replace/candidates?file=" + Downtify.Q(track.File!), lifetime.Token);
        Message(Notice);
        var found = data.Items("candidates").Select(c => (Id: c.Str("video_id", c.Str("song_id", c.Str("url"))),
            Label: c.Str("name", c.Str("title")) + " – " + string.Join(", ", c.Strings("artists")) + "  (" + Track.Clock(c.Num("duration")) + ")")).Where(c => c.Id.Length > 0).ToArray();
        if (found.Length == 0) { await Info(Lang.T("Audio ersetzen"), Lang.T("Es wurde keine andere Quelle gefunden.")); return; }
        var input = await Ask(Lang.T("Audio ersetzen · ") + track.Title, Lang.T("Ersetzen"), new Input(Lang.T("Neue Quelle"), found[0].Id, Options: found));
        if (input == null) return;
        var result = await api.Post("api/library/replace", new Dictionary<string, object> { ["file"] = track.File!, ["video_id"] = input[0] }, lifetime.Token);
        Message(Notice, result.Bool("waiting") ? Lang.T("Wartet in der Wartungsschlange") : Lang.T("Audio ersetzt · ") + track.Title);
    }

    private async Task UploadReplacement(Track track)
    {
        if (server is not { } api || !await EnsureWeb(admin: true)) return;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        foreach (var ext in new[] { ".mp3", ".flac", ".m4a", ".ogg", ".opus", ".wav" }) picker.FileTypeFilter.Add(ext);
        if (await picker.PickSingleFileAsync() is not { } source) return;
        if (!await Confirm(Lang.T("Audiodatei ersetzen?"), Lang.F("{0} bekommt den Ton aus „{1}“.", track.Title, source.Name), Lang.T("Ersetzen"))) return;
        var bytes = await File.ReadAllBytesAsync(source.Path, lifetime.Token);
        Message(Notice, Lang.T("Wird hochgeladen …"));
        await api.Upload(System.Net.Http.HttpMethod.Post,
            "api/library/replace/upload?file=" + Downtify.Q(track.File!) + "&name=" + Downtify.Q(source.Name), bytes, "application/octet-stream", lifetime.Token);
        Message(Notice, Lang.T("Audio ersetzt · ") + track.Title);
    }

}
