using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SpotifyTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Theory]
    [InlineData("Dwayne, open Spotify and play my latest playlist.")] // the request as spoken
    [InlineData("play my latest playlist")]
    [InlineData("play the last playlist I played on Spotify")]
    [InlineData("can you play my most recent playlist please")]
    [InlineData("play my playlist")]
    public void Latest_playlist(string text) =>
        Assert.Equal(new VoiceCommand(CommandKind.Spotify, "playlist"), Assert.Single(Parser.ParseAll(text)));

    [Theory]
    [InlineData("play my workout playlist", "workout")]
    [InlineData("Dwayne, open Spotify and play my workout playlist", "workout")]
    [InlineData("put on the Discover Weekly playlist on Spotify", "discover weekly")]
    [InlineData("play my salt and pepper playlist", "salt and pepper")]
    [InlineData("play the playlist called road trip", "road trip")]
    public void Named_playlist(string text, string name) =>
        Assert.Equal(new VoiceCommand(CommandKind.Spotify, "playlist", name), Assert.Single(Parser.ParseAll(text)));

    [Theory]
    [InlineData("pause", "pause")]
    [InlineData("Dwayne, pause the music.", "pause")]
    [InlineData("stop the music", "pause")]
    [InlineData("pause Spotify", "pause")]
    [InlineData("play", "play")]
    [InlineData("resume", "play")]
    [InlineData("play music", "play")]
    [InlineData("play some music on Spotify", "play")]
    [InlineData("next song", "next")]
    [InlineData("skip this song", "next")]
    [InlineData("play the next track", "next")]
    [InlineData("previous song", "previous")]
    [InlineData("go back a song", "previous")]
    public void Player_controls(string text, string action) =>
        Assert.Equal(new VoiceCommand(CommandKind.Spotify, action), Assert.Single(Parser.ParseAll(text)));

    [Theory]
    [InlineData("stop spotify", CommandKind.Close)]
    [InlineData("close spotify", CommandKind.Close)]
    [InlineData("open spotify", CommandKind.Launch)]
    [InlineData("stop", CommandKind.Deny)]
    [InlineData("next tab", CommandKind.SwitchTab)]
    [InlineData("play cats on youtube", CommandKind.AskClaude)]
    [InlineData("play the workout playlist on youtube", CommandKind.AskClaude)]
    [InlineData("pause the video", CommandKind.AskClaude)]
    [InlineData("what is a playlist", CommandKind.AskClaude)]
    [InlineData("search for workout playlist", CommandKind.Search)]
    [InlineData("search for plug and play", CommandKind.Search)]
    public void Other_commands_are_unchanged(string text, CommandKind kind) =>
        Assert.Equal(kind, Assert.Single(Parser.ParseAll(text)).Kind);

    [Fact]
    public void Works_next_to_other_commands()
    {
        Assert.Equal([CommandKind.Spotify, CommandKind.Launch], Parser.ParseAll("pause the music and open notepad").Select(c => c.Kind));
        Assert.Equal([CommandKind.Launch, CommandKind.Spotify], Parser.ParseAll("open notepad and play my latest playlist").Select(c => c.Kind));
        Assert.Equal(["play", "playlist"], Parser.ParseAll("play music and then play my rock playlist").Select(c => c.Target));
    }

    [Fact]
    public void Asking_whether_it_can_says_how() =>
        Assert.Equal(new VoiceCommand(CommandKind.FeatureCheck, "play my latest playlist", "play my latest playlist"),
            Parser.Parse("do you know how to play my latest playlist?"));

    private static readonly string[] Rows =
    [
        "Liked Songs Pinned Playlist • sam",
        "2U Single • David Guetta",
        "HITS 2026 🔥🔥 Éxitos Playlist • partyfiesta!",
        "My Playlist Playlist • sam",
        "Discover Weekly Playlist • Made for sam",
        "Discover Weekly Extra Playlist • sam",
        "Drake Artist",
    ];

    [Theory]
    [InlineData(null, "HITS 2026 🔥🔥 Éxitos")] // the first that isn't pinned or a single
    [InlineData("hits", "HITS 2026 🔥🔥 Éxitos")]
    [InlineData("liked songs", "Liked Songs")]   // pinned ones can still be asked for by name
    [InlineData("discover weekly", "Discover Weekly")]
    [InlineData("my playlist", "My Playlist")]
    [InlineData("polka", null)]
    [InlineData("2u", null)]                     // a single, not a playlist
    public void Picks_from_the_library(string? name, string? title) => Assert.Equal(title, SpotifyLibrary.Pick(Rows, name)?.Title);

    [Fact]
    public void Picked_row_is_the_library_row() => Assert.Equal(2, SpotifyLibrary.Pick(Rows, null)!.Row);

    [Fact]
    public void Empty_library_has_nothing_to_play() => Assert.Null(SpotifyLibrary.Pick([], null));

    [Theory]
    [InlineData("[[spotify: pause]]", "pause", null)]
    [InlineData("[[spotify: latest playlist]]", "playlist", null)]
    [InlineData("[[Spotify: Workout playlist]]", "playlist", "workout")]
    [InlineData("[[spotify: Discover Weekly]]", "playlist", "discover weekly")]
    public void Claude_can_ask_for_it(string reply, string action, string? name)
    {
        var tag = Assert.Single(ActionTags.Extract(reply).Actions);
        Assert.Equal("spotify", tag.Action);
        Assert.Equal((action, name), SpotifyLibrary.FromTag(tag.Target));
    }
}
