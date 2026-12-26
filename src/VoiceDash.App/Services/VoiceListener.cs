using System.Globalization;
using System.Speech.Recognition;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

public sealed record Heard(string Text, float Confidence, bool FreeForm);

/// <summary>
/// Listens with the offline Windows recognizer. Commands use a fixed grammar built from the app list (fast, accurate);
/// "hey Claude ..." and push-to-talk use dictation for free-form questions.
/// </summary>
public sealed class VoiceListener : IDisposable
{
    private const float CommandThreshold = 0.6f;
    private const float DictationThreshold = 0.3f;

    private static readonly string[] LaunchVerbs = ["open", "launch", "start", "run"];
    private static readonly string[] CloseVerbs = ["close", "quit", "exit"];
    private static readonly string[] BuiltIns =
        ["show dashboard", "hide", "hide dashboard", "minimize", "new conversation", "start over"];
    private static readonly string[] YesNo =
        ["yes", "yeah", "yep", "yes please", "do it", "no", "nope", "cancel", "never mind"];

    private readonly SpeechRecognitionEngine _engine;
    private Grammar? _wakeCommands, _directCommands, _claude, _directDictation, _yesNo;
    private bool _running;

    public event Action<Heard>? HeardPhrase;
    /// <summary>The recognizer's best guess so far, while the user is still talking.</summary>
    public event Action<string>? Hypothesis;
    /// <summary>The user stopped talking but nothing usable was recognized.</summary>
    public event Action? Rejected;
    public event Action<int>? Level;
    public event Action<string>? Failed;

    public bool Paused { get; set; }
    public bool PushToTalkActive { get; private set; }
    public string CultureName => _engine.RecognizerInfo.Culture.Name;

    public VoiceListener()
    {
        var installed = SpeechRecognitionEngine.InstalledRecognizers();
        if (installed.Count == 0)
            throw new InvalidOperationException("Windows speech recognition isn't installed. Add an English speech pack in Settings > Time & language > Speech.");

        var info = installed.FirstOrDefault(r => r.Culture.Name == CultureInfo.CurrentCulture.Name)
                   ?? installed.FirstOrDefault(r => r.Culture.Name == "en-US")
                   ?? installed[0];
        _engine = new SpeechRecognitionEngine(info);
        _engine.SpeechRecognized += OnRecognized;
        _engine.SpeechHypothesized += (_, e) => { if (!Paused) Hypothesis?.Invoke(e.Result.Text); };
        _engine.SpeechRecognitionRejected += (_, _) => { if (!Paused) Rejected?.Invoke(); };
        _engine.AudioLevelUpdated += (_, e) => Level?.Invoke(e.AudioLevel);
    }

    /// <summary>Rebuilds the grammars from the current apps and wake word, then (re)starts listening.</summary>
    public void Configure(IEnumerable<AppEntry> apps, string wakeWord, bool wakeWordEnabled)
    {
        Stop();
        _engine.UnloadAllGrammars();

        var culture = _engine.RecognizerInfo.Culture;
        var phrases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            // Symbols like ++ or # can't be spoken; give such apps a plain alias ("notepad plus plus").
            foreach (var name in app.SpokenNames().Select(TextNormalizer.Normalize)
                         .Where(n => n.Length > 0 && n.All(c => char.IsLetterOrDigit(c) || c is ' ' or '\'')))
            {
                foreach (var verb in LaunchVerbs.Concat(CloseVerbs)) phrases.Add($"{verb} {name}");
            }
        }
        foreach (var b in BuiltIns) phrases.Add(b);

        var commands = new Choices(phrases.ToArray());
        var wake = TextNormalizer.Normalize(wakeWord);

        _wakeCommands = Make("wake", culture, gb => { gb.Append(wake); gb.Append(commands); });
        _wakeCommands.Enabled = wakeWordEnabled;

        _claude = Make("claude", culture, gb => { gb.Append(new Choices("hey claude", "okay claude", "claude")); gb.AppendDictation(); });
        _claude.Enabled = wakeWordEnabled;

        _directCommands = Make("direct", culture, gb => gb.Append(commands));
        _directCommands.Enabled = false;

        _directDictation = Make("dictation", culture, gb => gb.AppendDictation());
        _directDictation.Enabled = false;
        _directDictation.Weight = 0.3f; // prefer the command grammar when both fit

        _yesNo = Make("yesno", culture, gb => gb.Append(new Choices(YesNo)));
        _yesNo.Enabled = false;

        foreach (var g in new[] { _wakeCommands, _claude, _directCommands, _directDictation, _yesNo })
            _engine.LoadGrammar(g);

        Start();
    }

    public void SetPushToTalk(bool on)
    {
        PushToTalkActive = on;
        if (_directCommands is not null) _directCommands.Enabled = on;
        if (_directDictation is not null) _directDictation.Enabled = on;
    }

    public void SetAwaitingConfirmation(bool on)
    {
        if (_yesNo is not null) _yesNo.Enabled = on;
    }

    private static Grammar Make(string name, CultureInfo culture, Action<GrammarBuilder> build)
    {
        var gb = new GrammarBuilder { Culture = culture };
        build(gb);
        return new Grammar(gb) { Name = name };
    }

    private void Start()
    {
        if (_running) return;
        try
        {
            _engine.SetInputToDefaultAudioDevice();
            _engine.RecognizeAsync(RecognizeMode.Multiple);
            _running = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppPaths.LogError("Starting the microphone", ex);
            Failed?.Invoke("No microphone found. Plug one in, then reopen VoiceDash. You can still type commands.");
        }
    }

    private void Stop()
    {
        if (!_running) return;
        _engine.RecognizeAsyncCancel();
        _running = false;
    }

    private void OnRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (Paused) return; // don't hear our own voice
        var freeForm = e.Result.Grammar.Name is "claude" or "dictation";
        var threshold = freeForm ? DictationThreshold : CommandThreshold;
        if (e.Result.Confidence < threshold) { Rejected?.Invoke(); return; }
        HeardPhrase?.Invoke(new Heard(e.Result.Text, e.Result.Confidence, freeForm));
    }

    public void Dispose()
    {
        Stop();
        _engine.Dispose();
    }
}
