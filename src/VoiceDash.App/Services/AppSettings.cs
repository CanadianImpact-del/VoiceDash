using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace VoiceDash.App.Services;

public sealed class AppSettings
{
    public string WakeWord { get; set; } = "dwayne";
    public bool WakeWordEnabled { get; set; } = true;
    /// <summary>Listen for a follow-up without the wake word after an answer. Null: on in the Developer profile, off in Restricted.</summary>
    public bool? FollowUp { get; set; }
    public int FollowUpSeconds { get; set; } = Core.FollowUp.DefaultSeconds;
    public bool SpeakReplies { get; set; } = true;
    public string? Voice { get; set; }
    /// <summary>Panels on the dashboard the user hid: brief, timers, skills, memory.</summary>
    public List<string> HiddenPanels { get; set; } = [];
    /// <summary>The morning brief: off until the user turns it on. As in a skill: "daily 07:00", "weekdays 07:30", "mon wed 08:00".</summary>
    public bool BriefOn { get; set; }
    /// <summary>CBC's top headlines in the brief.</summary>
    public bool BriefNews { get; set; } = true;
    public string BriefSchedule { get; set; } = "daily 07:00";
    /// <summary>Keep the questions asked out loud, and their answers. Off until the user turns it on.</summary>
    public bool SaveConversations { get; set; }
    public int ConversationDays { get; set; } = Core.Conversations.DefaultDays;
    /// <summary>Where memory is kept. Null for the folder in VoiceDash's own.</summary>
    public string? MemoryFolder { get; set; }
    /// <summary>Only the local model may read memory; none of it goes to Claude.</summary>
    public bool KeepMemoryHere { get; set; }
    /// <summary>Folders with Git repositories that skills may look in.</summary>
    public List<string> ProjectFolders { get; set; } = [];
    /// <summary>Skills that are turned off, by name.</summary>
    public List<string> SkillsOff { get; set; } = [];
    /// <summary>The user's own skills that were approved: the name, and the SHA-256 of the file that was shown.</summary>
    public Dictionary<string, string> ApprovedSkills { get; set; } = [];
    /// <summary>"Siobhan = Shi vawn": how to say names the voice gets wrong.</summary>
    public List<string> Pronunciations { get; set; } = [];
    public int Rate { get; set; }            // -10 (slow) to 10 (fast)
    public int Volume { get; set; } = 100;   // 0 to 100
    public bool ClaudeEnabled { get; set; } = true;
    /// <summary>"code": Claude Code on this PC, with the user's Claude plan. "api": an API key from the Claude Console.</summary>
    public string ClaudeVia { get; set; } = "code";
    public bool StartMinimized { get; set; } = true;
    /// <summary>Open covering the whole screen, taskbar included. F11 or Esc switches back.</summary>
    public bool FullScreen { get; set; } = true;
    /// <summary>Show what a search finds on the dashboard, instead of opening the browser. The words go to You.com then, or to Openverse for pictures.</summary>
    public bool ResultsHere { get; set; } = true;
    /// <summary>Where "what's the weather" means. Empty until the user sets it.</summary>
    public string HomeCity { get; set; } = "";

    /// <summary>Ask for Windows Hello as well after a click on Approve.</summary>
    public bool ApproveWithHello { get; set; }

    /// <summary>Try a small model on this PC before Claude, for phrases that aren't a known command.</summary>
    public bool LocalModelEnabled { get; set; }
    public string LlamaServerPath { get; set; } = "";
    public string LocalModelPath { get; set; } = "";
    /// <summary>The model is unloaded after this long without a question, to give the graphics memory back.</summary>
    public int LocalModelIdleMinutes { get; set; } = 5;
    /// <summary>Let the local model look facts up in a copy of Wikipedia on this PC.</summary>
    public bool LookUpEnabled { get; set; }
    public string KiwixServePath { get; set; } = "";
    public string WikipediaPath { get; set; } = "";

    /// <summary>The version of the privacy notice the user accepted. The microphone stays off until it's the current one.</summary>
    public int NoticeAccepted { get; set; }
    /// <summary>Write the words heard to voice.log, to find out why something was misunderstood.</summary>
    public bool LogHeardWords { get; set; }
    /// <summary>The logs from before VoiceDash stopped writing words down have been cleaned.</summary>
    public bool OldLogsCleaned { get; set; }
    public int HistoryDays { get; set; } = Core.UserChoices.DefaultHistoryDays;
    /// <summary>Sites whose pages never go to Claude.</summary>
    public List<string> BlockedSites { get; set; } = [];
    /// <summary>Let page questions read pages on this PC and the local network.</summary>
    public bool ReadPrivatePages { get; set; }

