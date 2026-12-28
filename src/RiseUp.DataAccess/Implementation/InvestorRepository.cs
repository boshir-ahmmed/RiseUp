using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Payments;
using RiseUp.Entities.Promotions;
using RiseUp.Entities.Social;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Verification;
using RiseUp.Entities.Wallets;

namespace RiseUp.DataAccess.Repositories;

public sealed class InvestorRepository(RiseUpDbContext db, RiseUp.Framework.Time.IClock clock) : Repository<InvestorProfile>(db), IInvestorRepository
{
    // Preserve already reviewed profiles without evidence history (including demo data).
    // Once submitted, only the latest claim can support the stored review decision.
    internal static IQueryable<int> UnavailableAffiliations(RiseUpDbContext db, DateTime now)
    {
        var claims = db.Set<ProfileEvidence>();
        return from claim in claims
               join investor in db.InvestorProfiles on claim.InvestorId equals investor.Id
               where !claims.Any(next => next.InvestorId == claim.InvestorId && next.Id > claim.Id)
                  && (!claim.Approved || claim.AwaitingReview || claim.ExpiresAtUtc <= now ||
                      claim.AccountId != investor.AccountId || claim.Label != investor.Affiliation)
               select investor.Id;
    }

    private async Task<IReadOnlyList<InvestorProfile>> LoadAsync(IQueryable<InvestorProfile> query, CancellationToken ct)
    {
        var unavailable = UnavailableAffiliations(Db, clock.UtcNow);
        var rows = await query.Select(i => new { Investor = i, Unavailable = unavailable.Contains(i.Id) }).ToListAsync(ct);
        foreach (var row in rows) row.Investor.AffiliationUnavailable = row.Unavailable;
        return rows.Select(row => row.Investor).ToList();
    }

    public override async Task<InvestorProfile?> GetByIdAsync(int id, CancellationToken ct = default) =>
        (await LoadAsync(Set.Where(i => i.Id == id), ct)).SingleOrDefault();
    public Task<IReadOnlyList<InvestorProfile>> GetManyAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) =>
        LoadAsync(Set.AsNoTracking().Where(i => ids.Contains(i.Id)), ct);
    public async Task<InvestorProfile?> GetByAccountAsync(int accountId, CancellationToken ct = default) =>
        (await LoadAsync(Set.Where(i => i.AccountId == accountId && !i.IsDeleted), ct)).SingleOrDefault();
    public async Task<InvestorProfile?> GetWithClaimsAsync(int id, CancellationToken ct = default) =>
        (await LoadAsync(Set.Include(i => i.Claims).Where(i => i.Id == id), ct)).SingleOrDefault();
    public Task<IReadOnlyList<InvestorProfile>> MatchCandidatesAsync(int viewerId, int afterId, int take, CancellationToken ct) =>
        LoadAsync(Set.AsNoTracking().Where(x => x.Id > afterId && !x.IsDeleted && !x.IsSuspended &&
            x.VerificationStatus == VerificationStatus.Verified && x.VerifiedUntilUtc > clock.UtcNow &&
            !Db.Connections.Any(c => c.StartupId == viewerId && c.InvestorId == x.Id) &&
            !Db.Blocks.Any(b => b.StartupId == viewerId && b.InvestorId == x.Id))
            .OrderBy(x => x.Id).Take(take), ct);

    public Task<IReadOnlyList<InvestorProfile>> ListActiveVerifiedAsync(int take, CancellationToken ct = default) =>
        SearchActiveVerifiedAsync(null, take, ct);

    public async Task<IReadOnlyList<InvestorProfile>> SearchActiveVerifiedAsync(string? query, int take, CancellationToken ct)
    {
        var visible = Set.AsNoTracking().Where(i => i.VerificationStatus == VerificationStatus.Verified
            && i.VerifiedUntilUtc > clock.UtcNow && !i.IsSuspended && !i.IsDeleted);
        if (string.IsNullOrWhiteSpace(query))
            return await LoadAsync(visible.OrderBy(i => i.Id).Take(take), ct);
        var term = DirectorySearchPattern.Literal(query);
        var contains = $"%{term}%";
        var unavailable = UnavailableAffiliations(Db, clock.UtcNow);
        return await LoadAsync(visible.Where(i => EF.Functions.Like(i.DisplayName, contains, "~") || (i.AffiliationVerified && !unavailable.Contains(i.Id) && EF.Functions.Like(i.Affiliation, contains, "~")))
            .OrderByDescending(i => EF.Functions.Like(i.DisplayName, term, "~"))
            .ThenByDescending(i => EF.Functions.Like(i.DisplayName, term + "%", "~"))
            .ThenBy(i => i.DisplayName).ThenBy(i => i.Id).Take(take), ct);
    }
}
