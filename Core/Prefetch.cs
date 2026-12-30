using System.Net;

namespace JellycloudMusic.Core;

// Holt Titel aus dem Netz beim Server vorab, damit sie beim Anklicken sofort starten. Immer nur ein Abruf
// zugleich: Der Server hat zwei Plätze, einer bleibt für das Angeklickte. Alles auf dem Faden der Oberfläche.
public sealed class Prefetch(Func<CatalogEntry, CancellationToken, Task> fetch, Func<CatalogEntry, bool> skip, Func<DateTime>? now = null)
{
    // Sagt der Server zweimal nacheinander, dass er gerade nicht liefern kann (503), ruht das Vorausholen.
    // Vielleicht bremst YouTube ihn, und jeder weitere Abruf machte es schlimmer.
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(15);
    private readonly Func<DateTime> now = now ?? (() => DateTime.UtcNow);
    private DateTime pausedUntil;
    private int refused;
    // So viele Wünsche warten höchstens, und so viele kommen je Anlass dazu: aus einer geöffneten Liste, einer
    // Suche, der laufenden Wiedergabe und von der Startseite.
    public const int Open = 8, PerList = 3, PerSearch = 3, Upcoming = 2, PerStartPage = 8;
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private readonly List<CatalogEntry> waiting = [];
    private readonly HashSet<string> tried = new(StringComparer.Ordinal);
    private CancellationTokenSource session = new();
    private int holds;
    private bool busy;

    // Die neuesten Wünsche kommen zuerst dran, untereinander in ihrer Reihenfolge.
    public void Want(IEnumerable<CatalogEntry> entries)
    {
        if (now() < pausedUntil) return;
        var at = 0;
        foreach (var entry in entries)
        {
            var key = WishBook.KeyOf(entry);
            if (tried.Contains(key) || skip(entry)) continue;
            var before = waiting.FindIndex(e => WishBook.KeyOf(e) == key);
            if (before >= 0)
            {
                if (before < at) continue;
                waiting.RemoveAt(before);
            }
            waiting.Insert(at++, entry);
        }
        if (waiting.Count > Open) waiting.RemoveRange(Open, waiting.Count - Open);
        Next();
    }

    // Solange der Player selbst auf einen Stream wartet, beginnt nichts Neues.
    public IDisposable Hold()
    {
        holds++;
        return new Release(this);
    }

    // Was der Player selbst geholt hat, braucht niemand mehr vorauszuholen.
    public void Tried(CatalogEntry entry) => tried.Add(WishBook.KeyOf(entry));

    // Bei Abmeldung und Serverwechsel.
    public void Reset()
    {
        var old = session;
        session = new();
        waiting.Clear();
        tried.Clear();
        pausedUntil = default;
        refused = 0;
        // Zuletzt: Mit dem Abbruch kann die Schleife sofort weiterlaufen.
        old.Cancel();
    }

    private async void Next()
    {
        if (busy) return;
        busy = true;
        try
        {
            while (holds == 0 && waiting.Count > 0)
            {
                var entry = waiting[0];
                waiting.RemoveAt(0);
                if (skip(entry) || !tried.Add(WishBook.KeyOf(entry))) continue;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
                limit.CancelAfter(Limit);
                // Nur eine Vorsorge: Scheitert sie, lädt der Player den Titel eben selbst.
                var owner = session;
                var unavailable = false;
                try { await fetch(entry, limit.Token); }
                catch (Exception ex)
                {
                    unavailable = ex is HttpRequestException { StatusCode: HttpStatusCode.ServiceUnavailable }
                        or ApiException { Status: HttpStatusCode.ServiceUnavailable };
                }
                // Nach Abmeldung oder Serverwechsel zählt die Antwort nicht mehr.
                if (owner != session) continue;
                refused = unavailable ? refused + 1 : 0;
                if (refused < 2) continue;
                refused = 0;
                pausedUntil = now() + Pause;
                waiting.Clear();
            }
        }
        finally { busy = false; }
    }

    private sealed class Release(Prefetch owner) : IDisposable
    {
        private bool done;
        public void Dispose()
        {
            if (done) return;
            done = true;
            owner.holds--;
            owner.Next();
        }
    }
}
