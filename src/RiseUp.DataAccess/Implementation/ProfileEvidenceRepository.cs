using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Verification;
namespace RiseUp.DataAccess.Repositories;

public sealed class ProfileEvidenceRepository(RiseUpDbContext db) : Repository<ProfileEvidence>(db), IProfileEvidenceRepository
{
    public async Task<IReadOnlyList<ProfileEvidence>> ListDeletedSubjectsAsync(CancellationToken ct) =>
        await Set.Where(e => (e.StorageKey != null || e.ApprovedStorageKey != null || e.ReferenceUrl != null || e.ApprovedReferenceUrl != null) &&
            (Db.UserAccounts.Any(a => a.Id == e.AccountId && a.DeletedAtUtc != null) ||
             Db.Startups.Any(s => s.Id == e.StartupId && s.IsDeleted) ||
             Db.TeamAccounts.Any(t => t.Id == e.TeamAccountId && Db.Startups.Any(s => s.Id == t.StartupId && s.IsDeleted))))
            .Take(100).ToListAsync(ct);
    public async Task<IReadOnlyList<ProfileEvidence>> ListForTeamAsync(int teamAccountId, CancellationToken ct) =>
        await Set.Where(e => e.TeamAccountId == teamAccountId).OrderByDescending(e => e.Id).ToListAsync(ct);
    public async Task<IReadOnlyList<ProfileEvidence>> ListAsync(int? accountId, int? startupId, CancellationToken ct) =>
        await Set.Where(e => (!accountId.HasValue || e.AccountId == accountId) && (!startupId.HasValue || e.StartupId == startupId))
            .OrderByDescending(e => e.Id).ToListAsync(ct);
}
