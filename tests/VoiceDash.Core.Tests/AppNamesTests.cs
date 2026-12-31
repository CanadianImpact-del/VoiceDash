using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class AppNamesTests
{
    [Fact]
    public void Versions_are_dropped() => Each(
    [
        ("Blender 5.3.1.0", "Blender"), ("7-Zip File Manager", "7-Zip File Manager"), ("Python 3.12 (64-bit)", "Python")
    ], (name, spoken) => Assert.Equal(spoken, AppNames.Spoken(name)));

    [Fact]
    public void Blender_is_found_by_its_plain_name()
    {
        var blender = new AppEntry(AppNames.Spoken("Blender 5.3.1.0"), "explorer.exe", Aliases: ["Blender 5.3.1.0"]);
        var matcher = new AppMatcher([blender, new AppEntry("Paint", "mspaint.exe")]);
        Assert.Equal(blender, matcher.Match("blender").App);
    }
}
