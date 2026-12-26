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

    [Theory]
    [InlineData("spotify")]
    [InlineData("SPOTIFY")]
    [InlineData("Spotify!")]
    [InlineData("music")]
    public void Exact_name_or_alias(string spoken) => AssertFound(spoken, Spotify);

    [Theory]
    [InlineData("vs code")]
    [InlineData("vscode")]
    [InlineData("v s code")]
    public void Spaces_are_ignored_for_exact_matches(string spoken) => AssertFound(spoken, VsCode);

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

    [Theory]
    [InlineData("spotfy")]   // one letter dropped
    [InlineData("spotty fy")] // recognizer split the word
    [InlineData("crome")]
    public void Small_mishearings_still_match(string spoken)
    {
        var result = _matcher.Match(spoken);
        Assert.Equal(MatchStatus.Found, result.Status);
    }

    [Theory]
    [InlineData("photoshop")]
    [InlineData("xyz")]
    [InlineData("cod")]      // too short to fuzz: must not become "code"
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void Unknown_or_too_short_is_not_found(string? spoken)
    {
        Assert.Equal(MatchStatus.NotFound, _matcher.Match(spoken).Status);
    }

    [Fact]
    public void Empty_app_list_finds_nothing() =>
        Assert.Equal(MatchStatus.NotFound, new AppMatcher([]).Match("spotify").Status);

    [Fact]
    public void Same_alias_on_two_apps_is_ambiguous()
    {
        var a = new AppEntry("Spotify", "a.exe", ["music"]);
        var b = new AppEntry("iTunes", "b.exe", ["music"]);
        var result = new AppMatcher([a, b]).Match("music");
        Assert.Equal(MatchStatus.Ambiguous, result.Status);
    }

    [Fact]
    public void Blank_aliases_are_ignored()
    {
        var app = new AppEntry("Steam", "steam.exe", ["", "  "]);
        var result = new AppMatcher([app, Spotify]).Match("steam");
        Assert.Equal(app, result.App);
    }

    [Fact]
    public void Apps_with_very_short_names_do_not_break_fuzzy_matching()
    {
        var go = new AppEntry("Go", "go.exe");
        var result = new AppMatcher([go, Spotify]).Match("spotfy");
        Assert.Equal(Spotify, result.App);
    }

    [Fact]
    public void Null_app_list_throws() =>
        Assert.Throws<ArgumentNullException>(() => new AppMatcher(null!));

    private void AssertFound(string spoken, AppEntry expected)
    {
        var result = _matcher.Match(spoken);
        Assert.Equal(MatchStatus.Found, result.Status);
        Assert.Equal(expected, result.App);
    }
}
