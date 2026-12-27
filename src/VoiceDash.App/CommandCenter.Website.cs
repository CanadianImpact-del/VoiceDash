using System.IO;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>"Make a website about ...": Claude writes one page, VoiceDash saves it in a new folder and opens it.</summary>
public sealed partial class CommandCenter
{
    /// <summary>On the D drive, or in the user's own folder when there is none. It's theirs to keep: "delete my data" leaves it alone.</summary>
    // Not in Documents: ransomware protection in Windows keeps VoiceDash and Claude Code out of there, and OneDrive often syncs it.
    public static string WebsitesFolder => AppPaths.Override is { } data
        ? Path.Combine(data, "websites")
        : OwnersFolder("VoiceDash websites");

    private static string OwnersFolder(string name) => Path.Combine(HasDataDrive ? DataDrive : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name);

    private const string DataDrive = @"D:\";

    /// <summary>A built-in drive with room, so not a DVD, a USB stick or a small recovery partition.</summary>
    private static bool HasDataDrive
    {
        get
        {
            try { return new DriveInfo(DataDrive) is { DriveType: DriveType.Fixed, IsReady: true, AvailableFreeSpace: > 1L << 30 }; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>Where that is, in words.</summary>
    private static string PlaceOf(string name, string test) => AppPaths.Override is not null ? $"in the {test} folder"
        : $"{(HasDataDrive ? "on your D drive" : "in your user folder")}, under {name}";
    private static string WebsitesPlace => PlaceOf("VoiceDash websites", "websites");

    private CancellationTokenSource? _websiteStop;

    /// <summary>Starts it. The microphone keeps working meanwhile, since it takes a few minutes.</summary>
    private bool MakeWebsite(string? wish)
    {
        if (_websiteStop is not null) { Reply("I'm still making the last website. Say “stop” if you don't want it any more."); return false; }
        if (wish is null) { Reply("What should it be about? Say it in one go, like “make a website about my bakery”."); return true; }
        if (Privacy.Filter.Clean(wish).Found) { Reply(SecretInQuestion); return false; }
        if (!Rules.Claude || !ClaudeConfigured) { Reply("I need Claude to make a website, and it isn't set up."); return false; }
        Reply("Okay, I'm making it. That can take a few minutes, and I'll open it when it's done.");
        Handled("a website, with Claude", "what you asked for, to Claude");
        _ = MakeWebsiteAsync(wish);
        return true;
    }

    /// <summary>"Plan a website for ...": a folder with the design template, and Claude Code in it, which asks the questions.</summary>
    private async Task<bool> PlanWebsiteAsync(string wish, string? about)
    {
        if (Privacy.Filter.Clean(wish).Found) { Reply(SecretInQuestion); return false; }
        if (!Rules.Claude || !ViaClaudeCode) { Reply("Planning a website needs Claude Code, and that's turned off."); return false; }
        if (_features.Window() is not null) { Reply("Claude Code is still open from an earlier request. Close that window first, then ask me again."); return false; }
        if (!await ApproveAsync(PolicyAction.PlanWebsite,
            $"Start planning a website?\n\nYou said: “{wish}”\n\nThis makes a new folder {WebsitesPlace}, " +
            "puts your design template and the UI UX Pro Max design helper in it (from GitHub, one fixed version, every file checked), and opens Claude Code there. " +
            "Claude Code asks you questions and writes the design. It doesn't build the site until you say so. What you tell it goes to Claude."))
            return false;
        try
        {
            Reply("Okay, I'm getting the folder ready.");
            var (ok, message) = await _features.PlanWebsiteAsync(wish, about, WebsitesFolder);
            if (ok) Handled("a website plan, with Claude Code", "what you asked for, to Claude");
            Reply(message);
            return ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Planning a website", ex);
            Reply("I couldn't make the folder for the website. Windows may have blocked it. The details are in errors.log.");
            return false;
        }
        catch (Exception ex) { AppPaths.LogError("Planning a website", ex); Reply("I couldn't start planning the website."); return false; }
    }

    /// <summary>Claude wants to make the website that was talked about. The owner sees what will be made, and clicks.</summary>
    private (bool Ok, string Message) OfferWebsite(string description)
    {
        if (_websiteStop is not null) return (false, "VoiceDash is still making another website.");
        if (Desktop.Gate.Pending) return (false, "VoiceDash is still waiting for the user to click on an earlier question.");
        if (Privacy.Filter.Clean(description).Found) return (false, SecretInQuestion);
        _ = AskAsync();
        return (true, "VoiceDash is now asking the user to click Approve to have it made. Don't ask again.");

        async Task AskAsync()
        {
            if (await ApproveAsync(PolicyAction.MakeWebsite, $"Make this website?\n\n{description}\n\nClaude writes one page. It's saved on this PC and opens in your browser.")) MakeWebsite(description);
        }
    }

    private async Task MakeWebsiteAsync(string wish)
    {
        using var stop = _websiteStop = new CancellationTokenSource();
        Raise(nameof(RunningNow));
        try
        {
            Website page;
            using (var claude = BeginClaude(longReply: true))
            {
                var lines = new List<SkillLine> { new(false, "The owner's wish: " + System.Text.Json.JsonSerializer.Serialize(wish)) };
                for (int attempt = 0; ; attempt++)
                {
                    var reply = await claude.NextAsync(Website.SystemPrompt, lines, [], stop.Token);
                    lines.Add(new(true, reply));
                    try { page = Website.Read(reply); break; }
                    catch (FormatException ex) when (attempt == 0) { lines.Add(new(false, ex.Message + " Try once more.")); }
                }
            }
            stop.Token.ThrowIfCancellationRequested();
            var file = await Task.Run(() => page.Save(WebsitesFolder));
            var (opened, problem) = _desktop.OpenPage(file);
            Reply($"Your website “{page.Title}” is ready. It's {WebsitesPlace}, and only on this PC. " +
                (opened ? "Parts in square brackets are for you to fill in." : problem));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (FormatException) { Reply("The website didn't come out right. Try again, perhaps with something simpler."); }
        catch (ClaudeCodeException ex) { Reply(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Saving a website", ex); Reply("I made the website, but I couldn't save it. The details are in errors.log."); }
        catch (Exception ex) { AppPaths.LogError("Making a website", ex); Reply("I couldn't make that website."); }
        finally
        {
            _websiteStop = null;
            Raise(nameof(RunningNow));
        }
    }

    /// <summary>False when none is being made.</summary>
    private bool StopWebsite()
    {
        if (_websiteStop is not { } stop) return false;
        stop.Cancel();
        return true;
    }
}
