using System.Diagnostics;

namespace JellycloudMusic.Core;

// Sicherheitsnetz gegen Abstürze beim Start. Jeder Start hinterlässt eine Marke, die erst verschwindet, wenn die
// App eine Weile gelaufen ist oder ordentlich geschlossen wurde. Liegt sie beim nächsten Start noch da, ist der
// vorige abgestürzt. Dann kommt der gespeicherte Stand beiseite, damit er nicht jedes Mal wieder denselben
// Absturz auslöst.
public sealed class StartGuard
{
    // Alles, was die App aus den Daten des Servers ableitet und beim Start wieder liest. Anmeldung,
    // Einstellungen und heruntergeladene Titel bleiben.
    private static readonly string[] Derived =
        ["library.json", "mixes.json", "wishes.json", "played.json", "history.json", "loudness.json", "saved-links.json"];
    private const string Aside = "beiseite";

    private readonly string marker;
    private StartGuard(string marker, int failures) => (this.marker, Failures) = (marker, failures);

    // So viele Starts sind unmittelbar davor abgestürzt.
    public int Failures { get; }

    // running sagt, ob der Prozess mit dieser Nummer noch läuft: Ein zweites Fenster ist kein Absturz.
    public static StartGuard Begin(string folder, Func<int, bool>? running = null)
    {
        var marker = Path.Combine(folder, "start.marke");
        var failures = 0;
        try
        {
            if (File.Exists(marker) && File.ReadAllText(marker).Split(' ') is [var count, var process]
                && int.TryParse(count, out var before) && int.TryParse(process, out var id) && !(running ?? Running)(id))
                failures = Math.Clamp(before, 0, 99);
            Directory.CreateDirectory(folder);
            File.WriteAllText(marker, $"{failures + 1} {Environment.ProcessId}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new(marker, failures);
    }

    // Der Start hat geklappt.
    public void Stable()
    {
        try { File.Delete(marker); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Verschiebt den abgeleiteten Stand und legt von den Einstellungen eine Kopie dazu. Nichts geht verloren;
    // aufgehoben wird nur der letzte Fall.
    public static int SetAside(string folder)
    {
        var target = Path.Combine(folder, Aside);
        var moved = 0;
        foreach (var name in Derived.Append("settings.json"))
        {
            try
            {
                var file = Path.Combine(folder, name);
                if (!File.Exists(file)) continue;
                Directory.CreateDirectory(target);
                if (name == "settings.json") File.Copy(file, Path.Combine(target, name), true);
                else { File.Move(file, Path.Combine(target, name), true); moved++; }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return moved;
    }

    // Beim Abmelden bleibt auch davon nichts liegen.
    public static void Forget(string folder)
    {
        try
        {
            var target = Path.Combine(folder, Aside);
            if (Directory.Exists(target)) Directory.Delete(target, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool Running(int id)
    {
        if (id == Environment.ProcessId) return false;
        try
        {
            using var other = Process.GetProcessById(id);
            using var own = Process.GetCurrentProcess();
            return !other.HasExited && other.ProcessName == own.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }
}
