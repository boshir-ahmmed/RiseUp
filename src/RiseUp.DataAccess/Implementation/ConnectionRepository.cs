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

public sealed class ConnectionRepository(RiseUpDbContext db, RiseUp.Framework.Time.IClock clock) : Repository<ConnectionRequest>(db), IConnectionRepository
{
    public async Task<IReadOnlyList<PitchPairState>> PitchPairStatesAsync(int startupId, int[] investorIds, DateTime now, CancellationToken ct) =>
        await Db.InvestorProfiles.Where(i => investorIds.Contains(i.Id))
            .Select(i => new PitchPairState(i.Id,
                Db.Blocks.Any(b => b.StartupId == startupId && b.InvestorId == i.Id),
                Db.Connections.Any(c => c.StartupId == startupId && c.InvestorId == i.Id),
                Set.Any(r => r.StartupId == startupId && r.InvestorId == i.Id && r.Status == RequestStatus.Pending && r.ExpiresAtUtc > now),
                Set.Any(r => r.StartupId == startupId && r.InvestorId == i.Id && r.Type == RequestType.Pitch &&
                    r.Status == RequestStatus.Rejected && r.ExpiresAtUtc > now)))
            .ToListAsync(ct);

    public Task<ConnectionRequest?> GetLatestForPairAsync(int startupId, int investorId, CancellationToken ct) =>
        Set.AsNoTracking().Where(r => r.StartupId == startupId && r.InvestorId == investorId)
            .OrderByDescending(r => r.SentAtUtc).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);

    public async Task<PitchActivity> GetPitchActivityAsync(int investorId, DateTime since, DateTime now, CancellationToken ct)
    {
        var closed = await Set.AsNoTracking().Where(r => r.InvestorId == investorId && r.Type == RequestType.Pitch
            && r.SentAtUtc >= since && r.SentAtUtc <= now && (r.Status == RequestStatus.Accepted || r.Status == RequestStatus.Rejected
            || r.Status == RequestStatus.Expired || (r.Status == RequestStatus.Pending && r.ExpiresAtUtc <= now)))
            .Select(r => new { r.Status, r.SentAtUtc, r.DecidedAtUtc }).ToListAsync(ct);
        var decisions = closed.Where(r => r.Status is RequestStatus.Accepted or RequestStatus.Rejected).ToList();
        var days = decisions.Where(r => r.DecidedAtUtc >= r.SentAtUtc).Select(r => (r.DecidedAtUtc!.Value - r.SentAtUtc).TotalDays).Order().ToArray();
        double? median = days.Length >= 3 ? (days[(days.Length - 1) / 2] + days[days.Length / 2]) / 2 : null;
        return new(closed.Count, decisions.Count, median);
    }

    // Free the filtered unique slot atomically in the sending transaction.
    public Task ExpirePairAsync(int startupId, int investorId, DateTime now, CancellationToken ct) =>
        Set.Where(r => r.StartupId == startupId && r.InvestorId == investorId &&
                r.Status == RequestStatus.Pending && r.ExpiresAtUtc <= now)
            .ExecuteUpdateAsync(update => update.SetProperty(r => r.Status, RequestStatus.Expired)
                .SetProperty(r => r.DecidedAtUtc, r => r.ExpiresAtUtc)
                .SetProperty(r => r.UpdatedAtUtc, now)
                .SetProperty(r => r.Version, Guid.NewGuid()), ct);

    public Task<ConnectionRequest?> GetPendingForPairAsync(int startupId, int investorId, CancellationToken ct = default) =>
        Set.FirstOrDefaultAsync(r => r.StartupId == startupId && r.InvestorId == investorId && r.Status == RequestStatus.Pending && r.ExpiresAtUtc > clock.UtcNow, ct);
    public Task<ConnectionRequest?> GetActiveCooldownAsync(int startupId, int investorId, RequestType type, DateTime nowUtc, CancellationToken ct = default) =>
        Set.Where(r => r.StartupId == startupId && r.InvestorId == investorId && r.Type == type && r.Status == RequestStatus.Rejected && r.ExpiresAtUtc > nowUtc)
           .OrderByDescending(r => r.ExpiresAtUtc).FirstOrDefaultAsync(ct);
    public async Task<IReadOnlyList<ConnectionRequest>> ListForStartupAsync(int startupId, CancellationToken ct = default) =>
        await RecentAndPending(Set.Where(r => r.StartupId == startupId)).ToListAsync(ct);
    public async Task<IReadOnlyList<ConnectionRequest>> ListForInvestorAsync(int investorId, CancellationToken ct = default) =>
        await RecentAndPending(Set.Where(r => r.InvestorId == investorId)).ToListAsync(ct);

    // Never hide an actionable request behind the history limit.
    private IQueryable<ConnectionRequest> RecentAndPending(IQueryable<ConnectionRequest> query)
    {
        var recent = query.OrderByDescending(r => r.SentAtUtc).ThenByDescending(r => r.Id).Take(200).Select(r => r.Id);
        return query.AsNoTracking().Where(r => (r.Status == RequestStatus.Pending && r.ExpiresAtUtc > clock.UtcNow) || recent.Contains(r.Id))
            .OrderByDescending(r => r.SentAtUtc).ThenByDescending(r => r.Id);
    }

    public async Task<IReadOnlyList<ConnectionRequest>> ListPendingDueAsync(DateTime nowUtc, int take, CancellationToken ct = default) =>
        await Set.Where(r => r.Status == RequestStatus.Pending && r.ExpiresAtUtc <= nowUtc).OrderBy(r => r.ExpiresAtUtc).Take(take).ToListAsync(ct);
    public async Task<IReadOnlyList<ConnectionRequest>> ListPendingForStartupAsync(int startupId, CancellationToken ct = default) =>
        await Set.Where(r => r.StartupId == startupId && r.Status == RequestStatus.Pending && r.ExpiresAtUtc > clock.UtcNow).ToListAsync(ct);
    public async Task<IReadOnlyList<ConnectionRequest>> ListPendingForInvestorAsync(int investorId, CancellationToken ct = default) =>
        await Set.Where(r => r.InvestorId == investorId && r.Status == RequestStatus.Pending && r.ExpiresAtUtc > clock.UtcNow).ToListAsync(ct);
    public async Task<IReadOnlyList<StartupInvestorConnection>> ListStartupConnectionsAsync(int startupId, CancellationToken ct) =>
        await Db.Connections.AsNoTracking().Where(c => c.StartupId == startupId)
            .OrderByDescending(c => c.CreatedAtUtc).ThenByDescending(c => c.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<StartupInvestorConnection>> ListInvestorConnectionsAsync(int investorId, CancellationToken ct) =>
        await Db.Connections.AsNoTracking().Where(c => c.InvestorId == investorId)
            .OrderByDescending(c => c.CreatedAtUtc).ThenByDescending(c => c.Id).ToListAsync(ct);

    public Task<StartupInvestorConnection?> GetConnectionAsync(int startupId, int investorId, CancellationToken ct = default) =>
        Db.Connections.FirstOrDefaultAsync(c => c.StartupId == startupId && c.InvestorId == investorId, ct);
    public async Task AddConnectionAsync(StartupInvestorConnection connection, CancellationToken ct = default) => await Db.Connections.AddAsync(connection, ct);
    public async Task<IReadOnlyList<int>> BlockedInvestorsAsync(int startupId, CancellationToken ct) =>
        await Db.Blocks.Where(b => b.StartupId == startupId).Select(b => b.InvestorId).ToListAsync(ct);
    public async Task<IReadOnlyList<int>> BlockedStartupsAsync(int investorId, CancellationToken ct) =>
        await Db.Blocks.Where(b => b.InvestorId == investorId).Select(b => b.StartupId).ToListAsync(ct);
    public Task<BlockRelationship?> GetBlockAsync(int startupId, int investorId, CancellationToken ct = default) =>
        Db.Blocks.FirstOrDefaultAsync(b => b.StartupId == startupId && b.InvestorId == investorId, ct);
    public async Task AddBlockAsync(BlockRelationship block, CancellationToken ct = default) => await Db.Blocks.AddAsync(block, ct);
    public void RemoveBlock(BlockRelationship block) => Db.Blocks.Remove(block);
    public Task<InvitationDailyCounter?> GetCounterAsync(int investorId, DateOnly dhakaDate, CancellationToken ct = default) =>
        Db.InvitationDailyCounters.FirstOrDefaultAsync(c => c.InvestorId == investorId && c.DhakaDate == dhakaDate, ct);
    public async Task AddCounterAsync(InvitationDailyCounter counter, CancellationToken ct = default) => await Db.InvitationDailyCounters.AddAsync(counter, ct);
    public Task<PitchDraft?> GetDraftByKeyAsync(int startupId, string key, CancellationToken ct) =>
        Db.PitchDrafts.FirstOrDefaultAsync(d => d.StartupId == startupId && d.SendKey == key, ct);
    public Task<PitchDraft?> ReadDraftSnapshotAsync(int draftId, CancellationToken ct) =>
        Db.PitchDrafts.AsNoTracking().SingleOrDefaultAsync(d => d.Id == draftId, ct);
    public Task<PitchDraft?> GetDraftAsync(int draftId, CancellationToken ct = default) => Db.PitchDrafts.FirstOrDefaultAsync(d => d.Id == draftId, ct);
    public async Task<IReadOnlyList<PitchDraft>> ListDraftsAsync(int startupId, CancellationToken ct = default) =>
        await Db.PitchDrafts.AsNoTracking().Where(d => d.StartupId == startupId).OrderByDescending(d => d.Id).ToListAsync(ct);
    public async Task AddDraftAsync(PitchDraft draft, CancellationToken ct = default) => await Db.PitchDrafts.AddAsync(draft, ct);
    public void RemoveDraft(PitchDraft draft) => Db.PitchDrafts.Remove(draft);
}
