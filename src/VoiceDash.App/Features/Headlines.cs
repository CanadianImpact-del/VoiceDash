using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"What's in the news?" No model is asked: CBC's headlines come on the dashboard's cards.</summary>
/// <param name="about">Looks for news about something.</param>
internal sealed class Headlines(Facts facts, Cards cards, Func<Permit, string, Task<bool>> about, Speaking speaking, TimeProvider clock) : IFeature
{
    private static readonly TimeSpan Believable = TimeSpan.FromDays(7); // CBC's list sometimes has a date from long ago for a story of today

    public IReadOnlyList<Ability> Abilities => [new(CommandKind.News, (c, _, r) => c.Target is { } topic ? about(r.Permit, topic) : ShowAsync(r.Permit))];

    private async Task<bool> ShowAsync(Permit permit)
    {
        var wanted = cards.Expect("In the news", "From CBC", pictures: false, permit.By.Stop);
        var news = await facts.NewsAsync(permit, wanted);
        if (wanted.IsCancellationRequested) { cards.GiveUp(wanted); return true; }
        var found = (news.Data ?? []).Where(h => h.Link.Length > 0).Take(WebSearch.Most).ToList();
        if (found.Count == 0)
        {
            cards.GiveUp(wanted);
            speaking.Reply(news.Problem ?? "CBC has no headlines right now.");
            return true;
        }
        cards.Show([.. found.Select(h => new WebCard(h.Title, new Uri(h.Link), h.Text, clock.GetUtcNow() - h.Published < Believable ? h.Published : null, h.Picture))], permit);
        speaking.Reply(Brief.Say(found));
        return true;
    }
}
