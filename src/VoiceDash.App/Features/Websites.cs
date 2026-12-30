using System.IO;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Make a website about ...": Claude writes one page, VoiceDash saves it in a new folder and opens it. "Plan a website": Claude Code designs one.</summary>
internal sealed class Websites(IFeatureHost host, IFeatures features, IDesktop desktop) : ICommandHandler
{
    private CancellationTokenSource? _making;

    public bool Making => _making is not null;

    public IReadOnlyList<CommandKind> Kinds { get; } = [CommandKind.MakeWebsite, CommandKind.PlanWebsite];

    public Task<bool> RunAsync(VoiceCommand command, CommandSource source, string text) =>
        command.Kind == CommandKind.PlanWebsite ? PlanAsync(command.Text!, command.Target) : Task.FromResult(Make(command.Text));

    /// <summary>Starts it. The microphone keeps working meanwhile, since it takes a few minutes.</summary>
    private bool Make(string? wish)
    {
        if (_making is not null) { host.Reply("I'm still making the last website. Say “stop” if you don't want it any more."); return false; }
        if (wish is null) { host.Reply("What should it be about? Say it in one go, like “make a website about my bakery”."); return true; }
        if (Privacy.Filter.Clean(wish).Found) { host.Reply(Privacy.SecretInQuestion); return false; }
        if (!host.ClaudeReady) { host.Reply("I need Claude to make a website, and it isn't set up."); return false; }
        host.Reply("Okay, I'm making it. That can take a few minutes, and I'll open it when it's done.");
        host.Handled("a website, with Claude", "what you asked for, to Claude");
        _ = MakeAsync(wish);
        return true;
    }

    /// <summary>"Plan a website for ...": a folder with the design template, and Claude Code in it, which asks the questions.</summary>
    private async Task<bool> PlanAsync(string wish, string? about)
    {
        if (Privacy.Filter.Clean(wish).Found) { host.Reply(Privacy.SecretInQuestion); return false; }
        if (!host.ClaudeCodeAllowed) { host.Reply("Planning a website needs Claude Code, and that's turned off."); return false; }
        if (features.Window() is not null) { host.Reply("Claude Code is still open from an earlier request. Close that window first, then ask me again."); return false; }
        if (!await host.ApproveAsync(PolicyAction.PlanWebsite,
            $"Start planning a website?\n\nYou said: “{wish}”\n\nThis makes a new folder {OwnersFolders.Websites.Place}, " +
            "puts your design template and the UI UX Pro Max design helper in it (from GitHub, one fixed version, every file checked), and opens Claude Code there. " +
            "Claude Code asks you questions and writes the design. It doesn't build the site until you say so. What you tell it goes to Claude."))
            return false;
        try
        {
            host.Reply("Okay, I'm getting the folder ready.");
            var (ok, message) = await features.PlanWebsiteAsync(wish, about, OwnersFolders.Websites.Path, host.Stop);
            if (ok) host.Handled("a website plan, with Claude Code", "what you asked for, to Claude");
            host.Reply(message);
            return ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Planning a website", ex);
            host.Reply("I couldn't make the folder for the website. Windows may have blocked it. The details are in errors.log.");
            return false;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { AppPaths.LogError("Planning a website", ex); host.Reply("I couldn't start planning the website."); return false; }
    }

    /// <summary>Claude wants to make the website that was talked about. The owner sees what will be made, and clicks.</summary>
    public (bool Ok, string Message) Offer(string description)
    {
        if (_making is not null) return (false, "VoiceDash is still making another website.");
        if (Services.Desktop.Gate.Pending) return (false, "VoiceDash is still waiting for the user to click on an earlier question.");
        if (Privacy.Filter.Clean(description).Found) return (false, Privacy.SecretInQuestion);
        _ = AskAsync();
        return (true, "VoiceDash is now asking the user to click Approve to have it made. Don't ask again.");

        async Task AskAsync()
        {
            if (await host.ApproveAsync(PolicyAction.MakeWebsite, $"Make this website?\n\n{description}\n\nClaude writes one page. It's saved on this PC and opens in your browser.")) Make(description);
        }
    }

    private async Task MakeAsync(string wish)
    {
        using var stop = _making = new CancellationTokenSource();
        host.RunningChanged();
        try
        {
            Website page;
            using (var claude = host.BeginClaude(longReply: true))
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
            var file = await Task.Run(() => page.Save(OwnersFolders.Websites.Path));
            stop.Token.ThrowIfCancellationRequested();
            var (opened, problem) = desktop.OpenPage(file);
            host.Reply($"Your website “{page.Title}” is ready. It's {OwnersFolders.Websites.Place}, and only on this PC. " +
                (opened ? "Parts in square brackets are for you to fill in." : problem));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (FormatException) { host.Reply("The website didn't come out right. Try again, perhaps with something simpler."); }
        catch (ClaudeCodeException ex) { host.Reply(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Saving a website", ex); host.Reply("I made the website, but I couldn't save it. The details are in errors.log."); }
        catch (Exception ex) { AppPaths.LogError("Making a website", ex); host.Reply("I couldn't make that website."); }
        finally
        {
            _making = null;
            host.RunningChanged();
        }
    }

    /// <summary>False when none is being made.</summary>
    public bool Stop()
    {
        if (_making is not { } stop) return false;
        stop.Cancel();
        return true;
    }
}
