using System.Reflection;
using System.Text.RegularExpressions;

namespace VoiceDash.Core.Tests;

public class PatternLimitTests
{
    [Fact]
    public void Every_pattern_gives_up_in_time()
    {
        var patterns = typeof(PatternLimit).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(m => m.GetCustomAttribute<GeneratedRegexAttribute>() is not null).ToList();
        Assert.NotEmpty(patterns);
        Assert.All(patterns, m => Assert.Equal(PatternLimit.Longest, ((Regex)m.Invoke(null, null)!).MatchTimeout));
    }
}
