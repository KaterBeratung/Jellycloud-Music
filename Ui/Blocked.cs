using System.Net;
using System.Text.Json;
using JellycloudMusic.Core;

namespace JellycloudMusic;

// „Nicht mehr vorschlagen“: gesperrte Künstler fehlen in allem, was die App aus dem Netz vorschlägt. Die eigene
// Mediathek bleibt, wie sie ist. Die Liste führt der Server.
public sealed partial class MainWindow
{
    private BlockedArtist[] blockedArtists = [];
    private readonly HashSet<string> blockedKeys = new();
    private bool blockSupported;

    private bool CanBlock => blockSupported && server is { IsSubsonic: false, LibraryOnly: false };

    private bool Blocked(string artist) => blockedKeys.Count > 0 && blockedKeys.Contains(Downtify.ArtistKey(artist));
    private bool Blocked(CatalogEntry entry) => blockedKeys.Count > 0 && (Blocked(entry.By) || Names(entry).Any(Blocked));
    private CatalogEntry[] Allowed(IEnumerable<CatalogEntry> rows) => rows.Where(r => !Blocked(r)).ToArray();
    // Top-Listen sind Vorschläge aus dem Netz. Andere Links zeigen alles, was darin steht.
    private CatalogEntry[] Listed(string url, IEnumerable<CatalogEntry> rows) => ChartLists.IsChart(url) ? Allowed(rows) : rows.ToArray();
    // Die Kacheln unter den Charts und Empfehlungen.
    private IEnumerable<JsonElement> Unblocked(IEnumerable<JsonElement> releases) => releases.Where(r => !Blocked(new CatalogEntry(r)));

    private async Task LoadBlocked(Downtify api, CancellationToken ct)
    {
        var list = Array.Empty<BlockedArtist>();
        var supported = false;
        if (!api.IsSubsonic && !api.LibraryOnly)
            try { (list, supported) = (await api.Blocked(ct), true); }
            // Ältere Server kennen die Liste noch nicht.
            catch (ApiException ex) when (ex.Status == HttpStatusCode.NotFound) { }
        if (server != api) return;
        blockSupported = supported;
        SetBlocked(list);
    }

    private void SetBlocked(BlockedArtist[] list)
    {
        blockedArtists = list;
        var keys = list.Select(x => x.Key).ToHashSet();
        if (blockedKeys.SetEquals(keys)) return;
        blockedKeys.Clear();
        blockedKeys.UnionWith(keys);
        similar.Clear();
        radios.Clear();
        mixRows.Clear();
    }

    private void ForgetBlocked()
    {
        blockedArtists = [];
        blockedKeys.Clear();
        blockSupported = false;
    }

    // Der Eintrag im Menü eines Titels oder Künstlers aus dem Netz.
    private (string Label, Func<Task> Run)? BlockEntry(string? artist)
    {
        if (!CanBlock || string.IsNullOrWhiteSpace(artist)) return null;
        return Blocked(artist) ? (Lang.F("„{0}“ wieder vorschlagen", artist), () => UnblockArtist(artist))
            : (Lang.F("„{0}“ nicht mehr vorschlagen", artist), () => BlockArtist(artist));
    }

    private async Task BlockArtist(string name)
    {
        if (server is not { } api || !CanBlock) return;
        await api.Block(name, lifetime.Token);
        if (api != server) return;
        var key = Downtify.ArtistKey(name);
        SetBlocked([new(name, key), .. blockedArtists.Where(b => b.Key != key)]);
        DropSuggestions();
        Message(Notice, name + Lang.T(" wird nicht mehr vorgeschlagen"));
    }

    private async Task UnblockArtist(string name)
    {
        if (server is not { } api || !CanBlock) return;
        var key = Downtify.ArtistKey(name);
        // Der Server vergleicht genauso; gelöscht wird unter dem Namen, den er selbst führt.
        await api.Unblock(blockedArtists.FirstOrDefault(b => b.Key == key)?.Name ?? name, lifetime.Token);
        if (api != server) return;
        SetBlocked(blockedArtists.Where(b => b.Key != key).ToArray());
        Redraw();
        Message(Notice, name + Lang.T(" wird wieder vorgeschlagen"));
    }

    // Was von selbst in der Warteschlange dazukam und noch nicht lief, geht mit.
    private void DropSuggestions()
    {
        for (var i = queue.Items.Count - 1; i > queue.Index; i--)
            if (queue.Items[i] is { Stream: { } entry } next && (next.Auto || next.Suggested) && Blocked(entry)) queue.Remove(i);
        Redraw();
        KeepAutoplay();
        UpdatePlayer();
    }

    private void Redraw()
    {
        if (page == "View") _ = BuildView(true);
        else if (page == "Player") DisplayPlayer();
        else RefreshView();
    }

    private View BlockedView() => new("Settings", async kit =>
    {
        kit.Title(Lang.T("Nicht mehr vorgeschlagen"), Lang.T("Diese Künstler fehlen in Vorschlägen aus dem Netz. In deiner Mediathek bleibt alles."));
        var list = await kit.Api.Blocked(kit.Ct);
        SetBlocked(list);
        if (list.Length == 0) { kit.Note(Lang.T("Noch niemand. Den Eintrag findest du im Menü von Titeln und Künstlern aus dem Netz.")); return; }
        var card = kit.Card();
        foreach (var artist in list)
            kit.Row(card, artist.Name, "", null, null, kit.Button(Lang.T("Wieder vorschlagen"), () => UnblockArtist(artist.Name)));
    });
}
