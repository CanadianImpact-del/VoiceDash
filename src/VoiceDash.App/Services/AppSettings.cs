using System.Text.Json;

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
    public int HistoryDays { get; set; } = Core.History.DefaultDays;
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
    [System.Text.Json.Serialization.JsonIgnore]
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

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.Settings)) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Loading settings", ex);
        }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.Folder);
        var temp = AppPaths.Settings + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, AppPaths.Settings, overwrite: true);
    }
}
