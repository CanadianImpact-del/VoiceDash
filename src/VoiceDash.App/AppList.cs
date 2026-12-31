using System.Collections.ObjectModel;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The apps on the dashboard, which the owner put there.</summary>
internal sealed class AppList(IPrograms programs, Speaking speaking) : Observable
{
    private readonly AppConfigStore _store = new(AppPaths.Apps);
    private AppMatcher _matcher = new([]);

    public ObservableCollection<AppTile> Tiles { get; } = [];
    /// <summary>How many of them are.</summary>
    public int Running => Tiles.Count(t => t.IsRunning);
    public List<AppEntry> All { get; private set; } = [];

    /// <summary>The app that's meant by a name as spoken.</summary>
    public MatchResult Match(string spoken) => _matcher.Match(spoken);

    public void Load()
    {
        var result = _store.Load();
        var apps = result.Apps.ToList();
        if (result.Status == LoadStatus.Missing)
        {
            apps = DefaultApps.Create();
            _store.Save(apps);
        }
        else if (result.Status == LoadStatus.Corrupt)
        {
            speaking.Reply($"Your app list was damaged, so I started a fresh one. The old file is saved as {Path.GetFileName(result.BackupPath)}.", speak: false);
            apps = DefaultApps.Create();
            _store.Save(apps);
        }
        Set(apps);
    }

    private void Set(List<AppEntry> apps)
    {
        All = apps;
        _matcher = new AppMatcher(apps);
        Tiles.Clear();
        foreach (var app in apps) Tiles.Add(new AppTile(app));
        RefreshRunning();
    }

    public void Add(AppEntry app)
    {
        var apps = All.Append(app).ToList();
        _store.Save(apps);
        Set(apps);
        var conflicts = AppConfigStore.FindConflicts(apps).Where(c => c.Apps.Contains(app)).ToList();
        if (conflicts.Count > 0)
            speaking.Reply($"Added {app.Name}. Heads up: “{conflicts[0].Phrase}” now matches more than one app, so I'll ask which you mean.", speak: false);
    }

    public void Remove(AppEntry app)
    {
        var apps = All.Where(a => a != app).ToList();
        _store.Save(apps);
        Set(apps);
    }

    public void RefreshRunning()
    {
        foreach (var tile in Tiles)
        {
            try { tile.IsRunning = programs.IsRunning(tile.Entry); }
            catch (InvalidOperationException) { tile.IsRunning = false; }
        }
        Raise(nameof(Running));
    }
}
