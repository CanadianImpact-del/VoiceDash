using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Emergency stop. When the owner presses it, nothing that was still to come is done or said.</summary>
internal sealed class StopSwitch(Speaking speaking)
{
    private CancellationTokenSource _stop = new();

    /// <summary>Cancelled when it's pressed. Ask for this before waiting for anything: afterwards it's the one for the next phrase.</summary>
    public CancellationToken Token => _stop.Token;

    public void Press()
    {
        _stop.Cancel();
        _stop = new CancellationTokenSource();
    }

    /// <summary>
    /// Waits for something that has to come first. When the owner presses Stop meanwhile this throws, so that nothing after it is done or said.
    /// (Asking for the token after waiting is too late: then it's the one for the next phrase.)
    /// </summary>
    public async Task<T> UnlessPressed<T>(Task<T> first)
    {
        var stop = Token;
        var result = await first.WaitAsync(stop);
        stop.ThrowIfCancellationRequested(); // it was there just before
        return result;
    }

    /// <summary>For an answer that has to be looked up.</summary>
    public async Task TellAsync(Task<string> answer) => speaking.Reply(await UnlessPressed(answer));

    /// <summary>For work on a phrase that nobody waits for: when it fails the user is told, instead of hearing nothing.</summary>
    public async void Unwaited(Task work)
    {
        var stop = Token;
        try { await work; }
        catch (Exception) when (stop.IsCancellationRequested) { }
        catch (InputRefusedException refused) { speaking.Reply(refused.Message); }
        catch (Exception ex) { speaking.DidntWork("Answering", ex); }
    }
}
