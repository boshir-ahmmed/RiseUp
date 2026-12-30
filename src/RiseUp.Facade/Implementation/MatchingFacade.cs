using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Startups;
using RiseUp.Facade.Common;

namespace RiseUp.Facade.Discovery;


/// <summary>
/// AI Model 2 with a bounded timeout and automatic deterministic fallback. Only profile fields the requester
/// may see are sent; IDs are internal, and no emails, phones, documents or chats are ever included (FR-059, NFR-23).
/// AI output is validated against the permission-filtered candidate set and cannot authorise anything (FR-060).
/// </summary>
public sealed class MatchingFacade(IStartupRepository startups, IInvestorRepository investors,
    IProfileRepository profiles, MatchRanker ranker, RiseUp.Framework.Time.IClock clock) : IMatchingFacade
{
    private static string StageLabel(Entities.Common.FundingStage s) => s switch
    {
        Entities.Common.FundingStage.PreSeed => "Pre-seed", Entities.Common.FundingStage.SeriesA => "Series A", Entities.Common.FundingStage.SeriesB => "Series B", _ => s.ToString(),
    };

    public static MatchProfile ToProfile(Startup s) => ToProfile(s, includeFundingGoal: true);
    public static MatchProfile ToProfile(Startup s, bool includeFundingGoal) =>
        new(s.Id, [s.Industry], [s.Stage], null, includeFundingGoal ? s.FundingGoalBdt : null, s.Location, Sanitize(s.Tagline));
    public static MatchProfile ToProfile(InvestorProfile i, bool includeRange) =>
        new(i.Id, i.Industries.ToList(), i.Stages.ToList(), includeRange ? i.TicketMinBdt : null, includeRange ? i.TicketMaxBdt : null, i.Location, Sanitize(i.Bio), i.AnyIndustry, i.AnyStage);

    /// <summary>Profile text is untrusted: strip control characters and cap length to blunt prompt injection.</summary>
    public static string Sanitize(string? text) =>
        new string((text ?? "").Where(c => !char.IsControl(c)).Take(280).ToArray()).Replace("{", "(").Replace("}", ")");

    public async Task<MatchList> RecommendStartupsForInvestorAsync(Actor actor, int take, CancellationToken ct = default)
    {
        if (!actor.IsInvestor) return new MatchList("none", false, []);
        var me = await investors.GetByIdAsync(actor.InvestorId!.Value, ct);
        if (me is null || !me.IsActiveVerifiedAt(clock.UtcNow)) return new MatchList("none", false, []);
        var (scores, byId, engine, fallback) = await RankPagesAsync(ToProfile(me, includeRange: true), take,
            (after, size) => startups.MatchCandidatesAsync(me.Id, after, size, ct), s => ToProfile(s), ct);
        return new MatchList(engine, fallback, scores.Where(s => byId.ContainsKey(s.CandidateId)).Take(take)
            .Select(s => { var x = byId[s.CandidateId]; return new MatchItem(x.Id, x.Name, $"{x.Industry} · {StageLabel(x.Stage)}", s.Score, s.Reasons, x.ColorIndex, x.LogoMediaId is int logo ? RiseUp.Framework.Constants.UrlRewrite.Media(logo) : null); }).ToList());
    }

    public async Task<MatchList> RecommendInvestorsForStartupAsync(Actor actor, int take, CancellationToken ct = default)
    {
        if (!actor.IsFounder || actor.StartupId is null) return new MatchList("none", false, []);
        var me = await startups.GetByIdAsync(actor.StartupId.Value, ct);
        if (me is null) return new MatchList("none", false, []);
        var includeRange = me.IsActiveVerifiedAt(clock.UtcNow);   // FR-039: ranges visible to verified startups only
        var (ranked, byId, engine, fallback) = await RankPagesAsync(ToProfile(me), take,
            (after, size) => investors.MatchCandidatesAsync(me.Id, after, size, ct), i => ToProfile(i, includeRange), ct);
        var photos = await profiles.PhotoIdsForAccountsAsync(ranked.Select(s => byId[s.CandidateId].AccountId).ToList(), ct);
        return new MatchList(engine, fallback, ranked.Select(s =>
        {
            var i = byId[s.CandidateId];
            return new MatchItem(i.Id, i.DisplayName, i.PublicAffiliation, s.Score, s.Reasons, i.ColorIndex,
                photos.TryGetValue(i.AccountId, out var photo) ? RiseUp.Framework.Constants.UrlRewrite.Media(photo) : null);
        }).ToList());
    }

    public async Task PrepareAsync(CancellationToken ct)
    {
        // The model keeps up to 4,096 texts. Leave room for profiles edited later.
        await ReadAsync((after, size) => startups.MatchCandidatesAsync(0, after, size, ct), s => ToProfile(s));
        await ReadAsync((after, size) => investors.MatchCandidatesAsync(0, after, size, ct), i => ToProfile(i, false));

        async Task ReadAsync<T>(Func<int, int, Task<IReadOnlyList<T>>> fetch, Func<T, MatchProfile> project) where T : Entities.Common.BaseEntity
        {
            for (int after = 0, pages = 0; pages < 3; pages++)
            {
                var page = await fetch(after, 500);
                if (page.Count > 0) await ranker.PrepareAsync(page.Select(project).ToList(), ct);
                if (page.Count < 500) break;
                after = page[^1].Id;
            }
        }
    }

    // Evaluate all eligible profiles in ID order, keeping only one page and the best matches.
    private async Task<(List<MatchScore> Scores, Dictionary<int, T> Profiles, string Engine, bool Fallback)>
        RankPagesAsync<T>(MatchProfile subject, int take, Func<int, int, Task<IReadOnlyList<T>>> fetch,
            Func<T, MatchProfile> project, CancellationToken ct) where T : Entities.Common.BaseEntity
    {
        const int size = 500;
        var best = new List<(T Profile, MatchScore Score, int Tie)>();
        var after = 0;
        var engine = "none";
        var fallback = false;
        // Stable within a day, so ties do not permanently favor the earliest accounts.
        var tieBreaker = new Random(DateOnly.FromDateTime(clock.UtcNow).DayNumber ^ subject.Id);
        while (take > 0)
        {
            var page = await fetch(after, size);
            if (page.Count == 0) break;
            var pool = page.Select(project).ToList();
            IReadOnlyList<MatchScore> scores;
            if (fallback) scores = RuleBasedMatcher.Rank(subject, pool);
            else
            {
                (scores, engine, fallback) = await ranker.RankAsync(subject, pool, ct);
                if (fallback && after > 0)
                {
                    // Re-score earlier pages too. Never mix the two scoring scales.
                    best.Clear();
                    after = 0;
                    continue;
                }
            }
            var byId = page.ToDictionary(x => x.Id);
            foreach (var score in scores)
                best.Add((byId[score.CandidateId], score, tieBreaker.Next()));
            best = best.OrderByDescending(x => x.Score.Score).ThenBy(x => x.Tie).Take(take).ToList();
            if (page.Count < size) break;
            after = page[^1].Id;
        }
        return (best.Select(x => x.Score).ToList(), best.ToDictionary(x => x.Profile.Id, x => x.Profile), engine, fallback);
    }
}
