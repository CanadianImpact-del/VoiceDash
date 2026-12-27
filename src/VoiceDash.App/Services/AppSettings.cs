using System.Text.Json;

namespace VoiceDash.App.Services;

public sealed class AppSettings
{
    public string WakeWord { get; set; } = "dwayne";
    public bool WakeWordEnabled { get; set; } = true;
    public bool SpeakReplies { get; set; } = true;
    public string? Voice { get; set; }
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
    /// <summary>Also write the words said to routing.log. Only here in the file, not in the Settings window.</summary>
    public bool RoutingLogWords { get; set; }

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