    /// <summary>"developer": everything VoiceDash can do. "restricted": approved apps and sites only, no typing, building, updating or Claude Code.</summary>
    public string Profile { get; set; } = "developer";
    /// <summary>For the restricted profile: apps by path, and sites.</summary>
    public List<string> ApprovedApps { get; set; } = [];
    public List<string> ApprovedSites { get; set; } = [];

    /// <summary>The choices an organization's policy can overrule. Use <see cref="Policies.Current"/> for what counts.</summary>
    [JsonIgnore]
    public Core.UserChoices Choices => new()
    {
        Profile = Profile == "developer" ? Core.PolicyProfile.Developer : Core.PolicyProfile.Restricted,
        ClaudeEnabled = ClaudeEnabled,
        ClaudeByApiKey = ClaudeVia == "api",
        WakeWord = WakeWordEnabled,
        LocalModel = LocalModelEnabled,
        PrivatePages = ReadPrivatePages,
        LogHeardWords = LogHeardWords,
        ApproveWithHello = ApproveWithHello,
        HistoryDays = HistoryDays,
        SaveConversations = SaveConversations,
        BlockedSites = BlockedSites,
        ApprovedApps = ApprovedApps,
        ApprovedSites = ApprovedSites,
    };

    /// <summary>Settings of a newer version, kept so that going back to this one and forward again loses nothing.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>What the owner should hear about how the settings were loaded.</summary>
    [JsonIgnore]
    public string? LoadNotice { get; private set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private const int BackupsKept = 5;
    private static readonly Lock Writing = new();

    /// <summary>
    /// Loads the settings. A version from before a setting existed leaves it out when it saves, so what's missing comes back from
    /// what was last known. A file that can't be read is put aside, and the last good one is used.
    /// </summary>
    public static AppSettings Load()
    {
        var known = Read(AppPaths.SettingsKnown);
        if (!File.Exists(AppPaths.Settings) && known is null) return new AppSettings();
        AppSettings? settings = null;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(AppPaths.Settings)) is JsonObject now)
            {
                var missing = known?.Where(k => !now.ContainsKey(k.Key)).ToList() ?? [];
                foreach (var (name, value) in missing) now[name] = value?.DeepClone();
                settings = now.Deserialize<AppSettings>(Json);
                var changed = missing.Where(m => !JsonNode.DeepEquals(m.Value, Defaults[m.Key])).Select(m => m.Key).ToList();
                if (settings is not null && changed.Count > 0)
                    settings.LoadNotice = $"An older copy of VoiceDash saved the settings and left out {changed.Count} of them. I put them back: {string.Join(", ", changed.Take(6).Select(Words))}{(changed.Count > 6 ? " and more" : "")}. Please don't open the older copy.";
            }
        }
        catch (Exception ex) { AppPaths.LogError("Loading settings", ex); }

        if (settings is null)
        {
            settings = TryDeserialize(known);
            bool restored = settings is not null;
            settings ??= new AppSettings();
            settings.LoadNotice = restored
                ? "The settings couldn't be read, so I'm using the last ones that worked."
                : "The settings couldn't be read, so VoiceDash started with its defaults. Please check Settings.";
            try { if (File.Exists(AppPaths.Settings)) File.Copy(AppPaths.Settings, AppPaths.Settings + ".damaged", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Keeping the damaged settings", ex); }
        }
        settings.BackUp();
        return settings;
    }

    public void Save()
    {
        lock (Writing)
        {
            var text = JsonSerializer.Serialize(this, Json);
            Write(AppPaths.Settings, text);
            Write(AppPaths.SettingsKnown, text);
        }
    }

    /// <summary>Remembers the settings as they are at the start, and keeps the last few that differ. Never stands in the way of starting.</summary>
    private void BackUp()
    {
        try
        {
            lock (Writing)
            {
                var text = JsonSerializer.Serialize(this, Json);
                Write(AppPaths.SettingsKnown, text);
                var kept = Directory.GetFiles(AppPaths.SettingsBackups, "settings-*.json").Order(StringComparer.Ordinal).ToList();
                if (kept.Count > 0 && File.ReadAllText(kept[^1]) == text) return;
                Write(Path.Combine(AppPaths.SettingsBackups, $"settings-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json"), text);
                foreach (var old in kept.SkipLast(BackupsKept - 1)) File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Backing up settings", ex); }
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private static JsonObject? Read(string path)
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { AppPaths.LogError("Reading the known settings", ex); return null; }
    }

    private static AppSettings? TryDeserialize(JsonObject? from)
    {
        try { return from?.Deserialize<AppSettings>(Json); }
        catch (JsonException) { return null; }
    }

    private static readonly JsonObject Defaults = JsonSerializer.SerializeToNode(new AppSettings(), Json)!.AsObject();

    /// <summary>"LocalModelPath" as "local model path".</summary>
    private static string Words(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
