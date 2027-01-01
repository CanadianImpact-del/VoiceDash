using System.IO;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Make a website about ...": Claude writes one page, VoiceDash saves it in a new folder and opens it. "Plan a website": Claude Code designs one.</summary>
internal sealed class Websites(Models models, LastRequest lastRequest, StopSwitch stop, Speaking speaking, Questions questions, IFeatures features, IDesktop desktop) : IFeature
{
    private CancellationTokenSource? _making;

    public bool Making => _making is not null;
    /// <summary>One is being made, or none any more.</summary>
    public event Action? Changed;

    public IReadOnlyList<Ability> Abilities =>
    [
        new("offer_website", (c, _, r) => Task.FromResult(Make(r.Permit, c.Text)), (a, r) => Offer(r, a.Target).ForModel(spoken: "")), // it asks out loud itself
        new(CommandKind.PlanWebsite, (c, _, r) => PlanAsync(r, c.Text!, c.Target)),
    ];

    /// <summary>Starts it. The microphone keeps working meanwhile, since it takes a few minutes.</summary>
    private bool Make(Permit permit, string? wish)
    {
        if (_making is not null) { speaking.Reply("I'm still making the last website. Say “stop” if you don't want it any more."); return false; }
        if (wish is null) { speaking.Reply("What should it be about? Say it in one go, like “make a website about my bakery”."); return true; }
        if (Privacy.Filter.Clean(wish).Found) { speaking.Reply(Privacy.SecretInQuestion); return false; }
        if (!models.ClaudeReady) { speaking.Reply("I need Claude to make a website, and it isn't set up."); return false; }
        speaking.Reply("Okay, I'm making it. That can take a few minutes, and I'll open it when it's done.");
        lastRequest.Handled("a website, with Claude", "what you asked for");
        _ = MakeAsync(permit, wish);
        return true;
    }

    /// <summary>"Plan a website for ...": a folder with the design template, and Claude Code in it, which asks the questions.</summary>
    private async Task<bool> PlanAsync(Ruling ruling, string wish, string? about)
    {
        if (Privacy.Filter.Clean(wish).Found) { speaking.Reply(Privacy.SecretInQuestion); return false; }
        if (!models.ClaudeCodeAllowed) { speaking.Reply("Planning a website needs Claude Code, and that's turned off."); return false; }
        if (features.Window() is not null) { speaking.Reply("Claude Code is still open from an earlier request. Close that window first, then ask me again."); return false; }
        if (await questions.ApproveAsync(PolicyAction.PlanWebsite,
            $"Start planning a website?\n\nYou said: “{wish}”\n\nThis makes a new folder {OwnersFolders.Websites.Place}, " +
            "puts your design template and the UI UX Pro Max design helper in it (from GitHub, one fixed version, every file checked), and opens Claude Code there. " +
            "Claude Code asks you questions and writes the design. It doesn't build the site until you say so. What you tell it goes to Claude.") is not { } yes)
            return false;
        try
        {
            speaking.Reply("Okay, I'm getting the folder ready.");
            lastRequest.Sent("at most a request for the design helper", "GitHub"); // it's kept once it's there
            var (ok, message) = await features.PlanWebsiteAsync(ruling.With(yes), wish, about, OwnersFolders.Websites.Path, stop.Token);
            if (ok) lastRequest.Handled("a website plan, with Claude Code", "what you asked for");
            speaking.Reply(message);
            return ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Planning a website", ex);
            speaking.Reply("I couldn't make the folder for the website. Windows may have blocked it. The details are in errors.log.");
            return false;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (ex is not InputRefusedException) { AppPaths.LogError("Planning a website", ex); speaking.Reply("I couldn't start planning the website."); return false; }
    }

    /// <summary>Claude wants to make the website that was talked about. The owner sees what will be made, and clicks.</summary>
    private (bool Ok, string Message) Offer(Ruling ruling, string description)
    {
        if (_making is not null) return (false, "VoiceDash is still making another website.");
        if (questions.AwaitingClick) return (false, "VoiceDash is still waiting for the user to click on an earlier question.");
        if (Privacy.Filter.Clean(description).Found) return (false, Privacy.SecretInQuestion);
        _ = AskAsync();
        return (true, "VoiceDash is now asking the user to click Approve to have it made. Don't ask again.");

        async Task AskAsync()
        {
            if (await questions.ApproveAsync(PolicyAction.MakeWebsite, $"Make this website?\n\n{description}\n\nClaude writes one page. It's saved on this PC and opens in your browser.") is { } yes)
                Make(ruling.With(yes), description);
        }
    }

    private async Task MakeAsync(Permit permit, string wish)
    {
        using var ending = _making = new CancellationTokenSource();
        Changed?.Invoke();
        try
        {
            Website page;
            using (var claude = models.BeginClaude(permit.Also(PolicyAction.AskClaude), longReply: true))
            {
                var lines = new List<SkillLine> { new(false, "The owner's wish: " + System.Text.Json.JsonSerializer.Serialize(wish)) };
                for (int attempt = 0; ; attempt++)
                {
                    var reply = await claude.NextAsync(Website.SystemPrompt, lines, [], ending.Token);
                    lines.Add(new(true, reply));
                    try { page = Website.Read(reply); break; }
                    catch (FormatException ex) when (attempt == 0) { lines.Add(new(false, ex.Message + " Try once more.")); }
                }
            }
            var file = await Task.Run(() => page.Save(permit.Again(), Policies.Current, OwnersFolders.Websites.Path));
            ending.Token.ThrowIfCancellationRequested();
            var (opened, problem) = ToolOutcomes.OrRefusal(() => desktop.OpenPage(permit, file));
            speaking.Reply($"Your website “{page.Title}” is ready. It's {OwnersFolders.Websites.Place}, and only on this PC. " +
                (opened ? "Parts in square brackets are for you to fill in." : problem));
        }
        catch (Exception ex) when (ending.IsCancellationRequested && ex is OperationCanceledException or InputRefusedException) { }
        catch (FormatException) { speaking.Reply("The website didn't come out right. Try again, perhaps with something simpler."); }
        catch (Exception ex) when (ex is ClaudeCodeException or InputRefusedException) { speaking.Reply(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Saving a website", ex); speaking.Reply("I made the website, but I couldn't save it. The details are in errors.log."); }
        catch (Exception ex) { AppPaths.LogError("Making a website", ex); speaking.Reply("I couldn't make that website."); }
        finally
        {
            _making = null;
            Changed?.Invoke();
        }
    }

    /// <summary>False when none is being made.</summary>
    public bool Stop()
    {
        if (_making is not { } making) return false;
        making.Cancel();
        return true;
    }
}
