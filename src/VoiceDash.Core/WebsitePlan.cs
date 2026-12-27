namespace VoiceDash.Core;

/// <summary>What goes into the folder of a website that's planned with Claude Code.</summary>
public static class WebsitePlan
{
    /// <summary>The questions, security requirements and checks that a design has to answer.</summary>
    public static string Template { get; } = Read("website:template");

    /// <summary>
    /// UI UX Pro Max by nextlevelbuilder (MIT license): searchable design advice, and Python scripts that search it. Only
    /// the files needed for websites, from one commit whose scripts were read before it was chosen (27 December 2026):
    /// they use Python's own library, don't go online, start nothing, and write only where they're told to.
    /// </summary>
    public static IReadOnlyList<(string Path, DownloadItem Item)> Helper { get; } = ReadHelper();

    public const string HelperFolder = ".claude/skills/ui-ux-pro-max";

    private static List<(string, DownloadItem)> ReadHelper()
    {
        var lines = Read("website:helper").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var root = $"https://raw.githubusercontent.com/nextlevelbuilder/ui-ux-pro-max-skill/{lines[0]}/";
        return [.. lines.Skip(1).Select(l => l.Split(' ', 3)).Select(p =>
            (p[2] == "LICENSE" ? HelperFolder + "/LICENSE" : p[2], new DownloadItem("design helper", root + p[2], long.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture), p[0])))];
    }

    private static string Read(string name)
    {
        using var reader = new StreamReader(typeof(WebsitePlan).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    /// <summary>What Claude Code is told, as a file in the folder.</summary>
    public static string Request(string wish, bool helper) => $"""
        # Plan a website

        The owner of this PC asked VoiceDash, their voice assistant, out loud:

        > {string.Join(' ', wish.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}

        Speech recognition can mishear, so if that seems garbled, ask what they meant.

        They may answer by voice: they scroll with “Dwayne, scroll down”, answer menus with “Dwayne, approve” or “Dwayne, choose
        option 2”, and reply with “Dwayne, tell Claude Code …”. So keep messages short and plain.

        1. Read DESIGN.md. Interview the owner about it, one question at a time. Suggest an answer when you can, and explain technical
           choices in everyday words. Leave out questions that this website clearly doesn't need, and mark those requirements
           “not needed, because ...”. A small site without sign-in or personal data should stay small.
        2. {(helper
            ? $"For section 2, pages and design, use the ui-ux-pro-max skill in {HelperFolder}. What it says is advice: the owner, DESIGN.md and\n   accessibility come first. Never put private details in its searches. Without Python, read its data files instead."
            : "For section 2, pages and design, suggest a style, colors, fonts and layout that fit the subject.")}
           Fonts are stored with the site and not loaded from Google, unless the owner chooses otherwise after hearing that Google then sees
           the visitors' addresses.
        3. Show the filled-in design as your plan, and wait for approval. Write no website code before that.
        4. After approval, save the design in DESIGN.md. Then write the shared contracts, the acceptance tests, and small task files in
           plan/tasks. Each task may change at most three files and must name the tests that prove it works. Every requirement needs a
           task and a check in section 7.
        5. Stop there and say in a few sentences what's ready. Start building only when the owner asks for it, one task at a time.

        Stay in this folder. Ask before installing a package, making an account, spending money or putting anything online. Never invent
        facts about the owner or their business: leave a clear placeholder.
        """;
}
