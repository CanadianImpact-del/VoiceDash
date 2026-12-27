using System.IO;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>"Make a website about ...": Claude writes one page, VoiceDash saves it in a new folder and opens it.</summary>
public sealed partial class CommandCenter
{
    /// <summary>With the user's own documents, because it's theirs to keep. "Delete my data" leaves it alone.</summary>
    public static string WebsitesFolder => AppPaths.Override is { } data
        ? Path.Combine(data, "websites")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VoiceDash websites");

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
            Reply($"Your website “{page.Title}” is ready. It's in {(AppPaths.Override is null ? "your Documents, under VoiceDash websites" : "the websites folder")}, and only on this PC. " +
                (opened ? "Parts in square brackets are for you to fill in." : problem));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (FormatException) { Reply("The website didn't come out right. Try again, perhaps with something simpler."); }
        catch (ClaudeCodeException ex) { Reply(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Saving a website", ex); Reply("I made the website, but I couldn't save it in your Documents folder."); }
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
