using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SpotifyTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Fact]
    public void Latest_playlist() => Each(
    [
        "Dwayne, open Spotify and play my latest playlist.", // the request as spoken
        "can you play my most recent playlist please"
    ], text => Assert.Equal(new VoiceCommand(CommandKind.Spotify, "playlist"), Assert.Single(Parser.ParseAll(text))));

    [Fact]
    public void Named_playlist() => Each(
    [
        ("play my workout playlist", "workout"), ("put on the Discover Weekly playlist on Spotify", "discover weekly")
    ], (text, name) => Assert.Equal(new VoiceCommand(CommandKind.Spotify, "playlist", name), Assert.Single(Parser.ParseAll(text))));

    [Fact]
    public void Player_controls() => Each(
    [
        ("Dwayne, pause the music.", "pause"), ("resume", "play"), ("skip this song", "next"), ("go back a song", "previous")
    ], (text, action) => Assert.Equal(new VoiceCommand(CommandKind.Spotify, action), Assert.Single(Parser.ParseAll(text))));

    [Fact]
    public void Other_commands_are_unchanged() => Each(
    [
        ("stop spotify", CommandKind.Close), ("stop", CommandKind.Deny), ("pause the video", CommandKind.Media),
        ("what is a playlist", CommandKind.AskClaude)
    ], (text, kind) => Assert.Equal(kind, Assert.Single(Parser.ParseAll(text)).Kind));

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

    [Fact]
    public void Picks_from_the_library() => Each<string?, string?>(
    [
        (null, "HITS 2026 🔥🔥 Éxitos"), // the first that isn't pinned or a single
        ("hits", "HITS 2026 🔥🔥 Éxitos"), ("polka", null)
    ], (name, title) => Assert.Equal(title, SpotifyLibrary.Pick(Rows, name)?.Title));

    [Fact]
    public void Picked_row_is_the_library_row() => Assert.Equal(2, SpotifyLibrary.Pick(Rows, null)!.Row);

    [Fact]
    public void Empty_library_has_nothing_to_play() => Assert.Null(SpotifyLibrary.Pick([], null));

    [Fact]
    public void Claude_can_ask_for_it() => Each<string, string, string?>(
    [
        ("[[spotify: pause]]", "pause", null), ("[[Spotify: Workout playlist]]", "playlist", "workout")
    ], (reply, action, name) =>
    {
        var tag = Assert.Single(ActionTags.Extract(reply).Actions);
        Assert.Equal("spotify", tag.Action);
        Assert.Equal((action, name), SpotifyLibrary.FromTag(tag.Target));
    });
}
