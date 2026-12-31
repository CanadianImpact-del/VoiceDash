using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>
/// Work in the browser and in other programs' windows: one thing after another, and off the UI thread, since it waits for windows to come to the
/// front. What needs a page that was only just opened gives it a moment to load, whoever opened it.
/// </summary>
internal sealed class WindowWork(StopSwitch stop, Speaking speaking, TimeProvider clock)
{
    private static readonly TimeSpan PageLoads = TimeSpan.FromSeconds(2.5);

    private Task _line = Task.CompletedTask;
    private DateTimeOffset _pageOpened = DateTimeOffset.MinValue;

    /// <summary>From within the work that did it.</summary>
    public void PageOpened() => _pageOpened = clock.GetUtcNow();

    /// <summary>For whoever says the result, such as a model. A refusal comes back as an <see cref="InputRefusedException"/>.</summary>
    /// <param name="onPage">It needs the page that's open. While that loads, Emergency stop ends this with an <see cref="OperationCanceledException"/>.</param>
    public Task<T> RunAsync<T>(Func<T> work, bool onPage = false) => InLine(NextAsync(_line, work, onPage, stop.Token));

    private async Task<T> NextAsync<T>(Task before, Func<T> work, bool onPage, CancellationToken pressed)
    {
        await before;
        var open = clock.GetUtcNow() - _pageOpened;
        if (onPage && open >= TimeSpan.Zero && open < PageLoads) await Task.Delay(PageLoads - open, clock, pressed);
        return await Task.Run(work);
    }

    /// <summary>What comes after it waits for it, whatever becomes of it.</summary>
    private Task<T> InLine<T>(Task<T> work)
    {
        _line = work.ContinueWith(_ => { }, TaskScheduler.Default);
        return work;
    }

    /// <summary>Does it and says the result. The next one in line waits for both.</summary>
    /// <returns>False when it was refused, so the steps after it must not run.</returns>
    public Task<bool> SayAsync(Func<(bool Ok, string Message)> work, bool onPage = false)
    {
        var pressed = stop.Token;
        return InLine(SaidAsync(RunAsync(() => { pressed.ThrowIfCancellationRequested(); return work(); }, onPage), pressed));
    }

    private async Task<bool> SaidAsync(Task<(bool Ok, string Message)> work, CancellationToken pressed)
    {
        try { speaking.Reply((await work).Message, pressed); return true; }
        catch (OperationCanceledException) when (pressed.IsCancellationRequested) { return false; } // it hadn't begun, so there's nothing to say
        catch (InputRefusedException refused)
        {
            if (!pressed.IsCancellationRequested) speaking.Reply(refused.Message); // Stop has been answered already
            return false;
        }
        catch (Exception problem)
        {
            AppPaths.LogError("Browser action", problem);
            speaking.Reply("That didn't work in the browser.", pressed);
            return true;
        }
    }
}
