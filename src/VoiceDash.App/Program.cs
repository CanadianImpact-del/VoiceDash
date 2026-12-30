using Velopack;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        PatternLimit.Set(); // before anything uses a pattern
        if (args is [SpeechWorker.Argument]) return SpeechWorker.Run();

        // The installer starts VoiceDash with its own arguments to set up or clean up; Run then does that and exits.
        // An update that's been downloaded waits for its click, so it's never installed just because VoiceDash starts.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ =>
            {
                if (AppPaths.Override is null) new AutoStartManager(new RegistryRunKey(), Environment.ProcessPath!).DisableIfThisCopy();
            })
            .Run();

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
