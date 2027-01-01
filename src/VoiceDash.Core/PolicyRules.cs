namespace VoiceDash.Core;

/// <summary>Where an organization's policy comes from: the registry, or a test. Any exception means it can't be trusted.</summary>
public interface IPolicySource
{
    /// <summary>A value: a string or an int (DWORD). Null when it isn't set.</summary>
    object? Value(string name);
    /// <summary>The entries of a list. Null when the list isn't set.</summary>
    IReadOnlyList<object?>? List(string name);
}

/// <summary>What the user chose in Settings, as far as a policy can overrule it.</summary>
public sealed record UserChoices
{
    public const int DefaultHistoryDays = 90;

    public PolicyProfile Profile { get; init; } = PolicyProfile.Developer;
    public bool ClaudeEnabled { get; init; } = true;
    public bool ClaudeByApiKey { get; init; }
    public bool WakeWord { get; init; } = true;
    public bool LocalModel { get; init; }
    public bool PrivatePages { get; init; }
    public bool LogHeardWords { get; init; }
    public bool ApproveWithHello { get; init; }
    public bool SaveConversations { get; init; }
    public int HistoryDays { get; init; } = DefaultHistoryDays;
    public IReadOnlyList<string> BlockedSites { get; init; } = [];
    public IReadOnlyList<string> ApprovedApps { get; init; } = [];
    public IReadOnlyList<string> ApprovedSites { get; init; } = [];
}

/// <summary>
/// The rules in force: the user's choices with the organization's policy on top. A policy value that can't be read or
/// makes no sense counts as the stricter choice, never as "not set".
/// </summary>
public sealed class PolicyRules
{
    /// <summary>The names a policy can set, as in the ADMX file.</summary>
    public const string ProfileName = "Profile", AllowClaude = "AllowClaude", AllowWakeWord = "AllowWakeWord", AllowLocalModel = "AllowLocalModel",
        AllowPrivatePages = "AllowPrivatePages", AllowLogHeardWords = "AllowLogHeardWords", RequireWindowsHello = "RequireWindowsHello", HistoryDaysName = "HistoryDays",
        ApprovedAppsList = "ApprovedApps", ApprovedSitesList = "ApprovedSites", ApprovedCommandsList = "ApprovedCommands", BlockedSitesList = "BlockedSites",
        ApprovedSkillsList = "ApprovedSkills", AllowConversations = "AllowConversations";

    public static readonly IReadOnlyList<string> Values =
        [ProfileName, AllowClaude, AllowWakeWord, AllowLocalModel, AllowPrivatePages, AllowLogHeardWords, RequireWindowsHello, HistoryDaysName, AllowConversations];
    public static readonly IReadOnlyList<string> Lists = [ApprovedAppsList, ApprovedSitesList, ApprovedCommandsList, BlockedSitesList, ApprovedSkillsList];

    /// <summary>What the Restricted profile can allow at all. Typing, building, updating and reading pages aren't here.</summary>
    public static readonly IReadOnlySet<PolicyAction> RestrictedCommands = new HashSet<PolicyAction>
    {
        PolicyAction.AskClaude, PolicyAction.Launch, PolicyAction.CloseApp, PolicyAction.OpenWebsite, PolicyAction.BrowserControl,
        PolicyAction.WindowControl, PolicyAction.OpenFolder, PolicyAction.Media, PolicyAction.Timers, PolicyAction.System,
        PolicyAction.RunSkill,
    };

    /// <summary>Where skills get facts from. In the Restricted profile each is off until the organization lists it in ApprovedCommands.</summary>
    public static readonly IReadOnlySet<PolicyAction> Sources = new HashSet<PolicyAction>
        { PolicyAction.ReadGit, PolicyAction.ReadGitHub, PolicyAction.ReadCalendar, PolicyAction.ReadWeather, PolicyAction.ReadNews, PolicyAction.ReadHistory, PolicyAction.ReadMemory };

    /// <summary>What the Restricted profile only has when the organization lists it.</summary>
    private static readonly HashSet<PolicyAction> OnlyWhenListed = [.. Sources, PolicyAction.ChangeMemory, PolicyAction.SearchWeb];

