using System.Security.Cryptography;
using System.Text;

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
