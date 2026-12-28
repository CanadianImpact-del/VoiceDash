namespace VoiceDash.Core;

/// <summary>The HKCU\...\CurrentVersion\Run key, behind an interface so tests don't touch the real registry.</summary>
public interface IRunKey
{
    string? GetValue(string name);
    void SetValue(string name, string value);
    void DeleteValue(string name);
}

public enum AutoStartState { Off, On, NeedsRepair }

/// <summary>Turns "start with Windows" on and off, and notices when the app moved since it was turned on.</summary>
public sealed class AutoStartManager
{
    public const string ValueName = "VoiceDash";
    private readonly IRunKey _key;

    public AutoStartManager(IRunKey key, string exePath)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (string.IsNullOrWhiteSpace(exePath)) throw new ArgumentException("The app's path is required.", nameof(exePath));
        _key = key;
        Command = $"\"{exePath.Trim().Trim('"')}\" --minimized";
    }

    /// <summary>The command line stored in the Run key: quoted, so paths with spaces work.</summary>
    public string Command { get; }

    public AutoStartState State
    {
        get
        {
            var value = _key.GetValue(ValueName);
            if (string.IsNullOrWhiteSpace(value)) return AutoStartState.Off;
            return string.Equals(value.Trim(), Command, StringComparison.OrdinalIgnoreCase)
                ? AutoStartState.On
                : AutoStartState.NeedsRepair;
        }
    }

    public void Enable() => _key.SetValue(ValueName, Command);

    public void Disable()
    {
        if (_key.GetValue(ValueName) is not null) _key.DeleteValue(ValueName);
    }

    /// <summary>Turns it off only when it starts this copy, for uninstalling: another copy keeps its own.</summary>
    public void DisableIfThisCopy()
    {
        if (State == AutoStartState.On) Disable();
    }

    /// <summary>Rewrites a stale entry (app moved or updated). Does nothing when auto-start is off.</summary>
    public bool RepairIfNeeded()
    {
        if (State != AutoStartState.NeedsRepair) return false;
        Enable();
        return true;
    }
}
