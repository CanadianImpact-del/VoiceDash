using System.Diagnostics;
using System.IO;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>For the buttons in VoiceDash that open something outside it. The rules are asked about that like about anything else.</summary>
internal sealed class Opener(WhoAsks who, IDesktop desktop, Speaking speaking)
{
    public void Open(PolicyRequest request, Action<Permit> open)
    {
        try { open(Ruling.On(request).Permit); }
        catch (InputRefusedException refused) { speaking.Reply(refused.Message); }
        catch (Exception ex) { AppPaths.LogError("Opening something from a page", ex); speaking.Reply("I couldn't open that."); }
    }

    /// <summary>One of VoiceDash's own folders, from its page.</summary>
    public void Folder(string path) => Open(new(PolicyAction.OpenFolder, who.AtTheScreen), permit => OpenFolder(permit, path));

    private static void OpenFolder(Permit permit, string path)
    {
        Policies.Check(permit, PolicyAction.OpenFolder);
        Processes.Start(permit, new ProcessStartInfo(Directory.CreateDirectory(path).FullName) { UseShellExecute = true });
    }

    /// <summary>A build, pull request or headline in the brief. The addresses came from GitHub and CBC, so only pages there are opened.</summary>
    public void Link(string link)
    {
        if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && (uri is { Scheme: "https", Host: "github.com" } || NewsFeed.IsArticle(uri)))
            Page(uri);
    }

    /// <summary>The page that a card on the dashboard is about.</summary>
    public void Page(Uri address) => Open(new(PolicyAction.OpenWebsite, who.AtTheScreen), permit => desktop.Open(permit, address, null));

    public void SoundSettings() => WindowsSettings("sound");
    public void MicrophoneSettings() => WindowsSettings("privacy-microphone");

    private void WindowsSettings(string page) => Open(new(PolicyAction.Launch, who.Owner, App: "ms-settings:"), permit =>
    {
        Policies.Check(permit, PolicyAction.Launch);
        Processes.Start(permit, new ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true });
    });
}
