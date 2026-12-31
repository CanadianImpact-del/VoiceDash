using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>The owner's own folders, and what's new in Downloads.</summary>
internal sealed class Folders(IDesktop desktop, Speaking speaking) : IFeature
{
    public IReadOnlyList<Ability> Abilities =>
    [
        new("open_folder", (c, _, r) => speaking.Reply(desktop.OpenFolder(r.Permit, c.Target!).Message), (a, r) => desktop.OpenFolder(r.Permit, OurName(a.Target)).ForModel()),
        new(CommandKind.RecentDownloads, (_, _, _) => speaking.Reply(desktop.RecentDownloads().Message)),
    ];

    private static string OurName(string folder) => folder.ToLowerInvariant() switch
    {
        "download" => "downloads",
        "document" or "docs" => "documents",
        "picture" or "photos" => "pictures",
        "video" => "videos",
        var other => other,
    };
}
