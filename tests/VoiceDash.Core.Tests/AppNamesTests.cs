using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class AppNamesTests
{
    [Theory]
    [InlineData("Blender 5.3.1.0", "Blender")]
    [InlineData("Blender 4.2", "Blender")]
    [InlineData("7-Zip File Manager", "7-Zip File Manager")]
    [InlineData("Python 3.12 (64-bit)", "Python")]
    [InlineData("Notepad++ v8.6.2", "Notepad++")]
    [InlineData("Microsoft Office 2021", "Microsoft Office 2021")]  // a year, not a version
    [InlineData("1.2.3", "1.2.3")]
    public void Versions_are_dropped(string name, string spoken) => Assert.Equal(spoken, AppNames.Spoken(name));

    [Fact]
    public void Blender_is_found_by_its_plain_name()
    {
        var blender = new AppEntry(AppNames.Spoken("Blender 5.3.1.0"), "explorer.exe", Aliases: ["Blender 5.3.1.0"]);
        var matcher = new AppMatcher([blender, new AppEntry("Paint", "mspaint.exe")]);
        Assert.Equal(blender, matcher.Match("blender").App);
    }
}
