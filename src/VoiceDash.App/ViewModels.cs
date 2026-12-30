using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public enum Who { You, VoiceDash, Claude }

public sealed class LogEntry : Observable
{
    private string _text;
    private bool _pending;
    private bool _awaitingAnswer, _awaitingClick;
    private string? _answer;

    public LogEntry(Who who, string text, bool spoken)
    {
        Who = who;
        _text = text;
        Spoken = spoken;
        Time = DateTime.Now.ToString("t");
    }

    public Who Who { get; }
    public bool IsYou => Who == Who.You;
    public bool IsClaude => Who == Who.Claude;
    public string Badge => Who == Who.Claude ? "C" : "VD";
    public string Time { get; }
    public bool Spoken { get; }
    public string Meta => $"{(Spoken ? "Spoken aloud" : "Text only")}{(IsClaude ? " · Claude" : "")} · {Time}";

    public string Text { get => _text; set => Set(ref _text, value); }
    public bool IsPending { get => _pending; set => Set(ref _pending, value); }

    /// <summary>The app this yes/no card is about.</summary>
    public AppEntry? ConfirmFor { get; init; }
    /// <summary>For a card that only a click can answer.</summary>
    public ApprovalTicket? Ticket { get; init; }
    public bool AwaitingClick { get => _awaitingClick; set => Set(ref _awaitingClick, value); }
    public bool AwaitingAnswer { get => _awaitingAnswer; set => Set(ref _awaitingAnswer, value); }
    public string? Answer { get => _answer; set { if (Set(ref _answer, value)) Raise(nameof(HasAnswer)); } }
    public bool HasAnswer => _answer is not null;

    /// <summary>An answer that's still coming, or a card with buttons that nobody has pressed.</summary>
    public bool IsOpen => IsPending || AwaitingAnswer || AwaitingClick;
}

/// <summary>The conversation on the dashboard. Every line takes memory for as long as it's there, so only the latest ones stay.</summary>
public sealed class LogLines : ObservableCollection<LogEntry>
{
    public const int Most = 300;

    protected override void InsertItem(int index, LogEntry item)
    {
        base.InsertItem(index, item);
        if (Count > Most && this.FirstOrDefault(e => !e.IsOpen) is { } oldest) Remove(oldest);
    }
}

public sealed class AppTile : Observable
{
    private bool _running;

    public AppTile(AppEntry entry)
    {
        Entry = entry;
        Icon = IconFor(entry.Path);
        var first = TextNormalizer.Normalize(entry.Name);
        Letter = first.Length == 0 ? "?" : char.ToUpperInvariant(first[0]).ToString();
        var say = TextNormalizer.Normalize(entry.Aliases?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) ?? entry.Name);
        Say = $"Say “open {say}”";
    }

    public AppEntry Entry { get; }
    public string Name => Entry.Name;
    public string Say { get; }
    public string Letter { get; }
    public ImageSource? Icon { get; }
    public bool HasIcon => Icon is not null;
    public bool IsRunning { get => _running; set => Set(ref _running, value); }

    private static ImageSource? IconFor(string rawPath)
    {
        try
        {
            var path = Launcher.Resolve(rawPath);
            if (!Path.IsPathRooted(path))
            {
                // notepad.exe, calc.exe...: look where Windows keeps them.
                path = new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) }
                    .Select(d => Path.Combine(d, path)).FirstOrDefault(File.Exists) ?? path;
            }
            if (!File.Exists(path)) return null;

            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }
}
