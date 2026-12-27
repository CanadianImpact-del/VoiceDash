using System.Security.Cryptography;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// A short secret encrypted with Windows DPAPI: only this Windows user on this PC can read it.
/// It is never written to settings.json, and its faults say nothing about it.
/// </summary>
public sealed class SecretFile(Func<string> path, string purpose, string what)
{
    private readonly byte[] _entropy = Encoding.UTF8.GetBytes(purpose);

    public string? Load()
    {
        try
        {
            if (!File.Exists(path())) return null;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path()), _entropy, DataProtectionScope.CurrentUser);
            var secret = Encoding.UTF8.GetString(bytes).Trim();
            return secret.Length == 0 ? null : secret;
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Reading " + what, ex);
            return null;
        }
    }

    public void Save(string secret)
    {
        Directory.CreateDirectory(AppPaths.Folder);
        File.WriteAllBytes(path(), ProtectedData.Protect(Encoding.UTF8.GetBytes(secret.Trim()), _entropy, DataProtectionScope.CurrentUser));
    }

    public void Delete()
    {
        if (File.Exists(path())) File.Delete(path());
    }
}

public static class KeyStore
{
    /// <summary>The Claude API key.</summary>
    private static readonly SecretFile Claude = new(() => AppPaths.ClaudeKey, "VoiceDash.ClaudeKey.v1", "the Claude key");
    public static string? Load() => Claude.Load();
    public static void Save(string key) => Claude.Save(key);
    public static void Delete() => Claude.Delete();

    /// <summary>The private link to the user's calendar. Whoever has it can read the calendar.</summary>
    public static SecretFile Calendar { get; } = new(() => AppPaths.CalendarLink, "VoiceDash.CalendarLink.v1", "the calendar link");
}

/// <summary>
/// The key of VoiceDash's database, encrypted the same way. Unlike above, one that can't be read is an error: taking it for
/// "no key" would make a new one, and lose the database for good.
/// </summary>
public sealed class DatabaseKey(string path) : IDatabaseKey
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VoiceDash.Database.v1");

    public byte[]? Load() => File.Exists(path) ? ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser) : null;

    public void Save(byte[] key)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var file = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write))
        {
            file.Write(ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser));
            file.Flush(flushToDisk: true);
        }
        File.Move(path + ".tmp", path); // never over another key
    }

    public void SetAside(string suffix) { if (File.Exists(path)) File.Move(path, path + suffix); }
}
