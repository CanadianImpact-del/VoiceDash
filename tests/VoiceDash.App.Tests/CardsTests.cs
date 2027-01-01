using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>What a search finds, on the dashboard.</summary>
public class CardsTests
{
    internal static string Pages(int count) => Json(count, i => $$"""{"url":"https://example.com/{{i}}","title":"Page {{i}}","description":"About {{i}}."}""", "{\"result\":{\"structuredContent\":{\"results\":{\"web\":[", "]}}}}");
    internal static string Pictures(int count) => Json(count, i =>
        $$"""{"foreign_landing_url":"https://example.com/{{i}}","thumbnail":"https://api.openverse.org/v1/images/{{i}}/thumb/","title":"Car {{i}}","creator":"Jane Doe","license":"by","license_version":"2.0"}""", "{\"results\":[", "]}");
    private static string Json(int count, Func<int, string> one, string before, string after) => before + string.Join(',', Enumerable.Range(1, count).Select(one)) + after;

    /// <summary>No picture comes from the internet in a test.</summary>
    internal static PageFetcher Offline => new((_, _) => throw new HttpRequestException("offline"));

    [Fact]
    public void What_was_found_is_shown_without_a_browser() => Rig.Run(async rig =>
    {
        int wanted = 0;
        var asked = new List<(string Words, bool Pictures)>();
        rig.Center.ShowRequested += () => wanted++;
        rig.Search = (words, pictures) => { asked.Add((words, pictures)); return Task.FromResult(pictures ? Pictures(6) : Pages(2)); };
        var cards = rig.Center.Cards;

        await rig.Say("Dwayne, search for pancake recipes");
        Assert.Equal("Here are 2 results for pancake recipes. The first is Page 1, from example.com.", rig.Last);
        Assert.Equal((true, "Results for pancake recipes", "Found by You.com", 2, 1), (cards.Shown, cards.Title, cards.Source, cards.Items.Count, wanted));
        Assert.Empty(rig.Actions);
        await rig.Say("Dwayne, open the second one in the browser");
        Assert.Equal(["open https://example.com/2"], rig.Actions);

        await rig.Say("Dwayne, search for pictures of cars");
        Assert.Equal("Here are 6 pictures of cars.", rig.Last);
        Assert.Equal([("pancake recipes", false), ("cars", true)], asked);
        await rig.Until(() => cards.Items.All(c => !c.Waiting), "the pictures, which can't be had");
        await rig.Say("Dwayne, show the last one");
        Assert.Equal((6, "Number 6: Car 6."), (cards.Open!.Number, rig.Last));
        await rig.Say("Dwayne, next picture"); // after the last comes the first
        Assert.Equal(1, cards.Open!.Number);
        await rig.Say("Dwayne, show number 7");
        Assert.Equal("There are only 6.", rig.Last);
        await rig.Say("Dwayne, close this picture");
        Assert.Equal((null, true), (cards.Open, cards.Shown));
        await rig.Say("Dwayne, close the pictures");
        Assert.False(cards.Shown);
        Assert.Single(rig.Actions); // nothing more in the browser
    }, pages: Offline);

    [Fact]
    public void Otherwise_the_browser_gets_it() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, show me pictures of cats");
        Assert.Equal("I couldn't reach Openverse. I opened the search in your browser instead.", rig.Last);
        Assert.Equal(["open https://duckduckgo.com/?q=cats&iax=images&ia=images"], rig.Actions);
        Assert.False(rig.Center.Cards.Shown);

        int asked = 0;
        rig.Search = (_, _) => { asked++; return Task.FromResult(Pages(0)); };
        await rig.Say("Dwayne, search for cats in Chrome");
        await rig.Say("Dwayne, google cats");
        rig.Settings.ResultsHere = false;
        await rig.Say("Dwayne, search for cats");
        Assert.Equal((0, 4), (asked, rig.Actions.Count()));

        rig.Settings.ResultsHere = true;
        await rig.Type("search for my card 4111 1111 1111 1111");
        Assert.Contains("didn't send it", rig.Last);
        Assert.Equal(0, asked);
        await rig.Say("Dwayne, search for cats");
        Assert.Equal("I found no results for cats.", rig.Last);
        Assert.Equal((1, 4), (asked, rig.Actions.Count()));
    }, pages: Offline);

    [Fact]
    public void A_model_only_hears_that_something_was_found() => Rig.Run(async rig =>
    {
        rig.Search = (_, _) => Task.FromResult(Pages(3));
        rig.Code.Actions.Add(new ActionTag("search", "weather radar"));
        await rig.Type("hey claude find a weather radar for me");
        await rig.Until(() => rig.Code.Outcomes.Count == 1, "the search");
        Assert.Equal("3 results are on the user's dashboard. You can't see them.", rig.Code.Outcomes[0].Result);
        Assert.Equal(3, rig.Center.Cards.Items.Count);
    }, pages: Offline);

    /// <summary>Whatever the website calls it: only a JPEG or PNG of a sensible size is opened.</summary>
    [Fact]
    public void Only_real_pictures_are_opened()
    {
        static byte[] Save(BitmapEncoder kind, int width, int height)
        {
            kind.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.BlackWhite, null, new byte[(width + 7) / 8 * height], (width + 7) / 8)));
            using var file = new MemoryStream();
            kind.Save(file);
            return file.ToArray();
        }
        var good = Save(new PngBitmapEncoder(), 1000, 500);
        Assert.Equal((700, 350), PictureReader.Read(good, 700) is BitmapSource small ? (small.PixelWidth, small.PixelHeight) : default);
        Assert.Equal(200, (PictureReader.Read(Save(new JpegBitmapEncoder(), 200, 100), 700) as BitmapSource)?.PixelWidth); // never made larger
        foreach (var bad in new[] { [], good[..60], Save(new BmpBitmapEncoder(), 200, 100), Save(new GifBitmapEncoder(), 200, 100), Save(new PngBitmapEncoder(), 1, 1), Save(new PngBitmapEncoder(), 20_000, 3_000) })
            Assert.Null(PictureReader.Read(bad, 700));
    }
}
