using Microsoft.Win32;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>The rules in force: what the user chose, with the organization's policy from the registry on top.</summary>
public static class Policies
{
    private static volatile PolicyRules _current = PolicyRules.From(new UserChoices());
    public static PolicyRules Current => _current;

    /// <summary>Where the policy is read from. Tests replace it.</summary>
    public static Func<IPolicySource> Source { get; set; } = () => new RegistryPolicy();

    public static void Refresh(AppSettings s) => _current = PolicyRules.From(s.Choices, Source());

    /// <summary>Changes whenever the organization's policy does.</summary>
    public static string Fingerprint()
    {
        var source = Source();
        static string Try(Func<object?> read) { try { return read()?.ToString() ?? "-"; } catch (Exception ex) { return ex.GetType().Name; } }
        return string.Join('\n', PolicyRules.Values.Select(v => Try(() => source.Value(v)))
            .Concat(PolicyRules.Lists.Select(l => Try(() => source.List(l) is { } list ? string.Join('|', list) : null))));
    }

    /// <summary>Asks the policy about an app or a site, at the point where it would be opened. Null when it may.</summary>
    public static string? AppProblem(string key) => Problem(new PolicyRequest(PolicyAction.Launch, Anybody, App: key));
    public static string? SiteProblem(Uri address) => Problem(new PolicyRequest(PolicyAction.OpenWebsite, Anybody, Site: address));

    /// <summary>Whoever it was has been decided on by then. This is only about the app or the site.</summary>
    private static Asker Anybody => new(CommandSource.Voice, Current, FollowUp: false, Unattended: false, Untrusted: false);

    private static string? Problem(PolicyRequest request) => ActionPolicy.Decide(request) is { Decision: PolicyDecision.Block } no ? no.Reason : null;
}

/// <summary>HKLM\Software\Policies\VoiceDash, which only administrators can write to.</summary>
public sealed class RegistryPolicy : IPolicySource
{
    private const string Root = @"Software\Policies\VoiceDash";

    private static RegistryKey? Open(string path)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return machine.OpenSubKey(path);
    }

    public object? Value(string name)
    {
        using var key = Open(Root);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    public IReadOnlyList<object?>? List(string name)
    {
        using var key = Open(Root + "\\" + name);
        return key?.GetValueNames().Order(StringComparer.Ordinal).Select(v => key.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames)).ToList();
    }
}
