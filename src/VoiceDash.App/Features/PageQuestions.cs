using System.Diagnostics;
using System.Net.Http;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Summarize this page": the text of the page in the browser goes to Claude with the question. The model on this PC never gets these.</summary>
internal sealed class PageQuestions(ClaudeTalk claude, Models models, IDesktop desktop, PageFetcher pages, WindowWork windows, LastRequest lastRequest, WhoAsks who, StopSwitch stop, Speaking speaking)
    : IFeature
{
    public IReadOnlyList<Ability> Abilities => [new(CommandKind.AskPage, (c, phrase, _) => stop.Unwaited(AskAsync(c.Text ?? phrase.Text, c.Browser)))];

    public async Task AskAsync(string question, string? browser = null)
    {
        var (phrase, clock) = (lastRequest.PassOn(), Stopwatch.StartNew());
        var allowed = ActionPolicy.Decide(new PolicyRequest(PolicyAction.ReadPage, who.Owner));
        if (allowed.Decision != PolicyDecision.Allow) { speaking.Reply(allowed.Reason); return; }
        var outcome = await SendAsync(question, browser);
        lastRequest.Route("Claude", clock.Elapsed, outcome, phrase);
    }

    /// <returns>How it went, for the log.</returns>
    private async Task<string> SendAsync(string question, string? browser)
    {
        if (!models.ClaudeReady) return await claude.AskAsync(question); // explains what's missing
        var pressed = stop.Token;
        (Uri?, string, string)? page = null;
        try { page = await windows.RunAsync(() => desktop.CurrentPage(browser), onPage: true); }
        catch (OperationCanceledException) { } // Stop, while the page was loading
        if (pressed.IsCancellationRequested) return "held back (no page)";
        if (page is null) { speaking.Reply("I don't see a browser window open."); return "held back (no page)"; }
        var (address, windowTitle, browserName) = page.Value;
        if (address is null || address.Scheme is not ("http" or "https"))
        {
            speaking.Reply($"I can't read the page in {browserName}. It's one of the browser's own pages rather than a website.");
            return "held back (no page)";
        }

        speaking.Show($"Reading {PageRules.SiteName(address)}…");
        FetchedPage read;
        try { read = await pages.ReadAsync(address, Policies.Current.BlockedSites, pressed); }
        catch (Exception) when (pressed.IsCancellationRequested) { return LastRequest.PageNotSent; }
        catch (PageRefusedException ex) { speaking.Reply(ex.Message); return LastRequest.PageNotSent; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or NotSupportedException or IOException)
        {
            AppPaths.LogError("Reading a page", ex);
            speaking.Reply(ex is OperationCanceledException ? "That page took too long to load." : "I couldn't load that page. It may need you to be signed in.");
            return LastRequest.PageNotSent;
        }
        if (read.Text.Length < 150)
        {
            speaking.Reply("That page has almost no text I can read. Pages behind a sign-in, and mostly video pages, often look empty to me.");
            return LastRequest.PageNotSent;
        }

        var (prompt, removed) = await Task.Run(() => (PagePrompt.Build(question, browserName, windowTitle, read, Privacy.Filter, out var kinds), kinds));
        if (pressed.IsCancellationRequested) return LastRequest.PageNotSent;
        if (removed.Contains(SecretFilter.Unchecked)) { speaking.Reply("I couldn't check that page for passwords and codes, so I didn't send it to Claude."); return LastRequest.PageNotSent; }
        speaking.Show($"Sending the text of {PageRules.SiteName(read.Address)} to Claude" +
            (removed.Count > 0 ? $", without what looked like a {string.Join(" or ", removed)}." : "."));
        await claude.AskAsync(prompt, allowActions: false, said: question);
        return "page question";
    }
}
