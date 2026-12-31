using System.Reflection;
using Velopack;
using Velopack.Sources;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Which VoiceDash this is, from the Git tag it was built at.</summary>
public static class AppVersion
{
    /// <summary>"1.2.0" for a release, "1.2.0+5.g1a2b3c4" for five commits later, "0.0.0+1a2b3c4" before the first tag.</summary>
    public static string Current { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
}

/// <summary>A published version that can be installed. The rest is the installer's own business.</summary>
public sealed record PublishedVersion(string Version, object? Package = null);

/// <summary>Updating a copy that was installed, from the published releases. A copy built from source uses <see cref="FeatureBuilder"/>.</summary>
public interface IUpdates
{
    bool IsInstalled { get; }
    /// <summary>The newest version if it's newer than this one, or the last one before this. Null when there's none.</summary>
    Task<PublishedVersion?> FindAsync(bool previous);
    /// <summary>Downloads it and checks it against the hash in the release.</summary>
    Task DownloadAsync(Permit permit, PublishedVersion version);
    /// <summary>Has it installed once VoiceDash has quit, which has to happen within a minute, and starts it.</summary>
    void InstallAfterExit(Permit permit, PublishedVersion version);
}

public sealed class PublishedReleases : IUpdates
{
    private const string Repository = "https://github.com/CanadianImpact-del/VoiceDash";

    private readonly Lazy<Manager> _manager = new(() => new Manager(Source()));

    private sealed class Manager(IUpdateSource source) : UpdateManager(source)
    {
        /// <summary>Every published version of this app, not only the newest.</summary>
        public async Task<IEnumerable<VelopackAsset>> AllAsync() =>
            (await Source.GetReleaseFeed(Log, AppId, Channel)).Assets.Where(a => a.Type == VelopackAssetType.Full && a.PackageId == AppId);
    }

    /// <summary>GitHub's published releases; drafts and pre-releases don't count. A test run can use a folder instead.</summary>
    private static IUpdateSource Source() =>
        AppPaths.Override is not null && Environment.GetEnvironmentVariable("VOICEDASH_UPDATES") is { Length: > 0 } folder
            ? new SimpleFileSource(new DirectoryInfo(folder))
            : new GithubSource(Repository, accessToken: null, prerelease: false);

    public bool IsInstalled => _manager.Value.IsInstalled;

    public async Task<PublishedVersion?> FindAsync(bool previous)
    {
        var manager = _manager.Value;
        if (!previous) return await manager.CheckForUpdatesAsync() is { } update ? new(update.TargetFullRelease.Version.ToString(), update) : null;

        return (await manager.AllAsync()).Where(a => a.Version < manager.CurrentVersion).MaxBy(a => a.Version) is { } older ? new(older.Version.ToString(), new UpdateInfo(older, isDowngrade: true)) : null;
    }

    public Task DownloadAsync(Permit permit, PublishedVersion version)
    {
        Policies.Check(permit, PolicyAction.UpdateSelf);
        return _manager.Value.DownloadUpdatesAsync((UpdateInfo)version.Package!);
    }

    public void InstallAfterExit(Permit permit, PublishedVersion version)
    {
        Policies.Check(permit, PolicyAction.UpdateSelf);
        _manager.Value.WaitExitThenApplyUpdates(((UpdateInfo)version.Package!).TargetFullRelease, silent: false, restart: true);
    }
}
