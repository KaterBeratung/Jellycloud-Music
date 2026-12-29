using System.Security.Cryptography;
using System.Text.Json;

namespace JellycloudMusic.Core;

internal static class SessionStore
{
    // Im Testbuild lässt sich der Ordner verlegen, damit Prüfläufe die echte Anmeldung nicht anfassen.
    internal static readonly string Folder =
#if DEBUG
        Environment.GetEnvironmentVariable("JELLYCLOUD_DATA") is { Length: > 0 } test ? test :
#endif
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Offline.AppFolder);
    private static readonly string FileName = Path.Combine(Folder, "session.dat");

    public static Session? Read()
    {
        if (!File.Exists(FileName)) return null;
        return JsonSerializer.Deserialize<Session>(ProtectedData.Unprotect(
            File.ReadAllBytes(FileName), null, DataProtectionScope.CurrentUser));
    }

    public static void Save(Session session)
    {
        Directory.CreateDirectory(Folder);
        var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(session),
            null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(FileName + ".tmp", bytes);
        File.Move(FileName + ".tmp", FileName, true);
    }

    public static void Clear()
    {
        if (Directory.Exists(Folder)) File.Delete(FileName);
    }
}
