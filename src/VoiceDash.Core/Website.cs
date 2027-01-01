using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>A one-page website that Claude wrote.</summary>
public sealed partial record Website(string Title, string Html)
{
    public const int MostText = 1_000_000;

    /// <summary>
    /// Written into every page: it may use its own styles and scripts, but it can't load, send or fetch anything. So a
    /// page made here can't tell anyone about the PC it's opened on. Links still work when they're clicked.
    /// </summary>
    public const string Rules = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:; font-src data:; media-src data:; form-action 'none'; base-uri 'none'";

    public static string SystemPrompt =>
        "You make one-page websites for the owner of a Windows PC, who asks out loud. Speech recognition may have misheard a word; go with the most likely meaning. " +
        "Reply with one complete HTML file and nothing else: no explanation and no code fences. It starts with <!DOCTYPE html>, then <html>, then <head>, and ends with </html>. " +
        "Give it a short <title>, a design that fits the subject, and a layout that also works on a phone. All CSS and JavaScript go in the file itself. " +
        "Nothing from the internet can load, so use no web fonts, libraries or image addresses; draw pictures with CSS or inline SVG. Forms can't send anything. " +
        "Never invent facts about the owner or their business, such as prices, addresses, phone numbers, reviews or awards: write clear placeholders like [your phone number]. " +
        "Keep it under 500 lines.";

    /// <exception cref="FormatException">It isn't a whole page. The message is for the model.</exception>
    public static Website Read(string reply)
    {
        int from = reply.IndexOf("<!doctype html", StringComparison.OrdinalIgnoreCase), to = reply.LastIndexOf("</html>", StringComparison.OrdinalIgnoreCase);
        if (from < 0 || to < from) throw new FormatException("That isn't a whole page, from <!DOCTYPE html> to </html>.");
        var html = reply[from..(to + "</html>".Length)];
        if (html.Length > MostText) throw new FormatException("That page is too long.");
        // Nothing may come before the rules, or they wouldn't count for it.
        if (Start().Match(html) is not { Success: true } start) throw new FormatException("The page must start with <!DOCTYPE html>, <html> and <head>, with nothing in between.");
        var title = System.Net.WebUtility.HtmlDecode(TitleTag().Match(html).Groups[1].Value);
        title = Spaces().Replace(title, " ").Trim();
        var head = html[..start.Length] + $"\n<meta charset=\"utf-8\">\n<meta http-equiv=\"Content-Security-Policy\" content=\"{Rules}\">";
        return new(title.Length is > 0 and <= 100 ? title : "Website", head + html[start.Length..] + "\n");
    }

    /// <summary>A folder name from the title: letters, digits and hyphens.</summary>
    public string FolderName => FolderFor(Title);

    public static string FolderFor(string title)
    {
        var name = new StringBuilder();
        foreach (var c in title.ToLowerInvariant())
            if (char.IsLetterOrDigit(c)) name.Append(c);
            else if (name.Length > 0 && name[^1] != '-') name.Append('-');
        var clean = name.ToString(0, Math.Min(name.Length, 40)).Trim('-');
        return clean.Length == 0 || Reserved().IsMatch(clean) ? $"website-{clean}".Trim('-') : clean;
    }

    /// <summary>Makes a folder that wasn't there yet, with a number after the name when it's taken.</summary>
    public static string NewFolder(Permit permit, string folder, string name)
    {
        permit.StillWanted();
        var place = Path.Combine(folder, name);
        for (int i = 2; Path.Exists(place); i++) place = Path.Combine(folder, $"{name}-{i}");
        return Directory.CreateDirectory(place).FullName;
    }

    /// <summary>Saves it in a new folder and gives the file. A website that's there already is never replaced.</summary>
    /// <param name="rules">The ones in force by now.</param>
    public string Save(Permit permit, PolicyRules rules, string folder)
    {
        permit.Check(PolicyAction.MakeWebsite, rules);
        var place = NewFolder(permit, folder, FolderName);
        var file = Path.Combine(place, "index.html");
        using var stream = new FileStream(file, FileMode.CreateNew);
        stream.Write(new UTF8Encoding(false).GetBytes(Html));
        return file;
    }

    [GeneratedRegex(@"^<!doctype html\s*>\s*<html(?:\s[^<>]*)?>\s*<head(?:\s[^<>]*)?>", RegexOptions.IgnoreCase)]
    private static partial Regex Start();
    [GeneratedRegex(@"<title[^>]*>([^<]*)</title>", RegexOptions.IgnoreCase)]
    private static partial Regex TitleTag();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
    [GeneratedRegex("^(?:con|prn|aux|nul|com[0-9]|lpt[0-9])$")]
    private static partial Regex Reserved(); // names Windows keeps for itself
}
