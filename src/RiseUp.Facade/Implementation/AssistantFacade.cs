using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

public sealed class AssistantFacade(ILogger<AssistantFacade> log, IGuideModel? model = null) : IAssistantFacade
{
    private static readonly Regex Words = new(@"[^\p{L}\p{M}\p{N}]+", RegexOptions.CultureInvariant);
    private static readonly Regex Untrusted = new(@"[<>/\\@]|(?:www\.|\w\.\w)|:\s*//|\bUNKNOWN\b", RegexOptions.IgnoreCase);
    private static string Clean(string value) => Words.Replace(value.ToLowerInvariant(), " ").Trim();
    private static bool Has(string input, string terms) =>
        terms.Split('|').Any(term => (" " + input + " ").Contains(" " + term + " ", StringComparison.Ordinal));

    public async Task<GuideReply> AskAsync(Actor actor, WorkspaceChecks checks, string question, string? topic,
        string? page, bool quick, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var text = Clean(question);
        var bn = question.Any(c => c >= 'ঀ' && c <= '৿');
        var latin = !bn && Has(text, "ami|amar|amake|kivabe|kibhabe|ki|koi|kothay|kothai|korbo|korben|chai|dekhbo|pabo|dibo|pathabo|khujbo|lagbe|den|koren|ache|korte|jabo|er|ta|koto|karon|keno|kore|eta");
        var language = bn ? "Bengali in Bengali script" : latin ? "Banglish (Bengali written in Latin letters)" : "English";
        var catalog = GuideCatalog.For(actor, checks).ToArray();
        var tools = catalog.Single(t => t.Id == "tools");
        var followUp = Has(text, "next|then|it|there|that|more|where|how|link|details|eta|tarpor|erpor|kothay|তারপর|এটা|সেটা|কোথায়|লিংক");
        var previous = catalog.FirstOrDefault(t => t.Id == topic);
        var current = catalog.FirstOrDefault(t => t.Links.Any(l => l.Href == page));
        var entry = catalog.Where(t => Has(text, t.Keywords))
            .OrderByDescending(t => t.Keywords.Split('|').Where(k => Has(text, k)).Max(k => k.Contains(' ') ? 3 : 1))
            .ThenBy(t => t.Id == "tools").FirstOrDefault();
        if (entry == null && followUp) entry = previous ?? current;
        if (entry == null && !quick && model != null && text.Length >= 4)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(18));
            try
            {
                var result = await model.FindAsync(question, catalog.Select(t => t.English).ToArray(), deadline.Token);
                if (result is int i && i >= 0 && i < catalog.Length) entry = catalog[i];
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Guide retrieval unavailable ({Type})", e.GetType().Name);
            }
        }
        var canSearch = entry == null && text.Length >= 4;
        entry ??= tools;
        var guide = bn ? entry.Bangla : latin ? entry.Banglish : entry.English;
        var reply = new GuideReply(guide, entry.Id, entry.Links, false, model != null && (entry != tools || canSearch));
        if (quick || entry == tools || model == null) return reply;
        try
        {
            var answer = await model.ExplainAsync(question, language, guide, ct);
            if (answer is { Length: > 1 and <= 700 } && !Untrusted.IsMatch(answer)
                && bn == answer.Any(c => c >= 'ঀ' && c <= '৿'))
                return reply with { Answer = answer, Generated = true };
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Local guide unavailable ({Type})", e.GetType().Name);
        }
        return reply;
    }
}
