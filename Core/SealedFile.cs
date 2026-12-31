using System.Security.Cryptography;
using System.Text.Json;

namespace JellycloudMusic.Core;

// Die Datendateien der App: mit dem Windows-Datenschutz (DPAPI) an das Benutzerkonto gebunden verschlüsselt.
// Das hält andere Konten und kopierte Dateien fern, nicht aber Programme, die unter demselben Konto laufen.
public static class SealedFile
{
    // Steht vorn; was so nicht beginnt, stammt von einer früheren Version und ist Klartext.
    private static ReadOnlySpan<byte> Mark => "JCM1"u8;
    private static readonly byte[] Entropy = "JellycloudMusic.Daten.v1"u8.ToArray();

    public static bool IsSealed(ReadOnlySpan<byte> bytes) => bytes.StartsWith(Mark);

    public static byte[] Seal(byte[] plain) =>
        [.. Mark, .. ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser)];

    // Nicht entschlüsselbar, etwa aus einem anderen Konto oder beschädigt, gilt wie jede kaputte Datei.
    public static byte[] Open(byte[] bytes)
    {
        if (!IsSealed(bytes)) return bytes;
        try { return ProtectedData.Unprotect(bytes[Mark.Length..], Entropy, DataProtectionScope.CurrentUser); }
        catch (CryptographicException ex) { throw new JsonException(Lang.T("Die Datei lässt sich nicht entschlüsseln."), ex); }
    }

    public static byte[] Read(string file) => Open(File.ReadAllBytes(file));

    public static void Write(string file, byte[] plain)
    {
        File.WriteAllBytes(file + ".tmp", Seal(plain));
        File.Move(file + ".tmp", file, true);
    }

    // Einmal beim Start: Klartext früherer Versionen auf einmal verschlüsseln, auch was selten geschrieben wird,
    // und liegen gebliebene Zwischendateien mit Klartext entfernen. Was sich gerade nicht anfassen lässt,
    // bleibt, wie es ist, und kommt beim nächsten Start dran.
    public static void Upgrade(IEnumerable<string> files, string offline)
    {
        foreach (var file in files)
        {
            Each(() => Rewrite(file));
            Each(() => Discard(file + ".tmp"));
        }
        if (!Directory.Exists(offline)) return;
        Each(() =>
        {
            foreach (var file in Directory.GetFiles(offline, "*.json", SearchOption.AllDirectories)) Each(() => Rewrite(file));
            foreach (var file in Directory.GetFiles(offline, "*.part", SearchOption.AllDirectories)) Each(() => Discard(file));
        });
    }

    private static void Rewrite(string file)
    {
        if (!File.Exists(file)) return;
        var bytes = File.ReadAllBytes(file);
        if (!IsSealed(bytes)) Write(file, bytes);
    }

    // Nur Klartext geht: Ein angefangener Download ist Musik und gehört vielleicht gerade einem zweiten Fenster.
    private static void Discard(string file)
    {
        if (!File.Exists(file)) return;
        bool plain;
        using (var stream = File.OpenRead(file)) plain = stream.ReadByte() is '{' or '[';
        if (plain) File.Delete(file);
    }

    private static void Each(Action step)
    {
        try { step(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { }
    }
}
