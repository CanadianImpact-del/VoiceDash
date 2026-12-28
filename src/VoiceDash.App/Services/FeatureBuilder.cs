using System.Diagnostics;
using System.IO;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Hands a feature request to Claude Code: notes it in a list on this PC, then opens a Claude Code window in
/// VoiceDash's source folder, in plan mode, so nothing changes until the user approves the plan.
/// Also rebuilds and restarts VoiceDash once a feature is built.
/// </summary>
public static class FeatureBuilder
{
    /// <summary>The Claude Code window's title, so VoiceDash can find it to scroll, approve or type into.</summary>
    public const string WindowTitle = ActionPolicy.BuildWindowTitle;

    /// <summary>Every request, newest last. Kept on this PC only (not in the repo, which is public).</summary>
    public static string RequestList => Path.Combine(AppPaths.Folder, "feature-requests.md");

    private static string Brief => Path.Combine(AppPaths.Folder, "claude-code-request.md");

    /// <summary>VoiceDash's source folder: the one with VoiceDash.sln above the running app. Null when it runs from elsewhere.</summary>
    public static string? SourceFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "VoiceDash.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src"))) return dir.FullName;
        return null;
    }

    /// <summary>Is the running app the one built from the source folder (so a rebuild updates it)?</summary>
    private static bool RunningFromBuild(string source) =>
        Path.GetFullPath(AppContext.BaseDirectory).StartsWith(
            Path.GetFullPath(Path.Combine(source, "src", "VoiceDash.App", "bin")), StringComparison.OrdinalIgnoreCase);

    public static (bool Ok, string Message) Start(string feature, string spoken)
    {
        if (Policies.Current.Profile != PolicyProfile.Developer) return (false, "Building features is turned off on this PC.");
        if (SourceFolder() is not { } source) return (false, "I can't find VoiceDash's source code on this PC, so Claude Code has nothing to work on.");
        if (ClaudeCodeAssistant.Find() is not { } claude) return (false, "Claude Code isn't installed on this PC.");

        var when = DateTime.Now;
        File.AppendAllText(RequestList,
            $"## {when:yyyy-MM-dd HH:mm}  {feature}\n\nSent to Claude Code.\n\n", Encoding.UTF8);

        File.WriteAllText(Brief, $"""
            # A feature request for VoiceDash

            The user asked VoiceDash (the voice assistant in this folder) for a feature, by voice:

            > {feature}

            Their exact words: “{spoken.Trim()}”. Speech recognition can mishear, so if the request seems garbled, ask what they meant.
            Every request so far is listed in {RequestList}.

            The user is driving this window by voice: they scroll with “Dwayne, scroll down”, answer menus with
            “Dwayne, approve”, “Dwayne, reject” or “Dwayne, choose option 2”, and reply with “Dwayne, tell Claude Code …”.
            Approving, choosing and replying each also need a click in VoiceDash before they reach this window.
            So keep messages short and plain, and ask one question at a time.

            1. First check whether VoiceDash can already do this (CommandParser in src/VoiceDash.Core, the commands in
               src/VoiceDash.App/CommandCenter.cs). If it can, tell them exactly what to say, and stop.
            2. Otherwise make a short plan: what they'll be able to say, what it will do, which files change. Wait for approval.
            3. Work on a new branch from the current one, named feature/voice-<short-name>. Never commit to main, and never merge.
            4. Add tests in tests/VoiceDash.Core.Tests for the new phrases, and run `dotnet test tests/VoiceDash.Core.Tests -c Release`
               (not the whole solution, because of point 5).
            5. VoiceDash is running, so its build folder is locked: check the app compiles with
               `dotnet build src/VoiceDash.App -c Release -o <a temporary folder>`.
            6. Commit (ending the message with the usual Co-Authored-By line), and push the branch.
            7. Finish with a short summary of what changed, then tell them to say “Dwayne, update yourself” to rebuild and
               restart VoiceDash with it. They can say “Dwayne, show me the changes” to see the code first.
            """, Encoding.UTF8);

        return Open(claude, source, $"Read {Brief} and do what it asks.")
            ? (true, "Opening Claude Code to build it. It'll show you a plan first. Say “scroll down” to read it, and “approve” when it looks right; I'll ask for a click then.")
            : (true, "Opening Claude Code to build it. Windows Terminal isn't installed, so please answer in that window with the keyboard.");
    }

    /// <summary>Opens Claude Code in a folder, in plan mode. False when it's a plain window, which voice commands can't find.</summary>
    internal static bool Open(string claude, string folder, string prompt)
    {
        try
        {
            // Windows Terminal, with a fixed title so VoiceDash can find the window again.
            var wt = new ProcessStartInfo("wt.exe") { UseShellExecute = false };
            foreach (var arg in new[] { "-w", "new", "new-tab", "--title", WindowTitle, "--suppressApplicationTitle", "-d", folder,
                         claude, "--permission-mode", "plan", prompt })
                wt.ArgumentList.Add(arg);
            Processes.Start(wt);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No Windows Terminal: a plain console window.
            var plain = new ProcessStartInfo(claude) { UseShellExecute = false, WorkingDirectory = folder };
            foreach (var arg in new[] { "--permission-mode", "plan", prompt }) plain.ArgumentList.Add(arg);
            Processes.Start(plain);
            return false;
        }
    }

    /// <summary>
    /// The Claude Code window opened for a request, or null. Only that exact title: "approve" presses Enter in it, so
    /// another Claude Code session, or a browser tab with these words in its title, must never match.
    /// </summary>
    public static Desktop.AppWindow? Window() =>
        Desktop.Windows().FirstOrDefault(w => w.Title.Trim().Equals(WindowTitle, StringComparison.OrdinalIgnoreCase));

    /// <summary>Approve, reject, pick an option, show the changes or type a reply, in the Claude Code window.</summary>
    /// <remarks>The one place that types into a terminal. The policy checks it's that window; the caller gets the approval.</remarks>
    public static (bool Ok, string Message) Drive(string what, string? text, CommandSource source, bool approved)
    {
        if (Window() is not { } w) return (false, "I don't see a Claude Code window that I opened. Ask me to build a feature first.");
        var action = what is "reject" or "changes" ? PolicyAction.CodeReview : PolicyAction.CodeApprove;
        var decision = ActionPolicy.Decide(new PolicyRequest(action, source, Desktop.Inspect(w.Hwnd), Rules: Policies.Current));
        if (decision.Decision == PolicyDecision.Block || (decision.Decision != PolicyDecision.Allow && !approved)) return (false, decision.Reason);
        if (text is not null) text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)); // one line, so one message
        if (!Desktop.Focus(w.Hwnd)) return (false, "Windows wouldn't let me switch to Claude Code. Click it and try again.");
        Thread.Sleep(150);
        switch (what)
        {
            case "approve":
                Desktop.Press(w.Hwnd, Desktop.VkReturn); // the menu's first choice is the yes
                return (true, "Approved.");
            case "reject":
                Desktop.Press(w.Hwnd, Desktop.VkEscape);
                return (true, "Rejected. Say “tell Claude Code …” to say what to do instead.");
            case "option" when text is { Length: 1 } n:
                Desktop.TypeText(w.Hwnd, n);
                return (true, $"Chose option {n}.");
            case "changes":
                Desktop.TypeText(w.Hwnd, "Show me every change you've made so far, file by file, as a diff.");
                Thread.Sleep(80);
                Desktop.Press(w.Hwnd, Desktop.VkReturn);
                return (true, "Asked Claude Code for the changes. Say “scroll down” or “scroll up” to read them.");
            case "tell" when !string.IsNullOrWhiteSpace(text):
                Desktop.TypeText(w.Hwnd, text);
                Thread.Sleep(80);
                Desktop.Press(w.Hwnd, Desktop.VkReturn);
                return (true, "Told Claude Code.");
            default:
                return (false, "I didn't catch what to tell Claude Code.");
        }
    }

    /// <summary>
    /// Tests and rebuilds VoiceDash from its source, then starts it again; a version that fails its tests or doesn't
    /// build is never left in place. Returns false (with why) when it can't; on true the
    /// caller quits so the build can replace the files.
    /// </summary>
    public static (bool Ok, string Message) PrepareUpdate()
    {
        if (Policies.Current.Profile != PolicyProfile.Developer) return (false, "Updating VoiceDash by command is turned off on this PC.");
        if (SourceFolder() is not { } source) return (false, "I can't find VoiceDash's source code on this PC.");
        if (!RunningFromBuild(source)) return (false, "This copy of VoiceDash isn't the one built from the source folder, so a rebuild wouldn't change it.");
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "VoiceDash.exe");
        int pid = Environment.ProcessId;
        var script = Path.Combine(AppPaths.Folder, "update.cmd");
        var backup = Path.Combine(AppPaths.Folder, "previous-version");
        File.WriteAllText(script, UpdateScript.Create(source, AppContext.BaseDirectory, backup, exe, pid), new UTF8Encoding(false));
        Processes.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", script }, UseShellExecute = false });
        return (true, "Updating. I'll test the new version first, so give me about three minutes.");
    }
}
