using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Work in the browser and in other programs' windows: one thing after another, and off the UI thread, since it waits for windows to come to the front.</summary>
internal sealed class WindowWork(StopSwitch stop, Speaking speaking)
{
    /// <summary>What something returns that was still in line, or under way, when the owner pressed Stop.</summary>
    public static readonly (bool Ok, string Message) Stopped = (false, "");

    private Task _line = Task.CompletedTask;

    public Task<T> RunAsync<T>(Func<T> work)
    {
        var done = _line.ContinueWith(_ => work(), TaskScheduler.Default);
        _line = done.ContinueWith(_ => { }, TaskScheduler.Default);
        return done;
    }

    /// <summary>Does it and says the result. The next one in line waits for both.</summary>
    /// <param name="pageLoads">A page was opened just before this, so it gets a moment to load.</param>
    /// <returns>False when it was refused, so the steps after it must not run.</returns>
    public Task<bool> SayAsync(Func<(bool Ok, string Message)> action, bool pageLoads = false)
    {
        var pressed = stop.Token;
        var said = _line
            .ContinueWith(_ => { if (pageLoads) pressed.WaitHandle.WaitOne(2500); return pressed.IsCancellationRequested ? Stopped : action(); }, TaskScheduler.Default)
            .ContinueWith(done =>
            {
                if (done.IsCompletedSuccessfully && done.Result == Stopped) return false;
                if (done.IsCompletedSuccessfully) speaking.Reply(done.Result.Message, pressed);
                else if (done.Exception!.InnerException is InputRefusedException refused) { speaking.Reply(refused.Message, pressed); return false; }
                else { AppPaths.LogError("Browser action", done.Exception!); speaking.Reply("That didn't work in the browser.", pressed); }
                return true;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        _line = said;
        return said;
    }
}
