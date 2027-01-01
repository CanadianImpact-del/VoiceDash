using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The two models that turn speech into words: a quick one to begin with, and a more accurate one where there's room for it.</summary>
internal sealed class SpeechModels(ITranscriber transcriber, Dispatcher ui, History history, Speaking speaking)
{
    private bool _madeRoom; // for the local model
    private Task _accurate = Task.CompletedTask;

    private static bool LocalModelOn => Policies.Current.LocalModel;

    /// <summary>Is there time for guesses while somebody talks?</summary>
    public bool Fast => transcriber.Fast;

    /// <summary>Loads the quick one, and downloads it the first time.</summary>
    public async Task LoadAsync()
    {
        if (transcriber.Ready) return; // it's tried again because something after this went wrong
        if (await Task.Run(() => transcriber.InitializeAsync(Tell("Downloading the speech model (about 150 MB, one time). Voice commands start when it's ready; typing works now."), CancellationToken.None)))
            Downloaded("Speech model ready.");
    }

    /// <summary>The first words take longer otherwise. It also finds out how fast this PC is, which the rest depends on.</summary>
    public async Task WarmUpAsync()
    {
        try { await Task.Run(() => transcriber.WarmUpAsync(CancellationToken.None)); }
        catch (Exception ex) { AppPaths.LogError("Trying out the speech model", ex); } // native code
    }

    /// <summary>The local model and the accurate speech model don't both fit on a small graphics card, so only one is loaded.</summary>
    public async Task LoadAccurateAsync()
    {
        if (LocalModelOn) _madeRoom = true; // loaded if the local model is turned off later
        else await LoadAccurateNextAsync();
    }

    /// <summary>The same, after the settings were changed.</summary>
    public async Task ShareGraphicsMemoryAsync()
    {
        if (!transcriber.Ready || LocalModelOn == _madeRoom) return;
        _madeRoom = LocalModelOn;
        if (!LocalModelOn) { await LoadAccurateNextAsync(); return; }
        try { await Task.Run(transcriber.UnloadAccurateAsync); }
        catch (Exception ex) { AppPaths.LogError("Unloading the accurate speech model", ex); }
    }

    private Task LoadAccurateNextAsync() => _accurate = LoadAccurateAfterAsync(_accurate);

    private async Task LoadAccurateAfterAsync(Task earlier)
    {
        await earlier; // never two loads at once
        if (LocalModelOn || transcriber.AccurateReady) return;
        try
        {
            bool downloaded = await Task.Run(() => transcriber.LoadAccurateAsync(
                Tell("Downloading the more accurate speech model (about 515 MB, one time). Voice works meanwhile with the quicker one."), CancellationToken.None));
            if (LocalModelOn) { await Task.Run(transcriber.UnloadAccurateAsync); return; } // turned on while this was loading
            if (downloaded) Downloaded(transcriber.AccurateReady ? "The more accurate speech model is ready." : "The more accurate speech model is too slow on this PC, so I'm using the quicker one.");
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Loading the accurate speech model", ex);
            speaking.Show("I couldn't load the more accurate speech model, so I'm using the quicker one. Restart VoiceDash to try again.");
        }
    }

    private Action Tell(string text) => () => ui.BeginInvoke(() => speaking.Show(text));

    private void Downloaded(string text)
    {
        history.Job(null, JobKind.Download, ok: true);
        speaking.Show(text);
    }

    // ---------- using them ----------

    /// <param name="hint">Words that are likely, and how they're written.</param>
    /// <returns>Null when there were none, or it failed.</returns>
    public Task<string?> WordsAsync(byte[] wav, string hint) => TryAsync("Transcribing speech", () => transcriber.TranscribeAsync(wav, hint, CancellationToken.None));

    /// <summary>A quick guess, while somebody is still talking.</summary>
    public Task<string?> GuessAsync(byte[] wav, string hint) => TryAsync("Previewing speech", () => transcriber.PreviewAsync(wav, hint, CancellationToken.None));

    private static async Task<string?> TryAsync(string what, Func<Task<string?>> work)
    {
        try { return await Task.Run(work); }
        catch (Exception ex) { AppPaths.LogError(what, ex); return null; } // native code
    }
}
