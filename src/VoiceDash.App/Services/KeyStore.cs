using System.Security.Cryptography;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Keeps the Claude API key encrypted with Windows DPAPI: only this Windows user on this PC can read it.
/// It is never written to settings.json.
/// </summary>
public static class KeyStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VoiceDash.ClaudeKey.v1");

    public static string? Load()
    {
        try
        {
            if (!File.Exists(AppPaths.ClaudeKey)) return null;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(AppPaths.ClaudeKey), Entropy, DataProtectionScope.CurrentUser);
            var key = Encoding.UTF8.GetString(bytes).Trim();
            return key.Length == 0 ? null : key;
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Reading the Claude key", ex);
            return null;
        }
    }

    public static void Save(string key)
    {
        Directory.CreateDirectory(AppPaths.Folder);
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(AppPaths.ClaudeKey, bytes);
    }

    public static void Delete()
    {
        if (File.Exists(AppPaths.ClaudeKey)) File.Delete(AppPaths.ClaudeKey);
    }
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
