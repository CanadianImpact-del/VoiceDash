using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Show the dashboard" and "hide the dashboard".</summary>
internal sealed class ShowAndHide(Speaking speaking) : IFeature
{
    public event Action? Show;
    public event Action? Hide;

    public IReadOnlyList<Ability> Abilities =>
    [
        new(CommandKind.ShowDashboard, (_, _, _) => { Show?.Invoke(); speaking.Reply("Here's your dashboard."); }),
        new(CommandKind.HideDashboard, (_, _, _) => { Hide?.Invoke(); speaking.Reply("Hiding the dashboard. I'm still listening."); }),
    ];
}
