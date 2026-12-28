namespace VoiceDash.App.Services;

/// <summary>Whether Windows encrypts the disk VoiceDash's data is on, as far as Windows tells without administrator rights. Only ever read.</summary>
public static class DiskEncryption
{
    public static string Describe()
    {
        const string advice = " Your notes and settings are ordinary files, so turning on BitLocker or device encryption in Windows is a good idea.";
        return State() switch
        {
            1 or 3 => "This disk is encrypted by Windows.",
            2 or 4 or 5 => "This disk isn't protected by Windows encryption right now." + advice,
            _ => "Windows doesn't say whether this disk is encrypted." + advice,
        };
    }

    /// <summary>What Windows Explorer knows: 1 on, 2 off, 3 encrypting, 4 decrypting, 5 suspended. Null when it can't be read.</summary>
    private static int? State()
    {
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } type || Path.GetPathRoot(AppPaths.Folder) is not { } root) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            return (int?)shell.NameSpace(root)?.Self.ExtendedProperty("System.Volume.BitLockerProtection");
        }
        catch (Exception) { return null; } // only for a line of text
    }
}
