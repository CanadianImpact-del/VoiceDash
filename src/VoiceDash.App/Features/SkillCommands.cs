using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>What the owner says about skills: "run my standup", "what skills do you have", "make a skill for my tea", "turn off the tea skill".</summary>
internal sealed class SkillCommands(SkillList skills, SkillStarter starter, SkillMaker maker, Speaking speaking) : IFeature
{
    public IReadOnlyList<Ability> Abilities => [new(CommandKind.Skill, (c, phrase, ruling) => RunAsync(c, phrase.Source, ruling))];

    private async Task<bool> RunAsync(VoiceCommand command, CommandSource source, Ruling ruling)
    {
        var library = skills.Read();
        if (command.Target == "list")
        {
            var on = library.Skills.Where(s => !skills.IsOff(s)).ToList();
            speaking.Reply(on.Count == 0 ? "I have no skills turned on. Say “make a skill for” and what it should do." :
                $"I have {on.Count} {(on.Count == 1 ? "skill" : "skills")}: {string.Join("; ", on.Select(s => $"{s.SpokenName}, say “{s.Triggers[0].Replace(Skill.Words, "something")}”"))}.");
            return true;
        }
        if (command.Target == "make") return await maker.MakeAsync(ruling, command.Text!);

        var (skill, words) = command.Target == "trigger" ? library.Find(command.Text!) is { } hit ? (hit.Skill, hit.Words) : (null, "") : (library.Named(command.Text!), "");
        if (skill is null)
        {
            var broken = library.Problems.FirstOrDefault(p => p.Skill.Replace("-", "") == TextNormalizer.Compact(command.Text));
            speaking.Reply(broken is null ? $"I don't have a skill called {command.Text}." : $"I can't use {command.Text}. {broken.Message}");
            return false;
        }
        if (command.Target is "on" or "off") { skills.Turn(skill, command.Target == "on"); speaking.Reply($"The {skill.SpokenName} skill is {command.Target}."); return true; }
        return await starter.RunAsync(skill, words, source);
    }
}
