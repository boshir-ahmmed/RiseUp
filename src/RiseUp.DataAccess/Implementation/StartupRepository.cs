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

public sealed class StartupRepository(RiseUpDbContext db, RiseUp.Framework.Time.IClock clock) : Repository<Startup>(db), IStartupRepository
{
    private IQueryable<Startup> Visible => Set.Where(s => !s.IsDeleted && !s.IsSuspended && s.PublicationStatus == PublicationStatus.Published);

    public async Task<IReadOnlyList<Startup>> GetManyAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) =>
        await Set.AsNoTracking().Where(s => ids.Contains(s.Id)).ToListAsync(ct);
    public Task<Startup?> GetByOwnerAsync(int ownerAccountId, CancellationToken ct = default) =>
        Set.FirstOrDefaultAsync(s => s.OwnerAccountId == ownerAccountId && !s.IsDeleted, ct);
    public Task<Startup?> GetWithMetricsAsync(int id, CancellationToken ct = default) =>
        Set.Include(s => s.Metrics).FirstOrDefaultAsync(s => s.Id == id, ct);
    public Task<bool> LegalNameExistsAsync(string normalizedLegalName, int? excludeId, CancellationToken ct = default) =>
        Set.AnyAsync(s => s.NormalizedLegalName == normalizedLegalName && !s.IsDeleted && s.Id != (excludeId ?? 0), ct);

    public async Task<(IReadOnlyList<Startup> Items, int Total)> SearchAsync(StartupSearch q, CancellationToken ct = default)
    {
        var query = Visible.AsNoTracking();
        query = q.VerifiedOnly
            ? query.Where(s => (s.VerificationStatus == VerificationStatus.Verified && s.VerifiedUntilUtc > clock.UtcNow))
            : query;
        var term = DirectorySearchPattern.Literal(q.Text ?? "");
        if (term.Length > 0)
        {
            var contains = $"%{term}%";
            query = query.Where(s => EF.Functions.Like(s.Name, contains, "~") || EF.Functions.Like(s.Industry, contains, "~") || EF.Functions.Like(s.Tagline, contains, "~") || EF.Functions.Like(s.Description, contains, "~"));
        }
        if (!string.IsNullOrWhiteSpace(q.Industry)) query = query.Where(s => s.Industry == q.Industry);
        if (q.Stage is not null) query = query.Where(s => s.Stage == q.Stage);
        var location = DirectorySearchPattern.Literal(q.Location ?? "");
        if (location.Length > 0)
        {
            var containsLocation = $"%{location}%";
            query = query.Where(s => EF.Functions.Like(s.Location, containsLocation, "~"));
        }
        var total = await query.CountAsync(ct);
        query = q.Sort switch
        {
            "relevance" => query.OrderByDescending(s => EF.Functions.Like(s.Name, term, "~")).ThenByDescending(s => EF.Functions.Like(s.Name, term + "%", "~")).ThenBy(s => s.Name).ThenBy(s => s.Id),
            "views" => query.OrderByDescending(s => s.ViewCount).ThenBy(s => s.Id),
            _ => query.OrderByDescending(s => s.CreatedAtUtc).ThenBy(s => s.Id),
        };
        return (await query.Skip(q.Skip).Take(q.Take).ToListAsync(ct), total);
    }

    public async Task<IReadOnlyList<Startup>> MatchCandidatesAsync(int viewerId, int afterId, int take, CancellationToken ct) =>
        await Visible.AsNoTracking().Where(x => x.Id > afterId && !x.IsDeleted && !x.IsSuspended &&
            x.VerificationStatus == VerificationStatus.Verified && x.VerifiedUntilUtc > clock.UtcNow &&
            !Db.Connections.Any(c => c.InvestorId == viewerId && c.StartupId == x.Id) &&
            !Db.Blocks.Any(b => b.InvestorId == viewerId && b.StartupId == x.Id))
            .OrderBy(x => x.Id).Take(take).ToListAsync(ct);

    public async Task<IReadOnlyList<Startup>> ListActiveVerifiedAsync(int take, CancellationToken ct = default) =>
        await Visible.AsNoTracking().Where(s => (s.VerificationStatus == VerificationStatus.Verified && s.VerifiedUntilUtc > clock.UtcNow)).OrderBy(s => s.Id).Take(take).ToListAsync(ct);
    public async Task<IReadOnlyList<(Startup Startup, int RecentViews)>> ListTrendingAsync(DateTime sinceUtc, int take, CancellationToken ct)
    {
        var recent = Db.ProfileViewEvents.Where(v => v.ViewedAtUtc >= sinceUtc)
            .GroupBy(v => v.StartupId).Select(g => new { Id = g.Key, Views = g.Count() });
        var ranked = from startup in Visible.AsNoTracking()
                     where startup.VerificationStatus == VerificationStatus.Verified && startup.VerifiedUntilUtc > clock.UtcNow
                     join views in recent on startup.Id equals views.Id into activity
                     from views in activity.DefaultIfEmpty()
                     let count = (int?)views.Views ?? 0
                     orderby count descending, startup.ViewCount descending, startup.Id
                     select new { Startup = startup, Views = count };
        return (await ranked.Take(take).ToListAsync(ct)).Select(row => (row.Startup, row.Views)).ToList();
    }

    public Task<bool> HasViewSinceAsync(int startupId, string viewerKey, DateTime sinceUtc, CancellationToken ct = default) =>
        Db.ProfileViewEvents.AnyAsync(v => v.StartupId == startupId && v.ViewerKey == viewerKey && v.ViewedAtUtc >= sinceUtc, ct);
    public async Task AddViewAsync(ProfileViewEvent view, CancellationToken ct = default) => await Db.ProfileViewEvents.AddAsync(view, ct);
}