    public PolicyProfile Profile { get; private init; }
    public bool Claude { get; private init; }
    /// <summary>Claude is only reached with an API key, not through Claude Code.</summary>
    public bool ClaudeOnlyByApiKey { get; private init; }
    public bool WakeWord { get; private init; }
    public bool LocalModel { get; private init; }
    public bool PrivatePages { get; private init; }
    public bool LogHeardWords { get; private init; }
    /// <summary>Questions and answers are kept, for finding them again.</summary>
    public bool Conversations { get; private init; }
    public bool MayConversations { get; private init; }
    public bool ApproveWithHello { get; private init; }
    public int HistoryDays { get; private init; }
    public IReadOnlyList<string> BlockedSites { get; private init; } = [];
    /// <summary>False when the organization's list of blocked sites can't be read in full, so any page could be on it.</summary>
    public bool Pages { get; private init; } = true;
    public IReadOnlySet<PolicyAction> Commands { get; private init; } = RestrictedCommands;
    /// <summary>The voices that run in Python.</summary>
    public bool PythonVoice => Profile == PolicyProfile.Developer;

    public IReadOnlyList<string> ApprovedApps { get; private init; } = [];
    public IReadOnlyList<string> ApprovedSites { get; private init; } = [];

    /// <summary>Skills that may run in the Restricted profile besides the built-in ones, by the SHA-256 of their file. Only the organization can set these.</summary>
    public IReadOnlySet<string> ApprovedSkills { get; private init; } = new HashSet<string>();
    public bool IsApprovedSkill(string hash) => ApprovedSkills.Contains(hash);

    // Whether the user's own choice counts, for Settings.
    public bool MayClaude { get; private init; }
    public bool MayWakeWord { get; private init; }
    public bool MayLocalModel { get; private init; }
    public bool MayPrivatePages { get; private init; }
    public bool MayLogHeardWords { get; private init; }
    public bool HelloRequired { get; private init; }

    private IReadOnlySet<string> _managed = new HashSet<string>();

    /// <summary>Did the organization set this? Then the setting is locked.</summary>
    public bool Managed(string name) => _managed.Contains(name);
    public bool AnyManaged => _managed.Count > 0;

    /// <summary>The rules without any policy.</summary>
    public static PolicyRules From(UserChoices user) => From(user, null);

