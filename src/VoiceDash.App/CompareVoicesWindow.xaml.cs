using System.Windows;
using System.Windows.Controls;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>One of the voices compared, behind a letter until the names are shown.</summary>
public sealed class HiddenVoice(string voice, char letter) : Observable
{
    private readonly List<VoiceMeasure> _measures = [];
    private bool _shown;
    private long? _memory;

    public string Voice => voice;
    public string Label => $"Play voice {letter}";
    public string Details
    {
        get
        {
            if (!_shown) return _measures.Count == 0 ? "" : "heard";
            if (_measures.Count == 0) return voice;
            return $"{voice}. First sound after {_measures.Average(m => m.FirstSound.TotalSeconds):0.0} s, " +
                $"{_measures.Sum(m => m.Length.TotalSeconds) / _measures.Sum(m => m.Made.TotalSeconds):0.0} times as fast as it speaks" +
                (_memory is { } bytes ? $", {bytes / 1_000_000} MB of memory." : ".");
        }
    }

    public void Add(VoiceMeasure measure, long? memory) { _measures.Add(measure); _memory = memory ?? _memory; Raise(nameof(Details)); }
    public void Show() { _shown = true; Raise(nameof(Details)); }
}

/// <summary>Plays the same replies in three voices without saying which is which, so the choice is made by ear.</summary>
public partial class CompareVoicesWindow : Window
{
    internal static readonly string[] Replies =
    [
        "Opening Notepad.",
        "It's 2:30 PM.",
        "In Toronto it's -2 degrees and cloudy, feeling like -8. Today's high is 1°C, with a 45% chance of snow.",
        "Okay, 4 PM tomorrow: call Sam.",
        "The moon is about 384,400 km away. Light needs a little over a second to get there.",
        "I couldn't find that app on your dashboard. Want me to look for it online?",
        "A grouper is a stout, big mouthed, patient fish that spends much of its life near the reef.",
        "You have 3 reminders. The next one is at 9:15 AM, about the dentist.",
    ];

    private readonly ISpeaker _speaker;
    private readonly string? _current;
    private readonly CancellationTokenSource _closed = new();
    private bool _started;

    /// <summary>The voice to use from now on. Null: keep the one there is.</summary>
    public string? Picked { get; private set; }

    public CompareVoicesWindow(ISpeaker speaker, string? current)
    {
        InitializeComponent();
        (_speaker, _current) = (speaker, current);
        PiperBox.ItemsSource = NaturalVoice.Available.Select(v => v.Name).ToList();
        PiperBox.SelectedItem = NaturalVoice.Find(current)?.Name ?? NaturalVoice.Default.Name;
        foreach (var (box, engine) in new[] { (PocketBox, LocalSpeech.Pocket), (KokoroBox, LocalSpeech.Kokoro) })
        {
            box.ItemsSource = LocalVoice.All.Where(v => v.Engine == engine).Select(v => v.Name).ToList();
            box.SelectedItem = LocalVoice.Find(current) is { } mine && mine.Engine == engine ? mine.Name : box.Items[0];
        }
        ReplyBox.ItemsSource = Replies;
        ReplyBox.SelectedIndex = 2;
        Closed += (_, _) => { _closed.Cancel(); if (_started) _speaker.EndCompare(Picked ?? _current); };
    }

    private string[] Chosen => [.. new[] { PiperBox, PocketBox, KokoroBox }.Select(b => (string)b.SelectedItem)];

    private void Choice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (KokoroBox.SelectedItem is null || PocketBox.SelectedItem is null) return;
        long missing = Chosen.Sum(v => LocalVoice.Find(v) is { } local ? LocalSpeechEngine.Missing(local) : PiperVoice.IsDownloaded(NaturalVoice.Find(v)!) ? 0 : 80_000_000);
        Size.Text = missing == 0 ? "All three are on this PC already." : $"This downloads about {missing / 1_000_000} MB once.";
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        Start.IsEnabled = false;
        _started = true;
        try
        {
            foreach (var voice in Chosen)
            {
                Size.Text = "Getting the voices ready. This can take a few minutes the first time…";
                await _speaker.PrepareToCompareAsync(voice, _closed.Token);
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            AppPaths.LogError("Getting voices ready to compare", ex);
            Size.Text = ex is PiperSetupException ? ex.Message : "One of the voices couldn't be set up. Check your internet connection and try again.";
            Start.IsEnabled = true;
            return;
        }
        var order = Chosen.OrderBy(_ => Random.Shared.Next()).ToArray();
        Rows.ItemsSource = order.Select((v, i) => new HiddenVoice(v, (char)('A' + i))).ToList();
        Setup.Visibility = Visibility.Collapsed;
        Listen.Visibility = Visibility.Visible;
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        var row = (HiddenVoice)((FrameworkElement)sender).DataContext;
        _speaker.StopAll();
        Status.Text = "";
        if (await _speaker.PlayAsync(row.Voice, ReplyBox.Text) is { } measure) row.Add(measure, _speaker.Usage(row.Voice)?.Memory);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _speaker.StopAll();

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in Rows.Items.OfType<HiddenVoice>()) row.Show();
        Reveal.IsEnabled = false;
    }

    private void Use_Click(object sender, RoutedEventArgs e)
    {
        Picked = ((HiddenVoice)((FrameworkElement)sender).DataContext).Voice;
        Close();
    }
}
