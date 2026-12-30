using System.Security.Cryptography;
using System.Text;

namespace JellycloudMusic.Core;

// Je Datenordner läuft nur eine App. Ein zweiter Start bittet die erste nach vorn und endet.
// Der Name hängt am Ordner: Testprofile und Testversion berühren die installierte App nicht.
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex claim;
    private readonly EventWaitHandle call;
    private RegisteredWaitHandle? listening;

    // Wahr, wenn bisher keine App diesen Ordner hält.
    public bool First { get; }

    private SingleInstance(string name)
    {
        // Es zählt nur, ob es den Namen schon gibt. Endet die App, auch durch Absturz, räumt Windows ihn weg.
        claim = new Mutex(false, name, out var created);
        call = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-ruf");
        First = created;
    }

    public static SingleInstance Claim(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant();
        return new SingleInstance("JellycloudMusic-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)), 0, 12));
    }

    // Ein Ruf, der vor dem Zuhören kam, geht nicht verloren: Er bleibt stehen, bis ihn jemand annimmt.
    public void Listen(Action called) =>
        listening = ThreadPool.RegisterWaitForSingleObject(call, (_, _) => called(), null, Timeout.Infinite, false);

    public void Call() => call.Set();

    public void Dispose()
    {
        listening?.Unregister(null);
        call.Dispose();
        claim.Dispose();
    }
}