    public static PolicyRules From(UserChoices user, IPolicySource? source)
    {
        var managed = new HashSet<string>(StringComparer.Ordinal);

        // Null: not set. Otherwise what it says, or the stricter choice when that can't be told.
        bool? Flag(string name, bool strict)
        {
            object? value;
            try { value = source?.Value(name); }
            catch (Exception) { managed.Add(name); return strict; }
            if (value is null) return null;
            managed.Add(name);
            return value switch { 0 => false, 1 => true, _ => strict };
        }
        (IReadOnlyList<string> Good, bool AllGood)? Entries(string name, Func<string, string?> clean)
        {
            IReadOnlyList<object?>? list;
            try { list = source?.List(name); }
            catch (Exception) { managed.Add(name); return ([], false); }
            if (list is null) return null;
            managed.Add(name);
            var good = list.Select(e => e is string s ? clean(s) : null).ToList();
            return (good.OfType<string>().ToList(), good.All(g => g is not null));
        }

        PolicyProfile? fixedProfile = null;
        try
        {
            if (source?.Value(ProfileName) is { } value)
                fixedProfile = value is string s && s.Trim().Equals("Developer", StringComparison.OrdinalIgnoreCase) ? PolicyProfile.Developer : PolicyProfile.Restricted;
        }
        catch (Exception) { fixedProfile = PolicyProfile.Restricted; }
        if (fixedProfile is not null) managed.Add(ProfileName);
        var profile = fixedProfile ?? user.Profile;
        bool restricted = profile == PolicyProfile.Restricted;

        // A policy that allows something doesn't turn it on: that stays the user's choice.
        bool mayClaude = Flag(AllowClaude, strict: false) ?? !restricted;
        bool mayWake = Flag(AllowWakeWord, strict: false) != false, mayLocal = Flag(AllowLocalModel, strict: false) != false;
        bool mayPrivate = Flag(AllowPrivatePages, strict: false) != false, mayLog = Flag(AllowLogHeardWords, strict: false) != false;
        // What was said is kept in the Restricted profile only where the organization says it may be.
        bool mayKeep = Flag(AllowConversations, strict: false) ?? !restricted;
        var hello = Flag(RequireWindowsHello, strict: true);

        int days = Math.Clamp(user.HistoryDays, 1, 3650);
        try
        {
            if (source?.Value(HistoryDaysName) is { } value)
            {
                managed.Add(HistoryDaysName);
                days = value is int n and >= 1 and <= 3650 ? n : Math.Min(days, UserChoices.DefaultHistoryDays);
            }
        }
        catch (Exception) { managed.Add(HistoryDaysName); days = Math.Min(days, UserChoices.DefaultHistoryDays); }

        var blocked = Entries(BlockedSitesList, PageRules.CleanSite);
        var commands = Entries(ApprovedCommandsList, s => Enum.TryParse<PolicyAction>(s.Trim(), ignoreCase: true, out var a) && !int.TryParse(s, out _) && (RestrictedCommands.Contains(a) || OnlyWhenListed.Contains(a)) ? a.ToString() : null);
        static string? CleanApp(string s) => s.Trim().Trim('"') is { Length: > 0 } app ? app : null;

        return new PolicyRules
        {
            Profile = profile,
            Claude = user.ClaudeEnabled && mayClaude,
            ClaudeOnlyByApiKey = restricted || user.ClaudeByApiKey,
            WakeWord = user.WakeWord && mayWake,
            LocalModel = user.LocalModel && mayLocal,
            PrivatePages = user.PrivatePages && mayPrivate,
            Conversations = user.SaveConversations && mayKeep,
            MayConversations = mayKeep,
            LogHeardWords = user.LogHeardWords && mayLog,
            ApproveWithHello = user.ApproveWithHello || hello == true,
            HistoryDays = days,
            MayClaude = mayClaude,
            MayWakeWord = mayWake,
            MayLocalModel = mayLocal,
            MayPrivatePages = mayPrivate,
            MayLogHeardWords = mayLog,
            HelloRequired = hello == true,
            BlockedSites = [.. user.BlockedSites, .. blocked?.Good ?? []], // the user may only add to it
            Pages = blocked?.AllGood ?? true,
            Commands = commands is { } c ? c.Good.Select(Enum.Parse<PolicyAction>).ToHashSet() : RestrictedCommands,
            ApprovedApps = Entries(ApprovedAppsList, CleanApp)?.Good ?? user.ApprovedApps,
            ApprovedSites = Entries(ApprovedSitesList, PageRules.CleanSite)?.Good ?? user.ApprovedSites,
            ApprovedSkills = (Entries(ApprovedSkillsList, s => s.Trim().ToLowerInvariant() is { Length: 64 } h && h.All(char.IsAsciiHexDigitLower) ? h : null)?.Good ?? []).ToHashSet(),
            _managed = managed,
        };
    }

    /// <summary>What an app is called in the list of approved apps: its path, with its arguments if it has any.</summary>
    public static string AppKey(AppEntry app)
    {
        var path = Environment.ExpandEnvironmentVariables(app.Path.Trim().Trim('"'));
        return string.IsNullOrWhiteSpace(app.Arguments) ? path : $"{path} {app.Arguments.Trim()}";
    }

    /// <summary>By path, not by name: names and spoken words can be changed on the dashboard.</summary>
    public bool IsApprovedApp(string key) =>
        ApprovedApps.Any(a => Environment.ExpandEnvironmentVariables(a).Equals(key, StringComparison.OrdinalIgnoreCase));

    public bool IsApprovedSite(Uri address) =>
        // DuckDuckGo's "\" goes on to whatever site comes first.
        !(address.IdnHost.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase) && Uri.UnescapeDataString(address.Query).StartsWith("?q=\\", StringComparison.Ordinal))
        && PageRules.IsBlocked(address, ApprovedSites); // the same match: the site or a part of it
}
