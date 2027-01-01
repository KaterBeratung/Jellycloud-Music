using System.Text.Json;
using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Hörstatistik und Jahresrückblick aus Downtify.
public sealed partial class MainWindow
{
    private int statsDays = 30;

    private static int TimeZoneMinutes() => (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes;

    private View StatsView() => new("Stats", async kit =>
    {
        kit.Title(Lang.T("Statistik"), Lang.T("Was du hörst und was dazugekommen ist"));
        if (!Unlocked(kit)) return;
        var data = await kit.Api.Get($"api/stats?days={statsDays}&tz={TimeZoneMinutes()}", kit.Ct);
        var periods = new List<UIElement>();
        foreach (var (days, label) in new[] { (7, Lang.T("7 Tage")), (30, Lang.T("30 Tage")), (90, Lang.T("90 Tage")), (365, Lang.T("1 Jahr")), (0, Lang.T("Alles")) })
            periods.Add(kit.Button(label, () => { statsDays = days; return kit.Reload(); }, primary: statsDays == days));
        periods.Add(kit.Button(Lang.T("Jahresrückblick"), () => { Open(YearView(DateTime.Now.Year)); return Task.CompletedTask; }, "\uE787"));
        kit.Actions(periods.ToArray());

        var listening = data.Obj("listening");
        var downloads = data.Obj("downloads");
        kit.Stats((listening.Int("plays").ToString("N0"), Lang.T("Wiedergaben")), (JsonRead.Span(listening.Num("seconds")), Lang.T("Hörzeit")),
            (listening.Int("tracks").ToString("N0"), Lang.T("Titel")), (listening.Int("artists").ToString("N0"), Lang.T("Künstler")),
            (downloads.Int("songs").ToString("N0"), Lang.T("Neu geladen")), (JsonRead.Size(downloads.Num("bytes")), Lang.T("Speicher")));
        Chart(kit, data.Items("series"), data.Str("unit"));
        Ranking(kit, Lang.T("Meistgehörte Titel"), listening.Items("top_tracks"), r => r.Str("title"), r => r.Str("artist"), PlayRanked(r => r.Str("title")), menu: RankedSongMenu(r => r.Str("title")));
        SaveTopSongs(kit, listening.Items("top_tracks"), r => r.Str("title"));
        Ranking(kit, Lang.T("Meistgehörte Künstler"), listening.Items("top_artists"), r => r.Str("name"), _ => "", OpenRankedArtist, menu: RankedArtistMenu);
        SaveTopArtists(kit, listening.Items("top_artists"));
        Ranking(kit, Lang.T("Meistgehörte Alben"), listening.Items("top_albums"), r => r.Str("name"), r => r.Str("artist"), OpenRankedAlbum(r => r.Str("name")), menu: RankedAlbumMenu(r => r.Str("name")));
        GenreRanking(kit, "Genres", listening.Items("genres"));
        kit.Actions(kit.Button(Lang.T("Hörverlauf löschen"), async () =>
        {
            if (!await ConfirmDelete(Lang.T("Hörverlauf löschen?"), kit.Api.Admin
                ? Lang.T("Als Administrator löschst du den Verlauf aller Benutzer. Das lässt sich nicht rückgängig machen.")
                : Lang.T("Das lässt sich nicht rückgängig machen."))) return;
            await kit.Api.Delete("api/stats/listens", kit.Ct);
            await kit.Reload();
        }, "\uE74D"));
    });

    // Ein schlichtes Säulendiagramm der Wiedergaben je Zeitraum.
    private void Chart(PageKit kit, JsonElement[] series, string unit)
    {
        if (series.Length == 0) return;
        var peak = Math.Max(1, series.Max(s => s.Num("plays")));
        kit.Heading(unit switch { "month" => Lang.T("Wiedergaben je Monat"), "week" => Lang.T("Wiedergaben je Woche"), _ => Lang.T("Wiedergaben je Tag") });
        var grid = new Grid { Height = 150, ColumnSpacing = 3 };
        for (var i = 0; i < series.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var plays = series[i].Num("plays");
            var bar = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, Height = Math.Max(2, plays / peak * 140), MaxWidth = 34,
                CornerRadius = new CornerRadius(4, 4, 0, 0),
                Background = plays > 0 ? (Brush)Application.Current.Resources["Accent"] : Ink(255, 255, 255, 26)
            };
            var label = series[i].Str("start") + ": " + (plays == 1 ? Lang.T("1 Wiedergabe") : plays + Lang.T(" Wiedergaben"));
            Label(bar, label);
            Grid.SetColumn(bar, i);
            grid.Children.Add(bar);
        }
        kit.Add(new Border { Background = Ink(255, 255, 255, 14), CornerRadius = new CornerRadius(20), Padding = new Thickness(16), Child = grid });
    }

