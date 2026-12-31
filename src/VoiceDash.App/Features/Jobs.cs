using System.IO;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Work on my sales spreadsheet": Claude Code does it on a copy, and VoiceDash says when it's done.</summary>
internal sealed class Jobs(IFeatureHost host, LastRequest lastRequest, StopSwitch stop, Speaking speaking, Questions questions, IFeatures features, IDesktop desktop) : ICommandHandler, IToolHandler
{
    private CancellationTokenSource? _watching;

    public IReadOnlyList<CommandKind> Kinds { get; } = [CommandKind.StartWork];

    public IReadOnlyList<string> Tools { get; } = ["offer_work"];

    public Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling) => StartAsync(ruling, command.Text!);

    public Task<ToolOutcome> RunAsync(ToolRequest request, Ruling ruling) => Task.FromResult(Offer(ruling, request.Action.Target).ForModel(spoken: "")); // it asks out loud itself

    /// <summary>Stops waiting for a result. The job itself goes on in its own window.</summary>
    public void Stop() => _watching?.Cancel();

    /// <param name="offered">Claude described the job, from the conversation.</param>
    private async Task<bool> StartAsync(Ruling ruling, string wish, bool offered = false)
    {
        if (Privacy.Filter.Clean(wish).Found) { speaking.Reply(Privacy.SecretInQuestion); return false; }
        if (!host.ClaudeCodeAllowed) { speaking.Reply("Bigger jobs need Claude Code, and that's turned off."); return false; }
        if (features.Window() is not null) { speaking.Reply("Claude Code is still open from an earlier request. Close that window first, then ask me again."); return false; }

        var pressed = stop.Token;
        string? file = null;
        if (Work.NeedsFile(wish))
        {
            try { file = await Task.Run(() => WorkStarter.Find(wish)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Looking for a file", ex); }
            if (pressed.IsCancellationRequested) return false;
            if (file is null)
            {
                speaking.Reply("I couldn't tell which file you mean. I look on your desktop, in Documents, in Downloads and at the top of your D drive. Say part of its name, or open it and say “work on this spreadsheet”.");
                return false;
            }
        }

        if (await questions.ApproveAsync(PolicyAction.StartWork,
            $"Start this job with Claude Code?\n\n{(offered ? "The job" : "You said")}: “{wish}”\n\n" +
            (file is null ? "" : $"File: {file}\nClaude Code works on a copy, so this one stays as it is. If it's the wrong file, press Cancel and say more of its name. What's in the file goes to Claude.\n\n") +
            $"This makes a new folder {OwnersFolders.Work.Place} and opens Claude Code there. It shows you a plan first, and asks before it runs things.") is not { } yes)
            return false;
        var permit = ruling.With(yes);
        try
        {
            var folder = await Task.Run(() => WorkStarter.Fill(wish, file, OwnersFolders.Work.Path));
            if (pressed.IsCancellationRequested) return false;
            var (ok, message) = features.StartWork(permit, folder);
            if (ok)
            {
                lastRequest.Handled("a bigger job, with Claude Code", file is null ? ["what you asked for, to Claude"] : ["what you asked for and the file, to Claude"]);
                _watching?.Cancel();
                _ = WatchAsync(permit, folder, (_watching = new CancellationTokenSource()).Token);
            }
            speaking.Reply(message);
            return ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Starting a job", ex);
            speaking.Reply(file is null ? "I couldn't make the folder for it. The details are in errors.log." : "I couldn't copy that file. If it's open, close it and try again. The details are in errors.log.");
            return false;
        }
    }

    /// <summary>Claude wants to start a job that was talked about. The owner sees it, and clicks.</summary>
    private (bool Ok, string Message) Offer(Ruling ruling, string description)
    {
        if (questions.AwaitingClick) return (false, "VoiceDash is still waiting for the user to click on an earlier question.");
        if (Privacy.Filter.Clean(description).Found) return (false, Privacy.SecretInQuestion);
        stop.Unwaited(StartAsync(ruling, description, offered: true));
        return (true, "VoiceDash is looking for the file, if there is one, and asks the user to click Approve. Don't ask again.");
    }

    /// <summary>Says when the result is there, and again when it's changed. It ends with the next job, or after a working day.</summary>
    private async Task WatchAsync(Permit permit, string folder, CancellationToken ended)
    {
        var file = Path.Combine(folder, Work.ResultFile);
        DateTime seen = default;
        var until = host.Now.AddHours(10);
        try
        {
            while (host.Now < until)
            {
                await Task.Delay(AppPaths.Override is null ? 2000 : 50, ended);
                try
                {
                    var written = File.GetLastWriteTimeUtc(file); // the year 1601 when there is none
                    if (!File.Exists(file) || written == seen || new FileInfo(file).Length is 0 or > 20_000) continue;
                    if (Work.ReadResult(await File.ReadAllTextAsync(file, ended)) is not { } result) continue;
                    seen = written;
                    IsDone(permit, folder, result.File, result.Summary);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // still being written
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { AppPaths.LogError("Waiting for a job", ex); }
    }

    private void IsDone(Permit permit, string folder, string? name, string summary)
    {
        var place = $"It's {OwnersFolders.Work.Place}, in {Path.GetFileName(folder)}.";
        summary = Privacy.Clean(summary);
        if (name is null || new FileInfo(Path.Combine(folder, name)) is not { Exists: true } file || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            speaking.Reply($"Your job is done. {summary} {place}".Replace("  ", " "));
            return;
        }
        var (opened, problem) = (false, "");
        try
        {
            if (file.Extension.Equals(".html", StringComparison.OrdinalIgnoreCase))
            {
                // The same rules as a website made here: it can't load or send anything.
                var page = Website.Read(File.ReadAllText(file.FullName));
                var safe = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + " (opened).html");
                File.WriteAllText(safe, page.Html);
                (opened, problem) = desktop.OpenPage(permit.Also(PolicyAction.MakeWebsite), safe);
            }
            else (opened, problem) = desktop.OpenFile(permit, file.FullName);
        }
        catch (InputRefusedException) { problem = "I didn't open it."; } // by now the rules are others, or Stop was pressed
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { AppPaths.LogError("Opening a result", ex); problem = "I couldn't open it."; }
        speaking.Reply($"Your job is done. {summary} {(opened ? "" : problem + " " + place)}".Replace("  ", " ").TrimEnd());
    }
}
