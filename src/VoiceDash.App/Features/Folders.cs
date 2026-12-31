using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>The owner's own folders, and what's new in Downloads.</summary>
internal sealed class Folders(IDesktop desktop, Speaking speaking) : ICommandHandler, IToolHandler
{
    public IReadOnlyList<CommandKind> Kinds { get; } = [CommandKind.OpenFolder, CommandKind.RecentDownloads];

    public IReadOnlyList<string> Tools { get; } = ["open_folder"];

    public Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling)
    {
        speaking.Reply((command.Kind == CommandKind.OpenFolder ? desktop.OpenFolder(ruling.Permit, command.Target!) : desktop.RecentDownloads()).Message);
        return Task.FromResult(true);
    }

    public Task<ToolOutcome> RunAsync(ToolRequest request, Ruling ruling) => Task.FromResult(desktop.OpenFolder(ruling.Permit, request.Action.Target.ToLowerInvariant() switch
    {
        "download" => "downloads",
        "document" or "docs" => "documents",
        "picture" or "photos" => "pictures",
        "video" => "videos",
        var folder => folder,
    }).ForModel());
}
