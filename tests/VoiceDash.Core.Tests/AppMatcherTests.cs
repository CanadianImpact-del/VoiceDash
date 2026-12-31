using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class AppMatcherTests
{
    private static readonly AppEntry Chrome = new("Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", ["browser"]);
    private static readonly AppEntry Spotify = new("Spotify", @"C:\Users\me\AppData\Roaming\Spotify\Spotify.exe", ["music"]);
    private static readonly AppEntry VsCode = new("Visual Studio Code", @"C:\code.exe", ["VSCode", "code"]);
    private static readonly AppEntry VisualStudio = new("Visual Studio 2022", @"C:\devenv.exe");
    private static readonly AppEntry Notepad = new("Notepad", @"C:\Windows\notepad.exe");
    private static readonly AppEntry NotepadPlus = new("Notepad++", @"C:\notepad++.exe");

    private readonly AppMatcher _matcher = new([Chrome, Spotify, VsCode, VisualStudio, Notepad, NotepadPlus]);

    [Fact]
    public void Exact_name_or_alias() => Each(["SPOTIFY", "music"], spoken => AssertFound(spoken, Spotify));

    [Fact]
    public void Spaces_are_ignored_for_exact_matches() => Each(["vs code", "vscode"], spoken => AssertFound(spoken, VsCode));

    [Fact]
    public void One_word_of_a_long_name() => AssertFound("chrome", Chrome);

    [Fact]
    public void Notepad_and_notepad_plus_plus_stay_separate()
    {
        AssertFound("notepad", Notepad);
        AssertFound("notepad++", NotepadPlus);
    }

    [Fact]
    public void Shared_word_is_ambiguous_not_a_guess()
    {
        var result = _matcher.Match("visual studio");
        Assert.Equal(MatchStatus.Ambiguous, result.Status);
        Assert.Null(result.App);
        Assert.Equal(2, result.Candidates.Count);
    }

    [Fact]
    public void Small_mishearings_still_match() => Each(
    [
        "spotty fy", // recognizer split the word
        "crome"
    ], spoken =>
    {
        var result = _matcher.Match(spoken);
        Assert.Equal(MatchStatus.Found, result.Status);
    });

    [Fact]
    public void Unknown_or_too_short_is_not_found() => Each<string?>(["photoshop", null], spoken =>
    {
        Assert.Equal(MatchStatus.NotFound, _matcher.Match(spoken).Status);
    });

    private void AssertFound(string spoken, AppEntry expected)
    {
        var result = _matcher.Match(spoken);
        Assert.Equal(MatchStatus.Found, result.Status);
        Assert.Equal(expected, result.App);
    }
}
