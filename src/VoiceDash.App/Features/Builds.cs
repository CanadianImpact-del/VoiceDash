using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Do you support X?", having Claude Code build it, and updating to another version.</summary>
internal sealed class Builds(Models models, ClaudeTalk claude, LastRequest lastRequest, StopSwitch stop, Speaking speaking, Questions questions, History history, IFeatures features, IUpdates updates)
    : IFeature
{
    /// <summary>Was this copy installed, so it updates from the published releases instead of from source?</summary>
    public bool CanInstall => updates.IsInstalled;

    /// <summary>VoiceDash has to quit, so that another version can take its place.</summary>
    public event Action? Leave;

    public IReadOnlyList<Ability> Abilities =>
    [
        new("offer_feature", (c, phrase, r) => Offer(r, c.Target!, phrase.Text, alreadyAsked: false),
            (a, r) => Offer(r, a.Target, a.Question ?? a.Target, alreadyAsked: a.ModelSpeaks).ForModel(spoken: "")), // it asks out loud itself
        new(CommandKind.FeatureCheck, (c, phrase, r) => stop.Unwaited(CheckAsync(r, c.Target!, c.Text, phrase.Text))), // what comes after it needn't wait
        new(CommandKind.UpdateSelf, (c, _, r) => UpdateAsync(r, c.Target == "previous")),
    ];

    /// <summary>"Do you support X?": yes if VoiceDash understands it; otherwise Claude checks the wider list, then offers to build it.</summary>
    private async Task CheckAsync(Ruling ruling, string feature, string? howToSay, string spoken)
    {
        if (howToSay is not null) { speaking.Reply($"Yes, I can do that. Just say “Dwayne, {howToSay}”."); return; }
        if (!models.ClaudeReady) { Offer(Ruling.On(new(PolicyAction.StartFeatureBuild, ruling.By)), feature, spoken, alreadyAsked: false); return; }
        await lastRequest.ToClaudeAsync(() => claude.AskAsync(
            $"Can VoiceDash already do this: “{feature}”? If it can, say yes and exactly what to say. " +
            "If it can't, say so in one short sentence and add the feature tag for it.", said: spoken));
    }

    /// <summary>Asks "send it to Claude Code?"; yes opens Claude Code in plan mode on VoiceDash's source.</summary>
    private (bool Ok, string Message) Offer(Ruling ruling, string feature, string spoken, bool alreadyAsked)
    {
        if (ruling.Refused)
        {
            speaking.Reply("I can't do that yet. " + ruling.Result.Reason);
            return (false, ruling.Result.Reason);
        }
        feature = feature.Trim().TrimEnd('.', '?');
        if (Privacy.Filter.Clean(feature).Found || Privacy.Filter.Clean(spoken).Found) return (false, Privacy.SecretInQuestion);
        if (features.SourceFolder() is null)
        {
            if (!alreadyAsked) speaking.Reply("I can't do that yet, and I can't find my source code on this PC to have it built.");
            return (false, "VoiceDash's source code isn't on this PC, so it can't be built here.");
        }
        if (questions.AwaitingClick) return (false, "VoiceDash is still waiting for the user to click on an earlier question.");
        _ = AskToBuildAsync();
        return (true, "VoiceDash is now asking the user to click Approve to have it built. Don't ask again.");

        async Task AskToBuildAsync()
        {
            var phrase = history.Current; // others may come before the click
            var question = (alreadyAsked ? "" : $"I can't {Lower(feature)} yet. ") + $"Open Claude Code to build this: “{feature}”?";
            if (await questions.ApproveAsync(PolicyAction.StartFeatureBuild, question) is not { } yes) return;
            try
            {
                var (ok, message) = features.Start(ruling.With(yes), feature, spoken);
                history.Job(phrase, JobKind.FeatureBuild, ok);
                if (ok) lastRequest.Handled("a new feature, with Claude Code", "what you asked for");
                speaking.Reply(message);
            }
            catch (InputRefusedException refused) { speaking.Reply(refused.Message); }
            catch (Exception ex) { AppPaths.LogError("Starting a feature build", ex); speaking.Reply("I couldn't start Claude Code."); }
        }

        static string Lower(string s) => s.Length > 0 ? char.ToLowerInvariant(s[0]) + s[1..] : s;
    }

    private async Task<bool> UpdateAsync(Ruling ruling, bool previous)
    {
        var phrase = history.Current;
        if (CanInstall) return await InstallAsync(ruling, previous, phrase);
        if (previous) { speaking.Reply("This copy is built from source, so going back is done with Git. An installed copy can do it by itself."); return false; }
        var permit = ruling.Given;
        if (permit is null)
        {
            if (await questions.ApproveAsync(PolicyAction.UpdateSelf, "Update VoiceDash: test and build the source code on this PC, then restart with it.") is not { } yes) return false;
            permit = ruling.With(yes);
        }
        var (ok, message) = features.PrepareUpdate(permit);
        history.Job(phrase, JobKind.Update, ok);
        speaking.Reply(message);
        if (!ok) return false;
        await history.FlushAsync(); // VoiceDash is about to quit
        _ = Task.Delay(2500).ContinueWith(_ => Leave?.Invoke(), TaskScheduler.FromCurrentSynchronizationContext());
        return true;
    }

    /// <summary>Installs the newest published version, or the one before this. Always after a click.</summary>
    /// <param name="phrase">What was said or typed, by its number in the history. Null from the tray menu.</param>
    public async Task<bool> InstallAsync(Ruling ruling, bool previous, long? phrase)
    {
        if (ruling.Refused) { speaking.Reply(ruling.Result.Reason); return false; }
        var pressed = stop.Token;
        bool ok = false;
        try
        {
            lastRequest.Sent("a request for the published versions", "GitHub");
            var found = await updates.FindAsync(previous);
            if (pressed.IsCancellationRequested) return false;
            if (found is null)
            {
                speaking.Reply(previous ? "There's no earlier version to go back to." : $"This is the newest version, {AppVersion.Current}.");
                return false;
            }
            var question = (previous ? "Go back" : "Update") + $" from VoiceDash {AppVersion.Current} to {found.Version}, downloaded from its GitHub page, and restart.";
            if (await questions.ApproveAsync(PolicyAction.UpdateSelf, question) is not { } yes) return false;
            var permit = ruling.With(yes);
            speaking.Reply($"Downloading VoiceDash {found.Version}. I'll restart when it's ready.");
            await updates.DownloadAsync(permit, found);
            ok = !pressed.IsCancellationRequested;
            if (ok) updates.InstallAfterExit(permit.Again(), found);
        }
        catch (Exception) when (pressed.IsCancellationRequested) { }
        catch (InputRefusedException refused) { speaking.Reply(refused.Message); }
        catch (Exception ex)
        {
            // Offline, no such release, or a file that isn't what the release says: this version simply stays.
            AppPaths.LogError("Installing another version", ex);
            speaking.Reply("That didn't work, so I'm staying on this version. Details are in errors.log.");
        }
        history.Job(phrase, JobKind.Update, ok);
        if (!ok) return false;
        await history.FlushAsync();
        Leave?.Invoke();
        return true;
    }
}