    // Ein Klick auf den Eintrag spielt den Titel, sofern er noch in der Mediathek liegt.
    private Func<JsonElement, Func<Task>?> PlayRanked(Func<JsonElement, string> title) => row =>
    {
        if (RankedTrack(title(row), row.Str("artist")) is not { } track) return null;
        return () => { PlayNow(track); return Task.CompletedTask; };
    };

    private Track? RankedTrack(string title, string artist) => library.FirstOrDefault(t => t.Title.Equals(title, StringComparison.OrdinalIgnoreCase)
        && (artist.Length == 0 || t.Artist.Contains(artist, StringComparison.OrdinalIgnoreCase) || artist.Contains(t.Artist, StringComparison.OrdinalIgnoreCase)));

    // Die Titel der Bestenliste als Playlist.
    private void SaveTopSongs(PageKit kit, JsonElement[] rows, Func<JsonElement, string> title)
    {
        var tracks = rows.Take(10).Select(r => RankedTrack(title(r), r.Str("artist"))).OfType<Track>().ToArray();
        if (CanSavePlaylist(tracks)) kit.Actions(kit.Button(Lang.T("Als Playlist speichern"), () => SavePlaylist(Mixes.TopName, tracks), "\uE710"));
    }

    // Bis zu fünf Titel je Künstler der Top 10.
    private void SaveTopArtists(PageKit kit, JsonElement[] rows)
    {
        var owned = rows.Take(10).Select(r => artists.FirstOrDefault(a => a.Name.Equals(r.Str("name"), StringComparison.OrdinalIgnoreCase))?.Tracks ?? []).ToArray();
        if (CanSavePlaylist(owned.SelectMany(t => t)))
            kit.Actions(kit.Button(Lang.T("Als Playlist speichern"),
                () => SavePlaylist(Lang.T("Top-Künstler"), owned.SelectMany(t => t.OrderBy(_ => Random.Shared.Next()).Take(5)).ToArray()), "\uE710"));
    }

    // Ein Klick auf ein Genre macht daraus eine Playlist, nach Rückfrage.
    private void GenreRanking(PageKit kit, string title, JsonElement[] rows)
    {
        bool Offered(JsonElement row) => CanSavePlaylist(Mixes.OfGenre(library, row.Str("name"), Random.Shared));
        Ranking(kit, title, rows, r => r.Str("name"), _ => "", row =>
        {
            if (!Offered(row)) return null;
            var genre = row.Str("name");
            return async () =>
            {
                if (await Confirm(Lang.T("Playlist erstellen"), Lang.F("Playlist aus „{0}“ erstellen?", genre), Lang.T("Erstellen")))
                    await SavePlaylist(genre + "-Mix", Mixes.OfGenre(library, genre, Random.Shared));
            };
        }, row => Offered(row) ? new FontIcon { Glyph = "\uE710", FontSize = 16, Foreground = (Brush)Application.Current.Resources["Accent"] } : null);
    }

    private Func<Task>? OpenRankedArtist(JsonElement row) => () => { ShowArtist(row.Str("name"), true); return Task.CompletedTask; };

    private Func<JsonElement, Func<Task>?> OpenRankedAlbum(Func<JsonElement, string> name) => row =>
        () => { ShowAlbum(row.Str("artist"), name(row), true); return Task.CompletedTask; };

    private Func<JsonElement, Action<FrameworkElement, Windows.Foundation.Point?>> RankedSongMenu(Func<JsonElement, string> title) => row =>
        (anchor, at) => NamedSongMenu(title(row), row.Str("artist"), RankedTrack(title(row), row.Str("artist")), anchor, at);

    private Action<FrameworkElement, Windows.Foundation.Point?> RankedArtistMenu(JsonElement row) =>
        (anchor, at) => NamedArtistMenu(row.Str("name"), anchor, at);

    private Func<JsonElement, Action<FrameworkElement, Windows.Foundation.Point?>> RankedAlbumMenu(Func<JsonElement, string> name) => row =>
        (anchor, at) => NamedAlbumMenu(name(row), row.Str("artist"), anchor, at);

