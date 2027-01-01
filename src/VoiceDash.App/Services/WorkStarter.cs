using System.IO;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Finds the file for a job, and makes the folder that Claude Code works in.</summary>
public static class WorkStarter
{
    private const int MostFiles = 50_000;

    /// <summary>Where the owner's files usually are. Names only: nothing is opened to find one.</summary>
    internal static string? Find(string wish)
    {
        IEnumerable<(string Folder, int Depth)> places = AppPaths.Override is { } data ? [(Path.Combine(data, "files"), 3)]
            : [.. new[] { "desktop", "documents", "downloads" }.Select(Desktop.FolderPath).OfType<string>().Select(f => (f, 4)), (@"D:\", 0)];
        var files = places.Where(p => Directory.Exists(p.Folder)).SelectMany(p => new DirectoryInfo(p.Folder).EnumerateFiles("*", new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = p.Depth > 0,
            MaxRecursionDepth = p.Depth,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        }))
            .Take(MostFiles).Where(f => Work.Kinds.Contains(f.Extension) && !f.Name.StartsWith("~$", StringComparison.Ordinal))
            .Select(f => (f.FullName, f.LastWriteTimeUtc)).ToList();
        return Work.Pick(wish, files, Desktop.Windows().Select(w => w.Title));
    }

    /// <summary>A new folder with a copy of the file, and what Claude Code is asked to do.</summary>
    internal static string Fill(Permit permit, string wish, string? file, string root)
    {
        Policies.Check(permit, PolicyAction.StartWork);
        if (file is not null && new FileInfo(file).Length > Work.MostBytes) throw new IOException("The file is too big to copy.");
        var folder = Website.NewFolder(permit, root, Work.FolderName(wish));
        if (file is not null)
        {
            // Excel keeps a file open while it's in use, but lets others read it.
            using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var to = new FileStream(Path.Combine(folder, Path.GetFileName(file)), FileMode.CreateNew);
            from.CopyTo(to);
        }
        File.WriteAllText(Path.Combine(folder, "REQUEST.md"), Work.Request(wish, file is null ? null : Path.GetFileName(file)), new UTF8Encoding(false));
        return folder;
    }

    public static (bool Ok, string Message) Start(Permit permit, string folder)
    {
        Policies.Check(permit, PolicyAction.StartWork);
        if (ClaudeCodeAssistant.Find() is not { } claude) return (false, "Claude Code isn't installed on this PC.");
        return (true, "Opening Claude Code. It shows you a plan first, and I'll tell you when it's done. " + (FeatureBuilder.Open(permit, claude, folder, "Read REQUEST.md and do what it asks.")
            ? "If it asks whether you trust the folder, say “approve”. To answer it, say “choose option 2”, or “tell Claude Code” and your answer."
            : "Windows Terminal isn't installed, so please answer in that window with the keyboard."));
    }
}
