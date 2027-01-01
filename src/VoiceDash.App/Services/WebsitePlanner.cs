using System.IO;
using System.Net.Http;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Makes the folder for a website that's planned with Claude Code, and opens Claude Code in it.</summary>
public static class WebsitePlanner
{
    private static string Cache => Path.Combine(AppPaths.Folder, "design-helper");

    public static async Task<(bool Ok, string Message)> StartAsync(Permit permit, string wish, string? about, string websites, CancellationToken stop)
    {
        Policies.Check(permit, PolicyAction.PlanWebsite);
        if (ClaudeCodeAssistant.Find() is not { } claude) return (false, "Claude Code isn't installed on this PC.");
        bool helper = await GetHelperAsync(LocalFiles.EnsureAsync, stop);
        var folder = await Task.Run(() => Fill(permit.Again(), wish, about, websites, helper));
        stop.ThrowIfCancellationRequested();
        bool terminal = FeatureBuilder.Open(permit, claude, folder, "Read REQUEST.md and do what it asks.");
        return (true, "Opening Claude Code to plan it with you. " +
            (helper ? "" : "I couldn't get the design helper, so it works without that. ") +
            (terminal ? "If it asks whether you trust the folder, say “approve”. Then answer its questions: say “choose option 2”, or “tell Claude Code” and your answer."
                : "Windows Terminal isn't installed, so please answer in that window with the keyboard."));
    }

    /// <summary>Downloads what's missing and checks all of it. False when that didn't work; the plan can do without.</summary>
    internal static async Task<bool> GetHelperAsync(Func<string, DownloadItem, Action?, CancellationToken, Task<bool>> ensure, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await Parallel.ForEachAsync(WebsitePlan.Helper, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = limit.Token },
                async (file, ct) => await ensure(Path.Combine(Cache, file.Path), file.Item, null, ct));
            return true;
        }
        catch (Exception ex) when (!stop.IsCancellationRequested && ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or DownloadRejectedException)
        {
            AppPaths.LogError("Getting the design helper", ex);
            return false;
        }
    }

    /// <summary>A new folder with the template, what Claude Code is asked to do, and the design helper for this project only.</summary>
    internal static string Fill(Permit permit, string wish, string? about, string websites, bool helper)
    {
        Policies.Check(permit, PolicyAction.PlanWebsite);
        var folder = Website.NewFolder(permit, websites, Website.FolderFor(about ?? "new website"));
        File.WriteAllText(Path.Combine(folder, "DESIGN.md"), WebsitePlan.Template, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder, "REQUEST.md"), WebsitePlan.Request(wish, helper), new UTF8Encoding(false));
        if (helper)
            foreach (var (path, _) in WebsitePlan.Helper)
            {
                var to = Path.Combine(folder, path);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(Path.Combine(Cache, path), to);
            }
        return folder;
    }
}