    private void Ranking(PageKit kit, string title, JsonElement[] rows, Func<JsonElement, string> name, Func<JsonElement, string> detail,
        Func<JsonElement, Func<Task>?>? open = null, Func<JsonElement, UIElement?>? mark = null,
        Func<JsonElement, Action<FrameworkElement, Windows.Foundation.Point?>>? menu = null)
    {
        if (rows.Length == 0) return;
        kit.Heading(title);
        var card = kit.Card();
        var peak = Math.Max(1, rows.Max(r => r.Num("plays")));
        var place = 1;
        foreach (var row in rows.Take(10))
        {
            var text = detail(row);
            var plays = row.Int("plays");
            var count = plays == 1 ? Lang.T("1 Wiedergabe") : plays + Lang.T(" Wiedergaben");
            var label = place++ + ".  " + name(row);
            var more = menu == null ? null : MoreButton(menu(row), Lang.T("Weitere Optionen"));
            if (text.Length > 0) kit.LinkedRow(card, label, Under(Names(text), count, library: true), null, open?.Invoke(row), more);
            else kit.Row(card, label, count, null, open?.Invoke(row), mark?.Invoke(row), more);
            kit.Bar(card, plays / peak * 100);
        }
    }

    private View YearView(int year) => new("Stats", async kit =>
    {
        if (!Unlocked(kit)) return;
        var data = await kit.Api.Get($"api/stats/year?year={year}&tz={TimeZoneMinutes()}", kit.Ct);
        var totals = data.Obj("totals");
        kit.Title(Lang.T("Dein ") + year, "", Lang.T("JAHRESRÜCKBLICK"));
        var years = data.Items("years").Select(y => int.TryParse(y.ToString(), out var n) ? n : 0).Where(n => n > 0).ToArray();
        if (years.Length > 1)
            kit.Actions(years.Select(y => (UIElement)kit.Button(y.ToString(), () => { Open(YearView(y)); return Task.CompletedTask; }, primary: y == year)).ToArray());
        kit.Stats((totals.Int("plays").ToString("N0"), Lang.T("Wiedergaben")), (JsonRead.Span(totals.Num("seconds")), Lang.T("Hörzeit")),
            (totals.Int("songs").ToString("N0"), "Songs"), (totals.Int("artists").ToString("N0"), Lang.T("Künstler")), (totals.Int("albums").ToString("N0"), Lang.T("Alben")));
        var streak = data.Obj("streak");
        var day = data.Obj("busiest_day");
        var first = data.Obj("first_song");
        var card = kit.Card();
        if (streak.Int("days") > 0) kit.Fact(card, Lang.T("Längste Serie"), Lang.F("{0} {0?Tag:Tage} am Stück", streak.Int("days")));
        if (day.ValueKind == JsonValueKind.Object) kit.Fact(card, Lang.T("Fleißigster Tag"), day.Str("date") + " · " + Lang.F("{0} {0?Wiedergabe:Wiedergaben}", day.Int("plays")));
        if (first.ValueKind == JsonValueKind.Object) kit.Fact(card, Lang.T("Erster Song"), first.Str("title") + " – " + first.Str("artist"));
        kit.Fact(card, Lang.T("Neue Künstler"), data.Obj("new_artists").Int("count").ToString());
        Ranking(kit, Lang.T("Deine Top-Künstler"), data.Items("top_artists"), r => r.Str("name"), _ => "", OpenRankedArtist, menu: RankedArtistMenu);
        SaveTopArtists(kit, data.Items("top_artists"));
        Ranking(kit, Lang.T("Deine Top-Songs"), data.Items("top_songs"), r => r.Str("title", r.Str("name")), r => r.Str("artist"), PlayRanked(r => r.Str("title", r.Str("name"))), menu: RankedSongMenu(r => r.Str("title", r.Str("name"))));
        SaveTopSongs(kit, data.Items("top_songs"), r => r.Str("title", r.Str("name")));
        Ranking(kit, Lang.T("Deine Top-Alben"), data.Items("top_albums"), r => r.Str("name", r.Str("album")), r => r.Str("artist"), OpenRankedAlbum(r => r.Str("name", r.Str("album"))), menu: RankedAlbumMenu(r => r.Str("name", r.Str("album"))));
        GenreRanking(kit, Lang.T("Deine Genres"), data.Items("genres"));
    });
}
